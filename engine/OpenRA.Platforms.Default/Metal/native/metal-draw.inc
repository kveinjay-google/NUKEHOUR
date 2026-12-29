static void nh_end_encoder(NHMetalState *state)
{
    [state->activeEncoder endEncoding];
    state->activeEncoder = nil;
}
static void nh_abort_frame(NHMetalState *state)
{
    nh_end_encoder(state);
    if (state->activeCommand) {
        @synchronized(state) { state->stats.in_flight--; dispatch_group_leave(state->completionGroup); }
        state->activeCommand = nil;
    }
    state->activeDrawable = nil;
    state->frameResources = nil;
    state->drawableUnavailable = NO;
}
static int32_t nh_begin_command(NHMetalState *state, nh_metal_error *error)
{
    if (state->frameSkipped) return NH_METAL_SKIPPED;
    if (state->activeCommand) return NH_METAL_OK;
    @synchronized(state) {
        if (state->stopped || state->gpuError[0])
            return nh_fail(error, NH_METAL_STAGE_COMMAND, NH_METAL_FAILED,
                state->gpuError[0] ? [NSString stringWithUTF8String:state->gpuError] : @"Metal renderer stopped");
        if (state->pendingLayerChanges) {
            state->frameSkipped = 1;
            state->stats.skipped++;
            return NH_METAL_SKIPPED;
        }
        if (!nh_metal_frame_gate(state->stats.in_flight, &state->frameSkipped)) {
            state->stats.skipped++;
            return NH_METAL_SKIPPED;
        }
        state->stats.in_flight++;
        dispatch_group_enter(state->completionGroup);
        state->stats.peak_in_flight = MAX(state->stats.peak_in_flight, state->stats.in_flight);
    }
    // A command allocation can throw before activeCommand owns the reservation.
    @try {
        state->activeCommand = nh_test_fault(state, NHFaultCommand) ? nil : [state->queue commandBuffer];
    } @finally {
        if (!state->activeCommand) {
            @synchronized(state) { state->stats.in_flight--; dispatch_group_leave(state->completionGroup); }
        }
    }
    if (!state->activeCommand)
        return nh_fail(error, NH_METAL_STAGE_COMMAND, NH_METAL_FAILED, @"Cannot allocate game command buffer");
    state->frameResources = [NSMutableSet new];
    return NH_METAL_OK;
}
static NHMetalResource *nh_depth_texture(NHMetalState *state, NSUInteger width, NSUInteger height)
{
    uint64_t bytes;
    if (!nh_metal_texture_bytes((int32_t)width, (int32_t)height, 4, &bytes)) return nil;
    NHMetalResource *depth = nh_allocate_resource(state, bytes);
    if (!depth) return nil;
    MTLTextureDescriptor *descriptor = [MTLTextureDescriptor texture2DDescriptorWithPixelFormat:MTLPixelFormatDepth32Float
        width:width height:height mipmapped:NO];
    descriptor.storageMode = MTLStorageModePrivate;
    descriptor.usage = MTLTextureUsageRenderTarget;
    depth->texture = nh_test_fault(state, NHFaultDepth) ? nil : [state->device newTextureWithDescriptor:descriptor];
    return depth->texture ? depth : nil;
}
static int32_t nh_begin_pass(NHMetalState *state, uint32_t clear, const float *color, nh_metal_error *error)
{
    int32_t result = nh_begin_command(state, error);
    if (result != NH_METAL_OK) return result;
    if (state->activeEncoder && clear == 0) return NH_METAL_OK;
    nh_end_encoder(state);
    id<MTLTexture> target;
    NHMetalResource *depth;
    if (state->targetIdentifier) {
        NHMetalResource *resource = state->targetResource;
        target = resource->texture;
        if (!resource->depth) resource->depth = nh_depth_texture(state, target.width, target.height);
        depth = resource->depth;
        [state->frameResources addObject:resource];
    } else {
        if (state->drawableUnavailable) return NH_METAL_SKIPPED;
        if (!state->activeDrawable) state->activeDrawable = nh_next_drawable(state);
        if (!state->activeDrawable) {
            state->drawableUnavailable = YES;
            state->frameSkipped = 1;
            @synchronized(state) { state->stats.skipped++; }
            return NH_METAL_SKIPPED;
        }
        target = state->activeDrawable.texture;
        if (!state->screenDepth || state->screenDepth->texture.width != target.width ||
            state->screenDepth->texture.height != target.height)
            state->screenDepth = nh_depth_texture(state, target.width, target.height);
        depth = state->screenDepth;
    }
    if (!depth) return nh_fail(error, NH_METAL_STAGE_DEVICE, NH_METAL_FAILED, @"Cannot allocate target depth texture");
    [state->frameResources addObject:depth];
    MTLRenderPassDescriptor *pass = [MTLRenderPassDescriptor renderPassDescriptor];
    pass.colorAttachments[0].texture = target;
    pass.colorAttachments[0].loadAction = clear & 1 ? MTLLoadActionClear : MTLLoadActionLoad;
    pass.colorAttachments[0].storeAction = MTLStoreActionStore;
    if (clear & 1) pass.colorAttachments[0].clearColor = MTLClearColorMake(color[0], color[1], color[2], color[3]);
    pass.depthAttachment.texture = depth->texture;
    pass.depthAttachment.loadAction = clear & 2 ? MTLLoadActionClear : MTLLoadActionLoad;
    pass.depthAttachment.storeAction = MTLStoreActionStore;
    pass.depthAttachment.clearDepth = 1;
    state->activeEncoder = [state->activeCommand renderCommandEncoderWithDescriptor:pass];
    if (!state->activeEncoder) return nh_fail(error, NH_METAL_STAGE_COMMAND, NH_METAL_FAILED, @"Cannot create game render encoder");
    return NH_METAL_OK;
}

static MTLBlendFactor nh_alpha_factor(MTLBlendFactor factor)
{
    switch (factor) {
        case MTLBlendFactorSourceColor: return MTLBlendFactorSourceAlpha;
        case MTLBlendFactorOneMinusSourceColor: return MTLBlendFactorOneMinusSourceAlpha;
        case MTLBlendFactorDestinationColor: return MTLBlendFactorDestinationAlpha;
        case MTLBlendFactorOneMinusDestinationColor: return MTLBlendFactorOneMinusDestinationAlpha;
        default: return factor;
    }
}
static id<MTLRenderPipelineState> nh_pipeline(NHMetalState *state, int32_t program,
    int32_t blend, MTLPixelFormat format, nh_metal_error *error)
{
    NSNumber *key = @(((uint64_t)format << 16) | ((uint64_t)program << 8) | (uint64_t)blend);
    id<MTLRenderPipelineState> cached = state->pipelines[key];
    if (cached) return cached;
    if (state->pipelines.count >= 140) {
        nh_fail(error, NH_METAL_STAGE_PIPELINE, NH_METAL_FAILED, @"Metal pipeline cache capacity exceeded");
        return nil;
    }
    static NSString *const vertices[] = { @"nh_combined_vertex", @"nh_model_vertex", @"nh_post_vertex",
        @"nh_post_vertex", @"nh_post_vertex", @"nh_post_vertex", @"nh_vortex_vertex" };
    static NSString *const fragments[] = { @"nh_combined_fragment", @"nh_model_fragment", @"nh_tint_fragment",
        @"nh_flash_fragment", @"nh_chronoshift_fragment", @"nh_menufade_fragment", @"nh_vortex_fragment" };
    MTLRenderPipelineDescriptor *descriptor = [MTLRenderPipelineDescriptor new];
    descriptor.vertexFunction = [state->library newFunctionWithName:vertices[program]];
    descriptor.fragmentFunction = [state->library newFunctionWithName:fragments[program]];
    descriptor.colorAttachments[0].pixelFormat = format;
    descriptor.depthAttachmentPixelFormat = MTLPixelFormatDepth32Float;
    MTLVertexDescriptor *layout = [MTLVertexDescriptor vertexDescriptor];
    if (program == 0) {
        layout.attributes[0].format = MTLVertexFormatFloat3;
        layout.attributes[1].format = MTLVertexFormatFloat4;
        layout.attributes[1].offset = 12;
        layout.attributes[2].format = MTLVertexFormatUInt;
        layout.attributes[2].offset = 28;
        layout.attributes[3].format = MTLVertexFormatFloat4;
        layout.attributes[3].offset = 32;
        layout.layouts[0].stride = 48;
    } else if (program == 1) {
        layout.attributes[0].format = MTLVertexFormatFloat3;
        layout.attributes[1].format = MTLVertexFormatFloat4;
        layout.attributes[1].offset = 12;
        layout.attributes[2].format = MTLVertexFormatFloat2;
        layout.attributes[2].offset = 28;
        layout.layouts[0].stride = 36;
    } else {
        layout.attributes[0].format = MTLVertexFormatFloat2;
        layout.layouts[0].stride = program == 6 ? 16 : 8;
        if (program == 6) {
            layout.attributes[1].format = MTLVertexFormatFloat2;
            layout.attributes[1].offset = 8;
        }
    }
    descriptor.vertexDescriptor = layout;
    if (blend) {
        static const MTLBlendFactor source[] = { MTLBlendFactorOne, MTLBlendFactorOne, MTLBlendFactorOne,
            MTLBlendFactorOne, MTLBlendFactorDestinationColor, MTLBlendFactorZero, MTLBlendFactorDestinationColor,
            MTLBlendFactorDestinationColor, MTLBlendFactorSourceColor, MTLBlendFactorDestinationColor };
        static const MTLBlendFactor destination[] = { MTLBlendFactorZero, MTLBlendFactorOneMinusSourceAlpha,
            MTLBlendFactorOne, MTLBlendFactorOne, MTLBlendFactorOneMinusSourceAlpha, MTLBlendFactorSourceColor,
            MTLBlendFactorSourceColor, MTLBlendFactorOne, MTLBlendFactorOneMinusSourceColor, MTLBlendFactorOneMinusDestinationColor };
        MTLRenderPipelineColorAttachmentDescriptor *attachment = descriptor.colorAttachments[0];
        attachment.blendingEnabled = YES;
        attachment.sourceRGBBlendFactor = source[blend];
        attachment.destinationRGBBlendFactor = destination[blend];
        attachment.sourceAlphaBlendFactor = nh_alpha_factor(source[blend]);
        attachment.destinationAlphaBlendFactor = nh_alpha_factor(destination[blend]);
        attachment.rgbBlendOperation = blend == 3 ? MTLBlendOperationReverseSubtract : MTLBlendOperationAdd;
        attachment.alphaBlendOperation = MTLBlendOperationAdd;
    }
    NSError *nativeError = nil;
    cached = nh_test_fault(state, NHFaultPipeline) ? nil : [state->device newRenderPipelineStateWithDescriptor:descriptor error:&nativeError];
    if (!cached) {
        nh_fail(error, NH_METAL_STAGE_PIPELINE, NH_METAL_FAILED, nativeError.localizedDescription ?: @"Cannot create game pipeline");
        return nil;
    }
    state->pipelines[key] = cached;
    return cached;
}

int32_t nh_metal_target(nh_metal_renderer *renderer, uint64_t target,
    uint32_t clear_flags, const float *clear_rgba, uint32_t float_count, nh_metal_error *error)
{
    @autoreleasepool { @try {
        nh_clear_error(error);
        NHMetalState *state = nh_state(renderer);
        if (!nh_owns_thread(state) || clear_flags > 3 || !clear_rgba || float_count != 4)
            return nh_fail(error, NH_METAL_STAGE_ARGUMENT, NH_METAL_INVALID, @"Invalid render target arguments");
        for (uint32_t i = 0; i < 4; i++)
            if (!isfinite(clear_rgba[i]))
                return nh_fail(error, NH_METAL_STAGE_ARGUMENT, NH_METAL_INVALID, @"Non-finite render target clear color");
        NHMetalResource *resource = target ? state->resources[@(target)] : nil;
        if (target && (!resource || !resource->texture))
            return nh_fail(error, NH_METAL_STAGE_ARGUMENT, NH_METAL_INVALID, @"Render target is not a live texture");
        nh_end_encoder(state);
        state->targetIdentifier = target;
        state->targetResource = resource;
        if (!clear_flags) return NH_METAL_OK;
        return nh_begin_pass(state, clear_flags, clear_rgba, error);
    } @catch (NSException *e) {
        nh_abort_frame(nh_state(renderer));
        return nh_fail(error, NH_METAL_STAGE_COMMAND, NH_METAL_FAILED, e.reason);
    } }
}

int32_t nh_metal_draw_batch(nh_metal_renderer *renderer, const nh_metal_draw *draw,
    uint32_t packet_size, nh_metal_error *error)
{
    @autoreleasepool { @try {
        nh_clear_error(error);
        NHMetalState *state = nh_state(renderer);
        if (!nh_owns_thread(state) || !draw || packet_size != sizeof(*draw) ||
            draw->program < 0 || draw->program > 6 || draw->blend < 0 || draw->blend > 9 ||
            draw->primitive < 0 || draw->primitive > 2 || draw->first < 0 || draw->count < 0 ||
            draw->index_offset < 0 || draw->index_offset % 4 ||
            (draw->depth_enabled != 0 && draw->depth_enabled != 1) ||
            (draw->scissor_enabled != 0 && draw->scissor_enabled != 1) ||
            draw->scissor_width < 0 || draw->scissor_height < 0 || draw->linear_samplers > 1023)
            return nh_fail(error, NH_METAL_STAGE_ARGUMENT, NH_METAL_INVALID, @"Invalid draw packet");
        if (!draw->count) return NH_METAL_OK;
        NHMetalResource *vertices = state->resources[@(draw->vertices)];
        NHMetalResource *indices = draw->indices ? state->resources[@(draw->indices)] : nil;
        uint32_t stride = draw->program == 0 ? 48 : draw->program == 1 ? 36 : draw->program == 6 ? 16 : 8;
        if (!vertices || !vertices->buffer || (draw->indices ? (!indices || !indices->buffer ||
            (uint64_t)draw->index_offset + (uint64_t)draw->count * 4 > indices->buffer.length) :
            ((uint64_t)draw->first + draw->count) * stride > vertices->buffer.length))
            return nh_fail(error, NH_METAL_STAGE_ARGUMENT, NH_METAL_INVALID, @"Draw exceeds the bound buffer");
        // Validate index values at the direct ABI boundary before the GPU sees them.
        if (indices) {
            const uint32_t *values = (const uint32_t *)((const uint8_t *)indices->buffer.contents + draw->index_offset);
            uint64_t vertexCount = vertices->buffer.length / stride;
            for (int32_t i = 0; i < draw->count; i++)
                if (values[i] >= vertexCount)
                    return nh_fail(error, NH_METAL_STAGE_ARGUMENT, NH_METAL_INVALID, @"Index references a vertex outside the buffer");
        }
        int32_t result = nh_begin_pass(state, 0, NULL, error);
        if (result != NH_METAL_OK) return result;
        id<MTLTexture> target = state->targetIdentifier ? state->targetResource->texture : state->activeDrawable.texture;
        id<MTLRenderPipelineState> pipeline = nh_pipeline(state, draw->program, draw->blend, target.pixelFormat, error);
        if (!pipeline) return NH_METAL_FAILED;
        [state->activeEncoder setRenderPipelineState:pipeline];
        [state->activeEncoder setDepthStencilState:draw->depth_enabled ? state->depthOn : state->depthOff];
        [state->activeEncoder setCullMode:MTLCullModeNone];
        [state->activeEncoder setViewport:(MTLViewport){0, 0, target.width, target.height, 0, 1}];
        int64_t x = draw->scissor_enabled ? MAX(0, draw->scissor_x) : 0;
        int64_t y = draw->scissor_enabled ? MAX(0, draw->scissor_y) : 0;
        int64_t right = draw->scissor_enabled ? MIN((int64_t)target.width, (int64_t)draw->scissor_x + draw->scissor_width) : (int64_t)target.width;
        int64_t bottom = draw->scissor_enabled ? MIN((int64_t)target.height, (int64_t)draw->scissor_y + draw->scissor_height) : (int64_t)target.height;
        if (x >= right || y >= bottom) return NH_METAL_OK;
        if (!state->targetIdentifier) {
            int64_t physicalY = (int64_t)target.height - bottom;
            bottom = (int64_t)target.height - y;
            y = physicalY;
        }
        [state->activeEncoder setScissorRect:(MTLScissorRect){(NSUInteger)x, (NSUInteger)y,
            (NSUInteger)(right - x), (NSUInteger)(bottom - y)}];
        [state->activeEncoder setVertexBuffer:vertices->buffer offset:0 atIndex:0];
        float constants[128];
        memcpy(constants, draw->constants, sizeof(constants));
        // Offscreen row zero is GL's logical bottom row, stored as Metal's top
        // row. The final drawable retains GL's physical screen orientation.
        constants[124] = state->targetIdentifier ? -1 : 1;
        constants[125] = (float)target.height;
        [state->activeEncoder setVertexBytes:constants length:sizeof(constants) atIndex:1];
        [state->activeEncoder setFragmentBytes:constants length:sizeof(constants) atIndex:1];
        [state->frameResources addObject:vertices];
        for (uint32_t i = 0; i < 10; i++) {
            NHMetalResource *texture = draw->textures[i] ? state->resources[@(draw->textures[i])] : nil;
            if (draw->textures[i] && (!texture || !texture->texture))
                return nh_fail(error, NH_METAL_STAGE_ARGUMENT, NH_METAL_INVALID, @"Shader texture is not live");
            if (texture == state->targetResource && texture)
                return nh_fail(error, NH_METAL_STAGE_ARGUMENT, NH_METAL_INVALID, @"Cannot sample the current render target");
            if (texture) [state->frameResources addObject:texture];
            [state->activeEncoder setFragmentTexture:texture ? texture->texture : state->cornerTexture atIndex:i];
            [state->activeEncoder setFragmentSamplerState:draw->linear_samplers & (1u << i) ?
                state->linearSampler : state->nearestSampler atIndex:i];
        }
        if (indices) {
            [state->frameResources addObject:indices];
            [state->activeEncoder drawIndexedPrimitives:MTLPrimitiveTypeTriangle indexCount:draw->count
                indexType:MTLIndexTypeUInt32 indexBuffer:indices->buffer indexBufferOffset:draw->index_offset];
        } else {
            static const MTLPrimitiveType primitives[] = { MTLPrimitiveTypePoint, MTLPrimitiveTypeLine, MTLPrimitiveTypeTriangle };
            [state->activeEncoder drawPrimitives:primitives[draw->primitive] vertexStart:draw->first vertexCount:draw->count];
        }
        return NH_METAL_OK;
    } @catch (NSException *e) {
        nh_abort_frame(nh_state(renderer));
        return nh_fail(error, NH_METAL_STAGE_COMMAND, NH_METAL_FAILED, e.reason);
    } }
}

int32_t nh_metal_submit(nh_metal_renderer *renderer, nh_metal_error *error)
{
    @autoreleasepool { @try {
        nh_clear_error(error);
        NHMetalState *state = nh_state(renderer);
        if (!nh_owns_thread(state))
            return nh_fail(error, NH_METAL_STAGE_ARGUMENT, NH_METAL_INVALID, @"Invalid game submission owner");
        if (!state->activeCommand) {
            state->frameSkipped = 0;
            state->drawableUnavailable = NO;
            return NH_METAL_OK;
        }
        nh_end_encoder(state);
        id<MTLCommandBuffer> command = state->activeCommand;
        id<CAMetalDrawable> drawable = state->activeDrawable;
        NSSet<NHMetalResource *> *references = [state->frameResources copy];
        [command addCompletedHandler:^(id<MTLCommandBuffer> completed) {
            @autoreleasepool {
                (void)references.count;
                nh_record_gpu_timing(state, completed);
                @synchronized(state) {
                    state->stats.completed++;
                    state->stats.in_flight--; dispatch_group_leave(state->completionGroup);
                    if (completed.status == MTLCommandBufferStatusError && !state->gpuError[0])
                        snprintf(state->gpuError, sizeof(state->gpuError), "%s",
                            completed.error.localizedDescription.UTF8String ?: "Metal game command failed");
                }
            }
        }];
        if (drawable) {
#if !TARGET_OS_SIMULATOR
            [drawable addPresentedHandler:^(id<MTLDrawable> presented) {
#if TARGET_OS_IOS
                if (state->logPresentation) {
                    double time = presented.presentedTime;
                    double fps;
                    uint32_t invalid;
                    @synchronized(state) {
                        state->stats.presented++;
                        fps = nh_metal_record_presentation(&state->presentation, time);
                        invalid = state->presentation.invalid;
                    }
                    if (fps > 0)
                        NSLog(@"OpenRA native Metal actual presentation: %.1f FPS, invalid=%u", fps, invalid);
                    return;
                }
#endif
                (void)presented;
                @synchronized(state) { state->stats.presented++; }
            }];
#endif
            [command presentDrawable:drawable];
        }
        [command commit];
        @synchronized(state) { state->stats.submitted++; }
        state->activeCommand = nil;
        state->activeDrawable = nil;
        state->frameResources = nil;
        state->drawableUnavailable = NO;
        state->frameSkipped = 0;
        return NH_METAL_OK;
    } @catch (NSException *e) {
        NHMetalState *state = nh_state(renderer);
        if (state->activeCommand.status < MTLCommandBufferStatusCommitted) nh_abort_frame(state);
        return nh_fail(error, NH_METAL_STAGE_COMMAND, NH_METAL_FAILED, e.reason);
    } }
}

int32_t nh_metal_texture_copy(nh_metal_renderer *renderer, uint64_t *identifier,
    int32_t x, int32_t y, int32_t width, int32_t height, nh_metal_error *error)
{
    @autoreleasepool { @try {
        nh_clear_error(error);
        NHMetalState *state = nh_state(renderer);
        uint64_t bytes;
        if (!nh_owns_thread(state) || !identifier || x < 0 || y < 0 ||
            !nh_metal_texture_bytes(width, height, 4, &bytes) ||
            !nh_valid_resource_slot(state, *identifier, YES) || (*identifier && *identifier == state->targetIdentifier))
            return nh_fail(error, NH_METAL_STAGE_ARGUMENT, NH_METAL_INVALID, @"Invalid framebuffer copy arguments");
        int32_t result = nh_begin_pass(state, 0, NULL, error);
        if (result != NH_METAL_OK) return result;
        id<MTLTexture> source = state->targetIdentifier ? state->targetResource->texture : state->activeDrawable.texture;
        if ((uint64_t)x + width > source.width || (uint64_t)y + height > source.height ||
            source.pixelFormat != MTLPixelFormatBGRA8Unorm)
            return nh_fail(error, NH_METAL_STAGE_ARGUMENT, NH_METAL_INVALID, @"Framebuffer copy exceeds source or changes format");
        NHMetalResource *resource = nh_allocate_resource(state, bytes);
        if (!resource)
            return nh_fail(error, NH_METAL_STAGE_DEVICE, NH_METAL_FAILED, @"Metal live resource budget exceeded");
        MTLTextureDescriptor *descriptor = [MTLTextureDescriptor texture2DDescriptorWithPixelFormat:MTLPixelFormatBGRA8Unorm
            width:width height:height mipmapped:NO];
        descriptor.storageMode = MTLStorageModeShared;
        descriptor.usage = MTLTextureUsageShaderRead | MTLTextureUsageRenderTarget;
        resource->texture = [state->device newTextureWithDescriptor:descriptor];
        resource->format = 4;
        if (!resource->texture)
            return nh_fail(error, NH_METAL_STAGE_DEVICE, NH_METAL_FAILED, @"Cannot allocate framebuffer copy");
        nh_end_encoder(state);
        id<MTLBlitCommandEncoder> blit = [state->activeCommand blitCommandEncoder];
        if (!blit)
            return nh_fail(error, NH_METAL_STAGE_COMMAND, NH_METAL_FAILED, @"Cannot create framebuffer copy encoder");
        if (state->targetIdentifier) {
            [blit copyFromTexture:source sourceSlice:0 sourceLevel:0 sourceOrigin:MTLOriginMake(x, y, 0)
                sourceSize:MTLSizeMake(width, height, 1) toTexture:resource->texture destinationSlice:0
                destinationLevel:0 destinationOrigin:MTLOriginMake(0, 0, 0)];
        } else {
            // The drawable is physical top-down, unlike GL's read-buffer rows.
            // This explicit copy is used for snapshots, outside normal presents.
            for (int32_t row = 0; row < height; row++)
                [blit copyFromTexture:source sourceSlice:0 sourceLevel:0
                    sourceOrigin:MTLOriginMake(x, source.height - 1 - y - row, 0)
                    sourceSize:MTLSizeMake(width, 1, 1) toTexture:resource->texture destinationSlice:0
                    destinationLevel:0 destinationOrigin:MTLOriginMake(0, row, 0)];
        }
        [blit endEncoding];
        [state->frameResources addObject:resource];
        nh_publish_resource(state, identifier, resource);
        return NH_METAL_OK;
    } @catch (NSException *e) {
        nh_abort_frame(nh_state(renderer));
        return nh_fail(error, NH_METAL_STAGE_COMMAND, NH_METAL_FAILED, e.reason);
    } }
}

static uint8_t nh_normalized_byte(float value)
{
    return isfinite(value) ? (uint8_t)lroundf(fminf(1, fmaxf(0, value)) * 255) : 0;
}
int32_t nh_metal_texture_read(nh_metal_renderer *renderer, uint64_t identifier,
    uint8_t *data, uint64_t data_length, nh_metal_error *error)
{
    @autoreleasepool { @try {
        nh_clear_error(error);
        NHMetalState *state = nh_state(renderer);
        if (!nh_owns_thread(state) || !data)
            return nh_fail(error, NH_METAL_STAGE_ARGUMENT, NH_METAL_INVALID, @"Invalid texture read owner or output");
        NHMetalResource *resource = state->resources[@(identifier)];
        if (!resource || !resource->texture || data_length != resource->texture.width * resource->texture.height * 4)
            return nh_fail(error, NH_METAL_STAGE_ARGUMENT, NH_METAL_INVALID, @"Texture read output length mismatch");
        int32_t result = nh_metal_submit(renderer, error);
        if (result != NH_METAL_OK) return result;
        // Only explicit readback waits for the GPU. A stalled command returns an
        // error after five seconds, with state retained by completion callbacks.
        if (dispatch_group_wait(state->completionGroup, dispatch_time(DISPATCH_TIME_NOW, 5 * NSEC_PER_SEC)))
            return nh_fail(error, NH_METAL_STAGE_COMMAND, NH_METAL_FAILED, @"Metal texture readback exceeded five seconds");
        @synchronized(state) {
            if (state->gpuError[0])
                return nh_fail(error, NH_METAL_STAGE_COMMAND, NH_METAL_FAILED, [NSString stringWithUTF8String:state->gpuError]);
        }
        NSUInteger width = resource->texture.width, height = resource->texture.height;
        MTLRegion region = MTLRegionMake2D(0, 0, width, height);
        if (resource->format == 4)
            [resource->texture getBytes:data bytesPerRow:width * 4 fromRegion:region mipmapLevel:0];
        else {
            NSMutableData *temporary = [NSMutableData dataWithLength:resource->bytes];
            if (!temporary)
                return nh_fail(error, NH_METAL_STAGE_DEVICE, NH_METAL_FAILED, @"Cannot allocate float texture readback");
            [resource->texture getBytes:temporary.mutableBytes bytesPerRow:width * 8 fromRegion:region mipmapLevel:0];
            const _Float16 *values = temporary.bytes;
            for (NSUInteger i = 0; i < width * height; i++) {
                data[i * 4] = nh_normalized_byte(values[i * 4 + 2]);
                data[i * 4 + 1] = nh_normalized_byte(values[i * 4 + 1]);
                data[i * 4 + 2] = nh_normalized_byte(values[i * 4]);
                data[i * 4 + 3] = nh_normalized_byte(values[i * 4 + 3]);
            }
        }
        return NH_METAL_OK;
    } @catch (NSException *e) {
        return nh_fail(error, NH_METAL_STAGE_COMMAND, NH_METAL_FAILED, e.reason);
    } }
}

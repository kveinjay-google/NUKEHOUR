/* Included in metal-renderer.m so all entry points share the same owner and
 * exception boundary. Replacements are immutable GPU allocations. */
static const uint64_t NHMetalResourceBudget = 1024ull * 1024 * 1024;
static const uint64_t NHMetalMaximumBuffer = 128ull * 1024 * 1024;
static const NSUInteger NHMetalMaximumResources = 65536;

@interface NHMetalBudget : NSObject {
@public
    uint64_t bytes;
    uint32_t allocations;
}
@end
@implementation NHMetalBudget
@end

@interface NHMetalResource : NSObject {
@public
    id<MTLTexture> texture;
    id<MTLBuffer> buffer;
    NHMetalResource *depth;
    NHMetalBudget *budget;
    uint64_t bytes;
    int32_t format;
}
@end
@implementation NHMetalResource
- (void)dealloc
{
    @synchronized(budget) {
        budget->bytes -= bytes;
        budget->allocations--;
    }
}
@end

static NHMetalResource *nh_allocate_resource(NHMetalState *state, uint64_t bytes)
{
    @synchronized(state->resourceBudget) {
        if (bytes > NHMetalResourceBudget - state->resourceBudget->bytes ||
            state->resourceBudget->allocations >= NHMetalMaximumResources)
            return nil;
        NHMetalResource *resource = [NHMetalResource new];
        resource->budget = state->resourceBudget;
        resource->bytes = bytes;
        state->resourceBudget->bytes += bytes;
        state->resourceBudget->allocations++;
        return resource;
    }
}

static BOOL nh_valid_resource_slot(NHMetalState *state, uint64_t identifier, BOOL texture)
{
    if (!identifier)
        return state->resources.count < NHMetalMaximumResources && state->nextResource != UINT64_MAX;
    NHMetalResource *resource = state->resources[@(identifier)];
    return resource && (texture ? resource->texture != nil : resource->buffer != nil);
}

static void nh_publish_resource(NHMetalState *state, uint64_t *identifier, NHMetalResource *resource)
{
    if (!*identifier) *identifier = ++state->nextResource;
    if (*identifier == state->targetIdentifier && resource->texture) {
        [state->activeEncoder endEncoding];
        state->activeEncoder = nil;
        state->targetResource = resource;
    }
    state->resources[@(*identifier)] = resource;
}

int32_t nh_metal_texture_set(nh_metal_renderer *renderer, uint64_t *identifier,
    int32_t width, int32_t height, int32_t format, const void *data, uint64_t data_length,
    nh_metal_error *error)
{
    @autoreleasepool { @try {
        nh_clear_error(error);
        NHMetalState *state = nh_state(renderer);
        uint64_t bytes;
        if (!nh_owns_thread(state) || !identifier || state->stopped ||
            !nh_metal_texture_bytes(width, height, format, &bytes) ||
            (data ? data_length != bytes : data_length != 0) ||
            !nh_valid_resource_slot(state, *identifier, YES))
            return nh_fail(error, NH_METAL_STAGE_ARGUMENT, NH_METAL_INVALID, @"Invalid texture allocation, length or owner");
        NHMetalResource *resource = nh_allocate_resource(state, bytes);
        if (!resource)
            return nh_fail(error, NH_METAL_STAGE_DEVICE, NH_METAL_FAILED, @"Metal live resource budget exceeded");
        resource->format = format;
        MTLTextureDescriptor *descriptor = [MTLTextureDescriptor texture2DDescriptorWithPixelFormat:
            format == 4 ? MTLPixelFormatBGRA8Unorm : MTLPixelFormatRGBA16Float
            width:(NSUInteger)width height:(NSUInteger)height mipmapped:NO];
        descriptor.storageMode = MTLStorageModeShared;
        descriptor.usage = MTLTextureUsageShaderRead | MTLTextureUsageRenderTarget;
        resource->texture = nh_test_fault(state, NHFaultTexture) ? nil : [state->device newTextureWithDescriptor:descriptor];
        if (!resource->texture)
            return nh_fail(error, NH_METAL_STAGE_DEVICE, NH_METAL_FAILED, @"Cannot allocate Metal texture");
        if (data && nh_test_fault(state, NHFaultUpload))
            return nh_fail(error, NH_METAL_STAGE_DEVICE, NH_METAL_FAILED, @"Injected texture upload failure");
        if (data)
            [resource->texture replaceRegion:MTLRegionMake2D(0, 0, width, height) mipmapLevel:0
                withBytes:data bytesPerRow:(NSUInteger)width * format];
        nh_publish_resource(state, identifier, resource);
        return NH_METAL_OK;
    } @catch (NSException *e) {
        return nh_fail(error, NH_METAL_STAGE_DEVICE, NH_METAL_FAILED, e.reason);
    } }
}

int32_t nh_metal_buffer_set(nh_metal_renderer *renderer, uint64_t *identifier,
    const void *data, uint64_t length, nh_metal_error *error)
{
    @autoreleasepool { @try {
        nh_clear_error(error);
        NHMetalState *state = nh_state(renderer);
        if (!nh_owns_thread(state) || !identifier || state->stopped || !data ||
            !length || length > NHMetalMaximumBuffer ||
            !nh_valid_resource_slot(state, *identifier, NO))
            return nh_fail(error, NH_METAL_STAGE_ARGUMENT, NH_METAL_INVALID, @"Invalid buffer allocation, length or owner");
        NHMetalResource *resource = nh_allocate_resource(state, length);
        if (!resource)
            return nh_fail(error, NH_METAL_STAGE_DEVICE, NH_METAL_FAILED, @"Metal live resource budget exceeded");
        resource->buffer = nh_test_fault(state, NHFaultBuffer) ? nil : [state->device newBufferWithBytes:data length:(NSUInteger)length options:MTLResourceStorageModeShared];
        if (!resource->buffer)
            return nh_fail(error, NH_METAL_STAGE_DEVICE, NH_METAL_FAILED, @"Cannot allocate Metal buffer");
        nh_publish_resource(state, identifier, resource);
        return NH_METAL_OK;
    } @catch (NSException *e) {
        return nh_fail(error, NH_METAL_STAGE_DEVICE, NH_METAL_FAILED, e.reason);
    } }
}

int32_t nh_metal_resource_release(nh_metal_renderer *renderer, uint64_t *identifier, nh_metal_error *error)
{
    @autoreleasepool { @try {
        nh_clear_error(error);
        NHMetalState *state = nh_state(renderer);
        if (!nh_owns_thread(state) || !identifier)
            return nh_fail(error, NH_METAL_STAGE_ARGUMENT, NH_METAL_INVALID, @"Invalid resource release owner");
        if (!*identifier) return NH_METAL_OK;
        if (!state->resources[@(*identifier)])
            return nh_fail(error, NH_METAL_STAGE_ARGUMENT, NH_METAL_INVALID, @"Unknown or released Metal resource");
        [state->resources removeObjectForKey:@(*identifier)];
        *identifier = 0;
        return NH_METAL_OK;
    } @catch (NSException *e) {
        return nh_fail(error, NH_METAL_STAGE_DEVICE, NH_METAL_FAILED, e.reason);
    } }
}

int32_t nh_metal_resource_stats(nh_metal_renderer *renderer, uint64_t *bytes,
    uint32_t *allocations, uint32_t *handles, nh_metal_error *error)
{
    @autoreleasepool { @try {
        nh_clear_error(error);
        NHMetalState *state = nh_state(renderer);
        if (!nh_owns_thread(state) || !bytes || !allocations || !handles)
            return nh_fail(error, NH_METAL_STAGE_ARGUMENT, NH_METAL_INVALID, @"Invalid resource statistics arguments");
        @synchronized(state->resourceBudget) {
            *bytes = state->resourceBudget->bytes;
            *allocations = state->resourceBudget->allocations;
        }
        *handles = (uint32_t)state->resources.count;
        return NH_METAL_OK;
    } @catch (NSException *e) {
        return nh_fail(error, NH_METAL_STAGE_DEVICE, NH_METAL_FAILED, e.reason);
    } }
}

#import <Foundation/Foundation.h>
#import <Metal/Metal.h>
#import <QuartzCore/CAMetalLayer.h>
#include <TargetConditionals.h>
#include <math.h>
#include <stdio.h>
#include <string.h>
#include <stdlib.h>
#include "metal-renderer.h"
#include "metal-frame-limits.h"
#if TARGET_OS_IOS && !TARGET_OS_SIMULATOR
#include "metal-presentation.h"
#endif

_Static_assert(sizeof(nh_metal_draw) == 664, "Metal draw packet ABI");
_Static_assert(sizeof(nh_metal_error) == 512, "Metal error packet ABI");
_Static_assert(sizeof(nh_metal_stats) == 40, "Metal statistics ABI");
_Static_assert(sizeof(nh_metal_timing_stats) == 88, "Metal timing statistics ABI");

typedef enum { NHFaultTexture = 1, NHFaultBuffer, NHFaultUpload, NHFaultDepth, NHFaultPipeline, NHFaultCommand } NHMetalFault;

@class NHMetalBudget, NHMetalResource;

@interface NHMetalState : NSObject {
@public
    id<MTLDevice> device;
    id<MTLCommandQueue> queue;
    id<MTLRenderPipelineState> probePipeline;
    id<MTLLibrary> library;
    NSMutableDictionary<NSNumber *, id<MTLRenderPipelineState>> *pipelines;
    id<MTLSamplerState> nearestSampler, linearSampler;
    id<MTLDepthStencilState> depthOn, depthOff;
    id<MTLCommandBuffer> activeCommand;
    id<MTLRenderCommandEncoder> activeEncoder;
    id<CAMetalDrawable> activeDrawable;
    NSMutableSet<NHMetalResource *> *frameResources;
    NHMetalResource *targetResource, *screenDepth;
    uint64_t targetIdentifier;
    BOOL drawableUnavailable;
    int32_t frameSkipped;
    dispatch_group_t completionGroup;
    id<MTLTexture> cornerTexture;
    CAMetalLayer *layer;
    NSThread *owner, *creationOwner;
    BOOL ownershipTransferred;
    BOOL pendingLayerChanges, pendingLayerSize, pendingLayerVsync;
    int32_t pendingWidth, pendingHeight, pendingVsync;
    nh_metal_stats stats;
    nh_metal_timing_stats timing;
#if TARGET_OS_IOS && !TARGET_OS_SIMULATOR
    BOOL logPresentation;
    nh_metal_presentation_window presentation;
#endif
    BOOL stopped;
    NHMetalBudget *resourceBudget;
    NSMutableDictionary<NSNumber *, NHMetalResource *> *resources;
    uint64_t nextResource;
    char gpuError[508];
#ifdef NH_METAL_TEST_FAULTS
    int32_t faultPoint, faultRemaining;
    BOOL faultThrows;
#endif
}
@end
@implementation NHMetalState
@end

static BOOL nh_test_fault(NHMetalState *state, NHMetalFault point)
{
#ifdef NH_METAL_TEST_FAULTS
    if (state->faultPoint == (int32_t)point && state->faultRemaining > 0 && --state->faultRemaining == 0) {
        state->faultPoint = 0;
        if (state->faultThrows)
            @throw [NSException exceptionWithName:@"NHMetalInjectedException"
                reason:@"Injected Metal operation exception" userInfo:nil];
        return YES;
    }
#else
    (void)state; (void)point;
#endif
    return NO;
}

static int32_t nh_fail(nh_metal_error *error, int32_t stage, int32_t result, NSString *message)
{
    if (error) {
        memset(error, 0, sizeof(*error));
        error->stage = stage;
        snprintf(error->message, sizeof(error->message), "%s", message.UTF8String ?: "Native Metal error");
    }
    return result;
}
static void nh_clear_error(nh_metal_error *error)
{
    if (error) memset(error, 0, sizeof(*error));
}
static NHMetalState *nh_state(nh_metal_renderer *renderer)
{
    return (__bridge NHMetalState *)(void *)renderer;
}
static BOOL nh_owns_thread(NHMetalState *state)
{
    return state && state->owner == [NSThread currentThread];
}

#include "metal-timing.inc"
#include "metal-resources.inc"
#include "metal-draw.inc"

int32_t nh_metal_available(uint32_t abi_version, nh_metal_error *error)
{
    @autoreleasepool { @try {
        nh_clear_error(error);
        if (abi_version != NH_METAL_ABI_VERSION)
            return nh_fail(error, NH_METAL_STAGE_ARGUMENT, NH_METAL_INVALID, @"Native Metal ABI mismatch");
        if (!MTLCreateSystemDefaultDevice())
            return nh_fail(error, NH_METAL_STAGE_DEVICE, NH_METAL_UNAVAILABLE, @"No Metal device");
        return NH_METAL_OK;
    } @catch (NSException *e) {
        return nh_fail(error, NH_METAL_STAGE_DEVICE, NH_METAL_FAILED, e.reason);
    } }
}

int32_t nh_metal_create(uint32_t abi_version, void *ca_metal_layer,
    const uint8_t *metallib_path, uint32_t path_length,
    nh_metal_renderer **renderer, nh_metal_error *error)
{
    @autoreleasepool { @try {
        nh_clear_error(error);
        if (!renderer || *renderer || !ca_metal_layer || !metallib_path || path_length == 0 ||
            path_length > 4096 || memchr(metallib_path, 0, path_length) || abi_version != NH_METAL_ABI_VERSION)
            return nh_fail(error, NH_METAL_STAGE_ARGUMENT, NH_METAL_INVALID, @"Invalid Metal creation arguments");
        if (![NSThread isMainThread])
            return nh_fail(error, NH_METAL_STAGE_ARGUMENT, NH_METAL_INVALID, @"Metal layer initialization requires the UI thread");
        CAMetalLayer *target = (__bridge CAMetalLayer *)ca_metal_layer;
        if (![target isKindOfClass:[CAMetalLayer class]])
            return nh_fail(error, NH_METAL_STAGE_ARGUMENT, NH_METAL_INVALID, @"Expected a CAMetalLayer");
        NSString *path = [[NSString alloc] initWithBytes:metallib_path length:path_length encoding:NSUTF8StringEncoding];
        if (!path)
            return nh_fail(error, NH_METAL_STAGE_ARGUMENT, NH_METAL_INVALID, @"metallib path must be UTF-8");
        NHMetalState *state = [NHMetalState new];
#if TARGET_OS_IOS && !TARGET_OS_SIMULATOR
        const char *refreshFlag = getenv("OPENRA_IOS_REFRESH_DIAGNOSTICS");
        state->logPresentation = refreshFlag && !strcmp(refreshFlag, "1");
#endif
        const char *timingFlag = getenv("OPENRA_METAL_TIMING_DIAGNOSTICS");
        state->timing.enabled = timingFlag && !strcmp(timingFlag, "1");
        state->timing.requested_vsync = state->timing.display_sync_enabled = -1;
        state->owner = [NSThread currentThread];
        state->creationOwner = state->owner;
        state->completionGroup = dispatch_group_create();
        state->resourceBudget = [NHMetalBudget new];
        state->resources = [NSMutableDictionary new];
        state->pipelines = [NSMutableDictionary new];
        state->device = MTLCreateSystemDefaultDevice();
        if (!state->device)
            return nh_fail(error, NH_METAL_STAGE_DEVICE, NH_METAL_UNAVAILABLE, @"No Metal device");
        state->queue = [state->device newCommandQueueWithMaxCommandBufferCount:NH_METAL_MAX_IN_FLIGHT];
        if (!state->queue)
            return nh_fail(error, NH_METAL_STAGE_DEVICE, NH_METAL_FAILED, @"Cannot create bounded Metal command queue");
        NSError *nativeError = nil;
        id<MTLLibrary> library = [state->device newLibraryWithURL:[NSURL fileURLWithPath:path] error:&nativeError];
        state->library = library;
        if (!library)
            return nh_fail(error, NH_METAL_STAGE_LIBRARY, NH_METAL_FAILED, nativeError.localizedDescription ?: @"Cannot load metallib");
        MTLRenderPipelineDescriptor *descriptor = [MTLRenderPipelineDescriptor new];
        descriptor.vertexFunction = [library newFunctionWithName:@"nh_probe_vertex"];
        descriptor.fragmentFunction = [library newFunctionWithName:@"nh_probe_fragment"];
        descriptor.colorAttachments[0].pixelFormat = MTLPixelFormatBGRA8Unorm;
        if (!descriptor.vertexFunction || !descriptor.fragmentFunction)
            return nh_fail(error, NH_METAL_STAGE_LIBRARY, NH_METAL_FAILED, @"Missing native presentation probe shader");
        state->probePipeline = [state->device newRenderPipelineStateWithDescriptor:descriptor error:&nativeError];
        if (!state->probePipeline)
            return nh_fail(error, NH_METAL_STAGE_PIPELINE, NH_METAL_FAILED, nativeError.localizedDescription ?: @"Cannot create probe pipeline");
        MTLTextureDescriptor *texture = [MTLTextureDescriptor texture2DDescriptorWithPixelFormat:MTLPixelFormatBGRA8Unorm
            width:2 height:2 mipmapped:NO];
        texture.storageMode = MTLStorageModeShared;
        texture.usage = MTLTextureUsageShaderRead;
        state->cornerTexture = [state->device newTextureWithDescriptor:texture];
        if (!state->cornerTexture)
            return nh_fail(error, NH_METAL_STAGE_DEVICE, NH_METAL_FAILED, @"Cannot create corner probe texture");
        const uint8_t corners[16] = { 0,0,255,255, 0,255,0,255, 255,0,0,255, 255,255,255,255 };
        [state->cornerTexture replaceRegion:MTLRegionMake2D(0,0,2,2) mipmapLevel:0 withBytes:corners bytesPerRow:8];
        MTLSamplerDescriptor *sampler = [MTLSamplerDescriptor new];
        sampler.sAddressMode = MTLSamplerAddressModeClampToEdge;
        sampler.tAddressMode = MTLSamplerAddressModeClampToEdge;
        state->nearestSampler = [state->device newSamplerStateWithDescriptor:sampler];
        sampler.minFilter = MTLSamplerMinMagFilterLinear;
        sampler.magFilter = MTLSamplerMinMagFilterLinear;
        state->linearSampler = [state->device newSamplerStateWithDescriptor:sampler];
        MTLDepthStencilDescriptor *depth = [MTLDepthStencilDescriptor new];
        depth.depthCompareFunction = MTLCompareFunctionAlways;
        state->depthOff = [state->device newDepthStencilStateWithDescriptor:depth];
        depth.depthCompareFunction = MTLCompareFunctionLessEqual;
        depth.depthWriteEnabled = YES;
        state->depthOn = [state->device newDepthStencilStateWithDescriptor:depth];
        if (!state->nearestSampler || !state->linearSampler || !state->depthOn || !state->depthOff)
            return nh_fail(error, NH_METAL_STAGE_DEVICE, NH_METAL_FAILED, @"Cannot create Metal render states");
        // Publish layer changes only after all fallible resource creation succeeds.
        state->layer = target;
        target.device = state->device;
        target.pixelFormat = MTLPixelFormatBGRA8Unorm;
        target.framebufferOnly = NO;
        target.maximumDrawableCount = NH_METAL_MAX_IN_FLIGHT;
        target.allowsNextDrawableTimeout = YES;
        nh_record_layer_timing(state);
#ifdef NH_METAL_TEST_FAULTS
        const char *point = getenv("OPENRA_METAL_TEST_FAULT");
        const char *ordinal = getenv("OPENRA_METAL_TEST_FAULT_NTH");
        state->faultThrows = getenv("OPENRA_METAL_TEST_THROW") && !strcmp(getenv("OPENRA_METAL_TEST_THROW"), "1");
        const char *names[] = { "texture", "buffer", "upload", "depth", "pipeline", "command" };
        if (point) {
            char *end = NULL;
            long nth = ordinal ? strtol(ordinal, &end, 10) : 1;
            if (nth < 1 || nth > 256 || (ordinal && (!end || *end)))
                return nh_fail(error, NH_METAL_STAGE_ARGUMENT, NH_METAL_INVALID, @"Test fault ordinal must be 1..256");
            for (int32_t i = 0; i < 6; ++i)
                if (!strcmp(point, names[i])) { state->faultPoint = i + 1; state->faultRemaining = (int32_t)nth; }
            if (!state->faultPoint)
                return nh_fail(error, NH_METAL_STAGE_ARGUMENT, NH_METAL_INVALID, @"Unknown test fault point");
        }
#endif
        NSLog(@"Native Metal initialized ABI=%u GPU=%@", NH_METAL_ABI_VERSION, state->device.name);
        *renderer = (nh_metal_renderer *)CFBridgingRetain(state);
        return NH_METAL_OK;
    } @catch (NSException *e) {
        return nh_fail(error, NH_METAL_STAGE_DEVICE, NH_METAL_FAILED, e.reason);
    } }
}

int32_t nh_metal_frame_ready(nh_metal_renderer *renderer, nh_metal_error *error)
{
    @autoreleasepool { @try {
        nh_clear_error(error);
        NHMetalState *state = nh_state(renderer);
        if (!nh_owns_thread(state))
            return nh_fail(error, NH_METAL_STAGE_ARGUMENT, NH_METAL_INVALID, @"Invalid Metal readiness owner");
        @synchronized(state) {
            if (state->stopped)
                return nh_fail(error, NH_METAL_STAGE_COMMAND, NH_METAL_FAILED, @"Metal renderer stopped");
            if (state->gpuError[0])
                return nh_fail(error, NH_METAL_STAGE_COMMAND, NH_METAL_FAILED, [NSString stringWithUTF8String:state->gpuError]);
            return !state->pendingLayerChanges && nh_metal_frame_available(state->stats.in_flight) ? NH_METAL_OK : NH_METAL_SKIPPED;
        }
    } @catch (NSException *e) {
        return nh_fail(error, NH_METAL_STAGE_COMMAND, NH_METAL_FAILED, e.reason);
    } }
}

/* The render owner never synchronously waits for the main queue. Pending
 * drawable changes defer new frames until UIKit/AppKit applies them. */
static void nh_apply_layer_configuration(NHMetalState *state)
{
    @synchronized(state) {
        @try {
            if (!state->stopped) {
                if (state->pendingLayerSize)
                    state->layer.drawableSize = CGSizeMake(state->pendingWidth, state->pendingHeight);
#if TARGET_OS_OSX
                if (state->pendingLayerVsync)
                    state->layer.displaySyncEnabled = state->pendingVsync != 0;
#endif
                nh_record_layer_timing(state);
            }
        } @catch (NSException *e) {
            if (!state->gpuError[0])
                snprintf(state->gpuError, sizeof(state->gpuError), "%s", e.reason.UTF8String ?: "Metal layer update failed");
        } @finally {
            state->pendingLayerChanges = state->pendingLayerSize = state->pendingLayerVsync = NO;
        }
    }
}
static void nh_configure_layer(NHMetalState *state, int32_t width, int32_t height, int32_t vsync)
{
    @synchronized(state) {
        if (width > 0) {
            state->pendingLayerSize = YES;
            state->pendingWidth = width;
            state->pendingHeight = height;
        }
        if (vsync >= 0) { state->pendingLayerVsync = YES; state->pendingVsync = vsync; }
        if ([NSThread isMainThread]) { nh_apply_layer_configuration(state); return; }
        if (state->pendingLayerChanges) return;
        state->pendingLayerChanges = YES;
        // At most one main-queue block is outstanding. Repeated updates coalesce.
        dispatch_async(dispatch_get_main_queue(), ^{
            @autoreleasepool { nh_apply_layer_configuration(state); }
        });
    }
}

int32_t nh_metal_set_vsync(nh_metal_renderer *renderer, int32_t enabled, nh_metal_error *error)
{
    @autoreleasepool { @try {
        nh_clear_error(error);
        NHMetalState *state = nh_state(renderer);
        if (!nh_owns_thread(state) || (enabled != 0 && enabled != 1))
            return nh_fail(error, NH_METAL_STAGE_ARGUMENT, NH_METAL_INVALID, @"Invalid Metal vsync arguments");
        if (state->timing.enabled)
            @synchronized(state) { state->timing.requested_vsync = enabled; }
#if TARGET_OS_OSX
        nh_configure_layer(state, 0, 0, enabled);
#else
        // UIKit CADisplayLink owns frame pacing on iOS.
        (void)enabled;
#endif
        return NH_METAL_OK;
    } @catch (NSException *e) {
        return nh_fail(error, NH_METAL_STAGE_DRAWABLE, NH_METAL_FAILED, e.reason);
    } }
}

int32_t nh_metal_resize(nh_metal_renderer *renderer, int32_t width, int32_t height, nh_metal_error *error)
{
    @autoreleasepool { @try {
        nh_clear_error(error);
        NHMetalState *state = nh_state(renderer);
        uint64_t bytes;
        if (!nh_owns_thread(state) || !nh_metal_texture_bytes(width, height, 4, &bytes))
            return nh_fail(error, NH_METAL_STAGE_ARGUMENT, NH_METAL_INVALID, @"Invalid Metal drawable size or calling thread");
        @synchronized(state) {
            if (state->stopped) return nh_fail(error, NH_METAL_STAGE_ARGUMENT, NH_METAL_INVALID, @"Metal renderer stopped");
            nh_configure_layer(state, width, height, -1);
        }
        return NH_METAL_OK;
    } @catch (NSException *e) {
        return nh_fail(error, NH_METAL_STAGE_DRAWABLE, NH_METAL_FAILED, e.reason);
    } }
}

int32_t nh_metal_present(nh_metal_renderer *renderer, const float *clear_rgba,
    uint32_t float_count, int32_t texture_test, nh_metal_error *error)
{
    @autoreleasepool {
        NHMetalState *state = nh_state(renderer);
        BOOL reserved = NO;
        id<MTLCommandBuffer> command = nil;
        @try {
            nh_clear_error(error);
            if (!nh_owns_thread(state) || !clear_rgba || float_count != 4 || (texture_test != 0 && texture_test != 1))
                return nh_fail(error, NH_METAL_STAGE_ARGUMENT, NH_METAL_INVALID, @"Invalid Metal presentation arguments or calling thread");
            for (uint32_t i = 0; i < 4; ++i)
                if (!isfinite(clear_rgba[i]))
                    return nh_fail(error, NH_METAL_STAGE_ARGUMENT, NH_METAL_INVALID, @"Non-finite Metal clear color");
            @synchronized(state) {
                if (state->stopped)
                    return nh_fail(error, NH_METAL_STAGE_COMMAND, NH_METAL_FAILED, @"Metal renderer stopped");
                if (state->gpuError[0])
                    return nh_fail(error, NH_METAL_STAGE_COMMAND, NH_METAL_FAILED, [NSString stringWithUTF8String:state->gpuError]);
                if (state->pendingLayerChanges || !nh_metal_frame_available(state->stats.in_flight)) {
                    state->stats.skipped++;
                    return NH_METAL_SKIPPED;
                }
                state->stats.in_flight++;
                dispatch_group_enter(state->completionGroup);
                reserved = YES;
                if (state->stats.in_flight > state->stats.peak_in_flight)
                    state->stats.peak_in_flight = state->stats.in_flight;
            }
            id<CAMetalDrawable> drawable = nh_next_drawable(state);
            if (!drawable) {
                @synchronized(state) { state->stats.in_flight--; dispatch_group_leave(state->completionGroup); state->stats.skipped++; }
                reserved = NO;
                return NH_METAL_SKIPPED;
            }
            command = nh_test_fault(state, NHFaultCommand) ? nil : [state->queue commandBuffer];
            if (!command) @throw [NSException exceptionWithName:@"MetalCommand" reason:@"Cannot create command buffer" userInfo:nil];
            MTLRenderPassDescriptor *pass = [MTLRenderPassDescriptor renderPassDescriptor];
            pass.colorAttachments[0].texture = drawable.texture;
            pass.colorAttachments[0].loadAction = MTLLoadActionClear;
            pass.colorAttachments[0].storeAction = MTLStoreActionStore;
            pass.colorAttachments[0].clearColor = MTLClearColorMake(clear_rgba[0], clear_rgba[1], clear_rgba[2], clear_rgba[3]);
            id<MTLRenderCommandEncoder> encoder = [command renderCommandEncoderWithDescriptor:pass];
            if (!encoder) @throw [NSException exceptionWithName:@"MetalEncoder" reason:@"Cannot create render encoder" userInfo:nil];
            if (texture_test) {
                [encoder setRenderPipelineState:state->probePipeline];
                [encoder setFragmentTexture:state->cornerTexture atIndex:0];
                [encoder drawPrimitives:MTLPrimitiveTypeTriangle vertexStart:0 vertexCount:3];
            }
            [encoder endEncoding];
#if !TARGET_OS_SIMULATOR
            [drawable addPresentedHandler:^(id<MTLDrawable> presentedDrawable) {
                (void)presentedDrawable;
                @synchronized(state) { state->stats.presented++; }
            }];
#endif
            [command addCompletedHandler:^(id<MTLCommandBuffer> completedCommand) {
                @autoreleasepool {
                    nh_record_gpu_timing(state, completedCommand);
                    @synchronized(state) {
                        state->stats.in_flight--; dispatch_group_leave(state->completionGroup);
                        state->stats.completed++;
                        if (completedCommand.status == MTLCommandBufferStatusError && !state->gpuError[0])
                            snprintf(state->gpuError, sizeof(state->gpuError), "%s",
                                completedCommand.error.localizedDescription.UTF8String ?: "Metal command failed");
                    }
                }
            }];
            [command presentDrawable:drawable];
            [command commit];
            @synchronized(state) { state->stats.submitted++; }
            return NH_METAL_OK;
        } @catch (NSException *e) {
            // A committed buffer owns its reservation until its completion callback.
            if (reserved && (!command || command.status < MTLCommandBufferStatusCommitted))
                @synchronized(state) { state->stats.in_flight--; dispatch_group_leave(state->completionGroup); }
            return nh_fail(error, NH_METAL_STAGE_COMMAND, NH_METAL_FAILED, e.reason);
        }
    }
}

int32_t nh_metal_get_stats(nh_metal_renderer *renderer, nh_metal_stats *stats, nh_metal_error *error)
{
    @autoreleasepool { @try {
        nh_clear_error(error);
        NHMetalState *state = nh_state(renderer);
        if (!state || !stats)
            return nh_fail(error, NH_METAL_STAGE_ARGUMENT, NH_METAL_INVALID, @"Invalid Metal statistics arguments");
        @synchronized(state) { *stats = state->stats; }
        return NH_METAL_OK;
    } @catch (NSException *e) {
        return nh_fail(error, NH_METAL_STAGE_COMMAND, NH_METAL_FAILED, e.reason);
    } }
}

/* Ownership may move once, before the first resource or frame is created.
 * Layer configuration has already completed on the UI thread. */
int32_t nh_metal_detach(nh_metal_renderer *renderer, nh_metal_error *error)
{
    @autoreleasepool { @try {
        nh_clear_error(error);
        NHMetalState *state = nh_state(renderer);
        if (!state) return nh_fail(error, NH_METAL_STAGE_ARGUMENT, NH_METAL_INVALID, @"Missing Metal handle");
        @synchronized(state) {
            if (!nh_owns_thread(state) || state->ownershipTransferred || state->stopped ||
                state->nextResource || state->activeCommand || state->activeEncoder ||
                state->activeDrawable || state->targetResource || state->screenDepth ||
                state->stats.submitted || state->stats.in_flight)
                return nh_fail(error, NH_METAL_STAGE_ARGUMENT, NH_METAL_INVALID, @"Metal ownership transfer requires a pristine context");
            state->owner = nil;
            return NH_METAL_OK;
        }
    } @catch (NSException *e) {
        return nh_fail(error, NH_METAL_STAGE_COMMAND, NH_METAL_FAILED, e.reason);
    } }
}

int32_t nh_metal_adopt(nh_metal_renderer *renderer, nh_metal_error *error)
{
    @autoreleasepool { @try {
        nh_clear_error(error);
        NHMetalState *state = nh_state(renderer);
        if (!state) return nh_fail(error, NH_METAL_STAGE_ARGUMENT, NH_METAL_INVALID, @"Missing Metal handle");
        @synchronized(state) {
            if (state->owner || state->ownershipTransferred || state->stopped)
                return nh_fail(error, NH_METAL_STAGE_ARGUMENT, NH_METAL_INVALID, @"Metal adoption requires a detached context");
            state->owner = [NSThread currentThread];
            state->ownershipTransferred = YES;
            return NH_METAL_OK;
        }
    } @catch (NSException *e) {
        return nh_fail(error, NH_METAL_STAGE_COMMAND, NH_METAL_FAILED, e.reason);
    } }
}

int32_t nh_metal_destroy(nh_metal_renderer **renderer, nh_metal_error *error)
{
    @autoreleasepool { @try {
        nh_clear_error(error);
        if (!renderer) return nh_fail(error, NH_METAL_STAGE_ARGUMENT, NH_METAL_INVALID, @"Missing Metal handle owner");
        if (!*renderer) return NH_METAL_OK;
        NHMetalState *state = nh_state(*renderer);
        if (!nh_owns_thread(state) && !(state->owner == nil && state->creationOwner == [NSThread currentThread]))
            return nh_fail(error, NH_METAL_STAGE_ARGUMENT, NH_METAL_INVALID, @"Metal destruction requires the owning thread");
        nh_abort_frame(state);
        *renderer = NULL;
        @synchronized(state) { state->stopped = YES; }
        // Completion callbacks hold state and resources until GPU work finishes.
        CFRelease((__bridge CFTypeRef)state);
        return NH_METAL_OK;
    } @catch (NSException *e) {
        return nh_fail(error, NH_METAL_STAGE_COMMAND, NH_METAL_FAILED, e.reason);
    } }
}

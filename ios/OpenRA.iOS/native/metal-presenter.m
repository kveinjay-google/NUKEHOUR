// Present OpenRA's OpenGL ES composite through Metal using shared IOSurfaces.
// The engine keeps its renderer; only the obsolete EAGL display queue is replaced.
#import <UIKit/UIKit.h>
#import <QuartzCore/CAMetalLayer.h>
#import <Metal/Metal.h>
#import <CoreVideo/CoreVideo.h>
#import <OpenGLES/ES3/gl.h>
#import <OpenGLES/ES2/glext.h>
#import <objc/runtime.h>
#include "metal-frame-policy.h"

// Weak ownership: SDL remains responsible for the actual presenter lifetime.
static NSHashTable *activePresenters;

@interface OpenRAFrameSlot : NSObject {
@public
    CVPixelBufferRef pixelBuffer;
    CVOpenGLESTextureRef glTexture;
    CVMetalTextureRef metalTexture;
    GLuint framebuffer;
    GLuint depth;
}
@property(nonatomic, strong) id<MTLCommandBuffer> pending;
@end

@implementation OpenRAFrameSlot
- (void)dealloc
{
    [_pending waitUntilCompleted];
    if (framebuffer) glDeleteFramebuffers(1, &framebuffer);
    if (depth) glDeleteRenderbuffers(1, &depth);
    if (glTexture) CFRelease(glTexture);
    if (metalTexture) CFRelease(metalTexture);
    if (pixelBuffer) CFRelease(pixelBuffer);
}
@end

@interface OpenRAMetalPresenter : NSObject {
    CVOpenGLESTextureCacheRef glCache;
    CVMetalTextureCacheRef metalCache;
    NSMutableArray<OpenRAFrameSlot *> *slots;
    NSUInteger slotIndex;
    int width, height;
    CFTimeInterval sampleStart;
    NSUInteger presentedFrames;
    CFTimeInterval workSampleStart;
    double handoffMilliseconds, drawableWaitMilliseconds;
    NSUInteger workFrames;
}
@property(nonatomic, strong) EAGLContext *context;
@property(nonatomic, strong) CAMetalLayer *layer;
@property(nonatomic, strong) id<MTLCommandQueue> queue;
@property(nonatomic, strong) id<MTLRenderPipelineState> pipeline;
- (instancetype)initWithView:(UIView *)view;
- (BOOL)resizeForView:(UIView *)view width:(int)w height:(int)h;
- (GLuint)framebuffer;
- (void)present;
- (int)frameReadiness;
@end

@implementation OpenRAMetalPresenter
- (instancetype)initWithView:(UIView *)view
{
    if (!(self = [super init])) return nil;
    _context = [EAGLContext currentContext];
    id<MTLDevice> device = MTLCreateSystemDefaultDevice();
    if (!device || !_context) return nil;
    _queue = [device newCommandQueue];
    _layer = [CAMetalLayer layer];
    _layer.device = device;
    _layer.pixelFormat = MTLPixelFormatBGRA8Unorm;
    _layer.framebufferOnly = YES;
    _layer.opaque = YES;
    _layer.maximumDrawableCount = 3;
    _layer.presentsWithTransaction = NO;
    _layer.allowsNextDrawableTimeout = YES;
    _layer.actions = @{ @"bounds": [NSNull null], @"position": [NSNull null], @"contents": [NSNull null] };

    // Metal's texture origin is top-left; OpenGL's final composite is bottom-left.
    NSString *source = @"#include <metal_stdlib>\nusing namespace metal;\n"
        "struct V { float4 p [[position]]; float2 uv; };\n"
        "vertex V screenVertex(uint n [[vertex_id]]) {\n"
        "float2 p[3] = {float2(-1,-1),float2(3,-1),float2(-1,3)};\n"
        "V v; v.p=float4(p[n],0,1); v.uv=(p[n]+1)*0.5; return v; }\n"
        "fragment float4 screenFragment(V v [[stage_in]], texture2d<float> t [[texture(0)]]) {\n"
        "constexpr sampler s(coord::normalized,address::clamp_to_edge,filter::nearest);\n"
        "return float4(t.sample(s,v.uv).rgb,1); }\n";
    NSError *error = nil;
    id<MTLLibrary> library = [device newLibraryWithSource:source options:nil error:&error];
    if (!library) {
        NSLog(@"OpenRA Metal presenter shader failed: %@", error);
        return nil;
    }
    MTLRenderPipelineDescriptor *descriptor = [MTLRenderPipelineDescriptor new];
    descriptor.vertexFunction = [library newFunctionWithName:@"screenVertex"];
    descriptor.fragmentFunction = [library newFunctionWithName:@"screenFragment"];
    descriptor.colorAttachments[0].pixelFormat = _layer.pixelFormat;
    _pipeline = [device newRenderPipelineStateWithDescriptor:descriptor error:&error];
    if (!_pipeline || !_queue) {
        NSLog(@"OpenRA Metal presenter initialization failed: %@", error);
        return nil;
    }
    if (CVOpenGLESTextureCacheCreate(kCFAllocatorDefault, NULL, _context, NULL, &glCache) != kCVReturnSuccess ||
        CVMetalTextureCacheCreate(kCFAllocatorDefault, NULL, device, NULL, &metalCache) != kCVReturnSuccess)
        return nil;
    [view.layer addSublayer:_layer];
    if (!activePresenters) activePresenters = [NSHashTable weakObjectsHashTable];
    [activePresenters addObject:self];
    NSLog(@"OpenRA Metal presenter initialized: %@", device.name);
    NSLog(@"OpenRA Metal frame policy: reusable-slot-v1");
    return self;
}

- (BOOL)resizeForView:(UIView *)view width:(int)w height:(int)h
{
    if (w <= 0 || h <= 0) return NO;
    if (!CGRectEqualToRect(_layer.frame, view.bounds)) _layer.frame = view.bounds;
    if (_layer.contentsScale != view.contentScaleFactor) _layer.contentsScale = view.contentScaleFactor;
    if (w == width && h == height) return YES;
    glFinish();
    for (OpenRAFrameSlot *slot in slots) [slot.pending waitUntilCompleted];
    slots = nil;
    CVOpenGLESTextureCacheFlush(glCache, 0);
    CVMetalTextureCacheFlush(metalCache, 0);
    NSMutableArray *newSlots = [NSMutableArray arrayWithCapacity:3];
    GLint previousFramebuffer, previousRenderbuffer, previousTexture;
    glGetIntegerv(GL_FRAMEBUFFER_BINDING, &previousFramebuffer);
    glGetIntegerv(GL_RENDERBUFFER_BINDING, &previousRenderbuffer);
    glGetIntegerv(GL_TEXTURE_BINDING_2D, &previousTexture);
    NSDictionary *attributes = @{
        (id)kCVPixelBufferIOSurfacePropertiesKey: @{},
        (id)kCVPixelBufferOpenGLESCompatibilityKey: @YES,
        (id)kCVPixelBufferIOSurfaceOpenGLESFBOCompatibilityKey: @YES,
        (id)kCVPixelBufferMetalCompatibilityKey: @YES
    };
    BOOL success = YES;
    for (int i = 0; i < 3; i++) {
        OpenRAFrameSlot *slot = [OpenRAFrameSlot new];
        CVReturn result = CVPixelBufferCreate(kCFAllocatorDefault, w, h, kCVPixelFormatType_32BGRA,
            (__bridge CFDictionaryRef)attributes, &slot->pixelBuffer);
        if (result == kCVReturnSuccess)
            result = CVOpenGLESTextureCacheCreateTextureFromImage(kCFAllocatorDefault, glCache,
                slot->pixelBuffer, NULL, GL_TEXTURE_2D, GL_RGBA, w, h, GL_BGRA_EXT, GL_UNSIGNED_BYTE, 0, &slot->glTexture);
        if (result == kCVReturnSuccess)
            result = CVMetalTextureCacheCreateTextureFromImage(kCFAllocatorDefault, metalCache,
                slot->pixelBuffer, NULL, MTLPixelFormatBGRA8Unorm, w, h, 0, &slot->metalTexture);
        if (result != kCVReturnSuccess) {
            NSLog(@"OpenRA Metal shared surface failed: %d (%dx%d)", result, w, h);
            success = NO;
            break;
        }
        glBindTexture(GL_TEXTURE_2D, CVOpenGLESTextureGetName(slot->glTexture));
        glTexParameteri(GL_TEXTURE_2D, GL_TEXTURE_MIN_FILTER, GL_NEAREST);
        glTexParameteri(GL_TEXTURE_2D, GL_TEXTURE_MAG_FILTER, GL_NEAREST);
        glTexParameteri(GL_TEXTURE_2D, GL_TEXTURE_WRAP_S, GL_CLAMP_TO_EDGE);
        glTexParameteri(GL_TEXTURE_2D, GL_TEXTURE_WRAP_T, GL_CLAMP_TO_EDGE);
        glGenFramebuffers(1, &slot->framebuffer);
        glBindFramebuffer(GL_FRAMEBUFFER, slot->framebuffer);
        glFramebufferTexture2D(GL_FRAMEBUFFER, GL_COLOR_ATTACHMENT0, GL_TEXTURE_2D,
            CVOpenGLESTextureGetName(slot->glTexture), 0);
        glGenRenderbuffers(1, &slot->depth);
        glBindRenderbuffer(GL_RENDERBUFFER, slot->depth);
        glRenderbufferStorage(GL_RENDERBUFFER, GL_DEPTH_COMPONENT24, w, h);
        glFramebufferRenderbuffer(GL_FRAMEBUFFER, GL_DEPTH_ATTACHMENT, GL_RENDERBUFFER, slot->depth);
        if (glCheckFramebufferStatus(GL_FRAMEBUFFER) != GL_FRAMEBUFFER_COMPLETE) {
            NSLog(@"OpenRA Metal shared framebuffer incomplete");
            success = NO;
            break;
        }
        [newSlots addObject:slot];
    }
    glBindFramebuffer(GL_FRAMEBUFFER, previousFramebuffer);
    glBindRenderbuffer(GL_RENDERBUFFER, previousRenderbuffer);
    glBindTexture(GL_TEXTURE_2D, previousTexture);
    if (!success) return NO;
    slots = newSlots;
    slotIndex = 0;
    width = w;
    height = h;
    _layer.drawableSize = CGSizeMake(w, h);
    return YES;
}

- (int)frameReadiness
{
    // Keep three frames in flight. Only the next reusable surface needs to be
    // ready during normal rendering; polling the entire ring serializes it.
    int states[3];
    unsigned i = 0;
    for (OpenRAFrameSlot *slot in slots) {
        id<MTLCommandBuffer> command = slot.pending;
        states[i++] = !command ? OpenRAFrameEmpty :
            command.status == MTLCommandBufferStatusError ? OpenRAFrameError :
            command.status == MTLCommandBufferStatusCompleted ? OpenRAFrameCompleted : OpenRAFramePending;
    }
    BOOL resizing = _layer.superlayer && !CGRectEqualToRect(_layer.frame, _layer.superlayer.bounds);
    return OpenRAFrameRingReady(states, i, (unsigned)slotIndex, resizing);
}

- (GLuint)framebuffer
{
    if (!slots.count) return 0;
    OpenRAFrameSlot *slot = slots[slotIndex];
    // Never overwrite an IOSurface while Metal is still sampling it.
    [slot.pending waitUntilCompleted];
    slot.pending = nil;
    return slot->framebuffer;
}

- (void)present
{
    if (!slots.count) return;
    OpenRAFrameSlot *slot = slots[slotIndex];
    // Separate GL and Metal command queues require an explicit handoff.
    const BOOL diagnostics = getenv("OPENRA_IOS_REFRESH_DIAGNOSTICS") != NULL;
    CFTimeInterval started = diagnostics ? CACurrentMediaTime() : 0;
    glFinish();
    CFTimeInterval handedOff = diagnostics ? CACurrentMediaTime() : 0;
    id<CAMetalDrawable> drawable = [_layer nextDrawable];
    if (diagnostics) {
        CFTimeInterval ready = CACurrentMediaTime();
        handoffMilliseconds += (handedOff - started) * 1000;
        drawableWaitMilliseconds += (ready - handedOff) * 1000;
        workFrames++;
        if (workSampleStart == 0) workSampleStart = started;
        if (ready - workSampleStart >= 2) {
            NSLog(@"OpenRA Metal work: GL handoff %.2f ms, drawable wait %.2f ms, thermal=%ld, lowPower=%d",
                handoffMilliseconds / workFrames, drawableWaitMilliseconds / workFrames,
                (long)NSProcessInfo.processInfo.thermalState, NSProcessInfo.processInfo.lowPowerModeEnabled);
            workSampleStart = ready;
            handoffMilliseconds = drawableWaitMilliseconds = 0;
            workFrames = 0;
        }
    }
    if (!drawable) return;
    id<MTLCommandBuffer> command = [_queue commandBuffer];
    MTLRenderPassDescriptor *pass = [MTLRenderPassDescriptor renderPassDescriptor];
    pass.colorAttachments[0].texture = drawable.texture;
    pass.colorAttachments[0].loadAction = MTLLoadActionDontCare;
    pass.colorAttachments[0].storeAction = MTLStoreActionStore;
    id<MTLRenderCommandEncoder> encoder = [command renderCommandEncoderWithDescriptor:pass];
    [encoder setRenderPipelineState:_pipeline];
    [encoder setFragmentTexture:CVMetalTextureGetTexture(slot->metalTexture) atIndex:0];
    [encoder drawPrimitives:MTLPrimitiveTypeTriangle vertexStart:0 vertexCount:3];
    [encoder endEncoding];
#if !TARGET_OS_SIMULATOR
    if (diagnostics) {
        __weak OpenRAMetalPresenter *weakSelf = self;
        [drawable addPresentedHandler:^(id<MTLDrawable> shown) {
            OpenRAMetalPresenter *owner = weakSelf;
            if (!owner || shown.presentedTime <= 0) return;
            @synchronized (owner) {
                if (owner->sampleStart == 0) owner->sampleStart = shown.presentedTime;
                else owner->presentedFrames++;
                double elapsed = shown.presentedTime - owner->sampleStart;
                if (elapsed >= 2) {
                    NSLog(@"OpenRA Metal actual presentation: %.1f FPS", owner->presentedFrames / elapsed);
                    owner->sampleStart = shown.presentedTime;
                    owner->presentedFrames = 0;
                }
            }
        }];
    }
#endif
    [command presentDrawable:drawable];
    [command commit];
    slot.pending = command;
    slotIndex = (slotIndex + 1) % slots.count;
}

- (void)dealloc
{
    EAGLContext *previous = [EAGLContext currentContext];
    [EAGLContext setCurrentContext:_context];
    glFinish();
    slots = nil;
    if (glCache) CFRelease(glCache);
    if (metalCache) CFRelease(metalCache);
    [_layer removeFromSuperlayer];
    [EAGLContext setCurrentContext:previous];
}
@end

static char presenterKey;

int OpenRA_iOS_MetalFrameReady(void)
{
    if (UIApplication.sharedApplication.applicationState != UIApplicationStateActive) return 0;
    for (OpenRAMetalPresenter *presenter in activePresenters) {
        int readiness = [presenter frameReadiness];
        if (readiness != 1) return readiness;
    }
    return 1;
}

static BOOL OpenRAMetalEnabled(void)
{
    const char *mode = getenv("OPENRA_IOS_PRESENT_MODE");
    return !mode || strcmp(mode, "legacy") != 0;
}

unsigned int OpenRA_MetalDrawableFramebuffer(UIView *view, int width, int height, unsigned int fallback)
{
    if (!OpenRAMetalEnabled() || !view) return fallback;
    OpenRAMetalPresenter *presenter = objc_getAssociatedObject(view, &presenterKey);
    if (!presenter) {
        presenter = [[OpenRAMetalPresenter alloc] initWithView:view];
        if (!presenter) return fallback;
        objc_setAssociatedObject(view, &presenterKey, presenter, OBJC_ASSOCIATION_RETAIN_NONATOMIC);
    }
    if (![presenter resizeForView:view width:width height:height]) {
        objc_setAssociatedObject(view, &presenterKey, nil, OBJC_ASSOCIATION_RETAIN_NONATOMIC);
        return fallback;
    }
    return [presenter framebuffer];
}

BOOL OpenRA_MetalPresent(UIView *view)
{
    OpenRAMetalPresenter *presenter = objc_getAssociatedObject(view, &presenterKey);
    if (!presenter) return NO;
    [presenter present];
    return YES;
}

void OpenRA_MetalDestroy(UIView *view)
{
    objc_setAssociatedObject(view, &presenterKey, nil, OBJC_ASSOCIATION_RETAIN_NONATOMIC);
}

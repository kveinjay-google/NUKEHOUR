// Local macOS menu preview only. Calls for a session must be serialized.
// Frames are tightly packed, top-to-bottom BGRA; no audio is decoded.
#import <AVFoundation/AVFoundation.h>
#import <CoreVideo/CoreVideo.h>
#include <math.h>
#include <stdint.h>
#include <string.h>

@interface NHMenuVideo : NSObject
@property(nonatomic, strong) AVURLAsset *asset;
@property(nonatomic, strong) AVAssetTrack *track;
@property(nonatomic, strong) AVAssetReader *reader;
@property(nonatomic, strong) AVAssetReaderTrackOutput *output;
@property(nonatomic) int width;
@property(nonatomic) int height;
- (BOOL)restart;
@end

@implementation NHMenuVideo
- (BOOL)restart
{
    [self.reader cancelReading];
    self.output = nil;
    self.reader = nil;
    NSError *error = nil;
    AVAssetReader *reader = [[AVAssetReader alloc] initWithAsset:self.asset error:&error];
    if (!reader)
        return NO;

    NSDictionary *settings = @{
        (id)kCVPixelBufferPixelFormatTypeKey: @(kCVPixelFormatType_32BGRA),
        (id)kCVPixelBufferWidthKey: @(self.width),
        (id)kCVPixelBufferHeightKey: @(self.height)
    };
    AVAssetReaderTrackOutput *output = [[AVAssetReaderTrackOutput alloc]
        initWithTrack:self.track outputSettings:settings];
    output.alwaysCopiesSampleData = NO;
    if (![reader canAddOutput:output])
        return NO;
    [reader addOutput:output];
    if (![reader startReading])
        return NO;
    self.reader = reader;
    self.output = output;
    return YES;
}
@end

__attribute__((visibility("default")))
void *nh_video_open(const char *path, int *width, int *height, double *fps, double *duration)
{
    @autoreleasepool {
        if (width) *width = 0;
        if (height) *height = 0;
        if (fps) *fps = 0;
        if (duration) *duration = 0;
        if (!path || !width || !height || !fps || !duration)
            return NULL;
        NSString *file = [NSString stringWithUTF8String:path];
        BOOL directory = NO;
        if (!file.length || ![[NSFileManager defaultManager] fileExistsAtPath:file isDirectory:&directory] || directory)
            return NULL;
        NHMenuVideo *session = [NHMenuVideo new];
        session.asset = [AVURLAsset URLAssetWithURL:[NSURL fileURLWithPath:file] options:nil];
        session.track = [session.asset tracksWithMediaType:AVMediaTypeVideo].firstObject;
        if (!session.track)
            return NULL;
        CGSize size = session.track.naturalSize;
        double rate = session.track.nominalFrameRate;
        double seconds = CMTimeGetSeconds(session.asset.duration);
        if (!isfinite(size.width) || !isfinite(size.height) || size.width < 1 || size.height < 1 ||
            size.width > 1920 || size.height > 1080 || floor(size.width) != size.width || floor(size.height) != size.height ||
            !isfinite(rate) || rate <= 0 || rate > 240 || !isfinite(seconds) || seconds <= 0)
            return NULL;
        session.width = (int)size.width;
        session.height = (int)size.height;
        if (![session restart])
            return NULL;
        *width = session.width;
        *height = session.height;
        *fps = rate;
        *duration = seconds;
        return (__bridge_retained void *)session;
    }
}

__attribute__((visibility("default")))
int nh_video_read(void *handle, uint8_t *output, int capacity)
{
    @autoreleasepool {
        if (!handle || !output)
            return -1;
        NHMenuVideo *session = (__bridge NHMenuVideo *)handle;
        size_t rowBytes = (size_t)session.width * 4;
        size_t required = rowBytes * (size_t)session.height;
        if (capacity < 0 || (size_t)capacity < required || !session.reader)
            return -1;
        if (session.reader.status == AVAssetReaderStatusCompleted)
            return 0;
        if (session.reader.status != AVAssetReaderStatusReading)
            return -1;
        CMSampleBufferRef sample = [session.output copyNextSampleBuffer];
        if (!sample)
            return session.reader.status == AVAssetReaderStatusCompleted ? 0 : -1;
        CVPixelBufferRef pixels = CMSampleBufferGetImageBuffer(sample);
        if (!pixels || CVPixelBufferGetWidth(pixels) != (size_t)session.width ||
            CVPixelBufferGetHeight(pixels) != (size_t)session.height ||
            CVPixelBufferGetPixelFormatType(pixels) != kCVPixelFormatType_32BGRA ||
            CVPixelBufferLockBaseAddress(pixels, kCVPixelBufferLock_ReadOnly) != kCVReturnSuccess) {
            CFRelease(sample);
            return -1;
        }
        const uint8_t *base = CVPixelBufferGetBaseAddress(pixels);
        size_t stride = CVPixelBufferGetBytesPerRow(pixels);
        int result = -1;
        if (base && stride >= rowBytes) {
            for (int y = 0; y < session.height; y++)
                memcpy(output + (size_t)y * rowBytes, base + (size_t)y * stride, rowBytes);
            result = 1;
        }
        CVPixelBufferUnlockBaseAddress(pixels, kCVPixelBufferLock_ReadOnly);
        CFRelease(sample);
        return result;
    }
}

__attribute__((visibility("default")))
int nh_video_rewind(void *handle)
{
    @autoreleasepool {
        if (!handle)
            return -1;
        NHMenuVideo *session = (__bridge NHMenuVideo *)handle;
        return [session restart] ? 1 : -1;
    }
}

__attribute__((visibility("default")))
void nh_video_close(void *handle)
{
    @autoreleasepool {
        if (!handle)
            return;
        NHMenuVideo *session = (__bridge_transfer NHMenuVideo *)handle;
        [session.reader cancelReading];
    }
}

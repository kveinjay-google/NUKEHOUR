#ifndef NH_METAL_FRAME_LIMITS_H
#define NH_METAL_FRAME_LIMITS_H
#include <stdint.h>

#define NH_METAL_MAX_IN_FLIGHT 3u
#define NH_METAL_MAX_TEXTURE_DIMENSION 16384
/* Initial conservative allocation ceiling; phase-0 measurements may lower it. */
#define NH_METAL_MAX_TEXTURE_BYTES (UINT64_C(256) * 1024 * 1024)

static inline int nh_metal_frame_available(uint32_t in_flight)
{
    return in_flight < NH_METAL_MAX_IN_FLIGHT;
}

/* A skipped frame remains skipped even if a GPU slot opens mid-frame. The
 * caller resets the latch only at the frame's Submit boundary. */
static inline int nh_metal_frame_gate(uint32_t in_flight, int32_t *skipped)
{
    if (!skipped || *skipped) return 0;
    if (!nh_metal_frame_available(in_flight)) { *skipped = 1; return 0; }
    return 1;
}

static inline int nh_metal_texture_bytes(int32_t width, int32_t height,
    int32_t bytes_per_pixel, uint64_t *bytes)
{
    if (!bytes || width <= 0 || height <= 0 ||
        width > NH_METAL_MAX_TEXTURE_DIMENSION || height > NH_METAL_MAX_TEXTURE_DIMENSION ||
        (bytes_per_pixel != 4 && bytes_per_pixel != 8))
        return 0;
    uint64_t requested = (uint64_t)width * (uint64_t)height * (uint64_t)bytes_per_pixel;
    if (requested > NH_METAL_MAX_TEXTURE_BYTES)
        return 0;
    *bytes = requested;
    return 1;
}
#endif

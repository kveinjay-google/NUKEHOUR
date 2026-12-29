#ifndef NH_METAL_RENDERER_H
#define NH_METAL_RENDERER_H
#include <stdint.h>
#ifdef __cplusplus
extern "C" {
#endif

#define NH_METAL_ABI_VERSION 1u
#define NH_METAL_EXPORT __attribute__((used, visibility("default")))
/* Handles are owned by one rendering thread. Completion handlers retain their
 * own Objective-C state; destroy never blocks the UIKit thread for the GPU. */
typedef struct nh_metal_renderer nh_metal_renderer;
typedef enum nh_metal_status {
    NH_METAL_OK = 0,
    NH_METAL_SKIPPED = 1,
    NH_METAL_INVALID = -1,
    NH_METAL_UNAVAILABLE = -2,
    NH_METAL_FAILED = -3
} nh_metal_status;
typedef enum nh_metal_stage {
    NH_METAL_STAGE_NONE = 0,
    NH_METAL_STAGE_ARGUMENT = 1,
    NH_METAL_STAGE_DEVICE = 2,
    NH_METAL_STAGE_LIBRARY = 3,
    NH_METAL_STAGE_PIPELINE = 4,
    NH_METAL_STAGE_DRAWABLE = 5,
    NH_METAL_STAGE_COMMAND = 6
} nh_metal_stage;

typedef struct nh_metal_error {
    int32_t stage;
    char message[508];
} nh_metal_error;

typedef struct nh_metal_stats {
    uint64_t submitted;
    uint64_t completed;
    uint64_t presented;
    uint64_t skipped;
    uint32_t in_flight;
    uint32_t peak_in_flight;
} nh_metal_stats;

/* Optional cumulative diagnostics. Peak fields are lifetime maxima. Layer
 * properties are sampled on the UI thread; display_sync_enabled=-1 on iOS. */
typedef struct nh_metal_timing_stats {
    uint64_t drawable_calls, drawable_unavailable;
    uint64_t gpu_completed_commands, gpu_timed_commands;
    double drawable_wait_seconds, drawable_peak_wait_seconds;
    double gpu_seconds, gpu_peak_seconds;
    int32_t enabled, requested_vsync, display_sync_enabled;
    int32_t presents_with_transaction, maximum_drawable_count, layer_properties_valid;
} nh_metal_timing_stats;

/* One draw packet, with no managed pointers retained past the call. */
typedef struct nh_metal_draw {
    uint64_t vertices;
    uint64_t indices;
    uint64_t textures[10];
    float constants[128];
    int32_t program;
    int32_t blend;
    int32_t primitive;
    int32_t first;
    int32_t count;
    int32_t index_offset;
    int32_t depth_enabled;
    int32_t scissor_enabled;
    int32_t scissor_x, scissor_y, scissor_width, scissor_height;
    uint32_t linear_samplers;
} nh_metal_draw;

/* target=0 selects the drawable. clear_flags bits are color=1 and depth=2. */
NH_METAL_EXPORT int32_t nh_metal_target(nh_metal_renderer *renderer, uint64_t target,
    uint32_t clear_flags, const float *clear_rgba, uint32_t float_count, nh_metal_error *error);
NH_METAL_EXPORT int32_t nh_metal_draw_batch(nh_metal_renderer *renderer, const nh_metal_draw *draw,
    uint32_t packet_size, nh_metal_error *error);
NH_METAL_EXPORT int32_t nh_metal_submit(nh_metal_renderer *renderer, nh_metal_error *error);
NH_METAL_EXPORT int32_t nh_metal_texture_copy(nh_metal_renderer *renderer, uint64_t *identifier,
    int32_t x, int32_t y, int32_t width, int32_t height, nh_metal_error *error);
NH_METAL_EXPORT int32_t nh_metal_texture_read(nh_metal_renderer *renderer, uint64_t identifier,
    uint8_t *data, uint64_t data_length, nh_metal_error *error);

NH_METAL_EXPORT int32_t nh_metal_available(uint32_t abi_version, nh_metal_error *error);
NH_METAL_EXPORT int32_t nh_metal_create(uint32_t abi_version, void *ca_metal_layer,
    const uint8_t *metallib_path, uint32_t path_length,
    nh_metal_renderer **renderer, nh_metal_error *error);
/* One-time pristine-context handoff after UI-thread layer initialization.
 * A detached context can be destroyed by its creation thread on failure. */
NH_METAL_EXPORT int32_t nh_metal_detach(nh_metal_renderer *renderer, nh_metal_error *error);
NH_METAL_EXPORT int32_t nh_metal_adopt(nh_metal_renderer *renderer, nh_metal_error *error);
/* format is bytes per pixel, 4 = BGRA8 and 8 = RGBA16Float.
 * data=NULL creates an uninitialized render target. Updates atomically replace
 * the allocation while preserving the token, so in-flight reads stay valid. */
NH_METAL_EXPORT int32_t nh_metal_texture_set(nh_metal_renderer *renderer, uint64_t *identifier,
    int32_t width, int32_t height, int32_t format, const void *data, uint64_t data_length,
    nh_metal_error *error);
NH_METAL_EXPORT int32_t nh_metal_buffer_set(nh_metal_renderer *renderer, uint64_t *identifier,
    const void *data, uint64_t length, nh_metal_error *error);
NH_METAL_EXPORT int32_t nh_metal_resource_release(nh_metal_renderer *renderer, uint64_t *identifier, nh_metal_error *error);
NH_METAL_EXPORT int32_t nh_metal_resource_stats(nh_metal_renderer *renderer, uint64_t *bytes,
    uint32_t *allocations, uint32_t *handles, nh_metal_error *error);
NH_METAL_EXPORT int32_t nh_metal_frame_ready(nh_metal_renderer *renderer, nh_metal_error *error);
NH_METAL_EXPORT int32_t nh_metal_set_vsync(nh_metal_renderer *renderer, int32_t enabled, nh_metal_error *error);
NH_METAL_EXPORT int32_t nh_metal_resize(nh_metal_renderer *renderer, int32_t width, int32_t height, nh_metal_error *error);
/* clear_rgba must contain exactly 4 finite floats. texture_test uses a real
 * BGRA8 2x2 corner texture and the separately compiled MSL probe pipeline. */
NH_METAL_EXPORT int32_t nh_metal_present(nh_metal_renderer *renderer, const float *clear_rgba,
    uint32_t float_count, int32_t texture_test, nh_metal_error *error);
NH_METAL_EXPORT int32_t nh_metal_get_stats(nh_metal_renderer *renderer, nh_metal_stats *stats, nh_metal_error *error);
NH_METAL_EXPORT int32_t nh_metal_get_timing_stats(nh_metal_renderer *renderer,
    uint32_t stats_size, nh_metal_timing_stats *stats, nh_metal_error *error);
/* Sets *renderer to NULL before releasing ownership. Safe to repeat. */
NH_METAL_EXPORT int32_t nh_metal_destroy(nh_metal_renderer **renderer, nh_metal_error *error);

#ifdef __cplusplus
}
#endif
#endif

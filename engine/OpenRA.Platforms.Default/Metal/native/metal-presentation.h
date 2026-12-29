#ifndef NH_METAL_PRESENTATION_H
#define NH_METAL_PRESENTATION_H
#include <math.h>
#include <stdint.h>

// Private, zero-initialized state. The caller serializes callbacks per renderer.
typedef struct {
    double start, last;
    uint32_t intervals, invalid;
} nh_metal_presentation_window;

// Use the same two-second interval convention as the iOS GL presenter.
// A zero timestamp denotes a drawable that never reached the screen.
static inline double nh_metal_record_presentation(nh_metal_presentation_window *window, double time)
{
    if (time == 0)
        return 0;
    if (!isfinite(time) || time <= window->last) {
        window->invalid++;
        return 0;
    }

    window->last = time;
    if (window->start == 0) {
        window->start = time;
        return 0;
    }

    window->intervals++;
    double elapsed = time - window->start;
    if (elapsed < 2)
        return 0;

    double fps = window->intervals / elapsed;
    window->start = time;
    window->intervals = 0;
    return fps;
}
#endif

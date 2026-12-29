#ifndef OPENRA_METAL_FRAME_POLICY_H
#define OPENRA_METAL_FRAME_POLICY_H

enum OpenRAFrameState {
    OpenRAFrameEmpty,
    OpenRAFramePending,
    OpenRAFrameCompleted,
    OpenRAFrameError
};

/* Poll all errors, but only gate the surface we are about to reuse.
 * Draining the whole ring is required only when replacing its surfaces. */
static inline int OpenRAFrameRingReady(const int *states, unsigned count,
                                      unsigned next, int draining)
{
    if (!count) return 1;
    if (next >= count) return 0;
    int pending = 0;
    for (unsigned i = 0; i < count; i++) {
        if (states[i] == OpenRAFrameError) return -1;
        if ((draining || i == next) && states[i] == OpenRAFramePending)
            pending = 1;
    }
    return pending ? 0 : 1;
}

#endif

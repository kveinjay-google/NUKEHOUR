/* Diagnostics preserve the acquisition, submission and completion paths. */
static void nh_record_layer_timing(NHMetalState *state)
{
    if (!state->timing.enabled) return;
    // Callers already run on the UI thread under the state lock or at creation.
    @try {
        int32_t displaySync = -1;
#if TARGET_OS_OSX
        displaySync = state->layer.displaySyncEnabled ? 1 : 0;
#endif
        int32_t transaction = state->layer.presentsWithTransaction ? 1 : 0;
        int32_t drawableCount = (int32_t)state->layer.maximumDrawableCount;
        state->timing.display_sync_enabled = displaySync;
        state->timing.presents_with_transaction = transaction;
        state->timing.maximum_drawable_count = drawableCount;
        state->timing.layer_properties_valid = 1;
    } @catch (NSException *exception) {
        state->timing.layer_properties_valid = 0;
        (void)exception;
    }
}

static id<CAMetalDrawable> nh_next_drawable(NHMetalState *state)
{
    if (!state->timing.enabled) return [state->layer nextDrawable];
    CFTimeInterval start = CACurrentMediaTime();
    id<CAMetalDrawable> drawable = nil;
    @try {
        drawable = [state->layer nextDrawable];
        return drawable;
    } @finally {
        double elapsed = MAX(0, CACurrentMediaTime() - start);
        @synchronized(state) {
            state->timing.drawable_calls++;
            if (!drawable) state->timing.drawable_unavailable++;
            state->timing.drawable_wait_seconds += elapsed;
            state->timing.drawable_peak_wait_seconds = MAX(state->timing.drawable_peak_wait_seconds, elapsed);
        }
    }
}

static void nh_record_gpu_timing(NHMetalState *state, id<MTLCommandBuffer> command)
{
    if (!state->timing.enabled) return;
    double elapsed = 0;
    BOOL valid = NO;
    @try {
        CFTimeInterval start = command.GPUStartTime, end = command.GPUEndTime;
        valid = isfinite(start) && isfinite(end) && start > 0 && end > start;
        if (valid) elapsed = end - start;
    } @catch (NSException *exception) {
        // Optional timestamp availability cannot change completion ownership.
        (void)exception;
    }
    @synchronized(state) {
        state->timing.gpu_completed_commands++;
        if (valid) {
            state->timing.gpu_timed_commands++;
            state->timing.gpu_seconds += elapsed;
            state->timing.gpu_peak_seconds = MAX(state->timing.gpu_peak_seconds, elapsed);
        }
    }
}

int32_t nh_metal_get_timing_stats(nh_metal_renderer *renderer, uint32_t stats_size,
    nh_metal_timing_stats *stats, nh_metal_error *error)
{
    @autoreleasepool { @try {
        nh_clear_error(error);
        NHMetalState *state = nh_state(renderer);
        if (!nh_owns_thread(state) || !stats || stats_size != sizeof(*stats))
            return nh_fail(error, NH_METAL_STAGE_ARGUMENT, NH_METAL_INVALID, @"Invalid Metal timing statistics arguments");
        @synchronized(state) { *stats = state->timing; }
        return NH_METAL_OK;
    } @catch (NSException *exception) {
        return nh_fail(error, NH_METAL_STAGE_COMMAND, NH_METAL_FAILED, exception.reason);
    } }
}

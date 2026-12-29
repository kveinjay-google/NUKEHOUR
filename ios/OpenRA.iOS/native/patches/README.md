# iOS SDL patches

The patches in this directory record the local SDL UIKit changes included in
both `ios-arm64/libSDL2.a` and `iossimulator-arm64/libSDL2.a`.

`SDL_uikitopengles-openra-drawable.patch` records the two NUKE HOUR exports
used by `libSDL2-platform-stubs.a` to obtain the active EAGL framebuffer and
its post-layout backing dimensions. It also rebinds UIKit's drawable
framebuffer when making the context current and its drawable renderbuffer
before presenting. These changes were previously present only inside the
prebuilt archives, which made a clean SDL rebuild incomplete and caused
`GL_INVALID_OPERATION` after the first swap when rebuilt from upstream SDL.
On 3x ProMotion phones it also caps the OpenGL ES backing store at 2x: the UI
remains Retina-sharp while the drawable fill workload drops by more than half.
Two-scale iPads are unchanged.

The patch attaches SDL's window to the active `UIWindowScene` and sizes it from
the scene coordinate space. This prevents iPadOS from creating a detached
compatibility window and keeps rendering and touch coordinates aligned in
full-screen and windowed multitasking modes.

`SDL_uikitviewcontroller-promotion.patch` requests an explicit iOS 15+
`preferredFrameRateRange` on ProMotion devices. SDL's older
`preferredFramesPerSecond` request can otherwise settle at 60 Hz even when the
screen advertises a 120 Hz maximum. The range follows SDL's current UIKit
policy: two thirds of the display maximum through the maximum, with the maximum
preferred (80-120 Hz on a 120 Hz display). This prevents adaptive scheduling
from falling back to 60 Hz while still allowing ProMotion to select a sustainable
high-refresh cadence.

`SDL_uikitopenglview-promotion-present.patch` hands the completed OpenGL ES
composite to `../metal-presenter.m`. The drawable export routes engine output
to a three-slot pool of CoreVideo IOSurfaces shared with Metal. A `CAMetalLayer`
displays the composite; game rendering, input coordinates and sprite shaders
remain unchanged. Each slot waits for its previous Metal reader before reuse,
and `glFinish` completes the GL producer before Metal samples the texture.
The SDL context destructor explicitly releases the presenter and its buffers.

Device A/B testing on iPhone 17 Pro Max found that immediate and scheduled EAGL
presentation were visible but limited to 60 FPS. The EAGL minimum-duration
variant returned success with valid non-black framebuffer pixels but displayed
black. That variant is removed. The Metal bridge uses actual drawable
`presentedTime` to verify visible high-refresh output, not just CADisplayLink
callback counts. `OPENRA_IOS_PRESENT_MODE=legacy` is a diagnostic fallback.
`OPENRA_IOS_REFRESH_DIAGNOSTICS=1` records actual FPS, GL handoff / drawable
wait times, and the system thermal state (0 nominal, 1 fair, 2 serious, 3 critical).

The shared presenter is compiled into `libSDL2-platform-stubs.a` for device and
simulator by `ios/scripts/build-platform-stubs.sh`. The host links CoreVideo,
Metal, OpenGLES, QuartzCore and UIKit. Rebuild both SDL archives from SDL 2.30.10
with all five patches here before rebuilding the platform stubs and iOS host.
Do not reintroduce a forced half-size world buffer: Build 73 also migrates the
persisted `Graphics.WorldDownscaleFactor` to 1 so shroud tile edges are rasterized
at full resolution before scaling the final scene.

`SDL_uikitevents-displaylink-reentrancy.patch` prevents `UIKit_PumpEvents`
from entering a nested Core Foundation run loop while SDL's native display-link
callback is advancing a game frame. UIKit continues delivering input and
lifecycle events between display-link callbacks, and SDL still restores the
OpenGL ES context on every pump. This removes the 60 Hz main-queue deferral
without allowing the 120 Hz callback to re-enter an unfinished frame.

As of the 2026-10-03 high-refresh repair, the iOS project automatically builds
`metal-presenter.m`, `metal-frame-policy.h` and the platform stubs into its own
intermediate directory for the selected runtime. A manually rebuilt platform
archive is no longer the host's input. SDL archives still require the patches
above. The final bundle audit checks the high-refresh plist unlock and current
native policy marker before signing. Normal GPU readiness waits only for the
next reusable IOSurface; resize drains all surfaces and errors remain fatal.

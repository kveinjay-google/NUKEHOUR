#include "process-resource-diagnostics.h"

// iOS does not implement SDL's Android, GDK, or Direct3D entry points.
// SDL2-CS exposes these symbols for all platforms, so static linking needs
// harmless definitions even though OpenRA never calls them on iOS.
void SDL_AndroidBackButton(void) {}
void SDL_AndroidGetActivity(void) {}
void SDL_AndroidGetExternalStoragePath(void) {}
void SDL_AndroidGetExternalStorageState(void) {}
void SDL_AndroidGetInternalStoragePath(void) {}
void SDL_AndroidGetJNIEnv(void) {}
void SDL_AndroidRequestPermission(void) {}
void SDL_AndroidShowToast(void) {}
void SDL_GDKRunApp(void) {}
void SDL_GetAndroidSDKVersion(void) {}
void SDL_IsAndroidTV(void) {}
void SDL_IsChromebook(void) {}
void SDL_IsDeXMode(void) {}
void SDL_RenderGetD3D11Device(void) {}
void SDL_RenderGetD3D9Device(void) {}
void SDL_SetWindowsMessageHook(void) {}
void SDL_WinRTGetDeviceFamily(void) {}
void SDL_WinRTRunApp(void) {}

// Keep OpenRA's SDL UIKit framebuffer accessor linked into the final app.
// The managed runtime resolves this bridge from __Internal, while this C-level
// reference ensures the symbol is pulled from libSDL2.a.
extern unsigned int OpenRA_SDL_GetDrawableFramebuffer(void);
extern void OpenRA_SDL_GetDrawableSize(int *width, int *height);
extern void UIKit_GL_RestoreCurrentContext(void);
extern void UIKit_SetAnimationCallbackRunning(int running);
extern long OpenRA_iOS_MaximumFramesPerSecond;
unsigned int OpenRA_iOS_GetDrawableFramebuffer(void)
{
	return OpenRA_SDL_GetDrawableFramebuffer();
}

void OpenRA_iOS_GetDrawableSize(int *width, int *height)
{
	OpenRA_SDL_GetDrawableSize(width, height);
}

// SDL builds UIKit_GL_RestoreCurrentContext with hidden visibility.  Managed
// __Internal P/Invokes can only resolve exported executable symbols, so retain
// the SDL implementation through this public bridge in the forced-load stubs.
void OpenRA_iOS_RestoreCurrentContext(void)
{
	UIKit_GL_RestoreCurrentContext();
}

// The managed CADisplayLink replaces SDL's native animation callback. Reuse
// SDL's event-pump marker so SDL_PollEvent does not recursively run UIKit and
// dispatch another managed frame before the current engine frame completes.
void OpenRA_iOS_SetManagedDisplayLinkRunning(int running)
{
	UIKit_SetAnimationCallbackRunning(running ? 1 : 0);
}

// SDL's native controller normally updates this value while creating its own
// display link. OpenRA owns the active managed display link instead, so keep
// the OpenGL present duration synchronized with the same screen capability.
void OpenRA_iOS_SetMaximumFramesPerSecond(long maximumFramesPerSecond)
{
	OpenRA_iOS_MaximumFramesPerSecond = maximumFramesPerSecond > 0 ?
		maximumFramesPerSecond : 60;
}

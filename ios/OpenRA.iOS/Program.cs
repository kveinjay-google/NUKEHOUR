using System.Runtime.InteropServices;
using UIKit;

namespace OpenRA.iOS;

internal static class Program
{
    [DllImport("__Internal", EntryPoint = "SDL_setenv")]
    static extern int SetSdlEnvironment(string name, string value, int overwrite);

    static void Main(string[] args)
    {
        // SDL infers supported orientations from a window's requested shape.
        // The 1x1 GL probes allow portrait. An environment hint survives their SDL_Quit calls.
        SetSdlEnvironment("SDL_IOS_ORIENTATIONS", "LandscapeLeft LandscapeRight", 1);
        UIApplication.Main(args, null, typeof(AppDelegate));
    }
}

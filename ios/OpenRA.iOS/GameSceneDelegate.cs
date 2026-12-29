using Foundation;
using UIKit;

namespace OpenRA.iOS;

[Register("GameSceneDelegate")]
public sealed class GameSceneDelegate : UIWindowSceneDelegate
{
	static AppDelegate App => (AppDelegate)UIApplication.SharedApplication.Delegate!;

	public override UIWindow? Window { get; set; }

	public override void DidBecomeActive(UIScene scene)
	{
		if (scene is not UIWindowScene windowScene)
			return;

		// SDL attaches its window to a foreground-active scene.
		Window = App.ConnectGameScene(windowScene);
		App.SceneDidBecomeActive(UIApplication.SharedApplication);
	}

	public override void WillResignActive(UIScene scene)
	{
		if (App.GameLauncherWindow?.WindowScene == scene)
			App.SceneWillResignActive(UIApplication.SharedApplication);
	}

	public override void DidEnterBackground(UIScene scene)
	{
		if (App.GameLauncherWindow?.WindowScene == scene)
			App.SceneDidEnterBackground(UIApplication.SharedApplication);
	}

	public override void DidDisconnect(UIScene scene)
	{
		Window = null;
	}
}

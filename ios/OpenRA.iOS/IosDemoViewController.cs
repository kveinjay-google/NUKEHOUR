using CoreGraphics;
using Foundation;
using OpenRA.Mods.RA2.Content;
using System.Diagnostics;
using UIKit;

namespace OpenRA.iOS;

// Native presentation of an already registry-resolved session. No import,
// detector, runtime construction, retail resources, or network access here.
public sealed class IosDemoViewController : UIViewController
{
	readonly DemoRuntime runtime;
	readonly Action returnToLauncher;
	readonly UIImage? backgroundImage;
	readonly UIImage? playerImage;
	readonly UIImage? targetImage;
	readonly UILabel status = new();
	readonly UILabel instructions = new();
	readonly UIImageView scene = new();
	readonly UIImageView player = new();
	readonly UIImageView target = new();
	readonly UIButton pause = UIButton.FromType(UIButtonType.System);
	readonly UIButton exit = UIButton.FromType(UIButtonType.System);
	readonly Stopwatch frameClock = new();
	UITapGestureRecognizer? tap;
	NSTimer? timer;
	bool returned;
	bool disposed;

	public IosDemoViewController(GameProfile profile, DemoRuntime runtime, Action returnToLauncher)
	{
		this.runtime = runtime;
		this.returnToLauncher = returnToLauncher;
		try
		{
			backgroundImage = LoadImage(profile, "background.png");
			playerImage = LoadImage(profile, "player.png");
			targetImage = LoadImage(profile, "target.png");
		}
		catch
		{
			Dispose();
			throw;
		}
		ModalPresentationStyle = UIModalPresentationStyle.FullScreen;
		ModalInPresentation = true;
	}

	static UIImage LoadImage(GameProfile profile, string name)
		=> UIImage.FromFile(Path.Combine(profile.RootPath, "textures", name))
			?? throw new InvalidDataException($"Cannot decode imported demo texture: {name}");

	public override UIInterfaceOrientationMask GetSupportedInterfaceOrientations()
		=> UIInterfaceOrientationMask.Landscape;

	public override void ViewDidLoad()
	{
		base.ViewDidLoad();
		View!.BackgroundColor = UIColor.FromRGB(12, 22, 33);
		status.Font = UIFont.SystemFontOfSize(24, UIFontWeight.Semibold);
		status.TextColor = UIColor.FromRGB(217, 244, 242);
		status.TextAlignment = UITextAlignment.Center;
		status.AccessibilityIdentifier = "demo-status";
		instructions.Font = UIFont.SystemFontOfSize(14);
		instructions.TextColor = UIColor.FromRGB(153, 172, 190);
		instructions.TextAlignment = UITextAlignment.Center;
		instructions.Text = "Tap the gold beacon to move the cyan marker.";
		scene.Image = backgroundImage;
		scene.ContentMode = UIViewContentMode.ScaleToFill;
		scene.UserInteractionEnabled = true;
		scene.Layer.BorderColor = UIColor.FromRGB(3, 9, 15).CGColor;
		scene.Layer.BorderWidth = 2;
		scene.ClipsToBounds = true;
		scene.AccessibilityIdentifier = "demo-map";
		player.Image = playerImage;
		target.Image = targetImage;
		scene.AddSubviews(target, player);
		tap = new UITapGestureRecognizer(() =>
		{
			var point = tap!.LocationInView(scene);
			if (scene.Bounds.Width > 0 && scene.Bounds.Height > 0)
				runtime.MoveTo((double)point.X / (double)scene.Bounds.Width * runtime.Width,
					(double)point.Y / (double)scene.Bounds.Height * runtime.Height);
		});
		scene.AddGestureRecognizer(tap);
		pause.SetTitle("Pause", UIControlState.Normal);
		pause.AccessibilityIdentifier = "demo-pause";
		pause.TouchUpInside += TogglePause;
		exit.SetTitle("Return to Launcher", UIControlState.Normal);
		exit.AccessibilityIdentifier = "demo-exit";
		exit.TouchUpInside += ExitDemo;
		foreach (var button in new[] { pause, exit })
		{
			button.TitleLabel!.Font = UIFont.SystemFontOfSize(17, UIFontWeight.Semibold);
			button.SetTitleColor(UIColor.FromRGB(217, 244, 242), UIControlState.Normal);
			button.BackgroundColor = UIColor.FromRGB(29, 48, 62);
			button.Layer.CornerRadius = 8;
		}
		View.AddSubviews(status, instructions, scene, pause, exit);
		DrawSession();
	}

	public override void ViewDidAppear(bool animated)
	{
		base.ViewDidAppear(animated);
		ForegroundSession();
	}

	public override void ViewDidLayoutSubviews()
	{
		base.ViewDidLayoutSubviews();
		var bounds = View!.Bounds;
		var safe = View.SafeAreaInsets;
		var left = (double)safe.Left + 12;
		var top = (double)safe.Top + 6;
		var width = Math.Max(1, (double)bounds.Width - left - (double)safe.Right - 12);
		var height = Math.Max(1, (double)bounds.Height - top - (double)safe.Bottom - 8);
		status.Frame = Rect(left, top, width, 30);
		instructions.Frame = Rect(left, top + 30, width, 22);
		var availableHeight = Math.Max(1, height - 110);
		var scale = Math.Min(width / runtime.Width, availableHeight / runtime.Height);
		var sceneWidth = runtime.Width * scale;
		var sceneHeight = runtime.Height * scale;
		scene.Frame = Rect(left + (width - sceneWidth) / 2, top + 56, sceneWidth, sceneHeight);
		var controlsY = top + height - 46;
		pause.Frame = Rect(left, controlsY, Math.Min(160, width * 0.35), 44);
		exit.Frame = Rect(left + width - Math.Min(220, width * 0.6), controlsY, Math.Min(220, width * 0.6), 44);
		DrawSession();
	}

	static CGRect Rect(double x, double y, double width, double height)
		=> new((nfloat)x, (nfloat)y, (nfloat)width, (nfloat)height);

	void DrawSession()
	{
		if (disposed || !IsViewLoaded)
			return;
		status.Text = runtime.IsComplete ? "Demo Complete" :
			runtime.State == DemoRuntimeState.Paused ? "Paused" : "Nuke Hour Demo";
		pause.SetTitle(runtime.State == DemoRuntimeState.Paused ? "Resume" : "Pause", UIControlState.Normal);
		var scale = (double)scene.Bounds.Width / runtime.Width;
		player.Frame = Rect(runtime.X * scale - 16 * scale, runtime.Y * scale - 16 * scale, 32 * scale, 32 * scale);
		target.Frame = Rect(runtime.TargetX * scale - 32 * scale, runtime.TargetY * scale - 32 * scale, 64 * scale, 64 * scale);
	}

	void StartTimer()
	{
		if (disposed || timer != null || runtime.State != DemoRuntimeState.Running || runtime.IsComplete)
			return;
		frameClock.Restart();
		timer = NSTimer.CreateRepeatingScheduledTimer(TimeSpan.FromSeconds(1.0 / 30), _ =>
		{
			var elapsed = frameClock.Elapsed.TotalSeconds;
			frameClock.Restart();
			runtime.Tick(Math.Min(elapsed, 0.25));
			DrawSession();
			if (runtime.IsComplete || runtime.State != DemoRuntimeState.Running)
				StopTimer();
		});
	}

	void StopTimer()
	{
		timer?.Invalidate();
		timer?.Dispose();
		timer = null;
		frameClock.Stop();
	}

	void TogglePause(object? sender, EventArgs args)
	{
		if (runtime.State == DemoRuntimeState.Paused)
		{
			runtime.Resume();
			StartTimer();
		}
		else
		{
			runtime.Pause();
			StopTimer();
		}
		DrawSession();
	}

	void ExitDemo(object? sender, EventArgs args)
	{
		if (returned)
			return;
		returned = true;
		StopSession();
		returnToLauncher();
	}

	public void BackgroundSession()
	{
		runtime.Background();
		StopTimer();
		DrawSession();
	}

	public void ForegroundSession()
	{
		runtime.Foreground();
		StartTimer();
		DrawSession();
	}

	public void StopSession()
	{
		StopTimer();
		runtime.Dispose();
	}

	public override void ViewDidDisappear(bool animated)
	{
		StopSession();
		base.ViewDidDisappear(animated);
	}

	protected override void Dispose(bool disposing)
	{
		if (disposing && !disposed)
		{
			disposed = true;
			StopSession();
			pause.TouchUpInside -= TogglePause;
			exit.TouchUpInside -= ExitDemo;
			if (tap != null)
			{
				scene.RemoveGestureRecognizer(tap);
				tap.Dispose();
				tap = null;
			}
			scene.Image = player.Image = target.Image = null;
			backgroundImage?.Dispose();
			playerImage?.Dispose();
			targetImage?.Dispose();
			status.Dispose();
			instructions.Dispose();
			pause.Dispose();
			exit.Dispose();
			scene.Dispose();
			player.Dispose();
			target.Dispose();
		}
		base.Dispose(disposing);
	}
}

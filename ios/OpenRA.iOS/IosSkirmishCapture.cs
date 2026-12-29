using OpenRA.Mods.Common.Widgets;
using OpenRA.Network;
using OpenRA.Support;
using OpenRA.Widgets;

namespace OpenRA.iOS;

// One-shot visual acceptance on the personal build. Never issue lobby orders,
// change a selection or navigate a network room. No state survives a relaunch.
internal sealed class IosSkirmishCapture(bool seat, string tag)
{
	readonly bool roomOnly = seat && Environment.GetEnvironmentVariable("OPENRA_IOS_CAPTURE_ROOM") == "1";
	readonly bool rules = seat && Environment.GetEnvironmentVariable("OPENRA_IOS_CAPTURE_RULES") == "1";
	readonly long deadline = Environment.TickCount64 + 90000;
	int step, nextFrame;

	public static IosSkirmishCapture? Create(string? bundle)
	{
		if (bundle != "invalid.example.local-capture-only" ||
			!Guid.TryParseExact(Environment.GetEnvironmentVariable("OPENRA_IOS_CAPTURE_ID"), "N", out var id) ||
			!string.IsNullOrEmpty(Environment.GetEnvironmentVariable("OPENRA_IOS_AUTOTEST_SAVE")))
			return null;

		var seat = string.IsNullOrEmpty(Environment.GetEnvironmentVariable("OPENRA_IOS_AUTOTEST_SKIRMISH"));
		if (seat && Environment.GetEnvironmentVariable("OPENRA_IOS_AUTOTEST_ENTER_GAME") != "1")
			return null;
		return new IosSkirmishCapture(seat, id.ToString("N"));
	}

	bool RulesReady(Widget lobby, Widget poster)
	{
		// Navigation buttons have no ids. Match only direct children, never option controls.
		var parent = step == 3 ? poster : lobby.GetOrNull("LOBBY_OPTIONS_BIN");
		var key = step == 3 ? "lobby-poster-settings" : "match-options-category-1";
		if (parent == null || !parent.IsVisible() || !FluentProvider.TryGetMessage(key, out var text))
			return false;
		var button = parent.Children.OfType<ButtonWidget>().SingleOrDefault(b => b.IsVisible() && b.GetText() == text);
		if (button == null || button.IsDisabled())
			return false;
		if (step == 5)
			return button.IsHighlighted() && parent.GetOrNull("LOBBY_OPTIONS")?.Children
				.SelectMany(row => row.Children).OfType<CheckboxWidget>().Any(c => c.IsVisible()) == true;

		button.OnClick();
		step++;
		nextFrame = Game.RenderFrame + 12;
		IosLoadStageJournal.Record("capture-navigation", $"id={tag} step={step} button={key}");
		return false;
	}

	public bool FinishedAfterFrame()
	{
		try
		{
			if (Environment.TickCount64 > deadline)
			{
				IosLoadStageJournal.Record("capture-timeout", $"id={tag} step={step} window={Ui.CurrentWindow()?.Id} map={Game.ActiveOrderManager?.LobbyInfo?.GlobalSettings?.MapStatus}");
				return true;
			}
			if (Game.RenderFrame < nextFrame || Ui.MouseFocusWidget != null)
				return false;

			var window = Ui.CurrentWindow();
			// LoadWidgetAtGameStart mounts MAINMENU directly under Ui.Root.
			// Only look there if there is no window covering the main menu.
			if (seat && step < 2 && window == null)
				window = Ui.Root.GetOrNull("MAINMENU");
			if (seat && step < 2 && window?.Id == "MAINMENU")
			{
				var button = window.GetOrNull<ButtonWidget>(step == 0 ? "SINGLEPLAYER_BUTTON" : "SKIRMISH_BUTTON");
				if (button == null || button.IsDisabled())
					return false;
				for (var w = (Widget)button; w != null; w = w.Parent)
					if (!w.IsVisible())
						return false;
				// Entering a skirmish normally remembers the chosen map. Never select a new one for this capture.
				if (roomOnly && rules && step == 1)
				{
					var cache = Game.ModData.MapCache;
					var map = Game.Settings.Server.Map;
					if (string.IsNullOrEmpty(map) || cache.LastModifiedMap != null || cache.ChooseInitialMap(map, Game.CosmeticRandom) != map)
					{
						IosLoadStageJournal.Record("capture-error", $"id={tag} step={step} error=NoReusableMap");
						return true;
					}
				}
				step++;
				nextFrame = Game.RenderFrame + 5;
				button.OnClick();
				IosLoadStageJournal.Record("capture-navigation", $"id={tag} step={step} button={button.Id}");
				return false;
			}

			var om = Game.ActiveOrderManager;
			var settings = om?.LobbyInfo?.GlobalSettings;
			if (settings == null || settings.Multiplayer || !settings.Skirmish)
				return false;

			if (seat)
			{
				if (window?.Id != "SERVER_LOBBY" || !settings.MapStatus.HasFlag(Session.MapStatus.Playable))
					return false;
				var poster = window.GetOrNull("POSTER_LOBBY");
				var surface = poster?.GetOrNull("CONFIG_SURFACE");
				if (roomOnly && rules && step >= 3)
				{
					if (surface != null || poster == null || !Game.IsHost || !RulesReady(window, poster))
						return false;
				}
				else if (roomOnly)
				{
					// Let the local roster and map preview settle without opening a seat.
					if (surface != null || poster?.Children.OfType<LobbyPosterWidget>()
						.Any(c => c.IsVisible() && c.Current() && c.Client()?.Index == om!.LocalClient?.Index) != true)
						return false;
					if (step < 3)
					{
						step = 3;
						nextFrame = Game.RenderFrame + 30;
						return false;
					}
				}
				else if (surface == null && step < 3)
				{
					var card = poster?.Children.OfType<LobbyPosterWidget>()
						.FirstOrDefault(c => c.IsVisible() && c.Current() && c.Client()?.Index == om!.LocalClient?.Index);
					if (card == null)
						return false;
					step = 3;
					nextFrame = Game.RenderFrame + 12;
					card.Click();
					IosLoadStageJournal.Record("capture-navigation", $"id={tag} step={step} button=local-seat");
					return false;
				}
				else if (surface?.GetOrNull("CONFIG_SPAWN_MAP") == null || surface.GetOrNull("CONFIG_DONE") == null)
					return false;
			}
			else if (om?.World is not { Type: WorldType.Regular, WorldTick: >= 120, LocalPlayer: not null })
				return false;

			var path = Path.Combine(Platform.SupportDir, "Logs", $"skirmish-{tag}.png");
			Directory.CreateDirectory(Path.GetDirectoryName(path)!);
			Game.Renderer.SaveScreenshot(path);
			var page = roomOnly && rules ? " rules=True" : "";
			IosLoadStageJournal.Record("capture-frame", $"id={tag} seat={seat} room={roomOnly}{page} faction={om?.LocalClient?.Faction} map={settings.Map}");
			return true;
		}
		catch (Exception error)
		{
			IosLoadStageJournal.Record("capture-error", $"id={tag} step={step} error={error.GetType().Name}");
			return true;
		}
	}
}

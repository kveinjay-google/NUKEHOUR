using System;
using System.Collections.Generic;
using System.Linq;
using OpenRA.Graphics;
using OpenRA.Mods.Common.Orders;
using OpenRA.Mods.RA2.Traits;
using OpenRA.Primitives;
using OpenRA.Mods.Common.Traits;
using OpenRA.Mods.Common.Widgets;
using OpenRA.Traits;
using OpenRA.Widgets;

namespace OpenRA.Mods.RA2.Widgets.Logic
{
	// Client-only selection and camera commands. All actual unit actions use existing orders.
	public class RetailKeyboardLogic : ChromeLogic
	{
		readonly World world;
		readonly WorldRenderer renderer;
		readonly ModData modData;
		Widget diplomacyPanel;
		readonly Dictionary<string, HotkeyReference> keys;
		Actor[] following = Array.Empty<Actor>();
		int selectionHash;
		int2? lastFollowCenter;
		int healthGroup = -1, veteranGroup = -1;

		[ObjectCreator.UseCtor]
		public RetailKeyboardLogic(Widget widget, World world, WorldRenderer worldRenderer, ModData modData)
		{
			this.world = world;
			renderer = worldRenderer;
			this.modData = modData;
			keys = new[] { "RetailDelete", "RetailFollow", "RetailPrevious", "RetailNext", "RetailHealth", "RetailVeterancy", "RetailWaypoints", "PlaceBeacon", "RetailAlliance", "RetailDiplomacy", "RetailCheer", "RetailSidebarUp", "RetailSidebarDown", "RetailSidebarPageUp", "RetailSidebarPageDown" }.Concat(Enumerable.Range(1, 8).Select(i => "RetailTaunt" + i))
				.ToDictionary(k => k, k => modData.Hotkeys[k]);
			((LogicKeyListenerWidget)widget).AddHandler(HandleKey);
		}

		bool HandleKey(KeyInput e)
		{
			if (e.Event == KeyInputEvent.Up && keys["RetailWaypoints"].GetValue().Key == e.Key && world.OrderGenerator is RetailWaypointOrderGenerator plan)
			{
				var orders = plan.Commit();
				world.CancelInputMode();
				foreach (var order in orders) world.IssueOrder(order);
				orders.PlayVoiceForOrders();
				return true;
			}

			if (e.Event != KeyInputEvent.Down || e.IsRepeat || Ui.KeyboardFocusWidget != null ||
				world.LocalPlayer == null || world.IsGameOver || world.IsReplay)
				return false;

			var key = keys.FirstOrDefault(k => k.Value.IsActivatedBy(e)).Key;
			if (key == null)
				return false;

			var owned = world.ActorsHavingTrait<ISelectable>().Where(a => a.IsInWorld && !a.IsDead &&
				a.Owner == world.LocalPlayer && a.Info.HasTraitInfo<IMoveInfo>()).OrderBy(a => a.ActorID).ToArray();
			if (key.StartsWith("RetailTaunt", StringComparison.Ordinal))
			{
				world.IssueOrder(new Order("RetailTaunt", world.LocalPlayer.PlayerActor, false) { ExtraData = (uint)int.Parse(key.Substring(11), System.Globalization.CultureInfo.InvariantCulture) });
				return true;
			}

			switch (key)
			{
				case "RetailAlliance":
					var target = world.Selection.Actors.FirstOrDefault(a => !a.IsDead && !world.FogObscures(a) && a.Owner != world.LocalPlayer)?.Owner;
					if (RetailKeyboardCommands.CanChangeAlliance(world, world.LocalPlayer, target))
						ToggleAlliance(target);
					break;
				case "RetailDiplomacy": OpenDiplomacy(); break;
				case "RetailCheer": world.IssueOrder(new Order("RetailCheer", world.LocalPlayer.PlayerActor, false)); break;
				case "RetailSidebarUp":
				case "RetailSidebarDown":
				case "RetailSidebarPageUp":
				case "RetailSidebarPageDown":
					var palette = Ui.Root.GetOrNull<ProductionPaletteWidget>("PRODUCTION_PALETTE");
					if (palette != null)
					{
						var rows = key.Contains("Page", StringComparison.Ordinal) ? Math.Max(1, palette.Bounds.Height / 64) : 1;
						for (var row = 0; row < rows; row++)
							if (key.EndsWith("Up", StringComparison.Ordinal)) palette.ScrollUp(); else palette.ScrollDown();
					}
					break;
				case "RetailFollow":
					following = following.Length == 0 ? world.Selection.Actors.Where(a => a.IsInWorld && !a.IsDead).ToArray() : Array.Empty<Actor>();
					selectionHash = world.Selection.Hash;
					lastFollowCenter = null;
					break;
				case "RetailPrevious":
				case "RetailNext":
					if (owned.Length > 0)
					{
						var current = Array.FindIndex(owned, a => world.Selection.Contains(a));
						var index = RetailSelectionNavigation.NextIndex(owned.Length, current, key == "RetailNext" ? 1 : -1);
						world.Selection.Combine(world, new[] { owned[index] }, false, true);
						renderer.Viewport.Center(world.Selection.Actors);
					}

					break;
				case "RetailHealth": SelectGroup(owned, false); break;
				case "RetailVeterancy": SelectGroup(owned, true); break;
				case "RetailDelete":
					if (world.OrderGenerator is RetailWaypointOrderGenerator pending) pending.DeleteSelected();
					else world.IssueOrder(new Order("RemoveBeacon", world.LocalPlayer.PlayerActor, false) { SuppressVisualFeedback = true });
					break;
				case "RetailWaypoints":
					if (world.OrderGenerator is not RetailWaypointOrderGenerator && owned.Any(a => world.Selection.Contains(a)))
						world.OrderGenerator = new RetailWaypointOrderGenerator();
					break;
				case "PlaceBeacon":
					if (world.OrderGenerator is BeaconOrderGenerator)
						world.CancelInputMode();
					else if (world.LocalPlayer.PlayerActor.TraitOrDefault<PlaceBeacon>() != null)
						world.OrderGenerator = new BeaconOrderGenerator();
					break;
			}

			return true;
		}

		void ToggleAlliance(Player target) => world.IssueOrder(new Order("RetailToggleAlliance", world.LocalPlayer.PlayerActor, false) { TargetString = target.InternalName });

		void OpenDiplomacy()
		{
			if (diplomacyPanel != null) return;
			var parent = Ui.Root.Get("MENU_ROOT");
			var size = Game.Renderer.Resolution;
			var players = world.Players.Where(p => p.Playable && !p.NonCombatant).ToArray();
			var width = Math.Min(560, size.Width - 24);
			var height = Math.Min(size.Height - 24, 100 + players.Length * 38);
			var overlay = new BackgroundWidget { Bounds = new WidgetBounds(0, 0, size.Width, size.Height), Background = "cc-mp-surface" };
			var panel = new BackgroundWidget { Bounds = new WidgetBounds((size.Width - width) / 2, (size.Height - height) / 2, width, height), Background = "cc-mp-control" };
			overlay.AddChild(panel);
			panel.AddChild(new LabelWidget(modData) { Bounds = new WidgetBounds(12, 8, width - 24, 30), Align = TextAlign.Center, GetText = () => FluentProvider.GetMessage("retail-keyboard-diplomacy") });
			var scroll = new ScrollPanelWidget(modData) { Bounds = new WidgetBounds(12, 44, width - 24, height - 90), Background = "cc-mp-surface" };
			panel.AddChild(scroll);
			for (var i = 0; i < players.Length; i++)
			{
				var player = players[i];
				var button = new ButtonWidget(modData) { Bounds = new WidgetBounds(0, i * 38, width - 52, 34), Background = "cc-mp-control" };
				button.GetText = () => player.ResolvedPlayerName + " · " + FluentProvider.GetMessage(player == world.LocalPlayer ? "retail-keyboard-self" : world.LocalPlayer.IsAlliedWith(player) ? "retail-keyboard-ally" : world.LocalPlayer.PlayerActor.Trait<RetailKeyboardCommands>().WantsAlliance(player) ? "retail-keyboard-pending" : "retail-keyboard-enemy");
				button.IsDisabled = () => !RetailKeyboardCommands.CanChangeAlliance(world, world.LocalPlayer, player);
				button.OnClick = () => ToggleAlliance(player);
				scroll.AddChild(button);
			}

			var listener = new LogicKeyListenerWidget();
			void Close()
			{
				listener.YieldKeyboardFocus();
				parent.RemoveChild(overlay);
				diplomacyPanel = null;
			}
			var close = new ButtonWidget(modData) { Bounds = new WidgetBounds(12, height - 40, width - 24, 30), Background = "cc-mp-control" };
			close.GetText = () => FluentProvider.GetMessage("retail-keyboard-close");
			close.OnClick = Close;
			panel.AddChild(close);
			listener.AddHandler(e => { if (e.Event == KeyInputEvent.Down && !e.IsRepeat && (e.Key == Keycode.ESCAPE || keys["RetailDiplomacy"].IsActivatedBy(e))) Close(); return true; });
			overlay.AddChild(listener);
			diplomacyPanel = overlay;
			parent.AddChild(overlay);
			listener.TakeKeyboardFocus();
		}

		void SelectGroup(Actor[] owned, bool veterancy)
		{
			var classes = world.Selection.Actors.Where(a => a.Owner == world.LocalPlayer)
				.Select(a => a.TraitOrDefault<ISelectable>()?.Class).Where(c => c != null).ToHashSet();
			if (classes.Count == 0)
				return;

			var candidates = owned.Where(a => classes.Contains(a.Trait<ISelectable>().Class)).ToArray();
			int Group(Actor a) => veterancy ? Math.Min(2, a.TraitOrDefault<GainsExperience>()?.Level ?? 0)
				: RetailSelectionNavigation.HealthGroup(a.TraitOrDefault<Health>()?.HP ?? 1, a.TraitOrDefault<Health>()?.MaxHP ?? 1);
			ref var previous = ref (veterancy ? ref veteranGroup : ref healthGroup);
			var available = candidates.Select(Group).Distinct().OrderByDescending(g => g).ToArray();
			if (available.Length == 0)
				return;

			previous = available[(Array.IndexOf(available, previous) + 1) % available.Length];
			var group = previous;
			world.Selection.Combine(world, candidates.Where(a => Group(a) == group).ToArray(), false, true);
		}

		public override void Tick()
		{
			if (following.Length == 0)
				return;
			if (selectionHash != world.Selection.Hash || world.IsGameOver || (lastFollowCenter.HasValue && renderer.Viewport.CenterLocation != lastFollowCenter.Value))
			{
				following = Array.Empty<Actor>();
				return;
			}

			following = following.Where(a => a.IsInWorld && !a.IsDead && !a.Disposed && !world.FogObscures(a)).ToArray();
			if (following.Length > 0)
			{
				renderer.Viewport.Center(following);
				lastFollowCenter = renderer.Viewport.CenterLocation;
			}
		}
	}

	public static class RetailSelectionNavigation
	{
		public static int NextIndex(int count, int current, int direction)
		{
			if (count <= 0) return -1;
			if (current < 0 || current >= count) return direction < 0 ? count - 1 : 0;
			return (current + (direction < 0 ? count - 1 : 1)) % count;
		}

		public static int HealthGroup(int hp, int maxHp) => hp * 2L > maxHp ? 2 : hp * 4L > maxHp ? 1 : 0;
	}
}

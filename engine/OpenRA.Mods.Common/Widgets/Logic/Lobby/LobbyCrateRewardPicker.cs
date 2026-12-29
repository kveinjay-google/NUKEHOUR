using System;
using System.Collections.Generic;
using System.Linq;
using OpenRA.Network;
using OpenRA.Primitives;
using OpenRA.Widgets;
using OpenRA.Traits;

namespace OpenRA.Mods.Common.Widgets.Logic
{
	public static class LobbyCrateRewardPicker
	{
		public const string GroupId = "crate-reward-picker";
		public static bool IsReward(string id) => id is "crate-reward-cash" or "crate-reward-unit" or
			"crate-reward-veteran" or "crate-reward-firepower" or "crate-reward-armor" or
			"crate-reward-speed" or "crate-reward-heal" or "crate-reward-reveal" or "crate-reward-superweapon";

		public static string Summary(Session.Global settings, LobbyOption[] options)
		{
			var count = options.Count(o => settings.OptionOrDefault(o.Id, o.DefaultValue == bool.TrueString));
			return FluentProvider.GetMessage(count == options.Length ? "crate-reward-picker.all" :
				count == 0 ? "crate-reward-picker.none" : "crate-reward-picker.count",
				"count", count);
		}

		public static void Open(DropDownButtonWidget dropdown, OrderManager orders, LobbyOption[] options, Func<bool> editingDisabled)
		{
			if (dropdown.IsOpen)
				return;

			var panel = (ScrollPanelWidget)Ui.LoadWidget("LABEL_DROPDOWN_TEMPLATE", null,
				new WidgetArgs { { "substitutions", new Dictionary<string, int> { ["DROPDOWN_WIDTH"] = dropdown.Bounds.Width } } });
			var template = panel.Get<ScrollItemWidget>("TEMPLATE");
			panel.RemoveChildren();
			foreach (var option in options)
			{
				var selected = new PredictedCachedTransform<Session.Global, bool>(
					settings => settings.OptionOrDefault(option.Id, option.DefaultValue == bool.TrueString));
				bool Locked() => editingDisabled() || option.IsLocked ||
					orders.LobbyInfo.GlobalSettings.OptionStateOrDefault(option.Id, option.DefaultValue).IsLocked;
				bool Selected() => selected.Update(orders.LobbyInfo.GlobalSettings);
				var item = ScrollItemWidget.Setup(template, Selected, () =>
				{
					if (Locked()) return;
					var value = !Selected();
					orders.IssueOrder(Order.Command($"option {option.Id} {value}"));
					selected.Predict(value);
				});
				item.IsDisabled = Locked;
				var name = FluentProvider.GetMessage("crate-reward-picker." + option.Id.Substring("crate-reward-".Length));
				item.Get<LabelWidget>("LABEL").GetText = () => (Selected() ? "✓ " : "") + name;
				panel.AddChild(item);
			}

			dropdown.GetPopupSafeBounds = () => IosScreenMetrics.SnapshotFor(Game.Renderer.Resolution).SafeBounds;
			dropdown.PreparePanel = popup => LobbyOptionPickerLayout.Prepare((ScrollPanelWidget)popup,
				IosScreenMetrics.SnapshotFor(Game.Renderer.Resolution), Platform.IsIOS);
			// Multi-select: keep the grid open until the user taps outside it.
			dropdown.AttachPanel(panel);
		}
	}
}

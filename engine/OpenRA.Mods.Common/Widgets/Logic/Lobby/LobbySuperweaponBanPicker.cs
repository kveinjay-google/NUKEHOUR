using System;
using System.Collections.Generic;
using System.Globalization;
using OpenRA.Mods.Common.Traits;
using OpenRA.Network;
using OpenRA.Widgets;

namespace OpenRA.Mods.Common.Widgets.Logic
{
	public static class LobbySuperweaponBanPicker
	{
		public static void Open(DropDownButtonWidget dropdown, OrderManager orderManager, Func<bool> editingDisabled)
		{
			if (dropdown.IsOpen)
				return;

			var substitutions = new Dictionary<string, int> { ["DROPDOWN_WIDTH"] = dropdown.Bounds.Width };
			var panel = (ScrollPanelWidget)Ui.LoadWidget("LABEL_DROPDOWN_TEMPLATE", null,
				new WidgetArgs { { "substitutions", substitutions } });
			var template = panel.Get<ScrollItemWidget>("TEMPLATE");
			panel.RemoveChildren();
			// Keep a cumulative selection while this popup is open. Successive taps must not
			// overwrite earlier choices while waiting for the server to acknowledge them.
			var mask = SuperweaponBansInfo.Parse(orderManager.LobbyInfo.GlobalSettings
				.OptionOrDefault(SuperweaponBansInfo.OptionId, "0"));
			for (var i = 0; i < SuperweaponBansInfo.Categories.Length; i++)
			{
				if (!SuperweaponBansInfo.CategoryAvailable(i, Game.ModData.RuntimeMapOverlay?.ModeId))
					continue;
				var bit = 1 << i;
				var name = FluentProvider.GetMessage("actor-" + SuperweaponBansInfo.ActorNames[i] + ".name");
				bool Selected() => ((editingDisabled() ? SuperweaponBansInfo.Parse(orderManager.LobbyInfo.GlobalSettings
					.OptionOrDefault(SuperweaponBansInfo.OptionId, "0")) : mask) & bit) != 0;
				var item = ScrollItemWidget.Setup(template, Selected, () =>
				{
					if (editingDisabled())
						return;
					mask ^= bit;
					orderManager.IssueOrder(Order.Command($"option {SuperweaponBansInfo.OptionId} {mask.ToString(CultureInfo.InvariantCulture)}"));
				});
				item.IsDisabled = editingDisabled;
				item.Get<LabelWidget>("LABEL").GetText = () => (Selected() ? "✓ " : "") + name;
				panel.AddChild(item);
			}

			dropdown.GetPopupSafeBounds = () => IosScreenMetrics.SnapshotFor(Game.Renderer.Resolution).SafeBounds;
			dropdown.PreparePanel = popup => LobbyOptionPickerLayout.Prepare((ScrollPanelWidget)popup,
				IosScreenMetrics.SnapshotFor(Game.Renderer.Resolution), Platform.IsIOS);
			// Attach directly: a normal single-choice dropdown closes after each click.
			dropdown.AttachPanel(panel);
		}
	}
}

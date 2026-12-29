using System;
using System.Collections.Generic;
using System.Linq;
using OpenRA.Mods.Common.Widgets.Logic.Ingame;
using OpenRA.Primitives;
using OpenRA.Graphics;
using OpenRA.Widgets;

namespace OpenRA.Mods.Common.Widgets.Logic
{
	public sealed class ConnectionDialogLayout
	{
		public WidgetBounds Panel { get; }
		public WidgetBounds Title { get; }
		public WidgetBounds Header { get; }
		public WidgetBounds Details { get; }
		public WidgetBounds Actions { get; }
		public int Gap { get; }

		public ConnectionDialogLayout(IosScreenSnapshot screen, bool connecting = false, bool fullPage = false, WidgetBounds? artworkBounds = null)
		{
			if (fullPage)
			{
				var safe = screen.SafeBounds;
				var border = screen.IsCompactPhone ? screen.LogicalPoints(2) : 0;
				Panel = artworkBounds ?? new WidgetBounds(safe.X + border, safe.Y + border,
					Math.Max(1, safe.Width - 2 * border), Math.Max(1, safe.Height - 2 * border));
				Gap = screen.LogicalPoints(12);
				var contentWidth = Math.Min(Panel.Width - 2 * Gap, screen.LogicalPoints(screen.IsCompactPhone ? 680 : 960));
				var left = (Panel.Width - contentWidth) / 2;
				var titleHeight = Math.Min(screen.LogicalPoints(48), Panel.Height / 6);
				var actionHeight = Math.Min(screen.LogicalPoints(56), Panel.Height / 5);
				Header = new WidgetBounds(Gap, Gap, Panel.Width - 2 * Gap, screen.LogicalPoints(56));
				Title = new WidgetBounds(left, Header.Bottom + Gap, contentWidth, titleHeight);
				var actionWidth = Math.Min(contentWidth, screen.LogicalPoints(240));
				Actions = new WidgetBounds(left + contentWidth - actionWidth, Panel.Height - Gap - actionHeight, actionWidth, actionHeight);
				var availableHeight = Math.Max(1, Actions.Y - Title.Bottom - 2 * Gap);
				var detailHeight = Math.Min(availableHeight, screen.LogicalPoints(screen.IsCompactPhone ? 180 : 300));
				Details = new WidgetBounds(left, Title.Bottom + Gap + (availableHeight - detailHeight) / 2, contentWidth, detailHeight);
				return;
			}
			Panel = MultiplayerScreenLayout.ContentBounds(screen, 680, connecting ? 280 : 400);
			Gap = screen.LogicalPoints(screen.IsCompactPhone ? 8 : 12);
			var inset = screen.LogicalPoints(screen.IsCompactPhone ? 24 : 32);
			var width = Math.Max(1, Panel.Width - 2 * inset);
			Title = new WidgetBounds(inset, inset, width, screen.LogicalPoints(40));
			Actions = new WidgetBounds(inset, Panel.Height - inset - screen.LogicalPoints(56), width, screen.LogicalPoints(56));
			Details = new WidgetBounds(inset, Title.Bottom + Gap, width, Math.Max(1, Actions.Y - Title.Bottom - 2 * Gap));
		}
	}

	// Presentation only: existing connection logic owns state, password and callbacks.
	public sealed class ConnectionDialogLayoutLogic : ChromeLogic
	{
		readonly Widget root;
		readonly ScrollPanelWidget details;
		readonly Dictionary<LabelWidget, Func<string>> originalText = new();
		string previousState;

		[ObjectCreator.UseCtor]
		public ConnectionDialogLayoutLogic(Widget widget)
		{
			root = widget;
			details = root.Get<ScrollPanelWidget>("CONNECTION_DETAILS");
		}

		public override void Tick()
		{
			// Capture after all sibling constructors have installed live text bindings.
			if (originalText.Count == 0)
				foreach (var label in details.Children.OfType<LabelWidget>().Concat(
					details.GetOrNull("CONNECTION_STAGES")?.Children.OfType<LabelWidget>() ?? Enumerable.Empty<LabelWidget>()))
					originalText.Add(label, label.GetText);

			var screen = SovietOnlineLayout.Screen(Game.Renderer.Resolution);
			var actions = root.Get("CONNECTION_ACTIONS");
			var buttons = actions.Children.OfType<ButtonWidget>().Where(b => b.IsVisible()).ToArray();
			if (root.Id == "CONNECTIONFAILED_PANEL" && root.GetOrNull<PasswordFieldWidget>("PASSWORD")?.IsVisible() == true)
				buttons = buttons.OrderBy(b => b.Id == "RETRY_BUTTON" ? 1 : 0).ToArray();
			var state = screen.EffectiveSize + "/" + screen.NativePointSize + "/" + screen.SafeBounds + "/" +
				string.Join("|", originalText.Select(p => p.Key.IsVisible() + ":" + p.Value())) + "/" +
				string.Join("|", buttons.Select(b => b.Id));
			if (state == previousState)
				return;
			previousState = state;

			var fullPage = root.Id == "CONNECTING_PANEL";
			WidgetBounds? artworkBounds = null;
			if (!SovietOnlineLayout.Enabled && root.GetOrNull("FULL_ART") != null && Platform.IsIOS && !screen.IsCompactPhone)
			{
				var wide = (double)screen.EffectiveSize.Width / screen.EffectiveSize.Height >= 1.39;
				var images = ChromeProvider.TryGetPanelImages(wide ? "cc-ranked-tablet-wide-match" : "cc-ranked-tablet-match");
				if (images != null && images.Length > 4 && images[4] != null)
				{
					var fit = ButtonWidget.AspectFitBounds(new Rectangle(0, 0, screen.EffectiveSize.Width, screen.EffectiveSize.Height), images[4].Bounds.Size);
					artworkBounds = new WidgetBounds(fit.X, fit.Y, fit.Width, fit.Height);
				}
			}
			var layout = new ConnectionDialogLayout(screen, root.Id == "CONNECTING_PANEL", fullPage, artworkBounds);
			if (fullPage && root.GetOrNull("CONNECTION_HEADER") is Widget header)
			{
				header.Bounds = layout.Header;
				var brand = header.Get<ImageWidget>("CONNECTION_BRAND");
				var height = Math.Max(1, header.Bounds.Height - 2 * layout.Gap);
				var brandWidth = Math.Min(header.Bounds.Width, height * 562 / 122);
				brand.Bounds = new WidgetBounds((header.Bounds.Width - brandWidth) / 2, layout.Gap, brandWidth, height);
			}

			if (root.GetOrNull("FULL_ART") != null)
			{
				var phone = IosMenuLayoutPolicy.Create(Platform.IsIOS, screen).IsPhone;
				var art = root.Get("FULL_ART");
				art.Bounds = new WidgetBounds(0, 0, layout.Panel.Width, layout.Panel.Height);
				art.IsVisible = () => true;
				var scene = root.Get("SCENE");
				scene.Bounds = new WidgetBounds(layout.Panel.Width * 3 / 100, layout.Panel.Height * 20 / 100,
					layout.Panel.Width * 44 / 100, layout.Panel.Height * 58 / 100);
				scene.IsVisible = () => false;
			}
			root.Bounds = layout.Panel;
			(root.GetOrNull("CONNECTING_TITLE") ?? root.Get("TITLE")).Bounds = layout.Title;
			if (root.Id == "CONNECTIONFAILED_PANEL" && root.GetOrNull<PasswordFieldWidget>("PASSWORD")?.IsVisible() == true)
			{
				root.Get<LabelWidget>("TITLE").Align = TextAlign.Center;
				root.Get<ButtonWidget>("RETRY_BUTTON").Background = "lobby-metal-primary";
			}
			details.Bounds = layout.Details;
			actions.Bounds = layout.Actions;
			if (SovietOnlineLayout.Enabled)
			{
				SovietOnlineLayout.Skin(root);
				SovietOnlineLayout.Chassis(root);
				foreach (var id in new[] { "RANKED_CONNECTION_FRAME", "CONNECTION_HEADER", "FULL_ART" })
					if (root.GetOrNull(id) is Widget layer)
						layer.IsVisible = () => false;

				var title = root.Get<LabelWidget>(fullPage ? "CONNECTING_TITLE" : "TITLE");
				if (fullPage)
				{
					title.Bounds = layout.Header;
					details.Bounds.Y = title.Bounds.Bottom + layout.Gap;
					details.Bounds.Height = Math.Max(1, actions.Bounds.Y - layout.Gap - details.Bounds.Y);
				}
				SovietOnlineLayout.Title(root, title);

				// The menu is still rendered behind this safe-area-sized dialog.
				// Keep its illustration out of the gutters, with no input surface of its own.
				var backdrop = root.GetOrNull<BackgroundWidget>("CONNECTION_GUTTER");
				if (backdrop == null)
				{
					backdrop = new BackgroundWidget { Id = "CONNECTION_GUTTER", Parent = root, IgnoreMouseOver = true };
					root.Children.Insert(0, backdrop);
				}

				backdrop.Background = SovietOnlineLayout.Header;
				backdrop.Bounds = new WidgetBounds(-root.Bounds.X, -root.Bounds.Y,
					screen.EffectiveSize.Width, screen.EffectiveSize.Height);
			}
			details.ItemSpacing = layout.Gap;
			details.TopBottomSpacing = 0;
			details.CollapseHiddenChildren = true;
			details.ScrollbarWidth = screen.LogicalPoints(48);
			var passwordPrompt = root.Id == "CONNECTIONFAILED_PANEL" && root.GetOrNull<PasswordFieldWidget>("PASSWORD")?.IsVisible() == true;
			var width = Math.Max(1, layout.Details.Width - (fullPage || passwordPrompt ? 0 : details.ScrollbarWidth + layout.Gap));
			if (passwordPrompt)
				root.Get<LabelWidget>("CONNECTION_ERROR").GetColor = () => Color.FromArgb(255, 255, 132, 119);
			foreach (var child in details.Children)
			{
				child.Bounds.X = fullPage ? layout.Gap : 0;
				child.Bounds.Width = Math.Max(1, width - (fullPage ? 2 * layout.Gap : 0));
				if (child is LabelWidget label)
				{
					var font = Game.Renderer.Fonts[label.Font];
					var words = WidgetUtils.WrapText(originalText[label](), width, font);
					var wrapped = IosSupportPowerTooltipPolicy.FitText(words, width, int.MaxValue,
						text => new Size(font.Measure(text).X, font.Measure(text).Y));
					label.GetText = () => wrapped;
					label.WordWrap = false;
					if (fullPage)
						label.Align = TextAlign.Center;
					label.VAlign = TextVAlign.Top;
					label.Bounds.Height = Math.Max(screen.LogicalPoints(28), font.Measure(wrapped).Y + screen.LogicalPoints(6));
				}
				else if (child is TextFieldWidget)
					child.Bounds.Height = screen.LogicalPoints(48);
			}

			if (fullPage && details.GetOrNull("CONNECTION_STAGES") is Widget stages)
			{
				var otherChildren = details.Children.Where(c => c != stages && c.IsVisible()).ToArray();
				var remainingHeight = details.Bounds.Height - otherChildren.Sum(c => c.Bounds.Height) - otherChildren.Length * details.ItemSpacing;
				stages.Bounds.Height = Math.Max(1, Math.Min(screen.LogicalPoints(screen.IsCompactPhone ? 110 : 220), remainingHeight));
				for (var step = 0; step < 3; step++)
				{
					var columnWidth = stages.Bounds.Width / 3;
					var label = stages.Get<LabelWidget>("CONNECTION_STEP_" + step);
					var iconSize = Math.Max(1, Math.Min(screen.LogicalPoints(screen.IsCompactPhone ? 64 : 120), stages.Bounds.Height * 2 / 3));
					var icon = stages.Get<ImageWidget>("CONNECTION_ICON_" + step);
					icon.Bounds = new WidgetBounds(step * columnWidth + (columnWidth - iconSize) / 2, 0, iconSize, iconSize);
					var stageInset = iconSize;
					label.Bounds = new WidgetBounds(step * columnWidth + layout.Gap, stageInset,
						Math.Max(1, columnWidth - 2 * layout.Gap), stages.Bounds.Height - stageInset);
					var font = Game.Renderer.Fonts[label.Font];
					var text = IosSupportPowerTooltipPolicy.FitText(originalText[label](), label.Bounds.Width, int.MaxValue,
						value => new Size(font.Measure(value).X, font.Measure(value).Y));
					label.WordWrap = false;
					label.AlignIndividualLines = true;
					label.Align = TextAlign.Center;
					label.VAlign = TextVAlign.Top;
					label.GetText = () => text;
				}
			}

			if (fullPage || passwordPrompt)
			{
				var visibleChildren = details.Children.Where(c => c.IsVisible()).ToArray();
				var contentHeight = visibleChildren.Sum(c => c.Bounds.Height) + Math.Max(0, visibleChildren.Length - 1) * details.ItemSpacing;
				details.TopBottomSpacing = Math.Max(0, (details.Bounds.Height - contentHeight) / 2);
			}
			details.Layout.AdjustChildren();
			details.ScrollBar = details.ContentHeight > details.Bounds.Height ? ScrollBar.Right : ScrollBar.Hidden;
			var buttonWidth = buttons.Length == 0 ? 0 : (layout.Actions.Width - layout.Gap * (buttons.Length - 1)) / buttons.Length;
			for (var i = 0; i < buttons.Length; i++)
				buttons[i].Bounds = new WidgetBounds(i * (buttonWidth + layout.Gap), 0, buttonWidth, layout.Actions.Height);
		}
	}
}

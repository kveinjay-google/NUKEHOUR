using System;
using System.Collections.Generic;
using System.Linq;
using OpenRA.Primitives;
using OpenRA.Widgets;

namespace OpenRA.Mods.Common.Widgets.Logic
{
	// Pause and saved games share a non-interactive header. The brand is fitted to
	// its native aspect ratio, independent of translation and touch scaling.
	sealed class SovietMenuRail : Widget
	{
		public SovietMenuRail() { IgnoreMouseOver = true; }
		SovietMenuRail(SovietMenuRail other) : base(other) { }
		public override Widget Clone() => new SovietMenuRail(this);

		public override void Draw()
		{
			var bounds = RenderBounds;
			WidgetUtils.FillRectWithColor(bounds, Color.FromArgb(190, 10, 10, 10));
			WidgetUtils.FillRectWithColor(new Rectangle(bounds.X, bounds.Bottom - 1, bounds.Width, 1),
				Color.FromArgb(70, 211, 195, 169));
		}

		internal static void PlaceBrand(ImageWidget logo, WidgetBounds area)
		{
			logo.ImageCollection = "nh-front-logo";
			logo.ImageName = "brand";
			logo.SpacedWordmark = true;
			logo.Bounds = area;
		}

		internal static void PlaceTitle(LabelWidget title, LabelWidget accent, WidgetBounds area, int gap)
		{
			title.Align = TextAlign.Left;
			title.CenterVerticallyOnGlyphs = true;
			title.TextColor = Color.FromArgb(255, 251, 246, 234);
			title.Font = area.Height >= 46 ? "Title" : area.Height >= 36 ? "SettingsTitle" : "IosTouchLabel";
			title.Bounds = area;
			if (Game.Renderer.Fonts[title.Font].Measure(title.GetText()).X > area.Width)
				title.Font = "SettingsBold";
			if (accent == null)
				return;

			var width = Game.Renderer.Fonts[title.Font].Measure(title.GetText()).X;
			var left = area.X + width + 2 * gap;
			accent.Font = area.Height >= 46 ? "SettingsBold" : "Bold";
			accent.CenterVerticallyOnGlyphs = true;
			accent.TextColor = Color.FromArgb(255, 235, 179, 100);
			accent.Bounds = new WidgetBounds(left, area.Y + area.Height / 16, Math.Max(0, area.Right - left), area.Height);
			accent.Visible = FluentProvider.CurrentLanguage.StartsWith("zh", StringComparison.OrdinalIgnoreCase) &&
				Game.Renderer.Fonts[accent.Font].Measure(accent.GetText()).X <= accent.Bounds.Width;
		}
	}

	public sealed class IngameCommandLayout
	{
		public WidgetBounds Content { get; }
		public WidgetBounds Header { get; }
		internal WidgetBounds Brand { get; }
		public WidgetBounds Navigation { get; }
		public WidgetBounds Information { get; }
		public int ActionHeight { get; }
		public int TabHeight { get; }
		public int SidebarRow => Math.Max(1, Navigation.Height / 6);
		readonly int gap;
		readonly bool sovietConsole;
		readonly bool sideTabs;
		string Control => sovietConsole ? "soviet-console-control" : "match-options-control";
		readonly IosScreenSnapshot screen;
		readonly Dictionary<LabelWidget, Func<string>> originalText = new();
		readonly Dictionary<ButtonWidget, Func<string>> originalButtonText = new();

		public static WidgetBounds[] StatsColumns(int width, int target)
		{
			var actions = Math.Min(width, 2 * target);
			var text = width - actions;
			var name = text * 40 / 100;
			var faction = text * 35 / 100;
			return new[] { new WidgetBounds(0, 0, name, target), new WidgetBounds(name, 0, faction, target),
				new WidgetBounds(name + faction, 0, text - name - faction, target), new WidgetBounds(text, 0, actions, target) };
		}

		public void RestoreTextBindings()
		{
			foreach (var entry in originalText) entry.Key.GetText = entry.Value;
			originalText.Clear();
			foreach (var entry in originalButtonText) entry.Key.GetText = entry.Value;
			originalButtonText.Clear();
		}

		public void ApplyMusic(Widget music, Widget shell, ModData modData)
		{
			if (music.GetOrNull("COMMAND_MUSIC_SHELL") == null)
			{
				var art = shell.Clone();
				art.Id = "COMMAND_MUSIC_SHELL";
				music.AddChild(art);
				music.Children.Remove(art);
				music.Children.Insert(0, art);
			}
			music.Bounds = new WidgetBounds(0, 0, screen.EffectiveSize.Width, screen.EffectiveSize.Height);
			Set(music, "COMMAND_MUSIC_SHELL", 0, 0, music.Bounds.Width, music.Bounds.Height);
			var listWidth = Content.Width * 55 / 100;
			var rightX = Content.X + listWidth + gap;
			var rightWidth = Content.Right - rightX;
			var header = music.Get("LABEL_CONTAINER");
			header.Bounds = new WidgetBounds(Content.X, Content.Y, listWidth, TabHeight);
			Set(header, "TITLE", gap, 0, listWidth - 2 * gap, TabHeight);
			var type = header.GetOrNull("TYPE");
			if (type != null) type.IsVisible = () => false;
			var list = music.Get<ScrollPanelWidget>("MUSIC_LIST");
			Scroll(list, listWidth, Content.Height - 2 * TabHeight - 2 * gap);
			list.Bounds.X = Content.X;
			list.Bounds.Y = header.Bounds.Bottom + gap;
			foreach (var row in list.Children)
			{
				row.Bounds.Width = listWidth - TabHeight - 2 * gap;
				row.Bounds.Height = ActionHeight;
				Set(row, "TITLE", gap, 0, row.Bounds.Width - 2 * TabHeight - gap, ActionHeight);
				Set(row, "LENGTH", row.Bounds.Width - 2 * TabHeight, 0, 2 * TabHeight - gap, ActionHeight);
				var label = row.Get<LabelWithTooltipWidget>("TITLE");
				if (!originalText.ContainsKey(label))
				{
					var fullTitle = label.GetTooltipText?.Invoke();
					if (string.IsNullOrEmpty(fullTitle)) fullTitle = label.GetText();
					label.GetText = () => fullTitle;
					label.GetTooltipText = () => fullTitle;
				}
				Fit(label);
			}
			list.Layout.AdjustChildren();
			var controlScroll = music.GetOrNull<ScrollPanelWidget>("COMMAND_MUSIC_SCROLL");
			if (controlScroll == null)
			{
				controlScroll = new ScrollPanelWidget(modData) { Id = "COMMAND_MUSIC_SCROLL", ScrollBar = ScrollBar.Hidden };
				var body = new ContainerWidget { Id = "COMMAND_MUSIC_BODY" };
				music.AddChild(controlScroll);
				controlScroll.AddChild(body);
				foreach (var id in new[] { "TIME_LABEL", "BUTTONS", "SHUFFLE", "REPEAT" })
				{
					var child = music.Get(id);
					child.Parent.Children.Remove(child);
					body.AddChild(child);
				}
			}
			Scroll(controlScroll, rightWidth, Content.Height - TabHeight - gap);
			controlScroll.Bounds.X = rightX;
			controlScroll.Bounds.Y = Content.Y;
			controlScroll.ScrollbarWidth = 0;
			Set(music, "TIME_LABEL", 0, 0, rightWidth, TabHeight);
			var buttons = music.Get("BUTTONS");
			var toggleRows = screen.IsCompactPhone ? 2 : 1;
			buttons.Bounds = new WidgetBounds(0, TabHeight + gap, rightWidth, ActionHeight + (toggleRows + 1) * TabHeight + 2 * gap);
			foreach (var (id, index) in new[] { ("BUTTON_PREV", 0), ("BUTTON_PLAY", 1), ("BUTTON_PAUSE", 1), ("BUTTON_STOP", 2), ("BUTTON_NEXT", 3) })
			{
				var button = buttons.Get<ButtonWidget>(id);
				var bw = (rightWidth - 3 * gap) / 4;
				button.Bounds = new WidgetBounds(index * (bw + gap), 0, bw, ActionHeight);
				foreach (var image in button.Children)
				{
					image.Bounds.X = (bw - image.Bounds.Width) / 2;
					image.Bounds.Y = (ActionHeight - image.Bounds.Height) / 2;
				}
			}
			var togglesY = buttons.Bounds.Y + ActionHeight + gap;
			Set(music, "SHUFFLE", 0, togglesY, toggleRows == 2 ? rightWidth : rightWidth / 2, TabHeight);
			Set(music, "REPEAT", toggleRows == 2 ? 0 : rightWidth / 2, togglesY + (toggleRows - 1) * TabHeight,
				toggleRows == 2 ? rightWidth : rightWidth / 2, TabHeight);
			Set(buttons, "MUSIC_SLIDER", 0, ActionHeight + toggleRows * TabHeight + 2 * gap, rightWidth, TabHeight);
			Set(music, "COMMAND_MUSIC_BODY", 0, 0, rightWidth, buttons.Bounds.Bottom + gap);
			controlScroll.ContentHeight = buttons.Bounds.Bottom + gap;
			Set(music, "BACK_BUTTON", Content.Right - rightWidth, Content.Bottom - TabHeight, rightWidth, TabHeight);
			Set(music, "MUTE_LABEL", Content.X, Content.Bottom - TabHeight, listWidth, TabHeight);
			Set(music, "NO_MUSIC_LABEL", Content.X, Header.Bottom + gap, listWidth, 3 * TabHeight);
			LobbyLogic.ApplySovietLobbyStyle(music, Platform.IsIOS);
			var empty = music.Get("NO_MUSIC_LABEL");
			var line = 0;
			foreach (var label in empty.Children.OfType<LabelWidget>())
			{
				label.Bounds = new WidgetBounds(gap, line++ * TabHeight, listWidth - 2 * gap, TabHeight);
				Fit(label, true);
			}
			Fit(music.Get<LabelWidget>("MUTE_LABEL"));
		}

		public IngameCommandLayout(IosScreenSnapshot screen, bool sovietConsole = false, bool touch = false)
		{
			this.screen = screen;
			this.sovietConsole = sovietConsole;
			if (sovietConsole)
			{
				sideTabs = IosMenuLayoutPolicy.Create(touch, screen).IsPhone;
				var safe = screen.SafeBounds;
				var rail = screen.LogicalPoints(12);
				var edge = sideTabs ? rail : Math.Max(rail, safe.Width / 24);
				var left = Math.Max(safe.Left, edge);
				var top = Math.Max(safe.Top, rail);
				Content = new WidgetBounds(left, top,
					Math.Max(1, Math.Min(safe.Right, screen.EffectiveSize.Width - edge) - left),
					Math.Max(1, Math.Min(safe.Bottom, screen.EffectiveSize.Height - rail) - top));
				gap = screen.LogicalPoints(sideTabs ? 6 : 12);
				ActionHeight = screen.LogicalPoints(sideTabs ? (screen.NativePointSize.Height < 360 ? 44 : 52) : 62);
				TabHeight = screen.LogicalPoints(sideTabs ? 44 : 56);
				var end = Content.Bottom - ActionHeight - gap;
				var brandWidth = Math.Min(Content.Width * 22 / 100, screen.LogicalPoints(sideTabs ? 140 : 218));
				Brand = new WidgetBounds(left, top, brandWidth, screen.LogicalPoints(sideTabs ? 34 : 52));
				if (sideTabs)
				{
					// A second horizontal header would steal an entire slider row on phones.
					Header = new WidgetBounds(Brand.Right + 2 * gap, top, Content.Width - brandWidth - 2 * gap, Brand.Height);
					var start = Header.Bottom + gap;
					Navigation = new WidgetBounds(left, start, Content.Width * 22 / 100, end - start);
					var bodyLeft = Navigation.Right + gap;
					Information = new WidgetBounds(bodyLeft, start, Math.Max(1, Content.Right - bodyLeft), Math.Max(1, end - start));
				}
				else
				{
					var start = Math.Max(Brand.Right + 2 * gap, left + Content.Width / 4);
					var width = Math.Min(Content.Right - start, Content.Width * 62 / 100);
					Navigation = new WidgetBounds(start, top, width, TabHeight);
					Header = new WidgetBounds(left, Navigation.Bottom + gap, Content.Width, screen.LogicalPoints(60));
					var bodyTop = Header.Bottom + gap;
					Information = new WidgetBounds(left, bodyTop, Content.Width, Math.Max(1, end - bodyTop));
				}
				return;
			}
			var frameContent = MultiplayerScreenLayout.ContentBounds(screen, compactPhone: screen.IsCompactPhone);
			var railClearance = screen.LogicalPoints(12);
			Content = new WidgetBounds(frameContent.X + railClearance, frameContent.Y + railClearance,
				Math.Max(1, frameContent.Width - 2 * railClearance), Math.Max(1, frameContent.Height - 2 * railClearance));
			gap = screen.LogicalPoints(screen.IsCompactPhone ? 6 : 16);
			ActionHeight = screen.LogicalPoints(56);
			TabHeight = screen.LogicalPoints(48);
			Header = new WidgetBounds(Content.X, Content.Y, Content.Width,
				screen.LogicalPoints(screen.IsCompactPhone ? 44 : 64));
			var navWidth = Math.Max(screen.LogicalPoints(120), Content.Width * 16 / 100);
			var y = Header.Bottom + gap;
			var bottomClearance = ActionHeight + 2 * gap;
			var contentHeight = Math.Max(1, Content.Bottom - bottomClearance - y);
			Navigation = new WidgetBounds(Content.X, y, navWidth, contentHeight);
			Information = new WidgetBounds(Navigation.Right + gap, y, Content.Right - Navigation.Right - gap, contentHeight);
		}

		static void Set(Widget root, string id, int x, int y, int width, int height)
		{
			var child = root.GetOrNull(id);
			if (child != null)
				child.Bounds = new WidgetBounds(x, y, Math.Max(1, width), Math.Max(1, height));
		}

		void Scroll(ScrollPanelWidget scroll, int width, int height)
		{
			scroll.Bounds = new WidgetBounds(0, 0, Math.Max(1, width), Math.Max(1, height));
			scroll.ScrollBar = ScrollBar.Hidden;
			scroll.ScrollbarWidth = 0;
			scroll.EnableContentDragging = true;
			scroll.ContentDragThreshold = screen.LogicalPoints(8);
			scroll.TopBottomSpacing = gap;
			scroll.ItemSpacing = gap;
		}

		void Fit(LabelWidget label, bool multiline = false)
		{
			if (!originalText.TryGetValue(label, out var getText))
				originalText[label] = getText = label.GetText;
			label.GetText = () =>
			{
				var font = Game.Renderer.Fonts[label.Font];
				Size Measure(string text) => new Size(font.Measure(text).X, font.Measure(text).Y);
				return multiline ? Ingame.IosSupportPowerTooltipPolicy.FitText(getText(), label.Bounds.Width, label.Bounds.Height, Measure) :
					Ingame.IosSupportPowerTooltipPolicy.FitSingleLine(getText(), label.Bounds.Width, Measure);
			};
		}

		int ObjectiveText(Widget row, string id, int y, int width, ModData modData)
		{
			var checkbox = row.Get<CheckboxWidget>(id);
			var label = row.GetOrNull<LabelWidget>(id + "_COPY");
			if (label == null)
			{
				label = new LabelWidget(modData) { Id = id + "_COPY", VAlign = TextVAlign.Top };
				label.GetText = checkbox.GetText;
				row.AddChild(label);
			}
			checkbox.GetText = () => "";
			label.Font = Platform.IsIOS ? "IosRegular" : "SettingsRegular";
			label.Bounds = new WidgetBounds(TabHeight + gap, y, Math.Max(1, width - TabHeight - 2 * gap), int.MaxValue);
			Fit(label, true);
			var height = Math.Max(TabHeight, Game.Renderer.Fonts[label.Font].Measure(label.GetText()).Y);
			label.Bounds.Height = height;
			checkbox.Bounds = new WidgetBounds(0, y, TabHeight, TabHeight);
			return height;
		}

		public void Apply(Widget root, ModData modData)
		{
			root.Bounds = new WidgetBounds(0, 0, screen.EffectiveSize.Width, screen.EffectiveSize.Height);
			Set(root, "MENU_SHELL", 0, 0, root.Bounds.Width, root.Bounds.Height);
			Set(root, "INGAME_SOVIET_SHELL", 0, 0, root.Bounds.Width, root.Bounds.Height);
			var brandWidth = Math.Min(Content.Width, screen.LogicalPoints(300));
			Set(root, "SHELL_BRAND", (root.Bounds.Width - brandWidth) / 2,
				Header.Y, brandWidth, Header.Height);
			Set(root, "SHELL_TITLE", Header.X, Header.Y, Header.Width, Header.Height);
			Set(root, "PANEL_ROOT", Content.X, Navigation.Y, Content.Width, Information.Bottom - Navigation.Y);
			var nav = root.Get<ScrollPanelWidget>("MENU_NAV");
			Scroll(nav, Navigation.Width, Content.Bottom - Navigation.Y);
			nav.Bounds.X = Navigation.X;
			nav.Bounds.Y = Navigation.Y;
			var commands = root.Get("MENU_BUTTONS");
			commands.Bounds = new WidgetBounds(gap, gap, nav.Bounds.Width - nav.ScrollbarWidth - 2 * gap, 0);
			var commandButtons = commands.Children.OfType<ButtonWidget>().ToArray();
			var columns = 1;
			var commandHeight = screen.IsCompactPhone && commandButtons.Length > 0 ?
				Math.Max(screen.LogicalPoints(40), (nav.Bounds.Height - (commandButtons.Length + 1) * gap) / commandButtons.Length) : ActionHeight;
			var cellWidth = (commands.Bounds.Width - (columns - 1) * gap) / columns;
			for (var i = 0; i < commandButtons.Length; i++)
			{
				var button = commandButtons[i];
				button.Bounds = new WidgetBounds(
					i % columns * (cellWidth + gap),
					i / columns * (commandHeight + gap), cellWidth, commandHeight);
				button.IsHighlighted = () => button.Id == "RESUME";
				if (!originalButtonText.TryGetValue(button, out var text)) originalButtonText[button] = text = button.GetText;
				button.GetText = () => Ingame.IosSupportPowerTooltipPolicy.FitSingleLine(text(), button.Bounds.Width - 2 * Math.Min(gap, screen.LogicalPoints(6)),
					value => new Size(Game.Renderer.Fonts[button.Font].Measure(value).X, 1));
			}
			var rows = (commandButtons.Length + columns - 1) / columns;
			commands.Bounds.Height = rows == 0 ? 0 : rows * commandHeight + (rows - 1) * gap;
			nav.ContentHeight = commands.Bounds.Bottom + gap;
			// Keep commands in their original container so availability and callbacks survive reflow.
			// The right action row and footer share the same shell as the information panel.
			if (commandButtons.Any(b => b.Id == "RESUME") &&
				commandButtons.All(b => b.Id is "RESUME" or "SAVE_GAME" or "LOAD_GAME" or "RESTART" or "SETTINGS" or "MUSIC" or "SURRENDER" or "ABORT_MISSION" or "MORE"))
			{
				nav.Background = null;
				nav.Bounds = new WidgetBounds(Content.X, Navigation.Y, Content.Width, Content.Bottom - Navigation.Y);
				commands.Bounds = new WidgetBounds(0, 0, nav.Bounds.Width, nav.Bounds.Height - gap);
				var footerTop = commands.Bounds.Height - ActionHeight;
				var order = sovietConsole
					? new[] { "ABORT_MISSION", "SURRENDER", "RESTART", "LOAD_GAME", "SAVE_GAME", "MUSIC", "RESUME" }
					: new[] { "LOAD_GAME", "SAVE_GAME", "MUSIC", "RESTART", "SURRENDER", "ABORT_MISSION", "RESUME" };
				if (sovietConsole)
				{
					// The fixed action row must not capture touches intended for tabs or sliders.
					nav.Bounds = new WidgetBounds(Content.X, Content.Bottom - ActionHeight, Content.Width, ActionHeight);
					nav.TopBottomSpacing = 0;
					nav.EnableContentDragging = false;
					commands.Bounds = new WidgetBounds(0, 0, Content.Width, ActionHeight);
					footerTop = 0;
				}
				var footer = commandButtons.Where(b => b.Id != "SETTINGS").OrderBy(b => Array.IndexOf(order, b.Id)).ToArray();
				var footerGap = Math.Min(gap, screen.LogicalPoints(10));
				for (var i = 0; i < footer.Length; i++)
				{
					var left = i * (Content.Width + footerGap) / footer.Length;
					var right = i == footer.Length - 1 ? Content.Width : (i + 1) * (Content.Width + footerGap) / footer.Length - footerGap;
					footer[i].Bounds = new WidgetBounds(left, footerTop, right - left, ActionHeight);
				}
				foreach (var button in commandButtons.Except(footer))
					button.Bounds = new WidgetBounds(0, SidebarRow, Navigation.Width, Math.Max(1, SidebarRow - gap));

				nav.ContentHeight = commands.Bounds.Bottom + nav.TopBottomSpacing;
			}
			var info = root.GetOrNull("GAME_INFO_PANEL");
			LobbyLogic.ApplySovietLobbyStyle(root, Platform.IsIOS);
			if (sovietConsole)
			{
				if (root.GetOrNull("INGAME_SOVIET_SHELL") is BackgroundWidget shell)
					shell.Background = "nh-front-inner";
				if (root.GetOrNull("COMMAND_TITLE_BAR") is SovietMenuRail bar)
					bar.Bounds = new WidgetBounds(0, 0, root.Bounds.Width, sideTabs ? Header.Bottom + gap / 2 : Navigation.Bottom);
				if (root.GetOrNull("SHELL_BRAND") is ImageWidget logo)
					SovietMenuRail.PlaceBrand(logo, Brand);
				if (root.GetOrNull("SHELL_TITLE") is LabelWidget title)
					SovietMenuRail.PlaceTitle(title, root.GetOrNull<LabelWidget>("COMMAND_ACCENT"), Header, gap);
			}
			nav.Background = null;
			if (info != null)
				LayoutInfo(info, modData);
			foreach (var button in commandButtons)
			{
				var resume = button.Id == "RESUME";
				button.Background = resume ? (sovietConsole ? "soviet-console-primary" : "match-options-red") : Control;
				button.Font = "SettingsBold";
				if (sovietConsole)
				{
					button.IsHighlighted = () => false;
					if (button.Id is "ABORT_MISSION" or "SURRENDER")
						button.GetColor = () => Color.FromArgb(255, 255, 168, 145);
					if (originalButtonText.TryGetValue(button, out var text))
						button.Font = ConsoleFont(button.Bounds.Width - 2 * gap, button.Bounds.Height, text(), resume);
				}
			}
			var chat = root.GetOrNull("CHAT_CONTAINER");
			if (chat?.LogicObjects != null)
				foreach (var logic in chat.LogicObjects.OfType<IngameChatLogic>())
					logic.ApplyCommandMenuLayout(Platform.IsIOS);
		}

		void LayoutInfo(Widget info, ModData modData)
		{
			info.Bounds = new WidgetBounds(0, 0, Content.Width, Information.Bottom - Navigation.Y);
			if (info.GetOrNull("BACKGROUND") is BackgroundWidget surface)
			{
				surface.Background = sovietConsole ? "soviet-console-panel" : Control;
				surface.Bounds = new WidgetBounds(Information.X - Content.X, Information.Y - Navigation.Y, Information.Width, Information.Height);
			}
			Set(info, "TITLE", 0, 0, info.Bounds.Width, TabHeight);
			Fit(info.Get<LabelWidget>("TITLE"));
			foreach (var tabs in info.Children.Where(c => c.Id?.StartsWith("TAB_CONTAINER_", StringComparison.Ordinal) == true))
			{
				var buttons = tabs.Children.OfType<ButtonWidget>().ToArray();
				var tabHeight = Math.Max(1,
					(Navigation.Height - Math.Max(0, buttons.Length - 1) * gap) / Math.Max(1, buttons.Length));
				var pitch = tabHeight + gap;
				tabs.Bounds = new WidgetBounds(Navigation.X - Content.X, 0, Navigation.Width, Navigation.Height);
				for (var i = 0; i < buttons.Length; i++)
				{
					buttons[i].Bounds = new WidgetBounds(0, i * pitch, Navigation.Width, tabHeight);
					buttons[i].Background = Control;
					buttons[i].Font = "SettingsBold";
					if (sovietConsole)
					{
						var span = (sideTabs ? Navigation.Height : Navigation.Width) + gap;
						var from = i * span / buttons.Length;
						var length = (i + 1) * span / buttons.Length - gap - from;
						buttons[i].Bounds = sideTabs ? new WidgetBounds(0, from, Navigation.Width, length)
							: new WidgetBounds(from, 0, length, Navigation.Height);
						StyleConsoleTab(buttons[i]);
					}
				}
			}
			var bodyY = 0;
			if (sovietConsole)
				bodyY = Information.Y - Navigation.Y;
			foreach (var id in new[] { "STATS_PANEL", "MAP_PANEL", "OBJECTIVES_PANEL", "DEBUG_PANEL", "CHAT_PANEL", "LOBBY_OPTIONS_PANEL", "LIVE_SETTINGS_PANEL" })
			{
				var container = info.Children.FirstOrDefault(c => c.Id == id);
				if (container == null)
					continue;
				container.Bounds = new WidgetBounds(Information.X - Content.X, bodyY, Information.Width, Math.Max(1, info.Bounds.Height - bodyY));
				if (id == "LIVE_SETTINGS_PANEL")
				{
					if (sovietConsole)
					{
						LayoutConsoleSettings(container);
						continue;
					}

					var toggle = container.GetOrNull<CheckboxWidget>("LIVE_QUICKBAR_ICONS_ONLY");
					var cells = container.Children.Where(c => c != toggle).ToArray();
					var columns = Information.Width >= screen.LogicalPoints(toggle != null ? 360 : 440) ? 2 : 1;
					var cellWidth = (Information.Width - (columns + 1) * gap) / columns;
					var rows = (cells.Length + columns - 1) / columns;
					var compact = toggle != null && Information.Height < screen.LogicalPoints(184);
					var spacing = compact ? screen.LogicalPoints(3) : gap;
					var toggleHeight = screen.LogicalPoints(compact ? 36 : 44);
					var cardArea = Information.Height - (toggle == null ? 0 : toggleHeight + spacing);
					var rowHeight = Math.Clamp((cardArea - (rows + 1) * spacing) / Math.Max(1, rows), 1, screen.LogicalPoints(156));
					var top = (cardArea - rows * rowHeight - (rows - 1) * spacing) / 2;
					for (var i = 0; i < cells.Length; i++)
					{
						cells[i].Bounds = new WidgetBounds(gap + i % columns * (cellWidth + gap), top + i / columns * (rowHeight + spacing), cellWidth, rowHeight);
						if (cells[i].GetOrNull("VALUE") is SliderWidget stepper) stepper.TouchBackground = "match-options-control";
						if (cells[i] is BackgroundWidget card) card.Background = "match-options-control";
						if (compact)
						{
							var split = cellWidth * 46 / 100;
							Set(cells[i], "LABEL", spacing, 0, split - 2 * spacing, rowHeight);
							Fit(cells[i].Get<LabelWidget>("LABEL"), multiline: true);
							Set(cells[i], "VALUE", split, 0, cellWidth - split - spacing, rowHeight);
						}
						else
						{
							Set(cells[i], "LABEL", 0, 0, cellWidth, rowHeight * 2 / 5);
							Set(cells[i], "VALUE", cellWidth / 8, rowHeight * 2 / 5, cellWidth * 3 / 4, Math.Max(1, rowHeight * 3 / 5 - gap));
						}
					}
					if (toggle != null)
					{
						var width = Math.Min(Information.Width - 2 * gap, screen.LogicalPoints(260));
						toggle.Bounds = new WidgetBounds((Information.Width - width) / 2, top + rows * (rowHeight + spacing), width, toggleHeight);
						toggle.LabelWidth = Math.Max(1, width - 64);
					}
					continue;
				}
				foreach (var page in container.Children.ToArray())
				{
					if (page.Id == "COMMAND_PAGE_SCROLL" || page.Id is "NUKEHOUR_MATCH_STATS" or "SKIRMISH_STATS" or "SCRIPT_ERROR_PANEL" or "MISSION_OBJECTIVES" or "MAP_PANEL")
					{
						var scroll = page as ScrollPanelWidget;
						var body = page;
						if (scroll == null)
						{
							// Reparent without Removed(): keep world event subscriptions alive.
							container.Children.Remove(page);
							scroll = new ScrollPanelWidget(modData) { Id = "COMMAND_PAGE_SCROLL" };
							container.AddChild(scroll);
							scroll.AddChild(page);
						}
						else body = scroll.Children[0];
						Scroll(scroll, container.Bounds.Width, container.Bounds.Height);
						body.Bounds = new WidgetBounds(gap, gap, container.Bounds.Width - TabHeight - 2 * gap,
							body.Id == "MAP_PANEL" ? container.Bounds.Height - 2 * gap : Math.Max(screen.LogicalPoints(400), container.Bounds.Height - 2 * gap));
						LayoutPage(body, modData);
						scroll.ContentHeight = body.Bounds.Bottom + gap;
						continue;
					}
					page.Bounds = new WidgetBounds(0, 0, container.Bounds.Width, container.Bounds.Height);
					LayoutPage(page, modData);
				}
			}
		}

		string ConsoleFont(int width, int height, string text, bool prominent = false)
		{
			var size = screen.LogicalPoints((sideTabs ? 18 : 24) + (prominent ? 4 : 0));
			if (Game.Renderer == null)
				return "SettingsBold";
			foreach (var (name, points) in ConsoleFonts)
				if (points <= size && points + 6 <= height && Game.Renderer.Fonts[name].Measure(text).X <= width)
					return name;
			return "Bold";
		}

		static readonly (string Name, int Size)[] ConsoleFonts =
		{
			("Title", 32), ("SettingsTitle", 26), ("BigBold", 24), ("IosTouchLabel", 20), ("SettingsBold", 18)
		};

		void StyleConsoleTab(ButtonWidget button)
		{
			var width = button.Bounds.Width;
			var height = button.Bounds.Height;
			button.Background = "nh-tab";
			button.Align = TextAlign.Center;
			button.Font = ConsoleFont(width - 2 * gap, height, button.GetText());
			button.TruncateLabel = true;
			button.Shadow = false;
		}

		void LayoutConsoleSettings(Widget container)
		{
			var rows = container.Children;
			if (rows.Count == 0) return;
			var pad = screen.LogicalPoints(sideTabs ? 14 : 36);
			var width = container.Bounds.Width - 2 * pad;
			var available = container.Bounds.Height - 2 * gap;
			var stride = Math.Min(available / rows.Count, screen.LogicalPoints(sideTabs ? 66 : 108));
			var top = (container.Bounds.Height - stride * rows.Count) / 2;
			var rowGap = Math.Clamp(stride - screen.LogicalPoints(44), 0, gap / 2);
			var height = Math.Max(1, stride - rowGap);
			var step = Math.Min(height, screen.LogicalPoints(sideTabs ? 48 : 54));
			var stepWidth = Math.Min(width / 7, step * 6 / 5);
			var readout = Math.Min(width / 6, screen.LogicalPoints(sideTabs ? 62 : 84));
			var split = width * (sideTabs ? 30 : 27) / 100;
			var right = width - readout - gap - stepWidth;
			for (var i = 0; i < rows.Count; i++)
			{
				var row = rows[i];
				row.Bounds = new WidgetBounds(pad, top + stride * i, width, height);
				if (row is CheckboxWidget toggle)
				{
					toggle.ConfigureConsoleSwitch(screen.LogicalPoints(sideTabs ? 112 : 140), step);
					toggle.Font = ConsoleFont(toggle.LabelWidth - gap, height, toggle.GetText());
					continue;
				}

				if (row is BackgroundWidget card) card.Background = null;
				var divider = row.GetOrNull("ROW_RULE");
				if (divider != null)
				{
					divider.Bounds = new WidgetBounds(0, height + rowGap / 2 - 1, width, 1);
					divider.Visible = i < rows.Count - 1;
				}

				var label = row.Get<LabelWidget>("LABEL");
				label.Bounds = new WidgetBounds(0, 0, split - gap, height);
				label.Align = TextAlign.Left;
				label.CenterVerticallyOnGlyphs = true;
				label.TextColor = Color.FromArgb(255, 248, 241, 228);
				var labelText = originalText.TryGetValue(label, out var source) ? source : label.GetText;
				label.Font = ConsoleFont(label.Bounds.Width, height, labelText());
				Fit(label);
				var slider = row.Get<SliderWidget>("VALUE");
				var trackWidth = Math.Max(1, right - split - stepWidth - gap);
				var trackHeight = Math.Min(step, Math.Max(1, trackWidth / 3));
				slider.Bounds = new WidgetBounds(split + stepWidth + gap / 2, (height - trackHeight) / 2, trackWidth, trackHeight);
				slider.DirectTouch = true;
				slider.Track = "soviet-console-card";
				slider.FillTrack = "soviet-console-fill";
				slider.Thumb = "soviet-console-primary";
				slider.TrackHeight = Math.Max(2, trackHeight * 2 / 5);
				slider.FillInset = Math.Max(1, slider.TrackHeight / 5);
				slider.ThumbWidth = slider.ThumbHeight = Math.Max(2, Math.Min(trackHeight / 2 * 2, screen.LogicalPoints(sideTabs ? 44 : 48)));
				var minus = row.Get<ButtonWidget>("MINUS");
				var plus = row.Get<ButtonWidget>("PLUS");
				minus.Bounds = new WidgetBounds(split, (height - step) / 2, stepWidth, step);
				plus.Bounds = new WidgetBounds(right, (height - step) / 2, stepWidth, step);
				minus.Background = plus.Background = Control;
				minus.Font = plus.Font = step >= 50 ? "Title" : "SettingsTitle";
				var value = row.Get<LabelWidget>("READOUT");
				value.Bounds = new WidgetBounds(width - readout, 0, readout, height);
				value.Font = ConsoleFont(readout, height, "100%", true);
				value.CenterVerticallyOnGlyphs = true;
			}
		}

		void LayoutPage(Widget page, ModData modData)
		{
			var width = page.Bounds.Width;
			var height = page.Bounds.Height;
			if (page.Id == "COMMAND_SCORES")
			{
				var list = page.Get<ScrollPanelWidget>("SCORE_ROWS");
				var rowHeight = Math.Min(TabHeight, Math.Max(screen.LogicalPoints(32), height / 5));
				Scroll(list, width, height - rowHeight);
				list.Background = null;
				list.Bounds.Y = rowHeight;
				list.ItemSpacing = 0;
				foreach (var row in list.Children.Append(page.Get("SCORE_HEADER")))
				{
					row.Bounds = new WidgetBounds(gap, 0, width - 2 * gap, rowHeight);
					var badge = row.GetOrNull("PLAYER_COLOR");
					var inset = badge == null ? 0 : rowHeight / 2;
					Set(row, "PLAYER_COLOR", 0, rowHeight / 3, rowHeight / 3, rowHeight / 3);
					var index = 0;
					foreach (var label in row.Children.OfType<LabelWidget>())
					{
						var left = index == 0 ? inset : row.Bounds.Width * (36 + 16 * (index - 1)) / 100;
						var right = row.Bounds.Width * (36 + 16 * index) / 100;
						label.Bounds = new WidgetBounds(left, 0, right - left, rowHeight);
						Fit(label);
						index++;
					}
				}
				list.Layout.AdjustChildren();
			}
			else if (page.Id == "COMMAND_BRIEFING")
			{
				var list = (ScrollPanelWidget)page;
				Scroll(list, width, height);
				list.Background = null;
				foreach (var line in list.Children.OfType<LabelWidget>())
				{
					if (!originalText.TryGetValue(line, out var source)) originalText[line] = source = line.GetText;
					var font = Game.Renderer.Fonts[line.Font];
					var text = WidgetUtils.WrapText(source(), width - 4 * gap, font);
					line.GetText = () => text;
					line.Bounds = new WidgetBounds(2 * gap, 0, width - 4 * gap, font.Measure(text).Y + gap);
				}
				list.Layout.AdjustChildren();
			}
			else if (page.Id == "DEBUG_PANEL")
			{
				var scroll = page.GetOrNull<ScrollPanelWidget>("COMMAND_DEBUG_SCROLL");
				if (scroll == null)
				{
					var children = page.Children.ToArray();
					page.Children.Clear();
					scroll = new ScrollPanelWidget(modData) { Id = "COMMAND_DEBUG_SCROLL" };
					page.AddChild(scroll);
					var body = new ContainerWidget { Id = "COMMAND_DEBUG_BODY" };
					scroll.AddChild(body);
					foreach (var child in children)
						body.AddChild(child);
				}
				Scroll(scroll, width, height);
				scroll.Background = null;
				var content = scroll.Get("COMMAND_DEBUG_BODY");
				var columns = width >= screen.LogicalPoints(screen.IsCompactPhone ? 360 : 560) ? 2 : 1;
				var rowGap = Math.Max(2, gap / 2);
				var rowHeight = Math.Clamp((height - 2 * gap - 4 * rowGap) / 5, screen.LogicalPoints(sovietConsole ? 44 : 34), ActionHeight);
				var cy = 0;
				var col = 0;
				var previousColumns = columns;
				foreach (var child in content.Children)
				{
					if (child is LabelWidget) child.IsVisible = () => false;
					if (child is not ButtonWidget button || !child.IsVisible()) continue;
					var count = child is CheckboxWidget || width < screen.LogicalPoints(440) ? columns : 4;
					if (count != previousColumns && col != 0) { cy += rowHeight + rowGap; col = 0; }
					previousColumns = count;
					var cellWidth = (width - (count + 1) * gap) / count;
					child.Bounds = new WidgetBounds(gap + col * (cellWidth + gap), cy, cellWidth, rowHeight);
					button.Font = "SettingsRegular";
					if (child is CheckboxWidget toggle)
					{
						if (sovietConsole)
						{
							toggle.ConfigureConsoleSwitch(Math.Min(cellWidth / 2, screen.LogicalPoints(sideTabs ? 96 : 120)), rowHeight);
							toggle.Font = ConsoleFont(toggle.LabelWidth - gap, rowHeight, toggle.GetText());
						}
						else
						{
							toggle.ToggleSwitch = true;
							toggle.LabelOnLeft = true;
							toggle.LabelWidth = Math.Max(1, cellWidth - screen.LogicalPoints(64));
						}
					}
					else button.Background = Control;
					if (++col == count) { cy += rowHeight + rowGap; col = 0; }
				}
				if (col != 0) cy += rowHeight + rowGap;
				content.Bounds = new WidgetBounds(0, gap, width, cy);
				scroll.ContentHeight = content.Bounds.Bottom + gap;
			}
			else if (page.Id == "LOBBY_OPTIONS_PANEL")
			{
				var scroll = page.Children.OfType<ScrollPanelWidget>().FirstOrDefault();
				if (scroll == null) return;
				Scroll(scroll, width, height);
				scroll.Background = null;
				var options = scroll.Get("LOBBY_OPTIONS");
				// Template rows may contain unused columns. Pack only populated controls.
				if (options.Children.Any(row => row.Id != "INGAME_OPTION_CELL"))
				{
					var rows = options.Children.ToArray();
					options.Children.Clear();
					foreach (var row in rows)
						foreach (var control in row.Children.OfType<ButtonWidget>().Where(control => control.IsVisible()).ToArray())
						{
							var cell = new ContainerWidget { Id = "INGAME_OPTION_CELL" };
							var description = row.GetOrNull(control.Id + "_DESC");
							row.Children.Remove(control);
							cell.AddChild(control);
							if (description != null)
							{
								row.Children.Remove(description);
								cell.AddChild(description);
							}
							options.AddChild(cell);
						}
				}

				var contentWidth = width - scroll.ScrollbarWidth - 2 * gap;
				var columns = contentWidth >= screen.LogicalPoints(360) ? 2 : 1;
				var cellWidth = (contentWidth - gap * (columns - 1)) / columns;
				var rowHeight = Math.Max(screen.LogicalPoints(40), Math.Min(ActionHeight, screen.LogicalPoints(48)));
				for (var i = 0; i < options.Children.Count; i++)
				{
					var cell = options.Children[i];
					cell.Bounds = new WidgetBounds(i % columns * (cellWidth + gap), i / columns * (rowHeight + gap), cellWidth, rowHeight);
					var control = cell.Children.OfType<ButtonWidget>().First();
					if (control is CheckboxWidget checkbox)
					{
						checkbox.Bounds = new WidgetBounds(0, 0, cellWidth, rowHeight);
						if (sovietConsole)
						{
							checkbox.ConfigureConsoleSwitch(Math.Min(cellWidth / 2, screen.LogicalPoints(sideTabs ? 96 : 120)), rowHeight);
							checkbox.Font = ConsoleFont(checkbox.LabelWidth - gap, rowHeight, checkbox.GetText());
						}
						else
						{
							checkbox.ToggleSwitch = true;
							checkbox.LabelOnLeft = true;
							checkbox.LabelWidth = Math.Max(1, cellWidth - screen.LogicalPoints(56));
							checkbox.Font = "SettingsRegular";
						}
					}
					else
					{
						control.Background = Control;
						var labelWidth = cellWidth * 48 / 100;
						Set(cell, control.Id + "_DESC", 0, 0, labelWidth - gap, rowHeight);
						control.Bounds = new WidgetBounds(labelWidth, 0, cellWidth - labelWidth, rowHeight);
					}
				}
				var rowsHeight = (options.Children.Count + columns - 1) / columns * (rowHeight + gap);
				options.Bounds = new WidgetBounds(gap, gap, contentWidth, rowsHeight);
				scroll.ContentHeight = rowsHeight + 2 * gap;
			}
			else if (page.Id == "CHAT_CONTAINER")
			{
				Set(page, "CHAT_CHROME", 0, 0, width, height);
				Set(page, "CHAT_MODE", 0, height - ActionHeight, 2 * TabHeight, ActionHeight);
				var sendWidth = Math.Min(width / 5, 2 * TabHeight);
				Set(page, "CHAT_TEXTFIELD", 2 * TabHeight + gap, height - ActionHeight, width - 2 * TabHeight - 2 * gap - sendWidth, ActionHeight);
				Set(page, "CHAT_SEND", width - sendWidth, height - ActionHeight, sendWidth, ActionHeight);
				foreach (var button in page.Get("CHAT_CHROME").Children.OfType<ButtonWidget>())
					button.Background = Control;
				Set(page, "CHAT_SCROLLPANEL", 0, 0, width, height - ActionHeight - gap);
			}
			else if (page.Id == "MAP_PANEL")
			{
				var mapWidth = width * 42 / 100;
				Set(page, "PREVIEW_BG", 0, 0, mapWidth, height);
				Set(page, "MAP_PREVIEW", gap, gap, mapWidth - 2 * gap, height - 2 * gap);
				Set(page, "MAP_DESCRIPTION_PANEL", mapWidth + gap, 0, width - mapWidth - gap, height);
				var description = page.Get<LabelWidget>("MAP_DESCRIPTION");
				description.Bounds.Width = width - mapWidth - TabHeight - 3 * gap;
				description.Bounds.Height = screen.LogicalPoints(2000);
				Fit(description, true);
				description.Bounds.Height = Game.Renderer.Fonts[description.Font].Measure(description.GetText()).Y + gap;
				page.Get<ScrollPanelWidget>("MAP_DESCRIPTION_PANEL").Layout.AdjustChildren();
			}
			else if (page.Id == "MISSION_OBJECTIVES")
			{
				Set(page, "MISSION", 0, 0, width / 3, TabHeight);
				Set(page, "MISSION_STATUS", width / 3, 0, width * 2 / 3, TabHeight);
				var scroll = page.Get<ScrollPanelWidget>("OBJECTIVES_PANEL");
				Scroll(scroll, width, height - TabHeight - gap);
				scroll.Bounds.Y = TabHeight + gap;
				foreach (var row in scroll.Children)
				{
					row.Bounds.Width = width - TabHeight;
					Set(row, "OBJECTIVE_TYPE", gap, 0, row.Bounds.Width - 2 * gap, TabHeight);
					row.Bounds.Height = TabHeight + ObjectiveText(row, "OBJECTIVE_STATUS", TabHeight, row.Bounds.Width, modData) + gap;
				}
					scroll.Layout.AdjustChildren();
			}
			else if (page.Id == "SCRIPT_ERROR_PANEL")
			{
				var y = 0;
				foreach (var id in new[] { "DESCA", "DESCB", "DESCC" })
				{
					var label = page.Get<LabelWidget>(id);
					label.Bounds = new WidgetBounds(gap, y, width - 2 * gap, TabHeight * 2);
					Fit(label, true);
					y += 2 * TabHeight + gap;
				}
				Set(page, "SCRIPT_ERROR_MESSAGE_PANEL", 0, y, width, Math.Max(TabHeight, height - y));
			}
			else if (page.Id == "SKIRMISH_STATS")
			{
				var objective = page.Get("OBJECTIVE");
				var objectiveHeight = TabHeight + ObjectiveText(objective, "STATS_CHECKBOX", TabHeight, width, modData) + gap;
				Set(page, "OBJECTIVE", 0, 0, width, objectiveHeight);
				Set(page, "MISSION", TabHeight + gap, 0, width / 3 - TabHeight - gap, TabHeight);
				Set(page, "STATS_STATUS", width / 3, 0, width * 2 / 3 - gap, TabHeight);
				Set(page, "STATS_HEADERS", 0, objectiveHeight + gap, width - TabHeight, TabHeight);
				var scroll = page.Get<ScrollPanelWidget>("PLAYER_LIST");
				Scroll(scroll, width, Math.Max(2 * TabHeight, height - objectiveHeight - TabHeight - 2 * gap));
				scroll.Bounds.Y = objectiveHeight + TabHeight + 2 * gap;
				page.Bounds.Height = Math.Max(height, scroll.Bounds.Bottom);
				foreach (var row in scroll.Children.Append(page.Get("STATS_HEADERS")))
				{
					row.Bounds.Width = width - TabHeight;
					row.Bounds.Height = TabHeight;
					var w = row.Bounds.Width;
					var cols = StatsColumns(w, TabHeight);
					Set(row, "PROFILE", 0, (TabHeight - 16) / 2, 16, 16);
					Set(row, "PROFILE_TOOLTIP", 0, (TabHeight - 16) / 2, 16, 16);
					Set(row, "NAME", 20, 0, cols[0].Width - 20, TabHeight);
					var flag = row.GetOrNull("FACTIONFLAG");
					if (flag != null) flag.IsVisible = () => false;
					Set(row, "FACTION", cols[1].X, 0, cols[1].Width, TabHeight);
					Set(row, "SCORE", cols[2].X, 0, cols[2].Width, TabHeight);
					Set(row, "TEAM", gap, 0, cols[2].X - gap, TabHeight);
					Set(row, "TEAM_SCORE", cols[2].X, 0, cols[2].Width, TabHeight);
					Set(row, "ACTIONS", cols[3].X, 0, cols[3].Width, TabHeight);
					Set(row, "MUTE", w - 2 * TabHeight, 0, TabHeight, TabHeight);
					Set(row, "KICK", w - TabHeight, 0, TabHeight, TabHeight);
					foreach (var label in row.Children.OfType<LabelWidget>()) Fit(label);
				}
				scroll.Layout.AdjustChildren();
			}
		}
	}
}

using System;
using System.Collections.Generic;
using System.Linq;
using OpenRA.Primitives;
using OpenRA.Graphics;
using OpenRA.Widgets;

namespace OpenRA.Mods.Common.Widgets.Logic
{
	public sealed class AiDifficultyChoice
	{
		public readonly string Title;
		public readonly AiDifficultyProfile Profile;
		public readonly bool Selected;
		public readonly Action Apply;
		public readonly string DescriptionKey;

		public AiDifficultyChoice(string title, AiDifficultyProfile profile, bool selected, Action apply, string descriptionKey = null)
		{
			Title = title;
			Profile = profile == null ? null : AiDifficultyCatalog.Normalize(profile);
			Selected = selected;
			Apply = apply;
			DescriptionKey = descriptionKey;
		}
	}

	public sealed class AiDifficultyPickerLayout
	{
		public const int PageSize = 8;
		public WidgetBounds Panel { get; }
		public WidgetBounds Title { get; }
		public WidgetBounds Choices { get; }
		public WidgetBounds Details { get; }
		public WidgetBounds Cancel { get; }
		public WidgetBounds Confirm { get; }
		public WidgetBounds Pagination { get; }
		public int Gap { get; }
		public int RowHeight { get; }

		public AiDifficultyPickerLayout(IosScreenSnapshot screen)
		{
			var safe = screen.SafeBounds;
			var size = screen.EffectiveSize;
			var rail = screen.LogicalPoints(22);
			Gap = screen.LogicalPoints(10);
			Panel = new WidgetBounds(0, 0, size.Width, size.Height);
			// The frame reaches the display edges. Content clears both rails and device cutouts.
			var pad = Math.Max(rail, Math.Max(safe.X, size.Width - safe.Right));
			var top = Math.Max(rail, safe.Y);
			var bottom = Math.Max(rail, size.Height - safe.Bottom);
			var inner = Math.Max(1, size.Width - 2 * pad);
			Title = new WidgetBounds(pad, top, inner, screen.LogicalPoints(34));
			var footerHeight = screen.LogicalPoints(44);
			var buttonWidth = Math.Min(screen.LogicalPoints(190), (inner - 2 * Gap) / 3);
			Cancel = new WidgetBounds(pad, size.Height - bottom - footerHeight, buttonWidth, footerHeight);
			Confirm = new WidgetBounds(size.Width - pad - buttonWidth, Cancel.Y, buttonWidth, footerHeight);
			Pagination = new WidgetBounds(Cancel.Right + Gap, Cancel.Y, Math.Max(1, Confirm.X - Cancel.Right - 2 * Gap), footerHeight);
			var bodyTop = Title.Bottom + Gap;
			var bodyHeight = Math.Max(1, Cancel.Y - Gap - bodyTop);
			var listWidth = (inner - Gap) * 49 / 100;
			Choices = new WidgetBounds(pad, bodyTop, listWidth, bodyHeight);
			Details = new WidgetBounds(Choices.Right + Gap, bodyTop, inner - listWidth - Gap, bodyHeight);
			RowHeight = Math.Max(1, (bodyHeight - 3 * Gap) / 4);
		}

		public WidgetBounds Choice(int index)
		{
			var width = Math.Max(1, (Choices.Width - Gap) / 2);
			return new WidgetBounds(index % 2 * (width + Gap), index / 2 * (RowHeight + Gap), width, RowHeight);
		}

		// Fit insignias within 80% of their former artwork area, preserving the full hit target.
		public static WidgetBounds IconBox(WidgetBounds cell)
		{
			var width = Math.Max(1, cell.Width * 32 / 100);
			var height = Math.Max(1, cell.Height * 64 / 100);
			return new WidgetBounds(cell.Width * 5 / 100, (cell.Height - height) / 2, width, height);
		}

		public static int PageCount(int count) => Math.Max(1, (Math.Max(0, count) + PageSize - 1) / PageSize);
	}

	// A child modal retains the room/settings context and consumes all background input.
	public sealed class AiDifficultyPicker : Widget
	{
		readonly ModData modData;
		readonly AiDifficultyChoice[] choices;
		readonly Func<bool> isValid;
		readonly LobbyPosterPanelWidget panel;
		readonly LobbyPosterBackdropWidget backdrop;
		readonly LabelWidget title;
		readonly Widget list;
		readonly LobbyPosterPanelWidget details;
		readonly Widget pagination;
		AiDifficultyPickerLayout layout;
		int page;
		readonly LobbyPosterButtonWidget cancel, confirm;
		AiDifficultyChoice selected;
		IosScreenSnapshot lastScreen;

		public static void Show(ModData modData, IEnumerable<AiDifficultyChoice> choices, Func<bool> isValid = null)
		{
			var values = choices.ToArray();
			if (values.Length == 0)
				return;
			Ui.KeyboardFocusWidget?.YieldKeyboardFocus();
			var parent = Ui.CurrentWindow() ?? Ui.Root;
			parent.AddChild(new AiDifficultyPicker(modData, values, isValid ?? (() => true)));
		}

		AiDifficultyPicker(ModData modData, AiDifficultyChoice[] choices, Func<bool> isValid)
		{
			this.modData = modData;
			this.choices = choices;
			this.isValid = isValid;
			selected = choices.FirstOrDefault(c => c.Selected) ?? choices[0];
			page = Array.IndexOf(choices, selected) / AiDifficultyPickerLayout.PageSize;
			backdrop = new LobbyPosterBackdropWidget();
			AddChild(backdrop);
			panel = new LobbyPosterPanelWidget { Background = "" };
			AddChild(panel);
			title = new LabelWidget(modData) { Text = "ai-picker-title", Font = "SettingsTitle", Align = TextAlign.Center };
			panel.AddChild(title);
			list = new ContainerWidget { Id = "DIFFICULTY_GRID" };
			panel.AddChild(list);
			details = new LobbyPosterPanelWidget { Background = LobbyPosterArt.RoomPanel };
			panel.AddChild(details);
			pagination = new ContainerWidget { Id = "DIFFICULTY_PAGES" };
			panel.AddChild(pagination);
			cancel = CreateButton("button-back", Close);
			confirm = CreateButton("button-prompt-confirm", () =>
			{
				var valid = isValid();
				Close();
				if (valid) selected.Apply();
			});
			confirm.Background = LobbyPosterArt.RoomPrimary;
			Relayout();
		}

		LobbyPosterButtonWidget CreateButton(string key, Action click)
		{
			var button = new LobbyPosterButtonWidget(modData)
			{
				Text = key, Background = LobbyPosterArt.RoomControl, Font = "SettingsBold", OnClick = click
			};
			panel.AddChild(button);
			return button;
		}

		void Relayout()
		{
			lastScreen = IosScreenMetrics.SnapshotFor(Game.Renderer.Resolution, forTouchControls: true);
			layout = new AiDifficultyPickerLayout(lastScreen);
			Bounds = new WidgetBounds(-Parent?.RenderOrigin.X ?? 0, -Parent?.RenderOrigin.Y ?? 0,
				lastScreen.EffectiveSize.Width, lastScreen.EffectiveSize.Height);
			backdrop.Bounds = layout.Panel;
			panel.Bounds = layout.Panel;
			title.Bounds = layout.Title;
			if (LobbyPosterArt.SovietConsole)
				SovietOnlineLayout.Plate(panel, "CONSOLE_TITLE_PLATE", title.Bounds, SovietOnlineLayout.Header);
			list.Bounds = layout.Choices;
			details.Bounds = layout.Details;
			cancel.Bounds = layout.Cancel;
			confirm.Bounds = layout.Confirm;
			pagination.Bounds = layout.Pagination;
			cancel.Font = confirm.Font = lastScreen.LogicalPerPoint >= 1.5 ? "IosBold" : "SettingsBold";
			title.Font = lastScreen.LogicalPerPoint >= 1.5 ? "IosTitle" : "SettingsTitle";
			RefreshChoices();
			RefreshDetails();
		}

		void RefreshChoices()
		{
			list.RemoveChildren();
			pagination.RemoveChildren();
			var first = page * AiDifficultyPickerLayout.PageSize;
			for (var i = first; i < Math.Min(first + AiDifficultyPickerLayout.PageSize, choices.Length); i++)
			{
				var choice = choices[i];
				var cell = layout.Choice(i - first);
				var button = new LobbyPosterButtonWidget(modData)
				{
					Id = "DIFFICULTY_" + i, Bounds = cell, Background = LobbyPosterArt.RoomControl,
					GetText = () => "", IsHighlighted = () => selected == choice,
					OnClick = () => { selected = choice; RefreshDetails(); }
				};
				var iconBox = AiDifficultyPickerLayout.IconBox(cell);
				AddInsignia(button, choice.Profile, iconBox);
				AddSeparator(button, "DIFFICULTY_CARD_DIVIDER", new WidgetBounds(cell.Width * 40 / 100,
					cell.Height / 5, Math.Max(1, lastScreen.LogicalPoints(1)), cell.Height * 3 / 5), vertical: true);
				var labelBox = new WidgetBounds(cell.Width * 44 / 100, 0, cell.Width * 51 / 100, cell.Height);
				AddText(button, choice.Title, labelBox, centered: true, preferredFont: "DifficultyLabel");
				list.AddChild(button);
			}

			var pages = AiDifficultyPickerLayout.PageCount(choices.Length);
			if (pages <= 1) return;
			var height = pagination.Bounds.Height;
			var side = Math.Min(height, pagination.Bounds.Width / 3);
			AddPageArrow(0, "‹", -1, page == 0);
			AddPageArrow(pagination.Bounds.Width - side, "›", 1, page == pages - 1);
			AddText(pagination, $"{page + 1} / {pages}", new WidgetBounds(side, 0,
				Math.Max(1, pagination.Bounds.Width - 2 * side), height), false, true);

			void AddPageArrow(int x, string text, int offset, bool disabled)
			{
				pagination.AddChild(new LobbyPosterButtonWidget(modData)
				{
					Id = offset < 0 ? "PREVIOUS_DIFFICULTIES" : "NEXT_DIFFICULTIES",
					Bounds = new WidgetBounds(x, 0, side, height), GetText = () => text,
					Background = "", VisualHeight = 0, Font = "SettingsTitle", IsDisabled = () => disabled,
					OnClick = () => { page += offset; RefreshChoices(); }
				});
			}
		}

		void AddInsignia(Widget parent, AiDifficultyProfile profile, WidgetBounds box)
		{
			if (profile == null) return;
			var name = AiDifficultyCatalog.OfficialProfiles[AiDifficultyCatalog.TierIndex(profile.BaseDifficulty)].Id;
			var sprite = ChromeProvider.GetImage("ai-difficulty-insignias", name);
			parent.AddChild(new ImageWidget
			{
				Bounds = LobbyPosterPolicy.Fit((int)sprite.Size.X, (int)sprite.Size.Y, box),
				ImageCollection = "ai-difficulty-insignias", ImageName = name, StretchToFit = true
			});
		}

		void RefreshDetails()
		{
			foreach (var button in list.Children.OfType<ButtonWidget>())
				button.Background = button.IsHighlighted() ? LobbyPosterArt.RoomPrimary : LobbyPosterArt.RoomControl;
			details.RemoveChildren();
			var pad = lastScreen.LogicalPoints(16);
			var width = Math.Max(1, details.Bounds.Width - 2 * pad);
			var height = details.Bounds.Height;
			var line = Math.Max(1, lastScreen.LogicalPoints(1));
			var heroBottom = height * 42 / 100;
			details.AddChild(new ImageWidget
			{
				Id = "DIFFICULTY_HERO", ImageCollection = "ai-difficulty-details", ImageName = "hero", StretchToFit = true,
				Bounds = new WidgetBounds(pad / 2, pad / 2, details.Bounds.Width - pad, heroBottom - pad / 2)
			});
			AddInsignia(details, selected.Profile, new WidgetBounds(pad, pad, width, heroBottom - 2 * pad));
			AddSeparator(details, "DIFFICULTY_HERO_DIVIDER", new WidgetBounds(pad / 2, heroBottom,
				details.Bounds.Width - pad, line));
			var headingY = heroBottom + layout.Gap / 2;
			var titleHeight = Math.Min(lastScreen.LogicalPoints(40), height * 13 / 100);
			AddText(details, selected.Title, new WidgetBounds(pad, headingY, width, titleHeight), true);
			var profile = selected.Profile;
			var introduction = selected.DescriptionKey ?? (profile == null ? "ai-picker-map-bot" :
				profile.Id.StartsWith("custom-", StringComparison.Ordinal) ? "ai-picker-intro-custom" : "ai-picker-intro-" + profile.Id);
			var introY = headingY + titleHeight;
			var dividerY = height * 79 / 100;
			var introHeight = Math.Max(1, dividerY - introY - layout.Gap / 2);
			AddText(details, FluentProvider.GetMessage(introduction), new WidgetBounds(pad, introY, width, introHeight));
			if (profile == null) return;
			AddSeparator(details, "DIFFICULTY_STATS_DIVIDER", new WidgetBounds(pad, dividerY, width, line));
			var statY = dividerY + layout.Gap / 2;
			var statHeight = Math.Max(1, height - statY - pad / 2);
			var stats = profile.BaseDifficulty == "nightmare"
				? new[]
				{
					FluentProvider.GetMessage("ai-picker-stat-damage", "value", AiDifficultyRuntime.DamagePercent(profile) - 100),
					FluentProvider.GetMessage("ai-picker-stat-production", "value", AiDifficultyRuntime.ProductionTime(100, profile) - 100),
					FluentProvider.GetMessage("ai-picker-stat-passive", "value", AiDifficultyRuntime.PassiveIncome(profile))
				}
				: new[]
				{
					FluentProvider.GetMessage("ai-picker-stat-interval", "value", profile.AttackIntervalSeconds),
					FluentProvider.GetMessage("ai-picker-stat-wave", "value", profile.WaveSize),
					AiDifficultyRuntime.DamagePercent(profile) > 100
						? FluentProvider.GetMessage("ai-picker-stat-damage", "value", AiDifficultyRuntime.DamagePercent(profile) - 100)
						: FluentProvider.GetMessage("ai-picker-stat-speed", "value", profile.ProductionSpeedPercent)
				};
			for (var i = 0; i < stats.Length; i++)
			{
				var columnX = pad + i * width / 3;
				if (i > 0)
					AddSeparator(details, "DIFFICULTY_STAT_DIVIDER_" + i,
						new WidgetBounds(columnX, statY + statHeight / 8, line, statHeight * 3 / 4), vertical: true);
				AddText(details, stats[i], new WidgetBounds(columnX + layout.Gap / 2, statY,
					Math.Max(1, width / 3 - layout.Gap), statHeight), true, true).Id = "DIFFICULTY_STAT_" + i;
			}
		}

		static void AddSeparator(Widget parent, string id, WidgetBounds bounds, bool vertical = false)
		{
			parent.AddChild(new ImageWidget
			{
				Id = id, Bounds = bounds, ImageCollection = "ai-difficulty-dividers",
				ImageName = vertical ? "vertical" : "horizontal", StretchToFit = true
			});
		}

		LabelWidget AddText(Widget parent, string text, WidgetBounds box, bool bold = false, bool centered = false, string preferredFont = null)
		{
			var large = lastScreen.LogicalPerPoint >= 1.5;
			var font = preferredFont ?? (large ? (bold ? "IosBold" : "IosRegular") : (bold ? "SettingsTitle" : "SettingsRegular"));
			var label = new LabelWidget(modData)
			{
				Bounds = box, Font = font, Align = centered ? TextAlign.Center : TextAlign.Left,
				VAlign = TextVAlign.Middle, GetText = () => text
			};
			var candidates = preferredFont != null
				? new[] { font, "IosRegular", "SettingsRegular", "Regular", "Small" }
				: new[] { font, "SettingsBold", "SettingsRegular", "Bold", "Regular", "Small" };
			foreach (var candidate in candidates)
			{
				label.Font = candidate;
				SettingsLogic.BindWrappedSettingsLabel(label);
				var wrapped = label.GetText();
				var lastLine = wrapped.Split('\n').Last().Trim();
				var orphanedPunctuation = lastLine.Length == 1 && char.IsPunctuation(lastLine[0]);
				if (!orphanedPunctuation && Game.Renderer.Fonts[candidate].Measure(wrapped).Y <= box.Height) break;
			}
			parent.AddChild(label);
			return label;
		}

		public static string Characteristics(AiDifficultyProfile profile) => FluentProvider.GetMessage("ai-picker-characteristics",
			"style", AiDifficultySettingsLogic.StyleName(profile.Style), "interval", profile.AttackIntervalSeconds,
			"wave", profile.WaveSize, "expansion", profile.Expansion, "income", profile.IncomePercent,
			"speed", profile.ProductionSpeedPercent, "damage", AiDifficultyRuntime.DamagePercent(profile),
			"passive", AiDifficultyRuntime.PassiveIncome(profile));

		void Close() => Parent?.RemoveChild(this);

		public override void Tick()
		{
			if (!isValid()) { Close(); return; }
			var screen = IosScreenMetrics.SnapshotFor(Game.Renderer.Resolution, forTouchControls: true);
			if (!screen.Equals(lastScreen) || Bounds.X != -Parent.RenderOrigin.X || Bounds.Y != -Parent.RenderOrigin.Y)
				Relayout();
		}

		public override void Draw() { }
		public override bool HandleMouseInput(MouseInput mi) => true;
		public override bool HandleTextInput(string text) => true;
		public override bool HandleKeyPress(KeyInput e)
		{
			if (e.Event == KeyInputEvent.Down && e.Key == Keycode.ESCAPE) Close();
			if (e.Event == KeyInputEvent.Down && e.Key == Keycode.RETURN) confirm.OnClick();
			return true;
		}
	}
}

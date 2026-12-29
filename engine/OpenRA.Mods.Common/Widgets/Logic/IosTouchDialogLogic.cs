#region Copyright & License Information
/*
 * Copyright (c) The OpenRA Developers and Contributors
 * This file is part of OpenRA, which is free software. It is
 * made available under the terms of the GNU General Public License
 * as published by the Free Software Foundation, either version 3 of
 * the License, or (at your option) any later version.
 */
#endregion

using System;
using System.Collections.Generic;
using System.Linq;
using OpenRA.Primitives;
using OpenRA.Widgets;

namespace OpenRA.Mods.Common.Widgets.Logic
{
	public sealed class IosTouchDialogLogic : ChromeLogic
	{
		readonly Widget widget;
		Rectangle lastSafeBounds;
		Size lastResolution;
		int lastChildCount = -1;

		[ObjectCreator.UseCtor]
		public IosTouchDialogLogic(Widget widget)
		{
			this.widget = widget;
			ApplyLayout();
		}

		public override void Tick()
		{
			if (!Platform.IsIOS && widget.Id != "SAVE_RENAME_PROMPT" && !(widget is ConfirmationPromptWidget savePrompt && savePrompt.SaveArchiveStyle))
				return;

			var resolution = Game.Renderer.Resolution;
			var safeBounds = IosScreenMetrics.SnapshotFor(resolution).SafeBounds;
			if (resolution != lastResolution || safeBounds != lastSafeBounds || widget.Children.Count != lastChildCount)
				ApplyLayout();
		}

		public static void Relayout(Widget widget)
		{
			if (!Platform.IsIOS && widget.Id != "SAVE_RENAME_PROMPT" && !(widget is ConfirmationPromptWidget savePrompt && savePrompt.SaveArchiveStyle))
				return;

			var snapshot = IosScreenMetrics.SnapshotFor(Game.Renderer.Resolution);
			if (widget.Id is "TEXT_INPUT_PROMPT" or "SAVE_RENAME_PROMPT")
				LayoutTextInput(widget, snapshot);
			else
				LayoutButtonPrompt(widget, snapshot);
		}

		void ApplyLayout()
		{
			if (!Platform.IsIOS && widget.Id != "SAVE_RENAME_PROMPT" && !(widget is ConfirmationPromptWidget savePrompt && savePrompt.SaveArchiveStyle))
				return;

			Relayout(widget);
			lastResolution = Game.Renderer.Resolution;
			lastSafeBounds = IosScreenMetrics.SnapshotFor(lastResolution).SafeBounds;
			lastChildCount = widget.Children.Count;
		}

		static void LayoutButtonPrompt(Widget prompt, IosScreenSnapshot snapshot)
		{
			var title = prompt.Get<LabelWidget>("PROMPT_TITLE");
			var promptLabels = prompt.Children
				.OfType<LabelWidget>()
				.Where(label => label.Id == "PROMPT_TEXT")
				.ToArray();
			var contentLabels = promptLabels.Length > 1 ? promptLabels.Skip(1).ToArray() : promptLabels;
			var buttons = ActiveButtons(prompt);
			var layout = IosTouchDialogLayout.CreateConfirmation(
				snapshot, Math.Max(1, contentLabels.Length), Math.Max(1, buttons.Count), false,
				title.IsVisible(), prompt is ConfirmationPromptWidget);

			prompt.Bounds = Bounds(layout.Panel);
			title.Bounds = Bounds(layout.Title);
			FitLabel(title, "IosTitle", "SettingsTitle", "SettingsBold", "Bold", "Regular");

			for (var i = 0; i < contentLabels.Length; i++)
			{
				contentLabels[i].Bounds = Bounds(layout.PromptLineBounds(i));
				contentLabels[i].Font = Font("IosRegular", "Regular");
				contentLabels[i].WordWrap = true;
				FitLabel(contentLabels[i], "IosRegular", "SettingsRegular", "Regular", "Small");
			}

			for (var i = 0; i < buttons.Count; i++)
			{
				buttons[i].Bounds = Bounds(layout.ButtonBounds(i));
				buttons[i].Font = Font("IosBold", "Bold");
			}
		}

		static void LayoutTextInput(Widget prompt, IosScreenSnapshot snapshot)
		{
			var buttons = new List<ButtonWidget>
			{
				prompt.Get<ButtonWidget>("ACCEPT_BUTTON"),
				prompt.Get<ButtonWidget>("CANCEL_BUTTON")
			};
			var renameSave = prompt.Id == "SAVE_RENAME_PROMPT";
			if (renameSave && prompt.Parent is ReplayArchiveModalWidget overlay)
				overlay.Bounds = new WidgetBounds(-overlay.Parent.RenderOrigin.X, -overlay.Parent.RenderOrigin.Y,
					Game.Renderer.Resolution.Width, Game.Renderer.Resolution.Height);
			var layout = IosTouchDialogLayout.CreateConfirmation(snapshot, 1, buttons.Count, true, compactFrame: renameSave);

			prompt.Bounds = Bounds(layout.Panel);
			var title = prompt.Get<LabelWidget>("PROMPT_TITLE");
			title.Bounds = Bounds(layout.Title);
			FitLabel(title, "IosTitle", "SettingsTitle", "SettingsBold", "Bold", "Regular");

			var promptText = prompt.Get<LabelWidget>("PROMPT_TEXT");
			promptText.Bounds = Bounds(layout.PromptText);
			promptText.Font = Font("IosRegular", "Regular");
			promptText.WordWrap = true;

			var input = prompt.Get<TextFieldWidget>("INPUT_TEXT");
			input.Bounds = Bounds(layout.TextInput);
			input.Font = Font("IosRegular", input.Font);

			for (var i = 0; i < buttons.Count; i++)
			{
				buttons[i].Bounds = Bounds(layout.ButtonBounds(i));
				buttons[i].Font = Font("IosBold", "Bold");
			}
		}

		static List<ButtonWidget> ActiveButtons(Widget prompt)
		{
			var ids = prompt.Id == "THREEBUTTON_PROMPT"
				? new[] { "CANCEL_BUTTON", "OTHER_BUTTON", "CONFIRM_BUTTON" }
				: new[] { "CANCEL_BUTTON", "CONFIRM_BUTTON" };
			var candidates = ids
				.Select(prompt.GetOrNull<ButtonWidget>)
				.Where(button => button != null)
				.ToList();
			var visible = candidates.Where(button => button.IsVisible()).ToList();
			return visible.Count > 0 ? visible : candidates;
		}

		static void FitLabel(LabelWidget label, params string[] fonts)
		{
			label.WordWrap = true;
			foreach (var name in fonts)
			{
				if (!Game.Renderer.Fonts.TryGetValue(name, out var font))
					continue;

				label.Font = name;
				var text = WidgetUtils.WrapText(label.GetText() ?? "", Math.Max(1, label.Bounds.Width), font);
				var measured = font.Measure(text);
				if (measured.X <= label.Bounds.Width && measured.Y <= label.Bounds.Height)
					return;
			}
		}

		static string Font(string iosFont, string fallback) =>
			Game.Renderer.Fonts.ContainsKey(iosFont) ? iosFont : fallback;

		static WidgetBounds Bounds(Rectangle rectangle) =>
			new(rectangle.X, rectangle.Y, rectangle.Width, rectangle.Height);
	}
}

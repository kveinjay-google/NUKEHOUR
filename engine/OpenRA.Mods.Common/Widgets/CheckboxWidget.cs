#region Copyright & License Information
/*
 * Copyright (c) The OpenRA Developers and Contributors
 * This file is part of OpenRA, which is free software. It is made
 * available to you under the terms of the GNU General Public License
 * as published by the Free Software Foundation, either version 3 of
 * the License, or (at your option) any later version. For more
 * information, see COPYING.
 */
#endregion

using System;
using OpenRA.Graphics;
using OpenRA.Primitives;
using OpenRA.Widgets;

namespace OpenRA.Mods.Common.Widgets
{
	public class CheckboxWidget : ButtonWidget
	{
		public bool LabelOnLeft;
		public bool ToggleSwitch;
		public int LabelWidth;
		public bool WrapLabel;
		int consoleSwitchWidth;
		int consoleSwitchHeight;
		public new string Background = "checkbox";
		public string Checkmark = "tick";
		// Visual size is independent of the full touch target. Zero retains legacy layout.
		public int BoxSize;
		public Func<string> GetCheckmark;
		public Func<bool> IsChecked = () => false;

		readonly CachedTransform<(string, bool), CachedTransform<(bool, bool, bool, bool, bool), Sprite>> getCheckmarkImageCache
			= new(((string CheckType, bool Checked) args) =>
			{
				var variantImageCollection = "checkmark-" + args.CheckType;
				var variantBaseName = args.Checked ? "checked" : "unchecked";
				return WidgetUtils.GetCachedStatefulImage(variantImageCollection, variantBaseName);
			});

		[ObjectCreator.UseCtor]
		public CheckboxWidget(ModData modData)
			: base(modData)
		{
			GetCheckmark = () => Checkmark;
			TextColor = ChromeMetrics.Get<Color>("TextColor");
			TextColorDisabled = ChromeMetrics.Get<Color>("TextDisabledColor");
			GetColor = () => TextColor;
			GetColorDisabled = () => TextColorDisabled;
		}

		protected CheckboxWidget(CheckboxWidget other)
			: base(other)
		{
			Background = other.Background;
			Checkmark = other.Checkmark;
			BoxSize = other.BoxSize;
			LabelOnLeft = other.LabelOnLeft;
			ToggleSwitch = other.ToggleSwitch;
			LabelWidth = other.LabelWidth;
			WrapLabel = other.WrapLabel;
			if (other.consoleSwitchWidth > 0)
				ConfigureConsoleSwitch(other.consoleSwitchWidth, other.consoleSwitchHeight);
			GetCheckmark = other.GetCheckmark;
			IsChecked = other.IsChecked;
			TextColor = other.TextColor;
			TextColorDisabled = other.TextColorDisabled;
			GetColor = other.GetColor;
			GetColorDisabled = other.GetColorDisabled;
		}

		public void ConfigureConsoleSwitch(int maxWidth, int height)
		{
			LabelOnLeft = ToggleSwitch = true;
			consoleSwitchWidth = Math.Clamp(maxWidth, 0, Math.Max(0, Bounds.Width));
			consoleSwitchHeight = Math.Clamp(height, 0, Math.Max(0, Bounds.Height));
			LabelWidth = Bounds.Width - consoleSwitchWidth;
			OnMouseUp = ReleaseConsoleSwitch;
		}

		void ReleaseConsoleSwitch(MouseInput mi)
		{
			// The handle, state window and caption form one touch target.
			if (EventBounds.Contains(mi.Location) && !IsDisabled())
				OnClick();
		}

		// Fit the switch in the space left by the label, including wrapped rows.
		// The label and the entire original row remain clickable.
		internal static (Rectangle Track, Rectangle Grip) SovietSwitchBounds(Rectangle bounds, int labelWidth, int maxHeight, bool isOn, bool showState = false)
		{
			var available = bounds.Width - Math.Max(0, labelWidth);
			var limit = Math.Min(bounds.Height, maxHeight);
			var height = showState ? Math.Min(available * 10 / 27, limit * 5 / 6) : Math.Min(available / 2, limit * 3 / 5);
			if (height < 3)
				return default;

			var width = showState ? height * 27 / 10 : 2 * height;
			var track = new Rectangle(bounds.Right - width, bounds.Y + (bounds.Height - height) / 2, width, height);
			var inset = Math.Max(1, height / (showState ? 10 : 5));
			var side = height - 2 * inset;
			var left = isOn ? track.Right - inset - side : track.Left + inset;
			return (track, new Rectangle(left, track.Y + inset, side, side));
		}

		void DrawSovietSwitch(bool disabled, bool hover)
		{
			var isOn = IsChecked();
			var maxHeight = consoleSwitchWidth > 0 ? consoleSwitchHeight : BoxSize > 0 ? BoxSize * 3 / 2 : Bounds.Height;
			var showState = Id == "LIVE_QUICKBAR_ICONS_ONLY" && consoleSwitchWidth > 0;
			var (track, grip) = SovietSwitchBounds(RenderBounds, LabelWidth, maxHeight, isOn, showState);
			if (grip.IsEmpty)
				return;

			var pressed = IsVisuallyPressed;
			if (showState)
				DrawQuickbarState(track, isOn, disabled, hover || pressed);
			else
				DrawBackground(isOn ? "soviet-console-primary" : "soviet-console-control", track, disabled, pressed, hover, false);
			SovietFrontEnd.DrawGrip(grip, disabled, pressed, hover, isOn || showState, round: showState);
		}

		static void DrawQuickbarState(Rectangle track, bool isOn, bool disabled, bool highlight)
		{
			var radius = track.Height * .5f;
			var body = new LobbySelectionLight(new float2(track.X + track.Width * .5f, track.Y + radius),
				new float2(track.Width * .5f - radius, 0));
			var fill = disabled ? Color.FromArgb(25, 26, 26) : isOn ? Color.FromArgb(166, 44, 21) : Color.FromArgb(40, 41, 39);
			var edge = highlight && !disabled ? SovietFrontEnd.Ivory : Color.FromArgb(165, 151, 125);
			body.Band(0, radius - 1.5f, fill, fill);
			body.Band(radius - 1.5f, radius - .5f, edge, edge);
			body.Band(radius - .5f, radius, edge, Color.Transparent);

			var chinese = FluentProvider.CurrentLanguage.StartsWith("zh", StringComparison.OrdinalIgnoreCase);
			var text = isOn ? (chinese ? "开" : "ON") : (chinese ? "关" : "OFF");
			var width = track.Width - track.Height;
			var font = Game.Renderer.Fonts[track.Height >= 42 ? "BigBold" : "SettingsBold"];
			var glyphs = font.MeasureGlyphBounds(text);
			if (glyphs.Width + 4 > width || glyphs.Height + 4 > track.Height)
			{
				font = Game.Renderer.Fonts["Bold"];
				glyphs = font.MeasureGlyphBounds(text);
			}

			if (glyphs.Width + 4 <= width && glyphs.Height + 4 <= track.Height)
			{
				var left = isOn ? track.Left : track.Left + track.Height;
				var pos = new float2(left + (width - glyphs.Width) / 2 - glyphs.Left, track.Y + (track.Height - glyphs.Height) / 2 - glyphs.Top);
				font.DrawText(text, pos, disabled ? Color.FromArgb(113, 114, 109) : SovietFrontEnd.Ivory);
			}
		}

		void DrawConsoleSwitch(bool disabled, bool hover)
		{
			var rb = RenderBounds;
			var isOn = IsChecked();
			var sprite = ChromeProvider.GetImage("soviet-matte", isOn ? "on" : "off");
			var width = Math.Min(consoleSwitchWidth, (int)(consoleSwitchHeight * sprite.Size.X / sprite.Size.Y));
			if (width < 1)
				return;

			var height = Math.Max(1, (int)Math.Round(width * sprite.Size.Y / sprite.Size.X));
			var left = rb.Right - width;
			var top = rb.Y + (rb.Height - height) / 2;
			var brightness = disabled ? .55f : Depressed ? .78f : hover ? 1.06f : 1f;
			var tint = new float3(brightness, brightness, brightness);
			Game.Renderer.RgbaSpriteRenderer.DrawSprite(sprite,
				new float3(left, top, 0), new float3(left + width, top, 0),
				new float3(left + width, top + height, 0), new float3(left, top + height, 0), tint, 1f);

			var chinese = FluentProvider.CurrentLanguage.StartsWith("zh", StringComparison.OrdinalIgnoreCase);
			var text = isOn ? (chinese ? "开" : "ON") : (chinese ? "关" : "OFF");
			var font = Game.Renderer.Fonts[height >= 44 ? "BigBold" : height >= 37 ? "IosTouchLabel" : "SettingsBold"];
			var glyphs = font.MeasureGlyphBounds(text);
			if (glyphs.Width > width * .36f || glyphs.Height > height * .64f)
			{
				font = Game.Renderer.Fonts["Bold"];
				glyphs = font.MeasureGlyphBounds(text);
			}

			var center = left + width * (isOn ? 3 : 7) / 10;
			var pos = new float2(center - glyphs.Width / 2 - glyphs.Left, top + (height - glyphs.Height) / 2 - glyphs.Top);
			var color = isOn ? Color.FromArgb(255, 79, 30, 3) : Color.FromArgb(255, 213, 232, 248);
			font.DrawText(text, pos, disabled && !isOn ? GetColorDisabled() : color);
		}

		public override void Draw()
		{
			var disabled = IsDisabled();
			var font = Game.Renderer.Fonts[Font];
			var hover = Ui.MouseOverWidget == this;
			var color = GetColor();
			var colordisabled = GetColorDisabled();
			var text = GetText();
			var box = BoxSize > 0 ? Math.Min(BoxSize, Math.Min(Bounds.Width, Bounds.Height)) : Bounds.Height;
			var rect = new Rectangle(RenderBounds.Left + (LabelOnLeft ? LabelWidth : 0), RenderBounds.Top + (Bounds.Height - box) / 2, box, box);
			var textOffset = BoxSize > 0 ? box + 8 : Bounds.Height * 1.5f;
			if (LabelOnLeft)
				text = WrapLabel ? OpenRA.Mods.Common.Widgets.Logic.SettingsLogic.WrapSettingsText(text, Math.Max(1, LabelWidth - 8), value => font.Measure(value).X) :
					WidgetUtils.TruncateText(text, Math.Max(1, LabelWidth - 8), font);
			else if (BoxSize > 0)
				text = WidgetUtils.TruncateText(text, Math.Max(1, Bounds.Width - (int)textOffset), font);

			var checkmark = ToggleSwitch ? null : GetCheckmark();
			var sovietSwitch = LabelOnLeft && LobbyPosterArt.SovietConsole &&
				(ToggleSwitch || (Background == "settings-v2-checkbox" && checkmark == "tick"));
			if (!ToggleSwitch && !sovietSwitch)
				DrawBackground(Background, rect, disabled, Depressed, hover, IsHighlighted());

			var textPosition = new float2(RenderBounds.Left + (LabelOnLeft ? 0 : textOffset), RenderOrigin.Y + (Bounds.Height - font.Measure(text).Y - font.TopOffset) / 2);
			if (Contrast)
				font.DrawTextWithContrast(text, textPosition,
					disabled ? colordisabled : color, GetContrastColorDark(), GetContrastColorLight(), 2);
			else
				font.DrawText(text, textPosition,
					disabled ? colordisabled : color);

			if (sovietSwitch)
			{
				DrawSovietSwitch(disabled, hover);
				return;
			}

			if (ToggleSwitch)
			{
				if (consoleSwitchWidth > 0)
				{
					DrawConsoleSwitch(disabled, hover);
					return;
				}

				var switchImage = ChromeProvider.GetImage(IsChecked() ? "match-option-switch-on" : "match-option-switch-off", "switch");
				var switchWidth = Math.Min(64, Bounds.Width);
				var switchHeight = Math.Min(24, Bounds.Height);
				var left = RenderBounds.Right - switchWidth;
				var top = RenderBounds.Top + (Bounds.Height - switchHeight) / 2;
				var tint = disabled ? new float3(0.5f, 0.5f, 0.5f) : new float3(1f, 1f, 1f);
				Game.Renderer.RgbaSpriteRenderer.DrawSprite(switchImage,
					new float3(left, top, 0), new float3(left + switchWidth, top, 0),
					new float3(left + switchWidth, top + switchHeight, 0), new float3(left, top + switchHeight, 0), tint, 1f);
				return;
			}

			var checkmarkImage = getCheckmarkImageCache
				.Update((checkmark, IsChecked()))
				.Update((disabled, Depressed, hover, false, IsHighlighted()));
			WidgetUtils.DrawSprite(
				checkmarkImage,
				new float2(
					rect.Right - (int)((rect.Height + checkmarkImage.Size.X) / 2),
					rect.Top + (int)((rect.Height - checkmarkImage.Size.Y) / 2)));
		}

		public override Widget Clone() { return new CheckboxWidget(this); }
	}
}

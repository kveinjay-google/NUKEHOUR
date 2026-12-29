using System;
using OpenRA.Graphics;
using OpenRA.Mods.Common.Widgets;
using OpenRA.Mods.Common.Widgets.Logic;
using OpenRA.Primitives;
using OpenRA.Widgets;

namespace OpenRA.Mods.RA2.Widgets
{
	/// <summary>One visible-edge layout for the generated home icon and lettering.</summary>
	public sealed class MenuIconLabelWidget : ImageWidget
	{
		public string IconName;
		public bool Route;
		// Kept compatible with the ordinary wordmark configuration.
		public bool AlignLeft = true;
		Sprite cachedIcon, cachedLabel;
		Sprite[] iconStrips, labelStrips;

		// Same inset corners as the generated hover plates (TL, TR, BR, BL).
		static readonly int[,] StandardFaces = { { 122, 269, 690, 300, 427, 410 }, { 122, 444, 690, 454, 578, 575 }, { 122, 600, 690, 605, 734, 735 } };
		static readonly int[,] TabletFaces = { { 105, 367, 588, 392, 503, 490 }, { 105, 516, 588, 530, 638, 633 }, { 105, 660, 588, 663, 775, 780 } };
		static readonly int[,] UltrawideFaces = { { 109, 230, 597, 256, 367, 350 }, { 106, 380, 597, 389, 502, 498 }, { 105, 516, 597, 522, 639, 639 } };

		public MenuIconLabelWidget() { }

		MenuIconLabelWidget(MenuIconLabelWidget other) : base(other)
		{
			IconName = other.IconName;
			Route = other.Route;
			AlignLeft = other.AlignLeft;
		}

		public static Rectangle[] CalculateLayout(Size button, Size icon, Size label, bool route)
		{
			var h = Math.Max(1, button.Height);
			var left = button.Width * (route ? .12 : .10);
			var right = button.Width * (route ? .85 : .94);
			var slotWidth = h * (route ? .74 : .60);
			var iconScale = Math.Min(slotWidth / Math.Max(1, icon.Width),
				h * (route ? .58 : .56) / Math.Max(1, icon.Height));
			var labelScale = h * (route ? .42 : .38) / Math.Max(1, label.Height);
			var gap = Math.Max(2, h * (route ? .12 : .10));
			var width = slotWidth + gap + label.Width * labelScale;
			var fit = Math.Min(1, Math.Max(1, right - left) / Math.Max(1, width));
			iconScale *= fit;
			labelScale *= fit;
			slotWidth *= fit;
			gap = Math.Max(2, gap * fit);
			var iw = Math.Max(1, (int)Math.Round(icon.Width * iconScale));
			var ih = Math.Max(1, (int)Math.Round(icon.Height * iconScale));
			var lw = Math.Max(1, (int)Math.Round(label.Width * labelScale));
			var lh = Math.Max(1, (int)Math.Round(label.Height * labelScale));
			var spacing = (int)Math.Round(gap);
			var edge = route ? (int)Math.Round(left + slotWidth) :
				(button.Width - iw - spacing - lw) / 2 + iw;
			return new[]
			{
				new Rectangle(edge - iw, (h - ih) / 2, iw, ih),
				new Rectangle(edge + spacing, (h - lh) / 2, lw, lh)
			};
		}

		(Sprite Icon, Sprite Label) ResolveArtwork()
		{
			var collection = GetImageCollection().Replace("cc-soviet-wordmarks-", "cc-soviet-compact-wordmarks-");
			var label = ChromeProvider.GetImage(collection, GetImageName());
			var effectiveIcon = GetImageName().StartsWith("quit-", StringComparison.Ordinal) ? "quit" : IconName;
			var iconCollection = effectiveIcon == "recommendations" ? "recommendations-launcher-icon" :
				effectiveIcon == "battle-records" ? "battle-records-wordmark-zh" :
				effectiveIcon == "thanks" ? "cc-soviet-thanks-icon" :
				effectiveIcon == "about" || effectiveIcon == "quit" ? "cc-soviet-system-icons" : "cc-soviet-compact-icons";
			var icon = ChromeProvider.GetImage(iconCollection, effectiveIcon);
			return (icon, label);
		}

		Rectangle[] FitCompactFooterGroup(Size button, Sprite icon, Sprite label)
		{
			var height = button.Height;
			var iconRatio = (double)icon.Size.X / icon.Size.Y;
			var labelRatio = (double)label.Size.X / label.Size.Y;
			var iconHeight = height * .56;
			var labelHeight = height * .38;

			foreach (var sibling in Parent.Parent.Children)
			{
				if (sibling is not MacHomeUtilityButtonWidget || sibling.Bounds.Width <= 0 ||
					sibling.GetOrNull<MenuIconLabelWidget>("WORDMARK") is not { } wordmark)
					continue;

				var artwork = wordmark.ResolveArtwork();
				iconHeight = Math.Min(iconHeight, sibling.Bounds.Height * Math.Min(.56, .60 * artwork.Icon.Size.Y / artwork.Icon.Size.X));
				labelHeight = Math.Min(labelHeight, sibling.Bounds.Height * .38);
			}

			var gap = Math.Max(2, (int)Math.Round(height * .10));
			var fit = 1.0;
			foreach (var sibling in Parent.Parent.Children)
			{
				if (sibling is not MacHomeUtilityButtonWidget || sibling.Bounds.Width <= 0 ||
					sibling.GetOrNull<MenuIconLabelWidget>("WORDMARK") is not { } wordmark)
					continue;

				var artwork = wordmark.ResolveArtwork();
				var width = iconHeight * artwork.Icon.Size.X / artwork.Icon.Size.Y +
					labelHeight * artwork.Label.Size.X / artwork.Label.Size.Y;
				fit = Math.Min(fit, Math.Max(1, sibling.Bounds.Width * .84 - gap - 2) / Math.Max(1, width));
			}

			var ih = Math.Max(1, (int)Math.Round(iconHeight * fit));
			var lh = Math.Max(1, (int)Math.Round(labelHeight * fit));
			var iw = Math.Max(1, (int)Math.Round(ih * iconRatio));
			var lw = Math.Max(1, (int)Math.Round(lh * labelRatio));
			var left = (button.Width - iw - gap - lw) / 2;
			return new[]
			{
				new Rectangle(left, (height - ih) / 2, iw, ih),
				new Rectangle(left + iw + gap, (height - lh) / 2, lw, lh)
			};
		}

		public override void Draw()
		{
			var (icon, label) = ResolveArtwork();
			var owner = Parent.RenderBounds;
			var native = Game.Renderer.NativeResolution;
			var compactFooter = OperatingSystem.IsIOS() && Parent is MacHomeUtilityButtonWidget &&
				Parent.Parent != null && Math.Min(native.Width, native.Height) < 600;
			var rectangles = compactFooter ? FitCompactFooterGroup(owner.Size, icon, label) :
				CalculateLayout(owner.Size, new Size((int)icon.Size.X, (int)icon.Size.Y),
					new Size((int)label.Size.X, (int)label.Size.Y), Route);
			if (Route && Parent is AdaptiveRouteButtonWidget route)
			{
				var resolution = Game.Renderer.Resolution;
				var profile = IosMainMenuLayout.ProfileFor(resolution.Width, resolution.Height);
				if (cachedIcon != icon)
				{
					cachedIcon = icon;
					iconStrips = CreateStrips(icon);
				}

				if (cachedLabel != label)
				{
					cachedLabel = label;
					labelStrips = CreateStrips(label);
				}

				DrawOnRoute(icon, iconStrips, rectangles[0], owner, profile, route.ArtworkRow);
				DrawOnRoute(label, labelStrips, rectangles[1], owner, profile, route.ArtworkRow);
				return;
			}

			var centerY = owner.Y + owner.Height / 2;
			if (Parent is MacHomeUtilityButtonWidget && Game.Settings.Game.MenuTheme != MenuThemeMode.TacticalRounded)
			{
				// The classic footer is painted into the full-screen shell. Its face
				// center is slightly below the center of the corresponding hit area.
				var resolution = Game.Renderer.Resolution;
				var faceCenter = IosMainMenuLayout.ProfileFor(resolution.Width, resolution.Height) switch
				{
					IosMainMenuShellProfile.Tablet => .879,
					IosMainMenuShellProfile.Ultrawide => .897,
					_ => .924
				};
				centerY = (int)Math.Round(resolution.Height * faceCenter);
			}

			WidgetUtils.DrawSprite(icon, new float2(owner.X + rectangles[0].X, centerY - rectangles[0].Height / 2), rectangles[0].Size);
			WidgetUtils.DrawSprite(label, new float2(owner.X + rectangles[1].X, centerY - rectangles[1].Height / 2), rectangles[1].Size);
		}

		public override void Tick()
		{
			if (!Route || Parent is not AdaptiveRouteButtonWidget route)
				return;

			var chevron = Parent.GetOrNull<LabelWidget>("CHEVRON");
			if (chevron == null)
				return;

			var resolution = Game.Renderer.Resolution;
			var profile = IosMainMenuLayout.ProfileFor(resolution.Width, resolution.Height);
			var center = ProjectRoutePoint(new Size(Parent.Bounds.Width, Parent.Bounds.Height), profile, route.ArtworkRow, .93, .5);
			chevron.Bounds.X = (int)Math.Round(center.X - chevron.Bounds.Width / 2f);
			chevron.Bounds.Y = (int)Math.Round(center.Y - chevron.Bounds.Height / 2f);
		}

		public static float2 ProjectRoutePoint(Size button, IosMainMenuShellProfile profile, int row, double u, double v)
		{
			row = Math.Clamp(row, 0, 2);
			var tablet = profile == IosMainMenuShellProfile.Tablet;
			var ultra = profile == IosMainMenuShellProfile.Ultrawide;
			var face = tablet ? TabletFaces : ultra ? UltrawideFaces : StandardFaces;
			var referenceWidth = tablet ? 1448 : ultra ? 1844 : 1672;
			var referenceHeight = tablet ? 1086 : ultra ? 853 : 941;
			var routeY = tablet ? (row == 0 ? .336 : row == 1 ? .474 : .607) : (row == 0 ? .286 : row == 1 ? .446 : .627);
			// Homography for a plate with vertical left/right edges. The divisor
			// creates actual distance scaling, not just a rotation or shear.
			var leftHeight = face[row, 5] - face[row, 1];
			var rightHeight = face[row, 4] - face[row, 3];
			var g = (double)leftHeight / rightHeight - 1;
			var denominator = 1 + g * u;
			var x = ((face[row, 2] * (g + 1) - face[row, 0]) * u + face[row, 0]) / denominator;
			var y = ((face[row, 3] * (g + 1) - face[row, 1]) * u + leftHeight * v + face[row, 1]) / denominator;
			return new float2(
				(float)((x - referenceWidth * (tablet ? .054 : .059)) * button.Width / (referenceWidth * (tablet ? .36 : .355))),
				(float)((y - referenceHeight * routeY) * button.Height / (referenceHeight * (tablet ? .122 : .145))));
		}

		static Sprite[] CreateStrips(Sprite source)
		{
			// Small cached quads avoid the diagonal distortion of one affine quad.
			var count = Math.Min(16, source.Bounds.Width);
			var strips = new Sprite[count];
			for (var i = 0; i < count; i++)
			{
				var left = source.Bounds.Left + source.Bounds.Width * i / count;
				var right = source.Bounds.Left + source.Bounds.Width * (i + 1) / count;
				strips[i] = new Sprite(source.Sheet, Rectangle.FromLTRB(left, source.Bounds.Top, right, source.Bounds.Bottom),
					source.Channel);
			}

			return strips;
		}

		static void DrawOnRoute(Sprite source, Sprite[] strips, Rectangle placement, Rectangle owner, IosMainMenuShellProfile profile, int row)
		{
			float3 Point(double x, double y)
			{
				var p = ProjectRoutePoint(owner.Size, profile, row, x / owner.Width, y / owner.Height);
				return new float3(owner.X + p.X, owner.Y + p.Y, 0);
			}

			foreach (var strip in strips)
			{
				var left = placement.Left + placement.Width * (double)(strip.Bounds.Left - source.Bounds.Left) / source.Bounds.Width;
				var right = placement.Left + placement.Width * (double)(strip.Bounds.Right - source.Bounds.Left) / source.Bounds.Width;
				Game.Renderer.RgbaSpriteRenderer.DrawSprite(strip,
					Point(left, placement.Top), Point(right, placement.Top), Point(right, placement.Bottom), Point(left, placement.Bottom),
					new float3(1, 1, 1), 1);
			}
		}

		public override Widget Clone() => new MenuIconLabelWidget(this);
	}
}

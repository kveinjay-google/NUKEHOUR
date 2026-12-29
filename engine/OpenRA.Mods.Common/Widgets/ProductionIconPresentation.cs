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
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;
using OpenRA.Primitives;

namespace OpenRA.Mods.Common.Widgets
{
	public static class ProductionCameoScalePolicy
	{
		public static float Resolve(float spriteWidth, float spriteHeight, float cellWidth, float cellHeight)
		{
			if (spriteWidth <= 0 || spriteHeight <= 0)
				return 1f;

			return Math.Min(1f, Math.Min(cellWidth / spriteWidth, cellHeight / spriteHeight));
		}
	}

	public static class ProductionIconPresentation
	{
		// Both language variants share the art above the original typeset name.
		// Keep the authored boundary instead of guessing from the card aspect ratio.
		public static Dictionary<string, float> ArtworkFractions(Stream stream)
		{
			var fractions = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase);
			if (stream == null)
				return fractions;

			try
			{
				using var document = JsonDocument.Parse(stream);
				var root = document.RootElement;
				if (root.ValueKind == JsonValueKind.Object && root.TryGetProperty("actors", out var entries) && entries.ValueKind == JsonValueKind.Array)
					foreach (var entry in entries.EnumerateArray())
						if (entry.ValueKind == JsonValueKind.Object &&
							entry.TryGetProperty("actor", out var actor) && actor.ValueKind == JsonValueKind.String &&
							entry.TryGetProperty("caption_top", out var top) && top.ValueKind == JsonValueKind.Number && top.TryGetInt32(out var y) &&
							entry.TryGetProperty("height", out var height) && height.ValueKind == JsonValueKind.Number && height.TryGetInt32(out var h) &&
							y > h / 2 && y < h)
							fractions[actor.GetString()] = (float)y / h;
			}
			catch (JsonException) { } // Optional in older content packs.

			return fractions;
		}

		// The Chinese crate uses the caption-free original. Only its English
		// companion has a label strip appended below the 512 x 384 image.
		public static bool IsUncaptionedCrate(string actor, Size source) =>
			actor == "equipment-crate-purchase" && source.Width == 512 && source.Height == 384;

		public static int ArtworkHeight(int height, float fraction)
		{
			// Leave a texel of clearance for bilinear filtering at the seam.
			return Math.Max(1, (int)Math.Round(height * (fraction > 0.5f && fraction < 1 ? fraction : 0.75f)) - 1);
		}

		public static Color CaptionColor(bool available) =>
			available ? Color.FromArgb(255, 230, 150) : Color.FromArgb(224, 210, 181);

		public static readonly Color CaptionOutline = Color.FromArgb(12, 13, 20);

		// Align the bottom of the actual outlined ink, including descenders.
		public const int CaptionGapPixels = 3;

		// Project the absolute edge rounded by ScissorBounds.Scale back to
		// the UI viewport. Adjacent strips must share the same edge.
		public static float CellEdge(int edge, float scale, float rasterScale) =>
			(float)Math.Round(edge * (double)scale) / rasterScale;

		public static float CaptionCenterY(int bottom, float extentPixels, float scale, float rasterScale) =>
			CellEdge(bottom, scale, rasterScale) - CaptionGapPixels / rasterScale - extentPixels / scale;

		// This reserve keeps the timer clear of two lines and their outlines.
		// It does not determine the position of the name.
		public static int StatusClearance(int height) =>
			Math.Min(Math.Max(1, height) - 1, Math.Clamp(height / 8 + 1, 6, 11));

		// Reserve label space for the status text only. The artwork fills the
		// cell independently of the caption, font, language and line count.
		public static (int LineHeight, int Rows, int ArtworkRows) CaptionLayout(int height, int fontHeight, bool twoLines)
		{
			height = Math.Max(1, height);
			var line = Math.Clamp(fontHeight, 0, Math.Max(1, height / (twoLines ? 6 : 4)));
			if (line == 0)
				return (0, height, height);

			var caption = twoLines ? 2 * line + 1 : line;
			var reserved = Math.Min(height - 1, caption + StatusClearance(height) + 2);
			return (line, height - reserved, height);
		}

		// Landmarks on the caption-free 384 x 192 originals. Sky ends before
		// the first antenna or roof. Ground starts BELOW the last contact
		// shadow. Depth is the visual height of the remaining empty apron in
		// source pixels. Both margins are retained, even in a compact cell.
		static (int Sky, int Ground, int Depth) Foreground(string actor) => actor switch
		{
			"yapowr" => (12, 177, 3),
			"yabrck" => (5, 175, 3),
			"yarefn" or "smin" => (18, 146, 12),
			"yadome" => (5, 166, 3),
			"yagrnd" => (4, 161, 3),
			"yatech" => (4, 169, 3),
			"yapsyt" => (3, 178, 4),
			"yappet" => (3, 172, 5),
			"pcv" => (18, 160, 9),
			"gapile" => (20, 178, 4),
			"gatech" => (12, 176, 7),
			"gadept" => (3, 155, 10),
			"gaspysat" => (6, 163, 4),
			"gaweat" => (10, 166, 4),
			"shad" => (4, 164, 3),
			"amcv" => (5, 150, 9),
			"nanrct" => (11, 175, 5),
			"natech" => (7, 181, 5),
			_ => default,
		};

		public readonly struct ArtworkPlan
		{
			public readonly bool Horizontal;
			public readonly int First, Last, Ground;
			public readonly float Start, End, GroundStart;

			public ArtworkPlan(bool horizontal, int first, int last, float start, float end, int ground = 0, float groundStart = 0)
			{
				Horizontal = horizontal;
				First = first;
				Last = last;
				Start = start;
				End = end;
				Ground = ground;
				GroundStart = groundStart;
			}
		}

		// Atlas slices meet at shared coordinates. On a tall card extend the
		// sky, on a wide one extend the sides. Never stretch a dark floor to
		// make room for the lettering. Full-frame art has no artificial floor.
		public static ArtworkPlan ArtworkSlices(Size source, Size cell, string approvedActor = null)
		{
			if (source.Width < 12 || source.Height < 12 || cell.Width <= 1 || cell.Height <= 1)
				return default;

			var (sky, ground, depth) = source.Width == 384 && source.Height == 192 ? Foreground(approvedActor) : default;
			var height = ground == 0 ? source.Height : ground + depth;
			// Keep the empty apron below the text. Retain the feet, contact
			// shadows and aspect ratio of the entire subject.
			var scale = (float)cell.Height / height;
			if (ground > 0)
				scale = Math.Max(scale, (cell.Height - 1f) / ground);

			if (cell.Width >= scale * source.Width)
			{
				var side = source.Width / 12;
				var left = (cell.Width - (source.Width - 2 * side) * scale) * 0.5f;
				return new ArtworkPlan(true, side, side, left, cell.Width - left, ground, ground * scale);
			}

			var verticalScale = (float)cell.Width / source.Width;
			if (ground > 0)
			{
				var bottom = cell.Height - Math.Min(1f, depth * verticalScale);
				return new ArtworkPlan(false, sky, source.Height - ground,
					bottom - (ground - sky) * verticalScale, bottom);
			}

			// Share the excess across broader margins to avoid magnifying the
			// last shadow rows of full-frame portraits and vehicle pictures.
			var edge = source.Height / 6;
			var top = (cell.Height - (source.Height - 2 * edge) * verticalScale) * 0.5f;
			return new ArtworkPlan(false, edge, edge, top, cell.Height - top);
		}

		// Prefer a single line. Break very long names at a word boundary only when
		// two lines still fit below the production status.
		public static (string First, string Second) CaptionLines(string text, int width, bool allowWrap, Func<string, int> measure)
		{
			if (!allowWrap || string.IsNullOrEmpty(text) || measure(text) * 3 <= width * 4)
				return (text, null);

			var best = int.MaxValue;
			var split = -1;
			for (var i = 1; i < text.Length - 1; i++)
			{
				if (text[i] != ' ')
					continue;

				var longest = Math.Max(measure(text[..i]), measure(text[(i + 1)..]));
				if (longest < best)
				{
					best = longest;
					split = i;
				}
			}

			return split < 0 ? (text, null) : (text[..split], text[(split + 1)..]);
		}

		public static (int PriceLeft, int PriceWidth, int CountLeft, int CountWidth) TopRow(
			int width, int price, int count, int rightInset)
		{
			var left = Math.Min(3, Math.Max(0, width / 6));
			var right = Math.Max(left, width - Math.Clamp(rightInset, 0, Math.Max(0, width / 4)));
			var gap = count > 0 ? Math.Min(3, (right - left) / 4) : 0;
			var space = right - left - gap;
			var countWidth = Math.Min(count, space * 2 / 5);
			return (left, Math.Min(price, space - countWidth), right - countWidth, countWidth);
		}

		public static string Price(int cost) => "$" + cost.ToString(CultureInfo.InvariantCulture);

		public static string ActorImage(string actorName)
		{
			return $"hd-production-{actorName.ToLowerInvariant()}";
		}

		public static string LargeActorImage(string actorName)
		{
			return $"large-production-{actorName.ToLowerInvariant()}";
		}

		public static string WideActorImage(string actorName)
		{
			return $"wide-production-{actorName.ToLowerInvariant()}";
		}

		public static string ApprovedImage(string actor, Func<string, bool> exists)
		{
			var image = "art-production-" + actor.ToLowerInvariant();
			return exists(image) ? image : null;
		}

		public static string AvailableActorImage(string actor, bool singleColumn, Func<string, bool> exists)
		{
			return AvailableActorImage(actor, singleColumn, exists, FluentProvider.CurrentLanguage);
		}

		public static string AvailableActorImage(string actor, bool singleColumn, Func<string, bool> exists, string language)
		{
			if (!string.IsNullOrEmpty(language) && !language.StartsWith("zh", StringComparison.OrdinalIgnoreCase))
			{
				if (singleColumn && exists(WideActorImage(actor) + "-en")) return WideActorImage(actor) + "-en";
				if (exists(ActorImage(actor) + "-en")) return ActorImage(actor) + "-en";
			}

			if (singleColumn && exists(WideActorImage(actor))) return WideActorImage(actor);
			if (exists(ActorImage(actor))) return ActorImage(actor);
			// Public packages omit retail-derived restorations. Use bundled generated
			// high-resolution artwork before the imported low-resolution actor icon.
			if (exists(LargeActorImage(actor))) return LargeActorImage(actor);
			// Imported retail enlargements have separate IDs and must never shadow generated artwork.
			if (singleColumn && exists("restored-" + WideActorImage(actor))) return "restored-" + WideActorImage(actor);
			if (exists("restored-" + ActorImage(actor))) return "restored-" + ActorImage(actor);
			return null;
		}

		public static string SupportImage(string ownerActor, string traitKey)
		{
			return $"hd-support-{Normalize(ownerActor)}-{Normalize(traitKey)}";
		}

		public static bool Has(World world, string image)
		{
			return world.Map.Sequences.HasImage(image) && world.Map.Sequences.HasSequence(image, "icon");
		}

		public static bool IsHighDefinitionEnabled(GameSettings settings, bool touch = false)
		{
			return touch || settings == null || settings.EffectiveInterfaceStyle != InterfaceStyleMode.Classic;
		}

		public static bool ShouldUseHighDefinition(GameSettings settings, World world, string image, bool touch = false)
		{
			return IsHighDefinitionEnabled(settings, touch) && Has(world, image);
		}

		public static float CoverScale(Size source, Size destination)
		{
			if (source.Width <= 0 || source.Height <= 0) return 1f;
			return Math.Max((float)destination.Width / source.Width, (float)destination.Height / source.Height);
		}

		public static float Scale(Size source, Size destination, bool allowUpscaling = false)
		{
			if (source.Width <= 0 || source.Height <= 0)
				return 1f;

			var scale = Math.Min(
				(float)destination.Width / source.Width,
				(float)destination.Height / source.Height);
			return allowUpscaling ? scale : Math.Min(1f, scale);
		}

		// Legacy mask sprites must cover the rendered cameo even in multi-column HD mode.
		// The caller clips this cover transform to that same rendered cameo rectangle.
		public static float MaskCoverScale(Size cameo, Size cell, Size mask, bool allowUpscaling, bool fullCell = false)
		{
			if (fullCell)
				return CoverScale(mask, cell);

			if (mask.Width <= 0 || mask.Height <= 0) return 1;
			var scale = Scale(cameo, cell, allowUpscaling);
			return Math.Max(cameo.Width * scale / mask.Width, cameo.Height * scale / mask.Height);
		}

		static string Normalize(string value)
		{
			var result = new StringBuilder(value.Length);
			var separator = false;
			foreach (var character in value)
			{
				if (char.IsLetterOrDigit(character))
				{
					result.Append(char.ToLowerInvariant(character));
					separator = false;
				}
				else if (!separator && result.Length > 0)
				{
					result.Append('-');
					separator = true;
				}
			}

			if (result.Length > 0 && result[^1] == '-')
				result.Length--;

			return result.ToString();
		}
	}
}

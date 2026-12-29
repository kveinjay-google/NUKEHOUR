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
using System.Globalization;
using OpenRA.Mods.Common.FileFormats;
using OpenRA.Primitives;

namespace OpenRA.Mods.RA2.Missions
{
	public static class Ra2MissionMapCoordinates
	{
		public static int2 DecodePacked(int encoded)
		{
			var ry = encoded / 1000;
			var rx = encoded - ry * 1000;
			return new int2(rx, ry);
		}

		// The original Move to Cell script retained Red Alert's 128-cell stride.
		public static int2 DecodeScriptCell(int encoded)
		{
			return new int2(encoded % 128, encoded / 128);
		}

		public static MPos ToMapPosition(int rx, int ry, int2 fullSize)
		{
			var dx = rx - ry + fullSize.X - 1;
			var dy = rx + ry - fullSize.X - 1;
			return new MPos(dx / 2, dy);
		}


		// Retail LocalSize describes authored cells before elevation projection.
		// Keep edge actors whose anchors remain in that rectangle, even when the
		// raised ground projects above it. Their visible footprint must survive import.
		public static bool ContainsPlacedCell(Map map, CPos cell)
		{
			if (!map.Tiles.Contains(cell))
				return false;
			var position = cell.ToMPos(map);
			return map.Bounds.Contains(position.U, position.V) || map.Contains(cell);
		}

		// Retail cell (0,0) maps to isometric cell (-1,-mapWidth).
		// Its origin is half a cell north of its center.
		public static WPos RetailWorldOrigin(int mapWidth)
		{
			const int halfIsometricCell = 724;
			return new WPos(halfIsometricCell * mapWidth, -halfIsometricCell * (mapWidth + 1), 0);
		}

		// Use the undoubled [Map] rectangles and original cell coordinates.
		public static int2? ChemicalMissileLaunchCell(IniFile source, int waypoint)
		{
			var map = source.GetSection("Map", true);
			var waypoints = source.GetSection("Waypoints", true);
			if (!int.TryParse(waypoints.GetValue(waypoint.ToString(CultureInfo.InvariantCulture), ""),
					NumberStyles.Integer, CultureInfo.InvariantCulture, out var packed) || packed < 0 ||
				!TryReadRectangle(map.GetValue("Size", ""), out var full) ||
				!TryReadRectangle(map.GetValue("LocalSize", ""), out var local) ||
				!full.IntersectsWith(local))
				return null;

			return ChemicalMissileLaunchCell(DecodePacked(packed), full, local);
		}

		static bool TryReadRectangle(string value, out Rectangle rectangle)
		{
			rectangle = default;
			var fields = value.Split(',');
			if (fields.Length != 4)
				return false;

			Span<int> bounds = stackalloc int[4];
			for (var i = 0; i < bounds.Length; i++)
				if (!int.TryParse(fields[i], NumberStyles.Integer, CultureInfo.InvariantCulture, out bounds[i]) ||
					bounds[i] is < 0 or > short.MaxValue)
					return false;

			rectangle = new Rectangle(bounds[0], bounds[1], bounds[2], bounds[3]);
			return bounds[2] > 0 && bounds[3] > 0;
		}

		public static int2 ChemicalMissileLaunchCell(int2 target, Rectangle full, Rectangle local)
		{
			var bounds = Rectangle.Intersect(full, local);
			var left = Math.Max(bounds.Left, 2);
			var top = Math.Max(bounds.Top, 2);
			var width = Math.Min(bounds.Width, full.Width - left - 2);
			var height = Math.Min(bounds.Height, full.Height - top - 6);
			var u = ((target.X - target.Y + full.Width) >> 1) - left;
			var v = target.X + target.Y - full.Width - top;
			var centerU = width >> 1;
			var centerV = height >> 1;
			if (Math.Abs(u - centerU) < Math.Abs(v - centerV))
				u = u < centerU ? 0 : width;
			else
				v = v < centerV ? 0 : height;

			u += left;
			v += top;
			return new int2(((v + 1) >> 1) + u, (v >> 1) - u + full.Width);
		}
	}
}

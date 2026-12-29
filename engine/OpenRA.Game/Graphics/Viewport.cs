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
using System.Linq;
using OpenRA.Primitives;

namespace OpenRA.Graphics
{
	[Flags]
	public enum ScrollDirection { None = 0, Up = 1, Left = 2, Down = 4, Right = 8 }

	public interface INotifyViewportZoomExtentsChanged
	{
		void ViewportZoomExtentsChanged(float minZoom, float maxZoom);
	}

	public static class ViewportExts
	{
		public static bool Includes(this ScrollDirection d, ScrollDirection s)
		{
			// PERF: Enum.HasFlag is slower and requires allocations.
			return (d & s) == s;
		}

		public static ScrollDirection Set(this ScrollDirection d, ScrollDirection s, bool val)
		{
			return (d.Includes(s) != val) ? d ^ s : d;
		}
	}

	public class Viewport
	{
		readonly WorldRenderer worldRenderer;
		readonly WorldViewportSizes viewportSizes;
		readonly GraphicSettings graphicSettings;

		// Map bounds (world-px)
		Rectangle mapBounds;
		Rectangle lastMapBounds;
		readonly Size tileSize;

		// Viewport geometry (world-px)
		public int2 CenterLocation { get; private set; }

		public WPos CenterPosition => worldRenderer.ProjectedPosition(CenterLocation);

		public Rectangle Rectangle => new(TopLeft, new Size(viewportSize.X, viewportSize.Y));
		public int2 TopLeft => CenterLocation - viewportSize / 2;
		public int2 BottomRight => TopLeft + viewportSize;
		int2 viewportSize;
		int obscuredLeft;
		int obscuredRight;
		int obscuredViewLeft;
		int obscuredViewRight;
		ProjectedCellRegion cells;
		bool cellsDirty = true;

		ProjectedCellRegion allCells;
		bool allCellsDirty = true;

		WorldViewport lastViewportDistance;
		Size lastNativeResolution;

		float zoom = 1f;
		bool unlockMinZoom;
		float unlockedMinZoomScale;
		float unlockedMinZoom = 1f;

		public float Zoom
		{
			get => zoom;

			private set
			{
				zoom = ConstrainToMap ? Math.Max(value, MapFitZoom(mapBounds, Game.Renderer.NativeResolution)) : value;
				viewportSize = (1f / zoom * new float2(Game.Renderer.NativeResolution)).ToInt2();
				CenterLocation = ClampCenter(CenterLocation);
				cellsDirty = true;
				allCellsDirty = true;
			}
		}

		bool ConstrainToMap => worldRenderer.World.Type == WorldType.Regular;

		// Rectangle.Right/Bottom are exclusive; account for the asymmetric half
		// of odd viewport sizes so not even one outside pixel can scroll into view.
		public static int2 ClampCenterToMap(int2 center, Rectangle bounds, int2 size)
		{
			int ClampAxis(int value, int start, int length, int extent) => extent >= length
				? start + length / 2
				: value.Clamp(start + extent / 2, start + length - (extent - extent / 2));
			return new int2(ClampAxis(center.X, bounds.Left, bounds.Width, size.X),
				ClampAxis(center.Y, bounds.Top, bounds.Height, size.Y));
		}

		public static Rectangle ExpandScrollBounds(Rectangle playable, Rectangle terrain, int2 margin)
		{
			var x = Math.Clamp(margin.X, 0, terrain.Width);
			var y = Math.Clamp(margin.Y, 0, terrain.Height);
			return Rectangle.FromLTRB(Math.Max(terrain.Left, playable.Left - x),
				Math.Max(terrain.Top, playable.Top - y), Math.Min(terrain.Right, playable.Right + x),
				Math.Min(terrain.Bottom, playable.Bottom + y));
		}

		Rectangle ScrollBounds(Map map, int2 topLeft, int2 bottomRight)
		{
			var playable = Rectangle.FromLTRB(topLeft.X, topLeft.Y, bottomRight.X, bottomRight.Y);
			var grid = map.Grid;
			var terrain = new Rectangle(grid.TileSize.Width, grid.TileSize.Height,
				Math.Max(1, (map.MapSize.X - 2) * grid.TileSize.Width),
				Math.Max(1, map.MapSize.Y * grid.TileSize.Height /
					(grid.Type == MapGridType.RectangularIsometric ? 2 : 1) - 2 * grid.TileSize.Height));
			// Maps without a surrounding terrain buffer keep their original limits.
			terrain = Rectangle.Union(terrain, playable);
			var expanded = ExpandScrollBounds(playable, terrain, viewportSizes.MapEdgeScrollMargin);
			if (grid.Type == MapGridType.RectangularIsometric)
			{
				// Raised terrain is projected upward. Allocation dimensions alone
				// overestimate the bottom buffer and expose its diamond-shaped ends.
				var bottom = TerrainCoverageBottom(map.Height, grid.TileSize.Height, expanded, grid.TileSize.Width);
				expanded = Rectangle.FromLTRB(expanded.Left, expanded.Top, expanded.Right,
					Math.Max(playable.Bottom, Math.Min(expanded.Bottom, bottom)));
			}

			return expanded;
		}

		public static int TerrainCoverageBottom(CellLayer<byte> heights, int tileHeight, Rectangle bounds, int tileWidth)
		{
			var bottom = int.MaxValue;
			var firstColumn = Math.Clamp(bounds.Left / tileWidth - 1, 0, heights.Size.Width - 1);
			var lastColumn = Math.Clamp(bounds.Right / tileWidth, firstColumn, heights.Size.Width - 1);
			for (var u = firstColumn; u <= lastColumn; u++)
			{
				var columnBottom = int.MinValue;
				for (var v = 0; v < heights.Size.Height; v++)
					columnBottom = Math.Max(columnBottom, (v - heights[new MPos(u, v)]) * tileHeight / 2);
				// Use the upper tips of the final diamonds, so every horizontal
				// position is backed by terrain, including between staggered rows.
				bottom = Math.Min(bottom, columnBottom);
			}

			return bottom;
		}

		public static float MapFitZoom(Rectangle bounds, Size resolution) =>
			Math.Max((float)resolution.Width / Math.Max(1, bounds.Width),
				(float)resolution.Height / Math.Max(1, bounds.Height));

		// Only the unobscured battlefield must remain within the map. The world
		// underneath the opaque sidebar may extend beyond it.
		int2 VisibleCenterOffset => new int2(obscuredLeft, 0) +
			new int2(Math.Max(1, viewportSize.X - obscuredLeft - obscuredRight), viewportSize.Y) / 2 - viewportSize / 2;

		int2 ClampCenter(int2 center) => ConstrainToMap
			? ClampCenterToMap(center + VisibleCenterOffset, mapBounds,
				new int2(Math.Max(1, viewportSize.X - obscuredLeft - obscuredRight), viewportSize.Y)) - VisibleCenterOffset
			: center.Clamp(mapBounds);

		public void SetObscuredHorizontalMargins(int left, int right)
		{
			obscuredViewLeft = left;
			obscuredViewRight = right;
			var scale = WorldToViewScale.X;
			var newLeft = Math.Clamp((int)Math.Ceiling(Math.Max(0, left) / scale), 0, Math.Max(0, viewportSize.X - 1));
			var newRight = Math.Clamp((int)Math.Ceiling(Math.Max(0, right) / scale), 0, Math.Max(0, viewportSize.X - newLeft - 1));
			if (newLeft == obscuredLeft && newRight == obscuredRight)
				return;

			var previousOffset = VisibleCenterOffset;
			obscuredLeft = newLeft;
			obscuredRight = newRight;
			CenterLocation = ClampCenter(CenterLocation + previousOffset - VisibleCenterOffset);
			cellsDirty = allCellsDirty = true;
		}

		public float MinZoom { get; private set; } = 1f;
		public float MaxZoom { get; private set; } = 2f;

		public void AdjustZoom(float dz)
		{
			// Exponential ensures that equal positive and negative steps have the same effect
			Zoom = (zoom * (float)Math.Exp(dz)).Clamp(unlockMinZoom ? unlockedMinZoom : MinZoom, MaxZoom);
		}

		public void AdjustZoom(float dz, int2 center)
		{
			var oldCenter = worldRenderer.Viewport.ViewToWorldPx(center);
			AdjustZoom(dz);
			var newCenter = worldRenderer.Viewport.ViewToWorldPx(center);
			CenterLocation = ClampCenter(CenterLocation + oldCenter - newCenter);
		}

		public void ToggleZoom()
		{
			// Unlocked zooms always reset to the default zoom
			if (zoom < MinZoom)
				Zoom = MinZoom;
			else
				Zoom = zoom > MinZoom ? MinZoom : MaxZoom;
		}

		public void UnlockMinimumZoom(float scale)
		{
			unlockMinZoom = true;
			unlockedMinZoomScale = scale;
			UpdateViewportZooms(false);
		}

		public static long LastMoveRunTime = 0;
		public static int2 LastMousePos;

		public ScrollDirection GetBlockedDirections()
		{
			var ret = ScrollDirection.None;
			var minimum = ClampCenter(new int2(int.MinValue, int.MinValue));
			var maximum = ClampCenter(new int2(int.MaxValue, int.MaxValue));
			if (CenterLocation.Y <= minimum.Y)
				ret |= ScrollDirection.Up;
			if (CenterLocation.X <= minimum.X)
				ret |= ScrollDirection.Left;
			if (CenterLocation.Y >= maximum.Y)
				ret |= ScrollDirection.Down;
			if (CenterLocation.X >= maximum.X)
				ret |= ScrollDirection.Right;

			return ret;
		}

		public Viewport(WorldRenderer wr, Map map)
		{
			worldRenderer = wr;
			var grid = Game.ModData.Manifest.Get<MapGrid>();
			viewportSizes = Game.ModData.Manifest.Get<WorldViewportSizes>();
			graphicSettings = Game.Settings.Graphics;

			// Calculate map bounds in world-px
			if (wr.World.Type == WorldType.Editor)
			{
				// The full map is visible in the editor
				var width = map.MapSize.X * grid.TileSize.Width;
				var height = map.MapSize.Y * grid.TileSize.Height;
				if (wr.World.Map.Grid.Type == MapGridType.RectangularIsometric)
					height /= 2;

				mapBounds = new Rectangle(0, 0, width, height);
				CenterLocation = new int2(width / 2, height / 2);
			}
			else
			{
				var tl = wr.ScreenPxPosition(map.ProjectedTopLeft);
				var br = wr.ScreenPxPosition(map.ProjectedBottomRight);
				mapBounds = ScrollBounds(map, tl, br);
				CenterLocation = (tl + br) / 2;
			}

			lastMapBounds = map.Bounds;
			tileSize = grid.TileSize;

			UpdateViewportZooms();
		}

		public void RefreshMapBounds()
		{
			var map = worldRenderer.World.Map;
			if (worldRenderer.World.Type == WorldType.Editor || lastMapBounds == map.Bounds)
				return;
			lastMapBounds = map.Bounds;
			var tl = worldRenderer.ScreenPxPosition(map.ProjectedTopLeft);
			var br = worldRenderer.ScreenPxPosition(map.ProjectedBottomRight);
			mapBounds = ScrollBounds(map, tl, br);
			UpdateViewportZooms(false);
			cellsDirty = allCellsDirty = true;
		}

		public void Tick()
		{
			RefreshMapBounds();
			if (lastViewportDistance != graphicSettings.ViewportDistance)
				UpdateViewportZooms();
			else if (lastNativeResolution != Game.Renderer.NativeResolution)
				UpdateViewportZooms(false);
		}

		void UpdateViewportZooms(bool resetCurrentZoom = true)
		{
			lastViewportDistance = graphicSettings.ViewportDistance;
			lastNativeResolution = Game.Renderer.NativeResolution;

			var vd = graphicSettings.ViewportDistance;
			var defaultZoom = viewportSizes.GetMinimumZoom(vd, Game.Renderer.NativeResolution.Height);
			MinZoom = viewportSizes.GetManualMinimumZoom(vd, Game.Renderer.NativeResolution.Height,
				OperatingSystem.IsIOS() || OperatingSystem.IsAndroid());

			if (ConstrainToMap)
				MinZoom = Math.Max(MinZoom, MapFitZoom(mapBounds, Game.Renderer.NativeResolution));

			MaxZoom = viewportSizes.GetMaximumZoom(
				vd, defaultZoom, Game.Renderer.NativeResolution.Height);
			MaxZoom = Math.Max(MinZoom, MaxZoom);

			if (unlockMinZoom)
			{
				// Spectators and the map editor support zooming out by an extra factor of two.
				// TODO: Allow zooming out until the full map is visible
				// We need to improve our viewport scroll handling to center the map as we zoom out
				// before this will work well enough to enable
				unlockedMinZoom = MinZoom * unlockedMinZoomScale;
				if (ConstrainToMap)
					unlockedMinZoom = Math.Max(unlockedMinZoom, MapFitZoom(mapBounds, Game.Renderer.NativeResolution));
			}

			var minZoom = unlockMinZoom ? unlockedMinZoom : MinZoom;
			Zoom = resetCurrentZoom ? defaultZoom.Clamp(minZoom, MaxZoom) : Zoom.Clamp(minZoom, MaxZoom);
			var maxSize = 1f / minZoom * new float2(Game.Renderer.NativeResolution);
			Game.Renderer.SetMaximumViewportSize(new Size((int)maxSize.X, (int)maxSize.Y));

			foreach (var t in worldRenderer.World.WorldActor.TraitsImplementing<INotifyViewportZoomExtentsChanged>())
				t.ViewportZoomExtentsChanged(minZoom, MaxZoom);
		}

		public CPos ViewToWorld(int2 view)
		{
			var world = worldRenderer.Viewport.ViewToWorldPx(view);
			var map = worldRenderer.World.Map;
			var candidates = CandidateMouseoverCells(world).ToList();

			foreach (var uv in candidates)
			{
				// Coarse filter to nearby cells
				var p = map.CenterOfCell(uv.ToCPos(map.Grid.Type));
				var s = worldRenderer.ScreenPxPosition(p);
				if (Math.Abs(s.X - world.X) <= tileSize.Width && Math.Abs(s.Y - world.Y) <= tileSize.Height)
				{
					var ramp = map.Grid.Ramps[map.Ramp.Contains(uv) ? map.Ramp[uv] : 0];
					var pos = map.CenterOfCell(uv.ToCPos(map)) - new WVec(0, 0, ramp.CenterHeightOffset);
					var screen = ramp.Corners.Select(c => worldRenderer.ScreenPxPosition(pos + c)).ToArray();
					if (screen.PolygonContains(world))
						return uv.ToCPos(map);
				}
			}

			// Mouse is not directly over a cell (perhaps on a cliff)
			// Try and find the closest cell
			if (candidates.Count > 0)
			{
				return candidates.MinBy(uv =>
				{
					var p = map.CenterOfCell(uv.ToCPos(map.Grid.Type));
					var s = worldRenderer.ScreenPxPosition(p);
					var dx = Math.Abs(s.X - world.X);
					var dy = Math.Abs(s.Y - world.Y);

					return dx * dx + dy * dy;
				}).ToCPos(map);
			}

			// Something is very wrong, but lets return something that isn't completely bogus and hope the caller can recover
			return worldRenderer.World.Map.CellContaining(worldRenderer.ProjectedPosition(ViewToWorldPx(view)));
		}

		/// <summary>Returns an unfiltered list of all cells that could potentially contain the mouse cursor.</summary>
		IEnumerable<MPos> CandidateMouseoverCells(int2 world)
		{
			var map = worldRenderer.World.Map;
			var tileScale = map.Grid.TileScale / 2;
			var minPos = worldRenderer.ProjectedPosition(world);

			// Find all the cells that could potentially have been clicked.
			MPos a;
			MPos b;
			if (map.Grid.Type == MapGridType.RectangularIsometric)
			{
				// TODO: this generates too many cells.
				a = map.CellContaining(minPos - new WVec(tileScale, 0, 0)).ToMPos(map.Grid.Type);
				b = map.CellContaining(minPos + new WVec(tileScale, tileScale * map.Grid.MaximumTerrainHeight, 0)).ToMPos(map.Grid.Type);
			}
			else
			{
				a = map.CellContaining(minPos).ToMPos(map.Grid.Type);
				b = map.CellContaining(minPos + new WVec(0, tileScale * map.Grid.MaximumTerrainHeight, 0)).ToMPos(map.Grid.Type);
			}

			for (var v = b.V; v >= a.V; v--)
				for (var u = b.U; u >= a.U; u--)
					yield return new MPos(u, v);
		}

		float2 WorldToViewScale => OperatingSystem.IsIOS() ?
			new float2(Game.Renderer.WorldCompositeSize) / new float2(Math.Max(1, viewportSize.X), Math.Max(1, viewportSize.Y)) :
			new float2(Zoom / graphicSettings.UIScale, Zoom / graphicSettings.UIScale);

		public int2 ViewToWorldPx(int2 view)
		{
			var offset = OperatingSystem.IsIOS() ? view.ToFloat2() / WorldToViewScale :
				graphicSettings.UIScale / Zoom * view.ToFloat2();
			return offset.ToInt2() + TopLeft;
		}

		public int2 WorldToViewPx(int2 world) => (WorldToViewScale * (world - TopLeft).ToFloat2()).ToInt2();
		public int2 WorldToViewPx(in float3 world) => (WorldToViewScale * (world - TopLeft).XY).ToInt2();

		public void Center(IEnumerable<Actor> actors)
		{
			var actorsCollection = actors as IReadOnlyCollection<Actor>;
			actorsCollection ??= actors.ToList();

			if (actorsCollection.Count == 0)
				return;

			Center(actorsCollection.Select(a => a.CenterPosition).Average());
		}

		public void Center(WPos pos)
		{
			CenterLocation = ClampCenter(worldRenderer.ScreenPxPosition(pos) - VisibleCenterOffset);
			cellsDirty = true;
			allCellsDirty = true;
		}

		public void RestoreSavedView(int2 center, float? savedZoom = null)
		{
			if (savedZoom.HasValue)
			{
				if (!float.IsFinite(savedZoom.Value) || savedZoom.Value <= 0)
					throw new ArgumentOutOfRangeException(nameof(savedZoom));

				Zoom = savedZoom.Value.Clamp(unlockMinZoom ? unlockedMinZoom : MinZoom, MaxZoom);
				SetObscuredHorizontalMargins(obscuredViewLeft, obscuredViewRight);
			}

			// Saved centers already include the sidebar offset. Avoid applying it a second time.
			CenterLocation = ClampCenter(center);
			cellsDirty = allCellsDirty = true;
		}

		public void Scroll(float2 delta, bool ignoreBorders)
		{
			// Convert scroll delta from world-px to viewport-px
			CenterLocation += (1f / Zoom * delta).ToInt2();
			cellsDirty = true;
			allCellsDirty = true;

			if (ConstrainToMap || !ignoreBorders)
				CenterLocation = ClampCenter(CenterLocation);
		}

		public bool RenderMapEdgeScenery => viewportSizes.MapEdgeScrollMargin.X > 0 || viewportSizes.MapEdgeScrollMargin.Y > 0;

		// Rectangle (in viewport coords) that contains things to be drawn
		public Rectangle GetScissorBounds(bool insideBounds)
		{
			// Camera and render clipping must use the same scenery extent.
			if (insideBounds && RenderMapEdgeScenery)
				return Rectangle.FromLTRB(mapBounds.Left - TopLeft.X, mapBounds.Top - TopLeft.Y,
					mapBounds.Right - TopLeft.X, mapBounds.Bottom - TopLeft.Y);

			// Visible rectangle in world coordinates (expanded to the corners of the cells)
			var bounds = insideBounds ? VisibleCellsInsideBounds : AllVisibleCells;
			var map = worldRenderer.World.Map;
			var ctl = map.CenterOfCell(((MPos)bounds.TopLeft).ToCPos(map)) - new WVec(512, 512, 0);
			var cbr = map.CenterOfCell(((MPos)bounds.BottomRight).ToCPos(map)) + new WVec(512, 512, 0);

			// Convert to screen coordinates
			var tl = worldRenderer.ScreenPxPosition(ctl - new WVec(0, 0, ctl.Z)) - TopLeft;
			var br = worldRenderer.ScreenPxPosition(cbr - new WVec(0, 0, cbr.Z)) - TopLeft;

			// Add an extra half-cell fudge to avoid clipping isometric tiles
			return Rectangle.FromLTRB(tl.X - tileSize.Width / 2, tl.Y - tileSize.Height / 2,
				br.X + tileSize.Width / 2, br.Y + tileSize.Height / 2);
		}

		ProjectedCellRegion CalculateVisibleCells(bool insideBounds)
		{
			var map = worldRenderer.World.Map;

			// Calculate the projected cell position at the corners of the visible area
			var tl = (PPos)map.CellContaining(worldRenderer.ProjectedPosition(TopLeft)).ToMPos(map);
			var br = (PPos)map.CellContaining(worldRenderer.ProjectedPosition(BottomRight)).ToMPos(map);

			// RectangularIsometric maps don't have straight edges, and so we need an additional
			// cell margin to include the cells that are half visible on each edge.
			if (map.Grid.Type == MapGridType.RectangularIsometric)
			{
				tl = new PPos(tl.U - 1, tl.V - 1);
				br = new PPos(br.U + 1, br.V + 1);
			}

			// Clamp to the visible map bounds, if requested
			if (insideBounds)
			{
				tl = map.Clamp(tl);
				br = map.Clamp(br);
			}

			return new ProjectedCellRegion(map, tl, br);
		}

		public ProjectedCellRegion VisibleCellsInsideBounds
		{
			get
			{
				if (cellsDirty)
				{
					cells = CalculateVisibleCells(true);
					cellsDirty = false;
				}

				return cells;
			}
		}

		public ProjectedCellRegion AllVisibleCells
		{
			get
			{
				if (allCellsDirty)
				{
					allCells = CalculateVisibleCells(false);
					allCellsDirty = false;
				}

				return allCells;
			}
		}
	}
}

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
using OpenRA.Primitives;

namespace OpenRA.Traits
{
	[TraitLocation(SystemActors.Player | SystemActors.EditorPlayer)]
	[Desc("Required for shroud and fog visibility checks. Add this to the player actor.")]
	public class ShroudInfo : TraitInfo, ILobbyOptions
	{
		[FluentReference]
		[Desc("Descriptive label for the fog checkbox in the lobby.")]
		public readonly string FogCheckboxLabel = "checkbox-fog-of-war.label";

		[FluentReference]
		[Desc("Tooltip description for the fog checkbox in the lobby.")]
		public readonly string FogCheckboxDescription = "checkbox-fog-of-war.description";

		[Desc("Default value of the fog checkbox in the lobby.")]
		public readonly bool FogCheckboxEnabled = true;

		[Desc("Prevent the fog enabled state from being changed in the lobby.")]
		public readonly bool FogCheckboxLocked = false;

		[Desc("Whether to display the fog checkbox in the lobby.")]
		public readonly bool FogCheckboxVisible = true;

		[Desc("Display order for the fog checkbox in the lobby.")]
		public readonly int FogCheckboxDisplayOrder = 0;

		[FluentReference]
		[Desc("Descriptive label for the explored map checkbox in the lobby.")]
		public readonly string ExploredMapCheckboxLabel = "checkbox-explored-map.label";

		[FluentReference]
		[Desc("Tooltip description for the explored map checkbox in the lobby.")]
		public readonly string ExploredMapCheckboxDescription = "checkbox-explored-map.description";

		[Desc("Default value of the explore map checkbox in the lobby.")]
		public readonly bool ExploredMapCheckboxEnabled = false;

		[Desc("Prevent the explore map enabled state from being changed in the lobby.")]
		public readonly bool ExploredMapCheckboxLocked = false;

		[Desc("Whether to display the explore map checkbox in the lobby.")]
		public readonly bool ExploredMapCheckboxVisible = true;

		[Desc("Display order for the explore map checkbox in the lobby.")]
		public readonly int ExploredMapCheckboxDisplayOrder = 0;

		IEnumerable<LobbyOption> ILobbyOptions.LobbyOptions(MapPreview map)
		{
			yield return new LobbyBooleanOption(map, "explored", ExploredMapCheckboxLabel, ExploredMapCheckboxDescription,
				ExploredMapCheckboxVisible, ExploredMapCheckboxDisplayOrder, ExploredMapCheckboxEnabled, ExploredMapCheckboxLocked);
			yield return new LobbyBooleanOption(map, "fog", FogCheckboxLabel, FogCheckboxDescription,
				FogCheckboxVisible, FogCheckboxDisplayOrder, FogCheckboxEnabled, FogCheckboxLocked);
		}

		public override object Create(ActorInitializer init) { return new Shroud(init.Self, this); }
	}

	public class Shroud : ISync, INotifyCreated, ITick
	{
		public enum SourceType : byte { PassiveVisibility, Shroud, Visibility }
		public event Action<PPos> OnShroudChanged;
		public int RevealedCells { get; private set; }

		enum ShroudCellType : byte { Shroud, Fog, Visible }
		sealed class ShroudSource
		{
			public readonly SourceType Type;
			public readonly PPos[] ProjectedCells;

			public ShroudSource(SourceType type, PPos[] projectedCells)
			{
				Type = type;
				ProjectedCells = projectedCells;
			}
		}

		// Visible is not a super set of Explored. IsExplored may return false even if IsVisible returns true.
		[Flags]
		public enum CellVisibility : byte { Hidden = 0x0, Explored = 0x1, Visible = 0x2 }

		readonly ShroudInfo info;
		readonly Map map;
		Rectangle lastMapBounds;

		// Individual shroud modifier sources (type and area)
		readonly Dictionary<object, ShroudSource> sources = new();

		// Per-cell count of each source type, used to resolve the final cell type
		readonly ProjectedCellLayer<short> passiveVisibleCount;
		readonly ProjectedCellLayer<short> visibleCount;
		readonly ProjectedCellLayer<short> generatedShroudCount;
		readonly ProjectedCellLayer<bool> explored;
		readonly ProjectedCellLayer<bool> touched;
		bool anyCellTouched;

		// Per-cell cache of the resolved cell type (shroud/fog/visible)
		readonly ProjectedCellLayer<ShroudCellType> resolvedType;

		bool disabledChanged;
		[Sync]
		bool disabled;
		public bool Disabled
		{
			get => disabled;

			set
			{
				if (disabled == value)
					return;

				disabled = value;
				disabledChanged = true;
			}
		}

		bool fogEnabled;
		public bool FogEnabled => !Disabled && fogEnabled;
		public bool ExploreMapEnabled { get; private set; }

		public int Hash { get; private set; }

		// Enabled at runtime on first use
		bool shroudGenerationEnabled;
		bool passiveVisibilityEnabled;

		public Shroud(Actor self, ShroudInfo info)
		{
			this.info = info;
			map = self.World.Map;
			lastMapBounds = map.Bounds;

			passiveVisibleCount = new ProjectedCellLayer<short>(map);
			visibleCount = new ProjectedCellLayer<short>(map);
			generatedShroudCount = new ProjectedCellLayer<short>(map);
			explored = new ProjectedCellLayer<bool>(map);
			touched = new ProjectedCellLayer<bool>(map);
			anyCellTouched = true;

			// Defaults to 0 = Shroud
			resolvedType = new ProjectedCellLayer<ShroudCellType>(map);
		}

		void INotifyCreated.Created(Actor self)
		{
			var gs = self.World.LobbyInfo.GlobalSettings;
			// Locked rules must also override persisted lobby/save options.
			fogEnabled = info.FogCheckboxLocked ? info.FogCheckboxEnabled
				: gs.OptionOrDefault("fog", info.FogCheckboxEnabled);

			ExploreMapEnabled = gs.OptionOrDefault("explored", info.ExploredMapCheckboxEnabled);
			if (ExploreMapEnabled)
				self.World.AddFrameEndTask(w => ExploreAll());

			if (!fogEnabled && ExploreMapEnabled)
				RevealedCells = map.ProjectedCells.Length;
		}

		void ITick.Tick(Actor self)
		{
			RefreshMapBounds();
			if (!anyCellTouched && !disabledChanged)
				return;

			anyCellTouched = false;

			if (OnShroudChanged == null)
			{
				disabledChanged = false;
				return;
			}

			// PERF: Parts of this loop are very hot.
			// We loop over the direct index that represents the PPos in
			// the ProjectedCellLayers, converting to a PPos only if
			// it is needed (which is the uncommon case.)
			if (disabledChanged)
			{
				touched.SetAll(false);
				var maxIndex = touched.MaxIndex;
				for (var index = 0; index < maxIndex; index++)
					UpdateCell(index, self);
			}
			else
			{
				// PERF: Most cells are unchanged, use IndexOf for fast vectorized search.
				var index = touched.IndexOf(true, 0);
				while (index != -1)
				{
					touched[index] = false;
					UpdateCell(index, self);
					index = touched.IndexOf(true, index + 1);
				}
			}

			Hash = Sync.HashPlayer(self.Owner) + self.World.WorldTick;
			disabledChanged = false;
		}

		void UpdateCell(int index, Actor self)
		{
			var type = ShroudCellType.Shroud;

			if (explored[index])
			{
				var count = visibleCount[index];
				if (!shroudGenerationEnabled || count > 0 || generatedShroudCount[index] == 0)
				{
					if (passiveVisibilityEnabled)
						count += passiveVisibleCount[index];

					type = count > 0 ? ShroudCellType.Visible : ShroudCellType.Fog;
				}
			}

			// PERF: Most cells are unchanged
			var oldResolvedType = resolvedType[index];
			if (type != oldResolvedType || disabledChanged)
			{
				resolvedType[index] = type;
				var puv = touched.PPosFromIndex(index);
				if (map.Contains(puv))
					OnShroudChanged(puv);

				if (!disabledChanged && (fogEnabled || !ExploreMapEnabled))
				{
					if (type == ShroudCellType.Visible)
						RevealedCells++;
					else if (fogEnabled && oldResolvedType == ShroudCellType.Visible)
						RevealedCells--;
				}

				if (self.Owner.WinState == WinState.Lost)
					RevealedCells = 0;
			}
		}

		public static IEnumerable<PPos> ProjectedCellsInRange(Map map, WPos pos, WDist minRange, WDist maxRange, int maxHeightDelta = -1)
		{
			// Account for potential extra half-cell from odd-height terrain
			var r = (maxRange.Length + 1023 + 512) / 1024;
			var minLimit = minRange.LengthSquared;
			var maxLimit = maxRange.LengthSquared;

			// Project actor position into the shroud plane
			var projectedPos = pos - new WVec(0, pos.Z, pos.Z);
			var projectedCell = map.CellContaining(projectedPos);
			var projectedHeight = pos.Z / 512;

			foreach (var c in map.FindTilesInAnnulus(projectedCell, minRange.Length / 1024, r, true))
			{
				var dist = (map.CenterOfCell(c) - projectedPos).HorizontalLengthSquared;
				if (dist <= maxLimit && (dist == 0 || dist > minLimit))
				{
					var puv = (PPos)c.ToMPos(map);
					if (maxHeightDelta < 0 || map.ProjectedHeight(puv) < projectedHeight + maxHeightDelta)
						yield return puv;
				}
			}
		}

		public static IEnumerable<PPos> ProjectedCellsInRange(Map map, CPos cell, WDist range, int maxHeightDelta = -1)
		{
			return ProjectedCellsInRange(map, map.CenterOfCell(cell), WDist.Zero, range, maxHeightDelta);
		}

		// Only cache relative geometry. Keys are bounded by two grid types, 12 whole-cell
		// radii, 9 steps and the centre or a half-tile offset on either axis.
		const int MaxCachedRadius = 12;
		[ThreadStatic] static Dictionary<(MapGridType Grid, int Radius, CVec Step, WVec Shift), CVec[]> footprintOffsets;

		// Fast path for footprints with no inner radius or height restriction.
		// Fall back to ProjectedCellsInRange for uneven footprints and unusual ranges.
		public static bool TryProjectAdjacentCells(Map map, CPos from, CPos to, WDist range, out PPos[] cells)
			=> TryReprojectAdjacentCells(map, from, to, range, null, null, out cells);

		/// <summary>
		/// Refresh a source's projection. The result can still be used by other
		/// players. Treat it as read-only and never return it to a pool.
		/// Use TryProjectAdjacentCells for an independent array.
		/// </summary>
		public static bool TryReprojectAdjacentCells(Map map, CPos from, CPos to, WDist range,
			Shroud previous, object source, out PPos[] cells)
		{
			cells = null;
			if (range.Length <= 0 || range.Length > MaxCachedRadius * 1024 || range.Length % 1024 != 0)
				return false;

			var radius = range.Length / 1024;
			if (radius + 1 >= map.Grid.TilesByDistance.Length ||
				!TryProjectedCenter(map, from, radius + 1, out var first, out var shift) ||
				!TryProjectedCenter(map, to, radius + 1, out var last, out var endShift) || shift != endShift)
				return false;

			var step = last - first;
			if (Math.Abs(step.X) > 1 || Math.Abs(step.Y) > 1)
				return false;

			var key = (map.Grid.Type, radius, step, shift);
			footprintOffsets ??= new();
			if (!footprintOffsets.TryGetValue(key, out var offsets))
			{
				offsets = BuildFootprintOffsets(map, radius, step, shift);
				footprintOffsets.Add(key, offsets);
			}

			// Clip against the current tile layer, not the playable area. Sources may
			// retain cells beyond the current mission bounds for later expansion.
			var size = map.Tiles.Size;
			var origin = FootprintOffset(map.Grid.Type, new CVec(first.X, first.Y));
			if (previous != null && previous.map == map && source != null &&
				previous.sources.TryGetValue(source, out var state) &&
				MatchesFootprint(offsets, origin, size, state.ProjectedCells))
			{
				cells = state.ProjectedCells;
				return true;
			}

			cells = new PPos[offsets.Length];
			var count = 0;
			foreach (var offset in offsets)
			{
				// Add before halving so odd-row carries are preserved. Arithmetic
				// shift keeps mirrored cells (including X - Y == -1) out of bounds.
				var u = (origin.X + offset.X) >> 1;
				var v = origin.Y + offset.Y;
				if ((uint)u < (uint)size.Width && (uint)v < (uint)size.Height)
					cells[count++] = new PPos(u, v);
			}

			if (count != cells.Length)
				Array.Resize(ref cells, count);
			return true;
		}

		// Recheck every coordinate in order, including clipping at the tile
		// edges. Never change the old array, which allies can still reference.
		static bool MatchesFootprint(CVec[] offsets, CVec origin, Size size, PPos[] previous)
		{
			if (previous.Length > offsets.Length)
				return false;

			// A second occupied tile may append a thin rim after a long common
			// prefix. If the last cell survives clipping it must also be last
			// in the previous projection. A match still needs the full check.
			if (previous.Length < offsets.Length)
			{
				var tail = offsets[^1];
				var x = (origin.X + tail.X) >> 1;
				var y = origin.Y + tail.Y;
				if ((uint)x < (uint)size.Width && (uint)y < (uint)size.Height &&
					(previous.Length == 0 || previous[^1] != new PPos(x, y)))
					return false;
			}

			var count = 0;
			foreach (var offset in offsets)
			{
				var u = (origin.X + offset.X) >> 1;
				var v = origin.Y + offset.Y;
				if ((uint)u >= (uint)size.Width || (uint)v >= (uint)size.Height)
					continue;

				if (count == previous.Length || previous[count++] != new PPos(u, v))
					return false;
			}

			return count == previous.Length;
		}

		static bool TryProjectedCenter(Map map, CPos cell, int margin, out CPos center, out WVec shift)
		{
			var pos = map.CenterOfCell(cell);
			var projected = pos - new WVec(0, pos.Z, pos.Z);
			center = map.CellContaining(projected);
			shift = WVec.Zero;

			// The original distance test uses absolute XY. Offset arithmetic is
			// equivalent only if candidates do not wrap the packed 12-bit coordinates.
			if (center.X < -2048 + margin || center.X > 2047 - margin ||
				center.Y < -2048 + margin || center.Y > 2047 - margin)
				return false;

			var aligned = map.CenterOfCell(center);
			shift = new WVec(aligned.X - projected.X, aligned.Y - projected.Y, 0);
			if (shift == WVec.Zero)
				return true;

			// Odd-height isometric terrain shifts the projection by half a tile.
			return map.Grid.Type == MapGridType.RectangularIsometric &&
				(shift.X == 0 || shift.Y == 0) && shift.HorizontalLengthSquared == map.CellHeightStep.LengthSquared;
		}

		// Keep the half-column bit in the horizontal numerator until after translation.
		static CVec FootprintOffset(MapGridType grid, CVec delta) =>
			grid == MapGridType.RectangularIsometric
				? new CVec(delta.X - delta.Y, delta.X + delta.Y)
				: new CVec(2 * delta.X, delta.Y);

		static CVec[] BuildFootprintOffsets(Map map, int radius, CVec step, WVec shift)
		{
			var result = new List<CVec>();
			var seen = new HashSet<CVec>();
			var limit = new WDist(radius * 1024).LengthSquared;
			// Follow FindTilesInAnnulus order, keeping the first occurrence of
			// overlaps. The XY metric differs slightly between the two grids.
			for (var pass = 0; pass < (step == CVec.Zero ? 1 : 2); pass++)
				for (var i = 0; i <= radius + 1; i++)
					foreach (var offset in map.Grid.TilesByDistance[i])
					{
						if ((map.Offset(offset, 0) + shift).HorizontalLengthSquared > limit)
							continue;

						var relative = pass == 0 ? offset : step + offset;
						if (seen.Add(relative))
							result.Add(FootprintOffset(map.Grid.Type, relative));
					}

			return result.ToArray();
		}

		void RefreshMapBounds()
		{
			if (lastMapBounds == map.Bounds)
				return;

			var previousBounds = lastMapBounds;
			lastMapBounds = map.Bounds;
			passiveVisibleCount.SetAll(0);
			visibleCount.SetAll(0);
			generatedShroudCount.SetAll(0);
			foreach (var source in sources.Values)
				AddSourceCells(source.Type, source.ProjectedCells);

			// Preserve exploration history, including explicit resets in the old area.
			if (ExploreMapEnabled)
				foreach (var cell in map.ProjectedCells)
					if (!previousBounds.Contains(cell.U, cell.V))
						explored[cell] = true;

			if (!fogEnabled && ExploreMapEnabled)
				RevealedCells = map.ProjectedCells.Length;

			touched.SetAll(true);
			anyCellTouched = true;
		}

		public void AddSource(object key, SourceType type, PPos[] projectedCells)
		{
			RefreshMapBounds();
			if (!sources.TryAdd(key, new ShroudSource(type, projectedCells)))
				throw new InvalidOperationException("Attempting to add duplicate shroud source");

			AddSourceCells(type, projectedCells);
		}

		// Equivalent to removing and re-adding the source. If the same
		// immutable array is still installed with the same type, the two
		// count changes cancel, even for duplicate cells. Reapply exploration
		// and dirty flags, including after a change to the playable bounds.
		public void RefreshSource(object key, SourceType type, PPos[] projectedCells)
		{
			RefreshMapBounds();
			if (sources.TryGetValue(key, out var state) && state.Type == type && state.ProjectedCells == projectedCells)
			{
				AddSourceCells(type, projectedCells, false);
				return;
			}

			RemoveSource(key);
			AddSource(key, type, projectedCells);
		}

		// The counter layer and the playable bounds are fixed for one source.
		// A footprint can contain duplicates, each of which contributes to the count.
		ProjectedCellLayer<short> SourceCounts(SourceType type) => type switch
		{
			SourceType.Visibility => visibleCount,
			SourceType.PassiveVisibility => passiveVisibleCount,
			SourceType.Shroud => generatedShroudCount,
			_ => null,
		};

		void AddSourceCells(SourceType type, PPos[] projectedCells, bool increment = true)
		{
			var counts = increment ? SourceCounts(type) : null;
			var bounds = map.Bounds;
			var dirty = touched;
			var exploration = type == SourceType.Visibility || type == SourceType.PassiveVisibility ? explored : null;
			var changed = false;
			foreach (var puv in projectedCells)
			{
				if (!bounds.Contains(puv.U, puv.V))
					continue;

				var index = dirty.Index(puv);
				dirty[index] = true;
				changed = true;
				if (counts != null)
					counts[index]++;
				if (exploration != null)
					exploration[index] = true;
			}

			if (changed)
			{
				anyCellTouched = true;
				passiveVisibilityEnabled |= type == SourceType.PassiveVisibility;
				shroudGenerationEnabled |= type == SourceType.Shroud;
			}
		}

		public void RemoveSource(object key)
		{
			RefreshMapBounds();
			if (!sources.Remove(key, out var state))
				return;

			var counts = SourceCounts(state.Type);
			var bounds = map.Bounds;
			var dirty = touched;
			var changed = false;
			foreach (var puv in state.ProjectedCells)
			{
				if (!bounds.Contains(puv.U, puv.V))
					continue;

				var index = dirty.Index(puv);
				dirty[index] = true;
				changed = true;
				if (counts != null)
					counts[index]--;
			}

			anyCellTouched |= changed;
		}

		public void ExploreProjectedCells(IEnumerable<PPos> cells)
		{
			foreach (var puv in cells)
			{
				if (map.Contains(puv))
				{
					var index = touched.Index(puv);
					if (!explored[index])
					{
						touched[index] = true;
						anyCellTouched = true;
						explored[index] = true;
					}
				}
			}
		}

		public void Explore(Shroud s)
		{
			if (map.Bounds != s.map.Bounds)
				throw new ArgumentException("The map bounds of these shrouds do not match.", nameof(s));

			foreach (var puv in map.ProjectedCells)
			{
				var index = touched.Index(puv);
				if (!explored[index] && s.explored[index])
				{
					touched[index] = true;
					anyCellTouched = true;
					explored[index] = true;
				}
			}
		}

		public void ExploreAll()
		{
			foreach (var puv in map.ProjectedCells)
			{
				var index = touched.Index(puv);
				if (!explored[index])
				{
					touched[index] = true;
					anyCellTouched = true;
					explored[index] = true;
				}
			}
		}

		public void ResetExploration()
		{
			ResetExploration(map.ProjectedCells);
		}

		public void ResetExploration(IEnumerable<PPos> cells)
		{
			foreach (var puv in cells)
			{
				if (!map.Contains(puv))
					continue;

				var index = touched.Index(puv);
				touched[index] = true;
				explored[index] = visibleCount[index] + passiveVisibleCount[index] > 0;
				anyCellTouched = true;
			}
		}

		public void GrowShroudOneCell()
		{
			var edge = new List<PPos>();
			foreach (var projected in map.ProjectedCells)
			{
				var index = explored.Index(projected);
				if (!explored[index] || visibleCount[index] + passiveVisibleCount[index] > 0)
					continue;

				var cell = ((MPos)projected).ToCPos(map);
				foreach (var direction in CVec.Directions)
				{
					var neighbor = (PPos)(cell + direction).ToMPos(map);
					if (!map.Contains(neighbor) || explored[neighbor])
						continue;

					edge.Add(projected);
					break;
				}
			}

			// Select the whole edge before updating it, so one action grows only one layer.
			foreach (var projected in edge)
			{
				explored[projected] = false;
				touched[projected] = true;
			}

			anyCellTouched |= edge.Count > 0;
		}

		public bool IsExplored(WPos pos)
		{
			return IsExplored(map.ProjectedCellCovering(pos));
		}

		public bool IsExplored(CPos cell)
		{
			return IsExplored(cell.ToMPos(map));
		}

		public bool IsExplored(MPos uv)
		{
			if (!map.Contains(uv))
				return false;

			foreach (var puv in map.ProjectedCellsCovering(uv))
				if (IsExplored(puv))
					return true;

			return false;
		}

		public bool IsExplored(PPos puv)
		{
			if (Disabled)
				return map.Contains(puv);

			return resolvedType.Contains(puv) && resolvedType[puv] > ShroudCellType.Shroud;
		}

		public bool IsVisible(WPos pos)
		{
			return IsVisible(map.ProjectedCellCovering(pos));
		}

		public bool IsVisible(CPos cell)
		{
			return IsVisible(cell.ToMPos(map));
		}

		public bool IsVisible(MPos uv)
		{
			foreach (var puv in map.ProjectedCellsCovering(uv))
				if (IsVisible(puv))
					return true;

			return false;
		}

		// In internal shroud coords
		public bool IsVisible(PPos puv)
		{
			if (!FogEnabled)
				return map.Contains(puv);

			return resolvedType.Contains(puv) && resolvedType[puv] == ShroudCellType.Visible;
		}

		public bool Contains(PPos uv)
		{
			// Check that uv is inside the map area. There is nothing special
			// about explored here: any of the CellLayers would have been suitable.
			return explored.Contains(uv);
		}

		public CellVisibility GetVisibility(WPos pos)
		{
			return GetVisibility(map.ProjectedCellCovering(pos));
		}

		// PERF: Combine IsExplored and IsVisible.
		public CellVisibility GetVisibility(PPos puv)
		{
			var state = CellVisibility.Hidden;

			if (Disabled)
			{
				if (fogEnabled)
				{
					// Shroud disabled, Fog enabled
					if (resolvedType.Contains(puv))
					{
						state |= CellVisibility.Explored;

						if (resolvedType[puv] == ShroudCellType.Visible)
							state |= CellVisibility.Visible;
					}
				}
				else if (map.Contains(puv))
					state |= CellVisibility.Explored | CellVisibility.Visible;
			}
			else
			{
				if (fogEnabled)
				{
					// Shroud and Fog enabled
					if (resolvedType.Contains(puv))
					{
						var rt = resolvedType[puv];
						if (rt == ShroudCellType.Visible)
							state |= CellVisibility.Explored | CellVisibility.Visible;
						else if (rt > ShroudCellType.Shroud)
							state |= CellVisibility.Explored;
					}
				}
				else if (resolvedType.Contains(puv))
				{
					// We do not set Explored since IsExplored may return false.
					state |= CellVisibility.Visible;

					if (resolvedType[puv] > ShroudCellType.Shroud)
						state |= CellVisibility.Explored;
				}
			}

			return state;
		}
	}
}

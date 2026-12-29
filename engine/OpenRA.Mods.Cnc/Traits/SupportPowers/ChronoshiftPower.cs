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

using System.Collections.Generic;
using System.Linq;
using OpenRA.Graphics;
using OpenRA.Mods.Common.Graphics;
using OpenRA.Mods.Common.Orders;
using OpenRA.Mods.Common.Traits;
using OpenRA.Primitives;
using OpenRA.Traits;

namespace OpenRA.Mods.Cnc.Traits
{
	sealed class ChronoshiftPowerInfo : SupportPowerInfo
	{
		[FieldLoader.Require]
		[Desc("Size of the footprint of the affected area.")]
		public readonly CVec Dimensions = CVec.Zero;

		[FieldLoader.Require]
		[Desc("Actual footprint. Cells marked as x will be affected.")]
		public readonly string Footprint = string.Empty;

		[Desc("Ticks until returning after teleportation.")]
		public readonly int Duration = 750;

		public readonly string SourcePower = null;

		[PaletteReference]
		public readonly string TargetOverlayPalette = TileSet.TerrainPaletteInternalName;

		[Desc("Render the source and destination footprints as resolution-independent outlines instead of filled sprites.")]
		public readonly bool UseFootprintOutline = false;

		[Desc("Optional looping targeting effect, replacing the cell grid.")]
		public readonly string TargetAnimationImage = null;

		[SequenceReference(nameof(TargetAnimationImage), allowNullImage: true)]
		public readonly string TargetAnimationSequence = "idle";

		[Desc("Outline color used while selecting the source area.")]
		public readonly Color SourceFootprintColor = Color.FromArgb(224, Color.Cyan);

		[Desc("Outline color used for valid destination cells.")]
		public readonly Color ValidFootprintColor = Color.FromArgb(224, Color.LimeGreen);

		[Desc("Outline color used for invalid destination cells.")]
		public readonly Color InvalidFootprintColor = Color.FromArgb(224, Color.Red);

		[Desc("Width of the colored footprint outline in screen pixels.")]
		public readonly int FootprintOutlineWidth = 2;

		[Desc("Contrast line rendered behind footprint outlines.")]
		public readonly Color FootprintOutlineContrastColor = Color.FromArgb(96, Color.Black);

		[Desc("Width of the footprint contrast line in screen pixels.")]
		public readonly int FootprintOutlineContrastWidth = 4;

		public readonly string FootprintImage = "overlay";

		[SequenceReference(nameof(FootprintImage), prefix: true)]
		public readonly string ValidFootprintSequence = "target-valid";

		[SequenceReference(nameof(FootprintImage))]
		public readonly string InvalidFootprintSequence = "target-invalid";

		[SequenceReference(nameof(FootprintImage))]
		public readonly string SourceFootprintSequence = "target-select";

		public readonly bool KillCargo = true;

		[CursorReference]
		[Desc("Cursor to display when selecting targets for the chronoshift.")]
		public readonly string SelectionCursor = "chrono-select";

		[CursorReference]
		[Desc("Cursor to display when targeting an area for the chronoshift.")]
		public readonly string TargetCursor = "chrono-target";

		[CursorReference]
		[Desc("Cursor to display when the targeted area is blocked.")]
		public readonly string TargetBlockedCursor = "move-blocked";

		public override object Create(ActorInitializer init) { return new ChronoshiftPower(init.Self, this); }
	}

	sealed class ChronoshiftPower : SupportPower
	{
		const uint SelectSource = 1;

		public override SupportPowerInstance CreateInstance(string key, SupportPowerManager manager)
		{
			return new ChronoshiftInstance(key, manager, (ChronoshiftPowerInfo)Info);
		}

		sealed class ChronoshiftInstance : SupportPowerInstance
		{
			public CPos? Source { get; private set; }

			public ChronoshiftInstance(string key, SupportPowerManager manager, ChronoshiftPowerInfo info)
				: base(key, info, manager) { }

			public override void Activate(Order order)
			{
				if (order.ExtraData != SelectSource)
				{
					base.Activate(order);
					return;
				}

				if (Info is ChronoshiftPowerInfo { SourcePower: null } && Ready &&
					Instances.Any(p => !p.IsTraitPaused && !p.IsTraitDisabled) &&
					order.Target.Type == TargetType.Terrain)
				{
					var cell = Manager.Self.World.Map.CellContaining(order.Target.CenterPosition);
					if (Manager.Self.World.Map.Contains(cell) && Manager.Self.Owner.Shroud.IsExplored(cell))
						Source = cell;
				}
			}
		}

		readonly char[] footprint;
		readonly CVec dimensions;

		public ChronoshiftPower(Actor self, ChronoshiftPowerInfo info)
			: base(self, info)
		{
			footprint = info.Footprint.Where(c => !char.IsWhiteSpace(c)).ToArray();
			dimensions = info.Dimensions;
		}

		public override void SelectTarget(Actor self, string order, SupportPowerManager manager)
		{
			var info = (ChronoshiftPowerInfo)Info;
			if (info.SourcePower == null)
				self.World.OrderGenerator = new SelectChronoshiftTarget(Self.World, order, manager, this);
			else if (FindSourcePower(manager, info.SourcePower)?.Source is { } source)
				self.World.OrderGenerator = new SelectDestination(Self.World, order, manager, this, source);
			else
				base.SelectTarget(self, order, manager);
		}

		static ChronoshiftInstance FindSourcePower(SupportPowerManager manager, string orderName)
		{
			return manager.Powers.Values.OfType<ChronoshiftInstance>()
				.Where(power => power.Source.HasValue && power.Info?.OrderName == orderName)
				.OrderBy(power => power.Key, System.StringComparer.Ordinal)
				.FirstOrDefault();
		}

		public override void Activate(Actor self, Order order, SupportPowerManager manager)
		{
			base.Activate(self, order, manager);
			PlayLaunchSounds();

			var info = (ChronoshiftPowerInfo)Info;
			var source = order.ExtraLocation;
			if (info.SourcePower != null)
			{
				var sourcePower = FindSourcePower(manager, info.SourcePower);
				if (sourcePower?.Source is not { } selectedSource)
					return;

				source = selectedSource;
				sourcePower.ResetTimer();
			}

			var targetDelta = self.World.Map.CellContaining(order.Target.CenterPosition) - source;
			foreach (var target in UnitsInRange(source))
			{
				var cs = target.TraitsImplementing<Chronoshiftable>()
					.FirstEnabledConditionalTraitOrDefault();

				if (cs == null)
					continue;

				var targetCell = target.Location + targetDelta;

				if (self.Owner.Shroud.IsExplored(targetCell) && cs.CanChronoshiftTo(target, targetCell))
					cs.Teleport(target, targetCell, info.Duration, info.KillCargo, self);
			}
		}

		public IEnumerable<Actor> UnitsInRange(CPos xy)
		{
			var tiles = CellsMatching(xy, footprint, dimensions);
			var units = new HashSet<Actor>();
			foreach (var t in tiles)
				units.UnionWith(Self.World.ActorMap.GetActorsAt(t));

			return units.Where(a => a.TraitsImplementing<Chronoshiftable>().Any(cs => !cs.IsTraitDisabled));
		}

		public bool SimilarTerrain(CPos xy, CPos sourceLocation)
		{
			if (!Self.Owner.Shroud.IsExplored(xy))
				return false;

			var sourceTiles = CellsMatching(xy, footprint, dimensions);
			var destTiles = CellsMatching(sourceLocation, footprint, dimensions);

			if (!sourceTiles.Any() || !destTiles.Any())
				return false;

			using (var se = sourceTiles.GetEnumerator())
			using (var de = destTiles.GetEnumerator())
				while (se.MoveNext() && de.MoveNext())
				{
					var a = se.Current;
					var b = de.Current;

					if (!Self.Owner.Shroud.IsExplored(a) || !Self.Owner.Shroud.IsExplored(b))
						return false;

					if (Self.World.Map.GetTerrainIndex(a) != Self.World.Map.GetTerrainIndex(b))
						return false;
				}

			return true;
		}

		static Animation CreateTargetAnimation(World world, ChronoshiftPowerInfo info)
		{
			if (string.IsNullOrEmpty(info.TargetAnimationImage))
				return null;
			var animation = new Animation(world, info.TargetAnimationImage);
			animation.PlayRepeating(info.TargetAnimationSequence);
			return animation;
		}

		static IEnumerable<IRenderable> RenderCellOutlines(
			WorldRenderer wr, IEnumerable<CPos> cells, Color color, ChronoshiftPowerInfo info)
		{
			var map = wr.World.Map;
			foreach (var cell in cells)
			{
				if (!map.Contains(cell))
					continue;

				var ramp = map.Grid.Ramps[map.Ramp[cell]];
				var pos = map.CenterOfCell(cell) - new WVec(0, 0, ramp.CenterHeightOffset);
				var vertices = ramp.Corners.Select(corner => pos + corner).ToArray();
				if (info.FootprintOutlineContrastWidth > 0)
					yield return new PolygonAnnotationRenderable(
						vertices, pos, info.FootprintOutlineContrastWidth, info.FootprintOutlineContrastColor);

				if (info.FootprintOutlineWidth > 0)
					yield return new PolygonAnnotationRenderable(vertices, pos, info.FootprintOutlineWidth, color);
			}
		}

		sealed class SelectChronoshiftTarget : OrderGenerator
		{
			readonly ChronoshiftPower power;
			readonly char[] footprint;
			readonly CVec dimensions;
			readonly Sprite tile;
			readonly Animation targetAnimation;
			readonly float alpha;
			readonly SupportPowerManager manager;
			readonly string order;

			public SelectChronoshiftTarget(World world, string order, SupportPowerManager manager, ChronoshiftPower power)
			{
				// Clear selection if using Left-Click Orders
				if (Game.Settings.Game.UseClassicMouseStyle)
					manager.Self.World.Selection.Clear();

				this.manager = manager;
				this.order = order;
				this.power = power;

				var info = (ChronoshiftPowerInfo)power.Info;
				targetAnimation = CreateTargetAnimation(world, info);
				footprint = info.Footprint.Where(c => !char.IsWhiteSpace(c)).ToArray();
				dimensions = info.Dimensions;
				if (targetAnimation == null && !info.UseFootprintOutline)
				{
					var s = world.Map.Sequences.GetSequence(info.FootprintImage, info.SourceFootprintSequence);
					tile = s.GetSprite(0);
					alpha = s.GetAlpha(0);
				}
			}

			protected override IEnumerable<Order> OrderInner(World world, CPos cell, int2 worldPixel, MouseInput mi)
			{
				world.CancelInputMode();
				if (mi.Button != MouseButton.Left || !world.Map.Contains(cell) || !manager.Self.Owner.Shroud.IsExplored(cell))
					yield break;

				world.OrderGenerator = new SelectDestination(world, order, manager, power, cell);
				yield return new Order(order, manager.Self, Target.FromCell(world, cell), false)
				{
					ExtraData = SelectSource,
					SuppressVisualFeedback = true,
				};
			}

			protected override void Tick(World world)
			{
				targetAnimation?.Tick();
				// Cancel the OG if we can't use the power
				if (!manager.Powers.TryGetValue(order, out var p) || !p.Active || !p.Ready)
					world.CancelInputMode();
			}

			protected override IEnumerable<IRenderable> RenderAboveShroud(WorldRenderer wr, World world) { yield break; }

			protected override IEnumerable<IRenderable> RenderAnnotations(WorldRenderer wr, World world)
			{
				var xy = wr.Viewport.ViewToWorld(Viewport.LastMousePos);
				var targetUnits = power.UnitsInRange(xy).Where(a => !world.FogObscures(a));

				foreach (var unit in targetUnits)
				{
					if (unit.CanBeViewedByPlayer(manager.Self.Owner))
					{
						var decorations = unit.TraitsImplementing<ISelectionDecorations>().FirstEnabledTraitOrDefault();
						if (decorations != null)
							foreach (var d in decorations.RenderSelectionAnnotations(unit, wr, Color.Red))
								yield return d;
					}
				}
			}

			protected override IEnumerable<IRenderable> Render(WorldRenderer wr, World world)
			{
				var xy = wr.Viewport.ViewToWorld(Viewport.LastMousePos);
				var tiles = power.CellsMatching(xy, footprint, dimensions).ToArray();
				var info = (ChronoshiftPowerInfo)power.Info;
				if (targetAnimation != null)
				{
					foreach (var r in targetAnimation.Render(world.Map.CenterOfCell(xy), WVec.Zero, 2047,
						wr.Palette(info.TargetOverlayPalette)))
						yield return r;
					yield break;
				}
				if (info.UseFootprintOutline)
				{
					foreach (var r in RenderCellOutlines(wr, tiles, info.SourceFootprintColor, info))
						yield return r;

					yield break;
				}

				var palette = wr.Palette(info.TargetOverlayPalette);
				foreach (var t in tiles)
					yield return new SpriteRenderable(
						tile, wr.World.Map.CenterOfCell(t), WVec.Zero, -511, palette, 1f, alpha, float3.Ones, TintModifiers.IgnoreWorldTint, true);
			}

			protected override string GetCursor(World world, CPos cell, int2 worldPixel, MouseInput mi)
			{
				return ((ChronoshiftPowerInfo)power.Info).SelectionCursor;
			}
		}

		sealed class SelectDestination : OrderGenerator
		{
			readonly ChronoshiftPower power;
			readonly CPos sourceLocation;
			readonly char[] footprint;
			readonly CVec dimensions;
			readonly Sprite validTile, invalidTile, sourceTile;
			readonly Animation targetAnimation;
			readonly float validAlpha, invalidAlpha, sourceAlpha;
			readonly SupportPowerManager manager;
			readonly string order;

			public SelectDestination(World world, string order, SupportPowerManager manager, ChronoshiftPower power, CPos sourceLocation)
			{
				this.manager = manager;
				this.order = order;
				this.power = power;
				this.sourceLocation = sourceLocation;

				var info = (ChronoshiftPowerInfo)power.Info;
				targetAnimation = CreateTargetAnimation(world, info);
				footprint = info.Footprint.Where(c => !char.IsWhiteSpace(c)).ToArray();
				dimensions = info.Dimensions;

				if (targetAnimation == null && !info.UseFootprintOutline)
				{
					var sequences = world.Map.Sequences;
					var tilesetValid = info.ValidFootprintSequence + "-" + world.Map.Tileset.ToLowerInvariant();
					if (sequences.HasSequence(info.FootprintImage, tilesetValid))
					{
						var validSequence = sequences.GetSequence(info.FootprintImage, tilesetValid);
						validTile = validSequence.GetSprite(0);
						validAlpha = validSequence.GetAlpha(0);
					}
					else
					{
						var validSequence = sequences.GetSequence(info.FootprintImage, info.ValidFootprintSequence);
						validTile = validSequence.GetSprite(0);
						validAlpha = validSequence.GetAlpha(0);
					}

					var invalidSequence = sequences.GetSequence(info.FootprintImage, info.InvalidFootprintSequence);
					invalidTile = invalidSequence.GetSprite(0);
					invalidAlpha = invalidSequence.GetAlpha(0);

					var sourceSequence = sequences.GetSequence(info.FootprintImage, info.SourceFootprintSequence);
					sourceTile = sourceSequence.GetSprite(0);
					sourceAlpha = sourceSequence.GetAlpha(0);
				}
			}

			protected override IEnumerable<Order> OrderInner(World world, CPos cell, int2 worldPixel, MouseInput mi)
			{
				if (mi.Button == MouseButton.Right)
				{
					world.CancelInputMode();
					yield break;
				}

				var ret = OrderInner(cell).FirstOrDefault();
				if (ret == null)
					yield break;

				world.CancelInputMode();
				yield return ret;
			}

			IEnumerable<Order> OrderInner(CPos xy)
			{
				// Cannot chronoshift into unexplored location
				if (IsValidTarget(xy))
					yield return new Order(order, manager.Self, Target.FromCell(manager.Self.World, xy), false)
					{
						ExtraLocation = sourceLocation,
							SuppressVisualFeedback = true
						};
			}

			protected override void Tick(World world)
			{
				targetAnimation?.Tick();
				// Cancel the OG if we can't use the power
				if (!manager.Powers.TryGetValue(order, out var p) || !p.Active || !p.Ready)
					world.CancelInputMode();
			}

			protected override IEnumerable<IRenderable> RenderAboveShroud(WorldRenderer wr, World world)
			{
				var xy = wr.Viewport.ViewToWorld(Viewport.LastMousePos);
				var info = (ChronoshiftPowerInfo)power.Info;
				if (targetAnimation != null)
				{
					if (manager.Self.Owner.Shroud.IsExplored(xy))
						foreach (var r in targetAnimation.Render(world.Map.CenterOfCell(xy), WVec.Zero, 2047,
							wr.Palette(info.TargetOverlayPalette)))
							yield return r;
					yield break;
				}

				// Destination tiles
				var delta = xy - sourceLocation;
				var destinationTiles = power.CellsMatching(sourceLocation, footprint, dimensions)
					.Select(t => t + delta).ToArray();
				if (info.UseFootprintOutline)
				{
					foreach (var t in destinationTiles)
					{
						var color = manager.Self.Owner.Shroud.IsExplored(t) ?
							info.ValidFootprintColor : info.InvalidFootprintColor;
						foreach (var r in RenderCellOutlines(wr, new[] { t }, color, info))
							yield return r;
					}
				}
				else
				{
					var palette = wr.Palette(info.TargetOverlayPalette);
					foreach (var t in destinationTiles)
					{
						var isValid = manager.Self.Owner.Shroud.IsExplored(t);
						var overlayTile = isValid ? validTile : invalidTile;
						var alpha = isValid ? validAlpha : invalidAlpha;
						yield return new SpriteRenderable(
							overlayTile, wr.World.Map.CenterOfCell(t), WVec.Zero, -511, palette, 1f, alpha,
							float3.Ones, TintModifiers.IgnoreWorldTint, true);
					}
				}

				// Unit previews
				foreach (var unit in power.UnitsInRange(sourceLocation))
				{
					if (unit.CanBeViewedByPlayer(manager.Self.Owner))
					{
						var targetCell = unit.Location + (xy - sourceLocation);
						var canEnter = manager.Self.Owner.Shroud.IsExplored(targetCell) &&
							unit.Trait<Chronoshiftable>().CanChronoshiftTo(unit, targetCell);
						if (info.UseFootprintOutline)
						{
							var color = canEnter ? info.ValidFootprintColor : info.InvalidFootprintColor;
							foreach (var r in RenderCellOutlines(wr, new[] { targetCell }, color, info))
								yield return r;
						}
						else
						{
							var palette = wr.Palette(info.TargetOverlayPalette);
							var overlayTile = canEnter ? validTile : invalidTile;
							var alpha = canEnter ? validAlpha : invalidAlpha;
							yield return new SpriteRenderable(
								overlayTile, wr.World.Map.CenterOfCell(targetCell), WVec.Zero, -511, palette, 1f, alpha,
								float3.Ones, TintModifiers.IgnoreWorldTint, true);
						}
					}

					var offset = world.Map.CenterOfCell(xy) - world.Map.CenterOfCell(sourceLocation);
					if (unit.CanBeViewedByPlayer(manager.Self.Owner))
						foreach (var r in unit.Render(wr))
							yield return r.OffsetBy(offset);
				}
			}

			protected override IEnumerable<IRenderable> RenderAnnotations(WorldRenderer wr, World world)
			{
				foreach (var unit in power.UnitsInRange(sourceLocation))
				{
					if (unit.CanBeViewedByPlayer(manager.Self.Owner))
					{
						var decorations = unit.TraitsImplementing<ISelectionDecorations>().FirstEnabledTraitOrDefault();
						if (decorations != null)
							foreach (var d in decorations.RenderSelectionAnnotations(unit, wr, Color.Red))
								yield return d;
					}
				}
			}

			protected override IEnumerable<IRenderable> Render(WorldRenderer wr, World world)
			{
				var info = (ChronoshiftPowerInfo)power.Info;
				var sourceTiles = power.CellsMatching(sourceLocation, footprint, dimensions).ToArray();
				if (targetAnimation != null)
				{
					foreach (var r in targetAnimation.Render(world.Map.CenterOfCell(sourceLocation), WVec.Zero, 2047,
						wr.Palette(info.TargetOverlayPalette)))
						yield return r;
					yield break;
				}
				if (info.UseFootprintOutline)
				{
					foreach (var r in RenderCellOutlines(wr, sourceTiles, info.SourceFootprintColor, info))
						yield return r;

					yield break;
				}

				var palette = wr.Palette(info.TargetOverlayPalette);

				// Source tiles
				foreach (var t in sourceTiles)
					yield return new SpriteRenderable(
						sourceTile, wr.World.Map.CenterOfCell(t), WVec.Zero, -511, palette, 1f, sourceAlpha, float3.Ones, TintModifiers.IgnoreWorldTint, true);
			}

			bool IsValidTarget(CPos xy)
			{
				var canTeleport = false;
				var anyUnitsInRange = false;
				foreach (var unit in power.UnitsInRange(sourceLocation))
				{
					anyUnitsInRange = true;
					var targetCell = unit.Location + (xy - sourceLocation);
					if (manager.Self.Owner.Shroud.IsExplored(targetCell) && unit.Trait<Chronoshiftable>().CanChronoshiftTo(unit, targetCell))
					{
						canTeleport = true;
						break;
					}
				}

				// Don't teleport if there are no units in range (either all moved out of range, or none yet moved into range)
				if (!anyUnitsInRange)
					return false;

				if (!canTeleport)
				{
					// Check the terrain types. This will allow chronoshifts to occur on empty terrain to terrain of
					// a similar type. This also keeps the cursor from changing in non-visible property, alerting the
					// chronoshifter of enemy unit presence
					canTeleport = power.SimilarTerrain(sourceLocation, xy);
				}

				return canTeleport;
			}

			protected override string GetCursor(World world, CPos cell, int2 worldPixel, MouseInput mi)
			{
				var powerInfo = (ChronoshiftPowerInfo)power.Info;
				return IsValidTarget(cell) ? powerInfo.TargetCursor : powerInfo.TargetBlockedCursor;
			}
		}
	}
}

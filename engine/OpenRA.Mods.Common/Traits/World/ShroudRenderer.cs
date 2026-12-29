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
using System.IO;
using System.Linq;
using OpenRA.Graphics;
using OpenRA.Primitives;
using OpenRA.Traits;

namespace OpenRA.Mods.Common.Traits
{
	[TraitLocation(SystemActors.World | SystemActors.EditorWorld)]
	public class ShroudRendererInfo : TraitInfo
	{
		public readonly string Sequence = "shroud";
		[SequenceReference(nameof(Sequence))]
		public readonly string[] ShroudVariants = { "shroud" };

		[SequenceReference(nameof(Sequence))]
		public readonly string[] FogVariants = { "fog" };

		[PaletteReference]
		public readonly string ShroudPalette = "shroud";

		[PaletteReference]
		public readonly string FogPalette = "fog";

		[Desc("Bitfield of shroud directions for each frame. Lower four bits are",
			"corners clockwise from TL; upper four are edges clockwise from top")]
		public readonly int[] Index = { 12, 9, 8, 3, 1, 6, 4, 2, 13, 11, 7, 14 };

		[Desc("Use the upper four bits when calculating frame")]
		public readonly bool UseExtendedIndex = false;

		[SequenceReference(nameof(Sequence))]
		[Desc("Override for source art that doesn't define a fully shrouded tile")]
		public readonly string OverrideFullShroud = null;

		public readonly int OverrideShroudIndex = 15;

		[SequenceReference(nameof(Sequence))]
		[Desc("Override for source art that doesn't define a fully fogged tile")]
		public readonly string OverrideFullFog = null;

		public readonly int OverrideFogIndex = 15;

		public readonly BlendMode ShroudBlend = BlendMode.Alpha;
		public override object Create(ActorInitializer init) { return new ShroudRenderer(init.World, this); }
	}

	public sealed class ShroudRenderer : IRenderShroud, IWorldLoaded, INotifyActorDisposing, IGameSaveSnapshotPresentation, IGameSaveSnapshotHostResource
	{
		[Flags]
		enum Edges : byte
		{
			None = 0,
			TopLeft = 0x01,
			TopRight = 0x02,
			BottomRight = 0x04,
			BottomLeft = 0x08,
			AllCorners = TopLeft | TopRight | BottomRight | BottomLeft,
			TopSide = 0x10,
			RightSide = 0x20,
			BottomSide = 0x40,
			LeftSide = 0x80,
			AllSides = TopSide | RightSide | BottomSide | LeftSide,
			Top = TopSide | TopLeft | TopRight,
			Right = RightSide | TopRight | BottomRight,
			Bottom = BottomSide | BottomRight | BottomLeft,
			Left = LeftSide | TopLeft | BottomLeft,
			All = Top | Right | Bottom | Left
		}

		// Index into neighbors array.
		enum Neighbor
		{
			Top = 0,
			Right,
			Bottom,
			Left,
			TopLeft,
			TopRight,
			BottomRight,
			BottomLeft
		}

		readonly struct TileInfo
		{
			public readonly float3 ScreenPosition;
			public readonly byte Variant;

			public TileInfo(in float3 screenPosition, byte variant)
			{
				ScreenPosition = screenPosition;
				Variant = variant;
			}
		}

		readonly ShroudRendererInfo info;
		readonly World world;
		readonly Map map;
		readonly (Edges, Edges) notVisibleEdgesPair;
		readonly byte variantStride;
		readonly byte[] edgesToSpriteIndexOffset;

		// PERF: Allocate once.
		readonly Shroud.CellVisibility[] neighbors = new Shroud.CellVisibility[8];

		readonly CellLayer<TileInfo> tileInfos;
		readonly CellLayer<bool> cellsDirty;
		bool anyCellDirty;
		readonly (Sprite Sprite, float Scale, float Alpha)[] fogSprites, shroudSprites;

		Shroud shroud;
		Func<PPos, Shroud.CellVisibility> cellVisibility;
		TerrainSpriteLayer shroudLayer, fogLayer;
		PaletteReference shroudPaletteReference, fogPaletteReference;
		bool disposed;

		public ShroudRenderer(World world, ShroudRendererInfo info)
		{
			if (info.ShroudVariants.Length != info.FogVariants.Length)
				throw new ArgumentException("ShroudRenderer must define the same number of shroud and fog variants!", nameof(info));

			if ((info.OverrideFullFog == null) ^ (info.OverrideFullShroud == null))
				throw new ArgumentException("ShroudRenderer cannot define overrides for only one of shroud or fog!", nameof(info));

			if (info.ShroudVariants.Length > byte.MaxValue)
				throw new ArgumentException("ShroudRenderer cannot define this many shroud and fog variants.", nameof(info));

			if (info.Index.Length >= byte.MaxValue)
				throw new ArgumentException("ShroudRenderer cannot define this many indexes for shroud directions.", nameof(info));

			this.info = info;
			this.world = world;
			map = world.Map;

			tileInfos = new CellLayer<TileInfo>(map);

			cellsDirty = new CellLayer<bool>(map);
			anyCellDirty = true;

			// Load sprite variants
			var variantCount = info.ShroudVariants.Length;
			variantStride = (byte)(info.Index.Length + (info.OverrideFullShroud != null ? 1 : 0));
			shroudSprites = new (Sprite, float, float)[variantCount * variantStride];
			fogSprites = new (Sprite, float, float)[variantCount * variantStride];

			var sequences = map.Sequences;
			for (var j = 0; j < variantCount; j++)
			{
				var shroudSequence = sequences.GetSequence(info.Sequence, info.ShroudVariants[j]);
				var fogSequence = sequences.GetSequence(info.Sequence, info.FogVariants[j]);
				for (var i = 0; i < info.Index.Length; i++)
				{
					shroudSprites[j * variantStride + i] = (shroudSequence.GetSprite(i), shroudSequence.Scale, shroudSequence.GetAlpha(i));
					fogSprites[j * variantStride + i] = (fogSequence.GetSprite(i), fogSequence.Scale, fogSequence.GetAlpha(i));
				}

				if (info.OverrideFullShroud != null)
				{
					var i = (j + 1) * variantStride - 1;
					shroudSequence = sequences.GetSequence(info.Sequence, info.OverrideFullShroud);
					fogSequence = sequences.GetSequence(info.Sequence, info.OverrideFullFog);
					shroudSprites[i] = (shroudSequence.GetSprite(0), shroudSequence.Scale, shroudSequence.GetAlpha(0));
					fogSprites[i] = (fogSequence.GetSprite(0), fogSequence.Scale, fogSequence.GetAlpha(0));
				}
			}

			int spriteCount;
			if (info.UseExtendedIndex)
			{
				notVisibleEdgesPair = (Edges.AllSides, Edges.AllSides);
				spriteCount = (int)Edges.All;
			}
			else
			{
				notVisibleEdgesPair = (Edges.AllCorners, Edges.AllCorners);
				spriteCount = (int)Edges.AllCorners;
			}

			// Mapping of shrouded directions -> sprite index
			edgesToSpriteIndexOffset = new byte[spriteCount + 1];
			for (var i = 0; i < info.Index.Length; i++)
				edgesToSpriteIndexOffset[info.Index[i]] = (byte)i;

			if (info.OverrideFullShroud != null)
				edgesToSpriteIndexOffset[info.OverrideShroudIndex] = (byte)(variantStride - 1);

			world.RenderPlayerChanged += WorldOnRenderPlayerChanged;
		}

		void IWorldLoaded.WorldLoaded(World w, WorldRenderer wr)
		{
			// Initialize tile cache
			// This includes the region outside the visible area to cover any sprites peeking outside the map
			foreach (var uv in w.Map.AllCells.MapCoords)
			{
				var pos = w.Map.CenterOfCell(uv.ToCPos(map));
				var screen = wr.Screen3DPosition(pos - new WVec(0, 0, pos.Z));
				var variant = (byte)Game.CosmeticRandom.Next(info.ShroudVariants.Length);
				tileInfos[uv] = new TileInfo(screen, variant);
			}

			InitializeRenderLayers(w, wr);
			WorldOnRenderPlayerChanged(world.RenderPlayer);
		}

		GameSaveSnapshotPresentationStage IGameSaveSnapshotPresentation.SnapshotPresentationStage => GameSaveSnapshotPresentationStage.RenderLayers;
		void IGameSaveSnapshotPresentation.RestoreSnapshotPresentation(World world, WorldRenderer renderer)
		{
			disposed = false;
			foreach (var uv in map.AllCells.MapCoords)
			{
				var pos = map.CenterOfCell(uv.ToCPos(map));
				var screen = renderer.Screen3DPosition(pos - new WVec(0, 0, pos.Z));
				tileInfos[uv] = new TileInfo(screen, tileInfos[uv].Variant);
			}

			InitializeRenderLayers(world, renderer);
			world.RenderPlayerChanged -= WorldOnRenderPlayerChanged;
			world.RenderPlayerChanged += WorldOnRenderPlayerChanged;
			WorldOnRenderPlayerChanged(world.RenderPlayer);
		}

		void InitializeRenderLayers(World w, WorldRenderer wr)
		{
			var shroudBlend = shroudSprites[0].Sprite.BlendMode;
			if (shroudSprites.Any(s => s.Sprite.BlendMode != shroudBlend))
				throw new InvalidDataException("Shroud sprites must all use the same blend mode.");

			var fogBlend = fogSprites[0].Sprite.BlendMode;
			if (fogSprites.Any(s => s.Sprite.BlendMode != fogBlend))
				throw new InvalidDataException("Fog sprites must all use the same blend mode.");

			var emptySprite = new Sprite(shroudSprites[0].Sprite.Sheet, Rectangle.Empty, TextureChannel.Alpha);
			shroudPaletteReference = wr.Palette(info.ShroudPalette);
			fogPaletteReference = wr.Palette(info.FogPalette);
			shroudLayer = new TerrainSpriteLayer(w, wr, emptySprite, shroudBlend, false);
			fogLayer = new TerrainSpriteLayer(w, wr, emptySprite, fogBlend, false);
		}

		// Missing cells do not form an unexplored strip inside the playable map.
		// Actual in-map fog/shroud remains unchanged.
		public static Shroud.CellVisibility ResolveMapEdgeNeighbor(bool insideMap,
			Shroud.CellVisibility neighbor, Shroud.CellVisibility current) => insideMap ? neighbor : current;

		// Outside sprites overlap the first playable row/column. Extend the edge's
		// visual sample outwards instead of painting opaque full-shroud over it.
		// This never changes Shroud.GetVisibility or playable map bounds.
		public static PPos MapEdgeRenderSample(Rectangle bounds, PPos cell, bool gameplay) => gameplay
			? new PPos(cell.U.Clamp(bounds.Left, bounds.Right - 1), cell.V.Clamp(bounds.Top, bounds.Bottom - 1)) : cell;

		Shroud.CellVisibility RenderVisibility(PPos cell) =>
			cellVisibility(MapEdgeRenderSample(map.Bounds, cell, world.Type == WorldType.Regular));

		Shroud.CellVisibility EdgeNeighborVisibility(PPos neighbor, PPos current) =>
			ResolveMapEdgeNeighbor(map.Contains(neighbor), RenderVisibility(neighbor), RenderVisibility(current));

		Shroud.CellVisibility[] GetNeighborsVisbility(PPos puv)
		{
			var cell = ((MPos)puv).ToCPos(map);
			neighbors[(int)Neighbor.Top] = EdgeNeighborVisibility((PPos)(cell + new CVec(0, -1)).ToMPos(map), puv);
			neighbors[(int)Neighbor.Right] = EdgeNeighborVisibility((PPos)(cell + new CVec(1, 0)).ToMPos(map), puv);
			neighbors[(int)Neighbor.Bottom] = EdgeNeighborVisibility((PPos)(cell + new CVec(0, 1)).ToMPos(map), puv);
			neighbors[(int)Neighbor.Left] = EdgeNeighborVisibility((PPos)(cell + new CVec(-1, 0)).ToMPos(map), puv);

			neighbors[(int)Neighbor.TopLeft] = EdgeNeighborVisibility((PPos)(cell + new CVec(-1, -1)).ToMPos(map), puv);
			neighbors[(int)Neighbor.TopRight] = EdgeNeighborVisibility((PPos)(cell + new CVec(1, -1)).ToMPos(map), puv);
			neighbors[(int)Neighbor.BottomRight] = EdgeNeighborVisibility((PPos)(cell + new CVec(1, 1)).ToMPos(map), puv);
			neighbors[(int)Neighbor.BottomLeft] = EdgeNeighborVisibility((PPos)(cell + new CVec(-1, 1)).ToMPos(map), puv);

			return neighbors;
		}

		Edges GetEdges(Shroud.CellVisibility[] neighbors, Shroud.CellVisibility visibleMask)
		{
			// If a side is shrouded then we also count the corners.
			var edges = Edges.None;
			if ((neighbors[(int)Neighbor.Top] & visibleMask) == 0) edges |= Edges.Top;
			if ((neighbors[(int)Neighbor.Right] & visibleMask) == 0) edges |= Edges.Right;
			if ((neighbors[(int)Neighbor.Bottom] & visibleMask) == 0) edges |= Edges.Bottom;
			if ((neighbors[(int)Neighbor.Left] & visibleMask) == 0) edges |= Edges.Left;

			var ucorner = edges & Edges.AllCorners;
			if ((neighbors[(int)Neighbor.TopLeft] & visibleMask) == 0) edges |= Edges.TopLeft;
			if ((neighbors[(int)Neighbor.TopRight] & visibleMask) == 0) edges |= Edges.TopRight;
			if ((neighbors[(int)Neighbor.BottomRight] & visibleMask) == 0) edges |= Edges.BottomRight;
			if ((neighbors[(int)Neighbor.BottomLeft] & visibleMask) == 0) edges |= Edges.BottomLeft;

			// RA provides a set of frames for tiles with shrouded
			// corners but unshrouded edges. We want to detect this
			// situation without breaking the edge -> corner enabling
			// in other combinations. The XOR turns off the corner
			// bits that are enabled twice, which gives the sprite offset
			// we want here.
			return info.UseExtendedIndex ? edges ^ ucorner : edges & Edges.AllCorners;
		}

		(Edges EdgesShroud, Edges EdgesFog) GetEdges(PPos puv)
		{
			var cv = RenderVisibility(puv);

			// If a cell is covered by shroud, then all neighbors are covered by shroud and fog.
			if (!cv.HasFlag(Shroud.CellVisibility.Explored))
				return notVisibleEdgesPair;

			var ncv = GetNeighborsVisbility(puv);

			// If a cell is covered by fog, then all neighbors are as well.
			var edgesFog = cv.HasFlag(Shroud.CellVisibility.Visible) ? GetEdges(ncv, Shroud.CellVisibility.Visible) : notVisibleEdgesPair.Item2;

			var edgesShroud = GetEdges(ncv, Shroud.CellVisibility.Explored);
			return (edgesShroud, edgesFog);
		}

		Rectangle lastMapBounds;

		void WorldOnRenderPlayerChanged(Player player)
		{
			lastMapBounds = map.Bounds;
			if (shroud != null)
				shroud.OnShroudChanged -= UpdateShroudCell;

			shroud = player?.Shroud;
			if (shroud != null)
			{
				cellVisibility = shroud.GetVisibility;
				shroud.OnShroudChanged -= UpdateShroudCell;
				shroud.OnShroudChanged += UpdateShroudCell;
			}
			else if (world.Type == WorldType.Editor)
				cellVisibility = puv => map.Contains(puv) ? Shroud.CellVisibility.Visible | Shroud.CellVisibility.Explored : Shroud.CellVisibility.Explored;
			else
				cellVisibility = puv => map.Contains(puv) ? Shroud.CellVisibility.Visible | Shroud.CellVisibility.Explored : Shroud.CellVisibility.Hidden;

			// Dirty the full projected space so the cells outside
			// the map bounds can be initialized as fully shrouded.
			cellsDirty.Clear(true);
			anyCellDirty = true;
			var tl = new PPos(0, 0);
			var br = new PPos(map.MapSize.X - 1, map.MapSize.Y - 1);
			UpdateShroud(new ProjectedCellRegion(map, tl, br));
		}

		void UpdateShroud(IEnumerable<PPos> region)
		{
			if (!anyCellDirty)
				return;

			foreach (var puv in region)
			{
				var uv = (MPos)puv;
				if (!cellsDirty[uv] || !tileInfos.Contains(uv))
					continue;

				cellsDirty[uv] = false;

				var tileInfo = tileInfos[uv];
				var (edgesShroud, edgesFog) = GetEdges(puv);
				var shroudSprite = GetSprite(shroudSprites, edgesShroud, tileInfo.Variant);
				var shroudPos = tileInfo.ScreenPosition;
				if (shroudSprite.Sprite != null)
					shroudPos += shroudSprite.Sprite.Offset - 0.5f * shroudSprite.Sprite.Size;

				var fogSprite = GetSprite(fogSprites, edgesFog, tileInfo.Variant);
				var fogPos = tileInfo.ScreenPosition;
				if (fogSprite.Sprite != null)
					fogPos += fogSprite.Sprite.Offset - 0.5f * fogSprite.Sprite.Size;

				shroudLayer.Update(uv, shroudSprite.Sprite, shroudPaletteReference, shroudPos, shroudSprite.Scale, shroudSprite.Alpha, true);
				fogLayer.Update(uv, fogSprite.Sprite, fogPaletteReference, fogPos, fogSprite.Scale, fogSprite.Alpha, true);
			}

			anyCellDirty = false;
		}

		void IRenderShroud.RenderShroud(WorldRenderer wr)
		{
			if (lastMapBounds != map.Bounds)
				WorldOnRenderPlayerChanged(wr.World.RenderPlayer);
			UpdateShroud(world.Type == WorldType.Regular
				? new ProjectedCellRegion(map, new PPos(0, 0), new PPos(map.MapSize.X - 1, map.MapSize.Y - 1))
				: map.ProjectedCells);
			if (Game.Settings.Graphics.ShowFogOverlay)
				fogLayer.Draw(wr.Viewport);

			shroudLayer.Draw(wr.Viewport);
		}

		void UpdateShroudCell(PPos puv)
		{
			var uv = (MPos)puv;
			cellsDirty[uv] = true;
			anyCellDirty = true;
			if (world.Type == WorldType.Regular && map.Contains(puv) &&
				(puv.U == map.Bounds.Left || puv.U == map.Bounds.Right - 1 || puv.V == map.Bounds.Top || puv.V == map.Bounds.Bottom - 1))
			{
				// Outside sprites cache the clamped edge sample too. Invalidate its
				// entire extension, including corners, when that sample changes.
				var u0 = puv.U == map.Bounds.Left ? 0 : puv.U;
				var u1 = puv.U == map.Bounds.Right - 1 ? map.MapSize.X - 1 : puv.U;
				var v0 = puv.V == map.Bounds.Top ? 0 : puv.V;
				var v1 = puv.V == map.Bounds.Bottom - 1 ? map.MapSize.Y - 1 : puv.V;
				for (var v = v0; v <= v1; v++)
					for (var u = u0; u <= u1; u++)
						cellsDirty[new MPos(u, v)] = true;
			}
			var cell = uv.ToCPos(map);
			foreach (var direction in CVec.Directions)
				if (map.Contains((PPos)(cell + direction).ToMPos(map)))
					cellsDirty[cell + direction] = true;
		}

		(Sprite Sprite, float Scale, float Alpha) GetSprite((Sprite, float, float)[] sprites, Edges edges, int variant)
		{
			if (edges == Edges.None)
				return (null, 1f, 1f);

			return sprites[variant * variantStride + edgesToSpriteIndexOffset[(byte)edges]];
		}

		void IGameSaveSnapshotHostResource.ValidateSnapshotHostResource(object restoredTrait)
		{
			if (disposed || shroudLayer != null || fogLayer != null ||
				restoredTrait is not ShroudRenderer restored || !ReferenceEquals(world, restored.world))
				throw new InvalidDataException("Shroud handoff requires a fresh renderer for the same snapshot world.");
		}

		void IGameSaveSnapshotHostResource.TransferSnapshotHostResource(object restoredTrait)
		{
			// The constructor subscribes before WorldLoaded creates render layers. A snapshot
			// replaces this fresh trait; it must not receive later visibility changes.
			DisposeResources();
		}

		void INotifyActorDisposing.Disposing(Actor self) { DisposeResources(); }

		void DisposeResources()
		{
			if (disposed)
				return;

			world.RenderPlayerChanged -= WorldOnRenderPlayerChanged;
			if (shroud != null)
				shroud.OnShroudChanged -= UpdateShroudCell;

			shroudLayer?.Dispose();
			fogLayer?.Dispose();
			disposed = true;
		}
	}
}

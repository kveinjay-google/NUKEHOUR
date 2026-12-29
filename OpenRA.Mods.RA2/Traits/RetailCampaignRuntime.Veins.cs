using System.Collections.Generic;
using System.Linq;
using OpenRA.Graphics;
using OpenRA.Mods.RA2.Content;
using OpenRA.Traits;
using OpenRA.Primitives;

namespace OpenRA.Mods.RA2.Traits
{
	public sealed partial class RetailCampaignRuntime
	{
		sealed class VeinSource
		{
			public readonly CPos Location;
			public readonly Actor TerrainActor;
			public readonly LegacyVeinFrontier Frontier;
			public readonly HashSet<CPos> MatureCells = new();
			public bool Retracting;

			public VeinSource(CPos location, Actor terrainActor, LegacyVeinFrontier frontier)
			{
				Location = location;
				TerrainActor = terrainActor;
				Frontier = frontier;
			}
		}

		readonly List<VeinSource> veinSources = new();
		int veinShrinkInterval;

		readonly HashSet<CPos> dirtyVeinSprites = new();
		readonly Dictionary<CPos, (int Kind, int Frame)> renderedVeinSprites = new();
		TerrainSpriteLayer veinRenderLayer;
		PaletteReference veinPalette;
		ISpriteSequence veinSprites;
		ISpriteSequence veinSourceSprites;

		void InitializeVeinRendering(WorldRenderer renderer)
		{
			if (!CreateVeinRenderLayer(renderer))
				return;

			foreach (var (cell, overlay) in mutableVeinOverlays)
				if (overlay.Kind is 1 or 2)
					dirtyVeinSprites.Add(cell);
		}

		void RestoreVeinRendering(WorldRenderer renderer)
		{
			if (!CreateVeinRenderLayer(renderer))
				return;

			foreach (var (cell, saved) in renderedVeinSprites)
				DrawVeinSprite(cell, saved.Kind, saved.Frame);
		}

		bool CreateVeinRenderLayer(WorldRenderer renderer)
		{
			if (renderer == null || Game.Renderer == null || mutableVeinOverlays == null ||
				(!mutableVeinOverlays.Values.Any(overlay => overlay.Kind is 1 or 2) && renderedVeinSprites.Count == 0))
				return false;

			var sequences = world.Map.Sequences;
			if (!sequences.HasImage("retail-veins"))
				return false;

			if (sequences.HasSequence("retail-veins", "veins"))
				veinSprites = sequences.GetSequence("retail-veins", "veins");
			if (sequences.HasSequence("retail-veins", "veinhole"))
				veinSourceSprites = sequences.GetSequence("retail-veins", "veinhole");

			var firstSprite = (veinSprites ?? veinSourceSprites)?.GetSprite(0);
			if (firstSprite == null)
				return false;

			var empty = new Sprite(firstSprite.Sheet, Rectangle.Empty, TextureChannel.Alpha);
			veinRenderLayer = new TerrainSpriteLayer(world, renderer, empty, firstSprite.BlendMode, true);
			veinPalette = renderer.Palette("terrain");
			return true;
		}

		void InvalidateVeinSprites(CPos cell)
		{
			if (veinRenderLayer == null)
				return;

			dirtyVeinSprites.Add(cell);
			foreach (var direction in LegacyMapOverlayCompatibility.VeinExpansionDirections)
				if (world.Map.Contains(cell + direction))
					dirtyVeinSprites.Add(cell + direction);
		}

		void UpdateVeinRendering()
		{
			dirtyVeinSprites.RemoveWhere(cell =>
			{
				if (world.FogObscures(cell))
					return false;

				var overlay = mutableVeinOverlays.GetValueOrDefault(cell);
				if (DrawVeinSprite(cell, overlay.Kind, overlay.Stage))
					renderedVeinSprites[cell] = (overlay.Kind, overlay.Stage);
				else
					renderedVeinSprites.Remove(cell);

				return true;
			});
		}

		bool DrawVeinSprite(CPos cell, int kind, int stage)
		{
			var sequence = kind switch { 1 => veinSprites, 2 => veinSourceSprites, _ => null };
			// Imported source records can refer to the unused half of the SHP.
			var frame = kind == 2 && sequence != null && stage >= sequence.Length ? 0 : stage;
			if (sequence != null && frame >= 0 && frame < sequence.Length)
			{
				veinRenderLayer.Update(cell, sequence, veinPalette, frame);
				return true;
			}

			veinRenderLayer.Clear(cell);
			return false;
		}

		void IRenderOverlay.Render(WorldRenderer renderer) => veinRenderLayer?.Draw(renderer.Viewport);

		void InitializeVeinGrowth()
		{
			var capacity = VeinRule("MaxVeinholeGrowth", 2000);
			var interval = VeinRule("VeinholeGrowthRate", 300);
			veinShrinkInterval = VeinRule("VeinholeShrinkRate", 100);
			var reserved = new HashSet<CPos>();
			foreach (var entry in mutableVeinOverlays.Where(entry => entry.Value.Kind == 2))
			{
				var terrainActor = world.CreateActor(true, "retail-vein-source", new TypeDictionary
				{
					new OwnerInit(world.WorldActor.Owner),
					new LocationInit(entry.Key),
				});
				var source = new VeinSource(entry.Key, terrainActor, new LegacyVeinFrontier(capacity, reserved, interval));
				veinSources.Add(source);
				var connected = new Stack<CPos>();
				for (var y = -2; y <= 2; y++)
					for (var x = -2; x <= 2; x++)
					{
						var cell = entry.Key + new CVec(x, y);
						if (!mutableVeinOverlays.TryGetValue(cell, out var overlay) || overlay.Kind != 1)
							continue;

						if (overlay.Stage is >= 0x30 and <= 0x33)
						{
							if (reserved.Add(cell))
							{
								source.MatureCells.Add(cell);
								connected.Push(cell);
							}
						}
						else
							source.Frontier.Seed(cell);
					}

				while (connected.TryPop(out var cell))
					for (var y = -1; y <= 1; y++)
						for (var x = -1; x <= 1; x++)
						{
							var neighbor = cell + new CVec(x, y);
							if (reserved.Contains(neighbor) ||
								!mutableVeinOverlays.TryGetValue(neighbor, out var overlay) || overlay.Kind != 1)
								continue;

							if ((overlay.Stage < 0x30 || overlay.Stage >= 0x35) && AllowsVeinAt(cell, neighbor))
								source.Frontier.Seed(neighbor);
							else if (reserved.Add(neighbor))
							{
								source.MatureCells.Add(neighbor);
								connected.Push(neighbor);
							}
						}
			}
		}

		int VeinRule(string key, int fallback)
		{
			var stock = retailRulesIni?.GetSection("General", true).GetValue(key, "") ?? "";
			var text = missionIni.GetSection("General", true).GetValue(key, stock).Split(';', 2)[0].Trim();
			return int.TryParse(text, out var value) ? value : fallback;
		}

		(int Land, int Slope, int Height)? ReadVeinTerrain(CPos cell)
		{
			var map = world.Map;
			if (!map.Contains(cell))
				return null;

			var land = map.GetTerrainInfo(cell).Type switch
			{
				"Water" => 2,
				"Rock" or "Cliff" or "Impassable" => 3,
				"Beach" => 6,
				"Ice" => 8,
				_ => 0
			};
			return (land, map.Ramp[cell], map.Height[cell]);
		}

		bool AllowsVeinAt(CPos origin, CPos candidate)
		{
			if (ReadVeinTerrain(origin) is not { } start)
				return false;

			(int Land, int Slope, int Height, bool? IsVeins)? ReadCell(CPos location)
				=> ReadVeinTerrain(location) is { } terrain ?
					(terrain.Land, terrain.Slope, terrain.Height, mutableVeinOverlays.TryGetValue(location, out var overlay) ?
						overlay.Kind != LegacyMapOverlayCompatibility.VeinBlockingOverlay : null) : null;

			return LegacyMapOverlayCompatibility.AllowsVeinExpansion(start.Height, candidate, ReadCell);
		}

		void TickVeinGrowth()
		{
			foreach (var source in veinSources)
			{
				if (!source.Retracting &&
					(source.TerrainActor.IsDead || !mutableVeinOverlays.TryGetValue(source.Location, out var hole) || hole.Kind != 2))
				{
					source.Retracting = true;
					if (mutableVeinOverlays.TryGetValue(source.Location, out var remaining) && remaining.Kind == 2)
					{
						mutableVeinOverlays.Remove(source.Location);
						InvalidateVeinSprites(source.Location);
					}
					source.Frontier.BeginRetraction(source.Location, source.MatureCells.OrderBy(cell => cell.Y).ThenBy(cell => cell.X));
				}

				if (source.Retracting)
				{
					var shrinkBudget = source.Frontier.TickRetraction(veinShrinkInterval, world.SharedRandom.Next);
					while (shrinkBudget-- > 0 && source.Frontier.TryTake(out var cell))
						if (LegacyMapOverlayCompatibility.RetractVein(mutableVeinOverlays, cell, location => world.Map.Ramp[location], world.SharedRandom.Next))
							InvalidateVeinSprites(cell);

					continue;
				}

				var budget = source.Frontier.TickGrowth(VeinGrowthEnabled, world.SharedRandom.Next, source.MatureCells.Count);
				while (budget-- > 0 && source.Frontier.TryTake(out var cell))
				{
					if (LegacyMapOverlayCompatibility.GrowVein(mutableVeinOverlays, cell, ReadVeinTerrain, world.SharedRandom.Next,
						location => source.MatureCells.Add(location)))
						InvalidateVeinSprites(cell);

					if (mutableVeinOverlays.TryGetValue(cell, out var overlay) && overlay.Kind == 1 &&
						overlay.Stage >= LegacyMapOverlayCompatibility.MatureVeinStageThreshold)
						source.Frontier.EnqueueNeighbors(cell, candidate => AllowsVeinAt(cell, candidate), world.SharedRandom.Next);
				}
			}
		}
	}
}

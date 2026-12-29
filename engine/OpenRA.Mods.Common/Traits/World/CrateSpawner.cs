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
using OpenRA.Mods.Common.Activities;
using OpenRA.Primitives;
using OpenRA.Traits;

namespace OpenRA.Mods.Common.Traits
{
	public interface ICratePlacementOverlay
	{
		bool HasOverlay(CPos cell);
	}

	[TraitLocation(SystemActors.World)]
	public class CrateSpawnerInfo : TraitInfo, ILobbyOptions
	{
		[FluentReference]
		[Desc("Descriptive label for the crates checkbox in the lobby.")]
		public readonly string CheckboxLabel = "checkbox-crates.label";

		[FluentReference]
		[Desc("Tooltip description for the crates checkbox in the lobby.")]
		public readonly string CheckboxDescription = "checkbox-crates.description";

		[Desc("Default value of the crates checkbox in the lobby.")]
		public readonly bool CheckboxEnabled = true;

		[Desc("Prevent the crates state from being changed in the lobby.")]
		public readonly bool CheckboxLocked = false;

		[Desc("Whether to display the crates checkbox in the lobby.")]
		public readonly bool CheckboxVisible = true;

		[Desc("Display order for the crates checkbox in the lobby.")]
		public readonly int CheckboxDisplayOrder = 0;

		[Desc("Minimum number of crates.")]
		public readonly int Minimum = 1;

		[Desc("Maximum number of crates.")]
		public readonly int Maximum = 255;

		[Desc("Hard limit shared by random and registered scripted crates. Zero disables the limit.")]
		public readonly int PlacementSlotLimit = 0;

		[Desc("Immediately replace collected crates and expired registered crates when random crates are enabled.")]
		public readonly bool ReplaceCollectedAndExpired = false;

		[Desc("Generate the initial min/max-clamped human-player count once, then rely on replacements.")]
		public readonly bool InitialCratesPerHuman = false;

		[Desc("Retail crate timer in minutes, used with InitialCratesPerHuman.")]
		public readonly float RetailCrateRegen = 3;

		[Desc("Average time (ticks) between crate spawn.")]
		public readonly int SpawnInterval = 4500;

		[Desc("Delay (in ticks) before the first crate spawns.")]
		public readonly int InitialSpawnDelay = 0;

		[Desc("Which terrain types can we drop on?")]
		public readonly HashSet<string> ValidGround = new() { "Clear", "Rough", "Road", "Ore", "Beach" };

		[Desc("Which terrain types count as water?")]
		public readonly HashSet<string> ValidWater = new() { "Water" };

		[Desc("Chance of generating a water crate instead of a land crate.")]
		public readonly int WaterChance = 20;

		[ActorReference]
		[Desc("Crate actors to drop.")]
		public readonly string[] CrateActors = { "crate" };

		[Desc("Chance of each crate actor spawning.")]
		public readonly int[] CrateActorShares = { 10 };

		[ActorReference]
		[Desc("If a DeliveryAircraft: is specified, then this actor will deliver crates.")]
		public readonly string DeliveryAircraft = null;

		[Desc("Number of facings that the delivery aircraft may approach from.")]
		public readonly int QuantizedFacings = 32;

		[Desc("Spawn and remove the plane this far outside the map.")]
		public readonly WDist Cordon = new(5120);

		IEnumerable<LobbyOption> ILobbyOptions.LobbyOptions(MapPreview map)
		{
			yield return new LobbyBooleanOption(map, "crates",
				CheckboxLabel, CheckboxDescription, CheckboxVisible, CheckboxDisplayOrder, CheckboxEnabled, CheckboxLocked);
		}

		public override object Create(ActorInitializer init) { return new CrateSpawner(init.Self, this); }
	}

	public class CrateSpawner : ITick, INotifyCreated
	{
		readonly Actor self;
		readonly CrateSpawnerInfo info;
		bool enabled;
		bool initialCratesPlaced;
		int crates;
		public int UsedPlacementSlots { get; private set; }

		bool HasPlacementSlot => info.PlacementSlotLimit <= 0 || UsedPlacementSlots < info.PlacementSlotLimit;
		int ticks;
		int spawnInterval;

		public CrateSpawner(Actor self, CrateSpawnerInfo info)
		{
			this.self = self;
			this.info = info;

			ticks = info.InitialSpawnDelay;
		}

		void INotifyCreated.Created(Actor self)
		{
			enabled = self.World.LobbyInfo.GlobalSettings
				.OptionOrDefault("crates", info.CheckboxEnabled);
			var modifiers = self.TraitsImplementing<ICrateRuleModifier>().ToArray();
			spawnInterval = modifiers.Aggregate(info.SpawnInterval, (value, modifier) => modifier.ModifySpawnInterval(value));
			if (info.InitialSpawnDelay > 0)
				ticks = modifiers.Aggregate(info.InitialSpawnDelay, (value, modifier) => modifier.ModifySpawnInterval(value));
			enabled &= spawnInterval > 0;
		}

		void ITick.Tick(Actor self)
		{
			if (!enabled)
				return;

			if (info.InitialCratesPerHuman)
			{
				if (initialCratesPlaced)
					return;

				initialCratesPlaced = true;
				var humans = self.World.LobbyInfo.Clients.Count(client => client.Slot != null && !client.IsBot);
				var count = Math.Min(Math.Max(info.Minimum, humans), info.Maximum);
				if (info.PlacementSlotLimit > 0)
					count = Math.Min(count, info.PlacementSlotLimit);

				self.World.AddFrameEndTask(_ =>
				{
					for (var i = 0; i < count && HasPlacementSlot; i++)
						SpawnCrateCore(self, true);
				});
				return;
			}

			if (--ticks <= 0)
			{
				ticks = spawnInterval;

				var toSpawn = Math.Max(0, info.Minimum - crates)
					+ (crates < info.Maximum && info.Maximum > info.Minimum ? 1 : 0);

				for (var n = 0; n < toSpawn; n++)
					SpawnCrate(self);
			}
		}

		void SpawnCrate(Actor self) => SpawnCrateCore(self, false);

		void SpawnCrateCore(Actor self, bool atFrameEnd)
		{
			if (!HasPlacementSlot)
				return;

			var crateActor = info.InitialCratesPerHuman ? ChooseCrateActor() : null;
			var pp = info.InitialCratesPerHuman
				? ChooseRetailDropCell(self.World, crateActor)
				: ChooseDropCell(self, self.World.SharedRandom.Next(100) < info.WaterChance, 100);

			if (pp == null)
				return;

			var p = pp.Value;
			crateActor ??= ChooseCrateActor();

			void PlaceCrate(World w)
			{
				if (!HasPlacementSlot)
					return;

				var inits = new TypeDictionary { new OwnerInit(w.WorldActor.Owner) };
				if (info.PlacementSlotLimit > 0)
					inits.Add(new CratePlacementSlotInit(true));

				if (info.DeliveryAircraft != null)
				{
					var crate = w.CreateActor(false, crateActor, inits);
					var dropFacing = new WAngle(1024 * self.World.SharedRandom.Next(info.QuantizedFacings) / info.QuantizedFacings);
					var delta = new WVec(0, -1024, 0).Rotate(WRot.FromYaw(dropFacing));

					var altitude = self.World.Map.Rules.Actors[info.DeliveryAircraft].TraitInfo<AircraftInfo>().CruiseAltitude.Length;
					var target = self.World.Map.CenterOfCell(p) + new WVec(0, 0, altitude);
					var startEdge = target - (self.World.Map.DistanceToEdge(target, -delta) + info.Cordon).Length * delta / 1024;
					var finishEdge = target + (self.World.Map.DistanceToEdge(target, delta) + info.Cordon).Length * delta / 1024;

					var plane = w.CreateActor(info.DeliveryAircraft, new TypeDictionary
					{
						new CenterPositionInit(startEdge),
						new OwnerInit(self.Owner),
						new FacingInit(dropFacing),
					});

					var drop = plane.Trait<ParaDrop>();
					drop.SetLZ(p, true);
					plane.Trait<Cargo>().Load(plane, crate);

					plane.QueueActivity(false, new Fly(plane, Target.FromPos(finishEdge)));
					plane.QueueActivity(new RemoveSelf());
				}
				else
				{
					inits.Add(new LocationInit(p));
					w.CreateActor(crateActor, inits);
				}
			}

			if (atFrameEnd)
				PlaceCrate(self.World);
			else
				self.World.AddFrameEndTask(PlaceCrate);
		}

		static CPos? ChooseRetailDropCell(World world, string crateActor)
		{
			var crate = world.Map.Rules.Actors[crateActor].TraitInfoOrDefault<CrateInfo>();
			var map = world.Map;
			var bounds = map.Bounds;
			var random = world.SharedRandom;
			var overlays = world.WorldActor.TraitsImplementing<ICratePlacementOverlay>().ToArray();
			for (var attempt = 0; attempt < 1000; attempt++)
			{
				var origin = new MPos(random.Next(bounds.Left, bounds.Right), random.Next(bounds.Top, bounds.Bottom))
					.ToCPos(map.Grid.Type);
				if (FindRetailCrateCell(world, origin, crate) is not { } cell ||
					HasCratePlacementOverlay(world, cell) || overlays.Any(overlay => overlay.HasOverlay(cell)))
					continue;

				return cell;
			}

			return null;
		}

		public static bool HasCratePlacementOverlay(World world, CPos cell) =>
			world.WorldActor.TraitOrDefault<IResourceLayer>()?.GetResource(cell).Type != null ||
			world.ActorMap.GetActorsAt(cell).Any(actor => actor.OccupiesSpace is Crate && actor.IsAtGroundLevel());

		public static CPos? FindRetailCrateCell(World world, CPos waypoint, CrateInfo crate, Actor ignoredActor = null)
		{
			var map = world.Map;
			if (!map.Contains(waypoint))
				return null;

			var water = map.GetTerrainInfo(waypoint).Type == "Water";
			const int maxCandidates = 24;
			var candidates = new List<CPos>(maxCandidates);
			var preferred = new List<CPos>(maxCandidates);
			var bridgeLayer = world.WorldActor.TraitOrDefault<ElevatedBridgeLayer>();

			void AddCandidate(int x, int y)
			{
				if (candidates.Count == maxCandidates)
					return;

				var cell = waypoint + new CVec(x, y);
				if (!map.Contains(cell))
					return;

				var terrain = map.GetTerrainInfo(cell).Type;
				if (water ? terrain != "Water" :
					terrain == "Water" || (crate != null && !crate.TerrainTypes.Contains(terrain)))
					return;

				if (world.ActorMap.GetActorsAt(cell).Any(actor =>
					actor != ignoredActor && actor.OccupiesSpace is not Crate && actor.IsAtGroundLevel()))
					return;

				candidates.Add(cell);
				if (ProjectsToCrateCell(world, cell, bridgeLayer))
					preferred.Add(cell);
			}

			// Retail scans opposite edges in pairs and indexes candidates by the simulation frame.
			// At radius zero both horizontal edges visit the same cell.
			for (var radius = 0; radius < 32 && preferred.Count == 0 && candidates.Count < maxCandidates; radius++)
			{
				for (var x = -radius; x <= radius; x++)
				{
					AddCandidate(x, -radius);
					AddCandidate(x, radius);
				}

				for (var y = 1 - radius; y < radius; y++)
				{
					AddCandidate(-radius, y);
					AddCandidate(radius, y);
				}
			}

			var choices = preferred.Count != 0 ? preferred : candidates;
			return choices.Count == 0 ? null : choices[world.WorldTick % choices.Count];
		}

		static bool ProjectsToCrateCell(World world, CPos cell, ElevatedBridgeLayer bridgeLayer)
		{
			var heights = world.Map.Height;
			var baseHeight = heights[cell];
			var onBridge = bridgeLayer != null && bridgeLayer.TryGetDeckCenter(cell, out _);

			// Retail ground picking walks southeast-to-northwest along the projection ray
			// in 8-lepton steps. One elevation level shifts the ray by half a raw cell.
			const int leptonsPerCell = 256;
			for (var offset = 6 * leptonsPerCell + leptonsPerCell / 2 - 8; offset >= 0; offset -= 8)
			{
				var distance = offset / leptonsPerCell;
				var sample = cell + new CVec(distance, distance);
				if (!heights.TryGetValue(sample, out var height))
					continue;

				var elevation = height - baseHeight;
				if (onBridge && bridgeLayer.TryGetDeckCenter(sample, out _))
					elevation += 4;

				if (offset - elevation * (leptonsPerCell / 2) < leptonsPerCell)
					return sample == cell;
			}

			return true;
		}

		CPos? ChooseDropCell(Actor self, bool inWater, int maxTries)
		{
			for (var n = 0; n < maxTries; n++)
			{
				var p = self.World.Map.ChooseRandomCell(self.World.SharedRandom);

				// Is this valid terrain?
				var terrainType = self.World.Map.GetTerrainInfo(p).Type;
				if (!(inWater ? info.ValidWater : info.ValidGround).Contains(terrainType))
					continue;

				// Don't drop on any actors
				if (self.World.ActorMap.GetActorsAt(p).Any())
					continue;

				return p;
			}

			return null;
		}

		string ChooseCrateActor()
		{
			var crateShares = info.CrateActorShares;
			var n = self.World.SharedRandom.Next(crateShares.Sum());

			var cumulativeShares = 0;
			for (var i = 0; i < crateShares.Length; i++)
			{
				cumulativeShares += crateShares[i];
				if (n <= cumulativeShares)
					return info.CrateActors[i];
			}

			return null;
		}

		public int RegisteredCrateDuration(int duration)
		{
			if (!info.InitialCratesPerHuman || duration <= 0)
				return duration;

			// Retail starts the timer at a random point between 30 and 120 seconds per CrateRegen minute,
			// expressed in its 15 Hz simulation frames. Zero expires on the next tick.
			var regen = float.IsFinite(info.RetailCrateRegen) ? Math.Max(0, info.RetailCrateRegen) : 3;
			var fraction = self.World.SharedRandom.Next() / 2147483648d;
			var ticks = (int)Math.Clamp(regen * (1800d - 1350d * fraction), 1, int.MaxValue);
			return self.TraitsImplementing<ICrateRuleModifier>()
				.Aggregate(ticks, (value, modifier) => modifier.ModifySpawnInterval(value));
		}

		public void IncrementCrates(bool usesPlacementSlot)
		{
			crates++;
			if (usesPlacementSlot)
				UsedPlacementSlots++;
		}

		public void DecrementCrates(bool usesPlacementSlot, bool replace)
		{
			crates--;
			if (usesPlacementSlot)
				UsedPlacementSlots--;

			// Choose the replacement after the removed crate has left the actor map.
			if (replace && info.ReplaceCollectedAndExpired && enabled && !self.World.Disposing)
				self.World.AddFrameEndTask(_ => SpawnCrateCore(self, true));
		}
	}
}

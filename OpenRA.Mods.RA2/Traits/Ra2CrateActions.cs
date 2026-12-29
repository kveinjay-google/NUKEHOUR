// Copyright (c) The OpenRA Developers and Contributors
// This file is part of OpenRA, which is free software. It is made
// available to you under the terms of the GNU General Public License
// as published by the Free Software Foundation, either version 3 of
// the License, or (at your option) any later version. For more
// information, see COPYING.

using System;
using System.Collections.Generic;
using System.Linq;
using OpenRA.Mods.Common.Effects;
using OpenRA.Mods.Common.Traits;
using OpenRA.Primitives;
using OpenRA.Traits;

namespace OpenRA.Mods.RA2.Traits
{
	[Desc("Awards one randomly selected, legally placeable vehicle from the retail crate pool.")]
	public sealed class Ra2UnitCrateActionInfo : CrateActionInfo
	{
		[ActorReference, FieldLoader.Require]
		public readonly string[] Units = Array.Empty<string>();

		[ActorReference]
		public readonly HashSet<string> YuriOnlyUnits = new();

		public readonly HashSet<string> ValidFactions = new();
		public readonly bool RequiresMissingBase = false;

		[Desc("Cash awarded if another frame-end action occupies the last legal spawn cell.")]
		public readonly int FallbackCash = 2000;

		public override object Create(ActorInitializer init) => new Ra2UnitCrateAction(init.Self, this);
	}

	public sealed class Ra2UnitCrateAction : CrateAction
	{
		readonly Actor self;
		readonly Ra2UnitCrateActionInfo info;

		public Ra2UnitCrateAction(Actor self, Ra2UnitCrateActionInfo info)
			: base(self, info)
		{
			this.self = self;
			this.info = info;
			if (info.Units.Length == 0 || info.FallbackCash <= 0)
				throw new YamlException("Ra2UnitCrateAction requires a nonempty unit pool and positive fallback cash.");
		}

		IEnumerable<CPos> SuitableCells(string unit, CPos near)
		{
			var world = self.World;
			var rules = world.Map.Rules.Actors[unit];
			var positionable = rules.TraitInfo<IPositionableInfo>();
			var mobile = rules.TraitInfoOrDefault<MobileInfo>();
			var pathFinder = world.WorldActor.TraitOrDefault<IPathFinder>();
			var locomotor = mobile == null ? null : world.WorldActor.TraitsImplementing<Locomotor>().First(l => l.Info.Name == mobile.Locomotor);
			for (var y = -1; y <= 1; y++)
				for (var x = -1; x <= 1; x++)
				{
					var cell = near + new CVec(x, y);
					// Never use the collector's cell or crush an existing unit to make room for a reward.
					if (cell != near && world.Map.Contains(cell) && !world.ActorMap.GetActorsAt(cell).Any() &&
						positionable.CanEnterCell(world, self, cell) &&
						(pathFinder == null || locomotor == null || pathFinder.PathMightExistForLocomotorBlockedByImmovable(locomotor, cell, near)))
						yield return cell;
				}
		}

		string[] EligibleUnits(Player owner, CPos near)
		{
			// The serialized room choice is authoritative; never inspect client-local assets in simulation.
			var yuriRules = self.World.LobbyInfo.GlobalSettings.OptionOrDefault(Ra2GameRulesInfo.OptionId, "ra2") == "yr";
			return info.Units.Where(unit => (yuriRules || !info.YuriOnlyUnits.Contains(unit)) &&
				PopulationLimits.CanSpawn(self.World, owner, unit) && SuitableCells(unit, near).Any()).ToArray();
		}

		public override int GetSelectionShares(Actor collector)
		{
			if (collector.Owner.NonCombatant ||
				(info.ValidFactions.Count > 0 && !info.ValidFactions.Contains(collector.Owner.Faction.InternalName)) ||
				(info.RequiresMissingBase && collector.World.ActorsHavingTrait<BaseBuilding>().Any(a => a.Owner == collector.Owner)))
				return 0;

			return EligibleUnits(collector.Owner, collector.Location).Length > 0 ? info.SelectionShares : 0;
		}

		public override void Activate(Actor collector)
		{
			// Freeze the beneficiary and pickup location before the collector can move, die, or change owner.
			var owner = collector.Owner;
			var near = collector.Location;
			var position = collector.CenterPosition;
			self.World.AddFrameEndTask(w =>
			{
				// Recheck population and occupancy after earlier frame-end spawns, then insert immediately.
				var units = EligibleUnits(owner, near);
				if (units.Length == 0)
				{
					var amount = owner.PlayerActor.Trait<PlayerResources>().ChangeCash(info.FallbackCash);
					if (Game.Renderer != null)
						w.Add(new FloatingText(position, owner.Color, FloatingText.FormatCashTick(amount), 30));
					return;
				}

				var unit = units.Random(w.SharedRandom);
				var cell = SuitableCells(unit, near).Random(w.SharedRandom);
				w.CreateActor(unit, new TypeDictionary { new LocationInit(cell), new OwnerInit(owner) });
			});
			base.Activate(collector);
		}
	}

	[Desc("Heals damaged units and buildings owned by the collector; excludes empty heals.")]
	public sealed class Ra2HealBaseCrateActionInfo : CrateActionInfo
	{
		public override object Create(ActorInitializer init) => new Ra2HealBaseCrateAction(init.Self, this);
	}

	public sealed class Ra2HealBaseCrateAction : CrateAction
	{
		public Ra2HealBaseCrateAction(Actor self, Ra2HealBaseCrateActionInfo info) : base(self, info) { }

		static IEnumerable<TraitPair<IHealth>> DamagedActors(Actor collector) => collector.World.ActorsWithTrait<IHealth>()
			.Where(t => t.Actor.Owner == collector.Owner && t.Actor.IsInWorld &&
				!t.Trait.IsDead && t.Trait.HP < t.Trait.MaxHP);

		public override int GetSelectionShares(Actor collector) => DamagedActors(collector).Any() ? Info.SelectionShares : 0;

		public override void Activate(Actor collector)
		{
			foreach (var target in DamagedActors(collector))
				target.Trait.InflictDamage(target.Actor, collector, new Damage(target.Trait.HP - target.Trait.MaxHP), true);
			base.Activate(collector);
		}
	}

	[Desc("Grants a ready single-use superweapon independently of buildings and lobby superweapon bans.")]
	public sealed class Ra2SuperweaponCrateActionInfo : CrateActionInfo
	{
		public override object Create(ActorInitializer init) => new Ra2SuperweaponCrateAction(init.Self, this);
	}

	public sealed class Ra2SuperweaponCrateAction : CrateAction
	{
		static readonly int[] Types = { 0, 1, 2, 3, 7, 9 };

		public Ra2SuperweaponCrateAction(Actor self, Ra2SuperweaponCrateActionInfo info) : base(self, info) { }

		static int[] AvailableTypes(Player owner) => Types.Where(type =>
			owner.World.Map.Rules.Actors.ContainsKey(RetailCampaignRuntime.ScenarioSuperweaponLauncher(type))).ToArray();

		public override int GetSelectionShares(Actor collector) =>
			!collector.Owner.NonCombatant && collector.Owner.PlayerActor.TraitOrDefault<SupportPowerManager>() != null &&
			AvailableTypes(collector.Owner).Length > 0 ? Info.SelectionShares : 0;

		public override void Activate(Actor collector)
		{
			var types = AvailableTypes(collector.Owner);
			if (types.Length > 0)
				RetailCampaignRuntime.GrantScenarioSuperweapon(collector.Owner,
					types.Random(collector.World.SharedRandom), oneShot: true, stackOneShot: true);
			base.Activate(collector);
		}
	}

	[Desc("Grants a crate reward only when explicitly selected by a map script.")]
	public sealed class Ra2ScriptedCrateActionInfo : CrateActionInfo
	{
		internal const string Cloak = "cloak";
		internal const string Explosion = "explosion";
		internal const string Gas = "gas";
		internal const string Napalm = "napalm";
		internal const string Darkness = "darkness";
		internal const string Invulnerability = "invulnerability";
		internal const string IonStorm = "ion-storm";
		internal const string Pod = "pod";
		internal const string Ore = "ore";
		internal const string Icbm = "icbm";

		public readonly WDist CloakRadius = WDist.FromCells(3);

		public override object Create(ActorInitializer init) => new Ra2ScriptedCrateAction(init.Self, this,
			init.GetOrDefault<CrateRewardTypeInit>() is { } reward && reward.Value == RewardType);
	}

	public sealed class Ra2ScriptedCrateAction : CrateAction
	{
		readonly Actor crate;
		readonly bool scripted;

		public Ra2ScriptedCrateAction(Actor self, Ra2ScriptedCrateActionInfo info, bool scripted)
			: base(self, info)
		{
			crate = self;
			this.scripted = scripted;
		}

		public override int GetSelectionShares(Actor collector)
		{
			if (scripted)
				return 1;

			return Info.RewardType == Ra2ScriptedCrateActionInfo.Ore ? Info.SelectionShares : 0;
		}

		public override void Activate(Actor collector)
		{
			if (Info.RewardType == Ra2ScriptedCrateActionInfo.Darkness)
				collector.Owner.Shroud.ResetExploration();
			else if (Info.RewardType == Ra2ScriptedCrateActionInfo.Cloak)
				GrantCloak();
			else if (Info.RewardType == Ra2ScriptedCrateActionInfo.Explosion)
				Explode(collector);
			else if (Info.RewardType == Ra2ScriptedCrateActionInfo.Icbm)
				RetailCampaignRuntime.GrantScenarioSuperweapon(collector.Owner, 0, oneShot: true, onlyIfMissing: true);
			else if (Info.RewardType == Ra2ScriptedCrateActionInfo.Ore)
				SeedOre();
			else if (Info.RewardType == Ra2ScriptedCrateActionInfo.Gas)
				ReleaseGas();
			else if (Info.RewardType == Ra2ScriptedCrateActionInfo.Napalm)
			{
				var world = collector.World;
				var center = world.Map.CenterOfCell(crate.Location);
				var impact = WPos.Lerp(center, collector.CenterPosition, 1, 2);
				var weapon = world.Map.Rules.Weapons["retailnapalmcrate"];
				world.AddFrameEndTask(w => w.Add(new SpriteEffect(impact, w, "explosion", "verylarge_twlt", "effect")));
				weapon.Impact(Target.FromActor(collector), crate);
				weapon.Impact(Target.FromPos(impact), crate);
			}

			base.Activate(collector);
		}
		void GrantCloak()
		{
			var world = crate.World;
			var center = world.Map.CenterOfCell(crate.Location);
			var radius = ((Ra2ScriptedCrateActionInfo)Info).CloakRadius.Length;
			if (radius <= 0)
				return;

			var radiusSquared = (long)radius * radius;
			// Both retail games use a strict 3D radius without an owner filter.
			foreach (var actor in world.Actors)
			{
				if (!actor.IsInWorld || actor.IsDead)
					continue;

				var condition = actor.TraitsImplementing<ExternalCondition>()
					.FirstOrDefault(c => c.Info.Condition == "crate-cloak");
				if (condition != null && (actor.CenterPosition - center).LengthSquared < radiusSquared)
					condition.GrantCondition(actor, actor);
			}
		}

		void SeedOre()
		{
			var world = crate.World;
			var resources = world.WorldActor.TraitOrDefault<IResourceLayer>();
			if (resources == null)
				return;

			var center = world.Map.CenterOfCell(crate.Location);
			AddOre(crate.Location);
			var attempts = world.SharedRandom.Next(10, 21);
			for (var i = 0; i < attempts; i++)
			{
				var distance = world.SharedRandom.Next(769) * 4;
				var direction = WAngle.FromFacing(world.SharedRandom.Next(256));
				var position = center + new WVec(0, -distance, 0).Rotate(WRot.FromYaw(direction));
				AddOre(world.Map.CellContaining(position));
			}

			void AddOre(CPos cell)
			{
				if (resources.CanAddResource("Ore", cell))
					resources.AddResource("Ore", cell);
			}
		}

		void ReleaseGas()
		{
			var world = crate.World;
			var map = world.Map;
			var weapon = map.Rules.Weapons["retailgascrate"];
			var cloudWeapon = map.Rules.Weapons["retailgascloud"];
			Impact(crate.Location);
			foreach (var direction in CVec.Directions)
			{
				var cell = crate.Location + direction;
				if (map.Contains(cell))
					Impact(cell);
			}

			void Impact(CPos cell)
			{
				var position = map.CenterOfCell(cell);
				weapon.Impact(Target.FromPos(position), crate);
				var cloud = new RetailCrateGasCloud(crate, position, cloudWeapon);
				world.AddFrameEndTask(w => w.Add(cloud));
			}
		}

		void Explode(Actor collector)
		{
			var world = crate.World;
			var map = world.Map;
			var center = map.CenterOfCell(crate.Location);
			var weapon = map.Rules.Weapons["retailexplosioncrate"];
			weapon.Impact(Target.FromActor(collector), crate);
			for (var i = 0; i < 5; i++)
			{
				var distance = world.SharedRandom.Next(513) * 4;
				var direction = WAngle.FromFacing(world.SharedRandom.Next(256));
				var position = center + new WVec(0, -distance, 0).Rotate(WRot.FromYaw(direction));
				var cell = map.CellContaining(position);
				if (!map.Contains(cell))
				{
					cell = crate.Location;
					position = center;
				}

				foreach (var victim in world.ActorMap.GetActorsAt(cell).Distinct().ToArray())
					if (!victim.IsDead)
						weapon.Impact(Target.FromActor(victim), crate);

				var impact = position;
				world.AddFrameEndTask(w => w.Add(new SpriteEffect(impact, w, "explosion", "large_twlt", "effect")));
			}
		}
	}

	[Desc("Explores the map only while the collector has unexplored cells.")]
	public sealed class Ra2RevealMapCrateActionInfo : CrateActionInfo
	{
		public override object Create(ActorInitializer init) => new Ra2RevealMapCrateAction(init.Self, this);
	}

	public sealed class Ra2RevealMapCrateAction : CrateAction
	{
		public Ra2RevealMapCrateAction(Actor self, Ra2RevealMapCrateActionInfo info) : base(self, info) { }

		public override int GetSelectionShares(Actor collector) => collector.World.Map.AllCells
			.Any(cell => collector.World.Map.Contains(cell) && !collector.Owner.Shroud.IsExplored(cell)) ? Info.SelectionShares : 0;

		public override void Activate(Actor collector)
		{
			collector.Owner.Shroud.ExploreAll();
			base.Activate(collector);
		}
	}
}

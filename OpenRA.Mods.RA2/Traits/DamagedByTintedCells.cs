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
using OpenRA.Mods.Common;
using OpenRA.Mods.Common.Traits;
using OpenRA.Primitives;
using OpenRA.Traits;

namespace OpenRA.Mods.RA2.Traits
{
	[Desc("This actor receives damage when in `TintedCell` area.")]
	sealed class DamagedByTintedCellsInfo : ConditionalTraitInfo, Requires<HealthInfo>, IRulesetLoaded
	{
		[Desc("Receive damage from the `TintedCellLayer` with this name.")]
		public readonly string LayerName = "radioactivity";

		[Desc("Damage per DamageLevel points of contamination, per DamageInterval.")]
		public readonly int Damage = 500;

		[Desc("How much `TintedCell.Level` it takes for it to inflict damage X times.")]
		public readonly int DamageLevel = 100;

		[Desc("Delay (in ticks) between receiving damage.")]
		public readonly int DamageInterval = 16;

		[Desc("Damage percentage versus each armor type.")]
		public readonly Dictionary<string, int> Versus = new();

		[Desc("Apply the damage using these damagetypes.")]
		public readonly BitSet<DamageType> DamageTypes = default;

		public override object Create(ActorInitializer init) { return new DamagedByTintedCells(init.Self, this); }

		public override void RulesetLoaded(Ruleset rules, ActorInfo info)
		{
			base.RulesetLoaded(rules, info);

			if (DamageLevel == 0)
				throw new YamlException("DamageLevel of DamagedByTintedCells of actor \"" + info.Name + "\" cannot be 0.");

			var layers = rules.Actors["world"].TraitInfos<TintedCellsLayerInfo>()
				.Where(l => l.Name == LayerName);

			if (!layers.Any())
				throw new InvalidOperationException("There is no TintedCellsLayer named \""
					+ LayerName + "\" to match DamagedByTintedCells of actor \"" + info.Name + "\"");

			if (layers.Count() > 1)
				throw new InvalidOperationException("There are multiple TintedCellsLayers named \""
					+ LayerName + "\" to match DamagedByTintedCells of actor \"" + info.Name + "\"");
		}
	}

	sealed class DamagedByTintedCells : ConditionalTrait<DamagedByTintedCellsInfo>, ITick, ISync
	{
		readonly TintedCellsLayer tintedCellLayer;

		[Sync(IosHashMethod = nameof(HashDamageTicks))]
		int damageTicks;

		public DamagedByTintedCells(Actor self, DamagedByTintedCellsInfo info)
			: base(info)
		{
			tintedCellLayer = self.World.WorldActor.TraitsImplementing<TintedCellsLayer>()
				.First(l => l.Info.Name == info.LayerName);
		}

		// Ground vehicles on bridges remain susceptible regardless of altitude.
		internal static bool CanReceiveRadiation(Actor actor)
		{
			if (!actor.Info.HasTraitInfo<AircraftInfo>())
				return true;

			return CanReceiveAircraftRadiation(
				actor.World.Map.DistanceAboveTerrain(actor.CenterPosition).Length,
				actor.World.LobbyInfo.GlobalSettings.OptionOrDefault(NuclearEffectsOptionsInfo.AirborneRadiation, false));
		}

		internal static bool CanReceiveAircraftRadiation(int altitude, bool affectsAirborne)
			=> affectsAirborne || altitude <= 0;

		void ITick.Tick(Actor self)
		{
			if (IsTraitDisabled || --damageTicks > 0)
				return;

			// Prevents harming cargo.
			if (!self.IsInWorld)
				return;

			if (!CanReceiveRadiation(self))
				return;

			var level = tintedCellLayer.GetLevel(self.Location);
			if (level <= 0 || self.GetEnabledTargetTypes().Contains("ImmuneToRadiation"))
				return;

			var armorModifiers = self.TraitsImplementing<Armor>()
				.Where(armor => !armor.IsTraitDisabled && armor.Info.Type != null && Info.Versus.ContainsKey(armor.Info.Type))
				.Select(armor => Info.Versus[armor.Info.Type]);
			var damage = Util.ApplyPercentageModifiers(level * Info.Damage / Info.DamageLevel, armorModifiers);
			if (damage > 0)
				self.InflictDamage(self.World.WorldActor, new Damage(damage, Info.DamageTypes));

			damageTicks = Info.DamageInterval;
		}

		static int HashDamageTicks(object trait) => ((DamagedByTintedCells)trait).damageTicks;
	}
}

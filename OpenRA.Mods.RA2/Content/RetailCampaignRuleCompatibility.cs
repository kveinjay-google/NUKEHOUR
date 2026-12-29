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
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using OpenRA.Mods.Common.FileFormats;
using OpenRA.Mods.Common.Traits;
using OpenRA.Mods.RA2.Missions;

namespace OpenRA.Mods.RA2.Content
{
	// Retail mission rules are scoped to the converted campaign map.
	public static class RetailCampaignRuleCompatibility
	{
		public static void Apply(Map map, IniFile mission, IniFile retailRules, string missionId = null)
		{
			var rules = new List<MiniYamlNode>();
			// Campaign pickups clear their overlay directly. Random crate expiry and
			// replacement run only in non-campaign sessions.
			if (map.Rules.Actors.TryGetValue("crate", out var crate) && crate.HasTraitInfo<CrateInfo>())
				rules.Add(new MiniYamlNode("crate", new MiniYaml(null, new[] { Node("Crate", "Duration", "0") })));
			if (map.Rules.Actors.TryGetValue("world", out var world) && world.HasTraitInfo<CrateSpawnerInfo>())
				rules.Add(new MiniYamlNode("World", new MiniYaml(null, new[] { new MiniYamlNode("-CrateSpawner", "") })));

			// Brain Wash spawns infantry at authored waypoints outside its initial
			// playable bounds, before the script expands the visible area.
			if (missionId == "yr-soviet-03")
				rules.Add(new MiniYamlNode("World", new MiniYaml(null, new[] {
					Node("Locomotor@FOOT", "AllowOutsidePlayableBounds", "true") })));

			foreach (var section in mission.Sections)
			{
				var type = Ra2ActorTypeCatalog.Normalize(section.Name);
				if (!map.Rules.Actors.TryGetValue(type, out var actor))
					continue;
				var selected = new IniSection(section.Name);
				foreach (var pair in section)
					if (new[] { "strength", "cost", "power", "sight", "armor" }.Contains(pair.Key.ToLowerInvariant()) ||
						(type == "cala05" && pair.Key.Equals("SuperWeapon", StringComparison.OrdinalIgnoreCase) &&
							pair.Value.Trim().Equals("ParaDropSpecial", StringComparison.OrdinalIgnoreCase)))
						selected.Add(pair.Key, pair.Value);
				var nodes = LegacyMapRuleCompatibility.ConvertCampaignActor(actor, selected, map.Rules, mission).ToList();
				if (type == "cala05")
				{
					var powerIndex = nodes.FindIndex(n => n.Key == "ParatroopersPower" ||
						n.Key.StartsWith("ParatroopersPower@", StringComparison.Ordinal));
					if (powerIndex >= 0)
					{
						const string power = "ParaDropSpecial";
						var recharge = Value(mission.GetSection(power, true), "RechargeTime") ??
							(retailRules == null ? null : Value(retailRules.GetSection(power, true), "RechargeTime")) ?? "4";
						if (!decimal.TryParse(recharge.Split(';')[0].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var minutes) ||
							minutes < 0 || minutes > 1000)
							throw new InvalidOperationException("Campaign ParaDropSpecial RechargeTime must be between zero and 1000 minutes.");
						var interval = decimal.Round(minutes * 1500, 0, MidpointRounding.AwayFromZero);
						var node = nodes[powerIndex];
						nodes[powerIndex] = new MiniYamlNode(node.Key, new MiniYaml(node.Value.Value,
							node.Value.Nodes.Where(field => field.Key != "ChargeInterval")
								.Append(new MiniYamlNode("ChargeInterval", interval.ToString(CultureInfo.InvariantCulture)))));
					}
				}
				var capturable = Value(section, "Capturable");
				if (capturable != null && actor.HasTraitInfo<BuildingInfo>())
				{
					if (Yes(capturable))
					{
						if (!actor.HasTraitInfo<CaptureManagerInfo>()) nodes.Add(new MiniYamlNode("CaptureManager", ""));
						nodes.Add(Node("Capturable", "Types", "building"));
					}
					else
						foreach (var trait in actor.TraitInfos<CapturableInfo>())
							nodes.Add(new MiniYamlNode("-Capturable" + (trait.InstanceName == null ? "" : "@" + trait.InstanceName), ""));
				}
				if (Value(section, "CanBeOccupied") is string occupied && !Yes(occupied) && actor.HasTraitInfo<OpenRA.Mods.RA2.Traits.GarrisonableInfo>())
					nodes.Add(Node("Garrisonable", "MaxWeight", "0"));
				if (string.Equals(Value(section, "Primary"), "EiffelBolt", StringComparison.OrdinalIgnoreCase))
				{
					// The retail mission turns the civilian tower into an energized weapon.
					// Reuse existing Tesla rendering/charging instead of replacing its artwork.
					nodes.Add(new MiniYamlNode("Inherits@CAMPAIGNTARGET", "^AutoTargetGround"));
					nodes.Add(Node("Targetable@CAMPAIGNCHARGE", "TargetTypes", "TeslaBoost"));
					nodes.Add(Node("ExternalCondition@CAMPAIGNCHARGE", "Condition", "charged"));
					nodes.Add(new MiniYamlNode("GrantConditionOnPowerState@CAMPAIGN", new MiniYaml(null, new[] {
						new MiniYamlNode("Condition", "lowpower"), new MiniYamlNode("ValidPowerStates", "Low, Critical"),
						new MiniYamlNode("RequiresCondition", "!charged") })));
					nodes.Add(new MiniYamlNode("Armament@CAMPAIGN", new MiniYaml(null, new[] {
						new MiniYamlNode("Weapon", "campaign-eiffelbolt"), new MiniYamlNode("LocalOffset", "0,0,6144") })));
					nodes.Add(Node("AttackOmni", "PauseOnCondition", "lowpower"));
					nodes.Add(new MiniYamlNode("AutoTarget", ""));
					var weapon = mission.GetSection("EiffelBolt", true);
					var original = retailRules?.GetSection("EiffelBolt", true);
					string Read(string key) => Value(weapon, key) ?? (original == null ? null : Value(original, key)) ??
						throw new InvalidOperationException("Retail Eiffel weapon is missing " + key);
					var damage = LegacyMapRuleCompatibility.ParseNumber("EiffelBolt", "Damage", Read("Damage"), 0, 100000);
					var delay = LegacyMapRuleCompatibility.ParseNumber("EiffelBolt", "ROF", Read("ROF"), 1, 100000);
					var range = LegacyMapRuleCompatibility.ParseNumber("EiffelBolt", "Range", Read("Range"), 1, 128);
					var weaponNode = new MiniYamlNode("campaign-eiffelbolt", new MiniYaml(null, new[] {
						new MiniYamlNode("Inherits", "CoilBolt"),
						new MiniYamlNode("ReloadDelay", ((int)Math.Ceiling(delay * 25d / 15)).ToString(CultureInfo.InvariantCulture)),
						new MiniYamlNode("Range", range.ToString(CultureInfo.InvariantCulture) + "c0"),
						Node("Warhead@1Dam", "Damage", damage.ToString(CultureInfo.InvariantCulture)) }));
					map.WeaponDefinitions = (map.WeaponDefinitions ?? new MiniYaml(null)).WithNodesAppended(new[] {
						weaponNode,
						new MiniYamlNode("AssaultBolt", new MiniYaml(null, new[] {
							new MiniYamlNode("Projectile", new MiniYaml("ElectricBolt", new[] {
								new MiniYamlNode("HitTargetActor", "true") })) })) });
				}
				if (nodes.Count > 0) rules.Add(new MiniYamlNode(type, new MiniYaml(null, nodes)));
			}
			// Retail Soviet landing teams transport empty Flak Tracks in SAPCs.
			// Keep this explicit permission local to imported campaigns; skirmish
			// cargo policy and all other carrier types retain their default checks.
			if (map.Rules.Actors.TryGetValue("sapc", out var landingCraft) && landingCraft.HasTraitInfo<CargoInfo>())
				rules.Add(new MiniYamlNode("sapc", new MiniYaml(null, new[] { Node("Cargo", "AllowEmptyTransports", "true") })));
			// Retail campaign Kirovs bomb authored bridges outside LocalSize before returning.
			// Camera-bound repulsion otherwise exactly cancels their approach every tick.
			// Keep aircraft separation and the physical-map boundary; scope to this verified actor.
			if (map.Rules.Actors.TryGetValue("zep", out var kirov) && kirov.HasTraitInfo<AircraftInfo>())
				rules.Add(new MiniYamlNode("zep", new MiniYaml(null, new[] { Node("Aircraft", "RepulsionUsesAllocatedMapBounds", "true") })));
			map.RuleDefinitions = (map.RuleDefinitions ?? new MiniYaml(null)).WithNodesAppended(rules);
		}

		static MiniYamlNode Node(string trait, string field, string value)
			=> new(trait, new MiniYaml(null, new[] { new MiniYamlNode(field, value) }));
		static string Value(IniSection section, string field)
			=> section.FirstOrDefault(p => p.Key.Equals(field, StringComparison.OrdinalIgnoreCase)).Value;
		static bool Yes(string value) => value.Equals("yes", StringComparison.OrdinalIgnoreCase) ||
			value.Equals("true", StringComparison.OrdinalIgnoreCase) || value == "1";
	}
}

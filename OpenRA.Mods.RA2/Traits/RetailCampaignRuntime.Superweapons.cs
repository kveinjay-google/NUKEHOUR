using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using OpenRA.Mods.Cnc.Traits;
using OpenRA.Mods.Common.FileFormats;
using OpenRA.Mods.Common.Traits;
using OpenRA.Mods.RA2.Missions;
using OpenRA.Primitives;
using OpenRA.Traits;

namespace OpenRA.Mods.RA2.Traits
{
	public sealed partial class RetailCampaignRuntime : IBotSupportPowerTarget
	{
		readonly Dictionary<Player, CPos> preferredSuperweaponTargets = new();
		readonly Dictionary<Player, CPos> preferredForceShieldTargets = new();
		readonly Dictionary<Player, int> preferredSuperweaponQuarries = new();

		void SetPreferredSuperweaponQuarry(Player owner, int quarry)
		{
			if (owner == null)
				return;

			if (quarry is >= 2 and <= 7 or 9)
				preferredSuperweaponQuarries[owner] = quarry;
			else if (quarry is 0 or 1)
				preferredSuperweaponQuarries.Remove(owner);
		}

		void SetPreferredSuperweaponTarget(Player owner, int waypoint)
		{
			if (owner != null && WaypointCell(waypoint) is { } cell && world.Map.Contains(cell))
				preferredSuperweaponTargets[owner] = cell;
		}

		void ClearPreferredSuperweaponTarget(Player owner)
		{
			if (owner != null)
				preferredSuperweaponTargets.Remove(owner);
		}

		CPos? IBotSupportPowerTarget.PreferredTarget(Player owner, SupportPowerInfo power)
		{
			if (power is ForceShieldPowerInfo)
				return preferredForceShieldTargets.TryGetValue(owner, out var defensiveTarget) ? defensiveTarget : (CPos?)null;

			if (preferredSuperweaponTargets.TryGetValue(owner, out var target))
				return target;

			if (!preferredSuperweaponQuarries.TryGetValue(owner, out var quarry) ||
				power.OrderName is not ("NukePowerInfoOrder" or "WeatherControlDevice" or "PsychicDominator" or "GeneticMutator"))
				return null;

			HashSet<string> types = null;
			if (quarry is 4 or 5)
			{
				var section = quarry == 4 ? "InfantryTypes" : "VehicleTypes";
				ResolveRetailActorType(section, "0");
				if (!retailTypeRegistries.TryGetValue(section, out var registry))
					return null;

				types = new HashSet<string>(registry, System.StringComparer.OrdinalIgnoreCase);
			}

			return world.Actors.Where(actor => HasLocation(actor) && world.Map.Contains(actor.Location) &&
					owner.RelationshipWith(actor.Owner) == PlayerRelationship.Enemy && IsPreferredSuperweaponQuarry(actor, quarry, types))
				.OrderBy(actor => (actor.Location - owner.HomeLocation).LengthSquared)
				.ThenBy(actor => actor.ActorID).FirstOrDefault()?.Location;
		}

		void SetPreferredForceShieldTarget(Player owner, int? waypoint)
		{
			if (owner == null)
				return;

			if (!waypoint.HasValue)
				preferredForceShieldTargets.Remove(owner);
			else if (WaypointCell(waypoint) is { } cell && world.Map.Contains(cell))
				preferredForceShieldTargets[owner] = cell;
		}

		static bool IsPreferredSuperweaponQuarry(Actor actor, int quarry, HashSet<string> types) => quarry switch
		{
			2 => IsBuilding(actor),
			3 => actor.Info.HasTraitInfo<HarvesterInfo>() || actor.Info.HasTraitInfo<AutoSlaveMinerInfo>() ||
				actor.Info.HasTraitInfo<AutoDeployedSlaveMinerInfo>(),
			4 or 5 => types?.Contains(actor.Info.Name) == true,
			6 => IsBuilding(actor) && actor.Info.HasTraitInfo<ProductionInfo>(),
			7 => IsBuilding(actor) && (actor.Info.HasTraitInfo<AttackBaseInfo>() || actor.GetEnabledTargetTypes().Contains("Defense")),
			9 => IsBuilding(actor) && actor.Info.TraitInfos<PowerInfo>().Any(power => power.Amount > 0),
			_ => false,
		};

		internal static string ScenarioSuperweaponLauncher(int type) => type switch
		{
			0 => "namisl",
			1 => "nairon",
			2 => "gaweat",
			3 => "gacsph",
			4 => "script-chronowarp",
			5 => "caairp",
			6 => "amradr",
			7 => "yappet",
			8 => "naradr",
			9 => "yagntc",
			10 => "gatech",
			11 => "yadome",
			_ => null,
		};

		internal static void GrantScenarioSuperweapon(Player owner, int type, bool oneShot, bool onlyIfMissing = false, bool stackOneShot = false)
		{
			var manager = owner?.PlayerActor.TraitOrDefault<SupportPowerManager>();
			var launcher = ScenarioSuperweaponLauncher(type);
			if (manager == null || launcher == null || !owner.World.Map.Rules.Actors.TryGetValue(launcher, out var actorInfo))
				return;

			if (onlyIfMissing && manager.Powers.Values.Any(power => !power.Disabled && MatchesRetailSuperweapon(type, power.Info.OrderName)))
				return;

			// Launcher-independent powers can activate from the player actor. The nuke skips the silo ascent.
			var paradrop = owner.Faction.InternalName is "cuba" or "iraq" or "libya" or "russia" or "soviets"
				? "SovietParatroopers" : "AlliedParatroopers";
			var info = actorInfo.TraitInfos<SupportPowerInfo>().FirstOrDefault(p =>
				type == 5 ? p.OrderName == paradrop : MatchesRetailSuperweapon(type, p.OrderName));
			if (info != null)
				manager.GrantStandalonePower((SupportPower)info.Create(new ActorInitializer(manager.Self, new TypeDictionary())), oneShot, stackOneShot);
		}

		void UpdateScenarioSuperweaponCharge(Player owner, int type, int opcode, int? value)
		{
			var manager = owner?.PlayerActor.TraitOrDefault<SupportPowerManager>();
			if (manager == null)
				return;

			foreach (var power in manager.Powers.Values)
			{
				if (power.Disabled || !MatchesRetailSuperweapon(type, power.Info?.OrderName))
					continue;
				switch (opcode)
				{
					case 129: power.SetChargePercentage(value.Value); break;
					case 132: power.SetRechargeTime(value.Value); break;
					case 133: power.SetRechargeTime(null); break;
					case 134: power.ResetTimer(); break;
				}
			}
		}

		void RefreshIronCurtainRally(TeamScriptState team)
		{
			var members = team.Actors.Where(actor => HasLocation(actor) && world.Map.Contains(actor.Location)).ToArray();
			team.IronCurtainRallyMember = null;
			if (members.Length == 0)
			{
				team.IronCurtainRallyCell = null;
				return;
			}

			var guardSlower = source?.TeamTypes.TryGetValue(team.TeamId, out var definition) == true && definition.GuardSlower;
			long x = 0;
			long y = 0;
			var count = 0;
			foreach (var actor in members)
			{
				var weight = guardSlower && IsRetailSlowRallyMember(actor) ? 2 : 1;
				x += (long)actor.CenterPosition.X * weight;
				y += (long)actor.CenterPosition.Y * weight;
				count += weight;
			}

			var center = new WPos((int)(x / count), (int)(y / count), 0);
			var cell = world.Map.CellContaining(center);
			team.IronCurtainRallyCell = cell;

			// Native traversal prepends new members. Without a focus, equal zero
			// distances repeatedly replace the candidate, leaving the oldest eligible member.
			// Naval transports contribute to the center but are skipped for this selection.
			var candidate = members.FirstOrDefault(actor => !IsRetailNavalTransport(actor)) ?? members[^1];
			if (!world.Map.Contains(cell) ||
				candidate.TraitOrDefault<Mobile>() is { } mobile && !mobile.CanEnterCell(cell, candidate))
				team.IronCurtainRallyMember = candidate;
		}

		bool IsRetailNavalTransport(Actor actor)
		{
			var type = actor.Info.Name;
			return IsIniTrue(RetailRuleValue(type, "Naval", "no").Trim()) &&
				int.TryParse(RetailRuleValue(type, "Passengers", "0"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var capacity) &&
				capacity > 0;
		}

		bool IsRetailSlowRallyMember(Actor actor)
		{
			var type = actor.Info.Name;
			if (ReadRetailTechLevel(missionIni, type, ReadRetailTechLevel(retailRulesIni, type, null)) == -1)
				return true;

			var deployTarget = RetailRuleValue(type, "DeploysInto", "");
			if (FindRetailSharedActor(deployTarget)?.HasTraitInfo<BuildingInfo>() == true)
				return true;

			// Retail stores Speed in 8-bit fixed point and compares it to 13.
			static int ReadSpeed(IniFile ini, string type, int fallback)
				=> int.TryParse(FindRetailRuleValue(ini, type, "Speed"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var speed)
					&& speed != -1 ? speed : fallback;

			return ReadSpeed(missionIni, type, ReadSpeed(retailRulesIni, type, 0)) <= 5;
		}

		int RetailLeadershipRating(Actor actor)
		{
			var value = RetailRuleValue(actor.Info.Name, "LeadershipRating", "5");
			return int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var rating) ? rating : 5;
		}

		bool WaitForTeamIronCurtain(TeamScriptState team)
		{
			// Retail starts with the newest member as fallback and a score of -1.
			var leader = team.Actors.LastOrDefault();
			var bestRating = -1;
			for (var i = team.Actors.Count - 1; i >= 0; i--)
			{
				var candidate = team.Actors[i];
				if (!HasLocation(candidate) || !world.Map.Contains(candidate.Location))
					continue;

				var rating = RetailLeadershipRating(candidate);
				if (rating <= bestRating)
					continue;

				leader = candidate;
				bestRating = rating;
			}
			var manager = leader?.Owner.PlayerActor.TraitOrDefault<SupportPowerManager>();
			if (manager == null)
				return false;

			var power = manager.Powers.Values.Where(p => (info.RetailExpansion ? !p.Disabled : p.Active) &&
				MatchesRetailSuperweapon(1, p.Info?.OrderName))
				.OrderBy(p => p.RemainingTicks).ThenBy(p => p.Key, System.StringComparer.Ordinal).FirstOrDefault();
			if (power == null)
				return false;

			var grid = manager.Self.TraitOrDefault<PowerManager>();
			if (!power.Ready || (info.RetailExpansion && grid != null && grid.ExcessPower < 0))
				return MeetsMinorSuperChargeThreshold(power, ReadMinorSuperReadyPercent());

			if (team.IronCurtainRallyCell == null ||
				team.IronCurtainRallyMember is { } member && !HasLocation(member))
				RefreshIronCurtainRally(team);

			var target = team.IronCurtainRallyMember?.Location ?? team.IronCurtainRallyCell;
			if (target is not { } cell || !world.Map.Contains(cell))
				return false;
			power.Activate(new Order(power.Key, manager.Self, Target.FromCell(world, cell), false)
			{
				SuppressVisualFeedback = true,
			});
			return false;
		}

		bool ChronoshiftTeam(TeamScriptState team, Ra2MissionScriptStep step)
		{
			var leader = team.Actors.FirstOrDefault(actor => HasLocation(actor) && world.Map.Contains(actor.Location) &&
				actor.TraitsImplementing<Chronoshiftable>().Any(trait => !trait.IsTraitDisabled));
			var manager = leader?.Owner.PlayerActor.TraitOrDefault<SupportPowerManager>();
			if (manager == null)
				return false;

			var power = manager.Powers.Values.Where(p => p.Ready && MatchesRetailSuperweapon(3, p.Info?.OrderName))
				.OrderBy(p => p.Key, System.StringComparer.Ordinal).FirstOrDefault();
			if (power == null)
				return false;

			Actor target;
			if (step.Opcode == 56)
			{
				if (!TryGetStructure(step.Argument, team.Actors, friendly: false, out target))
					return false;
			}
			else
			{
				var quarry = step.Argument;
				HashSet<string> types = null;
				if (quarry is 4 or 5)
				{
					var section = quarry == 4 ? "InfantryTypes" : "VehicleTypes";
					ResolveRetailActorType(section, "0");
					if (!retailTypeRegistries.TryGetValue(section, out var registry))
						return false;

					types = new HashSet<string>(registry, System.StringComparer.OrdinalIgnoreCase);
				}

				target = world.Actors.Where(actor => HasLocation(actor) && world.Map.Contains(actor.Location) &&
						leader.Owner.RelationshipWith(actor.Owner) == PlayerRelationship.Enemy &&
						(quarry is 0 or 1 || IsPreferredSuperweaponQuarry(actor, quarry, types)))
					.OrderBy(actor => (actor.Location - leader.Location).LengthSquared)
					.ThenBy(actor => actor.ActorID).FirstOrDefault();
			}

			if (target == null)
				return false;

			var chronoshift = leader.TraitsImplementing<Chronoshiftable>().First(trait => !trait.IsTraitDisabled);
			foreach (var destination in world.Map.FindTilesInCircle(target.Location, 6))
			{
				if (destination == leader.Location || !leader.Owner.Shroud.IsExplored(destination) ||
					!chronoshift.CanChronoshiftTo(leader, destination))
					continue;

				power.Activate(new Order(power.Key, manager.Self, Target.FromCell(world, destination), false)
				{
					ExtraLocation = leader.Location,
					SuppressVisualFeedback = true,
				});
				return !power.Ready;
			}

			return false;
		}

		static bool MatchesRetailSuperweapon(int type, string orderName) => type switch
		{
			0 => orderName == "NukePowerInfoOrder",
			1 => orderName == "GrantExternalConditionPowerInfoOrder",
			2 => orderName == "WeatherControlDevice",
			3 => orderName == "Chronoshift",
			4 => orderName == "ChronoWarp",
			5 => orderName is "AlliedParatroopers" or "SovietParatroopers",
			6 => orderName == "AmericanParatroopers",
			7 => orderName == "PsychicDominator",
			8 => orderName == "SpyPlaneSpecial",
			9 => orderName == "GeneticMutator",
			10 => orderName == "ForceShield",
			11 => orderName == "PsychicRevealSpecial",
			_ => false,
		};
	}
}

using System;
using System.Globalization;
using System.Linq;
using OpenRA.Effects;
using OpenRA.GameRules;
using OpenRA.Mods.Common.FileFormats;
using OpenRA.Mods.Common.Traits;
using OpenRA.Mods.Common.Warheads;
using OpenRA.Mods.RA2.Content;
using OpenRA.Traits;

namespace OpenRA.Mods.RA2.Traits
{
	public sealed partial class RetailCampaignRuntime
	{
		void ExplodeAtRetailWaypoint(string warheadIndex, int waypoint)
		{
			var cell = WaypointCell(waypoint);
			if (!cell.HasValue || !world.Map.Contains(cell.Value))
				return;

			var name = int.TryParse(warheadIndex, out var index)
				? LegacyMapWarheadReference.Resolve(retailRulesIni, missionIni, index) : null;
			if (name == null)
			{
				ReportPresentationFallback(42, $"warhead={warheadIndex}; waypoint={waypoint}");
				return;
			}

			// Action 42 carries a warhead index and waypoint, but no damage field.
			ImpactRetailWarhead(name, world.Map.CenterOfCell(cell.Value), 100);
		}

		void StrikeWithRetailIonCannon(int waypoint)
		{
			if (WaypointCell(waypoint) is not { } cell || !world.Map.Contains(cell))
				return;

			var damage = int.TryParse(RetailRuleValue("General", "IonCannonDamage", "751"),
				NumberStyles.Integer, CultureInfo.InvariantCulture, out var value)
				? value : 751;
			var beam = RetailRuleValue("General", "IonBeam", "IONBEAM");
			var warhead = RetailRuleValue("General", "IonCannonWarhead", "IonCannonWH");
			var position = world.Map.CenterOfCell(cell);
			// The retail cannon applies damage on its first update after creation.
			world.AddFrameEndTask(w => w.Add(new DelayedAction(1, () =>
			{
				var blast = CreateRetailWarhead(warhead, damage, ionCannon: true);
				// Retail resolves a strike over a bridge at deck height before the ground impact.
				var bridge = world.WorldActor.TraitOrDefault<ElevatedBridgeLayer>();
				if (bridge != null && bridge.TryGetDeckCenter(cell, out var deck) && deck.Z > position.Z)
					ImpactRetailWarhead(blast, deck);
				ImpactRetailWarhead(blast, position);
				if (!TryPlayWaypointAnimation(beam, waypoint, fallbackSound: "ChronosphereMove"))
					ReportPresentationFallback(94, $"animation={beam}; waypoint={waypoint}");
			})));
		}

		string RetailRuleValue(string section, string key, string fallback)
			=> FindRetailRuleValue(missionIni, section, key) ?? FindRetailRuleValue(retailRulesIni, section, key) ?? fallback;

		static string FindRetailRuleValue(IniFile ini, string section, string key)
			=> ini?.GetSection(section, true).FirstOrDefault(entry => entry.Key.Equals(key, StringComparison.OrdinalIgnoreCase)).Value;

		void ImpactRetailWarhead(string name, WPos position, int damage)
			=> ImpactRetailWarhead(CreateRetailWarhead(name, damage), position);

		SpreadDamageWarhead CreateRetailWarhead(string name, int damage, bool ionCannon = false)
		{
			string Get(string key, string fallback) => RetailRuleValue(name, key, fallback);

			decimal Number(string value, decimal fallback) =>
				decimal.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed) ? parsed : fallback;

			var defaultRadius = ionCannon ? 2m : 0.5m;
			var defaultEdge = ionCannon ? 0.5m : 1m;
			var radius = (int)(Math.Clamp(Number(Get("CellSpread", ""), defaultRadius), 0.001m, 64) * 1024);
			var edge = (int)(Math.Clamp(Number(Get("PercentAtMax", ""), defaultEdge), 0, 1) * 100);
			var armors = new[] { "None", "Flak", "Plate", "Light", "Medium", "Heavy", "Wood", "Steel", "Concrete", "Drone", "Rocket" };
			var verses = Get("Verses", "").Split(',');
			var damageTypes = Get("InfDeath", ionCannon ? "5" : "0") switch
			{
				"3" => "ExplosionDeath",
				"4" => "FlameDeath",
				"5" when ionCannon => "ElectroDeath",
				_ => "DefaultDeath",
			};
			var proneDamage = Number(Get("ProneDamage", "").TrimEnd('%'), -1);
			if (proneDamage is 50 or 70 or 100 or 300)
				damageTypes += FormattableString.Invariant($", Prone{(int)proneDamage}Percent");

			var blast = FieldLoader.Load<SpreadDamageWarhead>(new MiniYaml(null, new[]
			{
				new MiniYamlNode("Damage", damage.ToString(CultureInfo.InvariantCulture)),
				new MiniYamlNode("DamageTypes", damageTypes),
				new MiniYamlNode("Range", FormattableString.Invariant($"0, {radius}, {radius + 1}")),
				new MiniYamlNode("Falloff", FormattableString.Invariant($"100, {edge}, 0")),
				new MiniYamlNode("Versus", new MiniYaml(null, armors.Select((armor, i) =>
					new MiniYamlNode(armor, ((int)Math.Clamp(Number(verses.ElementAtOrDefault(i)?.Trim().TrimEnd('%'), 100), 0, 10000))
						.ToString(CultureInfo.InvariantCulture))))),
			}));
			((IRulesetLoaded<WeaponInfo>)blast).RulesetLoaded(world.Map.Rules, null);
			return blast;
		}

		void ImpactRetailWarhead(SpreadDamageWarhead blast, WPos position)
			=> blast.DoImpact(Target.FromPos(position), new WarheadArgs { SourceActor = world.WorldActor, ImpactPosition = position });
	}
}

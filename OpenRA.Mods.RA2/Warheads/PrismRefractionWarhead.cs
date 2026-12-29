using System;
using System.Linq;
using OpenRA.GameRules;
using OpenRA.Mods.Common.Warheads;
using OpenRA.Traits;

namespace OpenRA.Mods.RA2.Warheads
{
	[Desc("Fires bounded prism fragments from an impact at nearby hostile targets.")]
	public sealed class PrismRefractionWarhead : Warhead, IRulesetLoaded<WeaponInfo>
	{
		[WeaponReference, FieldLoader.Require]
		public readonly string Weapon;
		public readonly int Count = 5;
		WeaponInfo fragment;

		public void RulesetLoaded(Ruleset rules, WeaponInfo info)
		{
			if (Count < 1 || Count > 8 || !rules.Weapons.TryGetValue(Weapon.ToLowerInvariant(), out fragment) || fragment.Projectile == null || fragment.Range.Length <= 0 || fragment.Range.Length > 16 * 1024)
				throw new YamlException("Invalid bounded prism refraction weapon.");
			ValidateChain(rules, info, Array.Empty<WeaponInfo>());
		}

		static void ValidateChain(Ruleset rules, WeaponInfo weapon, WeaponInfo[] parents)
		{
			if (parents.Contains(weapon) || parents.Length > 2)
				throw new YamlException("Prism refraction chains must terminate within three weapons.");
			foreach (var branch in weapon.Warheads.OfType<PrismRefractionWarhead>())
			{
				if (!rules.Weapons.TryGetValue(branch.Weapon.ToLowerInvariant(), out var next))
					throw new YamlException("Missing prism fragment weapon: " + branch.Weapon);
				ValidateChain(rules, next, parents.Append(weapon).ToArray());
			}
		}

		public override void DoImpact(in Target target, WarheadArgs args)
		{
			var firedBy = args.SourceActor;
			if (firedBy == null) return;
			var world = firedBy.World;
			var origin = args.ImpactPosition;
			var primary = args.WeaponTarget.Actor;
			// Snapshot before frame-end effects. Stable ordering keeps multiplayer deterministic.
			var victims = world.FindActorsInCircle(origin, fragment.Range)
				.Where(a => a != primary && a != firedBy && a.IsInWorld && !a.IsDead &&
					(!args.Source.HasValue || a.CenterPosition != args.Source.Value) &&
					IsValidAgainst(a, firedBy) && fragment.IsValidAgainst(a, firedBy) && Target.FromActor(a).IsValidFor(firedBy))
				.OrderBy(a => (a.CenterPosition - origin).HorizontalLengthSquared).ThenBy(a => a.ActorID).Take(Count).ToArray();
			foreach (var victim in victims)
			{
				var endpoint = victim.CenterPosition;
				var facing = (endpoint - origin).Yaw;
				var projectile = fragment.Projectile.Create(new ProjectileArgs
				{
					Weapon = fragment, SourceActor = firedBy, Source = origin, CurrentSource = () => origin,
					PassiveTarget = endpoint, GuidedTarget = Target.FromActor(victim), Facing = facing,
					CurrentMuzzleFacing = () => facing, DamageModifiers = args.DamageModifiers,
					InaccuracyModifiers = Array.Empty<int>(), RangeModifiers = Array.Empty<int>()
				});
				if (projectile != null) world.AddFrameEndTask(w => w.Add(projectile));
			}
		}
	}
}

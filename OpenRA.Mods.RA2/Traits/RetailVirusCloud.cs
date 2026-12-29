using System;
using System.Collections.Generic;
using OpenRA.GameRules;
using OpenRA.Mods.Common;
using OpenRA.Primitives;
using OpenRA.Mods.Common.Effects;
using OpenRA.Mods.Common.Traits;
using OpenRA.Mods.Common.Traits.Render;
using OpenRA.Traits;

namespace OpenRA.Mods.RA2.Traits
{
	// Retail rulesmd.ini VirusCloud1 -> VirusCloudD1. All timing is simulation ticks,
	// never render frames: high-refresh clients must not apply more poison damage.
	public static class RetailVirusCloudTiming
	{
		public const int ParticleCount = 3;
		public const int ActiveTicks = 1000;
		public const int FadeTicks = 50;
		public const int DamageInterval = 30;
		public const int FadeDamageInterval = 60;
		public static bool Expired(int age) => age >= ActiveTicks + FadeTicks;
		public static bool Damages(int age) => age > 0 && age < ActiveTicks
			? age % DamageInterval == 0
			: age > ActiveTicks && !Expired(age) && (age - ActiveTicks) % FadeDamageInterval == 0;
		public static int Frame(int age) => age < ActiveTicks ? age / 4 % 20 : (age - ActiveTicks) / 4 % 20;
	}

	[Desc("Retail virus infantry death animation and three poison particles; only lethal virus damage triggers it.")]
	public class SpawnVirusCloudOnDeathInfo : TraitInfo
	{
		[ActorReference] public readonly string Actor = "viruscloud";
		public override object Create(ActorInitializer init) => new SpawnVirusCloudOnDeath(this);
	}

	public class SpawnVirusCloudOnDeath : INotifyKilled
	{
		readonly SpawnVirusCloudOnDeathInfo info;
		public SpawnVirusCloudOnDeath(SpawnVirusCloudOnDeathInfo info) { this.info = info; }
		void INotifyKilled.Killed(Actor self, AttackInfo e)
		{
			if (!self.IsInWorld || !e.Damage.DamageTypes.Contains("VirusDeath"))
				return;

			var position = self.CenterPosition;
			var owner = e.Attacker?.Owner ?? self.Owner;
			self.World.AddFrameEndTask(w =>
			{
				w.Add(new SpriteEffect(position, w, "viruscloud", "death", "effect"));
				Game.Sound.Play(SoundType.World, new[] { "gvirexpa.wav", "gvirexpb.wav" }, w, position, volumeModifier: 0.6f);
				for (var i = 0; i < RetailVirusCloudTiming.ParticleCount; i++)
				{
					// A small deterministic spread separates the three particles. No wind drift
					// (retail WindEffect=0). SharedRandom preserves multiplayer determinism.
					var p = position + new WVec(w.SharedRandom.Next(-128, 129), w.SharedRandom.Next(-128, 129), 0);
					w.CreateActor(info.Actor, new TypeDictionary
					{
						new OwnerInit(owner), new LocationInit(w.Map.CellContaining(p)), new CenterPositionInit(p)
					});
				}
			});
		}
	}

	// Unlike Immobile (which snaps to cell centers), particles retain their precise
	// subcell spawn positions and do not reserve a cell. ScreenMap registration is
	// still required so the renderer can discover the hazard.
	public class VirusCloudPositionInfo : TraitInfo, IOccupySpaceInfo
	{
		public bool SharesCell => false;
		public IReadOnlyDictionary<CPos, SubCell> OccupiedCells(ActorInfo info, CPos location, SubCell subCell = SubCell.Any)
			=> new Dictionary<CPos, SubCell>();
		public override object Create(ActorInitializer init) => new VirusCloudPosition(init);
	}

	public class VirusCloudPosition : IOccupySpace, ISync, INotifyAddedToWorld, INotifyRemovedFromWorld
	{
		[Sync] public CPos TopLeft { get; }
		[Sync] public WPos CenterPosition { get; }
		public VirusCloudPosition(ActorInitializer init)
		{
			TopLeft = init.GetValue<LocationInit, CPos>();
			CenterPosition = init.GetValue<CenterPositionInit, WPos>();
		}
		public (CPos, SubCell)[] OccupiedCells() => Array.Empty<(CPos, SubCell)>();
		void INotifyAddedToWorld.AddedToWorld(Actor self) => self.World.AddToMaps(self, this);
		void INotifyRemovedFromWorld.RemovedFromWorld(Actor self) => self.World.RemoveFromMaps(self, this);
	}

	[Desc("Finite retail virus particle, including its dissipation stage and simulation-clock damage.")]
	public class RetailVirusCloudInfo : TraitInfo, Requires<WithSpriteBodyInfo>, IRulesetLoaded
	{
		[WeaponReference] public readonly string Weapon = "VirusGas";
		public WeaponInfo WeaponInfo { get; private set; }
		public void RulesetLoaded(Ruleset rules, ActorInfo ai) { WeaponInfo = rules.Weapons[Weapon.ToLowerInvariant()]; }
		public override object Create(ActorInitializer init) => new RetailVirusCloud(this);
	}

	public class RetailVirusCloud : ITick, INotifyCreated, ISync
	{
		readonly RetailVirusCloudInfo info;
		[Sync] int age;
		WithSpriteBody body;
		public RetailVirusCloud(RetailVirusCloudInfo info) { this.info = info; }
		void INotifyCreated.Created(Actor self)
		{
			body = self.Trait<WithSpriteBody>();
			// Set after conditional sprite initialization, keeping the animation on the simulation clock.
			self.World.AddFrameEndTask(w =>
			{
				if (!self.Disposed)
					body.DefaultAnimation.PlayFetchIndex("idle", () => RetailVirusCloudTiming.Frame(age));
			});
		}

		void ITick.Tick(Actor self)
		{
			age++;
			if (RetailVirusCloudTiming.Expired(age))
			{
				self.World.AddFrameEndTask(w => self.Dispose());
				return;
			}

			if (age == RetailVirusCloudTiming.ActiveTicks)
				body.DefaultAnimation.PlayFetchIndex("fade", () => RetailVirusCloudTiming.Frame(age));

			if (RetailVirusCloudTiming.Damages(age))
				info.WeaponInfo.Impact(Target.FromPos(self.CenterPosition), self);
		}
	}

	[Desc("Immune to poison clouds, but not to the virus sniper's bullet.")]
	public class VirusPoisonImmuneInfo : TraitInfo
	{
		public override object Create(ActorInitializer init) => new VirusPoisonImmune();
	}

	public class VirusPoisonImmune : IDamageModifier
	{
		int IDamageModifier.GetDamageModifier(Actor attacker, Damage damage) => damage.DamageTypes.Contains("Poison") ? 0 : 100;
	}
}

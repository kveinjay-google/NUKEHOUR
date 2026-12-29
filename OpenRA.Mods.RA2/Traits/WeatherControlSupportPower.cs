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

using System.Collections.Generic;
using System.Linq;
using OpenRA.Effects;
using OpenRA.GameRules;
using OpenRA.Graphics;
using OpenRA.Mods.Common.Traits;
using OpenRA.Traits;

namespace OpenRA.Mods.RA2.Traits.SupportPowers
{
	public class WeatherControlSupportPowerInfo : SupportPowerInfo, IRulesetLoaded
	{
		[WeaponReference]
		[FieldLoader.Require]
		[Desc("What weapon will attack the target in range?")]
		public readonly string Weapon = null;

		[Desc("Corresponds to `Type` from `WeatherEffectPaletteEffect` on the world actor.")]
		public readonly string PaletteEffectType = null;

		[Desc("Active duration during the time clouds can spawn.")]
		public readonly int Duration = 180;

		[Desc("Delay before the storm starts, in ticks.")]
		public readonly int Deferment = 0;

		[Desc("Delay between direct hits.")]
		public readonly int HitDelay = 10;

		[Desc("Delay between random cloud spawning.")]
		public readonly int ScatterDelay = 5;

		[Desc("Amount of random clouds spawned.")]
		public readonly int ScatterCount = 1;

		[Desc("Spawn offset interval for the clouds relative to the target in X direction.")]
		public int2 OffsetsX = new(-5120, 5120);

		[Desc("Spawn offset interval for the clouds relative to the target in Y direction.")]
		public int2 OffsetsY = new(-5120, 5120);

		public override object Create(ActorInitializer init)
		{
			return new WeatherControlSupportPower(init.Self, this);
		}

		public WeaponInfo WeaponInfo { get; private set; }

		public override void RulesetLoaded(Ruleset rules, ActorInfo ai)
		{
			var weaponToLower = (Weapon ?? string.Empty).ToLowerInvariant();
			if (!rules.Weapons.TryGetValue(weaponToLower, out var weapon))
				throw new YamlException($"Weapons Ruleset does not contain an entry '{weaponToLower}'");

			WeaponInfo = weapon;

			base.RulesetLoaded(rules, ai);
		}
	}

	public class WeatherControlSupportPower : SupportPower, ITick
	{
		readonly WeatherControlSupportPowerInfo info;

		[Sync] int deferment;
		[Sync] int hitDelay;
		[Sync] int scatterDelay;
		[Sync] int duration;
		[Sync] bool launched;
		[Sync] WPos targetPos;

		public WeatherControlSupportPower(Actor self, WeatherControlSupportPowerInfo info)
			: base(self, info)
		{
			this.info = info;
			hitDelay = info.HitDelay;
			scatterDelay = info.ScatterDelay;
		}

		WVec RandomOffset(World world)
		{
			var x = world.SharedRandom.Next(info.OffsetsX.X, info.OffsetsX.Y);
			var y = world.SharedRandom.Next(info.OffsetsY.X, info.OffsetsY.Y);
			return new WVec(x, y, 0);
		}

		public override void Activate(Actor self, Order order, SupportPowerManager manager)
		{
			base.Activate(self, order, manager);

			var position = order.Target.CenterPosition;

			self.World.AddFrameEndTask(w =>
			{
				PlayLaunchSounds();
				if (w.WorldActor.TraitOrDefault<RetailCampaignRuntime>() is { } campaign)
				{
					campaign.LaunchCampaignWeatherPower(self, position, info);
					return;
				}

				targetPos = position;
				// Script-granted powers are not registered in the actor trait tick list.
				if (!launched && self == self.Owner.PlayerActor)
					w.Add(new StandaloneStorm(self, this));

				launched = true;
				duration = info.Duration;
				deferment = info.Deferment;
				hitDelay = info.HitDelay;
				scatterDelay = info.ScatterDelay;

				if (!string.IsNullOrEmpty(info.PaletteEffectType))
				{
					var paletteEffects = w.WorldActor.TraitsImplementing<WeatherPaletteEffect>().Where(p => p.Info.Type == info.PaletteEffectType);
					foreach (var paletteEffect in paletteEffects)
						paletteEffect.Enable(-1);
				}
			});
		}

		void ITick.Tick(Actor self) => TickStorm(self);

		void TickStorm(Actor self)
		{
			if (!launched)
				return;

			if (deferment > 0)
			{
				deferment--;
				return;
			}

			if (--duration < 0)
			{
				launched = false;
				return;
			}

			if (--hitDelay < 0)
			{
				hitDelay = info.HitDelay;

				var warheadArgs = new WarheadArgs()
				{
					SourceActor = self
				};

				info.WeaponInfo.Impact(Target.FromPos(targetPos), warheadArgs);
			}

			if (--scatterDelay < 0)
			{
				scatterDelay = info.ScatterDelay;

				for (var i = 0; i < info.ScatterCount; i++)
				{
					var offset = RandomOffset(self.World);
					var newPos = targetPos + offset;
					var scatterTarget = Target.FromPos(newPos);

					var warheadArgs = new WarheadArgs()
					{
						SourceActor = self
					};

					info.WeaponInfo.Impact(scatterTarget, warheadArgs);
				}
			}

			if (info.WeaponInfo.Report != null && info.WeaponInfo.Report.Length != 0)
				Game.Sound.Play(SoundType.World, info.WeaponInfo.Report.Random(self.World.LocalRandom), targetPos);
		}

		sealed class StandaloneStorm : IEffect
		{
			readonly Actor source;
			readonly WeatherControlSupportPower power;

			public StandaloneStorm(Actor source, WeatherControlSupportPower power)
			{
				this.source = source;
				this.power = power;
			}

			public void Tick(World world)
			{
				power.TickStorm(source);
				if (!power.launched)
					world.AddFrameEndTask(w => w.Remove(this));
			}

			public IEnumerable<IRenderable> Render(WorldRenderer r) => Enumerable.Empty<IRenderable>();
		}
	}
}

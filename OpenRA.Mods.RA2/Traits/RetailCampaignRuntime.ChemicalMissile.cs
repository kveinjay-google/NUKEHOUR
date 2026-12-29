using System;
using System.Collections.Generic;
using System.Globalization;
using OpenRA.Effects;
using OpenRA.Graphics;
using OpenRA.Mods.Cnc.Graphics;
using OpenRA.Mods.Cnc.Traits;
using OpenRA.Mods.Common.Traits;
using OpenRA.Mods.Common.Warheads;
using OpenRA.Mods.RA2.Missions;
using OpenRA.Traits;

namespace OpenRA.Mods.RA2.Traits
{
	public sealed partial class RetailCampaignRuntime
	{
		void LaunchRetailChemicalMissile(int waypoint)
		{
			if (ChemicalMissileEndpoints(waypoint) is not { } endpoints)
				return;

			var speed = ReadChemicalMissileInt("ChemLauncher", "Speed", 30, 1, 255);
			var turnRate = ReadChemicalMissileInt("ChemMissile", "ROT", 4, 0, 127);
			world.AddFrameEndTask(w => w.Add(new ChemicalMissileFlight(this, endpoints.Launch, endpoints.Target, speed, (byte)turnRate)));
		}

		int ReadChemicalMissileInt(string section, string key, int fallback, int min, int max) =>
			int.TryParse(RetailRuleValue(section, key, ""), NumberStyles.Integer, CultureInfo.InvariantCulture, out var value)
				? Math.Clamp(value, min, max) : fallback;

		sealed class ChemicalMissileFlight : IEffect
		{
			const int MaximumFlightTicks = 8192;
			const int UnitsPerSubcell = 4;
			static readonly WRot VoxelCamera = new(WAngle.Zero, new WAngle(85 - 256), new WAngle(256));
			static readonly WRot VoxelLight = new(WAngle.Zero, WAngle.FromDegrees(40), WAngle.FromDegrees(240));
			static readonly float[] VoxelAmbient = { 0.6f, 0.6f, 0.6f };
			static readonly float[] VoxelDiffuse = { 0.4f, 0.4f, 0.4f };
			readonly RetailCampaignRuntime runtime;
			readonly RetailChemicalMissileFuse fuse;
			readonly WPos target;
			readonly int maximumSpeed;
			readonly byte turnRate;
			readonly ModelRenderer modelRenderer;
			readonly ModelAnimation[] modelComponents;
			WPos position;
			int age;
			int speed;
			ushort heading = 16384;
			ushort pitch;

			public ChemicalMissileFlight(RetailCampaignRuntime runtime, WPos launch, WPos target, int speed, byte turnRate)
			{
				this.runtime = runtime;
				position = launch;
				this.target = target;
				maximumSpeed = speed * UnitsPerSubcell;
				this.turnRate = turnRate;
				fuse = new RetailChemicalMissileFuse(launch, target, armDelay: 0);
				if (runtime.world.WorldActor.TraitOrDefault<ModelRenderer>() is { } renderer &&
					renderer.ModelCache.HasModelSequence("mislchem", "idle"))
				{
					modelRenderer = renderer;
					modelComponents = new[] { new ModelAnimation(renderer.ModelCache.GetModelSequence("mislchem", "idle"),
						null, ModelRotation, null, () => 0, true) };
				}
			}

			WRot ModelRotation() => new(new WAngle(pitch >> 6), WAngle.Zero, new WAngle(-(heading >> 6) - 256));

			public void Tick(World world)
			{
				age++;
				if (fuse.ShouldDetonate(position, age))
				{
					var detonation = position;
					world.AddFrameEndTask(w =>
					{
						w.Remove(this);
						runtime.ImpactRetailChemicalMissile(detonation);
					});
					return;
				}

				if (age >= MaximumFlightTicks)
				{
					world.AddFrameEndTask(w => w.Remove(this));
					return;
				}

				// Advance the deterministic flight in world units. The original's
				// speed oscillation is separate from the turn and fuse calculations.
				var aim = target - position;
				heading = RetailChemicalMissileSteering.TurnToward(heading,
					(ushort)(WAngle.ArcTan(aim.Y, aim.X).Angle << 6), turnRate, false);
				pitch = RetailChemicalMissileSteering.TurnToward(pitch,
					(ushort)(WAngle.ArcTan(aim.Z, aim.HorizontalLength).Angle << 6), turnRate, false);

				speed = Math.Min(speed + 3 * UnitsPerSubcell, maximumSpeed);
				var yawAngle = new WAngle(heading >> 6);
				var pitchAngle = new WAngle(pitch >> 6);
				var horizontal = speed * pitchAngle.Cos() / 1024;
				position += new WVec(horizontal * yawAngle.Cos() / 1024,
					horizontal * yawAngle.Sin() / 1024, speed * pitchAngle.Sin() / 1024);
			}

			public IEnumerable<IRenderable> Render(WorldRenderer renderer)
			{
				if (modelComponents == null || renderer.World.FogObscures(position))
					yield break;

				yield return new ModelRenderable(modelRenderer, modelComponents, position, 0, VoxelCamera, 12,
					VoxelLight, VoxelAmbient, VoxelDiffuse, renderer.Palette("player"), renderer.Palette("ts-normals"), renderer.Palette("shadow"));
			}
		}

		// Called at the projectile's actual detonation position, which can differ
		// from the waypoint when the proximity fuse detects an overshoot.
		void ImpactRetailChemicalMissile(WPos position)
		{
			var warhead = RetailRuleValue("ChemLauncher", "Warhead", "Gas").Trim();
			var damage = int.TryParse(RetailRuleValue("ChemLauncher", "Damage", "100"),
				NumberStyles.Integer, CultureInfo.InvariantCulture, out var amount) ? amount : 100;
			var blast = CreateRetailWarhead(warhead, damage);
			var active = CreateRetailWarhead(RetailRuleValue("GasCloud1", "Warhead", "Gas").Trim(), 5);
			var dissipating = CreateRetailWarhead(RetailRuleValue("GasCloudD1", "Warhead", "Gas").Trim(), 10);
			RetailChemicalMissileCluster.Detonate(position, world.SharedRandom, impact =>
			{
				ImpactRetailWarhead(blast, impact);
				world.AddFrameEndTask(w => w.Add(new ChemicalGasCloud(this, impact, active, dissipating)));
				return true;
			});
		}

		sealed class ChemicalGasCloud : IEffect
		{
			const int ActiveTicks = 1000;
			const int FadeTicks = 50;
			const int DamageInterval = 60;
			const int FrameAdvance = 4;
			readonly RetailCampaignRuntime runtime;
			readonly WPos position;
			readonly SpreadDamageWarhead active;
			readonly SpreadDamageWarhead dissipating;
			readonly Animation animation;
			int age;

			public ChemicalGasCloud(RetailCampaignRuntime runtime, WPos position,
				SpreadDamageWarhead active, SpreadDamageWarhead dissipating)
			{
				this.runtime = runtime;
				this.position = position;
				this.active = active;
				this.dissipating = dissipating;
				const string image = "retail-chemical-cloud";
				if (runtime.world.Map.Sequences.HasImage(image) && runtime.world.Map.Sequences.HasSequence(image, "idle"))
				{
					animation = new Animation(runtime.world, image);
					animation.PlayFetchIndex("idle", () =>
					{
						var frame = age < ActiveTicks ? age / FrameAdvance % 28 : (age - ActiveTicks) / FrameAdvance;
						return Math.Min(frame, animation.CurrentSequence.Length - 1);
					});
				}
			}

			public void Tick(World world)
			{
				if (++age >= ActiveTicks + FadeTicks)
					world.AddFrameEndTask(w => w.Remove(this));
				else if (age % DamageInterval == 0)
					runtime.ImpactRetailWarhead(age < ActiveTicks ? active : dissipating, position);
			}

			public IEnumerable<IRenderable> Render(WorldRenderer renderer)
			{
				if (animation == null || renderer.World.FogObscures(position))
					yield break;

				foreach (var renderable in animation.Render(position, renderer.Palette("effect")))
					yield return renderable is SpriteRenderable sprite ? sprite.WithAlpha(0.5f) : renderable;
			}
		}

		(WPos Launch, WPos Target)? ChemicalMissileEndpoints(int waypoint)
		{
			if (WaypointCell(waypoint) is not { } targetCell || !world.Map.Contains(targetCell) ||
				Ra2MissionMapCoordinates.ChemicalMissileLaunchCell(missionIni, waypoint) is not { } launchCell)
				return null;

			var map = world.Map;
			var launchTile = Ra2MissionMapCoordinates.ToMapPosition(launchCell.X, launchCell.Y, retailMapSize);
			var launch = map.CenterOfCell(launchTile.ToCPos(map));
			var target = map.CenterOfCell(targetCell);
			var bridge = world.WorldActor.TraitOrDefault<ElevatedBridgeLayer>();
			if (bridge != null && bridge.TryGetDeckCenter(targetCell, out var deck))
				target = new WPos(target.X, target.Y, Math.Max(target.Z, deck.Z));

			return (new WPos(launch.X, launch.Y, 0), target);
		}
	}
}

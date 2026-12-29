using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using OpenRA.Effects;
using OpenRA.GameRules;
using OpenRA.Graphics;
using OpenRA.Mods.Cnc.Graphics;
using OpenRA.Mods.Cnc.Traits;
using OpenRA.Mods.Common.Effects;
using OpenRA.Mods.Common.Traits;
using OpenRA.Mods.Common.Warheads;
using OpenRA.Mods.RA2.Content;
using OpenRA.Traits;

namespace OpenRA.Mods.RA2.Traits
{
	public sealed partial class RetailCampaignRuntime
	{
		void StartRetailVoxelMeteor(string reference, int waypoint)
		{
			var name = LegacyMapPresentation.VoxelAnimationName(retailRulesIni, reference, missionIni);
			if (name == null || !IsIniTrue(RetailRuleValue(name, "IsMeteor", "no").Trim()) ||
				WaypointCell(waypoint) is not { } cell || !world.Map.Contains(cell))
				return;

			var random = world.SharedRandom;
			var duration = (int)VoxelMeteorNumber(name, "Duration", 70, 1, 179);
			var lead = Math.Max(1, duration - random.Next(20));
			var horizontalLimit = (int)VoxelMeteorNumber(name, "MaxXYVel", 100, 0, 1024);
			var minimumZ = (int)VoxelMeteorNumber(name, "MinZVel", -100, -1024, -1);
			var maximumZ = (int)VoxelMeteorNumber(name, "MaxZVel", minimumZ, minimumZ, -1);
			var step = new WVec(4 * random.Next(-horizontalLimit, horizontalLimit + 1),
				4 * random.Next(-horizontalLimit, horizontalLimit + 1), 4 * random.Next(minimumZ, maximumZ + 1));
			var center = world.Map.CenterOfCell(cell);
			var target = new WPos(center.X, center.Y, MeteorSurfaceHeight(center, cell));
			var position = target - new WVec(step.X * lead, step.Y * lead, step.Z * lead);
			var warhead = RetailRuleValue(name, "Warhead", "Meteorite").Trim();
			var damage = (int)VoxelMeteorNumber(name, "Damage", 500, 0, 5000000);
			var radius = 4 * (int)VoxelMeteorNumber(name, "DamageRadius", 300, 0, 16384);
			var expiryName = RetailRuleValue(name, "ExpireAnim", "").Trim().ToLowerInvariant();
			var expiry = LegacyMapPresentation.AnimationSequence(world.Map.Sequences, expiryName);
			var blast = CreateRetailWarhead(warhead, damage);
			world.AddFrameEndTask(w => w.Add(new RetailMeteor(this, position, (step.X, step.Y, step.Z),
				null, expiry, null, 1, blast, radius, onImpact: impact => SpawnRetailVoxelMeteorDebris(name, impact), voxelType: name)));
		}

		decimal VoxelMeteorNumber(string animation, string key, int fallback, int minimum, int maximum) =>
			ParseMeteorNumber(RetailRuleValue(animation, key, ""), fallback, minimum, maximum);

		void SpawnRetailVoxelMeteorDebris(string parent, WPos impact)
		{
			var name = RetailRuleValue(parent, "Spawns", "").Trim();
			if (string.IsNullOrEmpty(name) || name.Equals("none", StringComparison.OrdinalIgnoreCase) || name == "<none>")
				return;

			var count = (int)VoxelMeteorNumber(parent, "SpawnCount", 0, 0, 64);
			var horizontal = (int)VoxelMeteorNumber(name, "MaxXYVel", 18, 0, 1024);
			var minZ = (int)VoxelMeteorNumber(name, "MinZVel", 40, 1, 128);
			var maxZ = (int)VoxelMeteorNumber(name, "MaxZVel", minZ, minZ, 128);
			var damage = (int)VoxelMeteorNumber(name, "Damage", 20, 0, 5000000);
			var radius = 4 * (int)VoxelMeteorNumber(name, "DamageRadius", 100, 0, 16384);
			var blast = CreateRetailWarhead(RetailRuleValue(name, "Warhead", "TankOGas").Trim(), damage);
			var expiry = LegacyMapPresentation.AnimationSequence(world.Map.Sequences,
				RetailRuleValue(name, "ExpireAnim", "").Trim().ToLowerInvariant());
			var random = world.SharedRandom;
			for (var i = 0; i < count; i++)
			{
				var step = (4m * random.Next(-horizontal, horizontal + 1),
					4m * random.Next(-horizontal, horizontal + 1), 4m * random.Next(minZ, maxZ + 1));
				var fragment = new RetailMeteor(this, impact, step, null, expiry, null, 1, blast, radius, gravity: 5.6m, voxelType: name);
				world.AddFrameEndTask(w => w.Add(fragment));
			}
		}

		void StartRetailMeteorShower(int size, int waypoint)
		{
			if (size is < 0 or > 3 || WaypointCell(waypoint) is not { } cell || !world.Map.Contains(cell))
				return;

			var small = LegacyMapPresentation.AnimationSequence(world.Map.Sequences, "metsmall");
			var large = LegacyMapPresentation.AnimationSequence(world.Map.Sequences, "metlarge");
			if (small == null || large == null)
				ReportPresentationFallback(58, "METSMALL or METLARGE sequence unavailable");

			var random = world.SharedRandom;
			var count = (size switch { 0 => 1, 1 => 5, 2 => 9, _ => 15 }) + random.Next(3);
			var center = world.Map.CenterOfCell(cell);
			var spread = 70 * count;
			int Offset()
			{
				var draw = random.Next();
				return 4 * ((draw >> 1) % spread) * ((draw & 1) == 0 ? 1 : -1);
			}

			for (var i = 0; i < count; i++)
			{
				var target = center + new WVec(Offset(), Offset(), 0);
				var isSmall = random.Next(2) == 0;
				var name = isSmall ? "metsmall" : "metlarge";
				var sequence = isSmall ? small : large;
				var targetCell = world.Map.CellContaining(target);
				if (!world.Map.Contains(targetCell))
					continue;

				target = new WPos(target.X, target.Y, MeteorSurfaceHeight(target, targetCell));

				var limit = MeteorArtNumber(name, "MaxXYVel", 100, 0, 1024);
				var divisor = (int)(2 * limit);
				var firstAxisDraw = random.Next();
				var secondAxisDraw = random.Next();
				var vx = divisor == 0 ? 0 : firstAxisDraw % divisor - limit;
				var vy = divisor == 0 ? 0 : secondAxisDraw % divisor - limit;
				if (vy < -vx)
					vy = -vy;

				var vz = MeteorArtNumber(name, "MinZVel", -50, -1024, -1);
				var lead = 70 - random.Next(20);
				var position = new WPos(
					(int)(target.X - 4 * lead * vx),
					(int)(target.Y - 4 * lead * vy),
					(int)(target.Z - 4 * lead * vz));
				// Sprite meteors restore the gravity subtraction after each motion update.
				var step = (X: 4 * vx, Y: 4 * vy, Z: 4 * (vz - 1.4m));
				var warhead = LegacyMapPresentation.AnimationArtValue(missionIni, retailArtIni, name, "Warhead", "Meteorite");
				var blast = CreateRetailWarhead(warhead, (int)MeteorArtNumber(name, "Damage", 5000000, 0, 5000000));
				var damageRadius = (int)MeteorArtNumber(name, "DamageRadius", 300, 0, 16384) * 4;
				var effects = LegacyMapPresentation.MeteorShowerEffects(missionIni, retailArtIni, name);
				var expiry = LegacyMapPresentation.AnimationSequence(world.Map.Sequences, effects.Expiry);
				var trail = LegacyMapPresentation.AnimationSequence(world.Map.Sequences, effects.Trail);
				// The original art.ini key is spelled TrailerSeperation.
				var trailInterval = (int)MeteorArtNumber(name, "TrailerSeperation", 1, 1, 180);
				world.AddFrameEndTask(w => w.Add(new RetailMeteor(this, position, step, sequence, expiry, trail, trailInterval, blast, damageRadius,
					onImpact: impact => SpawnRetailMeteorDebris(name, impact))));
			}
		}

		decimal MeteorArtNumber(string animation, string key, int fallback, int minimum, int maximum) =>
			ParseMeteorNumber(LegacyMapPresentation.AnimationArtValue(missionIni, retailArtIni, animation, key, ""),
				fallback, minimum, maximum);

		static decimal ParseMeteorNumber(string value, int fallback, int minimum, int maximum) =>
			decimal.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var number)
				? Math.Clamp(number, minimum, maximum) : fallback;

		void SpawnRetailMeteorDebris(string parent, WPos position)
		{
			var name = LegacyMapPresentation.MeteorDebrisName(missionIni, retailArtIni, parent);
			if (string.IsNullOrEmpty(name) || name is "none" or "<none>")
				return;

			var sequence = LegacyMapPresentation.AnimationSequence(world.Map.Sequences, name);
			var count = (int)MeteorArtNumber(parent, "SpawnCount", parent == "metsmall" ? 7 : 5, 0, 64);
			var horizontalLimit = (int)(2 * MeteorArtNumber(name, "MaxXYVel", 18, 0, 1024));
			var verticalVelocity = 4 * MeteorArtNumber(name, "MinZVel", 40, 1, 128);
			var damage = (int)MeteorArtNumber(name, "Damage", 40, 0, 5000000);
			var radius = 4 * (int)MeteorArtNumber(name, "DamageRadius", 100, 0, 16384);
			var warhead = LegacyMapPresentation.AnimationArtValue(missionIni, retailArtIni, name, "Warhead", "TankOGas");
			var expiryName = LegacyMapPresentation.AnimationArtValue(missionIni, retailArtIni, name, "ExpireAnim", "TWLT070");
			var expiry = LegacyMapPresentation.AnimationSequence(world.Map.Sequences, expiryName.Trim().ToLowerInvariant());
			var blast = CreateRetailWarhead(warhead, damage);
			var random = world.SharedRandom;
			for (var i = 0; i < count; i++)
			{
				var x = 4m * (random.Next(horizontalLimit) - horizontalLimit / 2m);
				var y = 4m * (random.Next(horizontalLimit) - horizontalLimit / 2m);
				var fragment = new RetailMeteor(this, position, (x, y, verticalVelocity), sequence, expiry,
					null, 1, blast, radius, gravity: 5.6m);
				world.AddFrameEndTask(w => w.Add(fragment));
			}
		}

		int MeteorGroundHeight(WPos position) => position.Z - world.Map.DistanceAboveTerrain(position).Length;

		int MeteorSurfaceHeight(WPos position, CPos cell)
		{
			var ground = MeteorGroundHeight(position);
			var bridge = world.WorldActor.TraitOrDefault<ElevatedBridgeLayer>();
			return bridge != null && bridge.TryGetDeckCenter(cell, out var deck) ? Math.Max(ground, deck.Z) : ground;
		}

		sealed class RetailMeteor : IEffect
		{
			const int MaximumFlightTicks = 180;
			static readonly WRot VoxelCamera = new(WAngle.Zero, new WAngle(85 - 256), new WAngle(256));
			static readonly WRot VoxelLight = new(WAngle.Zero, new WAngle(256) - WAngle.FromDegrees(50), WAngle.FromDegrees(240));
			static readonly float[] VoxelAmbient = { 0.6f, 0.6f, 0.6f };
			static readonly float[] VoxelDiffuse = { 0.4f, 0.4f, 0.4f };

			readonly RetailCampaignRuntime runtime;
			readonly decimal gravity;
			readonly Action<WPos> onImpact;
			(decimal X, decimal Y, decimal Z) step;
			readonly Animation animation;
			readonly ModelRenderer voxelRenderer;
			readonly ModelAnimation[] voxelComponents;
			readonly (string Image, string Sequence)? expiry;
			readonly (string Image, string Sequence)? trail;
			readonly int trailInterval;
			readonly SpreadDamageWarhead blast;
			readonly int damageRadius;
			WPos position;
			int remaining = MaximumFlightTicks;

			public RetailMeteor(RetailCampaignRuntime runtime, WPos position, (decimal X, decimal Y, decimal Z) step,
				(string Image, string Sequence)? sequence, (string Image, string Sequence)? expiry,
				(string Image, string Sequence)? trail, int trailInterval, SpreadDamageWarhead blast, int damageRadius,
				decimal gravity = 0, Action<WPos> onImpact = null, string voxelType = null)
			{
				this.runtime = runtime;
				this.position = position;
				this.step = step;
				this.gravity = gravity;
				this.onImpact = onImpact;
				this.expiry = expiry;
				this.trail = trail;
				this.trailInterval = trailInterval;
				this.blast = blast;
				this.damageRadius = damageRadius;
				if (sequence is { } visual)
				{
					animation = new Animation(runtime.world, visual.Image);
					animation.PlayRepeating(visual.Sequence);
				}

				if (voxelType != null && runtime.world.WorldActor.TraitOrDefault<ModelRenderer>() is { } renderer)
				{
					var image = runtime.RetailRuleValue(voxelType, "Image", voxelType).Trim().ToLowerInvariant();
					if (renderer.ModelCache.HasModelSequence(image, "idle"))
					{
						voxelRenderer = renderer;
						var spin = (int)runtime.VoxelMeteorNumber(voxelType, "MinAngularVelocity", 12, 0, 360);
						WRot Rotation()
						{
							var angle = (MaximumFlightTicks - remaining) * spin;
							return new WRot(WAngle.FromDegrees(angle), WAngle.FromDegrees(angle / 2), WAngle.Zero);
						}

						voxelComponents = new[] { new ModelAnimation(renderer.ModelCache.GetModelSequence(image, "idle"), null, Rotation, null, () => 0, true) };
					}
				}
			}

			public void Tick(World world)
			{
				var previous = position;
				step.Z -= gravity;
				position = new WPos((int)(position.X + step.X), (int)(position.Y + step.Y), (int)(position.Z + step.Z));
				animation?.Tick(world.Timestep);
				var cell = world.Map.CellContaining(position);
				if (world.Map.Contains(cell))
				{
					var surface = runtime.MeteorGroundHeight(position);
					var bridge = world.WorldActor.TraitOrDefault<ElevatedBridgeLayer>();
					var impactCell = cell;
					// A meteor already below the deck continues toward the ground.
					if (bridge != null && bridge.TryGetDeckCenter(cell, out var deck) &&
						deck.Z > surface && previous.Z >= deck.Z && position.Z <= deck.Z && previous.Z > position.Z)
					{
						surface = deck.Z;
						impactCell = new CPos(cell.X, cell.Y, CustomMovementLayerType.ElevatedBridge);
					}

					if (position.Z <= surface)
					{
						var impact = new WPos(position.X, position.Y, surface);
						// YR checks the impacted cell's occupants with a horizontal Manhattan distance.
						foreach (var actor in world.ActorMap.GetActorsAt(impactCell).ToArray())
						{
							var offset = actor.CenterPosition - impact;
							if (Math.Abs(offset.X) + Math.Abs(offset.Y) <= damageRadius)
								blast.DoImpact(Target.FromActor(actor), new WarheadArgs
								{
									SourceActor = world.WorldActor,
									ImpactPosition = impact,
								});
						}
						onImpact?.Invoke(impact);
						world.AddFrameEndTask(w =>
						{
							w.Remove(this);
							if (expiry is { } effect)
								w.Add(new SpriteEffect(impact, w, effect.Image, effect.Sequence, "effect"));
						});
						return;
					}

					if (trail is { } smoke && (MaximumFlightTicks - remaining) % trailInterval == 0)
					{
						var trailPosition = position;
						world.AddFrameEndTask(w => w.Add(new SpriteEffect(trailPosition, w, smoke.Image, smoke.Sequence, "effect")));
					}
				}

				if (--remaining == 0)
					world.AddFrameEndTask(w => w.Remove(this));
			}

			public IEnumerable<IRenderable> Render(WorldRenderer renderer)
			{
				if (renderer.World.ShroudObscures(position))
					return SpriteRenderable.None;

				if (voxelComponents != null)
					return new[] { new ModelRenderable(voxelRenderer, voxelComponents, position, 0, VoxelCamera, 12,
						VoxelLight, VoxelAmbient, VoxelDiffuse, renderer.Palette("player"), renderer.Palette("ts-normals"), renderer.Palette("shadow")) };

				return animation == null ? SpriteRenderable.None : animation.Render(position, renderer.Palette("effect"));
			}
		}
	}
}

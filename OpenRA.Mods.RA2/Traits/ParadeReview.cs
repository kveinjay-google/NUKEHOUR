using System;
using System.Collections.Generic;
using System.Linq;
using OpenRA.Activities;
using OpenRA.Graphics;
using OpenRA.Mods.Common;
using OpenRA.Mods.Common.Activities;
using OpenRA.Mods.Common.Traits;
using OpenRA.Mods.Common.Traits.Render;
using OpenRA.Traits;
using OpenRA.Primitives;

namespace OpenRA.Mods.RA2.Traits
{
	// Map-only presentation: normal skirmish actors never use these traits.
	public sealed class ParadeInfantryBodyInfo : WithInfantryBodyInfo
	{
		public override object Create(ActorInitializer init) => new ParadeInfantryBody(init, this);
	}

	public sealed class ParadeInfantryBody : WithInfantryBody
	{
		public ParadeInfantryBody(ActorInitializer init, ParadeInfantryBodyInfo info) : base(init, info) { }

		public bool Cheer(Actor self)
		{
			if (self.Info.Name == "parade-yurix" || IsTraitDisabled || !self.IsIdle || !DefaultAnimation.HasSequence("cheer"))
				return false;

			state = AnimationState.Attacking;
			DefaultAnimation.PlayThen("cheer", () => PlayStandAnimation(self));
			return true;
		}
	}

	[TraitLocation(SystemActors.World)]
	public sealed class ParadeReviewInfo : TraitInfo, Requires<SpawnMapActorsInfo>, NotBefore<SpawnMapActorsInfo>
	{
		public readonly string InspectionActor = "InspectionCar";
		public readonly bool FollowInspection = true;
		public readonly CPos[] Route = Array.Empty<CPos>();
		public readonly int[] StopDepartSeconds = Array.Empty<int>();
		public readonly CPos[] AirRoute = Array.Empty<CPos>();
		public readonly CPos NavalReviewPoint;
		public override object Create(ActorInitializer init) => new ParadeReview(this);
	}

	public sealed class ParadeReview : IWorldLoaded, ITick, ITickRender
	{
		readonly ParadeReviewInfo info;
		Actor car;
		Actor escort;
		Mobile mobile;
		CPos[] route = Array.Empty<CPos>();
		int nextStop;
		int ticks;
		int nextCheerSound;
		readonly Dictionary<string, int> cheerAudioUntil = new();
		int pause;
		bool firstLap = true;
		CPos? escortDestination;
		readonly List<CPos> carTrail = new();
				bool completedLap;
		bool loggedCheer;
		bool earlyFlypast;
		bool navalFlypast;
		readonly List<(Actor Actor, ParadeInfantryBody Body)> spectators = new();
		readonly Dictionary<uint, int> cheerUntil = new();
		readonly List<(Actor Actor, Mobile Mobile, int Slot)> guards = new();
		CPos[][] guardLanes = Array.Empty<CPos[]>();
		readonly Dictionary<uint, CPos> guardDestinations = new();
		public ParadeReview(ParadeReviewInfo info) { this.info = info; }

		public void WorldLoaded(World world, WorldRenderer wr)
		{
			var actors = world.WorldActor.Trait<SpawnMapActors>().Actors;
			actors.TryGetValue(info.InspectionActor, out car);
			actors.TryGetValue("EscortMCV", out escort);
			mobile = car?.TraitOrDefault<Mobile>();
			if (Live(car) && Live(escort))
			{
				var initial = escort.Location;
				carTrail.Add(initial);
				while (initial != car.Location)
				{
					var delta = car.Location - initial;
					initial += delta.X != 0 ? new CVec(Math.Sign(delta.X), 0) : new CVec(0, Math.Sign(delta.Y));
					carTrail.Add(initial);
				}
			}
			route = info.Route.Where(world.Map.Contains).ToArray();
			if (route.Length > 1) guardLanes = new[] { GuardLane(-1), GuardLane(1) };
			var elitePersonnel = 0;
			foreach (var entry in actors)
			{
				var actor = entry.Value;
				if (actor.Owner.InternalName != "Spectators" && actor.TraitOrDefault<ParadeInfantryBody>() != null)
				{
					var experience = actor.TraitOrDefault<GainsExperience>();
					experience?.GiveLevels(experience.MaxLevel, true);
					if (experience != null && experience.Level == experience.MaxLevel) elitePersonnel++;
				}
				if (actor.Info.Name == "parade-ghost")
				{
					var guardMobile = actor.TraitOrDefault<Mobile>();
					if (guardMobile != null) guards.Add((actor, guardMobile, guards.Count));
					continue;
				}
				var displayMobile = actor.TraitOrDefault<Mobile>();
				if (route.Length > 1 && displayMobile != null && actor.Owner.InternalName != "Multi0" && !actor.Info.Name.StartsWith("parade-air-", StringComparison.Ordinal))
					{
						var centreY = actor.Location.Y < (route.Min(p => p.Y) + route.Max(p => p.Y)) / 2 ? route.Min(p => p.Y) : route.Max(p => p.Y);
						var centre = entry.Key.StartsWith("WestDisplay", StringComparison.Ordinal) ? new CPos(route.Min(p => p.X), actor.Location.Y) :
							entry.Key.StartsWith("EastDisplay", StringComparison.Ordinal) ? new CPos(route.Max(p => p.X), actor.Location.Y) : new CPos(actor.Location.X, centreY);
						var delta = world.Map.CenterOfCell(centre) - actor.CenterPosition;
						if (delta.HorizontalLengthSquared > 0) displayMobile.Facing = delta.Yaw;
					}
				var body = actor.TraitOrDefault<ParadeInfantryBody>();
				if (body != null)
					spectators.Add((actor, body));
			}
			Log.Write("debug", $"Parade initial formation: elitePersonnel={elitePersonnel}, carFacing={mobile?.Facing}, escortFacing={escort?.TraitOrDefault<Mobile>()?.Facing}, guards={guards.Count}, guardFacings={string.Join(",", guards.Select(g => g.Mobile.Facing.Angle))}");
		}

		public void TickRender(WorldRenderer wr, Actor self)
		{
			if (info.FollowInspection && Live(car))
				wr.Viewport.Center(car.CenterPosition);
		}

		static bool Live(Actor a) => a != null && a.IsInWorld && !a.IsDead && !a.Disposed;

		CPos[] GuardLane(int side)
		{
			var left = route.Min(p => p.X) + side;
			var right = route.Max(p => p.X) - side;
			var top = route.Min(p => p.Y) + side;
			var bottom = route.Max(p => p.Y) - side;
			var cells = new List<CPos>();
			for (var x = left; x < right; x++) cells.Add(new CPos(x, top));
			for (var y = top; y < bottom; y++) cells.Add(new CPos(right, y));
			for (var x = right; x > left; x--) cells.Add(new CPos(x, bottom));
			for (var y = bottom; y > top; y--) cells.Add(new CPos(left, y));
			return cells.ToArray();
		}

		static int ClosestCell(CPos[] cells, CPos point)
		{
			var best = 0;
			for (var i = 1; i < cells.Length; i++)
				if ((cells[i] - point).LengthSquared < (cells[best] - point).LengthSquared) best = i;
			return best;
		}

		void UpdateGuards(World world)
		{
			if (ticks % 750 == 0)
			{
				var liveGuards = guards.Where(g => Live(g.Actor)).ToArray();
				var onLane = liveGuards.Count(g => guardLanes[g.Slot % 2].Contains(g.Mobile.ToCell));
				Log.Write("debug", $"Parade honour guard: seconds={ticks / 25}, alive={liveGuards.Length}, onFixedLanes={onLane}");
			}
			// Two fixed lanes straddle the road centre. Explicit paths prevent lateral avoidance
			// from turning a marching column into a zigzagging skirmish formation.
			foreach (var guard in guards)
			{
				if (!Live(guard.Actor)) continue;
				var lane = guardLanes[guard.Slot % 2];
				var destinationIndex = (ClosestCell(lane, car.Location) + (guard.Slot < 4 ? 5 + guard.Slot / 2 : -4 - (guard.Slot - 4) / 2) + lane.Length) % lane.Length;
				var target = lane[destinationIndex];
				if (!world.Map.Contains(target) || (guardDestinations.TryGetValue(guard.Actor.ActorID, out var old) && old == target)) continue;
				guardDestinations[guard.Actor.ActorID] = target;
				guard.Actor.CancelActivity();
				guard.Actor.QueueActivity(guard.Mobile.MoveTo(_ =>
				{
					var from = guard.Mobile.ToCell;
					var start = ClosestCell(lane, from);
					var distance = (destinationIndex - start + lane.Length) % lane.Length;
					// If a row is already slightly ahead, wait for the car instead of circling the map.
					if (from == target || distance > lane.Length / 2) return (true, new List<CPos>());
					var path = new List<CPos>();
					while (from != lane[start])
					{
						var delta = lane[start] - from;
						from += delta.X != 0 ? new CVec(Math.Sign(delta.X), 0) : new CVec(0, Math.Sign(delta.Y));
						path.Add(from);
					}
					for (var step = 1; step <= distance; step++) path.Add(lane[(start + step) % lane.Length]);
					path.Reverse();
					return (path.Count == 0, path);
				}));
			}
		}

		public void Tick(Actor self)
		{
			if (++ticks % 5 != 0)
				return;

			if (Live(car) && mobile != null && Live(escort))
			{
				if (carTrail.Count == 0 || carTrail[^1] != mobile.ToCell) carTrail.Add(mobile.ToCell);
				var escortMobile = escort.TraitOrDefault<Mobile>();
				var desired = Math.Max(0, carTrail.Count - 6);
				if (escortMobile != null && desired > 0 && escortDestination != carTrail[desired])
				{
					escortDestination = carTrail[desired];
					// Follow the actual recorded cell path, never the shortest route to the car.
					var trail = carTrail.Take(desired + 1).ToArray();
					escort.CancelActivity();
					escort.QueueActivity(escortMobile.MoveTo(_ =>
					{
						var start = Array.LastIndexOf(trail, escortMobile.ToCell);
						var path = start < 0 ? new List<CPos>() : trail.Skip(start + 1).Reverse().ToList();
						return (path.Count == 0, path);
					}));
				}
				var consumed = escortMobile == null ? -1 : carTrail.LastIndexOf(escortMobile.ToCell);
				if (consumed > 0) carTrail.RemoveRange(0, consumed);
				if (carTrail.Count > 512) carTrail.RemoveRange(0, carTrail.Count - 512);
			}

			if (Live(car) && mobile != null && route.Length > 1)
			{
				var previousStop = (nextStop + route.Length - 1) % route.Length;
				var due = !firstLap || nextStop == 0 || info.StopDepartSeconds.Length != route.Length || ticks >= info.StopDepartSeconds[previousStop] * 25;
				if (car.IsIdle && due && pause-- <= 0)
				{
					if (!firstLap && !completedLap && nextStop == 0)
					{
						Log.Write("debug", $"Parade review completed circuit: car={car.Location}, escort={escort?.Location}");
						completedLap = true;
					}
					if (firstLap)
						Log.Write("debug", $"Parade review stop {nextStop}: car={car.Location}, destination={route[nextStop]}");
					car.QueueActivity(mobile.ScriptedMoveTo(route[nextStop], ignoreLaneBias: true));
					nextStop = (nextStop + 1) % route.Length;
					if (nextStop == 0) firstLap = false;
					pause = 15; // Three seconds at every review point.
				}

				if (ticks % 15 == 0) UpdateGuards(self.World);
				foreach (var pair in spectators)
				{
					if (!Live(pair.Actor) || (pair.Actor.CenterPosition - car.CenterPosition).HorizontalLengthSquared > 256 * 1024 * 1024)
						continue;
					if (cheerUntil.TryGetValue(pair.Actor.ActorID, out var until) && ticks < until)
						continue;
					if (!pair.Body.Cheer(pair.Actor))
						continue;
					if (!loggedCheer)
					{
						Log.Write("debug", $"Parade review cheer: {pair.Actor.Info.Name} near {car.Location}");
						loggedCheer = true;
					}
					cheerUntil[pair.Actor.ActorID] = ticks + 75;
					var group = pair.Actor.Owner.InternalName + ":" + pair.Actor.Info.Name;
					if (ticks >= nextCheerSound && (!cheerAudioUntil.TryGetValue(group, out var soundUntil) || ticks >= soundUntil))
					{
						Game.Sound?.Play(SoundType.World, "parade-crowd-cheer.wav", pair.Actor.CenterPosition, 0.55f);
						cheerAudioUntil[group] = ticks + 200;
						nextCheerSound = ticks + 50;
					}
				}
			}

			if (Live(car) && !earlyFlypast && ticks >= 8 * 25)
			{
				earlyFlypast = true;
				SpawnFlypast(self.World, "parade-air-orca", 9, car.Location, 1);
				SpawnFlypast(self.World, "parade-air-beag", 9, car.Location, 1);
			}
			if (Live(car) && !navalFlypast && self.World.Map.Contains(info.NavalReviewPoint) &&
				(car.CenterPosition - self.World.Map.CenterOfCell(info.NavalReviewPoint)).HorizontalLengthSquared <= 16 * 1024 * 1024)
			{
				navalFlypast = true;
				SpawnFlypast(self.World, "parade-air-orca", 9, car.Location, -1);
				SpawnFlypast(self.World, "parade-air-beag", 9, car.Location, -1);
				SpawnFlypast(self.World, "parade-air-shad", 18, car.Location, -1);
				SpawnFlypast(self.World, "parade-air-zep", 9, car.Location, -1);
			}
		}

		void SpawnFlypast(World world, string kind, int count, CPos anchor, int direction)
		{
			// Create only when cued, behind the camera. No aircraft wait over the parade ground.
			world.AddFrameEndTask(w =>
			{
				var owner = w.Players.FirstOrDefault(p => p.InternalName == (kind.EndsWith("zep", StringComparison.Ordinal) ? "Soviet" : "Allied"));
				if (owner == null) return;
				Log.Write("debug", $"Parade offscreen flypast: {kind}, count={count}, direction={direction}, anchor={anchor}, seconds={ticks / 25}");
				for (var i = 0; i < count; i++)
				{
					var lane = (i % 3 - 1) * 3;
					var stagger = kind.EndsWith("beag", StringComparison.Ordinal) ? 12 : 0;
					var start = anchor + new CVec(-direction * (45 + i / 3 * 3 + stagger), lane);
					var end = anchor + new CVec(direction * (60 + i / 3 * 3 + stagger), lane);
					if (!w.Map.Contains(start) || !w.Map.Contains(end)) continue;
					var facing = (w.Map.CenterOfCell(end) - w.Map.CenterOfCell(start)).Yaw;
					var aircraft = w.CreateActor(kind, new TypeDictionary { new OwnerInit(owner), new LocationInit(start), new FacingInit(facing) });
					var flight = aircraft.Trait<Aircraft>();
					var ground = w.Map.CenterOfCell(start);
					flight.SetPosition(aircraft, ground + new WVec(0, 0, flight.Info.CruiseAltitude.Length));
					aircraft.QueueActivity(new Fly(aircraft, Target.FromCell(w, end)));
					aircraft.QueueActivity(new CallFunc(() =>
					{
						Log.Write("debug", $"Parade offscreen flypast completed: {kind} at {aircraft.Location}");
						w.AddFrameEndTask(_ => { if (Live(aircraft)) aircraft.Dispose(); });
					}));
				}
			});
		}
	}
}

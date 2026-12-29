using System;
using System.Collections.Generic;
using System.Linq;
using OpenRA.Graphics;
using OpenRA.Mods.Common.Orders;
using OpenRA.Primitives;
using OpenRA.Mods.RA2.Traits;
using OpenRA.Traits;

namespace OpenRA.Mods.RA2.Widgets.Logic
{
	// A local plan is transmitted only when Z is released. No simulation is paused.
	public sealed class RetailWaypointOrderGenerator : UnitOrderGenerator
	{
		readonly List<(CPos Cell, Order[] Orders)> waypoints = new();
		int selected = -1;
		int loopStart = -1;
		public override bool PreserveOnSelection => true;
		public int Count => waypoints.Count;

		public override bool InputOverridesSelection(World world, int2 xy, MouseInput mi) =>
			RetailMouseOrderPolicy.Resolve(true, mi.Modifiers) != RetailMouseCommand.Normal || base.InputOverridesSelection(world, xy, mi);

		public override IEnumerable<Order> Order(World world, CPos cell, int2 worldPixel, MouseInput mi)
		{
			if (mi.Button != Game.Settings.Game.MouseButtonPreference.Action) return Array.Empty<Order>();
			var index = waypoints.FindLastIndex(p => p.Cell == cell);
			if (index >= 0)
			{
				// Clicking an earlier point closes the route; Delete can still remove it.
				selected = index;
				loopStart = index < waypoints.Count - 1 ? index : -1;
				return Array.Empty<Order>();
			}
			if (waypoints.Count >= 256) return Array.Empty<Order>();
			var command = RetailMouseOrderPolicy.Resolve(true, mi.Modifiers);
			mi.Modifiers &= ~Modifiers.Shift;
			var generated = command == RetailMouseCommand.Normal ? base.Order(world, cell, worldPixel, mi)
				: new RetailMouseOrderGenerator(command, false).Order(world, cell, worldPixel, mi);
			var orders = generated.Where(o => o.OrderString != "CreateGroup")
				.SelectMany(o => o.GroupedActors != null ? o.GroupedActors.Select(a => OpenRA.Order.FromGroupedOrder(o, a)) : new[] { o })
				.Where(o => o.Subject != null && o.Subject.Owner == world.LocalPlayer).Take(Math.Max(0, 4096 - waypoints.Sum(p => p.Orders.Length))).ToArray();
			if (orders.Length > 0) { waypoints.Add((cell, orders)); selected = waypoints.Count - 1; }
			return Array.Empty<Order>();
		}

		public void DeleteSelected()
		{
			if (selected >= 0 && selected < waypoints.Count) waypoints.RemoveAt(selected);
			selected = waypoints.Count - 1;
			loopStart = -1;
		}

		public Order[] Commit()
		{
			var started = new HashSet<Actor>();
			var result = waypoints.SelectMany(p => p.Orders).Where(o => o.Subject.IsInWorld && !o.Subject.IsDead && o.Subject.Owner == o.Subject.World.LocalPlayer)
				.Select(o => new Order(o.OrderString, o.Subject, o.Target, !started.Add(o.Subject))
				{
					TargetString = o.TargetString, ExtraData = o.ExtraData, ExtraLocation = o.ExtraLocation,
					ExtraActors = o.ExtraActors, SuppressVisualFeedback = o.SuppressVisualFeedback
				}).ToList();
			if (loopStart >= 0 && loopStart < waypoints.Count - 1)
			{
				var route = waypoints.Skip(loopStart).ToArray();
				foreach (var actor in route.SelectMany(p => p.Orders).Select(o => o.Subject).Distinct())
				{
					if (!actor.IsInWorld || actor.IsDead || actor.Owner != actor.World.LocalPlayer) continue;
					var cells = route.Where(p => p.Orders.Any(o => o.Subject == actor && (o.OrderString == "Move" || o.OrderString == "AttackMove")))
						.Select(p => p.Cell).ToArray();
					var text = string.Join(";", cells.Select(c => c.Bits.ToString(System.Globalization.CultureInfo.InvariantCulture)));
					if (RetailPatrolPath.TryParse(text, out _))
						result.Add(new Order("RetailWaypointPatrol", actor.Owner.PlayerActor, true) { ExtraActors = new[] { actor }, TargetString = text });
				}
			}
			waypoints.Clear(); selected = -1; loopStart = -1;
			return result.ToArray();
		}

		public override IEnumerable<IRenderable> RenderAnnotations(WorldRenderer wr, World world)
		{
			foreach (var group in waypoints.SelectMany(p => p.Orders).Where(o => o.Subject.IsInWorld && !o.Subject.IsDead && o.Subject.Owner == o.Subject.World.LocalPlayer).GroupBy(o => o.Subject))
				yield return new TargetLineRenderable(new[] { group.Key.CenterPosition }.Concat(group.Select(o => o.Target.CenterPosition)), Color.Yellow, 1, 4);
		}
	}
}

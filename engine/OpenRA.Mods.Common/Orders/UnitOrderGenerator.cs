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

using System;
using System.Collections.Generic;
using System.Linq;
using OpenRA.Graphics;
using OpenRA.Mods.Common.Traits;
using OpenRA.Mods.Common.Widgets;
using OpenRA.Orders;
using OpenRA.Traits;
using OpenRA.Widgets;

namespace OpenRA.Mods.Common.Orders
{
	public class UnitOrderGenerator : IOrderGenerator
	{
		readonly string worldSelectCursor = ChromeMetrics.Get<string>("WorldSelectCursor");
		readonly string worldDefaultCursor = ChromeMetrics.Get<string>("WorldDefaultCursor");

		protected static Target TargetForInput(World world, CPos cell, int2 worldPixel, MouseInput mi)
		{
			var actor = world.ScreenMap.ActorsAtMouse(mi)
				.Where(a => !a.Actor.IsDead && a.Actor.Info.HasTraitInfo<ITargetableInfo>() && !world.FogObscures(a.Actor))
				.WithHighestSelectionPriority(worldPixel, mi.Modifiers);

			if (actor != null)
				return Target.FromActor(actor);

			var frozen = world.ScreenMap.FrozenActorsAtMouse(world.RenderPlayer, mi)
				.Where(a => a.Info.HasTraitInfo<ITargetableInfo>() && a.Visible && a.HasRenderables)
				.WithHighestSelectionPriority(worldPixel, mi.Modifiers);

			if (frozen != null)
				return Target.FromFrozenActor(frozen);

			// Finger taps miss narrow infantry silhouettes easily. Keep direct hits and
			// frozen targets authoritative; assist only a near-miss on empty ground.
			if (TouchAttackTargeting.ShouldAssist(mi.IsTouch, Platform.IsIOS, mi.Modifiers, world.Selection.Actors.Count) &&
				mi.Button == Game.Settings.Game.MouseButtonPreference.Action && world.LocalPlayer != null)
			{
				var radius = IosScreenMetrics.SnapshotFor(Game.Renderer.Resolution).LogicalPoints(12);
				var candidates = world.ScreenMap.ActorsNearMouse(mi, radius, out var worldRadius)
					.Where(a => !a.Actor.IsDead && !a.Actor.Disposed &&
						a.Actor.Owner.RelationshipWith(world.LocalPlayer) == PlayerRelationship.Enemy &&
						a.Actor.Info.HasTraitInfo<ITargetableInfo>() && !world.FogObscures(a.Actor))
					.OrderBy(a => a.Actor.ActorID).ToArray();
				var bounds = candidates.Select(a => a.Bounds.BoundingRect).ToArray();
				var index = TouchAttackTargeting.NearestIndex(bounds, i =>
				{
					var candidate = Target.FromActor(candidates[i].Actor);
					return world.Selection.Actors.Any(unit =>
					{
						var order = OrderForUnit(unit, candidate, cell, mi);
						return order != null && order.Target.Type == TargetType.Actor &&
							(order.Order.OrderID == "Attack" || order.Order.OrderID == "C4");
					});
				}, worldPixel, worldRadius);
				if (index >= 0) return Target.FromActor(candidates[index].Actor);
			}

			return Target.FromCell(world, cell);
		}

		public virtual IEnumerable<Order> Order(World world, CPos cell, int2 worldPixel, MouseInput mi)
		{
			return OrderTarget(world, TargetForInput(world, cell, worldPixel, mi), cell, mi);
		}

		// Radar targets are resolved in map space, independently of the camera and UI overlays.
		public IEnumerable<Order> OrderTarget(World world, Target target, CPos cell, MouseInput mi)
		{
			var orders = world.Selection.Actors
				.Select(a => OrderForUnit(a, target, cell, mi))
				.Where(o => o != null)
				.ToList();

			var actorsInvolved = orders.Select(o => o.Actor).Distinct().ToArray();
			if (actorsInvolved.Length == 0)
				yield break;

			// HACK: This is required by the hacky player actions-per-minute calculation
			// TODO: Reimplement APM properly and then remove this
			yield return new Order("CreateGroup", actorsInvolved[0].Owner.PlayerActor, false, actorsInvolved);

			var queued = mi.Modifiers.HasModifier(Modifiers.Shift);
			var formation = UseGroundMoveFormation && !queued && target.TerrainCell == cell && world.Map.Contains(cell)
				&& world.LocalPlayer.Shroud.IsExplored(cell) ? AssignGroundMoveTargets(orders, world, cell) : null;
			foreach (var o in orders)
			{
				if (formation != null && formation.TryGetValue(o.Actor, out var destination))
					yield return new Order("Move", o.Actor, Target.FromCell(world, destination), false) { ExtraData = Mobile.FormationMoveOrder };
				else
					yield return CheckSameOrder(o.Order, o.Trait.IssueOrder(o.Actor, o.Order, o.Target, queued));
			}
		}

		protected virtual bool UseGroundMoveFormation => false;

		static Dictionary<Actor, CPos> AssignGroundMoveTargets(List<UnitOrderResult> orders, World world, CPos cell)
		{
			var vehicles = orders.Where(o => o.Order.OrderID == "Move" &&
				o.Trait is Mobile mobile && !mobile.Info.LocomotorInfo.SharesCell &&
				o.Actor.Location.Layer == cell.Layer).Select(o => o.Actor).ToArray();

			return FormationOrderPolicy.AssignMove(vehicles, a => a.ActorID, a => a.Location, cell, (actor, candidate) =>
			{
				var mobile = (Mobile)actor.OccupiesSpace;
				return world.Map.Contains(candidate) && actor.Owner.Shroud.IsExplored(candidate)
					&& mobile.CanStayInCell(candidate) && mobile.CanEnterCell(candidate, check: BlockedByActor.Immovable)
					&& mobile.PathFinder.PathMightExistForLocomotorBlockedByImmovable(mobile.Locomotor, actor.Location, candidate);
			}).ToDictionary(assignment => assignment.Unit, assignment => assignment.Cell);
		}

		public virtual void Tick(World world) { }
		public virtual IEnumerable<IRenderable> Render(WorldRenderer wr, World world) { yield break; }
		public virtual IEnumerable<IRenderable> RenderAboveShroud(WorldRenderer wr, World world) { yield break; }
		public virtual IEnumerable<IRenderable> RenderAnnotations(WorldRenderer wr, World world) { yield break; }

		public virtual string GetCursor(World world, CPos cell, int2 worldPixel, MouseInput mi)
		{
			var target = TargetForInput(world, cell, worldPixel, mi);

			bool useSelect;
			if (Game.Settings.Game.UseClassicMouseStyle && !InputOverridesSelection(world, worldPixel, mi))
				useSelect = target.Type == TargetType.Actor && target.Actor.Info.HasTraitInfo<ISelectableInfo>();
			else
			{
				string bestCursor = null;
				var bestPriority = int.MinValue;
				foreach (var actor in world.Selection.Actors)
				{
					var candidate = target;
					if (!TryOrderForUnit(actor, ref candidate, cell, mi, out var match) || match.Cursor == null)
						continue;

					var priority = match.Order.OrderPriority;
					if (bestCursor == null || priority > bestPriority)
					{
						bestCursor = match.Cursor;
						bestPriority = priority;
					}
				}

				if (bestCursor != null)
					return bestCursor;

				useSelect = target.Type == TargetType.Actor && target.Actor.Info.HasTraitInfo<ISelectableInfo>() &&
					(mi.Modifiers.HasModifier(Modifiers.Shift) || world.Selection.Actors.Count == 0);
			}

			return useSelect ? worldSelectCursor : worldDefaultCursor;
		}

		public void Deactivate() { }

		bool IOrderGenerator.HandleKeyPress(KeyInput e) { return false; }

		// Used for classic mouse orders, determines whether or not action at xy is move or select
		public virtual bool InputOverridesSelection(World world, int2 xy, MouseInput mi)
		{
			var actor = world.ScreenMap.ActorsAtMouse(xy)
				.Where(a =>
					!a.Actor.IsDead &&
					a.Actor.Info.HasTraitInfo<ISelectableInfo>() &&
					(a.Actor.Owner.IsAlliedWith(world.RenderPlayer) || !world.FogObscures(a.Actor)))
				.WithHighestSelectionPriority(xy, mi.Modifiers);

			if (actor == null)
				return true;

			var target = Target.FromActor(actor);
			var cell = world.Map.CellContaining(target.CenterPosition);
			var actorsAt = world.ActorMap.GetActorsAt(cell).ToList();

			var modifiers = TargetModifiers.None;
			if (mi.Modifiers.HasModifier(Modifiers.Ctrl))
				modifiers |= TargetModifiers.ForceAttack;
			if (mi.Modifiers.HasModifier(Modifiers.Shift))
				modifiers |= TargetModifiers.ForceQueue;
			if (mi.Modifiers.HasModifier(Modifiers.Alt))
				modifiers |= TargetModifiers.ForceMove;

			foreach (var a in world.Selection.Actors)
			{
				var o = OrderForUnit(a, target, cell, mi);
				if (o != null && o.Order.TargetOverridesSelection(a, target, actorsAt, cell, modifiers))
					return true;
			}

			return false;
		}

		public virtual bool PreserveOnSelection => false;

		public virtual void SelectionChanged(World world, IEnumerable<Actor> selected) { }

		/// <summary>
		/// Returns the most appropriate order for a given actor and target.
		/// First priority is given to orders that interact with the given actors.
		/// Second priority is given to actors in the given cell.
		/// </summary>
		protected static UnitOrderResult OrderForUnit(Actor self, Target target, CPos xy, MouseInput mi)
		{
			if (!TryOrderForUnit(self, ref target, xy, mi, out var match))
				return null;

			return new UnitOrderResult(self, match.Order, match.Trait, match.Cursor, target);
		}

		static bool TryOrderForUnit(Actor self, ref Target target, CPos xy, MouseInput mi,
			out (IIssueOrder Trait, IOrderTargeter Order, string Cursor) match)
		{
			match = default;
			if (mi.Button != Game.Settings.Game.MouseButtonPreference.Action)
				return false;

			if (self.Owner != self.World.LocalPlayer)
				return false;

			if (self.World.IsGameOver)
				return false;

			if (self.Disposed || !target.IsValidFor(self))
				return false;

			var modifiers = TargetModifiers.None;
			if (mi.Modifiers.HasModifier(Modifiers.Ctrl))
				modifiers |= TargetModifiers.ForceAttack;
			if (mi.Modifiers.HasModifier(Modifiers.Shift))
				modifiers |= TargetModifiers.ForceQueue;
			if (mi.Modifiers.HasModifier(Modifiers.Alt))
				modifiers |= TargetModifiers.ForceMove;

			return ResolveOrder(self.TraitsImplementing<IIssueOrder>(), self, ref target, xy, modifiers, out match);
		}

		// The cursor probes every selected unit. Reuse only the storage, never the targeters
		// or their priorities. Mods may change both between queries and may nest queries.
		[ThreadStatic] static List<(IIssueOrder Trait, IOrderTargeter Order, int Priority, int Index)> cachedOrders;

		internal static bool ResolveOrder(IEnumerable<IIssueOrder> traits, Actor self, ref Target target, CPos xy,
			TargetModifiers modifiers, out (IIssueOrder Trait, IOrderTargeter Order, string Cursor) match)
		{
			var orders = cachedOrders ?? new List<(IIssueOrder Trait, IOrderTargeter Order, int Priority, int Index)>(8);
			cachedOrders = null;
			try
			{
				foreach (var trait in traits)
					foreach (var order in trait.Orders)
						orders.Add((trait, order, 0, orders.Count));

				// Match OrderByDescending: enumerate first, evaluate each key once, keep ties stable.
				if (orders.Count > 1)
				{
					for (var i = 0; i < orders.Count; i++)
					{
						var entry = orders[i];
						entry.Priority = entry.Order.OrderPriority;
						orders[i] = entry;
					}

					orders.Sort(static (a, b) => a.Priority != b.Priority
						? b.Priority.CompareTo(a.Priority) : a.Index.CompareTo(b.Index));
				}

				for (var pass = 0; pass < 2; pass++)
				{
					if (pass == 1)
						target = Target.FromCell(self.World, xy);

					foreach (var entry in orders)
					{
						var localModifiers = modifiers;
						string cursor = null;
						if (entry.Order.CanTarget(self, target, ref localModifiers, ref cursor))
						{
							match = (entry.Trait, entry.Order, cursor);
							return true;
						}
					}
				}

				match = default;
				return false;
			}
			finally
			{
				orders.Clear();
				if (orders.Capacity <= 64)
					cachedOrders = orders;
			}
		}

		static Order CheckSameOrder(IOrderTargeter iot, Order order)
		{
			if (order == null && iot.OrderID != null)
				TextNotificationsManager.Debug("BUG: in order targeter - decided on {0} but then didn't order", iot.OrderID);
			else if (order != null && iot.OrderID != order.OrderString)
				TextNotificationsManager.Debug("BUG: in order targeter - decided on {0} but ordered {1}", iot.OrderID, order.OrderString);
			return order;
		}

		protected sealed class UnitOrderResult
		{
			public readonly Actor Actor;
			public readonly IOrderTargeter Order;
			public readonly IIssueOrder Trait;
			public readonly string Cursor;
			public ref readonly Target Target => ref target;

			readonly Target target;

			public UnitOrderResult(Actor actor, IOrderTargeter order, IIssueOrder trait, string cursor, in Target target)
			{
				Actor = actor;
				Order = order;
				Trait = trait;
				Cursor = cursor;
				this.target = target;
			}
		}

		public virtual bool ClearSelectionOnLeftClick => true;
	}
}

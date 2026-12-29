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
using OpenRA.Graphics;
using OpenRA.Mods.Common.Orders;
using OpenRA.Mods.Common.Traits;
using OpenRA.Primitives;
using OpenRA.Traits;
using OpenRA.Widgets;

namespace OpenRA.Mods.Common.Widgets
{
	public class WorldInteractionControllerWidget : Widget
	{
		public readonly bool RetailMouseModifiers = false;
		public readonly bool DoubleClickPrimaryProduction = false;
		protected readonly World World;
		readonly WorldRenderer worldRenderer;
		readonly Color normalSelectionColor;
		readonly Color altSelectionColor;
		readonly Color ctrlSelectionColor;

		public readonly string ClickSound = ChromeMetrics.Get<string>("ClickSound");
		public readonly string ClickDisabledSound = ChromeMetrics.Get<string>("ClickDisabledSound");

		int2 dragStart, mousePos;
		bool isDragging = false;
		bool lastInputWasTouch;

		bool IsValidDragbox => isDragging && (dragStart - mousePos).Length > Game.Settings.Game.SelectionDeadzone;

		[ObjectCreator.UseCtor]
		public WorldInteractionControllerWidget(World world, WorldRenderer worldRenderer)
		{
			World = world;
			this.worldRenderer = worldRenderer;
			if (!ChromeMetrics.TryGet("AltSelectionColor", out altSelectionColor))
				altSelectionColor = Color.White;

			if (!ChromeMetrics.TryGet("CtrlSelectionColor", out ctrlSelectionColor))
				ctrlSelectionColor = Color.White;

			if (!ChromeMetrics.TryGet("NormalSelectionColor", out normalSelectionColor))
				normalSelectionColor = Color.White;
		}

		public override void Draw()
		{
			var modifiers = Game.GetModifierKeys();
			IEnumerable<Actor> rollover;
			if (IsValidDragbox)
			{
				var a = worldRenderer.Viewport.WorldToViewPx(dragStart);
				var b = worldRenderer.Viewport.WorldToViewPx(mousePos);

				var color = normalSelectionColor;
				if (modifiers.HasFlag(Modifiers.Alt) && !modifiers.HasFlag(Modifiers.Ctrl))
					color = altSelectionColor;
				else if (modifiers.HasFlag(Modifiers.Ctrl) && !modifiers.HasFlag(Modifiers.Alt))
					color = ctrlSelectionColor;

				Game.Renderer.RgbaColorRenderer.DrawRect(a, b, 1, color);

				// Render actors in the dragbox
				rollover = SelectionUtils.SelectActorsInBoxWithDeadzone(World, dragStart, mousePos, modifiers);
			}
			else
			{
				// Render actors under the mouse pointer
				rollover = SelectionUtils.SelectActorsInBoxWithDeadzone(World, mousePos, mousePos, modifiers);
			}

			worldRenderer.World.Selection.SetRollover(rollover);
		}

		public override bool HandleMouseInput(MouseInput mi)
		{
			lastInputWasTouch = mi.IsTouch;
			mi.Modifiers = TouchModifierOverride.Apply(mi.Modifiers, Platform.IsIOS);
			mousePos = worldRenderer.Viewport.ViewToWorldPx(mi.Location);

			var useClassicMouseStyle = Game.Settings.Game.UseClassicMouseStyle;

			var multiClick = mi.MultiTapCount >= 2;

			if (World.OrderGenerator is not UnitOrderGenerator uog)
			{
				ApplyOrders(World, mi);
				isDragging = false;
				YieldMouseFocus(mi);
				return true;
			}

			var forceAttackTargeting = uog is ForceModifiersOrderGenerator forceModifiers &&
				forceModifiers.IsForceAttackTargeting;

			if (mi.Button == MouseButton.Left && mi.Event == MouseInputEvent.Down)
			{
				if (!TakeMouseFocus(mi))
					return false;

				dragStart = mousePos;
				isDragging = true;
			}

			if (mi.Button == MouseButton.Left && mi.Event == MouseInputEvent.Up)
			{
				if (forceAttackTargeting && mi.Button == Game.Settings.Game.MouseButtonPreference.Cancel &&
					!IsValidDragbox)
				{
					World.CancelInputMode();
					isDragging = false;
					YieldMouseFocus(mi);
					return true;
				}

				if (useClassicMouseStyle && HasMouseFocus &&
					!IsValidDragbox && World.Selection.Actors.Count != 0 &&
					(!multiClick || forceAttackTargeting) && (RetailGenerator(mi) ?? uog).InputOverridesSelection(World, mousePos, mi))
				{
					// Order units instead of selecting
					ApplyOrders(World, mi);
					isDragging = false;
					YieldMouseFocus(mi);
					return true;
				}

				// A beacon belongs to its placing player; cancellation travels through the
				// same synchronized order path as placement, including allied clients.
				if (HasMouseFocus && !IsValidDragbox && !multiClick &&
					World.Selection.Actors.Count == 0 && World.LocalPlayer != null)
				{
					var playerActor = World.LocalPlayer.PlayerActor;
					var beacon = playerActor.TraitOrDefault<PlaceBeacon>();
					var cell = World.Map.CellContaining(worldRenderer.ProjectedPosition(mousePos));
					if (beacon != null && beacon.CanCancelAt(playerActor, cell))
					{
						World.IssueOrder(new Order("RemoveBeacon", playerActor, false) { SuppressVisualFeedback = true });
						isDragging = false;
						YieldMouseFocus(mi);
						return true;
					}
				}

				if (multiClick)
				{
					var unit = World.ScreenMap.ActorsAtMouse(mousePos)
						.WithHighestSelectionPriority(mousePos, mi.Modifiers);

					var eligiblePlayers = SelectionUtils.GetPlayersToIncludeInSelection(World);

					if (DoubleClickPrimaryProduction && HasMouseFocus && !IsValidDragbox &&
						!forceAttackTargeting && mi.Modifiers == Modifiers.None && TrySetPrimaryProduction(unit))
						World.Selection.Combine(World, new[] { unit }, false, false);
					else if (unit != null && eligiblePlayers.Contains(unit.Owner))
					{
						var s = unit.TraitOrDefault<ISelectable>();
						if (s != null)
						{
							// Select actors on the screen that have the same selection class as the actor under the mouse cursor
							var newSelection = SelectionUtils.SelectActorsOnScreen(World, worldRenderer, new HashSet<string> { s.Class }, eligiblePlayers);

							World.Selection.Combine(World, newSelection, true, false);
						}
					}
				}
				else
				{
					/* The block below does three things:
					// 1. Allows actor selection using a selection box regardless of input mode.
					// 2. Allows actor deselection with a single click in the default input mode (UnitOrderGenerator).
					// 3. Prevents units from getting deselected when exiting input modes (eg. AttackMove or Guard).
					//
					// We cannot check for UnitOrderGenerator here since it's the default order generator that gets activated in
					// World.CancelInputMode. If we did check it, actor de-selection would not be possible by just clicking somewhere,
					// only by dragging an empty selection box.
					*/
					if (isDragging && (uog.ClearSelectionOnLeftClick || IsValidDragbox))
					{
						var newSelection = SelectionUtils.SelectActorsInBoxWithDeadzone(World, dragStart, mousePos, mi.Modifiers);
						World.Selection.Combine(World, newSelection, mi.Modifiers.HasModifier(Modifiers.Shift), dragStart == mousePos);
					}
				}

				if (!forceAttackTargeting && !uog.PreserveOnSelection)
					World.CancelInputMode();

				isDragging = false;
				YieldMouseFocus(mi);
			}

			if (mi.Button == MouseButton.Right && mi.Event == MouseInputEvent.Up)
			{
				// Don't do anything while selecting
				if (!IsValidDragbox)
				{
					if (useClassicMouseStyle)
						World.Selection.Clear();

					ApplyOrders(World, mi);
				}
			}

			return true;
		}

		bool TrySetPrimaryProduction(Actor actor)
		{
			var localPlayer = World.LocalPlayer;
			if (actor == null || localPlayer == null || localPlayer.Spectating || actor.Owner != localPlayer ||
				actor.IsDead || !actor.IsInWorld ||
				actor.TraitOrDefault<PrimaryBuilding>() is not { IsTraitDisabled: false } primary)
				return false;

			var queues = actor.TraitsImplementing<Production>().Where(p => !p.IsTraitDisabled)
				.SelectMany(p => p.Info.Produces).Where(q => q is "Infantry" or "Vehicle").ToArray();
			if (queues.Length == 0 || !World.ActorsWithTrait<PrimaryBuilding>().Any(other =>
				other.Actor != actor && other.Actor.Owner == localPlayer && other.Actor.IsInWorld && !other.Actor.IsDead &&
				!other.Trait.IsTraitDisabled && other.Actor.TraitsImplementing<Production>()
					.Any(p => !p.IsTraitDisabled && p.Info.Produces.Any(queues.Contains))))
				return false;

			if (!primary.IsPrimary)
				World.IssueOrder(new Order(PrimaryBuilding.SetPrimaryOrder, actor, false));

			return true;
		}

		public override bool YieldMouseFocus(MouseInput mi)
		{
			isDragging = false;
			return base.YieldMouseFocus(mi);
		}

		CPos OrderCell(int2 screenPosition)
		{
			if (World.OrderGenerator is UnitOrderGenerator)
			{
				var bridge = World.WorldActor.TraitOrDefault<ElevatedBridgeLayer>();
				if (bridge != null && bridge.TryPickDeck(worldRenderer.Viewport.ViewToWorldPx(screenPosition),
					worldRenderer.ScreenPxPosition, out var deck))
					return deck;
			}

			return worldRenderer.Viewport.ViewToWorld(screenPosition);
		}

		UnitOrderGenerator RetailGenerator(MouseInput mi)
		{
			if (mi.IsTouch || World.LocalPlayer == null || mi.Button != Game.Settings.Game.MouseButtonPreference.Action ||
				World.OrderGenerator is not UnitOrderGenerator || World.Selection.Actors.Count == 0 ||
				(World.OrderGenerator.GetType() != typeof(UnitOrderGenerator) && World.OrderGenerator is not ForceModifiersOrderGenerator))
				return null;
			var command = RetailMouseOrderPolicy.Resolve(RetailMouseModifiers, mi.Modifiers);
			var queued = World.OrderGenerator is ForceModifiersOrderGenerator force && force.Modifiers.HasModifier(Modifiers.Shift);
			return command == RetailMouseCommand.Normal ? null : new RetailMouseOrderGenerator(command, queued);
		}

		void ApplyOrders(World world, MouseInput mi)
		{
			if (world.OrderGenerator == null)
				return;

			var cell = OrderCell(mi.Location);
			var worldPixel = worldRenderer.Viewport.ViewToWorldPx(mi.Location);
			var orders = (RetailGenerator(mi) ?? world.OrderGenerator).Order(world, cell, worldPixel, mi).ToArray();
			orders.PlayVoiceForOrders();

			var flashed = false;
			foreach (var o in orders)
			{
				if (o == null)
					continue;

				if (!flashed && !o.SuppressVisualFeedback)
				{
					var visualTarget = o.VisualFeedbackTarget.Type != TargetType.Invalid ? o.VisualFeedbackTarget : o.Target;

					foreach (var notifyOrderIssued in world.WorldActor.TraitsImplementing<INotifyOrderIssued>())
						flashed = notifyOrderIssued.OrderIssued(world, o.OrderString, visualTarget);
				}

				world.IssueOrder(o);
			}
		}

		public override string GetCursor(int2 screenPos)
		{
			return Sync.RunUnsynced(World, () =>
			{
				// Always show an arrow while selecting
				if (IsValidDragbox)
					return null;

				var cell = OrderCell(screenPos);
				var worldPixel = worldRenderer.Viewport.ViewToWorldPx(screenPos);

				var mi = new MouseInput
				{
					Location = screenPos,
					IsTouch = lastInputWasTouch,
					Button = Game.Settings.Game.MouseButtonPreference.Action,
					Modifiers = TouchModifierOverride.Apply(Game.GetModifierKeys(), Platform.IsIOS)
				};

				return (RetailGenerator(mi) ?? World.OrderGenerator).GetCursor(World, cell, worldPixel, mi);
			});
		}
	}
}

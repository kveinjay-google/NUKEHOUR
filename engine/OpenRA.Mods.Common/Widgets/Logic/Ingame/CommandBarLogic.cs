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
using OpenRA.Mods.Common.Orders;
using OpenRA.Mods.Common.Traits;
using OpenRA.Traits;
using OpenRA.Widgets;

namespace OpenRA.Mods.Common.Widgets
{
	public static class BatchDeployOrderPolicy
	{
		public static DeployState? GetTargetState(IEnumerable<DeployState> states)
		{
			var hasDeployed = false;
			var hasTransition = false;
			foreach (var state in states)
			{
				if (state == DeployState.Undeployed)
					return DeployState.Undeployed;

				if (state == DeployState.Deployed)
					hasDeployed = true;
				else
					hasTransition = true;
			}

			return hasDeployed && !hasTransition ? DeployState.Deployed : null;
		}

		public static Order[] CreateOrders(TraitPair<IIssueDeployOrder>[] candidates, bool queued)
		{
			// Decide once for the whole selection, including different deployable infantry types.
			var targetState = GetTargetState(candidates.Select(pair => pair.Trait)
				.OfType<IStatefulDeployOrder>().Select(trait => trait.DeployState));

			return candidates
				.Where(pair => pair.Trait is not IStatefulDeployOrder stateful ||
					(targetState.HasValue && stateful.DeployState == targetState.Value))
				.Select(d => d.Trait.IssueDeployOrder(d.Actor, queued))
				.Where(d => d != null)
				.ToArray();
		}
	}

	/// <summary>Contains all functions that are unit-specific.</summary>
	public class CommandBarLogic : ChromeLogic
	{
		[FluentReference]
		const string FormUpLabel = "button-command-bar-form-up.label";

		[FluentReference]
		const string FormUpTooltip = "button-command-bar-form-up.tooltip";

		[FluentReference]
		const string FormUpTooltipDesc = "button-command-bar-form-up.tooltipdesc";

		[FluentReference]
		const string LandLabel = "button-command-bar-land.label";

		[FluentReference]
		const string LandTooltip = "button-command-bar-land.tooltip";

		[FluentReference]
		const string LandTooltipDesc = "button-command-bar-land.tooltipdesc";

		readonly World world;

		int selectionHash;
		Actor[] selectedActors = Array.Empty<Actor>();
		bool attackMoveDisabled = true;
		bool forceMoveDisabled = true;
		bool forceAttackDisabled = true;
		bool guardDisabled = true;
		bool scatterDisabled = true;
		bool stopDisabled = true;
		bool waypointModeDisabled = true;

		int deployHighlighted;
		int scatterHighlighted;
		int stopHighlighted;

		TraitPair<IIssueDeployOrder>[] selectedDeploys = Array.Empty<TraitPair<IIssueDeployOrder>>();

		[ObjectCreator.UseCtor]
		public CommandBarLogic(Widget widget, World world, Dictionary<string, MiniYaml> logicArgs)
		{
			this.world = world;

			var highlightOnButtonPress = false;
			if (logicArgs.TryGetValue("HighlightOnButtonPress", out var entry))
				highlightOnButtonPress = FieldLoader.GetValue<bool>("HighlightOnButtonPress", entry.Value);

			var attackMoveButton = widget.GetOrNull<ButtonWidget>("ATTACK_MOVE");
			if (attackMoveButton != null)
			{
				WidgetUtils.BindButtonIcon(attackMoveButton);

				attackMoveButton.IsDisabled = () => { UpdateStateIfNecessary(); return attackMoveDisabled; };
				attackMoveButton.IsHighlighted = () => world.OrderGenerator is AttackMoveOrderGenerator;

				void Toggle(bool allowCancel)
				{
					if (attackMoveButton.IsHighlighted())
					{
						if (allowCancel)
							world.CancelInputMode();
					}
					else
						world.OrderGenerator = new AttackMoveOrderGenerator(selectedActors, Game.Settings.Game.MouseButtonPreference.Action);
				}

				attackMoveButton.OnClick = () => Toggle(true);
				attackMoveButton.OnKeyPress = _ => Toggle(false);
			}

			var forceMoveButton = widget.GetOrNull<ButtonWidget>("FORCE_MOVE");
			if (forceMoveButton != null)
			{
				WidgetUtils.BindButtonIcon(forceMoveButton);

				var forceMoveLabel = forceMoveButton.GetOrNull<LabelWidget>("LABEL");
				if (forceMoveLabel != null)
				{
					var originalLabel = forceMoveLabel.GetText;
					forceMoveLabel.GetText = () => HasGroundLandingSelection(world)
						? FluentProvider.GetMessage(LandLabel) : originalLabel();
				}

				var originalTooltip = forceMoveButton.GetTooltipText;
				var originalDescription = forceMoveButton.GetTooltipDesc;
				forceMoveButton.GetTooltipText = () => HasGroundLandingSelection(world)
					? FluentProvider.GetMessage(LandTooltip) : originalTooltip();
				forceMoveButton.GetTooltipDesc = () => HasGroundLandingSelection(world)
					? FluentProvider.GetMessage(LandTooltipDesc) : originalDescription();

				forceMoveButton.IsDisabled = () => { UpdateStateIfNecessary(); return forceMoveDisabled; };
				forceMoveButton.IsHighlighted = () => !forceMoveButton.IsDisabled() && IsForceModifiersActive(Modifiers.Alt);
				forceMoveButton.OnClick = () =>
				{
					if (forceMoveButton.IsHighlighted())
						world.CancelInputMode();
					else
						world.OrderGenerator = new ForceModifiersOrderGenerator(Modifiers.Alt, true);
				};
			}

			var forceAttackButton = widget.GetOrNull<ButtonWidget>("FORCE_ATTACK");
			if (forceAttackButton != null)
			{
				WidgetUtils.BindButtonIcon(forceAttackButton);

				forceAttackButton.IsDisabled = () => { UpdateStateIfNecessary(); return forceAttackDisabled; };
				forceAttackButton.IsHighlighted = () => !forceAttackButton.IsDisabled() && IsForceModifiersActive(Modifiers.Ctrl)
					&& world.OrderGenerator is not AttackMoveOrderGenerator;

				forceAttackButton.OnClick = () =>
				{
					if (forceAttackButton.IsHighlighted())
						world.CancelInputMode();
					else
						world.OrderGenerator = new ForceModifiersOrderGenerator(Modifiers.Ctrl, true);
				};
			}

			var guardButton = widget.GetOrNull<ButtonWidget>("GUARD");
			if (guardButton != null)
			{
				WidgetUtils.BindButtonIcon(guardButton);

				guardButton.IsDisabled = () => { UpdateStateIfNecessary(); return guardDisabled; };
				guardButton.IsHighlighted = () => world.OrderGenerator is GuardOrderGenerator;

				void Toggle(bool allowCancel)
				{
					if (guardButton.IsHighlighted())
					{
						if (allowCancel)
							world.CancelInputMode();
					}
					else
						world.OrderGenerator = new GuardOrderGenerator(selectedActors,
							"Guard", "guard", Game.Settings.Game.MouseButtonPreference.Action);
				}

				guardButton.OnClick = () => Toggle(true);
				guardButton.OnKeyPress = _ => Toggle(false);
			}

			var scatterButton = widget.GetOrNull<ButtonWidget>("SCATTER");
			if (scatterButton != null)
			{
				var scatterFormUpState = ScatterFormUpState.Scatter;
				WidgetUtils.BindButtonIcon(scatterButton,
					() => scatterFormUpState == ScatterFormUpState.Scatter ? "scatter" : "form-up");

				var scatterLabel = scatterButton.GetOrNull<LabelWidget>("LABEL");
				if (scatterLabel != null)
					scatterLabel.GetText = () => FluentProvider.GetMessage(
						scatterFormUpState == ScatterFormUpState.Scatter ?
							"button-command-bar-scatter.label" : FormUpLabel);

				scatterButton.GetTooltipText = () => FluentProvider.GetMessage(
					scatterFormUpState == ScatterFormUpState.Scatter ?
						"button-command-bar-scatter.tooltip" : FormUpTooltip);
				scatterButton.GetTooltipDesc = () => FluentProvider.GetMessage(
					scatterFormUpState == ScatterFormUpState.Scatter ?
						"button-command-bar-scatter.tooltipdesc" : FormUpTooltipDesc);

				scatterButton.IsDisabled = () => { UpdateStateIfNecessary(); return scatterDisabled; };
				scatterButton.IsHighlighted = () => scatterHighlighted > 0;
				scatterButton.OnClick = () =>
				{
					if (highlightOnButtonPress)
						scatterHighlighted = 2;

					UpdateStateIfNecessary();
					var queued = Game.GetModifierKeys().HasModifier(Modifiers.Shift);
					var commandIssued = false;
					if (scatterFormUpState == ScatterFormUpState.Scatter)
					{
						PerformKeyboardOrderOnSelection(a => new Order("Scatter", a, queued));
						commandIssued = selectedActors.Any(a => a.Info.HasTraitInfo<IMoveInfo>());
					}
					else
						commandIssued = PerformFormUpOrderOnSelection(queued);

					scatterFormUpState = ScatterFormUpTogglePolicy.Next(scatterFormUpState, commandIssued);
				};

				scatterButton.OnKeyPress = ki => { scatterHighlighted = 2; scatterButton.OnClick(); };
			}

			var deployButton = widget.GetOrNull<ButtonWidget>("DEPLOY");
			if (deployButton != null)
			{
				WidgetUtils.BindButtonIcon(deployButton);

				deployButton.IsDisabled = () =>
				{
					UpdateStateIfNecessary();

					var queued = Game.GetModifierKeys().HasModifier(Modifiers.Shift);
					return !selectedDeploys.Any(pair => pair.Trait.CanIssueDeployOrder(pair.Actor, queued));
				};

				deployButton.IsHighlighted = () => deployHighlighted > 0;
				deployButton.OnClick = () =>
				{
					if (highlightOnButtonPress)
						deployHighlighted = 2;

					var queued = Game.GetModifierKeys().HasModifier(Modifiers.Shift);
					PerformDeployOrderOnSelection(queued);
				};

				deployButton.OnKeyPress = ki => { deployHighlighted = 2; deployButton.OnClick(); };
			}

			var stopButton = widget.GetOrNull<ButtonWidget>("STOP");
			if (stopButton != null)
			{
				WidgetUtils.BindButtonIcon(stopButton);

				stopButton.IsDisabled = () => { UpdateStateIfNecessary(); return stopDisabled; };
				stopButton.IsHighlighted = () => stopHighlighted > 0;
				stopButton.OnClick = () =>
				{
					if (highlightOnButtonPress)
						stopHighlighted = 2;

					PerformKeyboardOrderOnSelection(a => new Order("Stop", a, false));
				};

				stopButton.OnKeyPress = ki => { stopHighlighted = 2; stopButton.OnClick(); };
			}

			var queueOrdersButton = widget.GetOrNull<ButtonWidget>("QUEUE_ORDERS");
			if (queueOrdersButton != null)
			{
				WidgetUtils.BindButtonIcon(queueOrdersButton);

				queueOrdersButton.IsDisabled = () => { UpdateStateIfNecessary(); return waypointModeDisabled; };
				queueOrdersButton.IsHighlighted = () => !queueOrdersButton.IsDisabled() && IsForceModifiersActive(Modifiers.Shift);
				queueOrdersButton.OnClick = () =>
				{
					if (queueOrdersButton.IsHighlighted())
						world.CancelInputMode();
					else
						world.OrderGenerator = new ForceModifiersOrderGenerator(Modifiers.Shift, false);
				};
			}

			var cancelBuildButton = widget.GetOrNull<ButtonWidget>("CANCEL_BUILD");
			if (cancelBuildButton != null)
			{
				WidgetUtils.BindButtonIcon(cancelBuildButton);
				cancelBuildButton.IsDisabled = () => world.LocalPlayer == null ||
					(world.OrderGenerator is not PlaceBuildingOrderGenerator &&
						Ui.Root.GetOrNull<ProductionPaletteWidget>("PRODUCTION_PALETTE")?.CanCancelSelectedCategoryProduction != true);
				cancelBuildButton.OnClick = () =>
				{
					if (world.LocalPlayer == null)
						return;

					if (world.OrderGenerator is PlaceBuildingOrderGenerator)
					{
						// Leaving placement preserves the completed building for another attempt.
						world.CancelInputMode();
						return;
					}

					Ui.Root.GetOrNull<ProductionPaletteWidget>("PRODUCTION_PALETTE")?.CancelSelectedCategoryProduction();
				};
			}

			var deselectButton = widget.GetOrNull<ButtonWidget>("DESELECT");
			if (deselectButton != null)
			{
				WidgetUtils.BindButtonIcon(deselectButton);
				deselectButton.IsDisabled = () => world.Selection.Actors.Count == 0;
				deselectButton.OnClick = () => world.Selection.Clear();
			}

			var escapeButton = widget.GetOrNull<ButtonWidget>("ESCAPE");
			if (escapeButton != null)
			{
				WidgetUtils.BindButtonIcon(escapeButton);
				escapeButton.OnClick = SendVirtualEscape;
			}

			var keyOverrides = widget.GetOrNull<LogicKeyListenerWidget>("MODIFIER_OVERRIDES");
			if (keyOverrides != null)
			{
				var noShiftButtons = new[] { guardButton, deployButton, scatterButton, attackMoveButton };
				var keyUpButtons = new[] { guardButton, attackMoveButton };
				keyOverrides.AddHandler(e =>
				{
					// HACK: allow command buttons to be triggered if the shift (queue order modifier) key is held
					if (e.Modifiers.HasModifier(Modifiers.Shift))
					{
						var eNoShift = e;
						eNoShift.Modifiers &= ~Modifiers.Shift;

						foreach (var b in noShiftButtons)
						{
							// Button is not used by this mod
							if (b == null)
								continue;

							// Button is not valid for this event
							if (b.IsDisabled() || !b.Key.IsActivatedBy(eNoShift))
								continue;

							// Event is not valid for this button
							if (!(b.DisableKeyRepeat ^ e.IsRepeat) || (e.Event == KeyInputEvent.Up && !keyUpButtons.Contains(b)))
								continue;

							b.OnKeyPress(e);
							return true;
						}
					}

					// HACK: Attack move can be triggered if the ctrl (assault move modifier)
					// or shift (queue order modifier) keys are pressed, on both key down and key up
					var eNoMods = e;
					eNoMods.Modifiers &= ~(Modifiers.Ctrl | Modifiers.Shift);

					if (attackMoveButton != null && !attackMoveDisabled && attackMoveButton.Key.IsActivatedBy(eNoMods))
					{
						attackMoveButton.OnKeyPress(e);
						return true;
					}

					return false;
				});
			}
		}

		public static void SendVirtualEscape()
		{
			Ui.HandleKeyPress(new KeyInput { Event = KeyInputEvent.Down, Key = Keycode.ESCAPE, Modifiers = Modifiers.None, IsTouch = true });
			Ui.HandleKeyPress(new KeyInput { Event = KeyInputEvent.Up, Key = Keycode.ESCAPE, Modifiers = Modifiers.None, IsTouch = true });
		}

		public override void Tick()
		{
			if (deployHighlighted > 0)
				deployHighlighted--;

			if (scatterHighlighted > 0)
				scatterHighlighted--;

			if (stopHighlighted > 0)
				stopHighlighted--;

			base.Tick();
		}

		bool IsForceModifiersActive(Modifiers modifiers)
		{
			if (world.OrderGenerator is ForceModifiersOrderGenerator fmog && fmog.Modifiers.HasFlag(modifiers))
				return true;

			return world.OrderGenerator is UnitOrderGenerator && Game.GetModifierKeys().HasFlag(modifiers);
		}

		public static bool HasGroundLandingSelection(World world)
		{
			if (world?.LocalPlayer == null)
				return false;

			var any = false;
			foreach (var actor in world.Selection.Actors)
			{
				if (actor.Owner != world.LocalPlayer || !actor.IsInWorld || actor.IsDead)
					continue;

				var aircraft = actor.Info.TraitInfoOrDefault<AircraftInfo>();
				if (aircraft == null || !aircraft.VTOL || !aircraft.CanHover || !aircraft.CanForceLand ||
					aircraft.LandableTerrainTypes.Count == 0)
					return false;

				any = true;
			}

			return any;
		}

		void UpdateStateIfNecessary()
		{
			if (selectionHash == world.Selection.Hash)
				return;

			selectedActors = world.Selection.Actors
				.Where(a => a.Owner == world.LocalPlayer && a.IsInWorld && !a.IsDead)
				.ToArray();

			attackMoveDisabled = !selectedActors.Any(a => a.Info.HasTraitInfo<AttackMoveInfo>() && a.Info.HasTraitInfo<AutoTargetInfo>());
			guardDisabled = !selectedActors.Any(a => a.Info.HasTraitInfo<GuardInfo>() && a.Info.HasTraitInfo<AutoTargetInfo>());
			forceMoveDisabled = !selectedActors.Any(a => a.Info.HasTraitInfo<MobileInfo>() || a.Info.HasTraitInfo<AircraftInfo>());
			forceAttackDisabled = !selectedActors.Any(a => a.Info.HasTraitInfo<AttackBaseInfo>());
			scatterDisabled = !selectedActors.Any(a => a.Info.HasTraitInfo<IMoveInfo>());

			selectedDeploys = selectedActors
				.SelectMany(a => a.TraitsImplementing<IIssueDeployOrder>()
					.Select(d => new TraitPair<IIssueDeployOrder>(a, d)))
				.ToArray();

			var cbbInfos = selectedActors.Select(a => a.Info.TraitInfoOrDefault<CommandBarBlacklistInfo>()).ToArray();
			stopDisabled = !cbbInfos.Any(i => i == null || !i.DisableStop);
			waypointModeDisabled = !cbbInfos.Any(i => i == null || !i.DisableWaypointMode);

			selectionHash = world.Selection.Hash;
		}

		void PerformKeyboardOrderOnSelection(Func<Actor, Order> f)
		{
			UpdateStateIfNecessary();

			var orders = selectedActors
				.Select(f)
				.ToArray();

			foreach (var o in orders)
				world.IssueOrder(o);

			orders.PlayVoiceForOrders();
		}

		bool PerformFormUpOrderOnSelection(bool queued)
		{
			UpdateStateIfNecessary();
			var candidates = selectedActors
				.Where(actor => actor.TraitOrDefault<Mobile>() != null || actor.TraitOrDefault<Aircraft>() != null)
				.OrderBy(actor => actor.ActorID)
				.ToArray();
			if (candidates.Length == 0)
				return false;

			var usedCells = new HashSet<CPos>();
			var orders = new List<Order>(candidates.Length);
			var groups = candidates
				.GroupBy(actor => actor.TraitOrDefault<Mobile>() is Mobile mobile ?
					"mobile:" + mobile.Info.Locomotor : "aircraft")
				.OrderBy(group => group.Key, StringComparer.Ordinal);

			foreach (var group in groups)
			{
				var actors = group.ToArray();
				var layer = actors[0].Location.Layer;
				var center = new CPos(
					(int)(actors.Sum(actor => (long)actor.Location.X) / actors.Length),
					(int)(actors.Sum(actor => (long)actor.Location.Y) / actors.Length),
					layer);

				var assignments = FormationOrderPolicy.Assign(
					actors,
					actor => actor.ActorID,
					actor => actor.Location,
					center,
					(actor, cell) =>
					{
						if (usedCells.Contains(cell) || !world.Map.Contains(cell))
							return false;

						var mobile = actor.TraitOrDefault<Mobile>();
						return mobile == null || (mobile.CanStayInCell(cell) &&
							mobile.CanEnterCell(cell, check: BlockedByActor.Immovable));
					});

				foreach (var assignment in assignments)
				{
					usedCells.Add(assignment.Cell);
					orders.Add(new Order("Move", assignment.Unit,
						Target.FromCell(world, assignment.Cell), queued));
				}
			}

			if (orders.Count > 0 && world.OrderGenerator is ForceModifiersOrderGenerator forceMode && forceMode.IsForceAttackTargeting)
				world.CancelInputMode();

			foreach (var order in orders)
				world.IssueOrder(order);

			orders.ToArray().PlayVoiceForOrders();
			return orders.Count > 0;
		}

		void PerformDeployOrderOnSelection(bool queued)
		{
			UpdateStateIfNecessary();

			var candidates = selectedDeploys
				.Where(pair => pair.Trait.CanIssueDeployOrder(pair.Actor, queued))
				.ToArray();

			var orders = BatchDeployOrderPolicy.CreateOrders(candidates, queued);

			if (orders.Length > 0 && world.OrderGenerator is ForceModifiersOrderGenerator forceMode && forceMode.IsForceAttackTargeting)
				world.CancelInputMode();

			foreach (var o in orders)
				world.IssueOrder(o);

			orders.PlayVoiceForOrders();
		}
	}
}

using System.Collections.Generic;
using System.Linq;
using OpenRA.Mods.Common.Traits;
using OpenRA.Traits;

namespace OpenRA.Mods.Common.Orders
{
	public enum RetailMouseCommand { Normal, AttackMove, Guard }

	public static class RetailMouseOrderPolicy
	{
		public static RetailMouseCommand Resolve(bool enabled, Modifiers modifiers)
		{
			if (!enabled || !modifiers.HasModifier(Modifiers.Ctrl)) return RetailMouseCommand.Normal;
			if (modifiers.HasModifier(Modifiers.Alt)) return RetailMouseCommand.Guard;
			return modifiers.HasModifier(Modifiers.Shift) ? RetailMouseCommand.AttackMove : RetailMouseCommand.Normal;
		}
	}

	// Uses existing synchronized orders; Ctrl+Shift is a command chord, not a queued force attack.
	public sealed class RetailMouseOrderGenerator : UnitOrderGenerator
	{
		readonly RetailMouseCommand command;
		readonly bool queued;
		public RetailMouseOrderGenerator(RetailMouseCommand command, bool queued)
		{
			this.command = command;
			this.queued = queued;
		}

		public override IEnumerable<Order> Order(World world, CPos cell, int2 worldPixel, MouseInput mi)
		{
			var subjects = world.Selection.Actors.Where(a => a.IsInWorld && !a.IsDead && a.Owner == world.LocalPlayer).ToArray();
			if (command == RetailMouseCommand.Guard)
			{
				var target = world.ScreenMap.ActorsAtMouse(mi).Select(a => a.Actor)
					.FirstOrDefault(a => a.IsInWorld && !a.IsDead && !world.FogObscures(a) &&
						a.AppearsFriendlyTo(world.LocalPlayer.PlayerActor) && a.Info.HasTraitInfo<GuardableInfo>());
				if (target != null)
				{
					var guards = subjects.Where(a => a != target && a.Info.HasTraitInfo<GuardInfo>()).ToArray();
					if (guards.Length > 0)
						yield return new Order("Guard", null, Target.FromActor(target), queued, null, guards);
					yield break;
				}
			}

			var attackers = subjects.Where(a => a.Info.HasTraitInfo<AttackMoveInfo>()).ToArray();
			if (attackers.Length > 0)
				yield return new Order("AttackMove", null, Target.FromCell(world, world.Map.Clamp(cell)), queued, null, attackers);
		}

		public override bool InputOverridesSelection(World world, int2 xy, MouseInput mi) => true;
		public override bool ClearSelectionOnLeftClick => false;
		public override string GetCursor(World world, CPos cell, int2 worldPixel, MouseInput mi) => command == RetailMouseCommand.Guard ? "guard" : "attackmove";
	}
}

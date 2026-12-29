// Copyright (c) The OpenRA Developers and Contributors
// Licensed under the GNU General Public License, version 3 or later.

using System;
using System.Collections.Generic;
using System.Linq;
using OpenRA.Activities;
using OpenRA.Mods.Cnc.Traits;
using OpenRA.Mods.Common;
using OpenRA.Mods.Common.Traits;
using OpenRA.Traits;

namespace OpenRA.Mods.Cnc.Activities
{
	sealed class ChronoMove : Activity
	{
		const int SearchRadius = 10;
		const int SearchBudget = 1024;
		const int RetryDelay = 8;
		readonly PortableChrono chrono;
		readonly Mobile mobile;
		readonly MobileMoveRequest request;
		bool jumped;
		Teleport pendingTeleport;
		Target lastVisibleTarget;
		CPos lastVisibleCell;
		int retryTicks;

		public ChronoMove(Actor self, PortableChrono chrono, MobileMoveRequest request)
		{
			this.chrono = chrono;
			this.request = request;
			mobile = self.Trait<Mobile>();
			IsInterruptible = request.Kind != MobileMoveKind.Return && request.Kind != MobileMoveKind.Local;
			if (request.Target.Type != TargetType.Actor || request.Target.Actor.CanBeViewedByPlayer(self.Owner))
			{
				if (request.Target.IsValidFor(self))
				{
					lastVisibleTarget = Target.FromTargetPositions(request.Target);
					lastVisibleCell = request.Target.Type == TargetType.Actor ? request.Target.Actor.Location :
						self.World.Map.CellContaining(request.Target.CenterPosition);
				}
			}
			if (!lastVisibleTarget.IsValidFor(self) && request.InitialTargetPosition.HasValue)
			{
				lastVisibleTarget = Target.FromPos(request.InitialTargetPosition.Value);
				lastVisibleCell = self.World.Map.CellContaining(request.InitialTargetPosition.Value);
			}
		}

		protected override void OnFirstRun(Actor self) { mobile.MoveResult = MoveResult.InProgress; }

		bool Complete(MoveResult result)
		{
			mobile.MoveResult = result;
			return true;
		}

		public override bool Tick(Actor self)
		{
			if (IsCanceling || self.IsDead || chrono.IsTraitDisabled || mobile.IsTraitDisabled)
				return Complete(MoveResult.CompleteCanceled);

			var observed = request.Target.Recalculate(self.Owner, out var hidden);
			var useLastVisible = hidden || !observed.IsValidFor(self) ||
				observed.Type == TargetType.Actor && !observed.Actor.CanBeViewedByPlayer(self.Owner);
			if (!useLastVisible)
			{
				lastVisibleTarget = Target.FromTargetPositions(observed);
				lastVisibleCell = observed.Type == TargetType.Actor ? observed.Actor.Location :
					self.World.Map.CellContaining(observed.CenterPosition);
			}
			else if (request.Kind == MobileMoveKind.Enter || !lastVisibleTarget.IsValidFor(self))
				return Complete(MoveResult.CompleteCanceled);

			var target = useLastVisible ? lastVisibleTarget : observed;
			if (pendingTeleport != null)
			{
				jumped = pendingTeleport.Successful;
				pendingTeleport = null;
				if (!jumped)
					return Retry();
			}

			if (!chrono.CanTeleport || mobile.IsTraitPaused)
				return false;

			if (jumped && (request.Kind == MobileMoveKind.Cell || request.Kind == MobileMoveKind.Return || request.Kind == MobileMoveKind.Local))
				return Complete(MoveResult.CompleteDestinationReached);

			if (retryTicks > 0)
			{
				retryTicks--;
				return false;
			}

			var position = target.CenterPosition + request.Offset;
			var cell = request.Kind == MobileMoveKind.Cell || request.Kind == MobileMoveKind.Return ? request.Cell :
				request.Kind == MobileMoveKind.Onto || request.Kind == MobileMoveKind.Local ?
					new CPos(self.World.Map.CellContaining(position).X, self.World.Map.CellContaining(position).Y,
						request.Kind == MobileMoveKind.Local ? request.Cell.Layer : lastVisibleCell.Layer) : lastVisibleCell;

			if (request.Kind == MobileMoveKind.Enter || request.Kind == MobileMoveKind.Local || request.Kind == MobileMoveKind.Return)
			{
				if (request.Kind == MobileMoveKind.Enter)
				{
					// Enter has already reserved the target. Keep our source occupancy until
					// its completion callback removes us, exactly as LocalMoveIntoTarget does.
					if (target.Type != TargetType.Actor || !mobile.CanEnterTargetNow(self, target))
						return Complete(MoveResult.CompleteCanceled);
					position = target.Positions.ClosestToIgnoringPath(self.CenterPosition);
				}
				else
				{
					if (!TryLanding(self, cell, out var chosenSubCell))
						return Retry();
					if (request.Kind == MobileMoveKind.Return || mobile.Info.LocomotorInfo.SharesCell)
						position = CellPosition(self, cell, chosenSubCell);
				}

				if (request.Kind == MobileMoveKind.Enter && jumped && self.CenterPosition != position)
					return Complete(MoveResult.CompleteCanceled);

				if (self.CenterPosition == position)
					return Complete(MoveResult.CompleteDestinationReached);

				var origin = self.CenterPosition;
				if (request.Kind == MobileMoveKind.Return)
				{
					TryLanding(self, cell, out var chosenSubCell);
					mobile.SetPosition(self, cell, chosenSubCell);
				}
				mobile.SetCenterPosition(self, position);
				self.Generation++;
				Game.Sound.Play(SoundType.World, chrono.Info.ChronoshiftSound, origin);
				Game.Sound.Play(SoundType.World, chrono.Info.ChronoshiftSound, position);
				chrono.ResetChargeTime(origin, position);
				jumped = true;
				return false;
			}

			if (AtDestination(self, target, cell))
			{
				if (request.Facing.HasValue)
					mobile.Facing = request.Facing.Value;
				return request.Kind == MobileMoveKind.Follow && !useLastVisible ? false : Complete(MoveResult.CompleteDestinationReached);
			}

			CPos? best = null;
			SubCell bestSubCell = SubCell.Invalid;
			long bestDistance = long.MaxValue;
			foreach (var candidate in Candidates(self, target, cell).Take(SearchBudget))
			{
				if (!TryLanding(self, candidate, out var subCell))
					continue;

				var landingPosition = CellPosition(self, candidate, subCell);
				if ((request.Kind == MobileMoveKind.Range || request.Kind == MobileMoveKind.Follow) && !InRange(target, landingPosition))
					continue;

				var distance = (landingPosition - (request.Kind == MobileMoveKind.Range || request.Kind == MobileMoveKind.Follow ?
					self.CenterPosition : position)).LengthSquared;
				if (distance >= bestDistance)
					continue;

				best = candidate;
				bestSubCell = subCell;
				bestDistance = distance;
				// A clear requested cell always wins over its near-enough fallback.
				if (candidate == cell && request.Kind == MobileMoveKind.Cell)
					break;
			}

			if (!best.HasValue)
				return Retry();

			pendingTeleport = new Teleport(self, best.Value, null, chrono.Info.KillCargo, chrono.Info.FlashScreen,
				chrono.Info.ChronoshiftSound, destinationSubCell: bestSubCell, exactDestination: true, ignoreActor: request.IgnoreActor);
			QueueChild(pendingTeleport);
			return false;
		}

		bool Retry()
		{
			retryTicks = RetryDelay;
			return false;
		}

		bool InRange(Target target, WPos position)
			=> target.IsInRange(position, request.MaxRange) &&
				(request.MinRange == WDist.Zero || !target.IsInRange(position, request.MinRange));

		bool AtDestination(Actor self, Target target, CPos cell)
		{
			if (request.Kind == MobileMoveKind.Range || request.Kind == MobileMoveKind.Follow)
				return InRange(target, self.CenterPosition) && mobile.CanStayInCell(self.Location);
			if (request.Kind == MobileMoveKind.Adjacent)
				return self.Location == cell || OpenRA.Mods.Common.Util.AdjacentCells(self.World, target)
					.Any(c => new CPos(c.X, c.Y, cell.Layer) == self.Location);
			return self.Location == cell && self.CenterPosition == CellPosition(self, cell, mobile.ToSubCell);
		}

		IEnumerable<CPos> Candidates(Actor self, Target target, CPos cell)
		{
			if (request.Kind == MobileMoveKind.Adjacent)
				return OpenRA.Mods.Common.Util.AdjacentCells(self.World, target)
					.Select(c => new CPos(c.X, c.Y, cell.Layer)).OrderBy(c => c.X).ThenBy(c => c.Y);
			if (request.Kind == MobileMoveKind.Onto)
				return new[] { cell };

			var radius = request.Kind == MobileMoveKind.Range || request.Kind == MobileMoveKind.Follow ?
				(int)Math.Clamp(((long)request.MaxRange.Length + 1023) / 1024 + 1, 0, SearchRadius) :
				request.NearestCell ? SearchRadius : Math.Clamp(request.MaxRange.Length / 1024, 0, SearchRadius);
			return self.World.Map.FindTilesInCircle(cell, Math.Min(radius, self.World.Map.Grid.MaximumTileSearchRange));
		}

		bool TryLanding(Actor self, CPos cell, out SubCell subCell)
		{
			subCell = SubCell.FullCell;
			if (!self.World.Map.Contains(cell) || !self.Owner.Shroud.IsExplored(cell) ||
				(cell.Layer >= self.World.GetCustomMovementLayers().Length ||
					cell.Layer != 0 && (self.World.GetCustomMovementLayers()[cell.Layer] == null ||
						!self.World.GetCustomMovementLayers()[cell.Layer].EnabledForLocomotor(mobile.Info.LocomotorInfo))) ||
				!mobile.CanStayInCell(cell) || !mobile.CanEnterCell(cell, request.IgnoreActor ?? self))
				return false;

			if (mobile.Info.LocomotorInfo.SharesCell)
				subCell = mobile.GetAvailableSubCell(cell, mobile.ToSubCell, request.IgnoreActor ?? self);
			return subCell != SubCell.Invalid;
		}

		static WPos CellPosition(Actor self, CPos cell, SubCell subCell)
		{
			var center = cell.Layer == 0 ? self.World.Map.CenterOfCell(cell) :
				self.World.GetCustomMovementLayers()[cell.Layer].CenterOfCell(cell);
			return center + self.World.Map.Grid.OffsetOfSubCell(subCell);
		}

		Target VisibleTarget(Actor self)
		{
			var target = request.Target.Recalculate(self.Owner, out var hidden);
			return hidden || !target.IsValidFor(self) || target.Type == TargetType.Actor && !target.Actor.CanBeViewedByPlayer(self.Owner)
				? lastVisibleTarget : target;
		}

		public override IEnumerable<Target> GetTargets(Actor self) { yield return VisibleTarget(self); }

		public override IEnumerable<TargetLineNode> TargetLineNodes(Actor self)
		{
			if (request.TargetLineColor.HasValue)
				yield return new TargetLineNode(VisibleTarget(self), request.TargetLineColor.Value);
		}
	}
}

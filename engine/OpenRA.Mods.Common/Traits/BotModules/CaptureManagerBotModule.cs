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
using OpenRA.Traits;

namespace OpenRA.Mods.Common.Traits
{
	[TraitLocation(SystemActors.Player)]
	[Desc("Manages AI capturing logic.")]
	public class CaptureManagerBotModuleInfo : ConditionalTraitInfo
	{
		[Desc("Actor types that can capture other actors (via `Captures`).",
			"Leave this empty to disable capturing.")]
		public readonly HashSet<string> CapturingActorTypes = new();

		[Desc("Actor types that can be targeted for capturing.",
			"Leave this empty to include all actors.")]
		public readonly HashSet<string> CapturableActorTypes = new();

		[Desc("Strategic capture targets to prioritize, including enemy-owned targets.")]
		public readonly HashSet<string> PriorityCaptureActorTypes = new();

		[Desc("Unit to request when a strategic capture target exists and no capturer is available.")]
		public readonly string PriorityCaptureUnit = null;

		[Desc("Minimum delay (in ticks) between trying to capture with CapturingActorTypes.")]
		public readonly int MinimumCaptureDelay = 375;

		[Desc("Maximum number of options to consider for capturing.",
			"If a value less than 1 is given 1 will be used instead.")]
		public readonly int MaximumCaptureTargetOptions = 10;

		[Desc("Should visibility (Shroud, Fog, Cloak, etc) be considered when searching for capturable targets?")]
		public readonly bool CheckCaptureTargetsForVisibility = true;

		[Desc("Player relationships that capturers should attempt to target.")]
		public readonly PlayerRelationship CapturableRelationships = PlayerRelationship.Enemy | PlayerRelationship.Neutral;

		public override object Create(ActorInitializer init) { return new CaptureManagerBotModule(init.Self, this); }
	}

	public class CaptureManagerBotModule : ConditionalTrait<CaptureManagerBotModuleInfo>, IBotTick, INotifyActorDisposing
	{
		readonly World world;
		readonly Player player;
		readonly Predicate<Actor> unitCannotBeOrderedOrIsIdle;
		readonly int maximumCaptureTargetOptions;
		int minCaptureDelayTicks;

		// Units that the bot already knows about and has given a capture order. Any unit not on this list needs to be given a new order.
		readonly List<Actor> activeCapturers = new();

		readonly ActorIndex.OwnerAndNamesAndTrait<CapturesInfo> capturingActors;

		public CaptureManagerBotModule(Actor self, CaptureManagerBotModuleInfo info)
			: base(info)
		{
			world = self.World;
			player = self.Owner;

			if (world.Type == WorldType.Editor)
				return;

			unitCannotBeOrderedOrIsIdle = a => a.Owner != player || a.IsDead || !a.IsInWorld || a.IsIdle;

			maximumCaptureTargetOptions = Math.Max(1, Info.MaximumCaptureTargetOptions);

			capturingActors = new ActorIndex.OwnerAndNamesAndTrait<CapturesInfo>(world, Info.CapturingActorTypes, player);
		}

		protected override void TraitEnabled(Actor self)
		{
			// Avoid all AIs reevaluating assignments on the same tick, randomize their initial evaluation delay.
			minCaptureDelayTicks = world.LocalRandom.Next(0, Info.MinimumCaptureDelay);
		}

		void IBotTick.BotTick(IBot bot)
		{
			if (--minCaptureDelayTicks <= 0)
			{
				minCaptureDelayTicks = Info.MinimumCaptureDelay;
				QueueCaptureOrders(bot);
			}
		}

		void QueueCaptureOrders(IBot bot)
		{
			if (Info.CapturingActorTypes.Count == 0 || player.WinState != WinState.Undefined)
				return;

			activeCapturers.RemoveAll(unitCannotBeOrderedOrIsIdle);

			var ownedCapturers = capturingActors.Actors
				.Where(a => !a.IsDead && a.IsInWorld)
				.ToArray();
			var capturers = ownedCapturers
				.Where(a => a.IsIdle && a.Info.HasTraitInfo<IPositionableInfo>() && !activeCapturers.Contains(a))
				.Select(a => new TraitPair<CaptureManager>(a, a.TraitOrDefault<CaptureManager>()))
				.Where(tp => tp.Trait != null)
				.ToArray();

			if (capturers.Length == 0 && (ownedCapturers.Length != 0 || Info.PriorityCaptureUnit == null))
				return;

			var priorityTargets = Info.PriorityCaptureActorTypes.Count == 0 ? Array.Empty<Actor>() : world.Actors
				.Where(a => Info.PriorityCaptureActorTypes.Contains(a.Info.Name) && IsCaptureCandidate(a)
					&& (player.RelationshipWith(a.Owner) & (PlayerRelationship.Enemy | PlayerRelationship.Neutral)) != 0)
				.ToArray();

			if (capturers.Length == 0)
			{
				if (priorityTargets.Length > 0)
					RequestPriorityCapturer(bot);

				return;
			}

			var targetOptions = world.Actors
				.Where(a => IsCaptureCandidate(a) && Info.CapturableRelationships.HasRelationship(player.RelationshipWith(a.Owner))
					&& (Info.CapturableActorTypes.Count == 0 || Info.CapturableActorTypes.Contains(a.Info.Name)))
				.OrderByDescending(a => a.GetSellValue())
				.ToArray();

			foreach (var capturer in capturers)
			{
				var targetActor = priorityTargets.Where(a => CanCapture(capturer.Trait, a)).ClosestToWithPathFrom(capturer.Actor)
					?? targetOptions.Where(a => CanCapture(capturer.Trait, a)).Take(maximumCaptureTargetOptions).ClosestToWithPathFrom(capturer.Actor);
				if (targetActor == null)
					continue;

				bot.QueueOrder(new Order("CaptureActor", capturer.Actor, Target.FromActor(targetActor), true));
				AIUtils.BotDebug("AI ({0}): Ordered {1} to capture {2}", player.ClientIndex, capturer.Actor, targetActor);
				activeCapturers.Add(capturer.Actor);
			}
		}

		bool IsCaptureCandidate(Actor actor)
		{
			return actor.IsInWorld && !actor.IsDead && !actor.Owner.Spectating && actor.Owner != player
				&& (!Info.CheckCaptureTargetsForVisibility || actor.CanBeViewedByPlayer(player));
		}

		static bool CanCapture(CaptureManager capturer, Actor target)
		{
			var manager = target.TraitOrDefault<CaptureManager>();
			return manager != null && capturer.CanTarget(manager);
		}

		void RequestPriorityCapturer(IBot bot)
		{
			var unit = Info.PriorityCaptureUnit;
			var builder = player.PlayerActor.TraitsImplementing<IBotRequestUnitProduction>().FirstEnabledTraitOrDefault();
			if (builder == null || builder.RequestedProductionCount(bot, unit) > 0)
				return;

			var queues = AIUtils.FindQueuesByCategory(player).SelectMany(group => group).ToArray();
			if (!queues.Any(q => q.AllQueued().Any(item => item.Item == unit))
				&& queues.Any(q => q.BuildableItems().Any(item => item.Name == unit)))
				builder.RequestUnitProduction(bot, unit);
		}

		void INotifyActorDisposing.Disposing(Actor self)
		{
			capturingActors.Dispose();
		}
	}
}

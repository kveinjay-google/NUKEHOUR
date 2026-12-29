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
using OpenRA.Mods.Common.Traits;
using OpenRA.Network;
using OpenRA.Primitives;
using OpenRA.Widgets;

namespace OpenRA.Mods.Common.Widgets.Logic
{
	public class GameTimerLogic : ChromeLogic
	{
		[FluentReference]
		const string Paused = "label-paused";

		[FluentReference]
		const string MaxSpeed = "label-max-speed";

		[FluentReference("percentage")]
		const string Speed = "label-replay-speed";

		[FluentReference("percentage")]
		const string Complete = "label-replay-complete";

		[FluentReference]
		const string ObservationStopped = "label-observation-stopped";
		[FluentReference]
		const string ObservationCompleted = "label-observation-completed";
		[FluentReference]
		const string ObservationCatchingUp = "label-observation-catching-up";
		[FluentReference]
		const string ObservationLive = "label-observation-live";

		public static string LiveObservationStatusKey(bool error, bool completed, int latest, int current) =>
			error ? ObservationStopped : completed && current >= latest ? ObservationCompleted :
			(completed && current < latest) || latest > (long)current + 30 ? ObservationCatchingUp : ObservationLive;

		[ObjectCreator.UseCtor]
		public GameTimerLogic(Widget widget, ModData modData, OrderManager orderManager, World world)
		{
			var live = orderManager.Connection as LiveReplayConnection;
			string LiveStatus() => FluentProvider.GetMessage(LiveObservationStatusKey(
				live.Error != null, live.Completed, live.LatestFrame, orderManager.NetFrameNumber));
			var timer = widget.GetOrNull<LabelWidget>("GAME_TIMER");
			var status = widget.GetOrNull<LabelWidget>("GAME_TIMER_STATUS");
			var tlm = world.WorldActor.TraitOrDefault<TimeLimitManager>();
			var startTick = Ui.LastTickTime.Value;

			bool ShouldShowStatus() => (world.Paused || world.ReplayTimestep != world.Timestep)
				&& (Ui.LastTickTime.Value - startTick) / 1000 % 2 == 0;

			bool Paused() => world.Paused || world.ReplayTimestep == 0;

			var pausedText = FluentProvider.GetMessage(GameTimerLogic.Paused);
			var maxSpeedText = FluentProvider.GetMessage(MaxSpeed);
			var speedText = new CachedTransform<int, string>(p =>
					FluentProvider.GetMessage(Speed, "percentage", p));

			if (timer != null)
			{
				timer.GetText = () =>
				{
					if (status == null && live != null)
						return LiveStatus();
					if (status == null && Paused() && ShouldShowStatus())
						return pausedText;

					var peaceRemaining = PeaceTime.Remaining(world);
					if (peaceRemaining > 0)
						return FluentProvider.GetMessage("match-options-peace-countdown", "time", WidgetUtils.FormatTime(peaceRemaining, world.Timestep));

					var timeLimit = tlm?.TimeLimit ?? 0;
					var displayTick = timeLimit > 0 ? timeLimit - world.WorldTick : world.WorldTick;
					return WidgetUtils.FormatTime(Math.Max(0, displayTick), world.Timestep);
				};
			}

			if (status != null)
			{
				// Blink the status line
				status.IsVisible = () => live != null || ShouldShowStatus();
				status.GetText = () =>
				{
					if (live != null)
						return LiveStatus();
					if (Paused())
						return pausedText;

					if (world.ReplayTimestep == 1)
						return maxSpeedText;

					return speedText.Update(world.Timestep * 100 / world.ReplayTimestep);
				};
			}

			var timerText = new CachedTransform<int, string>(p =>
				FluentProvider.GetMessage(Complete, "percentage", p));
			if (timer is LabelWithTooltipWidget timerTooltip)
			{
				var connection = orderManager.Connection as ReplayConnection;
				if (connection != null && connection.FinalGameTick != 0)
					timerTooltip.GetTooltipText = () => timerText.Update(world.WorldTick * 100 / connection.FinalGameTick);
				else if (connection != null && connection.TickCount != 0)
					timerTooltip.GetTooltipText = () => timerText.Update(orderManager.NetFrameNumber * 100 / connection.TickCount);
				else
					timerTooltip.GetTooltipText = null;
			}
		}
	}
}

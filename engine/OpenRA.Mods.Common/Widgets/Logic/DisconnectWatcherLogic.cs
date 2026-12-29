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
using OpenRA.Network;
using OpenRA.Widgets;

namespace OpenRA.Mods.Common.Widgets.Logic
{
	public class DisconnectWatcherLogic : ChromeLogic
	{
		[ObjectCreator.UseCtor]
		public DisconnectWatcherLogic(Widget widget, World world, OrderManager orderManager)
		{
			var status = widget.GetOrNull<ReconnectStatusWidget>("RECONNECT_PANEL");
			var legacyStatus = widget.GetOrNull<LabelWidget>("RECONNECT_STATUS");
			Func<bool> visible = () => Game.ActiveOrderManager?.Connection is NetworkConnection active &&
				active.IsReconnectAttempt && !active.CanIssueGameplayOrders && !active.ReconnectFailed;
			Func<string> getStatus = () =>
			{
				var manager = Game.ActiveOrderManager;
				if (manager?.Connection is not NetworkConnection active) return "";
				if (active.IsCatchingUp && active.CatchupTargetFrame > 0)
					return FluentProvider.GetMessage("label-reconnect-progress", "percent",
						(int)Math.Clamp(100L * manager.NetFrameNumber / active.CatchupTargetFrame, 0, 99));
				return FluentProvider.GetMessage("label-reconnect-connecting", "seconds", Game.ReconnectRemainingSeconds);
			};
			if (status != null)
			{
				status.IsVisible = visible;
				status.GetStatus = getStatus;
			}
			if (legacyStatus != null)
			{
				legacyStatus.IsVisible = visible;
				legacyStatus.GetText = getStatus;
			}
			var disconnected = false;
			widget.Get<LogicTickerWidget>("DISCONNECT_WATCHER").OnTick = () =>
			{
				var activeManager = Game.ActiveOrderManager;
				if (activeManager?.Connection is not NetworkConnection connection)
					return;

				if (disconnected || connection.ConnectionState != ConnectionState.NotConnected)
					return;

				if (Game.CanRecoverConnection(activeManager))
					return;

				Game.RunAfterTick(() =>
				{
					// Recovery can replace the manager between queuing and executing this callback.
					if (!ReferenceEquals(Game.ActiveOrderManager, activeManager) ||
						connection.ConnectionState != ConnectionState.NotConnected || Game.CanRecoverConnection(activeManager))
					{
						disconnected = false;
						return;
					}

					Ui.OpenWindow("CONNECTIONFAILED_PANEL", new WidgetArgs
					{
						{ "orderManager", activeManager },
						{ "password", CurrentServerSettings.Password },
						{ "connection", connection },
						{ "onAbort", null },
						{ "onQuit", () => IngameMenuLogic.OnQuit(world) },
						{ "onRetry", null }
					});
				});

				disconnected = true;
			};
		}
	}
}

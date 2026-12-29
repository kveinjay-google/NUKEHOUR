#region Copyright & License Information
/* Copyright (c) The OpenRA Developers and Contributors. GPL version 3 or later. */
#endregion

using System;
using OpenRA.Network;

namespace OpenRA.Mods.Common.Widgets.Logic
{
	// A transport handshake precedes server admission (password, version and capacity checks).
	// Keep the browser below the connecting window until the server includes us in its lobby.
	public sealed class OnlineConnectionAdmission
	{
		readonly OrderManager manager;
		readonly Func<ConnectionState> connectionState;
		readonly Action connected;
		readonly Action failed;
		readonly Action<Action> runAfterTick;
		bool finished;
		bool cancelled;

		public OnlineConnectionAdmission(OrderManager manager, Func<ConnectionState> connectionState,
			Action connected, Action failed, Action<Action> runAfterTick)
		{
			this.manager = manager ?? throw new ArgumentNullException(nameof(manager));
			this.connectionState = connectionState ?? throw new ArgumentNullException(nameof(connectionState));
			this.connected = connected ?? throw new ArgumentNullException(nameof(connected));
			this.failed = failed ?? throw new ArgumentNullException(nameof(failed));
			this.runAfterTick = runAfterTick ?? throw new ArgumentNullException(nameof(runAfterTick));
		}

		public void Observe(OrderManager candidate)
		{
			if (ReferenceEquals(candidate, manager))
				Tick();
		}

		public void Tick()
		{
			if (finished)
				return;

			var state = connectionState();
			if (state == ConnectionState.NotConnected)
			{
				// Game reports transport closure before its usual order receive pass.
				// Drain the final ServerError/AuthenticationError before choosing the message.
				manager.Connection.Receive(manager);
				Finish(failed);
			}
			else if (manager.ServerError != null)
				Finish(failed);
			else if (state == ConnectionState.Connected && manager.LocalClient != null)
				Finish(connected);
		}

		void Finish(Action callback)
		{
			// Closing the window disposes its logic; mark terminal before invoking callbacks.
			if (finished)
				return;
			finished = true;
			// Window removal must happen outside Widget.TickOuter's child-list iteration.
			runAfterTick(() =>
			{
				if (!cancelled)
					callback();
			});
		}

		public void Cancel()
		{
			cancelled = true;
			finished = true;
		}
	}
}

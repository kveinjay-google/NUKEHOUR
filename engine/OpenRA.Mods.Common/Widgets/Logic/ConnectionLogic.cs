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
using OpenRA.Primitives;
using OpenRA.Widgets;

namespace OpenRA.Mods.Common.Widgets.Logic
{
	public class ConnectionLogic : ChromeLogic
	{
		[FluentReference("endpoint")]
		const string ConnectingToEndpoint = "label-connecting-to-endpoint";

		readonly Action onConnect;
		readonly Action onAbort;
		readonly Action<string> onRetry;
		readonly OnlineConnectionAdmission onlineAdmission;
		bool closed;

		// Transport completion starts admission checks; it does not prove room admission.
		public static int VisibleProgressStage(ConnectionState state) => state == ConnectionState.Connected ? 1 : 0;

		public static bool ShouldShowConnectingPanel(ConnectionTarget endpoint)
		{
			return !endpoint.IsLoopback;
		}

		void ConnectionStateChanged(OrderManager om, string password, NetworkConnection connection)
		{
			if (closed)
				return;
			if (onlineAdmission != null)
			{
				onlineAdmission.Observe(om);
				return;
			}

			if (connection.ConnectionState == ConnectionState.Connected)
			{
				CloseWindow();
				onConnect();
			}
			else if (connection.ConnectionState == ConnectionState.NotConnected)
			{
				CloseWindow();

				var switchPanel = CurrentServerSettings.ServerExternalMod != null ? "CONNECTION_SWITCHMOD_PANEL" : "CONNECTIONFAILED_PANEL";
				Ui.OpenWindow(switchPanel, new WidgetArgs()
				{
					{ "orderManager", om },
					{ "connection", connection },
					{ "password", password },
					{ "onAbort", onAbort },
					{ "onQuit", null },
					{ "rankedConnection", rankedConnection },
					{ "onRetry", onRetry }
				});
			}
		}

		readonly bool rankedConnection;

		internal static void StyleRankedConnection(Widget panel, bool ranked)
		{
			if (!ranked || panel.GetOrNull("RANKED_CONNECTION_FRAME") is not Widget frame)
				return;

			frame.Visible = true;
			foreach (var id in new[] { "TITLE", "CONNECTING_TITLE" })
				if (panel.GetOrNull<LabelWidget>(id) is LabelWidget title)
					title.Font = "SettingsBold";

			foreach (var id in new[] { "ABORT_BUTTON", "QUIT_BUTTON", "RETRY_BUTTON", "SWITCH_BUTTON" })
				if (panel.GetOrNull<ButtonWidget>(id) is ButtonWidget button)
				{
					button.Background = id is "RETRY_BUTTON" or "SWITCH_BUTTON" ? "cc-ranked-desktop-primary" : "cc-ranked-desktop-secondary";
					button.StretchBackground = true;
				}
		}

		void CloseWindow()
		{
			if (closed)
				return;
			closed = true;
			onlineAdmission?.Cancel();
			Game.ConnectionStateChanged -= ConnectionStateChanged;
			Ui.CloseWindow();
		}

		[ObjectCreator.UseCtor]
		public ConnectionLogic(Widget widget, ModData modData, ConnectionTarget endpoint, Action onConnect, Action onAbort, Action<string> onRetry,
			Action<OrderManager, NetworkConnection> onFailure = null, OrderManager orderManager = null, bool rankedConnection = false)
		{
			this.rankedConnection = rankedConnection;
			StyleRankedConnection(widget, rankedConnection);
			this.onConnect = onConnect;
			this.onAbort = onAbort;
			this.onRetry = onRetry;
			if (onFailure != null)
			{
				if (orderManager?.Connection is not NetworkConnection connection)
					throw new ArgumentException("Online admission requires the active network order manager.", nameof(orderManager));
				onlineAdmission = new OnlineConnectionAdmission(orderManager, () => connection.ConnectionState,
					() => { CloseWindow(); onConnect(); },
					() => { CloseWindow(); onFailure(orderManager, connection); }, Game.RunAfterTick);
			}
			widget.Visible = onlineAdmission != null || ShouldShowConnectingPanel(endpoint);

			Game.ConnectionStateChanged += ConnectionStateChanged;

			var panel = widget;
			panel.Get<ButtonWidget>("ABORT_BUTTON").OnClick = () =>
			{
				if (closed)
					return;
				CloseWindow();
				onAbort();
			};

			for (var index = 0; index < 3; index++)
			{
				var step = index;
				var label = widget.GetOrNull<LabelWidget>("CONNECTION_STEP_" + index);
				if (label == null)
					continue;
				label.GetColor = () =>
				{
					var stage = VisibleProgressStage((orderManager?.Connection as NetworkConnection)?.ConnectionState ?? ConnectionState.Connecting);
					return step < stage ? Color.FromArgb(132, 222, 182) : step == stage ? Color.FromArgb(255, 215, 126) : Color.FromArgb(174, 186, 202);
				};
				label.GetText = () =>
				{
					var stage = VisibleProgressStage((orderManager?.Connection as NetworkConnection)?.ConnectionState ?? ConnectionState.Connecting);
					var status = step < stage ? "complete" : step == stage ? "active" : "waiting";
					return FluentProvider.GetMessage("label-connection-step-" + step + "-" + status);
				};
			}

			var connectingDesc = FluentProvider.GetMessage(ConnectingToEndpoint, "endpoint", endpoint);
			widget.Get<LabelWidget>("CONNECTING_DESC").GetText = () => connectingDesc;
		}

		public override void Tick()
		{
			if (!closed)
				onlineAdmission?.Tick();
		}

		protected override void Dispose(bool disposing)
		{
			if (disposing)
			{
				closed = true;
				onlineAdmission?.Cancel();
				Game.ConnectionStateChanged -= ConnectionStateChanged;
			}
			base.Dispose(disposing);
		}

		public static void ConnectRanked(RankedMatchAssignment assignment, Action onConnect, Action onAbort)
		{
			var orderManager = Game.JoinRankedServer(assignment);
			Ui.OpenWindow("CONNECTING_PANEL", new WidgetArgs
			{
				{ "endpoint", assignment.Endpoint },
				{ "rankedConnection", true },
				{ "orderManager", orderManager },
				{ "onConnect", onConnect },
				{ "onAbort", onAbort },
				{ "onRetry", (Action<string>)(_ => ConnectRanked(assignment, onConnect, onAbort)) }
			});
		}

		public static void Connect(ConnectionTarget endpoint, string password, Action onConnect, Action onAbort,
			Action<OrderManager, NetworkConnection> onFailure = null)
		{
			var orderManager = Game.JoinServer(endpoint, password);
			Action<string> onRetry = newPassword => Connect(endpoint, newPassword, onConnect, onAbort, onFailure);

			Ui.OpenWindow("CONNECTING_PANEL", new WidgetArgs()
			{
				{ "endpoint", endpoint },
				{ "onConnect", onConnect },
				{ "onAbort", onAbort },
				{ "onRetry", onRetry },
				{ "onFailure", onFailure },
				{ "orderManager", orderManager }
			});
		}
	}

	public class ConnectionFailedLogic : ChromeLogic
	{
		[FluentReference("target")]
		const string CouldNotConnectToTarget = "label-could-not-connect-to-target";

		[FluentReference]
		const string UnknownError = "label-unknown-error";

		[FluentReference]
		const string PasswordRequired = "label-password-required";

		[FluentReference]
		const string ConnectionFailed = "label-connection-failed";

		[FluentReference]
		const string LocalGameInterrupted = "label-local-game-interrupted";

		[FluentReference]
		const string LocalSessionFailed = "label-local-session-failed";

		[FluentReference]
		const string LocalSessionBackgroundExpired = "label-local-session-background-expired";

		[FluentReference]
		const string JoinRoom = "button-directconnect-panel-join";

		[FluentReference]
		const string Cancel = "button-cancel";

		[FluentReference]
		const string Retry = "button-retry";

		[FluentReference]
		const string Abort = "button-connectionfailed-panel-abort";

		[FluentReference]
		const string ReconnectSynchronizationFailed = "notification-reconnect-synchronization-failed";

		public static string TransportErrorKey(string message, bool localSession = false, bool interruptedByBackground = false) => localSession
			? interruptedByBackground ? LocalSessionBackgroundExpired : LocalSessionFailed
			: message switch
		{
			"Failed to connect" or "Connection failed" => ConnectionFailed,
			"Reconnect synchronization failed" => ReconnectSynchronizationFailed,
			null => UnknownError,
			_ => message
		};

		readonly PasswordFieldWidget passwordField;
		bool passwordOffsetAdjusted;

		[ObjectCreator.UseCtor]
		public ConnectionFailedLogic(Widget widget, ModData modData, OrderManager orderManager,
			NetworkConnection connection, string password, Action onAbort, Action onQuit, Action<string> onRetry, bool rankedConnection = false)
		{
			ConnectionLogic.StyleRankedConnection(widget, rankedConnection);
			var panel = widget;
			var abortButton = panel.Get<ButtonWidget>("ABORT_BUTTON");
			var quitButton = panel.Get<ButtonWidget>("QUIT_BUTTON");
			var retryButton = panel.Get<ButtonWidget>("RETRY_BUTTON");
			var leaving = false;
			retryButton.GetText = () => FluentProvider.GetMessage(orderManager.AuthenticationFailed ? JoinRoom : Retry);
			abortButton.GetText = () => FluentProvider.GetMessage(orderManager.AuthenticationFailed ? Cancel : Abort);

			abortButton.Visible = onAbort != null;
			abortButton.IsDisabled = () => leaving;
			abortButton.OnClick = () => { Ui.CloseWindow(); onAbort(); };

			quitButton.Visible = onQuit != null;
			quitButton.IsDisabled = () => leaving;
			quitButton.OnClick = () => { onQuit(); leaving = true; };

			retryButton.Visible = onRetry != null && !connection.IsLocalSession;
			retryButton.IsDisabled = () => leaving;
			retryButton.OnClick = () =>
			{
				var pass = passwordField != null && passwordField.IsVisible() ? passwordField.Text : password;

				Ui.CloseWindow();
				onRetry(pass);
			};

			var connectingDescText = connection.IsLocalSession ? "" : FluentProvider.GetMessage(CouldNotConnectToTarget, "target", connection.Target);
			widget.Get<LabelWidget>("CONNECTING_DESC").GetText = () => connectingDescText;
			// The password title already identifies the action; keep the input visible on short screens.
			widget.Get<LabelWidget>("CONNECTING_DESC").IsVisible = () => !connection.IsLocalSession && !orderManager.AuthenticationFailed;

			var connectionError = widget.Get<LabelWidget>("CONNECTION_ERROR");
			var connectionErrorText = orderManager.ServerError != null
				? FluentProvider.GetMessage(orderManager.ServerError)
				: FluentProvider.GetMessage(TransportErrorKey(connection.ErrorMessage, connection.IsLocalSession, connection.LocalSessionInterruptedByBackground));
			connectionError.GetText = () => connectionErrorText;
			// An initial password challenge is not a transport failure. Preserve explicit rejection messages.
			connectionError.IsVisible = () => !orderManager.AuthenticationFailed || !string.IsNullOrEmpty(orderManager.ServerError);

			var panelTitle = widget.Get<LabelWidget>("TITLE");
			var panelTitleText = orderManager.AuthenticationFailed ? FluentProvider.GetMessage(PasswordRequired)
				: FluentProvider.GetMessage(connection.IsLocalSession ? LocalGameInterrupted : ConnectionFailed);
			panelTitle.GetText = () => panelTitleText;

			passwordField = panel.GetOrNull<PasswordFieldWidget>("PASSWORD");
			if (passwordField != null)
			{
				passwordField.TakeKeyboardFocus();
				passwordField.IsVisible = () => orderManager.AuthenticationFailed;
				var passwordLabel = widget.Get<LabelWidget>("PASSWORD_LABEL");
				passwordLabel.IsVisible = passwordField.IsVisible;
				passwordField.OnEnterKey = _ => { retryButton.OnClick(); return true; };
				passwordField.OnEscKey = _ => { abortButton.OnClick(); return true; };
			}

			passwordOffsetAdjusted = false;
			var connectionFailedTicker = panel.GetOrNull<LogicTickerWidget>("CONNECTION_FAILED_TICKER");
			if (connectionFailedTicker != null)
			{
				connectionFailedTicker.OnTick = () =>
				{
					// Adjust the dialog once the AuthenticationError is parsed.
					if (passwordField.IsVisible() && !passwordOffsetAdjusted)
					{
						var offset = passwordField.Bounds.Y - connectionError.Bounds.Y;
						abortButton.Bounds.Y += offset;
						retryButton.Bounds.Y += offset;
						panel.Bounds.Height += offset;
						panel.Bounds.Y -= offset / 2;

						var background = panel.GetOrNull("CONNECTION_BACKGROUND");
						if (background != null)
							background.Bounds.Height += offset;

						passwordOffsetAdjusted = true;
					}
				};
			}
		}
	}

	public class ConnectionSwitchModLogic : ChromeLogic
	{
		[FluentReference]
		const string ModSwitchFailed = "notification-mod-switch-failed";

		[ObjectCreator.UseCtor]
		public ConnectionSwitchModLogic(Widget widget, OrderManager orderManager, NetworkConnection connection, Action onAbort, Action<string> onRetry, bool rankedConnection = false)
		{
			ConnectionLogic.StyleRankedConnection(widget, rankedConnection);
			var panel = widget;
			var abortButton = panel.Get<ButtonWidget>("ABORT_BUTTON");
			var switchButton = panel.Get<ButtonWidget>("SWITCH_BUTTON");

			var mod = CurrentServerSettings.ServerExternalMod;
			var modTitle = mod.Id;
			var modVersion = mod.Version;

			switchButton.OnClick = () =>
			{
				var launchCommand = $"Launch.URI={new UriBuilder("tcp", connection.EndPoint.Address.ToString(), connection.EndPoint.Port)}";
				Game.SwitchToExternalMod(CurrentServerSettings.ServerExternalMod, new[] { launchCommand }, () =>
				{
					orderManager.ServerError = ModSwitchFailed;
					Ui.CloseWindow();
					Ui.OpenWindow("CONNECTIONFAILED_PANEL", new WidgetArgs()
					{
						{ "orderManager", orderManager },
						{ "onAbort", onAbort },
						{ "onRetry", onRetry }
					});
				});
			};

			abortButton.Visible = onAbort != null;
			abortButton.OnClick = () => { Ui.CloseWindow(); onAbort(); };

			var width = 0;
			var title = panel.GetOrNull<LabelWidget>("MOD_TITLE");
			if (title != null)
			{
				var font = Game.Renderer.Fonts[title.Font];
				var label = WidgetUtils.TruncateText(modTitle, title.Bounds.Width, font);
				var labelWidth = font.Measure(label).X;
				width = Math.Max(width, title.Bounds.X + labelWidth);
				title.Bounds.Width = labelWidth;
				title.GetText = () => label;
			}

			var version = panel.GetOrNull<LabelWidget>("MOD_VERSION");
			if (version != null)
			{
				var font = Game.Renderer.Fonts[version.Font];
				var label = WidgetUtils.TruncateText(modVersion, version.Bounds.Width, font);
				var labelWidth = font.Measure(label).X;
				width = Math.Max(width, version.Bounds.X + labelWidth);
				version.Bounds.Width = labelWidth;
				version.GetText = () => label;
			}

			var logo = panel.GetOrNull<RGBASpriteWidget>("MOD_ICON");
			if (logo != null)
			{
				logo.GetSprite = () =>
				{
					var ws = Game.Renderer.WindowScale;
					if (ws > 2 && mod.Icon3x != null)
						return mod.Icon3x;

					if (ws > 1 && mod.Icon2x != null)
						return mod.Icon2x;

					return mod.Icon;
				};

				if (mod.Icon == null)
				{
					// Hide the logo and center just the text
					if (title != null)
						title.Bounds.X = logo.Bounds.X;

					if (version != null)
						version.Bounds.X = logo.Bounds.X;

					width -= logo.Bounds.Width;
				}
				else
				{
					// Add an equal logo margin on the right of the text
					width += logo.Bounds.Width;
				}
			}

			var container = panel.GetOrNull("MOD_CONTAINER");
			if (container != null)
			{
				container.Bounds.X += (container.Bounds.Width - width) / 2;
				container.Bounds.Width = width;
			}
		}
	}
}

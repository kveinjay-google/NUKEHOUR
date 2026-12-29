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
using System.Linq;
using OpenRA.Network;
using OpenRA.Widgets;

namespace OpenRA.Mods.Common.Widgets.Logic
{
	public class MultiplayerLogic : ChromeLogic
	{
		static readonly Action DoNothing = () => { };

		readonly ModData modData;
		string passwordRequiredAddress;
		readonly Action onStart;
		readonly Action onExit;
		readonly ServerListLogic serverListLogic;

		[ObjectCreator.UseCtor]
		public MultiplayerLogic(Widget widget, ModData modData, Action onStart, Action onExit,
			ConnectionTarget directConnectEndPoint, MultiplayerServerMode initialMode = MultiplayerServerMode.Local)
		{
			// MultiplayerLogic is a superset of the ServerListLogic
			// but cannot be a direct subclass because it needs to pass object-level state to the constructor
			serverListLogic = new ServerListLogic(widget, modData, Join);

			this.modData = modData;
			this.onStart = onStart;
			this.onExit = onExit;
			serverListLogic.SetMode(initialMode, true);

			var directConnectButton = widget.Get<ButtonWidget>("DIRECTCONNECT_BUTTON");
			directConnectButton.IsVisible = () =>
				MultiplayerServerModePolicy.ShowsDirectIp(serverListLogic.Mode);
			directConnectButton.OnClick = () =>
			{
				Ui.OpenWindow("DIRECTCONNECT_PANEL", new WidgetArgs
				{
					{ "openLobby", OpenLobby },
					{ "onExit", DoNothing },
					{ "directConnectEndPoint", null },
					{ "initialMode", serverListLogic.Mode },
				});
			};

			var createServerButton = widget.Get<ButtonWidget>("CREATE_BUTTON");
			createServerButton.IsVisible = () =>
				MultiplayerServerModePolicy.ShowsLocalHosting(serverListLogic.Mode);
			createServerButton.OnClick = () =>
			{
				Ui.OpenWindow("MULTIPLAYER_CREATESERVER_PANEL", new WidgetArgs
				{
					{ "openLobby", OpenLobby },
					{ "onExit", DoNothing }
				});
			};

			var hasMaps = modData.MapCache.Any(p => !p.Visibility.HasFlag(MapVisibility.Shellmap));
			createServerButton.Disabled = !hasMaps;

			widget.Get<ButtonWidget>("BACK_BUTTON").OnClick = () => { Ui.CloseWindow(); onExit(); };

			if (directConnectEndPoint != null)
			{
				// The connection window must be opened at the end of the tick for the widget hierarchy to
				// work out, but we also want to prevent the server browser from flashing visible for one tick.
				widget.Visible = false;
				Game.RunAfterTick(() =>
				{
					Ui.OpenWindow("DIRECTCONNECT_PANEL", new WidgetArgs
					{
						{ "openLobby", OpenLobby },
						{ "onExit", DoNothing },
						{ "directConnectEndPoint", directConnectEndPoint },
					});

					widget.Visible = true;
				});
			}
		}

		void OpenLobby()
		{
			// Close the multiplayer browser
			Ui.CloseWindow();

			void OnLobbyExit()
			{
				// Restore the base runtime before the browser captures its ModData.
				Game.Disconnect();
				// Open a fresh copy of the multiplayer browser
				Ui.OpenWindow("MULTIPLAYER_PANEL", new WidgetArgs
				{
					{ "onStart", onStart },
					{ "onExit", onExit },
					{ "directConnectEndPoint", null },
					{ "initialMode", serverListLogic.Mode },
				});

				DiscordService.UpdateStatus(DiscordState.InMenu);
			}

			Game.OpenWindow("SERVER_LOBBY", new WidgetArgs
			{
				{ "onStart", onStart },
				{ "onExit", OnLobbyExit },
				{ "skirmishMode", false }
			});
		}

		void Join(GameServer server)
		{
			if (server == null || !server.IsJoinable)
				return;

			if (!ConnectionTarget.TryParseGameAddress(server.Address, out var target))
			{
				Log.Write("client", $"Unable to resolve multiplayer server address '{server.Address}'.");
				return;
			}

			if (serverListLogic.Mode != MultiplayerServerMode.Online)
			{
				ConnectionLogic.Connect(target, "", OpenLobby, DoNothing);
				return;
			}

			Action<string> showPassword = null;
			void ConnectOnline(string password)
			{
				if (disposed)
					return;
				serverListLogic.SetConnectionMessage(null);
				ConnectionLogic.Connect(target, password, OpenLobby, Game.Disconnect, (om, connection) =>
				{
					var reason = om.ServerError != null ? FluentProvider.GetMessage(om.ServerError)
						: connection.ErrorMessage ?? FluentProvider.GetMessage("label-unknown-error");
					if (om.AuthenticationFailed)
						passwordRequiredAddress = server.Address;
					Game.Disconnect();
					if (!disposed)
					{
						if (om.AuthenticationFailed)
							showPassword(reason);
						else
							serverListLogic.SetConnectionMessage(FluentProvider.GetMessage("label-connection-failed") + ": " + reason);
					}
				});
			}

			// Password entry is a deliberate join action, not a full-screen failure page.
			showPassword = error => ConfirmationDialogs.TextInputPrompt(modData, "label-room-password-title", "label-connectionfailed-panel-password",
				"", ConnectOnline, acceptText: "button-directconnect-panel-join", password: true,
				inputValidator: value => value.Length >= 4 && value.Length <= 6,
				roomName: server.Name, roomError: error);
			if (server.Protected || passwordRequiredAddress == server.Address)
				showPassword(null);
			else
				ConnectOnline("");
		}

		bool disposed;
		protected override void Dispose(bool disposing)
		{
			if (disposing && !disposed)
			{
				disposed = true;
				serverListLogic.Dispose();
			}

			base.Dispose(disposing);
		}
	}
}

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
using System.Globalization;
using System.Linq;
using OpenRA.Network;
using OpenRA.Widgets;

namespace OpenRA.Mods.Common.Widgets.Logic
{
	public class DirectConnectLogic : ChromeLogic
	{
		static readonly Action DoNothing = () => { };
		LiveReplayConnection pendingObservation;
		bool disposed;
		string status;

		[FluentReference]
		const string LoadingObservation = "label-observation-loading";
		[FluentReference]
		const string ObservationFailed = "label-observation-failed";
		[FluentReference]
		const string ObservationMapUnavailable = "label-observation-map-unavailable";

		public static bool IsObservationInput(string value) =>
			value?.Contains("://", StringComparison.Ordinal) == true || value?.Contains('#') == true;

		void BeginObservation(string value)
		{
			status = FluentProvider.GetMessage(LoadingObservation);
			try
			{
				// Snapshot the map cache on the UI thread; the transport must not enumerate it.
				var availableMaps = Game.ModData.MapCache.Where(map => map.Status == MapStatus.Available)
					.Select(map => map.Uid).ToArray();
				pendingObservation = new LiveReplayConnection(new Uri(value.Trim(), UriKind.Absolute),
					Game.ModData.Manifest.Metadata.CompatibilityOrVersion, availableMapUids: availableMaps);
			}
			catch (Exception)
			{
				status = FluentProvider.GetMessage(ObservationFailed);
			}
		}

		public override void Tick()
		{
			if (disposed || pendingObservation == null)
				return;
			if (pendingObservation.Error != null)
			{
				CancelObservation();
				status = FluentProvider.GetMessage(ObservationFailed);
				return;
			}
			if (!pendingObservation.IsValid)
				return;

			var connection = pendingObservation;
			try
			{
				if (Game.ModData.MapCache[connection.MapUid].Status != MapStatus.Available)
					RoomMapArchive.Install(Game.ModData, connection.MapArchive, connection.MapUid, connection.MapSha256);
				if (Game.ModData.MapCache[connection.MapUid].Status != MapStatus.Available)
					throw new InvalidOperationException("Observation map unavailable.");
			}
			catch (Exception)
			{
				CancelObservation();
				status = FluentProvider.GetMessage(ObservationMapUnavailable);
				return;
			}

			// Transfer ownership before closing the window, whose Dispose cancels pending work.
			pendingObservation = null;
			Ui.CloseWindow();
			try
			{
				Game.JoinLiveObservation(connection);
			}
			catch
			{
				// Handoff failed after the window relinquished ownership.
				connection.Dispose();
				throw;
			}
		}

		void CancelObservation()
		{
			pendingObservation?.Dispose();
			pendingObservation = null;
		}

		protected override void Dispose(bool disposing)
		{
			if (disposing)
			{
				disposed = true;
				CancelObservation();
			}
			base.Dispose(disposing);
		}

		[ObjectCreator.UseCtor]
		public DirectConnectLogic(Widget widget, Action onExit, Action openLobby, ConnectionTarget directConnectEndPoint)
		{
			var panel = widget;
			var ipField = panel.Get<TextFieldWidget>("IP");
			var portField = panel.Get<TextFieldWidget>("PORT");

			var text = Game.Settings.Player.LastServer;
			var last = text.LastIndexOf(':');
			if (last < 0)
			{
				ipField.Text = "localhost";
				portField.Text = "1234";
			}
			else
			{
				ipField.Text = text[..last];
				portField.Text = text[(last + 1)..];
			}

			var title = panel.GetOrNull<LabelWidget>("DIRECTCONNECT_LABEL_TITLE");
			if (title != null)
			{
				var originalTitle = title.GetText;
				title.GetText = () => status ?? originalTitle();
			}
			ipField.IsDisabled = () => pendingObservation != null;
			portField.IsDisabled = () => pendingObservation != null || IsObservationInput(ipField.Text);
			var joinButton = panel.Get<ButtonWidget>("JOIN_BUTTON");

			joinButton.IsDisabled = () => disposed || pendingObservation != null || string.IsNullOrWhiteSpace(ipField.Text);

			joinButton.OnClick = () =>
			{
				if (joinButton.IsDisabled())
					return;
				if (IsObservationInput(ipField.Text))
				{
					BeginObservation(ipField.Text);
					return;
				}

				if (!int.TryParse(portField.Text, NumberStyles.Integer, NumberFormatInfo.CurrentInfo, out var port))
					port = 1234;

				Game.Settings.Player.LastServer = $"{ipField.Text}:{port}";
				Game.Settings.Save();

				ConnectionLogic.Connect(new ConnectionTarget(ipField.Text, port), "", () => { Ui.CloseWindow(); openLobby(); }, DoNothing);
			};

			panel.Get<ButtonWidget>("BACK_BUTTON").OnClick = () => { CancelObservation(); Ui.CloseWindow(); onExit(); };

			if (directConnectEndPoint != null)
			{
				// The connection window must be opened at the end of the tick for the widget hierarchy to
				// work out, but we also want to prevent the server browser from flashing visible for one tick.
				widget.Visible = false;
				Game.RunAfterTick(() =>
				{
					ConnectionLogic.Connect(directConnectEndPoint, "", () => { Ui.CloseWindow(); openLobby(); }, DoNothing);
					widget.Visible = true;
				});
			}
		}
	}
}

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
using System.IO;
using System.Linq;
using OpenRA.Support;
using OpenRA.Widgets;

namespace OpenRA.Network
{
	public sealed partial class OrderManager : IDisposable
	{
		const OrderPacket ClientDisconnected = null;

		[FluentReference("frame")]
		const string DesyncCompareLogs = "notification-desync-compare-logs";

		readonly SyncReport syncReport;
		readonly ClientMapReadinessPublisher mapReadinessPublisher;
		readonly Func<string, MapPreview> mapPreviewResolver;
		readonly Dictionary<int, Queue<(int Frame, OrderPacket Orders)>> pendingOrders = new();
		readonly Dictionary<int, (int SyncHash, ulong DefeatState)> syncForFrame = new();

		public Session LobbyInfo = new();
		public LatencyTelemetry NetworkLatency { get; } = new();
		public RoomMapTransferClient RoomMapTransfer { get; }
		public RoomModClient RoomMods { get; }

		/// <summary>Null when watching a replay.</summary>
		public Session.Client LocalClient => LobbyInfo.ClientWithIndex(Connection.LocalClientId);
		public event Action<int> ClientMapReadinessChanged = _ => { };
		public event Action<LobbyStartRejection> SafeStartRejected = _ => { };
		public World World;
		public int OrderQueueLength => pendingOrders.Count > 0 ? pendingOrders.Min(q => q.Value.Count) : 0;

		public string ServerError = null;
		public bool AuthenticationFailed = false;

		// The default null means "no map restriction" while an empty set means "all maps restricted"
		public HashSet<string> ServerMapPool = null;

		public int NetFrameNumber { get; private set; }
		public int LocalFrameNumber;
		public string DiagnosticTickStatus { get; private set; } = "inactive";
		public int DiagnosticMissingOrderCount { get; private set; }
		public int DiagnosticFirstMissingClient { get; private set; } = -1;
		long timingWaitStarted;
		int timingWaitFrame;

		public TickTime LastTickTime;

		public bool GameStarted => NetFrameNumber != 0;
		public IConnection Connection { get; }

		internal int GameSaveLastFrame = -1;
		internal int GameSaveLastSyncFrame = -1;
		internal string GameSaveDisplayName { get; set; }
		internal string GameSavePreviewPath { get; set; }
		readonly GameSaveCheckpoint gameSaveCheckpoint = new();
		public bool GameSaveRestorationFailed { get; private set; }
		internal bool IsRestoringGameSave => GameSaveLastFrame >= 0 &&
			(NetFrameNumber <= GameSaveLastFrame || !gameSaveCheckpoint.IsVerified || GameSaveRestorationFailed);

		readonly List<Order> localOrders = new();
		readonly List<Order> localImmediateOrders = new();

		readonly List<ClientOrder> processClientOrders = new();
		readonly List<int> processClientsToRemove = new();

		bool disposed;
		bool generateSyncReport = false;
		int sentOrdersFrame = 0;
		float tickScale = 1f;

		/// <summary>
		/// Indicates if the world state of other players or a replay has diverged from the local state.
		/// The game cannot reliably continue in this condition and is unusable.
		/// </summary>
		/// <remarks>Should only be set in <see cref="OutOfSync"/>.</remarks>
		public bool IsOutOfSync { get; private set; } = false;

		public struct ClientOrder
		{
			public int Client;
			public Order Order;

			public override readonly string ToString()
			{
				return $"ClientId: {Client} {Order}";
			}
		}

		void OutOfSync(int frame)
		{
			if (IsOutOfSync)
				return;

			syncReport.DumpSyncReport(frame);
			World.OutOfSync();
			IsOutOfSync = true;

			TextNotificationsManager.AddSystemLine(DesyncCompareLogs, "frame", frame);
		}

		public void StartGame()
		{
			if (GameStarted)
				return;

			if (LobbyInfo.GlobalSettings.ReconnectionEnabled)
				pendingOrders.Add(0, new Queue<(int, OrderPacket)>());

			foreach (var client in LobbyInfo.Clients)
				if (!client.IsBot)
					pendingOrders.Add(client.Index, new Queue<(int, OrderPacket)>());

			// Generating sync reports is expensive, so only do it if we have
			// other players to compare against if a desync did occur
			generateSyncReport = Connection is not ReplayConnection && Connection is not LiveReplayConnection && LobbyInfo.GlobalSettings.EnableSyncReports;

			NetFrameNumber = 1;
			LocalFrameNumber = 0;
			DiagnosticTickStatus = "starting";
			LastTickTime.Value = Game.RunTime;

			Connection.StartGame();
		}

		public OrderManager(IConnection conn)
			: this(conn, () => Game.RunTime, ResolveMapPreview)
		{
		}

		public OrderManager(IConnection conn, Func<long> elapsedMilliseconds, Func<string, MapPreview> mapPreviewResolver)
		{
			Connection = conn ?? throw new ArgumentNullException(nameof(conn));
			RoomMapTransfer = new RoomMapTransferClient(this);
			RoomMods = new RoomModClient(this);
			this.mapPreviewResolver = mapPreviewResolver ?? throw new ArgumentNullException(nameof(mapPreviewResolver));
			mapReadinessPublisher = new ClientMapReadinessPublisher(elapsedMilliseconds);
			syncReport = new SyncReport(this);

			LastTickTime = new TickTime(() => SuggestedTimestep, Game.RunTime);
		}

		static MapPreview ResolveMapPreview(string uid)
		{
			return Game.ModData?.MapCache?.FirstOrDefault(
				preview => string.Equals(preview.Uid, uid, StringComparison.Ordinal));
		}

		public void IssueOrders(Order[] orders)
		{
			foreach (var order in orders)
				IssueOrder(order);
		}

		public void IssueOrder(Order order)
		{
			if (order.IsImmediate && order.OrderString == "Command" && !GameStarted &&
				LocalClient?.IsAdmin == true && Game.ModData?.Manifest.Id == "ra2")
				LobbyPreferenceSettings.Remember(order.TargetString);

			if (order.IsImmediate)
				localImmediateOrders.Add(order);
			else
				localOrders.Add(order);
		}

		internal void NotifyClientMapReadinessChanged(int clientIndex)
		{
			ClientMapReadinessChanged(clientIndex);
		}

		internal void NotifySafeStartRejected(LobbyStartRejection rejection)
		{
			SafeStartRejected(rejection);
		}

		void SendImmediateOrders()
		{
			if (localImmediateOrders.Count != 0 && !IsRestoringGameSave)
				Connection.SendImmediate(localImmediateOrders);
			localImmediateOrders.Clear();
		}

		internal void ResetMapReadinessPublication() => mapReadinessPublisher.Reset();

		void PublishCurrentMapReadiness()
		{
			if (GameStarted || LocalClient == null || RoomMods.Busy)
				return;

			var uid = LobbyInfo.GlobalSettings?.Map;
			if (string.IsNullOrEmpty(uid) || uid.Any(char.IsWhiteSpace))
				return;

			var preview = mapPreviewResolver(uid);
			var report = preview == null ? mapReadinessPublisher.UpdateUnknown(uid) :
				mapReadinessPublisher.Update(uid, preview.Status, preview.DownloadPercentage);
			if (report.HasValue)
				IssueOrder(Order.Command(report.Value.ToCommand()));
		}

		public void ReceiveDisconnect(int clientId, int frame)
		{
			// All clients must process the disconnect on the same world tick to allow synced actions to run deterministically.
			// The server guarantees that we will not receive any more order packets from this client from this frame, so we
			// can insert a marker in the orders stream and process the synced disconnect behaviours on the first tick of that frame.
			if (GameStarted)
				ReceiveOrders(clientId, (frame, ClientDisconnected));

			// The Client state field is not synced; update it immediately so it can be shown in the UI
			var client = LobbyInfo.ClientWithIndex(clientId);
			if (client != null)
				client.State = Session.ClientState.Disconnected;
		}

		public void ReceiveSync((int Frame, int SyncHash, ulong DefeatState) sync)
		{
			if (GameSaveLastFrame >= 0 && sync.Frame == GameSaveLastSyncFrame)
			{
				gameSaveCheckpoint.SetExpected(sync.SyncHash, sync.DefeatState);
				if (gameSaveCheckpoint.IsFailed)
					FailGameSaveRestore($"The saved simulation checkpoint differs at frame {sync.Frame}.");
				return;
			}

			if (syncForFrame.TryGetValue(sync.Frame, out var s))
			{
				if (s.SyncHash != sync.SyncHash || s.DefeatState != sync.DefeatState)
					OutOfSync(sync.Frame);
			}
			else
				syncForFrame.Add(sync.Frame, (sync.SyncHash, sync.DefeatState));
		}

		public void FailGameSaveRestore(string reason)
		{
			if (GameSaveRestorationFailed)
				return;

			GameSaveRestorationFailed = true;
			ServerError = "notification-save-restore-failed";
			Log.Write("client", "Save restoration failed: " + reason);
			Connection.Dispose();
		}

		public void ReceiveTickScale(float scale)
		{
			tickScale = scale;
			if (MultiplayerTiming.Enabled) MultiplayerTiming.Record(MultiplayerMetric.ClientTickScale, client: Connection.LocalClientId, frame: NetFrameNumber, value: (long)(scale * 1000000));
		}

		public void ReceiveImmediateOrders(int clientId, OrderPacket orders)
		{
			foreach (var o in orders.GetOrders(World))
			{
				if (o.OrderString == "SyncConnectionQuality")
					NetworkLatency.Receive(o.TargetString, clientId, Connection.LocalClientId,
						Connection is ReplayConnection or LiveReplayConnection, Game.RunTime);

				UnitOrders.ProcessOrder(this, World, clientId, o);

				// A mod switch or other event has pulled the ground from beneath us
				if (disposed)
					return;
			}
		}

		public void ReceiveOrders(int clientId, (int Frame, OrderPacket Orders) orders)
		{
			if (pendingOrders.TryGetValue(clientId, out var queue))
			{
				queue.Enqueue((orders.Frame, orders.Orders));
				if (MultiplayerTiming.Enabled) MultiplayerTiming.Record(MultiplayerMetric.ClientOrderArrival,
					client: clientId, frame: orders.Frame, value: queue.Count, extra: orders.Frame - NetFrameNumber);
			}
			else
				throw new InvalidDataException($"Received packet from disconnected client '{clientId}'");
		}

		void ReceiveAllOrdersAndCheckSync()
		{
			Connection.Receive(this);
		}

		bool IsReadyForNextFrame => GameStarted && pendingOrders.All(p => p.Value.Count > 0);

		public int SuggestedTimestep
		{
			get
			{
				if (World == null)
					return Ui.Timestep;

				if (World.IsLoadingGameSave)
					return 1;

				if (Connection is NetworkConnection reconnecting && reconnecting.IsCatchingUp)
					return 1;

				if (Connection is LiveReplayConnection live)
					return live.SuggestedTimestep(NetFrameNumber, World.Timestep);

				if (World.IsReplay)
					return World.ReplayTimestep;

				if (tickScale != 1f)
					return Math.Max((int)(tickScale * World.Timestep), 1);

				return World.Timestep;
			}
		}

		void SendOrders()
		{
			if (GameStarted && !IsRestoringGameSave && sentOrdersFrame < NetFrameNumber)
			{
				Connection.Send(NetFrameNumber, localOrders);
				localOrders.Clear();
				sentOrdersFrame = NetFrameNumber;
			}
		}

		void ProcessOrders()
		{
			using var networkTiming = MultiplayerTiming.Measure(MultiplayerMetric.ClientProcessOrders, client: Connection.LocalClientId, frame: NetFrameNumber);
			foreach (var (clientId, frameOrders) in pendingOrders)
			{
				// The IsReadyForNextFrame check above guarantees that all clients have sent a packet
				var (frameNumber, orders) = frameOrders.Dequeue();

				// We expect every frame to have a queued order packet, even if it contains no orders, as this
				// controls the pacing of the game simulation.
				// Sanity check that we are processing the frame that we expect, so we can crash early instead of desyncing.
				if (frameNumber != NetFrameNumber)
					throw new InvalidDataException($"Attempted to process orders from client {clientId} for frame {frameNumber} on frame {NetFrameNumber}");

				if (orders == ClientDisconnected)
				{
					processClientsToRemove.Add(clientId);
					World.OnClientDisconnected(clientId);

					continue;
				}

				foreach (var order in orders.GetOrders(World))
				{
					UnitOrders.ProcessOrder(this, World, clientId, order);
					processClientOrders.Add(new ClientOrder { Client = clientId, Order = order });
				}
			}

			foreach (var clientId in processClientsToRemove)
				pendingOrders.Remove(clientId);

			if (NetFrameNumber >= GameSaveLastSyncFrame)
			{
				var defeatState = 0UL;
				for (var i = 0; i < World.Players.Length; i++)
					if (World.Players[i].WinState == WinState.Lost)
						defeatState |= 1UL << i;

				HangDiagnostics.Record("logic.sync-hash.enter");
				var hash = World.SyncHash();
				HangDiagnostics.Record("logic.sync-hash.exit");
				if (GameSaveLastFrame >= 0 && NetFrameNumber == GameSaveLastSyncFrame)
				{
					gameSaveCheckpoint.SetActual(hash, defeatState);
					if (gameSaveCheckpoint.IsFailed)
						FailGameSaveRestore($"The saved simulation checkpoint differs at frame {NetFrameNumber}.");
				}
				else
					Connection.SendSync(NetFrameNumber, hash, defeatState);
			}
			else
				Connection.SendSync(NetFrameNumber, 0, 0);

			if (generateSyncReport)
				using (new PerfSample("sync_report"))
					syncReport.UpdateSyncReport(processClientOrders);

			processClientOrders.Clear();
			processClientsToRemove.Clear();

			++NetFrameNumber;
		}

		public void Dispose()
		{
			if (timingWaitStarted != 0)
				MultiplayerTiming.Since(MultiplayerMetric.ClientLockstepWait, timingWaitStarted, Connection.LocalClientId, timingWaitFrame, extra: 1);
			disposed = true;
			RoomMapTransfer.Cancel();
			RoomMods.Dispose();
			Connection?.Dispose();
		}

		public void TickImmediate()
		{
			using var networkTiming = MultiplayerTiming.Measure(MultiplayerMetric.ClientTickImmediate, client: Connection.LocalClientId, frame: NetFrameNumber);
			RoomMods.Tick();
			if (!RoomMods.Busy) RoomMapTransfer.Tick();
			PublishCurrentMapReadiness();

			using (DiagnosticTrace.Scope(DiagnosticSubsystem.Network, "SendImmediateOrders"))
				SendImmediateOrders();

			using (DiagnosticTrace.Scope(DiagnosticSubsystem.Network, "Connection.Receive"))
				ReceiveAllOrdersAndCheckSync();
		}

		public bool TryTick()
		{
			if (TickSnapshotSave())
				return false;
			using var networkTiming = MultiplayerTiming.Measure(MultiplayerMetric.ClientTryTick, client: Connection.LocalClientId, frame: NetFrameNumber);
			if (GameSaveRestorationFailed)
				return false;

			if (GameSaveLastFrame >= 0 && NetFrameNumber > GameSaveLastFrame && !gameSaveCheckpoint.IsVerified)
			{
				DiagnosticTickStatus = "waiting-save-checkpoint";
				return false;
			}

			var shouldTick = true;

			if (IsNetFrame)
			{
				// Check whether or not we will be ready for a tick next frame
				// We don't need to include ourselves in the equation because we can always generate orders this frame
				shouldTick = pendingOrders.All(p => p.Key == Connection.LocalClientId || p.Value.Count > 0);
				if (!shouldTick)
					SetDiagnosticTickStatus("waiting-remote-orders-before-send", excludeLocalClient: true);

				// Send orders only if we are currently ready, this prevents us sending orders too soon if we are
				// stalling
				if (shouldTick)
					SendOrders();
			}

			var willTick = shouldTick;
			if (willTick && IsNetFrame)
			{
				willTick = IsReadyForNextFrame;
				if (willTick)
					ProcessOrders();
				else
					SetDiagnosticTickStatus("waiting-next-frame-orders");
			}

			willTick &= !GameSaveRestorationFailed;

			if (willTick)
			{
				LocalFrameNumber++;
				DiagnosticTickStatus = "advanced";
				DiagnosticMissingOrderCount = 0;
				DiagnosticFirstMissingClient = -1;
			}

			if (MultiplayerTiming.Enabled)
			{
				MultiplayerTiming.Record(MultiplayerMetric.ClientOrderQueueDepth, client: Connection.LocalClientId, frame: NetFrameNumber, value: OrderQueueLength);
				if (!willTick)
				{
					if (timingWaitStarted == 0) { timingWaitStarted = MultiplayerTiming.Timestamp; timingWaitFrame = NetFrameNumber; }
					MultiplayerTiming.Record(MultiplayerMetric.ClientWaitPoll, client: DiagnosticFirstMissingClient,
						frame: NetFrameNumber, value: DiagnosticMissingOrderCount);
				}
				else if (timingWaitStarted != 0)
				{
					MultiplayerTiming.Since(MultiplayerMetric.ClientLockstepWait, timingWaitStarted, Connection.LocalClientId, timingWaitFrame);
					timingWaitStarted = 0;
				}
			}

			return willTick;
		}

		void SetDiagnosticTickStatus(string status, bool excludeLocalClient = false)
		{
			DiagnosticTickStatus = status;
			DiagnosticMissingOrderCount = 0;
			DiagnosticFirstMissingClient = -1;
			foreach (var pair in pendingOrders)
				if (pair.Value.Count == 0 && (!excludeLocalClient || pair.Key != Connection.LocalClientId))
				{
					DiagnosticMissingOrderCount++;
					MultiplayerTiming.Record(MultiplayerMetric.ClientMissingOrder, client: pair.Key, frame: NetFrameNumber);
					if (DiagnosticFirstMissingClient < 0)
						DiagnosticFirstMissingClient = pair.Key;
				}
		}

		// The server may request clients to batch multiple frames worth of orders into a single packet
		// to improve robustness against network jitter at the expense of input latency
		bool IsNetFrame => LocalFrameNumber % LobbyInfo.GlobalSettings.NetFrameInterval == 0;
	}
}

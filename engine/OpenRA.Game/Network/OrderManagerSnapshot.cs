using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using OpenRA.Saves;
using OpenRA.Traits;

namespace OpenRA.Network
{
	public sealed partial class OrderManager
	{
		const int SnapshotBarrierTimeoutMilliseconds = 5000;
		string requestedSnapshot;
		string snapshotBarrierTicket;
		long snapshotBarrierDeadline;
		(int ServerFrame, int Latency)? snapshotBarrier;

		internal bool LoadSnapshot { get; set; }
		internal bool SnapshotSaveBarrierActive => snapshotBarrierTicket != null;

		internal void RequestSnapshotSave(string filename)
		{
			if (disposed || !GameStarted || World == null || World.IsReplay || World.IsLoadingGameSave ||
				!LobbyInfo.GlobalSettings.GameSavesEnabled || LobbyInfo.GlobalSettings.ReconnectionEnabled ||
				Connection is not NetworkConnection { IsLocalSession: true })
				throw new InvalidOperationException("A direct save requires the active single-player local session.");
			if (requestedSnapshot != null)
				throw new InvalidOperationException("A save is already in progress.");
			if (string.IsNullOrWhiteSpace(filename))
				throw new ArgumentException("Invalid save filename.", nameof(filename));
			// Nested names are accepted only for an existing, contained slot.
			if (filename != Path.GetFileName(filename) || filename.Contains('\\'))
				SaveDirectory.Resolve(Path.Combine(Platform.SupportDir, "Saves", Game.ModData.Manifest.Id,
					Game.ModData.UserContentStorageVersion), filename, true);
			else if (!SaveDirectory.ValidLeaf(filename))
				throw new ArgumentException("Invalid save filename.", nameof(filename));

			requestedSnapshot = filename;
			snapshotBarrierDeadline = Game.RunTime + SnapshotBarrierTimeoutMilliseconds;
		}

		// Called after the world has drained its frame-end actions. The barrier is
		// sequenced after every gameplay send on the same local TCP connection.
		internal void BeginSnapshotSave()
		{
			if (requestedSnapshot == null || snapshotBarrierTicket != null)
				return;
			snapshotBarrierTicket = Guid.NewGuid().ToString("N");
			snapshotBarrierDeadline = Game.RunTime + SnapshotBarrierTimeoutMilliseconds;
			IssueOrder(Order.FromTargetString("GameSaveBarrier", snapshotBarrierTicket, true));
		}

		internal void ReceiveSnapshotBarrier(int clientId, string data)
		{
			if (clientId != 0 || snapshotBarrierTicket == null ||
				Connection is not NetworkConnection { IsLocalSession: true })
				return;
			var fields = data?.Split(' ');
			if (fields?.Length != 3 || fields[0] != snapshotBarrierTicket ||
				!Exts.TryParseInt32Invariant(fields[1], out var frame) ||
				!Exts.TryParseInt32Invariant(fields[2], out var latency))
				return;
			snapshotBarrier = (frame, latency);
		}

		bool TickSnapshotSave()
		{
			if (snapshotBarrierTicket == null)
			{
				if (requestedSnapshot == null || (Game.RunTime < snapshotBarrierDeadline &&
					Connection is NetworkConnection { ConnectionState: ConnectionState.Connected }))
					return false;

				// The request may never reach the frame-end barrier after disconnect.
				requestedSnapshot = null;
				GameSaveProgress.Cancel();
				World?.NotifyGameSaveCompleted(false);
				return true;
			}
			if (!snapshotBarrier.HasValue && Game.RunTime < snapshotBarrierDeadline &&
				Connection is NetworkConnection { ConnectionState: ConnectionState.Connected })
			{
				DiagnosticTickStatus = "saving-checkpoint";
				return true;
			}

			var filename = requestedSnapshot;
			var started = Game.RunTime;
			var captureMs = -1L;
			var packageMs = -1L;
			var writeMs = -1L;
			var success = false;
			var writingFile = false;
			try
			{
				if (!snapshotBarrier.HasValue)
					throw new IOException("The local save barrier timed out or disconnected.");
				var connection = (NetworkConnection)Connection;
				if (connection.HasUnacknowledgedOrders || pendingOrders.Count != 1 ||
					!pendingOrders.TryGetValue(Connection.LocalClientId, out var pending))
					throw new InvalidDataException("The local command stream has not reached the save barrier.");
				var provider = World.WorldActor.Trait<IGameSaveSnapshotProvider>();
				var viewport = Game.GetWorldRenderer().Viewport;
				GameSaveProgress.Report(1);
				byte[] graph;
				HangDiagnostics.Record("save.capture.enter");
				using (DiagnosticTrace.Scope(DiagnosticSubsystem.Storage, "Save.CaptureWorld"))
					graph = provider.Capture(World);
				captureMs = Game.RunTime - started;
				HangDiagnostics.Record("save.package.enter");
				var defeatState = 0UL;
				for (var i = 0; i < World.Players.Length; i++)
					if (World.Players[i].WinState == WinState.Lost)
						defeatState |= 1UL << i;
				GameSaveSnapshot snapshot;
				using (DiagnosticTrace.Scope(DiagnosticSubsystem.Storage, "Save.BuildEnvelope"))
					snapshot = GameSaveSnapshot.FromCapture(provider, World.WorldTick, World.SyncHash(), defeatState,
						LocalFrameNumber, NetFrameNumber, sentOrdersFrame,
						snapshotBarrier.Value.ServerFrame, snapshotBarrier.Value.Latency, Connection.LocalClientId,
						viewport.CenterLocation.X, viewport.CenterLocation.Y, viewport.Zoom,
						LobbyInfo.Clients.Where(client => client.Slot != null).ToDictionary(client => client.Slot, client => client.Index),
						pending.Select(packet => packet.Orders?.Serialize(packet.Frame)),
						new OrderPacket(localOrders).Serialize(0), graph, SavedWorldRules.Capture(World));
				using (DiagnosticTrace.Scope(DiagnosticSubsystem.Storage, "Save.Validate"))
					ValidateSnapshotSession(snapshot);
				var root = Path.Combine(Platform.SupportDir, "Saves", Game.ModData.Manifest.Id, Game.ModData.UserContentStorageVersion);
				writingFile = true;
				Directory.CreateDirectory(root);
				var path = filename.Contains('/') ? SaveDirectory.Resolve(root, filename, true) : Path.Combine(root, filename);
				if ((File.GetAttributes(root) & FileAttributes.ReparsePoint) != 0)
					throw new IOException("Linked save directory.");
				writingFile = false;
				GameSave save;
				using (DiagnosticTrace.Scope(DiagnosticSubsystem.Storage, "Save.Package"))
					save = GameSave.CreateSnapshot(LobbyInfo, Game.ModData.MapCache[World.Map.Uid], snapshot);
				packageMs = Game.RunTime - started - captureMs;
				HangDiagnostics.Record("save.write.enter");
				GameSaveProgress.Report(80);
				writingFile = true;
				using (DiagnosticTrace.Scope(DiagnosticSubsystem.Storage, "Save.Write"))
					save.Save(path);
				writingFile = false;
				writeMs = Game.RunTime - started - captureMs - packageMs;
				GameSaveProgress.Complete();
				success = true;
				Log.Write("debug", $"Direct save completed at tick {World.WorldTick}, frame {NetFrameNumber}, graph {graph.Length} bytes.");
			}
			catch (Exception exception)
			{
				GameSaveProgress.FailSave(exception, writingFile);
				Log.Write("debug", "Direct save failed: " + exception);
			}
			finally
			{
				requestedSnapshot = null;
				snapshotBarrierTicket = null;
				snapshotBarrier = null;
				LastTickTime.Value = Game.RunTime;
				HangDiagnostics.Record("save.finished");
				if (Platform.IsIOS)
					Log.Write("debug", $"Snapshot timing: success={success}, captureMs={captureMs}, packageMs={packageMs}, " +
						$"writeMs={writeMs}, totalMs={Game.RunTime - started}");
			}

			UnitOrders.ProcessOrder(this, World, Connection.LocalClientId,
				Order.FromTargetString(success ? "GameSaved" : "GameSaveFailed", filename, true));
			return true;
		}

		internal void ValidateSnapshotSession(GameSaveSnapshot snapshot)
		{
			snapshot.Validate();
			var interval = LobbyInfo.GlobalSettings.NetFrameInterval;
			if (interval < 1 || (long)snapshot.NetFrame != 1 + ((long)snapshot.LocalFrame + interval - 1) / interval ||
				LobbyInfo.GlobalSettings.ReconnectionEnabled || LobbyInfo.NonBotClients.Count() != 1)
				throw new InvalidDataException("The direct save does not match the single-player command clock.");
			foreach (var pair in snapshot.ClientSlots)
				if (LobbyInfo.ClientInSlot(pair.Key) == null)
					throw new InvalidDataException("A saved player slot is unavailable.");
			if (LobbyInfo.Clients.Count(client => client.Slot != null) != snapshot.ClientSlots.Count)
				throw new InvalidDataException("The saved player slots differ from the restored lobby.");
		}

		internal IReadOnlyDictionary<int, int> SnapshotClientMapping(GameSaveSnapshot snapshot)
		{
			ValidateSnapshotSession(snapshot);
			var human = LobbyInfo.NonBotClients.Single();
			var mapping = snapshot.ClientSlots.ToDictionary(pair => pair.Value, pair => LobbyInfo.ClientInSlot(pair.Key).Index);
			if (mapping.TryGetValue(snapshot.LocalClientId, out var mapped) && mapped != human.Index)
				throw new InvalidDataException("The save's human player does not match its controller.");
			mapping[snapshot.LocalClientId] = human.Index;
			return mapping;
		}

		internal void StartSnapshotGame(GameSaveSnapshot snapshot)
		{
			if (GameStarted)
				throw new InvalidOperationException("The snapshot command stream was already started.");
			var mapping = SnapshotClientMapping(snapshot);
			var queue = new Queue<(int Frame, OrderPacket Orders)>();
			foreach (var bytes in snapshot.PendingPackets)
			{
				if (!OrderIO.TryParseOrderPacket(bytes, out var packet))
					throw new InvalidDataException("Invalid saved command packet.");
				queue.Enqueue(packet);
			}
			if (!OrderIO.TryParseOrderPacket(snapshot.UnsentOrders, out var unsent))
				throw new InvalidDataException("Invalid saved pending orders.");
			// Resolve unsent actor references only after the saved actor table exists.
			var restoredLocalOrders = unsent.Orders.GetOrders(World).ToArray();
			pendingOrders.Clear();
			pendingOrders.Add(mapping[snapshot.LocalClientId], queue);
			localOrders.Clear();
			if (!World.IsReplay)
				localOrders.AddRange(restoredLocalOrders);
			syncForFrame.Clear();
			sentOrdersFrame = snapshot.SentFrame;
			LocalFrameNumber = snapshot.LocalFrame;
			NetFrameNumber = snapshot.NetFrame;
			GameSaveLastFrame = GameSaveLastSyncFrame = -1;
			LoadSnapshot = false;
			DiagnosticTickStatus = "snapshot-restored";
			LastTickTime.Value = Game.RunTime;
			Connection.StartGame();
		}
	}
}

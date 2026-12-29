using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using OpenRA.Mods;
using OpenRA.Network;

namespace OpenRA.Server
{
	// All state mutations run on the server event thread. Each room has one bounded upload.
	sealed class RoomModServer : IDisposable
	{
		readonly Server server;
		readonly HashSet<int> admitted = new();
		readonly Dictionary<int, long> lastChunk = new();
		readonly string directory;
		readonly string baseMap;
		RoomModTransaction transaction;
		RoomModDownload upload;
		RoomModWire selection;
		string archivePath;
		string archiveHash;
		long archiveLength;
		long uploadExpiry;
		Task<(RoomModPreparation Profile, ModData Data)> preparing;
		Task<(string Path, string Hash, long Length)> transferring;
		long transferEpoch;
		readonly HashSet<ModData> owned = new();
		bool disposed;
		CancellationTokenSource cancellation;
		long preparingEpoch;
		ModData candidate;
		RoomModPreparation profile;
		Server.RoomRuntimeSnapshot previous;
		RoomModPhase announced = RoomModPhase.Stable;
		public ModData BaseRuntime { get; }
		public bool Busy => transaction != null && transaction.Phase != RoomModPhase.Stable;
		public bool CanStart => (transaction?.CanStart ?? true) && (transaction?.CommittedDigest == "" || transaction == null || server.Conns.Where(c => c.Validated).All(c => admitted.Contains(c.PlayerIndex)));
		public RoomModServer(Server server)
		{
			this.server = server; BaseRuntime = server.ModData; baseMap = server.LobbyInfo.GlobalSettings.Map;
			directory = Path.Combine(Platform.SupportDir, "ModLibrary", "room-cache", Guid.NewGuid().ToString("N"));
		}
		void Send(Connection connection, RoomModWire message) => server.SendOrderTo(connection, "RoomMod", message.Serialize());
		void Broadcast(RoomModWire message)
		{
			foreach (var connection in server.Conns.Where(c => c.Validated && admitted.Contains(c.PlayerIndex))) Send(connection, message);
		}
		RoomModWire State(string kind) => new() { Kind = kind, Epoch = transaction.Epoch, Id = transaction.TargetId,
			Version = transaction.TargetVersion, Digest = transaction.TargetDigest, Runtime = transaction.CommittedRuntime,
			Map = profile?.MapUid ?? baseMap, Reason = transaction.Failure };
		void Begin(int host, RoomModWire message)
		{
			if (server.Conns.Any(c => c.Validated && !admitted.Contains(c.PlayerIndex))) throw new InvalidOperationException("房间内有玩家尚未支持 Mod 同步。");
			transaction.Begin(host, message.Id, message.Version, message.Digest, Environment.TickCount64);
			cancellation?.Cancel(); upload?.Dispose(); upload = null; Release(candidate); candidate = null; profile = null; previous = null;
			archivePath = null; archiveHash = null; archiveLength = 0; selection = message;
			announced = RoomModPhase.Preparing; Broadcast(State("prepare")); StartPreparation();
		}
		void StartPreparation()
		{
			// A previous cancelled parser is drained before creating another; no unbounded workers.
			if (preparing != null) return;
			var id = transaction.TargetId; var version = transaction.TargetVersion; var digest = transaction.TargetDigest;
			cancellation?.Dispose(); cancellation = new CancellationTokenSource(); var token = cancellation.Token; preparingEpoch = transaction.Epoch;
			preparing = ModIoQueue.Run(() =>
			{
				var prepared = RoomModPreparation.Prepare(BaseRuntime, id, version, digest, baseMap, token, server.Type == ServerType.Skirmish);
				var data = new ModData(prepared.Manifest, Game.Mods, false, true, initializePresentation: false) { RoomDefaultFaction = prepared.Package?.DefaultFaction };
				try { token.ThrowIfCancellationRequested(); _ = data.DefaultRules; data.MapCache.LoadMaps(); _ = data.MapCache[prepared.MapUid].LoadRuleset(); return (prepared, data); }
				catch { DisposeCandidate(data); throw; }
			}, token);
		}
		public void Receive(Connection connection, string text)
		{
			if (disposed || server.State != ServerState.WaitingPlayers || server.IsRanked || BaseRuntime.Manifest.Id != "ra2") return;
			try
			{
				var message = RoomModWire.Parse(text); var player = connection.PlayerIndex;
				var host = server.LobbyInfo.Clients.FirstOrDefault(c => c.IsAdmin && c.Bot == null)?.Index ?? -1;
				if (host < 0) return;
				transaction ??= new RoomModTransaction(host, BaseRuntime.RuntimeContract.Digest);
				if (message.Kind == "hello")
				{
					if (transaction.Phase == RoomModPhase.Applying || transaction.Phase == RoomModPhase.RollingBack) { Send(connection, new RoomModWire { Kind = "wait" }); return; }
					var added = admitted.Add(player); transaction.Join(player, message.Runtime);
					if (admitted.Contains(host)) transaction.SetHost(host);
					Send(connection, new RoomModWire { Kind = "hello", Runtime = BaseRuntime.RuntimeContract.Digest });
					if (transaction.Phase == RoomModPhase.Preparing) Send(connection, State("prepare"));
					else if (added && transaction.CommittedDigest != "") Begin(host, new RoomModWire { Id = transaction.CommittedId, Version = transaction.CommittedVersion, Digest = transaction.CommittedDigest });
					return;
				}
				if (!admitted.Contains(player)) throw new InvalidOperationException("Mod protocol not admitted");
				if (admitted.Contains(host)) transaction.SetHost(host);
				if (message.Kind == "select")
				{
					if (player != host || server.GetClient(connection).IsReady) throw new InvalidOperationException("只有房主可以切换 Mod。");
					Begin(player, message); return;
				}
				if (message.Epoch != transaction.Epoch) return;
				var now = Environment.TickCount64;
				switch (message.Kind)
				{
					case "prepared": transaction.Prepared(player, message.Epoch, message.Digest, now); break;
					case "loaded": transaction.Loaded(player, message.Epoch, message.Digest, message.Runtime, now); break;
					case "restored": transaction.RolledBack(player, message.Epoch, message.Runtime); break;
					case "fail": transaction.Fail("玩家资源验证失败：" + message.Reason, now); break;
					case "offer":
						if (player != host || transaction.Phase != RoomModPhase.Preparing || (upload != null || transferring != null) || message.Digest != transaction.TargetDigest) throw new InvalidOperationException("Unexpected Mod upload");
						upload = new RoomModDownload(directory, message.ArchiveHash, message.Length); archiveHash = message.ArchiveHash; archiveLength = message.Length; uploadExpiry = now + 120000;
						if (upload.Offset == archiveLength) FinishUpload();
						else Send(connection, new RoomModWire { Kind = "upload-ack", Epoch = transaction.Epoch, Offset = upload.Offset }); break;
					case "put":
						if (player != host || upload == null || transaction.Phase != RoomModPhase.Preparing) throw new InvalidOperationException("Unauthorized Mod upload");
						Rate(player, now); upload.Append(message.Offset, message.Chunk()); uploadExpiry = now + 120000;
						if (upload.Offset == archiveLength)
						{
							FinishUpload();
						}
						else Send(connection, new RoomModWire { Kind = "upload-ack", Epoch = transaction.Epoch, Offset = upload.Offset });
						break;
					case "get":
						if (transaction.Phase != RoomModPhase.Preparing) return;
						Rate(player, now);
						if (archivePath == null)
						{
							if (candidate != null && upload == null && transferring == null)
							{
								var digest = transaction.TargetDigest; transferEpoch = transaction.Epoch;
								transferring = ModIoQueue.Run(() =>
								{
									var package = ModPackageLibrary.Open(Platform.SupportDir).ReadCatalog().FirstOrDefault(p => p.PackageDigest == digest);
									if (package == null) throw new FileNotFoundException("等待房主上传 Mod。");
									if (package.Redistribution != "room") throw new InvalidDataException("作者未允许房间分发，请自行导入此 Mod。");
									Directory.CreateDirectory(directory); var path = Path.Combine(directory, package.PackageDigest + ".nhmod");
									using var cache = new ModTransferCache(directory, RoomModDownload.MaximumArchive);
									ModPackageLibrary.Open(Platform.SupportDir).Export(package, path);
									using var stream = File.OpenRead(path); using var sha = SHA256.Create(); return (path, Convert.ToHexString(sha.ComputeHash(stream)).ToLowerInvariant(), stream.Length);
								});
							}
							Send(connection, State("download-wait")); return;
						}
						Send(connection, new RoomModWire { Kind = "data", Epoch = transaction.Epoch, Digest = transaction.TargetDigest, ArchiveHash = archiveHash,
							Length = archiveLength, Offset = message.Offset, Data = RoomModWire.ReadChunk(archivePath, message.Offset) }); break;
				}
				Tick();
			}
			catch (Exception error)
			{
				Send(connection, new RoomModWire { Kind = "error", Epoch = transaction?.Epoch ?? 0, Reason = error.Message.Length > 512 ? error.Message.Substring(0, 512) : error.Message });
				Log.Write("server", "Room Mod request rejected: " + error);
			}
		}
		void Rate(int player, long now)
		{
			if (lastChunk.TryGetValue(player, out var previousTime) && now - previousTime < 15) throw new InvalidDataException("Mod transfer rate exceeded");
			lastChunk[player] = now;
		}
		public void Tick()
		{
			if (disposed || transaction == null || server.State != ServerState.WaitingPlayers) return;
			var now = Environment.TickCount64;
			foreach (var player in admitted.Where(p => !server.Conns.Any(c => c.Validated && c.PlayerIndex == p)).ToArray()) { admitted.Remove(player); lastChunk.Remove(player); transaction.Leave(player, now); }
			if (upload != null && now > uploadExpiry) { upload.Dispose(); upload = null; transaction.Fail("Mod 上传超时，可重新选择后重试。", now); }
			if (preparing?.IsCompleted == true)
			{
				var finished = preparing; preparing = null;
				if (preparingEpoch != transaction.Epoch || transaction.Phase != RoomModPhase.Preparing)
				{
					if (finished.Status == TaskStatus.RanToCompletion) DisposeCandidate(finished.Result.Data); else _ = finished.Exception;
					if (transaction.Phase == RoomModPhase.Preparing) StartPreparation();
				}
				else if (finished.Status == TaskStatus.RanToCompletion)
				{
					(profile, candidate) = finished.Result; owned.Add(candidate); transaction.Prepared(-1, transaction.Epoch, transaction.TargetDigest, now);
				}
				else if (finished.Exception?.GetBaseException() is MissingRoomModPackageException)
				{
					var host = server.Conns.FirstOrDefault(c => c.PlayerIndex == transaction.Host);
					if (host != null) Send(host, State("upload-needed"));
				}
				else transaction.Fail(finished.Exception?.GetBaseException().Message ?? "Mod 准备已取消。", now);
			}
			if (transferring?.IsCompleted == true)
			{
				var finished = transferring; transferring = null;
				if (transferEpoch != transaction.Epoch) { _ = finished.Exception; }
				else if (finished.Status == TaskStatus.RanToCompletion)
				{
					(archivePath, archiveHash, archiveLength) = finished.Result;
					if (candidate == null) StartPreparation(); Broadcast(State("download-available"));
				}
				else if (!(finished.Exception?.GetBaseException() is MissingRoomModPackageException)) transaction.Fail(finished.Exception?.GetBaseException().Message ?? "Mod 传输失败。", now);
			}

			transaction.Tick(now);
			if (announced == transaction.Phase) return;
			announced = transaction.Phase;
			if (announced == RoomModPhase.Applying)
			{
				try { previous = server.ApplyRoomRuntime(candidate, profile.MapUid); Broadcast(State("apply")); transaction.Loaded(-1, transaction.Epoch, transaction.TargetDigest, profile.Runtime, now); }
				catch (Exception error) { transaction.Fail(error.Message, now); }
			}
			else if (announced == RoomModPhase.RollingBack)
			{
				if (previous != null) server.RestoreRoomRuntime(previous);
				Broadcast(State("rollback")); transaction.RolledBack(-1, transaction.Epoch, transaction.CommittedRuntime);
			}
			else if (announced == RoomModPhase.Stable)
			{
				Broadcast(State(transaction.Failure == "" ? "commit" : "cancel")); server.SyncLobbyInfo(); Release(previous?.Data); previous = null; Release(candidate); candidate = null;
			}
			else if (announced == RoomModPhase.Failed) Broadcast(State("error"));
		}
		void Release(ModData data)
		{
			if (data == null || ReferenceEquals(data, server.ModData) || ReferenceEquals(data, BaseRuntime) || !owned.Remove(data)) return;
			data.ModFiles.UnmountAll(); data.Dispose();
		}
		void FinishUpload()
		{
			var receiver = upload; upload = null; var id = transaction.TargetId; var version = transaction.TargetVersion; var digest = transaction.TargetDigest;
			transferEpoch = transaction.Epoch;
			transferring = ModIoQueue.Run(() =>
			{
				using (receiver)
				{
					var path = receiver.Finish(); ModPackageLibrary.Open(Platform.SupportDir).InstallExpected(path, id, version, digest, true);
					return (path, receiver.ArchiveHash, receiver.Length);
				}
			});
		}
		static void DisposeCandidate(ModData data)
		{
			data.ModFiles.UnmountAll(); data.Dispose();
		}
		public void Dispose()
		{
			disposed = true; cancellation?.Cancel(); upload?.Dispose();
			if (preparing != null) _ = preparing.ContinueWith(t => { if (t.Status == TaskStatus.RanToCompletion) DisposeCandidate(t.Result.Data); else _ = t.Exception; });
			if (transferring != null) _ = transferring.ContinueWith(t => { _ = t.Exception; });
			// These are private server candidates, never the client/base runtime shared with the shell.
			foreach (var data in owned.ToArray()) { data.ModFiles.UnmountAll(); data.Dispose(); }
			owned.Clear();
		}
	}
}

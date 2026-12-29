using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Text.Json;
using OpenRA.Network;

namespace OpenRA.Server
{
	public sealed partial class Server
	{
		sealed class ReconnectSlot
		{
			public string Identity;
			public long Deadline, CatchupDeadline;
			public bool Detached, PermanentAI;
			public ReconnectStreamState Stream;
			public Connection Catchup;
			public int Cursor, BarrierFrame, BarrierHash, ActivationInputFrame;
			public long BarrierAt;
			public bool Live;
			public string Version;
		}
		readonly Dictionary<int, ReconnectSlot> reconnectSlots = new();
		readonly Dictionary<int, string> reconnectIdentities = new();
		readonly SortedDictionary<int, List<Order>> reconnectControls = new();
		readonly SortedDictionary<int, int> reconnectHashes = new();
		readonly Dictionary<int, HashSet<int>> reconnectHashWitnesses = new();
		readonly Dictionary<int, long> reconnectHashTimes = new();
		ReconnectSessionRegistry reconnectRegistry;
		ReconnectStreamState reconnectServerStream;
		bool ReconnectionConfigured => Settings.EnableReconnection && rankedServer == null && Type == ServerType.Dedicated;
		volatile bool hasReconnectLeases;
		public bool HasReconnectLeases => hasReconnectLeases;

		bool VerifyReconnectIdentity(Connection conn, HandshakeResponse handshake, out string identity)
		{
			identity = null;
			return handshake.ReconnectProtocolVersion == 1 && ClientKeyAdmissionPolicy.VerifyProof(
			 handshake.ClientKeyPublicKey, handshake.ClientKeyFingerprint, conn.AuthToken,
			 handshake.ClientKeySignature, out identity) && clientKeyAdmissionPolicy.Evaluate(identity, true).Allowed;
		}

		void RegisterReconnectIdentity(Connection conn, HandshakeResponse handshake)
		{
			if (ReconnectionConfigured && VerifyReconnectIdentity(conn, handshake, out var identity))
				reconnectIdentities[conn.ConnectionId] = identity;
		}

		void StartReconnectSessions()
		{
			LobbyInfo.GlobalSettings.ReconnectionEnabled = ReconnectionConfigured && GameSave == null &&
			 Conns.Where(c => c.Validated).All(c => reconnectIdentities.ContainsKey(c.ConnectionId));
			LobbyInfo.GlobalSettings.AITakeoverEnabled = Settings.ReconnectionAITakeover;
			if (!LobbyInfo.GlobalSettings.ReconnectionEnabled) return;
			var grace = Math.Clamp(Settings.ReconnectionGraceSeconds, 1, 600);
			reconnectRegistry = new ReconnectSessionRegistry(() => Game.RunTime, grace * 1000);
			reconnectServerStream = new ReconnectStreamState(0);
			foreach (var conn in Conns.Where(c => c.Validated))
			{
				var identity = reconnectIdentities[conn.ConnectionId];
				var ticket = reconnectRegistry.Register(conn.PlayerIndex, identity, liveReplayHistory.Epoch,
				 ModData.Manifest.Metadata.CompatibilityOrVersion, LobbyInfo.GlobalSettings.Map);
				reconnectSlots[conn.PlayerIndex] = new ReconnectSlot
				{
					Identity = identity,
					Stream = new ReconnectStreamState(0)
				};
				SendOrderTo(conn, "ReconnectTicket", JsonSerializer.Serialize(new
				{
					playerId = ticket.PlayerId,
					token = ticket.Token,
					epoch = liveReplayHistory.Epoch,
					core = ModData.Manifest.Metadata.CompatibilityOrVersion,
					map = LobbyInfo.GlobalSettings.Map,
					graceSeconds = grace
				}));
			}
		}

		bool TryResumeClient(Connection conn, HandshakeResponse handshake)
		{
			if (!LobbyInfo.GlobalSettings.ReconnectionEnabled || !liveReplayHistory.Available ||
			 string.IsNullOrEmpty(handshake.ResumeToken) || handshake.ResumeEpoch != liveReplayHistory.Epoch ||
			 !VerifyReconnectIdentity(conn, handshake, out var identity) ||
			 !string.IsNullOrEmpty(Settings.Password) && handshake.Password != Settings.Password ||
			 Settings.Ban.Union(TempBans).Contains(((IPEndPoint)conn.EndPoint).Address.ToString()))
				return false;

			if (!reconnectRegistry.TryAuthorizeTransportReplacement(handshake.ResumeToken, identity, handshake.ResumeEpoch,
				ModData.Manifest.Metadata.CompatibilityOrVersion, LobbyInfo.GlobalSettings.Map, out var playerId) ||
				!reconnectSlots.TryGetValue(playerId, out var existingSlot) || existingSlot.PermanentAI)
				return false;
			var previous = Conns.FirstOrDefault(c => c.PlayerIndex == playerId && (c.Validated || existingSlot.Catchup == c));
			if (previous == conn) return false;
			if (previous != null)
			{
				// A Wi-Fi/cellular handoff can leave the old TCP connection half-open.
				// Preserve the logical player and history, then exclusively claim its lease.
				if (!PreserveReconnectSlot(previous)) return false;
			}
			if (!reconnectRegistry.TryClaim(handshake.ResumeToken, identity, handshake.ResumeEpoch,
			  ModData.Manifest.Metadata.CompatibilityOrVersion, LobbyInfo.GlobalSettings.Map, conn.ConnectionId, out var ticket))
				return false;
			if (!reconnectSlots.TryGetValue(ticket.PlayerId, out var slot) || !slot.Detached || Game.RunTime >= (slot.CatchupDeadline == 0 ? slot.Deadline : slot.CatchupDeadline))
				return false;
			if (slot.CatchupDeadline == 0) slot.CatchupDeadline = Game.RunTime + 120000;
			slot.Deadline = slot.CatchupDeadline;
			conn.PlayerIndex = ticket.PlayerId;
			conn.LastOrdersFrame = slot.Stream.LastFrame;
			slot.Catchup = conn;
			slot.Version = RuntimeProfileIdentity.TryParse(handshake.RuntimeProfile, out var profile) ? profile.BuildVersion : "Unavailable";
			slot.Cursor = 0;
			slot.Live = false;
			slot.BarrierFrame = 0;
			slot.ActivationInputFrame = 0;
			clientTelemetry.SetTakeoverState(ticket.PlayerId, "catching-up");
			SendOrderTo(conn, "ResumeBegin", JsonSerializer.Serialize(new
			{
				playerId = ticket.PlayerId,
				epoch = liveReplayHistory.Epoch,
				catchupSeconds = 120,
				frame = reconnectServerStream.LastFrame
			}));
			return true;
		}
		bool ShouldBroadcastTo(Connection conn) => conn.Validated ||
		 reconnectSlots.TryGetValue(conn.PlayerIndex, out var slot) && slot.Catchup == conn && slot.Live;

		bool PreserveReconnectSlot(Connection conn)
		{
			if (!LobbyInfo.GlobalSettings.ReconnectionEnabled || !reconnectSlots.TryGetValue(conn.PlayerIndex, out var slot)) return false;
			if (slot.Catchup != null && slot.Catchup != conn) return true;
			if (!conn.Validated && slot.Catchup != conn) return false;
			if (!Conns.Remove(conn)) return true;
			if (conn.Validated) System.Threading.Interlocked.Decrement(ref validatedConnectionCount);
			if (!slot.Detached) slot.CatchupDeadline = 0;
			if (!slot.Detached) slot.Deadline = Game.RunTime + Math.Clamp(Settings.ReconnectionGraceSeconds, 1, 600) * 1000L;
			hasReconnectLeases = true;
			slot.Detached = true;
			slot.Catchup = null;
			slot.Live = false;
			// An unvalidated transport's admission cursor may be ahead of emitted packets.
			// Cancel its queued handoff and retain only the actual canonical stream cursor.
			if (!conn.Validated)
				foreach (var controls in reconnectControls.Values)
					controls.RemoveAll(o => o.TargetString == $"{conn.PlayerIndex} {conn.PlayerIndex} human");
			slot.ActivationInputFrame = 0;
			slot.Stream.ActivationFrame = int.MaxValue;
			slot.Stream = new ReconnectStreamState(conn.Validated ? Math.Max(slot.Stream.LastFrame, conn.LastOrdersFrame) : slot.Stream.LastFrame);
			reconnectRegistry.Disconnect(conn.PlayerIndex);
			orderBuffer.RemovePlayer(conn.PlayerIndex);
			clientTelemetry.Disconnected(conn.PlayerIndex, Settings.ReconnectionAITakeover ? "ai" : "disconnected");
			var client = LobbyInfo.ClientWithIndex(conn.PlayerIndex);
			if (client != null) client.State = Session.ClientState.Disconnected;
			foreach (var pair in reconnectSlots.Where(p => p.Value.Detached))
				ScheduleReconnectControl(pair.Key, Settings.ReconnectionAITakeover ? ChooseReconnectController() : -1, Settings.ReconnectionAITakeover ? "ai" : null);
			conn.Dispose();
			FillReconnectFrames(reconnectServerStream.LastFrame);
			return true;
		}
		void ReassignReconnectControllers()
		{
			foreach (var pair in reconnectSlots.Where(p => p.Value.Detached))
				ScheduleReconnectControl(pair.Key, Settings.ReconnectionAITakeover ? ChooseReconnectController() : -1, Settings.ReconnectionAITakeover ? "ai" : null);
		}

		int ChooseReconnectController()
		{
			var now = Game.RunTime;
			var history = clientTelemetry.Snapshot().ToDictionary(s => s.ClientId);
			return Conns.Where(c => c.Validated && c.PlayerIndex > 0)
				.OrderBy(c => c.TimeSinceLastResponse > 3000 ? 1 : 0)
				.ThenBy(c => latencySamples.TryGetValue(c.PlayerIndex, out var sample) && now >= sample.SampledAt && now - sample.SampledAt <= 5000 ? 0 : 1)
				.ThenBy(c =>
				{
					var score = c.Health != null && c.Health.SampledAt != long.MinValue && now >= c.Health.SampledAt && now - c.Health.SampledAt <= 5000
						? c.Health.Score : latencySamples.TryGetValue(c.PlayerIndex, out var sample) && now >= sample.SampledAt && now - sample.SampledAt <= 5000
							? sample.Milliseconds : 60000;
					return score + (history.TryGetValue(c.PlayerIndex, out var record) ? Math.Min(record.DisconnectCount, 60) * 1000.0 : 0);
				})
				.ThenBy(c => c.PlayerIndex).Select(c => c.PlayerIndex).DefaultIfEmpty(-1).First();
		}

		void ScheduleReconnectControl(int player, int controller, string mode, int frame = 0)
		{
			if (mode == null || mode == "ai" && controller < 1) return;
			if (frame == 0) frame = Math.Max(reconnectServerStream.LastFrame, reconnectSlots.Values.Max(s => s.Stream.LastFrame)) + 1;
			if (!reconnectControls.TryGetValue(frame, out var list)) reconnectControls[frame] = list = new List<Order>();
			list.Add(Order.FromTargetString("ReconnectionControl", $"{player} {controller} {mode}", false));
		}

		void SendCanonicalReconnectPacket(int client, int frame, byte[] data)
		{
			foreach (var conn in Conns.ToArray()) if (ShouldBroadcastTo(conn)) DispatchOrdersToClient(conn, client, frame, data);
			RecordOrder(frame, data, client);
		}

		void FillReconnectFrames(int frame)
		{
			if (reconnectServerStream == null) return;
			foreach (var f in reconnectServerStream.FillThrough(frame))
			{
				var data = reconnectControls.TryGetValue(f, out var controls) ? new OrderPacket(controls).Serialize(0).Skip(4).ToArray() : Array.Empty<byte>();
				reconnectControls.Remove(f);
				SendCanonicalReconnectPacket(0, f, data);
			}
			foreach (var pair in reconnectSlots.ToArray())
			{
				var slot = pair.Value;
				if (!slot.Detached) continue;
				foreach (var f in slot.Stream.FillThrough(frame)) SendCanonicalReconnectPacket(pair.Key, f, Array.Empty<byte>());
			}
		}

		void ObserveReconnectPacket(Connection conn, int frame, byte[] data)
		{
			if (reconnectServerStream == null) return;
			if (data.Length > 0 && data[0] == (byte)OrderType.SyncHash)
			{
				var packet = new byte[data.Length + 4];
				BitConverter.GetBytes(frame).CopyTo(packet, 0);
				data.CopyTo(packet, 4);
				if (conn.Validated && OrderIO.TryParseSync(packet, out var sync) && !desynced)
				{
					reconnectHashes[frame] = sync.SyncHash;
					if (!reconnectHashWitnesses.TryGetValue(frame, out var witnesses))
						reconnectHashWitnesses[frame] = witnesses = new HashSet<int>();
					witnesses.Add(conn.PlayerIndex);
					reconnectHashTimes[frame] = Game.RunTime;
					while (reconnectHashes.Count > 128)
					{
						var oldest = reconnectHashes.First().Key;
						reconnectHashes.Remove(oldest);
						reconnectHashWitnesses.Remove(oldest);
						reconnectHashTimes.Remove(oldest);
					}
				}
				return;
			}
			if (conn.Validated && reconnectSlots.TryGetValue(conn.PlayerIndex, out var active) && !active.Detached)
				active.Stream = new ReconnectStreamState(frame);
			FillReconnectFrames(frame);
			foreach (var pair in reconnectSlots)
			{
				var slot = pair.Value;
				if (slot.Detached && slot.Catchup == conn && slot.ActivationInputFrame > 0 && frame >= slot.Stream.ActivationFrame)
				{
					if (!reconnectRegistry.CanIssueOrders(pair.Key, conn.ConnectionId))
					{
						DropClient(conn);
						return;
					}
					slot.Detached = false;
					slot.Catchup.Validated = true;
					System.Threading.Interlocked.Increment(ref validatedConnectionCount);
					orderBuffer.AddPlayer(pair.Key);
					var client = LobbyInfo.ClientWithIndex(pair.Key);
					if (client != null)
					{
						client.State = Session.ClientState.Ready;
						client.IPAddress = ((IPEndPoint)slot.Catchup.EndPoint).Address.ToString();
					}
					clientTelemetry.Connected(pair.Key, client?.Name, client?.IPAddress, slot.Version);
					clientTelemetry.SetTakeoverState(pair.Key, "human");
					if (Settings.ReconnectionAITakeover)
						foreach (var other in reconnectSlots.Where(p => p.Key != pair.Key && p.Value.Detached))
							ScheduleReconnectControl(other.Key, ChooseReconnectController(), "ai", frame + 1);
					slot.Catchup = null;
				}
			}
		}

		bool RejectUnsafeReconnectPacket(Connection conn, int frame, byte[] data)
		{
			if (reconnectServerStream == null || frame == 0) return false;
			if (data.Length > 0 && data[0] == (byte)OrderType.SyncHash) return false;
			if (frame < 1 || (long)frame + OrderLatency >= int.MaxValue ||
			 (long)frame + OrderLatency > reconnectServerStream.LastFrame + 1024L ||
			 (long)frame + OrderLatency != conn.LastOrdersFrame + 1L)
			{
				DropClient(conn);
				return true;
			}
			try
			{
				var orders = new OrderPacket(new MemoryStream(data));
				if (orders.GetOrders(null).Any(o => o.OrderString == "ReconnectionControl"))
				{
					DropClient(conn);
					return true;
				}
			}
			catch (Exception error) when (error is IOException || error is ArgumentException || error is OverflowException)
			{
				DropClient(conn);
				return true;
			}
			return false;
		}


		void ExpireReconnectToPermanentAI(int player, ReconnectSlot slot)
		{
			reconnectRegistry.Remove(player);
			slot.PermanentAI = true;
			foreach (var controls in reconnectControls.Values)
				controls.RemoveAll(o => o.TargetString == $"{player} {player} human");
			if (slot.Catchup != null)
			{
				SendOrderTo(slot.Catchup, "ServerError", NoPermission);
				Conns.Remove(slot.Catchup);
				slot.Catchup.Dispose();
			}
			slot.Catchup = null;
			slot.Live = false;
			slot.ActivationInputFrame = 0;
			slot.Stream.ActivationFrame = int.MaxValue;
			ScheduleReconnectControl(player, ChooseReconnectController(), "ai");
			FillReconnectFrames(reconnectServerStream.LastFrame);
			clientTelemetry.SetTakeoverState(player, "ai-permanent");
		}

		void RevokeReconnectSlot(int player)
		{
			if (reconnectSlots.TryGetValue(player, out var slot) && slot.Detached)
			{
				var frame = Math.Max(reconnectServerStream.LastFrame, slot.Stream.LastFrame) + 1;
				ScheduleReconnectControl(player, -1, "expired", frame);
				FillReconnectFrames(frame);
				var disconnect = new byte[5];
				disconnect[0] = (byte)OrderType.Disconnect;
				BitConverter.GetBytes(player).CopyTo(disconnect, 1);
				SendCanonicalReconnectPacket(0, frame + 1, disconnect);
				if (slot.Catchup != null)
				{
					SendOrderTo(slot.Catchup, "ServerError", NoPermission);
					Conns.Remove(slot.Catchup);
					slot.Catchup.Dispose();
				}
				LobbyInfo.Clients.RemoveAll(c => c.Index == player);
			}
			reconnectRegistry?.Remove(player);
			reconnectSlots.Remove(player);
			hasReconnectLeases = reconnectSlots.Values.Any(s => s.Detached && !s.PermanentAI && Game.RunTime < s.Deadline);
			clientTelemetry.SetTakeoverState(player, "expired");
		}

		bool InterceptReconnectOrders(Connection conn, int frame, byte[] data)
		{
			if (!reconnectSlots.TryGetValue(conn.PlayerIndex, out var slot) || slot.Catchup != conn) return false;
			if (frame == 0)
			{
				InterpretServerOrders(conn, data);
				return true;
			}
			if (slot.ActivationInputFrame <= 0 || frame < slot.ActivationInputFrame) return true;
			return false;
		}

		bool CommitReconnectActivation(Connection conn, int frame, byte[] data)
		{
			if (!reconnectSlots.TryGetValue(conn.PlayerIndex, out var slot) || slot.Catchup != conn)
				return true;
			if (data.Length > 0 && data[0] == (byte)OrderType.SyncHash)
				return true;
			if (slot.ActivationInputFrame <= 0 || frame < slot.ActivationInputFrame || Game.RunTime >= slot.Deadline)
			{
				DropClient(conn);
				return false;
			}
			if (reconnectRegistry.CanIssueOrders(conn.PlayerIndex, conn.ConnectionId))
				return true;
			if (reconnectRegistry.CommitActivation(conn.PlayerIndex, conn.ConnectionId))
				return true;
			DropClient(conn);
			return false;
		}

		bool InterpretReconnectOrder(Connection conn, Order order)
		{
			if (order.OrderString == "ReconnectLeave")
			{
				var owner = Conns.Contains(conn) && conn.Validated;
				if (!owner && reconnectSlots.TryGetValue(conn.PlayerIndex, out var leaving))
					owner = leaving.Catchup == conn;
				if (owner)
					DropClient(conn, allowReconnect: false);
				return true;
			}

			if (!reconnectSlots.TryGetValue(conn.PlayerIndex, out var slot) || slot.Catchup != conn) return false;
			if (order.OrderString != "ReconnectProof") return true;
			var parts = (order.TargetString ?? "").Split(' ');
			if (parts.Length != 2 || !int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out var frame) ||
			 !int.TryParse(parts[1], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var hash) ||
			 !liveReplayHistory.Available || !slot.Live || frame != slot.BarrierFrame || hash != slot.BarrierHash || desynced ||
			 Game.RunTime - slot.BarrierAt > 30000 ||
			 !reconnectRegistry.StageConfirm(conn.PlayerIndex, conn.ConnectionId, frame, hash, frame, slot.BarrierHash, out var ticket))
			{
				SendOrderTo(conn, "ServerError", NoPermission);
				DropClient(conn);
				return true;
			}
			var last = Math.Max(reconnectServerStream.LastFrame, Conns.Where(c => c.Validated).Select(c => c.LastOrdersFrame).DefaultIfEmpty(0).Max());
			if (last > int.MaxValue - 2 * OrderLatency - 4)
			{
				DropClient(conn);
				return true;
			}
			slot.ActivationInputFrame = last + OrderLatency + 2;
			slot.Stream.ActivationFrame = slot.ActivationInputFrame + OrderLatency;
			conn.LastOrdersFrame = slot.Stream.ActivationFrame - 1;
			ScheduleReconnectControl(conn.PlayerIndex, conn.PlayerIndex, "human", slot.Stream.ActivationFrame);
			SendOrderTo(conn, "ResumeActivated", JsonSerializer.Serialize(new
			{
				frame = slot.ActivationInputFrame,
				token = ticket.Token
			}));
			if (!Conns.Any(c => c.Validated))
				FillReconnectFrames(slot.Stream.ActivationFrame - 1);
			return true;
		}

		bool reconnectUnavailableNotified;

		void TickReconnectSessions()
		{
			if (reconnectServerStream == null) return;
			if (!reconnectUnavailableNotified && (!liveReplayHistory.Available || desynced))
			{
				reconnectUnavailableNotified = true;
				foreach (var conn in Conns.Where(c => c.Validated))
					SendOrderTo(conn, "ReconnectUnavailable", desynced ? "desync" : "history-capacity");
			}
			hasReconnectLeases = reconnectSlots.Values.Any(s => s.Detached && !s.PermanentAI && Game.RunTime < s.Deadline);
			foreach (var pair in reconnectSlots.ToArray())
			{
				var slot = pair.Value;
				if (slot.Detached && !slot.PermanentAI && Game.RunTime >= slot.Deadline)
				{
					if (Settings.ReconnectionAITakeover && ChooseReconnectController() > 0)
						ExpireReconnectToPermanentAI(pair.Key, slot);
					else
						RevokeReconnectSlot(pair.Key);
					continue;
				}

				if (slot.Catchup == null || slot.Live || slot.Catchup.QueuedSendBytes > 1024 * 1024) continue;
				var bytes = 0;
				for (var i = 0; i < 64; i++)
				{
					var result = liveReplayHistory.Read(slot.Cursor, out var from, out var packet);
					if (result == LiveReplayReadResult.Waiting)
					{
						if (reconnectHashes.Count == 0) break;
						var proof = reconnectHashes.Where(p => p.Key <= reconnectServerStream.LastFrame &&
							reconnectHashTimes.TryGetValue(p.Key, out var sampledAt) && Game.RunTime - sampledAt <= 30000 &&
							reconnectHashWitnesses.TryGetValue(p.Key, out var witnesses) &&
							Conns.Any(c => c.Validated && c.PlayerIndex != pair.Key && witnesses.Contains(c.PlayerIndex)))
						.LastOrDefault();
					// Every retained witness was established before capture in this match epoch.
					// Replaying immutable history can verify that earlier barrier after all peers drop.
					// Catch-up reports never populate this evidence map.
					if (proof.Key < 1)
						proof = reconnectHashes.Where(p => p.Key <= reconnectServerStream.LastFrame &&
							reconnectHashWitnesses.TryGetValue(p.Key, out var witnesses) && witnesses.Count > 0)
							.LastOrDefault();
					if (proof.Key < 1) break;
						slot.BarrierAt = Game.RunTime;
						slot.BarrierFrame = proof.Key;
						slot.BarrierHash = proof.Value;
						slot.Live = true;
						SendOrderTo(slot.Catchup, "ResumeBarrier", JsonSerializer.Serialize(new
						{
							frame = proof.Key,
							hash = proof.Value
						}));
						break;
					}
					if (result != LiveReplayReadResult.Record)
					{
						DropClient(slot.Catchup);
						break;
					}
					if (!slot.Catchup.TrySendData(CreateFrame(from, BitConverter.ToInt32(packet, 0), packet.Skip(4).ToArray()))) break;
					slot.Cursor++;
					bytes += packet.Length;
					if (bytes >= 64 * 1024) break;
				}
			}
		}
	}
}

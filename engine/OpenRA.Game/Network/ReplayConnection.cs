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
using OpenRA.FileFormats;

namespace OpenRA.Network
{
	public sealed class ReplayConnection : IConnection
	{
		sealed class Chunk
		{
			public int Frame;
			public (int ClientId, byte[] Packet)[] Packets;
		}

		readonly Queue<Chunk> chunks = new();
		readonly Queue<(int Frame, int SyncHash, ulong DefeatState)> sync = new();
		readonly int orderLatency;

		public readonly int TickCount;
		public readonly int FinalGameTick;
		public readonly bool IsValid;
		public readonly Session LobbyInfo;
		public readonly string Filename;
		public GameSaveSnapshot Snapshot { get; }

		public ReplayConnection(string replayFilename)
			: this(replayFilename, null)
		{
		}

		internal ReplayConnection(string replayFilename, int? replayOrderLatency)
		{
			Filename = replayFilename;
			var metadata = ReplayMetadata.Read(replayFilename)?.GameInfo
				?? throw new InvalidDataException("The replay metadata is missing or invalid.");
			FinalGameTick = metadata.FinalGameTick;

			// Parse replay data into a struct that can be fed to the game in chunks
			// to avoid issues with all immediate orders being resolved on the first tick.
			using (var rs = File.OpenRead(replayFilename))
			{
				rs.Position = rs.Length - 8;
				var metadataLength = rs.ReadInt32();
				var metadataStart = rs.Length - 16 - metadataLength;
				if (metadataLength < 4 || metadataStart < 0)
					throw new InvalidDataException("Invalid replay metadata boundary.");
				rs.Position = 0;

				var packets = new List<(int ClientId, byte[] Packet)>();
				using var context = ReplaySnapshotBootstrap.CreateContext(metadata);
				byte[] snapshotEnvelope = null;
				var snapshotClientId = -1;
				var lastContinuationFrame = -1;
				var pendingFrames = new HashSet<int>();
				var preStartFrames = false;
				while (rs.Position < metadataStart)
				{
					if (metadataStart - rs.Position < 8)
						throw new InvalidDataException("Truncated replay record header.");
					var client = rs.ReadInt32();
					var packetLen = rs.ReadInt32();
					if (packetLen < 4 || packetLen > metadataStart - rs.Position)
						throw new InvalidDataException("Invalid replay record length.");
					if (client == GameSaveSnapshot.Marker)
					{
						if (IsValid || snapshotEnvelope != null || packetLen > GameSaveSnapshot.MaximumEnvelopeBytes + 44)
							throw new InvalidDataException("Invalid or repeated replay snapshot record.");
						snapshotEnvelope = rs.ReadBytes(packetLen);
						continue;
					}
					if (client < 0)
						throw new InvalidDataException("Invalid replay client identifier.");

					var packet = rs.ReadBytes(packetLen);
					var frame = BitConverter.ToInt32(packet, 0);
					if (frame < 0)
						throw new InvalidDataException("Invalid replay frame.");
					if (!IsValid)
						ReplaySnapshotBootstrap.AppendRecord(context, client, packet);

					if (packet.Length > 4 && (packet[4] == (byte)OrderType.Disconnect || packet[4] == (byte)OrderType.SyncHash))
					{
						if (Snapshot != null && OrderIO.TryParseSync(packet, out var checkpointSync) && checkpointSync.Frame < Snapshot.NetFrame)
							continue;
						if (Snapshot != null && OrderIO.TryParseDisconnect((client, packet), out var disconnect) && disconnect.Frame <= Snapshot.ServerFrame)
							throw new InvalidDataException("A replay disconnect overlaps the saved command frontier.");
						packets.Add((client, packet));
						continue;
					}

					if (frame == 0)
					{
						var snapshotStart = false;
						// Parse replay metadata from orders stream
						if (OrderIO.TryParseOrderPacket(packet, out var orders))
						{
							foreach (var o in orders.Orders.GetOrders(null))
							{
								if (o.OrderString == "StartGame")
								{
									if (IsValid)
										throw new InvalidDataException("Repeated replay start order.");
									var direct = ReplaySnapshotBootstrap.IsRequested(o);
									if (direct != (snapshotEnvelope != null) || (direct && preStartFrames))
										throw new InvalidDataException("The replay start order and snapshot do not match.");
									if (direct)
									{
										using var envelope = new MemoryStream(snapshotEnvelope, false);
										Snapshot = GameSaveSnapshot.Read(envelope, envelope.Length, context.GetHashAndReset());
										snapshotClientId = ReplaySnapshotBootstrap.ValidateLobby(Snapshot, LobbyInfo, metadata);
										lastContinuationFrame = Snapshot.ServerFrame;
										TickCount = Snapshot.NetFrame - 1;
										snapshotStart = true;
										snapshotEnvelope = null;
									}
									IsValid = true;
								}
								else if (o.OrderString == "SyncInfo" && !IsValid)
									LobbyInfo = Session.Deserialize(o.TargetString, o.OrderString);
							}
						}
						packets.Add((client, packet));
						if (snapshotStart)
						{
							// Start must be reachable while the order manager is still at frame zero.
							chunks.Enqueue(new Chunk { Frame = 0, Packets = packets.ToArray() });
							packets.Clear();
						}
					}
					else
					{
						preStartFrames |= !IsValid;
						if (Snapshot != null)
						{
							if (client != snapshotClientId || frame < Snapshot.NetFrame)
								throw new InvalidDataException("Invalid replay snapshot continuation player or frame.");
							if (frame <= Snapshot.ServerFrame)
							{
								if (lastContinuationFrame != Snapshot.ServerFrame || !pendingFrames.Add(frame) ||
									!packet.SequenceEqual(Snapshot.PendingPackets[frame - Snapshot.NetFrame]))
									throw new InvalidDataException("The replay repeats or changes saved pending commands.");
								// These packets are installed by snapshot restoration before playback resumes.
								continue;
							}
							if ((long)frame != (long)lastContinuationFrame + 1)
								throw new InvalidDataException("The replay snapshot continuation has a duplicate or missing frame.");
							lastContinuationFrame = frame;
						}
						packets.Add((client, packet));
						// Regular order - finalize the chunk
						chunks.Enqueue(new Chunk { Frame = frame, Packets = packets.ToArray() });
						packets.Clear();

						TickCount = Math.Max(TickCount, frame);
					}
				}
				if (snapshotEnvelope != null)
					throw new InvalidDataException("The replay snapshot has no matching start order.");
				if (packets.Count != 0)
					chunks.Enqueue(new Chunk { Frame = TickCount, Packets = packets.ToArray() });
			}

			if (Snapshot != null)
				orderLatency = Snapshot.OrderLatency;
			else if (replayOrderLatency.HasValue)
				orderLatency = replayOrderLatency.Value;
			else
			{
				var gameSpeeds = Game.ModData.Manifest.Get<GameSpeeds>();
				var gameSpeedName = LobbyInfo.GlobalSettings.OptionOrDefault("gamespeed", gameSpeeds.DefaultSpeed);
				orderLatency = gameSpeeds.Speeds[gameSpeedName].OrderLatency;
			}
		}

		void IConnection.StartGame() { }

		// Do nothing: ignore locally generated orders
		void IConnection.Send(int frame, IEnumerable<Order> orders) { }
		void IConnection.SendImmediate(IEnumerable<Order> orders) { }

		void IConnection.SendSync(int frame, int syncHash, ulong defeatState)
		{
			sync.Enqueue((frame, syncHash, defeatState));
		}

		void IConnection.Receive(OrderManager orderManager)
		{
			while (sync.Count != 0)
				orderManager.ReceiveSync(sync.Dequeue());

			while (chunks.Count != 0 && chunks.Peek().Frame <= orderManager.NetFrameNumber + orderLatency)
			{
				foreach (var o in chunks.Dequeue().Packets)
				{
					if (OrderIO.TryParseDisconnect(o, out var disconnect))
						orderManager.ReceiveDisconnect(disconnect.ClientId, disconnect.Frame);
					else if (OrderIO.TryParseSync(o.Packet, out var sync))
						orderManager.ReceiveSync(sync);
					else if (OrderIO.TryParseOrderPacket(o.Packet, out var orders))
					{
						if (orders.Frame == 0)
							orderManager.ReceiveImmediateOrders(o.ClientId, orders.Orders);
						else
							orderManager.ReceiveOrders(o.ClientId, orders);
					}
					else
						throw new InvalidDataException($"Received unknown packet from client {o.ClientId} with length {o.Packet.Length}");
				}
			}
		}

		int IConnection.LocalClientId => -1;

		void IDisposable.Dispose() { }
	}
}

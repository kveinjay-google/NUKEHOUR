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
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using OpenRA.Server;

namespace OpenRA.Network
{
	public enum ConnectionState
	{
		PreConnecting,
		NotConnected,
		Connecting,
		Connected,
	}

	public interface IConnection : IDisposable
	{
		int LocalClientId { get; }
		void StartGame();
		void Send(int frame, IEnumerable<Order> orders);
		void SendImmediate(IEnumerable<Order> orders);
		void SendSync(int frame, int syncHash, ulong defeatState);
		void Receive(OrderManager orderManager);
	}

	public sealed class EchoConnection : IConnection
	{
		const int LocalClientId = 1;
		readonly Queue<(int Frame, int SyncHash, ulong DefeatState)> sync = new();
		readonly Queue<(int Frame, OrderPacket Orders)> orders = new();
		readonly Queue<OrderPacket> immediateOrders = new();
		bool disposed;

		int IConnection.LocalClientId => LocalClientId;

		void IConnection.StartGame()
		{
			// Inject an empty frame to fill the gap we are making by projecting forward orders
			orders.Enqueue((0, new OrderPacket(Array.Empty<Order>())));
		}

		void IConnection.Send(int frame, IEnumerable<Order> o)
		{
			orders.Enqueue((frame, new OrderPacket(o)));
		}

		void IConnection.SendImmediate(IEnumerable<Order> o)
		{
			immediateOrders.Enqueue(new OrderPacket(o));
		}

		void IConnection.SendSync(int frame, int syncHash, ulong defeatState)
		{
			sync.Enqueue((frame, syncHash, defeatState));
		}

		void IConnection.Receive(OrderManager orderManager)
		{
			while (immediateOrders.TryDequeue(out var i))
			{
				orderManager.ReceiveImmediateOrders(LocalClientId, i);

				// An immediate order may trigger a chain of actions that disposes the OrderManager and connection.
				// Bail out to avoid potential problems from acting on disposed objects.
				if (disposed)
					break;
			}

			// Project orders forward to the next frame
			while (orders.TryDequeue(out var o))
				orderManager.ReceiveOrders(LocalClientId, (o.Frame + 1, o.Orders));

			while (sync.TryDequeue(out var s))
				orderManager.ReceiveSync(s);
		}

		void IDisposable.Dispose()
		{
			disposed = true;
		}
	}

	public sealed class NetworkConnection : IConnection
	{
		public readonly ConnectionTarget Target;
		internal ReplayRecorder Recorder { get; private set; }
		internal bool HasUnacknowledgedOrders => sentOrders.Count != 0;
		readonly Queue<(int Frame, int SyncHash, ulong DefeatState)> sentSync = new();
		readonly Queue<(int Frame, int SyncHash, ulong DefeatState)> queuedSyncPackets = new();

		readonly Queue<(int Frame, OrderPacket Orders)> sentOrders = new();
		readonly Queue<OrderPacket> sentImmediateOrders = new();
		readonly ConcurrentQueue<(int FromClient, byte[] Data)> receivedPackets = new();
		readonly SemaphoreSlim receivedSlots = new(256, 256);
		readonly ConcurrentQueue<long> receivedPacketTimes = MultiplayerTiming.Enabled ? new() : null;
		readonly CancellationTokenSource receiveCancellation = new();
		readonly ReconnectClientState reconnectState = new();
		readonly bool resumeRequested;
		readonly SortedDictionary<int, int> resumeSync = new();
		readonly Queue<(int Frame, int SyncHash, ulong DefeatState)> orderManagerSyncCatchup = new();
		int lastSentFrame;
		public ReconnectClientTicket ResumeTicket => reconnectState.Ticket;
		public bool IsCatchingUp => reconnectState.IsCatchingUp;
		public int CatchupTimeoutSeconds => reconnectState.CatchupSeconds;
		public int CatchupTargetFrame => Math.Max(reconnectState.CatchupTargetFrame, Math.Max(reconnectState.BarrierFrame, reconnectState.ActivationFrame));
		public bool CanIssueGameplayOrders => !resumeRequested || reconnectState.Activated && lastSentFrame >= reconnectState.ActivationFrame;
		public bool IsReconnectAttempt => resumeRequested;
		public bool ReconnectFailed { get; private set; }
		public void RejectResume()
		{
			ReconnectFailed = true;
			ErrorMessage = "Reconnect synchronization failed";
			((IDisposable)this).Dispose();
			connectionState = ConnectionState.NotConnected;
		}
		public void LeaveSession()
		{
			if (ResumeTicket != null && connectionState == ConnectionState.Connected)
				leaveQueued = Send(new OrderPacket(new[] { Order.FromTargetString("ReconnectLeave", "", true) }).Serialize(0));
		}
		public bool AcceptReconnectTicket(string json, string core)
		{
			if (!reconnectState.AcceptTicket(json, core)) return false;
			// The server sends transport pings even while maps and Worlds are loading.
			// Bound silence so a black-holed Wi-Fi path can enter the retry loop.
			var socket = tcp?.Client;
			if (socket != null)
			{
				try { socket.ReceiveTimeout = 15000; }
				catch (ObjectDisposedException) { /* Keep the capability for the next transport. */ }
				catch (SocketException) { /* The receive loop will report transport failure. */ }
			}
			return true;
		}
		public void DisableReconnect()
		{
			reconnectState.ForgetTicket();
			if (resumeRequested && !CanIssueGameplayOrders) RejectResume();
		}
		public bool BeginResume(string json)
		{
			if (!resumeRequested || !reconnectState.Begin(json)) return false;
			clientId = ResumeTicket.PlayerId;
			return true;
		}
		public bool AcceptResumeBarrier(string json)
		{
			if (!reconnectState.Barrier(json)) return false;
			TryResumeProof(); return true;
		}
		public bool ActivateResume(string json) => reconnectState.Activate(json);
		void TryResumeProof()
		{
			if (reconnectState.BarrierFrame > 0 && resumeSync.TryGetValue(reconnectState.BarrierFrame, out var existingHash) && existingHash != reconnectState.BarrierHash)
			{
				RejectResume();
				return;
			}
			if (resumeSync.TryGetValue(reconnectState.BarrierFrame, out var hash) &&
				reconnectState.TryProof(reconnectState.BarrierFrame, hash, out var proof))
				Send(new OrderPacket(new[] { Order.FromTargetString("ReconnectProof", proof, true) }).Serialize(0));
		}
		TcpClient tcp;
		readonly Socket localSocket;
		readonly Thread connectThread;
		readonly object transportGate = new();
		BoundedConnectionWriter writer;
		bool leaveQueued;
		Thread receiveThread;
		volatile ConnectionState connectionState = ConnectionState.Connecting;
		volatile int clientId;
		volatile bool disposed;
		readonly bool localSession;
		readonly LocalSessionLifecycle localLifecycle = new();
		public bool IsLocalSession => localSession;
		public bool LocalSessionInterruptedByBackground => localSession && localLifecycle.InterruptedByBackground;

		public void NotifyLocalSessionInactive()
		{
			if (!localSession) return;
			localLifecycle.Inactive();
			Log.Write("client", $"[{DateTime.UtcNow:O}] Local session inactive: retaining world and transport.");
		}

		public void NotifyLocalSessionActivated()
		{
			if (!localSession) return;
			localLifecycle.Activated();
			Log.Write("client", $"[{DateTime.UtcNow:O}] Local session activated: transport={connectionState}; backgroundInterrupted={LocalSessionInterruptedByBackground}.");
		}
		long lastReceiveTime;

		public NetworkConnection(ConnectionTarget target, ReconnectClientTicket resume = null, bool localSession = false, Socket localSocket = null)
		{
			if (localSession && (!target.IsLoopback || resume != null))
				throw new ArgumentException("A local session must use an owned loopback server without a reconnect lease.", nameof(localSession));
			if (localSocket != null && !localSession)
				throw new ArgumentException("A paired socket requires an owned local session.", nameof(localSocket));
			this.localSession = localSession;
			this.localSocket = localSocket;
			Target = target;
			resumeRequested = resume != null;
			if (resume != null && !reconnectState.AcceptSavedTicket(resume))
				throw new ArgumentException("Invalid reconnect ticket", nameof(resume));
			connectThread = new Thread(localSocket == null ? NetworkConnectionConnect : NetworkConnectionReceive)
			{
				Name = $"{GetType().Name} (connect to {target})",
				IsBackground = true
			};
			if (localSocket != null) EndPoint = new IPEndPoint(IPAddress.Loopback, 0);
			connectThread.Start();
		}

		// Called on the game thread after a real background/foreground transition.
		// A recent packet proves the transport survived; preserve it and queued orders.
		public bool PrepareForForegroundRecovery()
		{
			if (disposed || localSession || ResumeTicket == null || ReconnectFailed || !receivedPackets.IsEmpty ||
				connectionState != ConnectionState.Connected || Game.RunTime - Interlocked.Read(ref lastReceiveTime) < 2000)
				return false;

			tcp?.Close();
			connectionState = ConnectionState.NotConnected;
			return true;
		}

		public ConnectionState ConnectionState => connectionState;

		public IPEndPoint EndPoint { get; private set; }

		public string ErrorMessage { get; private set; }

		void NetworkConnectionConnect()
		{
			var deadline = System.Diagnostics.Stopwatch.StartNew();
			foreach (var endpoint in Target.GetConnectEndPoints().Take(4))
			{
				if (disposed || deadline.ElapsedMilliseconds >= 5000) break;
				var candidate = new TcpClient(endpoint.AddressFamily)
				{
					NoDelay = true,
					ReceiveTimeout = resumeRequested ? 15000 : 60000,
					SendTimeout = 5000
				};
				try
				{
					using var timeout = CancellationTokenSource.CreateLinkedTokenSource(receiveCancellation.Token);
					timeout.CancelAfter((int)Math.Max(1, 5000 - deadline.ElapsedMilliseconds));
					candidate.ConnectAsync(endpoint.Address, endpoint.Port, timeout.Token).AsTask().GetAwaiter().GetResult();
					lock (transportGate)
					{
						if (disposed) { candidate.Close(); break; }
						tcp = candidate;
						EndPoint = (IPEndPoint)tcp.Client.RemoteEndPoint;
						receiveThread = new Thread(NetworkConnectionReceive)
						{
							Name = $"{GetType().Name} (receive from {EndPoint})",
							IsBackground = true
						};
						receiveThread.Start();
					}
					return;
				}
				catch (Exception ex)
				{
					candidate.Close();
					ErrorMessage = "Failed to connect";
					Log.Write("client", $"Failed to connect to {endpoint}: {ex.Message}");
				}
			}
			connectionState = ConnectionState.NotConnected;
		}

		void NetworkConnectionReceive()
		{
			try
			{
				if (localSocket != null) localSocket.ReceiveTimeout = 5000;
				using var localStream = localSocket != null ? LocalSocketPair.OpenStream(localSocket) : null;
				var stream = localStream ?? tcp.GetStream();
				var handshakeProtocol = stream.ReadInt32();

				if (handshakeProtocol != ProtocolVersion.Handshake)
					throw new InvalidOperationException($"Handshake protocol version mismatch. Server={handshakeProtocol} Client={ProtocolVersion.Handshake}");

				clientId = stream.ReadInt32();
				// The in-process singleplayer server is suspended together with the app.
				// Keep the bounded handshake timeout, but do not expire an idle local game.
				if (localSocket != null) localSocket.ReceiveTimeout = 0;
				else if (localSession) tcp.ReceiveTimeout = 0;
				Interlocked.Exchange(ref lastReceiveTime, Game.RunTime);
				lock (transportGate)
				{
					if (disposed) return;
					writer = new BoundedConnectionWriter(stream, CloseTransport, clientId, ownedLocalSession: localSession);
					connectionState = ConnectionState.Connected;
				}

				while (true)
				{
					var len = stream.ReadInt32();
					var client = stream.ReadInt32();
					if (len < 4 || len > Server.Connection.MaxOrderLength + 4)
						throw new InvalidDataException("Invalid network packet size");
					var buf = stream.ReadBytes(len);
					Interlocked.Exchange(ref lastReceiveTime, Game.RunTime);
					using (MultiplayerTiming.Measure(MultiplayerMetric.ClientReceiveBackpressure, clientId))
						receivedSlots.Wait(receiveCancellation.Token);
					if (MultiplayerTiming.Enabled) receivedPacketTimes.Enqueue(MultiplayerTiming.Timestamp);
					receivedPackets.Enqueue((client, buf));
					if (MultiplayerTiming.Enabled) MultiplayerTiming.Record(MultiplayerMetric.ClientReceiveQueueDepth,
						client: clientId, value: receivedPackets.Count, extra: buf.Length);
				}
			}
			catch (Exception ex)
			{
				ErrorMessage = "Connection failed";
				Log.Write("client", $"Connection to {EndPoint} failed: {ex}");
			}
			finally
			{
				if (localSession && !disposed) localLifecycle.TransportLost();
				writer?.Dispose();
				connectionState = ConnectionState.NotConnected;
			}
		}

		int IConnection.LocalClientId => clientId;

		void IConnection.StartGame() { }

		void IConnection.Send(int frame, IEnumerable<Order> orders)
		{
			lastSentFrame = frame;
			if (resumeRequested && (!reconnectState.Activated || !reconnectState.CanSend(frame))) return;
			var o = new OrderPacket(orders);
			sentOrders.Enqueue((frame, o));
			Send(o.Serialize(frame));
		}

		void IConnection.SendImmediate(IEnumerable<Order> orders)
		{
			var permitted = resumeRequested && !CanIssueGameplayOrders
				? orders.Where(order => order.OrderString == "HandshakeResponse" || order.OrderString == "Pong" || order.OrderString == "ReconnectProof").ToArray()
				: orders.ToArray();
			if (permitted.Length == 0) return;
			var o = new OrderPacket(permitted);
			sentImmediateOrders.Enqueue(o);
			Send(o.Serialize(0));
		}

		void IConnection.SendSync(int frame, int syncHash, ulong defeatState)
		{
			if (resumeRequested && !CanIssueGameplayOrders)
			{
				resumeSync[frame] = syncHash;
				while (resumeSync.Count > 128) resumeSync.Remove(resumeSync.Keys.First());
				TryResumeProof();
				orderManagerSyncCatchup.Enqueue((frame, syncHash, defeatState));
				return;
			}
			// Send sync packets together with the next set of orders.
			// This was originally explained as reducing network bandwidth
			// (TCP overhead?), but the original discussions have been lost to time.
			// Add the sync packets to the send queue before adding them to the local sync queue in the Send() method.
			// Otherwise the client will process the local sync queue before sending the packet.
			queuedSyncPackets.Enqueue((frame, syncHash, defeatState));
		}

		bool Send(byte[] packet)
		{
			using var trace = DiagnosticTrace.Scope(DiagnosticSubsystem.Network, "NetworkConnection.EnqueueSend");
			trace.Progress(packet.Length, receivedPackets.Count);
			using var ms = new MemoryStream();
			ms.Write(packet.Length);
			ms.Write(packet);
			foreach (var sync in queuedSyncPackets)
			{
				var data = OrderIO.SerializeSync(sync);
				ms.Write(data.Length);
				ms.Write(data);
				sentSync.Enqueue(sync);
			}

			queuedSyncPackets.Clear();
			return writer?.Enqueue(ms.ToArray()) == true;
		}

		void IConnection.Receive(OrderManager orderManager)
		{
			using var networkTiming = MultiplayerTiming.Measure(MultiplayerMetric.ClientReceiveBatch, client: clientId, frame: orderManager.NetFrameNumber, value: MultiplayerTiming.Enabled ? receivedPackets.Count : 0);
			using var trace = DiagnosticTrace.Scope(DiagnosticSubsystem.Network, "NetworkConnection.ReceiveQueues");
			trace.Progress(receivedPackets.Count, sentImmediateOrders.Count);
			while (orderManagerSyncCatchup.TryDequeue(out var local)) orderManager.ReceiveSync(local);
			if (resumeRequested && reconnectState.Activated && orderManager.NetFrameNumber >= reconnectState.ActivationFrame && CanIssueGameplayOrders && IsCatchingUp)
			{
				reconnectState.Finish();
				orderManager.World?.OnReconnectCaughtUp();
			}
			// Locally generated orders
			while (sentImmediateOrders.TryDequeue(out var i))
			{
				orderManager.ReceiveImmediateOrders(clientId, i);
				Recorder?.Receive(clientId, i.Serialize(0));

				// An immediate order may trigger a chain of actions that disposes the OrderManager and connection.
				// Bail out to avoid potential problems from acting on disposed objects.
				if (disposed)
					return;
			}

			while (sentSync.TryDequeue(out var s))
			{
				orderManager.ReceiveSync(s);
				Recorder?.Receive(clientId, OrderIO.SerializeSync(s));
			}

			// Orders from other players
			while (receivedPackets.TryPeek(out var next))
			{
				if (IsCatchingUp && next.Data.Length >= 4)
				{
					var nextFrame = BitConverter.ToInt32(next.Data, 0);
					if (nextFrame > 0 && orderManager.GameStarted && nextFrame > orderManager.NetFrameNumber + 16)
						break;
				}
				if (!receivedPackets.TryDequeue(out var p)) break;
				if (MultiplayerTiming.Enabled && receivedPacketTimes.TryDequeue(out var queuedAt))
					MultiplayerTiming.Since(MultiplayerMetric.ClientReceiveQueueAge, queuedAt,
						p.FromClient, p.Data.Length >= 4 ? BitConverter.ToInt32(p.Data, 0) : 0, value: receivedPackets.Count, extra: p.Data.Length);
				receivedSlots.Release();
				if (OrderIO.TryParseDisconnect(p, out var disconnect))
				{
					orderManager.ReceiveDisconnect(disconnect.ClientId, disconnect.Frame);
					Recorder?.Receive(p.FromClient, p.Data);
				}
				else if (OrderIO.TryParseSync(p.Data, out var sync))
				{
					orderManager.ReceiveSync(sync);
					Recorder?.Receive(p.FromClient, p.Data);
				}
				else if (OrderIO.TryParseTickScale(p, out var scale))
					orderManager.ReceiveTickScale(scale);
				else if (OrderIO.TryParsePingRequest(p, out var timestamp))
				{
					// Note that processing this here, rather than in NetworkConnectionReceive,
					// so that poor world tick performance can be reflected in the latency measurement
					Send(OrderIO.SerializePingResponse(timestamp, (byte)orderManager.OrderQueueLength));
				}
				else if (OrderIO.TryParseAck(p, out var ackFrame, out var ackCount))
				{
					if (ackCount > sentOrders.Count)
						throw new InvalidOperationException($"Received Ack for {ackCount} > {sentOrders.Count} frames.");

					// The Acknowledgement packet is a placeholder that tells us to process the first packet in our
					// local sent buffer and the frame at which it should be applied. This is an optimization to avoid having
					// to send the (much larger than 5 byte) packet back to us over the network.
					OrderPacket packet;
					if (ackCount != 1)
					{
						var orders = Enumerable.Range(0, ackCount)
							.Select(i => sentOrders.Dequeue().Orders);
						packet = OrderPacket.Combine(orders);
					}
					else
						packet = sentOrders.Dequeue().Orders;

					orderManager.ReceiveOrders(clientId, (ackFrame, packet));
					if (localSession && connectionState == ConnectionState.Connected) localLifecycle.GameplayProgress();
					Recorder?.Receive(clientId, packet.Serialize(ackFrame));
				}
				else if (OrderIO.TryParseOrderPacket(p.Data, out var orders))
				{
					if (orders.Frame == 0)
						orderManager.ReceiveImmediateOrders(p.FromClient, orders.Orders);
					else
						orderManager.ReceiveOrders(p.FromClient, orders);

					Recorder?.Receive(p.FromClient, p.Data);
				}
				else
					throw new InvalidDataException($"Received unknown packet from client {p.FromClient} with length {p.Data.Length}");

				// An immediate order may trigger a chain of actions that disposes the OrderManager and connection.
				// Bail out to avoid potential problems from acting on disposed objects.
				if (disposed)
					return;
			}
		}

		public void StartRecording(Func<string> chooseFilename)
		{
			// If we have a previous recording then save/dispose it and start a new one.
			Recorder?.Dispose();
			Recorder = new ReplayRecorder(chooseFilename);
		}

		void CloseTransport()
		{
			if (localSession && !disposed) localLifecycle.TransportLost();
			connectionState = ConnectionState.NotConnected;
			try { receiveCancellation.Cancel(); }
			finally
			{
				localSocket?.Dispose();
				tcp?.Close();
			}
		}

		void IDisposable.Dispose()
		{
			lock (transportGate)
			{
				if (disposed) return;
				disposed = true;
			}

			if (leaveQueued)
				writer?.Complete();
			else
			{
				writer?.Dispose();
				CloseTransport();
			}

			if (Thread.CurrentThread != connectThread) connectThread.Join(1000);
			if (!leaveQueued && receiveThread != null && Thread.CurrentThread != receiveThread) receiveThread.Join(1000);
			Recorder?.Dispose();
		}
	}
}

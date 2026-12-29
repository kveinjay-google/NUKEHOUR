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
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Threading;

namespace OpenRA.Server
{
	public sealed class Connection : IDisposable
	{
		public const int MaxOrderLength = 131072;

		// Cap ping history at 15 seconds as a balance between expiring stale state and having enough data for decent statistics
		const int MaxPingSamples = 15;

		public int PlayerIndex { get; internal set; }
		public readonly int ConnectionId;
		public readonly string AuthToken;
		public readonly EndPoint EndPoint;
		public readonly Stopwatch ConnectionTimer = Stopwatch.StartNew();

		public long TimeSinceLastResponse => Game.RunTime - lastReceivedTime;

		public readonly ConnectionHealth Health = new();

		public bool TimeoutMessageShown;
		public bool Validated;
		internal bool OpensGuestAdmission;
		public int LastOrdersFrame;

		long lastReceivedTime = 0;

		const int MaximumQueuedBytes = 2 * 1024 * 1024;
		readonly Server owner;
		readonly BlockingCollection<byte[]> sendQueue = new(512);
		int queuedBytes;
		public int QueuedSendBytes => Volatile.Read(ref queuedBytes);
		readonly Queue<int> pingHistory = new();

		public Connection(Server server, Socket socket, string authToken)
		{
			owner = server;
			PlayerIndex = server.ChooseFreePlayerIndex();
			ConnectionId = PlayerIndex;
			AuthToken = authToken;
			EndPoint = server.UsesLocalSocketPair ? new IPEndPoint(IPAddress.Loopback, 0) : socket.RemoteEndPoint;

			new Thread(SendReceiveLoop)
			{
				Name = $"Client communication ({EndPoint}",
				IsBackground = true
			}.Start((server, socket));
		}

		static byte[] CreatePingFrame()
		{
			var ms = new MemoryStream(21);
			ms.Write(13);
			ms.Write(0);
			ms.Write(0);
			ms.WriteByte((byte)OrderType.Ping);
			ms.Write(Game.RunTime);
			return ms.GetBuffer();
		}

		void SendReceiveLoop(object s)
		{
			var (server, socket) = ((Server, Socket))s;

			var receiveBuffer = new byte[1024];
			var readBuffer = new List<byte>();
			var state = ReceiveState.Header;
			var expectLength = 8;
			var frame = 0;
			var lastPingSent = Stopwatch.StartNew();

			try
			{
				socket.Blocking = false;
				// Only listener-backed connections use TCP. Darwin's adopted socketpair
				// handles do not reliably report their family on the iOS runtime.
				if (!server.UsesLocalSocketPair)
					socket.NoDelay = true;

				while (true)
				{
					// Client has been dropped by the server
					if (sendQueue.IsCompleted)
						return;

					// Regularly check player ping
					// Owned local worlds stop ticking while iOS is inactive. Heartbeats
					// are unnecessary there and otherwise accumulate until foregrounding.
					if (server.IsMultiplayer && lastPingSent.ElapsedMilliseconds > 1000 && TrySendData(CreatePingFrame()))
						lastPingSent.Restart();

					// Send all data immediately, we will block again on read
					while (sendQueue.TryTake(out var data, 0))
					{
						Interlocked.Add(ref queuedBytes, -data.Length);
						using var socketTiming = MultiplayerTiming.Measure(MultiplayerMetric.ServerSocketWrite, PlayerIndex, value: data.Length);
						var start = 0;
						var length = data.Length;

						// Non-blocking sends are free to send only part of the data
						while (start < length)
						{
							var sent = socket.Send(data, start, length - start, SocketFlags.None, out var error);
							if (error == SocketError.WouldBlock)
							{
								if (!server.IsMultiplayer)
								{
									// Map loading or suspension may temporarily stop the local reader.
									if (sendQueue.IsAddingCompleted || server.State == ServerState.ShuttingDown)
										return;
									socket.Poll(50000, SelectMode.SelectWrite);
									continue;
								}

								Log.Write("server", $"Non-blocking send of {length - start} bytes failed. Falling back to blocking send.");
								socket.Blocking = true;
								socket.SendTimeout = 5000;
								sent = socket.Send(data, start, length - start, SocketFlags.None);
								socket.Blocking = false;
							}
							else if (error != SocketError.Success)
								throw new SocketException((int)error);

							if (sent <= 0)
								throw new SocketException((int)SocketError.ConnectionReset);

							start += sent;
						}
					}

					// Bound idle read waiting to 10ms so queued traffic is never held behind a long poll.
					if (socket.Poll(10000, SelectMode.SelectRead))
					{
						var read = socket.Receive(receiveBuffer);
						if (read == 0)
						{
							// Empty packet signals that the client has been dropped
							Log.Write("server", $"Closing socket connection to {EndPoint} because the peer closed the stream.");
							return;
						}

						if (read > 0)
						{
							readBuffer.AddRange(receiveBuffer.Take(read));
							lastReceivedTime = Game.RunTime;
							TimeoutMessageShown = false;
						}

						while (readBuffer.Count >= expectLength)
						{
							var bytes = readBuffer.GetRange(0, expectLength).ToArray();
							readBuffer.RemoveRange(0, expectLength);

							switch (state)
							{
								case ReceiveState.Header:
								{
									expectLength = BitConverter.ToInt32(bytes, 0) - 4;
									frame = BitConverter.ToInt32(bytes, 4);
									state = ReceiveState.Data;

									if (expectLength < 0 || (server.IsMultiplayer && expectLength > MaxOrderLength))
									{
										Log.Write("server", $"Closing socket connection to {EndPoint} because of excessive order length: {expectLength}");
										return;
									}

									break;
								}

								case ReceiveState.Data:
								{
									// Ping packets are sent and processed internally within this thread to reduce
									// server-introduced latencies from polling loops
									if (expectLength == 10 && bytes[0] == (byte)OrderType.Ping)
									{
										if (pingHistory.Count == MaxPingSamples)
											pingHistory.Dequeue();

										pingHistory.Enqueue((int)(Game.RunTime - BitConverter.ToInt64(bytes, 1)));
										if (MultiplayerTiming.Enabled) MultiplayerTiming.Record(MultiplayerMetric.ServerPing, client: PlayerIndex,
											value: pingHistory.Last(), extra: pingHistory.Max() - pingHistory.Min());
										server.OnConnectionPing(this, pingHistory.ToArray(), bytes[9]);
									}
									else
										server.OnConnectionPacket(this, frame, bytes);

									expectLength = 8;
									state = ReceiveState.Header;

									break;
								}
							}
						}
					}


				}
			}
			catch (SocketException e)
			{
				Log.Write("server", $"Closing socket connection to {EndPoint} because of socket error: {e}");
			}
			catch (Exception e)
			{
				// Do not let a background communication failure disappear without a trace.
				// The client will still be disconnected, but the full exception is needed to
				// distinguish a protocol failure from an apparent simulation freeze.
				Log.Write("server", $"Closing socket connection to {EndPoint} because of an unexpected communication error: {e}");
			}
			finally
			{
				// Wake a restore producer even if the socket failed before the server
				// event loop could process the disconnect.
				sendQueue.CompleteAdding();
				server.OnConnectionDisconnect(this);
				socket.Dispose();
			}
		}

		public bool TrySendData(byte[] data)
		{
			if (sendQueue.IsAddingCompleted)
				return false;

			try
			{
				if (data == null || data.Length > MaximumQueuedBytes)
                    return false;
                var total = Interlocked.Add(ref queuedBytes, data.Length);
                if (total > MaximumQueuedBytes || !sendQueue.TryAdd(data))
                {
                    Interlocked.Add(ref queuedBytes, -data.Length);
                    return false;
                }
                if (MultiplayerTiming.Enabled) MultiplayerTiming.Record(MultiplayerMetric.ServerSendQueueBytes, client: PlayerIndex, value: total, extra: sendQueue.Count);
                return true;
			}
			catch (InvalidOperationException)
			{
				// Occurs if the collection is marked completed for adding by another thread.
				Interlocked.Add(ref queuedBytes, -data.Length);
				return false;
			}
		}

		// Save restoration can enqueue an entire match faster than the socket drains it.
		// Apply backpressure only to historical packets, retaining the live-traffic limits.
		internal bool TrySendSaveData(byte[] data, int timeoutMilliseconds)
		{
			if (data == null || data.Length > MaximumQueuedBytes || timeoutMilliseconds < 0 || timeoutMilliseconds > 5000)
				return false;

			var local = owner != null && !owner.IsMultiplayer;
			var timer = local ? null : Stopwatch.StartNew();
			do
			{
				if (local && owner.State == ServerState.ShuttingDown)
					return false;
				if (TrySendData(data))
					return true;
				if (sendQueue.IsAddingCompleted || (!local && timer.ElapsedMilliseconds >= timeoutMilliseconds))
					return false;

				Thread.Sleep(1);
			}
			while (true);
		}

		public void Dispose()
		{
			// Tell the sendReceiveThread that the socket should be closed
			sendQueue.CompleteAdding();
		}
	}

	public enum ReceiveState { Header, Data }
}

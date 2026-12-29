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
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace OpenRA.Network
{
	// One independently paced, read-only replay consumer. No gameplay orders ever leave this connection.
	public sealed class LiveReplayConnection : IConnection
	{
		const int MaximumQueueBytes = 2 * 1024 * 1024;
		const int MaximumResponseBytes = 65536;
		readonly object gate = new();
		readonly Queue<(int Frame, (int ClientId, byte[] Packet)[] Packets)> chunks = new();
		readonly List<(int ClientId, byte[] Packet)> pending = new();
		readonly Queue<(int Frame, int SyncHash, ulong DefeatState)> localSync = new();
		readonly CancellationTokenSource cancellation = new();
		readonly HttpClient http;
		readonly Task worker;
		int queuedBytes;
		volatile string error;
		volatile bool valid;
		volatile bool completed;
		volatile int latestFrame;
		Session lobbyInfo;
		string mapUid;
		byte[] mapArchive;
		string mapSha256;
		string bearer;
		long nextRequestAt;

		public string Error => error;
		public bool IsValid => valid;
		public bool Completed => completed;
		public int LatestFrame => latestFrame;
		public Session LobbyInfo { get { lock (gate) return lobbyInfo; } }
		public string MapUid { get { lock (gate) return mapUid; } }
		public byte[] MapArchive { get { lock (gate) return mapArchive == null ? null : (byte[])mapArchive.Clone(); } }
		public string MapSha256 { get { lock (gate) return mapSha256; } }
		public Task Completion => worker;
		public int LocalClientId => -1;

		public static Uri ParseLink(Uri link, out string ticket, out string epoch)
		{
			ticket = epoch = null;
			if (link == null || !link.IsAbsoluteUri || link.UserInfo.Length != 0 ||
				(link.Scheme != Uri.UriSchemeHttps && !(link.Scheme == Uri.UriSchemeHttp && link.IsLoopback)) ||
				link.Query.Length != 0 || link.Fragment.Length > 4096)
				throw new ArgumentException("Invalid observation link.");
			foreach (var item in link.Fragment.TrimStart('#').Split('&'))
			{
				var pair = item.Split('=', 2);
				if (pair.Length != 2)
					throw new ArgumentException("Invalid observation credential.");
				var value = Uri.UnescapeDataString(pair[1]);
				if (pair[0] == "ticket" && ticket == null)
					ticket = value;
				else if (pair[0] == "epoch" && epoch == null)
					epoch = value;
				else
					throw new ArgumentException("Invalid observation credential.");
			}

			if (string.IsNullOrEmpty(ticket) || ticket.Length > 2048 || string.IsNullOrEmpty(epoch) || epoch.Length > 128)
				throw new ArgumentException("Missing observation credential.");
			foreach (var c in ticket + epoch)
				if (char.IsControl(c) || char.IsWhiteSpace(c))
					throw new ArgumentException("Invalid observation credential.");
			return new UriBuilder(link) { Fragment = "" }.Uri;
		}

		public LiveReplayConnection(Uri observationLink, string expectedCore, bool downloadMap = true, IReadOnlyCollection<string> availableMapUids = null)
		{
			var endpoint = ParseLink(observationLink, out var ticket, out var epoch);
			if (string.IsNullOrEmpty(expectedCore))
				throw new ArgumentException("Expected core version is required.", nameof(expectedCore));
			http = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false }) { Timeout = TimeSpan.FromSeconds(15) };
			bearer = ticket;
			var installedMaps = availableMapUids == null ? new HashSet<string>(StringComparer.Ordinal) : new HashSet<string>(availableMapUids, StringComparer.Ordinal);
			worker = Poll(endpoint, ticket, epoch, expectedCore, downloadMap, installedMaps, cancellation.Token);
		}

		async Task Poll(Uri endpoint, string ticket, string epoch, string expectedCore, bool downloadMap, HashSet<string> installedMaps, CancellationToken token)
		{
			try
			{
				var cursor = 0;
				long fullSince = 0;
				while (!token.IsCancellationRequested)
				{
					// Stop fetching when the bounded local queue is full; retain the cursor server-side.
					bool full;
					lock (gate) full = queuedBytes > MaximumQueueBytes - MaximumResponseBytes;
					if (full)
					{
						if (fullSince == 0) fullSince = Environment.TickCount64;
						if (Environment.TickCount64 - fullSince > 30000)
							throw new InvalidDataException("Observation reader is too slow.");
						await Task.Delay(100, token).ConfigureAwait(false);
						continue;
					}

					fullSince = 0;
					using var document = await Fetch(endpoint, ticket, "cursor=" + cursor + "&epoch=" + Uri.EscapeDataString(epoch), token).ConfigureAwait(false);
					var root = document.RootElement;
					if (root.GetProperty("epoch").GetString() != epoch || root.GetProperty("core").GetString() != expectedCore)
						throw new InvalidDataException("Observation match or core version changed.");
					if (!root.GetProperty("available").GetBoolean())
						throw new InvalidDataException("Complete observation history is unavailable.");
					if (!root.GetProperty("started").GetBoolean())
					{
						await Task.Delay(250, token).ConfigureAwait(false);
						continue;
					}

					if (downloadMap)
					{
						var requestedMap = root.GetProperty("map").GetString();
						if (!installedMaps.Contains(requestedMap))
							await DownloadMap(endpoint, ticket, epoch, requestedMap, token).ConfigureAwait(false);
						downloadMap = false;
					}

					var records = root.GetProperty("records");
					if (records.GetArrayLength() > 128 || root.GetProperty("nextCursor").GetInt32() != (long)cursor + records.GetArrayLength())
						throw new InvalidDataException("Invalid observation cursor.");
					lock (gate)
					{
						var responseMap = root.GetProperty("map").GetString();
						if (mapUid != null && mapUid != responseMap)
							throw new InvalidDataException("Observation map changed.");
						mapUid = responseMap;
						foreach (var record in records.EnumerateArray())
						{
							var packet = record.GetProperty("packet").GetBytesFromBase64();
							if (packet.Length < 4 || packet.Length > 32768 || queuedBytes + packet.Length + 32 > MaximumQueueBytes)
								throw new InvalidDataException("Observation queue limit exceeded.");
							var frame = BitConverter.ToInt32(packet, 0);
							if (frame < 0)
								throw new InvalidDataException("Invalid observation frame.");
							pending.Add((record.GetProperty("clientId").GetInt32(), packet));
							queuedBytes += packet.Length + 32;
							if (!OrderIO.TryParseOrderPacket(packet, out var orders))
								continue;
							if (frame == 0 && !valid)
								foreach (var order in orders.Orders.GetOrders(null))
								{
									if (order.OrderString == "SyncInfo") lobbyInfo = Session.Deserialize(order.TargetString, order.OrderString);
									if (order.OrderString == "StartGame")
									{
										if (lobbyInfo == null || lobbyInfo.GlobalSettings.Map != mapUid)
											throw new InvalidDataException("Observation initial session does not match its map.");
										valid = true;
									}
								}
							if (frame > 0)
							{
								chunks.Enqueue((frame, pending.ToArray()));
								pending.Clear();
								latestFrame = Math.Max(latestFrame, frame);
							}
						}

						cursor = root.GetProperty("nextCursor").GetInt32();
						if (root.GetProperty("completed").GetBoolean())
						{
							if (pending.Count != 0) chunks.Enqueue((latestFrame, pending.ToArray()));
							pending.Clear();
							completed = true;
							return;
						}
					}

					if (records.GetArrayLength() == 0) await Task.Delay(100, token).ConfigureAwait(false);
				}
			}
			catch (OperationCanceledException) when (token.IsCancellationRequested) { }
			catch (Exception) { error = "Live observation stopped: access expired, incompatible data, or connection failure."; }
		}

		async Task<JsonDocument> Fetch(Uri endpoint, string ticket, string query, CancellationToken token)
		{
			var wait = nextRequestAt - Environment.TickCount64;
			if (wait > 0) await Task.Delay((int)wait, token).ConfigureAwait(false);
			nextRequestAt = Environment.TickCount64 + 40;
			using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
			timeout.CancelAfter(TimeSpan.FromSeconds(15));
			using var request = new HttpRequestMessage(HttpMethod.Get, new UriBuilder(endpoint) { Query = query }.Uri);
			request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", bearer);
			using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token).ConfigureAwait(false);
			if (!response.IsSuccessStatusCode)
				throw new InvalidDataException("Observation access was denied or expired.");
			if (response.Headers.TryGetValues("X-Observation-Ticket", out var renewed))
				foreach (var value in renewed)
				{
					if (value.Length == 0 || value.Length > 2048) throw new InvalidDataException("Invalid renewed observation credential.");
					foreach (var c in value)
						if (char.IsControl(c) || char.IsWhiteSpace(c)) throw new InvalidDataException("Invalid renewed observation credential.");
					bearer = value;
				}
			if (response.Content.Headers.ContentLength > MaximumResponseBytes)
				throw new InvalidDataException("Observation response exceeds its limit.");
			using var stream = await response.Content.ReadAsStreamAsync(timeout.Token).ConfigureAwait(false);
			using var buffer = new MemoryStream();
			var bytes = new byte[4096];
			int count;
			while ((count = await stream.ReadAsync(bytes.AsMemory(), timeout.Token).ConfigureAwait(false)) != 0)
			{
				if (buffer.Length + count > MaximumResponseBytes)
					throw new InvalidDataException("Observation response exceeds its limit.");
				buffer.Write(bytes, 0, count);
			}

			return JsonDocument.Parse(buffer.ToArray(), new JsonDocumentOptions { MaxDepth = 16 });
		}

		async Task DownloadMap(Uri endpoint, string ticket, string epoch, string uid, CancellationToken token)
		{
			if (!RoomMapArchive.ValidUid(uid))
				throw new InvalidDataException("Invalid observation map.");
			using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
			timeout.CancelAfter(TimeSpan.FromMinutes(2));
			using var output = new MemoryStream();
			var total = -1;
			string hash = null;
			for (var chunk = 0; chunk < 512; chunk++)
			{
				using var document = await Fetch(endpoint, ticket, "map_offset=" + output.Length + "&epoch=" + Uri.EscapeDataString(epoch), timeout.Token).ConfigureAwait(false);
				var root = document.RootElement;
				var declaredTotal = root.GetProperty("total").GetInt32();
				var declaredHash = root.GetProperty("sha256").GetString();
				if (root.GetProperty("epoch").GetString() != epoch || root.GetProperty("map").GetString() != uid ||
					root.GetProperty("offset").GetInt32() != output.Length || declaredTotal <= 0 || declaredTotal > RoomMapArchive.MaxBytes ||
					declaredHash?.Length != 64 || (total != -1 && (total != declaredTotal || hash != declaredHash)))
					throw new InvalidDataException("Observation map transfer changed or exceeded limits.");
				total = declaredTotal;
				hash = declaredHash;
				var data = root.GetProperty("data").GetBytesFromBase64();
				if (data.Length == 0 || data.Length > 32768 || output.Length + data.Length > total)
					throw new InvalidDataException("Invalid observation map chunk.");
				output.Write(data, 0, data.Length);
				if (output.Length == total)
				{
					var archive = output.ToArray();
					RoomMapArchive.Validate(archive, uid, hash, Game.ModData);
					lock (gate) { mapArchive = archive; mapSha256 = hash; }
					return;
				}
			}

			throw new InvalidDataException("Observation map exceeded chunk limit.");
		}

		public int SuggestedTimestep(int currentFrame, int normalTimestep) => latestFrame > (long)currentFrame + 30 ? 1 : normalTimestep;
		public void StartGame() { }
		public void Send(int frame, IEnumerable<Order> orders) { }
		public void SendImmediate(IEnumerable<Order> orders) { }
		public void SendSync(int frame, int syncHash, ulong defeatState)
		{
			if (localSync.Count >= 128) { error = "Live observation sync queue exceeded its limit."; cancellation.Cancel(); return; }
			localSync.Enqueue((frame, syncHash, defeatState));
		}

		public void Receive(OrderManager orderManager)
		{
			while (localSync.Count != 0) orderManager.ReceiveSync(localSync.Dequeue());
			var latency = 0;
			var info = LobbyInfo;
			if (info != null)
			{
				var speeds = Game.ModData.Manifest.Get<GameSpeeds>();
				latency = speeds.Speeds[info.GlobalSettings.OptionOrDefault("gamespeed", speeds.DefaultSpeed)].OrderLatency;
			}

			while (true)
			{
				(int ClientId, byte[] Packet)[] packets;
				lock (gate)
				{
					if (chunks.Count == 0 || chunks.Peek().Frame > (long)orderManager.NetFrameNumber + latency) break;
					packets = chunks.Dequeue().Packets;
					foreach (var p in packets) queuedBytes -= p.Packet.Length + 32;
				}

				foreach (var p in packets)
				{
					if (OrderIO.TryParseDisconnect(p, out var disconnect)) orderManager.ReceiveDisconnect(disconnect.ClientId, disconnect.Frame);
					else if (OrderIO.TryParseSync(p.Packet, out var sync)) orderManager.ReceiveSync(sync);
					else if (OrderIO.TryParseOrderPacket(p.Packet, out var orders))
					{
						if (orders.Frame == 0) orderManager.ReceiveImmediateOrders(p.ClientId, orders.Orders);
						else orderManager.ReceiveOrders(p.ClientId, orders);
					}
					else { error = "Invalid observation order packet."; cancellation.Cancel(); return; }
				}
			}
		}

		public void Dispose() { cancellation.Cancel(); http.Dispose(); }
	}
}

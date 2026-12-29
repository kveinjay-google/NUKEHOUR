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
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using OpenRA.FileFormats;

namespace OpenRA.Network
{
	public sealed class ReplayRecorder
	{
		// Arbitrary value.
		const int CreateReplayFileMaxRetryCount = 128;

		public ReplayMetadata Metadata;
		BinaryWriter writer;
		readonly Func<string> chooseFilename;
		readonly Func<string, Stream> createReplay;
		MemoryStream preStartBuffer = new();
		GameSaveSnapshot snapshot;
		Session lobbyInfo;

		Order ReadGameStart(byte[] data)
		{
			if (!OrderIO.TryParseOrderPacket(data, out var orders) || orders.Frame != 0)
				return null;

			Order start = null;
			foreach (var order in orders.Orders.GetOrders(null))
			{
				if (order.OrderString == "SyncInfo" && start == null)
					lobbyInfo = Session.Deserialize(order.TargetString, order.OrderString);
				else if (order.OrderString == "StartGame")
				{
					if (start != null)
						throw new InvalidDataException("Repeated replay start order.");
					start = order;
				}
			}
			return start;
		}

		public ReplayRecorder(Func<string> chooseFilename)
			: this(chooseFilename, CreateReplay)
		{
		}

		internal ReplayRecorder(Func<string> chooseFilename, Func<string, Stream> createReplay)
		{
			this.chooseFilename = chooseFilename ?? throw new ArgumentNullException(nameof(chooseFilename));
			this.createReplay = createReplay ?? throw new ArgumentNullException(nameof(createReplay));

			writer = new BinaryWriter(preStartBuffer);
		}

		public void SetSnapshot(GameSaveSnapshot value)
		{
			if (disposed || preStartBuffer == null || snapshot != null)
				throw new InvalidOperationException("A replay snapshot must be registered once before game start.");
			if (value == null)
				throw new ArgumentNullException(nameof(value));
			value.Validate();
			snapshot = value;
		}

		static Stream CreateReplay(string filename)
		{
			var mod = Game.ModData.Manifest;
			var dir = Path.Combine(Platform.SupportDir, "Replays", mod.Id, Game.ModData.UserContentStorageVersion);

			if (!Directory.Exists(dir))
				Directory.CreateDirectory(dir);

			FileStream file = null;
			var id = -1;
			while (file == null)
			{
				var fullFilename = Path.Combine(dir, id < 0 ? $"{filename}.orarep" : $"{filename}-{id}.orarep");
				id++;
				try
				{
					file = File.Create(fullFilename);
				}
				catch (IOException ex)
				{
					if (id > CreateReplayFileMaxRetryCount)
						throw new ArgumentException($"Error creating replay file \"{filename}.orarep\"", ex);
				}
			}

			return file;
		}

		void StartSavingReplay(int clientId, byte[] data, Order start)
		{
			var direct = ReplaySnapshotBootstrap.IsRequested(start);
			if (direct != (snapshot != null))
				throw new InvalidDataException("The replay start order and snapshot do not match.");

			writer.Flush();
			var initialContent = preStartBuffer.ToArray();
			using var envelope = new MemoryStream();
			if (direct)
			{
				ReplaySnapshotBootstrap.ValidateLobby(snapshot, lobbyInfo, Metadata?.GameInfo);
				using var context = ReplaySnapshotBootstrap.CreateContext(Metadata.GameInfo);
				context.AppendData(initialContent);
				ReplaySnapshotBootstrap.AppendRecord(context, clientId, data);
				snapshot.Write(envelope, context.GetHashAndReset());
			}

			var file = createReplay(chooseFilename());
			try
			{
				file.Write(initialContent);
				if (direct)
				{
					file.Write(GameSaveSnapshot.Marker);
					file.Write(checked((int)envelope.Length));
					envelope.WriteTo(file);
				}
			}
			catch
			{
				file.Dispose();
				throw;
			}

			writer.Dispose();
			preStartBuffer = null;
			writer = new BinaryWriter(file);
			snapshot = null;
		}

		static bool PrivateAdmissionOrder(string name) => name is
			"HandshakeRequest" or "HandshakeResponse" or "ReconnectTicket" or "ResumeBegin" or
			"ResumeBarrier" or "ReconnectProof" or "ResumeActivated" or "ReconnectLeave";

		static byte[] StripPrivateAdmissionOrders(byte[] packet)
		{
			if (packet.Length < 4 || BitConverter.ToInt32(packet, 0) != 0 || !OrderIO.TryParseOrderPacket(packet, out _))
				return packet;

			using var input = new MemoryStream(packet, false);
			input.Position = 4;
			using var reader = new BinaryReader(input);
			using var output = new MemoryStream();
			output.Write(0);
			var removed = false;
			while (input.Position < input.Length)
			{
				var start = (int)input.Position;
				var order = Order.Deserialize(null, reader);
				if (order != null && PrivateAdmissionOrder(order.OrderString))
					removed = true;
				else
					// Copy public orders verbatim: reserializing without a World loses actor IDs.
					output.Write(packet, start, (int)input.Position - start);
			}

			return !removed ? packet : output.Length == 4 ? null : output.ToArray();
		}

		public void Receive(int clientID, byte[] data)
		{
			if (disposed) // TODO: This can be removed once NetworkConnection is fixed to dispose properly.
				return;

			data = StripPrivateAdmissionOrders(data);
			if (data == null)
				return;

			if (preStartBuffer != null)
			{
				var start = ReadGameStart(data);
				if (start != null)
					StartSavingReplay(clientID, data, start);
			}

			writer.Write(clientID);
			writer.Write(data.Length);
			writer.Write(data);
		}

		public void ReceiveFrame(int clientID, int frame, byte[] data)
		{
			var ms = new MemoryStream(4 + data.Length);
			ms.Write(frame);
			ms.Write(data);
			Receive(clientID, ms.GetBuffer());
		}

		bool disposed;

		public void Dispose()
		{
			if (disposed)
				return;
			disposed = true;

			if (Metadata != null)
			{
				if (Metadata.GameInfo != null)
					Metadata.GameInfo.EndTimeUtc = DateTime.UtcNow;
				Metadata.Write(writer);
			}

			preStartBuffer?.Dispose();
			writer.Close();
		}
	}

	internal static class ReplaySnapshotBootstrap
	{
		internal static bool IsRequested(Order start)
		{
			if (string.IsNullOrEmpty(start.TargetString))
				return false;
			var settings = MiniYaml.FromString(start.TargetString, "Replay snapshot start");
			var markers = settings.Where(node => node.Key == "SaveSnapshot").ToArray();
			if (markers.Length == 0)
				return false;
			if (markers.Length != 1 || markers[0].Value.Value != "1")
				throw new InvalidDataException("Invalid replay snapshot start marker.");
			return true;
		}

		internal static IncrementalHash CreateContext(GameInformation metadata)
		{
			if (metadata == null)
				throw new InvalidDataException("A replay snapshot requires game metadata.");

			// Result fields change during the resumed match. Bind the complete startup identity.
			var identity = GameInformation.Deserialize(metadata.Serialize(), "Replay snapshot metadata");
			// Metadata loading returns local timestamps from UTC text. Avoid applying that
			// conversion again when canonicalizing the already-loaded replay metadata.
			identity.StartTimeUtc = metadata.StartTimeUtc.Kind == DateTimeKind.Local
				? metadata.StartTimeUtc.ToUniversalTime() : metadata.StartTimeUtc;
			identity.FinalGameTick = 0;
			identity.EndTimeUtc = default;
			foreach (var player in identity.Players)
			{
				player.Outcome = default;
				player.OutcomeTimestampUtc = default;
				player.DisconnectFrame = 0;
			}

			var context = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
			var bytes = Encoding.UTF8.GetBytes(identity.Serialize());
			context.AppendData(Encoding.UTF8.GetBytes("OpenRA replay snapshot context 1\n"));
			context.AppendData(BitConverter.GetBytes(bytes.Length));
			context.AppendData(bytes);
			return context;
		}

		internal static void AppendRecord(IncrementalHash context, int clientId, byte[] packet)
		{
			context.AppendData(BitConverter.GetBytes(clientId));
			context.AppendData(BitConverter.GetBytes(packet.Length));
			context.AppendData(packet);
		}

		internal static int ValidateLobby(GameSaveSnapshot snapshot, Session lobby, GameInformation metadata)
		{
			if (lobby == null || metadata == null || string.IsNullOrEmpty(metadata.MapUid) ||
				lobby.GlobalSettings.Map != metadata.MapUid ||
				lobby.Clients.Any(client => client.Index < 0) ||
				lobby.Clients.Select(client => client.Index).Distinct().Count() != lobby.Clients.Count)
				throw new InvalidDataException("Invalid replay snapshot lobby or metadata.");

			var humans = lobby.NonBotClients.ToArray();
			var occupied = lobby.Clients.Where(client => client.Slot != null).ToArray();
			if (humans.Length != 1 || occupied.Length != snapshot.ClientSlots.Count ||
				occupied.Select(client => client.Slot).Distinct(StringComparer.Ordinal).Count() != occupied.Length ||
				occupied.Any(client => !lobby.Slots.ContainsKey(client.Slot) || !snapshot.ClientSlots.ContainsKey(client.Slot)) ||
				metadata.Players.Any(player => lobby.ClientWithIndex(player.ClientIndex) == null))
				throw new InvalidDataException("The replay snapshot player mapping does not match its lobby.");

			var human = humans[0];
			if (human.Slot != null ? snapshot.ClientSlots[human.Slot] != snapshot.LocalClientId :
				snapshot.ClientSlots.Values.Contains(snapshot.LocalClientId))
				throw new InvalidDataException("The replay snapshot has an invalid local player mapping.");
			return human.Index;
		}
	}
}

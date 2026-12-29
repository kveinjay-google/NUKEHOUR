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
using System.Security.Cryptography;
using System.Text;
using OpenRA.Primitives;
using OpenRA.Server;

namespace OpenRA.Network
{
	public class SlotClient
	{
		public readonly Color Color;
		public readonly string Faction;
		public readonly int SpawnPoint;
		public readonly int Team;
		public readonly int Handicap;
		public readonly string Slot;
		public readonly string Bot;
		public readonly string BotDifficulty = "";
		public readonly bool IsAdmin;

		public readonly string BotName;

		public SlotClient() { }

		public SlotClient(Session.Client client)
		{
			Color = client.Color;
			Faction = client.Faction;
			SpawnPoint = client.SpawnPoint;
			Team = client.Team;
			Handicap = client.Handicap;
			Slot = client.Slot;
			Bot = client.Bot;
			BotDifficulty = client.BotDifficulty;
			IsAdmin = client.IsAdmin;

			if (client.Bot != null)
				BotName = client.Name;
		}

		public void ApplyTo(Session.Client client)
		{
			client.Color = Color;
			client.Faction = Faction;
			client.SpawnPoint = SpawnPoint;
			client.Team = Team;
			client.Handicap = Handicap;
			client.Slot = Slot;
			client.Bot = Bot;
			client.BotDifficulty = BotDifficulty;
			client.IsAdmin = IsAdmin;

			if (Bot != null)
				client.Name = BotName;
		}

		public static SlotClient Deserialize(MiniYaml data)
		{
			return FieldLoader.Load<SlotClient>(data);
		}

		public MiniYamlNode Serialize(string key)
		{
			return new MiniYamlNode($"SlotClient@{key}", FieldSaver.Save(this));
		}
	}

	public class GameSave
	{
		public const int EOFMarker = -2;
		public const int MetadataMarker = -1;
		public const int TraitDataMarker = -3;
		// The disk section contains all traits, each sent separately during restore.
		const int MaxTraitSectionBytes = 16 * 1024 * 1024;

		readonly MemoryStream ordersStream = new();

		// Loaded from file and updated during gameplay
		public int LastOrdersFrame { get; private set; }
		public int LastSyncFrame { get; private set; }
		byte[] lastSyncPacket = Array.Empty<byte>();
		public GameSaveSnapshot Snapshot { get; private set; }

		// Loaded from file or set on game start
		public Session.Global GlobalSettings { get; private set; }
		public Dictionary<string, Session.Slot> Slots { get; private set; }
		public Dictionary<string, SlotClient> SlotClients { get; private set; }
		public Dictionary<int, MiniYaml> TraitData = new();
		Dictionary<int, MiniYaml> pendingTraitData;

		// Set on game start
		int[] clientsBySlotIndex = Array.Empty<int>();
		int firstBotSlotIndex = -1;

		public GameSave()
		{
			LastOrdersFrame = -1;
			Slots = new Dictionary<string, Session.Slot>();
		}

		// Browsing saves must not allocate or replay their orders and actor state.
		public static Session.Global ReadPreviewSettings(string filepath)
		{
			using var stream = File.OpenRead(filepath);
			if (stream.Length < 12)
				throw new InvalidDataException("Truncated orasav file");
			stream.Seek(-12, SeekOrigin.End);
			var metadataOffset = stream.ReadInt32();
			var traitDataOffset = stream.ReadInt32();
			if (stream.ReadInt32() != EOFMarker || metadataOffset < 0 ||
				traitDataOffset <= metadataOffset || traitDataOffset >= stream.Length - 12 ||
				(long)traitDataOffset - metadataOffset < 16 + Order.SyncHashOrderLength)
				throw new InvalidDataException("Invalid orasav preview metadata");

			stream.Position = metadataOffset;
			if (stream.ReadInt32() != MetadataMarker)
				throw new InvalidDataException("Invalid orasav preview metadata");
			stream.Seek(8 + Order.SyncHashOrderLength, SeekOrigin.Current);
			var text = ReadMetadataText(stream, traitDataOffset);
			var nodes = MiniYaml.FromString(text, $"{filepath}:globalSettings");
			if (nodes.Count != 1 || nodes[0].Key != "GlobalSettings")
				throw new InvalidDataException("Invalid orasav global settings");
			return Session.Global.Deserialize(nodes[0].Value);
		}

		public GameSave(string filepath)
		{
			using (var rs = File.OpenRead(filepath))
			{
				if (rs.Length < 12)
					throw new InvalidDataException("Truncated orasav file");
				rs.Seek(-12, SeekOrigin.End);
				var metadataOffset = rs.ReadInt32();
				var traitDataOffset = rs.ReadInt32();
				if (rs.ReadInt32() != EOFMarker || metadataOffset < 0 ||
					(long)traitDataOffset - metadataOffset < 24 + Order.SyncHashOrderLength ||
					traitDataOffset > rs.Length - 20)
					throw new InvalidDataException("Invalid orasav file");

				rs.Seek(metadataOffset, SeekOrigin.Begin);
				if (rs.ReadInt32() != MetadataMarker)
					throw new InvalidDataException("Invalid orasav file");

				LastOrdersFrame = rs.ReadInt32();
				LastSyncFrame = rs.ReadInt32();
				lastSyncPacket = rs.ReadBytes(Order.SyncHashOrderLength);

				var globalSettings = MiniYaml.FromString(ReadMetadataText(rs, traitDataOffset), $"{filepath}:globalSettings");
				if (globalSettings.Count != 1 || globalSettings[0].Key != "GlobalSettings")
					throw new InvalidDataException("Invalid orasav global settings");
				GlobalSettings = Session.Global.Deserialize(globalSettings[0].Value);

				var slots = MiniYaml.FromString(ReadMetadataText(rs, traitDataOffset), $"{filepath}:slots");
				Slots = new Dictionary<string, Session.Slot>();
				foreach (var s in slots)
				{
					var slot = Session.Slot.Deserialize(s.Value);
					if (string.IsNullOrEmpty(slot.PlayerReference) || !Slots.TryAdd(slot.PlayerReference, slot))
						throw new InvalidDataException("Invalid orasav player slot");
				}

				var slotClients = MiniYaml.FromString(ReadMetadataText(rs, traitDataOffset), $"{filepath}:slotClients");
				SlotClients = new Dictionary<string, SlotClient>();
				foreach (var s in slotClients)
				{
					var slotClient = SlotClient.Deserialize(s.Value);
					if (string.IsNullOrEmpty(slotClient.Slot) || !Slots.ContainsKey(slotClient.Slot) ||
						!SlotClients.TryAdd(slotClient.Slot, slotClient))
						throw new InvalidDataException("Invalid orasav slot client");
				}

				if (rs.Position != traitDataOffset || rs.ReadInt32() != TraitDataMarker)
					throw new InvalidDataException("Invalid orasav file");

				var traitLength = rs.ReadInt32();
				if (traitLength < 0 || traitLength > MaxTraitSectionBytes || traitLength != rs.Length - rs.Position - 12)
					throw new InvalidDataException("Invalid orasav trait section length");
				var traitData = MiniYaml.FromString(Encoding.UTF8.GetString(rs.ReadBytes(traitLength)), $"{filepath}:traitData");
				foreach (var td in traitData)
					if (!Exts.TryParseInt32Invariant(td.Key, out var traitIndex) || traitIndex < 0 ||
						!TraitData.TryAdd(traitIndex, td.Value))
						throw new InvalidDataException("Invalid orasav trait identifier");

				rs.Seek(metadataOffset, SeekOrigin.Begin);
				var metadataDigest = SHA256.HashData(rs.ReadBytes(traitDataOffset - metadataOffset));
				rs.Seek(0, SeekOrigin.Begin);
				var hasSnapshot = metadataOffset >= 4 && rs.ReadInt32() == GameSaveSnapshot.Marker;
				rs.Position = 0;
				if (hasSnapshot)
				{
					Snapshot = GameSaveSnapshot.Read(rs, metadataOffset, metadataDigest);
					if (LastOrdersFrame != Snapshot.ServerFrame || LastSyncFrame != Snapshot.NetFrame - 1)
						throw new InvalidDataException("The direct-save frontier does not match its metadata.");
				}
				else
				{
					ordersStream.SetLength(metadataOffset);
					rs.ReadBytes(ordersStream.GetBuffer(), 0, metadataOffset);
					ValidateOrders(ordersStream, metadataOffset);
					ordersStream.Position = metadataOffset;
				}
			}
		}

		static string ReadMetadataText(Stream stream, long sectionEnd)
		{
			if (sectionEnd - stream.Position < 4)
				throw new InvalidDataException("Truncated orasav metadata");

			var length = stream.ReadInt32();
			if (length < 0 || length > Connection.MaxOrderLength || length > sectionEnd - stream.Position)
				throw new InvalidDataException("Invalid orasav metadata text length");
			return Encoding.UTF8.GetString(stream.ReadBytes(length));
		}

		static void WriteMetadataText(Stream stream, string text)
		{
			if (Encoding.UTF8.GetByteCount(text) > Connection.MaxOrderLength)
				throw new InvalidDataException("Save metadata exceeds the maximum section size");
			stream.WriteLengthPrefixedString(Encoding.UTF8, text);
		}

		void ValidateOrders(Stream stream, int metadataOffset)
		{
			if (LastOrdersFrame < 0 || LastSyncFrame < 0 || LastSyncFrame > LastOrdersFrame ||
				lastSyncPacket[0] != (byte)OrderType.SyncHash)
				throw new InvalidDataException("Invalid orasav checkpoint");

			var slotNames = Slots.Keys.ToArray();
			var previousFrame = 0;
			stream.Position = 0;
			while (stream.Position < metadataOffset)
			{
				if (metadataOffset - stream.Position < 12)
					throw new InvalidDataException("Truncated orasav order header");

				var length = stream.ReadInt32();
				if (length < 8 || length > metadataOffset - stream.Position)
					throw new InvalidDataException("Invalid orasav order length");

				var frame = stream.ReadInt32();
				var slot = stream.ReadInt32();
				if (frame != previousFrame + 1 || frame > LastOrdersFrame)
					throw new InvalidDataException("Invalid orasav order frame");
				if (slot < 0 || slot >= slotNames.Length || !SlotClients.ContainsKey(slotNames[slot]))
					throw new InvalidDataException("Invalid orasav order slot");

				previousFrame = frame;
				stream.Position += length - 8;
			}

			if (previousFrame != LastOrdersFrame)
				throw new InvalidDataException("Incomplete orasav order history");
		}

		public void StartGame(Session lobbyInfo, MapPreview map)
		{
			// Game orders are mapped from a client index to the slot that they occupy
			// Orders from spectators are ignored, which is not a problem in practice
			// because all immediate orders are also ignored
			clientsBySlotIndex = lobbyInfo.Slots.Keys.Select(s =>
			{
				var client = lobbyInfo.ClientInSlot(s);
				return client != null ? client.Index : -1;
			}).ToArray();

			// Perform a deep clone by round-tripping the data
			GlobalSettings = Session.Global.Deserialize(lobbyInfo.GlobalSettings.Serialize().Value);
			Slots = new Dictionary<string, Session.Slot>();
			SlotClients = new Dictionary<string, SlotClient>();
			foreach (var s in lobbyInfo.Slots)
			{
				Slots[s.Key] = Session.Slot.Deserialize(s.Value.Serialize().Value);

				var playerReference = map.Players.Players[s.Value.PlayerReference];
				var client = lobbyInfo.ClientInSlot(s.Key);

				// Only save the client state relevant to the game (faction, team, etc).
				// Admin and bot controller state is inherited and/or reassigned by the server at load time
				if (playerReference.Playable && client != null)
				{
					SlotClients[s.Key] = new SlotClient(client);

					// See HACK comment in DispatchOrders about reassigning bot orders
					if (client.Bot != null && firstBotSlotIndex < 0)
						firstBotSlotIndex = clientsBySlotIndex.IndexOf(client.Index);
				}
			}
		}

		public void DispatchOrders(Connection conn, int frame, byte[] data)
		{
			// Sync packet - we only care about the last value
			if (data.Length > 0 && data[0] == (byte)OrderType.SyncHash && frame > LastSyncFrame)
			{
				if (data.Length != Order.SyncHashOrderLength)
				{
					Log.Write("debug", $"Dropped sync order with length {data.Length}. Expected length {Order.SyncHashOrderLength}.");
					return;
				}

				LastSyncFrame = frame;
				lastSyncPacket = data;
			}

			if (frame <= LastOrdersFrame)
				return;

			// Ignore immediate orders
			if (data.Length > 0 && data[0] == 0xFE)
				return;

			var clientSlot = clientsBySlotIndex.IndexOf(conn.PlayerIndex);

			// Handle orders that were sent by spectators
			if (clientSlot == -1)
			{
				// HACK: Assume that this is a bot order sent by its controller client
				// who is a spectator. The network data doesn't contain enough information
				// for us to confirm this, or to know which bot this is supposed to belong to...
				//
				// For skirmish games it is sufficient to map everything to the first bot,
				// because even if the bot choice is wrong, the bot-to-client remapping in ParseOrders
				// will give the right client as there is only one human client to choose from!
				// TODO: This will need to be fixed properly before implementing multiplayer saves
				clientSlot = firstBotSlotIndex;
			}

			ordersStream.Position = ordersStream.Length;
			ordersStream.Write(data.Length + 8);
			ordersStream.Write(frame);
			ordersStream.Write(clientSlot);
			ordersStream.Write(data);
			LastOrdersFrame = frame;
		}

		public void ParseOrders(Session lobbyInfo, Action<int, int, byte[]> packetFn)
		{
			if (Snapshot != null)
				throw new InvalidOperationException("Direct saves restore their snapshot without replaying orders.");
			// Send the trait data first to guarantee that it is available when needed
			foreach (var kv in TraitData)
			{
				var data = new List<MiniYamlNode>() { new(kv.Key.ToStringInvariant(), kv.Value) }.WriteToString();
				packetFn(0, 0, Order.FromTargetString("SaveTraitData", data, true).Serialize());
			}

			// Replay has its own cursor, so a failed callback cannot redirect later appends.
			using var replay = new MemoryStream(ordersStream.GetBuffer(), 0, (int)ordersStream.Length, false);
			while (replay.Position < replay.Length)
			{
				var dataLength = replay.ReadInt32() - 8;
				var frame = replay.ReadInt32();
				var slot = replay.ReadInt32();
				var data = replay.ReadBytes(dataLength);

				// Remap bot orders to their controller client
				var clientIndex = clientsBySlotIndex[slot];
				var client = lobbyInfo.ClientWithIndex(clientIndex);
				if (client.Bot != null)
					clientIndex = client.BotControllerClientIndex;

				packetFn(frame, clientIndex, data);
			}

			// Send sync hash to validate restore
			packetFn(LastSyncFrame, 0, lastSyncPacket);
		}

		public void BeginTraitData()
		{
			pendingTraitData = new Dictionary<int, MiniYaml>();
		}

		public void AddTraitData(int traitIndex, MiniYaml data)
		{
			(pendingTraitData ?? TraitData)[traitIndex] = data;
		}

		public static GameSave CreateSnapshot(Session lobbyInfo, MapPreview map, GameSaveSnapshot snapshot)
		{
			if (snapshot == null)
				throw new ArgumentNullException(nameof(snapshot));
			snapshot.Validate();
			var save = new GameSave();
			save.StartGame(lobbyInfo, map);
			save.Snapshot = snapshot;
			save.LastOrdersFrame = snapshot.ServerFrame;
			save.LastSyncFrame = snapshot.NetFrame - 1;
			save.lastSyncPacket = OrderIO.SerializeSync((save.LastSyncFrame, snapshot.SyncHash, snapshot.DefeatState)).Skip(4).ToArray();
			return save;
		}

		public void Save(string path)
		{
			if (GlobalSettings == null || SlotClients == null || lastSyncPacket.Length != Order.SyncHashOrderLength)
				throw new InvalidOperationException("The game has not produced a complete save checkpoint yet.");

			// Commit only a fully written file. A failed write must not destroy an older save.
			var temporaryPath = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
			var traitData = pendingTraitData ?? TraitData;
			try
			{
				WriteSave(temporaryPath, traitData);
				File.Move(temporaryPath, path, true);
				TraitData = traitData;
				pendingTraitData = null;
			}
			finally
			{
				if (File.Exists(temporaryPath))
					File.Delete(temporaryPath);
			}
		}

		void WriteSave(string path, Dictionary<int, MiniYaml> traitData)
		{
			// File format:
			// - List of orders in network frame format
			// - Metadata start marker
			//   - Last frame number containing orders (int32)
			//   - Last frame number containing sync hash (int32)
			//   - Last sync packet (fixed-length byte array)
			//   - Lobby global settings (yaml)
			//   - Lobby slots (yaml)
			//   - Lobby slot-client data (yaml)
			// - Trait data start marker
			//   - Custom trait yaml
			// - File offset of metadata start marker
			// - File offset of custom trait data
			// - Metadata end marker
			using (var file = File.Create(path))
			{
				using var metadata = new MemoryStream();
				metadata.Write(MetadataMarker);
				metadata.Write(LastOrdersFrame);
				metadata.Write(LastSyncFrame);
				metadata.Write(lastSyncPacket, 0, Order.SyncHashOrderLength);
				WriteMetadataText(metadata, new List<MiniYamlNode> { GlobalSettings.Serialize() }.WriteToString());
				WriteMetadataText(metadata, Slots.Select(s => s.Value.Serialize()).ToList().WriteToString());
				WriteMetadataText(metadata, SlotClients.Select(s => s.Value.Serialize(s.Key)).ToList().WriteToString());
				if (Snapshot == null)
					ordersStream.WriteTo(file);
				else
					Snapshot.Write(file, SHA256.HashData(metadata.GetBuffer().AsSpan(0, (int)metadata.Length)));
				var metadataOffset = file.Position;
				metadata.WriteTo(file);

				var traitDataOffset = file.Length;
				file.Write(TraitDataMarker);

				var traitDataNodes = traitData
					.Select(kv => new MiniYamlNode(kv.Key.ToStringInvariant(), kv.Value))
					.ToList();
				var traitText = traitDataNodes.WriteToString();
				if (Encoding.UTF8.GetByteCount(traitText) > MaxTraitSectionBytes)
					throw new InvalidDataException("Save trait data exceeds the maximum section size");
				file.WriteLengthPrefixedString(Encoding.UTF8, traitText);

				file.Write(checked((int)metadataOffset));
				file.Write(checked((int)traitDataOffset));
				file.Write(EOFMarker);
				file.Flush(true);
			}
		}
	}
}

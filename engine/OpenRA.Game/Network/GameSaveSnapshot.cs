using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using OpenRA.Traits;
using OpenRA.Saves;

namespace OpenRA.Network
{
	// The simulation graph and its not-yet-applied commands form one checkpoint.
	// This envelope is independent of CLR type names and of the replay format.
	public sealed class GameSaveSnapshot
	{
		public const int Marker = -4;
		public const int FormatVersion = 2;
		public const int MaximumGraphBytes = 256 * 1024 * 1024;
		public const int MaximumEnvelopeBytes = MaximumGraphBytes + SavedWorldRules.MaximumBytes + 16 * 1024 * 1024;
		const int MaximumPacketBytes = 1024 * 1024;
		const int MaximumPackets = 1024;
		const int MaximumPlayers = 64;
		static readonly Encoding StrictUtf8 = new UTF8Encoding(false, true);

		public int WorldTick { get; }
		public int SyncHash { get; }
		public ulong DefeatState { get; }
		public int LocalFrame { get; }
		public int NetFrame { get; }
		public int SentFrame { get; }
		public int ServerFrame { get; }
		public int OrderLatency { get; }
		public int LocalClientId { get; }
		public int ViewCenterX { get; }
		public int ViewCenterY { get; }
		public float ViewZoom { get; }
		public IReadOnlyDictionary<string, int> ClientSlots { get; }
		public IReadOnlyList<byte[]> PendingPackets { get; }
		public byte[] UnsentOrders { get; }
		public byte[] Graph { get; }
		public SavedWorldRules Rules { get; }

		public GameSaveSnapshot(int worldTick, int syncHash, ulong defeatState,
			int localFrame, int netFrame, int sentFrame, int serverFrame, int orderLatency, int localClientId,
			int viewCenterX, int viewCenterY, float viewZoom, IReadOnlyDictionary<string, int> clientSlots,
			IEnumerable<byte[]> pendingPackets, byte[] unsentOrders, byte[] graph, SavedWorldRules rules = null)
			: this(worldTick, syncHash, defeatState, localFrame, netFrame, sentFrame, serverFrame, orderLatency,
				localClientId, viewCenterX, viewCenterY, viewZoom, clientSlots, pendingPackets, unsentOrders, graph, rules,
				ownsGraph: false) { }

		GameSaveSnapshot(int worldTick, int syncHash, ulong defeatState,
			int localFrame, int netFrame, int sentFrame, int serverFrame, int orderLatency, int localClientId,
			int viewCenterX, int viewCenterY, float viewZoom, IReadOnlyDictionary<string, int> clientSlots,
			IEnumerable<byte[]> pendingPackets, byte[] unsentOrders, byte[] graph, SavedWorldRules rules, bool ownsGraph)
		{
			WorldTick = worldTick;
			SyncHash = syncHash;
			DefeatState = defeatState;
			LocalFrame = localFrame;
			NetFrame = netFrame;
			SentFrame = sentFrame;
			ServerFrame = serverFrame;
			OrderLatency = orderLatency;
			LocalClientId = localClientId;
			ViewCenterX = viewCenterX;
			ViewCenterY = viewCenterY;
			ViewZoom = viewZoom;
			ClientSlots = clientSlots;
			UnsentOrders = unsentOrders;
			Graph = graph;
			Rules = rules;
			if (Graph == null || Graph.Length == 0 || Graph.Length > MaximumGraphBytes ||
				UnsentOrders == null || UnsentOrders.Length > MaximumPacketBytes)
				throw new InvalidDataException("Invalid direct-save state or unsent command size.");
			PendingPackets = MaterializePackets(pendingPackets, (long)Graph.Length + UnsentOrders.Length + (Rules?.ByteLength ?? 0));
			// Reject oversized inputs before duplicating their storage.
			Validate();
			ClientSlots = new Dictionary<string, int>(ClientSlots, StringComparer.Ordinal);
			PendingPackets = PendingPackets.Select(packet => packet.ToArray()).ToArray();
			UnsentOrders = UnsentOrders.ToArray();
			if (!ownsGraph)
				Graph = Graph.ToArray();
			Validate();
		}

		// Only the synchronous capture path can transfer the graph. Callers
		// supplying arbitrary arrays always use the copying public constructor.
		internal static GameSaveSnapshot FromCapture(IGameSaveSnapshotProvider provider,
			int worldTick, int syncHash, ulong defeatState,
			int localFrame, int netFrame, int sentFrame, int serverFrame, int orderLatency, int localClientId,
			int viewCenterX, int viewCenterY, float viewZoom, IReadOnlyDictionary<string, int> clientSlots,
			IEnumerable<byte[]> pendingPackets, byte[] unsentOrders, byte[] graph, SavedWorldRules rules) =>
			new GameSaveSnapshot(worldTick, syncHash, defeatState, localFrame, netFrame, sentFrame, serverFrame, orderLatency,
				localClientId, viewCenterX, viewCenterY, viewZoom, clientSlots, pendingPackets, unsentOrders, graph, rules,
				ownsGraph: provider is ITransfersSnapshotGraph && provider.GetType().IsSealed);

		static IReadOnlyList<byte[]> MaterializePackets(IEnumerable<byte[]> source, long bytes)
		{
			if (source == null)
				throw new InvalidDataException("Missing direct-save pending commands.");
			var packets = new List<byte[]>();
			foreach (var packet in source)
			{
				if (packets.Count == MaximumPackets || packet == null || packet.Length > MaximumPacketBytes)
					throw new InvalidDataException("Invalid direct-save pending command size or count.");
				bytes += packet.Length;
				if (bytes > MaximumEnvelopeBytes - 4096)
					throw new InvalidDataException("Direct-save command data exceeds the checkpoint limit.");
				packets.Add(packet);
			}
			return packets;
		}

		public void Validate()
		{
			if (WorldTick < 0 || LocalFrame < WorldTick || NetFrame < 1 || SentFrame < 0 ||
				SentFrame > NetFrame || OrderLatency < 0 || OrderLatency > MaximumPackets ||
				(long)SentFrame + OrderLatency != ServerFrame || ServerFrame < NetFrame - 1 || LocalClientId < 0 ||
				!float.IsFinite(ViewZoom) || ViewZoom <= 0 || ViewZoom > 64)
				throw new InvalidDataException("Invalid direct-save command frontier or viewport.");
			if (ClientSlots == null || ClientSlots.Count > MaximumPlayers ||
				ClientSlots.Any(pair => string.IsNullOrEmpty(pair.Key) || pair.Key.Length > 256 || pair.Value < 0) ||
				ClientSlots.Values.Distinct().Count() != ClientSlots.Count)
				throw new InvalidDataException("Invalid direct-save player mapping.");
			if (Graph == null || Graph.Length == 0 || Graph.Length > MaximumGraphBytes ||
				PendingPackets == null || PendingPackets.Count > MaximumPackets ||
				PendingPackets.Count != (long)ServerFrame - NetFrame + 1)
				throw new InvalidDataException("Invalid direct-save state or pending-command count.");

			var bytes = (long)Graph.Length + (Rules?.ByteLength ?? 0);
			for (var i = 0; i < PendingPackets.Count; i++)
			{
				ValidatePacket(PendingPackets[i], checked(NetFrame + i));
				bytes += PendingPackets[i].Length;
			}
			ValidatePacket(UnsentOrders, 0);
			bytes += UnsentOrders.Length;
			if (bytes > MaximumEnvelopeBytes - 4096)
				throw new InvalidDataException("Direct-save command data exceeds the checkpoint limit.");
		}

		static void ValidatePacket(byte[] packet, int expectedFrame)
		{
			if (packet == null || packet.Length < 4 || packet.Length > MaximumPacketBytes ||
				BitConverter.ToInt32(packet, 0) != expectedFrame)
				throw new InvalidDataException("Invalid direct-save pending command packet.");

			// The runtime deserializer ignores malformed orders and resolves actor IDs.
			// Validate the wire structure without allocating actor or terrain arrays.
			using var stream = new MemoryStream(packet, 4, packet.Length - 4, false);
			using var reader = new BinaryReader(stream, StrictUtf8);
			try
			{
				while (stream.Position < stream.Length)
				{
					var type = (OrderType)reader.ReadByte();
					if (type != OrderType.Fields && type != OrderType.Handshake)
						throw new InvalidDataException("Invalid direct-save order type.");
					ReadOrderString(reader);
					if (type == OrderType.Handshake)
					{
						ReadOrderString(reader);
						continue;
					}

					var fields = (OrderFields)reader.ReadInt16();
					const OrderFields supported = OrderFields.Target | OrderFields.ExtraActors | OrderFields.TargetString |
						OrderFields.Queued | OrderFields.ExtraLocation | OrderFields.ExtraData | OrderFields.TargetIsCell |
						OrderFields.Subject | OrderFields.Grouped;
					if ((fields & ~supported) != 0 ||
						(fields.HasField(OrderFields.TargetIsCell) && !fields.HasField(OrderFields.Target)))
						throw new InvalidDataException("Invalid direct-save order fields.");
					if (fields.HasField(OrderFields.Subject))
						SkipOrderBytes(reader, 4);
					if (fields.HasField(OrderFields.Target))
					{
						var target = (TargetType)reader.ReadByte();
						if (fields.HasField(OrderFields.TargetIsCell) && target != TargetType.Terrain)
							throw new InvalidDataException("Invalid direct-save cell target.");
						switch (target)
						{
							case TargetType.Actor:
							case TargetType.FrozenActor:
								SkipOrderBytes(reader, 8);
								break;
							case TargetType.Terrain:
								if (fields.HasField(OrderFields.TargetIsCell))
									SkipOrderBytes(reader, 5);
								else
								{
									SkipOrderBytes(reader, 12);
									var count = reader.ReadInt16();
									if (count < -1)
										throw new InvalidDataException("Invalid direct-save terrain target count.");
									if (count >= 0)
										SkipOrderBytes(reader, (long)count * 12);
								}
								break;
							default:
								throw new InvalidDataException("Invalid direct-save order target.");
						}
					}
					if (fields.HasField(OrderFields.TargetString))
						ReadOrderString(reader);
					if (fields.HasField(OrderFields.ExtraActors))
						SkipOrderBytes(reader, (long)reader.ReadInt32() * 4);
					if (fields.HasField(OrderFields.ExtraLocation))
						SkipOrderBytes(reader, 4);
					if (fields.HasField(OrderFields.ExtraData))
						SkipOrderBytes(reader, 4);
					if (fields.HasField(OrderFields.Grouped))
						SkipOrderBytes(reader, (long)reader.ReadInt32() * 4);
				}
			}
			catch (Exception exception) when (exception is EndOfStreamException or FormatException or DecoderFallbackException)
			{
				throw new InvalidDataException("Malformed direct-save order payload.", exception);
			}
		}

		static void SkipOrderBytes(BinaryReader reader, long count)
		{
			if (count < 0 || count > reader.BaseStream.Length - reader.BaseStream.Position)
				throw new InvalidDataException("Invalid direct-save order field length.");
			reader.BaseStream.Position += count;
		}

		static void ReadOrderString(BinaryReader reader)
		{
			var count = reader.Read7BitEncodedInt();
			if (count < 0 || count > reader.BaseStream.Length - reader.BaseStream.Position)
				throw new InvalidDataException("Invalid direct-save order string length.");
			StrictUtf8.GetCharCount(reader.ReadBytes(count));
		}

		const int HeaderSize = 3 * sizeof(int) + 32;

		public void Write(Stream destination, byte[] contextDigest) => WriteEnvelope(destination, contextDigest, false);

		// Only GameSave's disposable, empty file may receive a partial envelope.
		// Replay and general callers can write at arbitrary offsets or to a pipe.
		internal void Write(FileStream file, byte[] contextDigest)
		{
			if (!file.CanWrite || !file.CanSeek || file.Position != 0 || file.Length != 0)
				throw new ArgumentException("Expected an empty temporary save file.", nameof(file));
			WriteEnvelope(file, contextDigest, true);
		}

		void WriteEnvelope(Stream destination, byte[] contextDigest, bool temporary)
		{
			Validate();
			if (contextDigest == null || contextDigest.Length != 32)
				throw new ArgumentException("A direct save requires a metadata digest.", nameof(contextDigest));
			using var buffer = temporary ? null : new MemoryStream();
			if (temporary)
				destination.Position = HeaderSize;
			using var compressed = new SectionWriter(buffer ?? destination, MaximumEnvelopeBytes);
			using var digest = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
			long rawLength;
			using (var compressor = new DeflateStream(compressed, CompressionLevel.Fastest, true))
			using (var raw = new HashingSaveStream(compressor, digest, Graph.Length))
			using (var writer = new BinaryWriter(raw, Encoding.UTF8, true))
			{
				writer.Write(FormatVersion);
				writer.Write(contextDigest);
				writer.Write(WorldTick);
				writer.Write(SyncHash);
				writer.Write(DefeatState);
				writer.Write(LocalFrame);
				writer.Write(NetFrame);
				writer.Write(SentFrame);
				writer.Write(ServerFrame);
				writer.Write(OrderLatency);
				writer.Write(LocalClientId);
				writer.Write(ViewCenterX);
				writer.Write(ViewCenterY);
				writer.Write(ViewZoom);
				writer.Write(ClientSlots.Count);
				foreach (var pair in ClientSlots.OrderBy(pair => pair.Key, StringComparer.Ordinal))
				{
					WriteBytes(writer, Encoding.UTF8.GetBytes(pair.Key));
					writer.Write(pair.Value);
				}
				writer.Write(PendingPackets.Count);
				foreach (var packet in PendingPackets)
					WriteBytes(writer, packet);
				WriteBytes(writer, UnsentOrders);
				WriteBytes(writer, Graph);
				WriteBytes(writer, Rules?.ToBytes() ?? Array.Empty<byte>());
				writer.Flush();
				rawLength = raw.Length;
			}

			// DeflateStream has now emitted its final block. The metadata follows
			// immediately after it, regardless of how the header was written.
			if (temporary)
				destination.Position = 0;
			destination.Write(Marker);
			destination.Write(checked((int)rawLength));
			destination.Write(checked((int)compressed.Length));
			destination.Write(digest.GetHashAndReset());
			if (temporary)
				destination.Position = HeaderSize + compressed.Length;
			else
				buffer.WriteTo(destination);
			OpenRA.Saves.GameSaveProgress.Report(98);
		}

		// Fail before extending either the temporary file or a caller's staging buffer.
		sealed class SectionWriter : Stream
		{
			readonly Stream destination;
			readonly int limit;
			int written;

			public SectionWriter(Stream destination, int limit)
			{
				this.destination = destination;
				this.limit = limit;
			}

			public override bool CanRead => false;
			public override bool CanSeek => false;
			public override bool CanWrite => true;
			public override long Length => written;
			public override long Position { get => written; set => throw new NotSupportedException(); }
			public override void Flush() => destination.Flush();
			public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
			public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
			public override void SetLength(long value) => throw new NotSupportedException();
			public override void Write(byte[] buffer, int offset, int count) => Write(buffer.AsSpan(offset, count));
			public override void Write(ReadOnlySpan<byte> buffer)
			{
				if (buffer.Length > limit - written)
					throw new InvalidDataException("Compressed direct save exceeds its size limit.");
				destination.Write(buffer);
				written += buffer.Length;
			}
		}

		// Keep the released envelope unchanged while hashing/compressing incrementally.
		// A raw MemoryStream used to allocate up to three graph-sized buffers as it grew.
		sealed class HashingSaveStream : Stream
		{
			readonly Stream destination;
			readonly IncrementalHash digest;
			readonly long progressBytes;
			long length;
			public HashingSaveStream(Stream destination, IncrementalHash digest, int graphBytes)
			{ this.destination = destination; this.digest = digest; progressBytes = Math.Max(1, graphBytes); }
			public override bool CanRead => false;
			public override bool CanSeek => false;
			public override bool CanWrite => true;
			public override long Length => length;
			public override long Position { get => length; set => throw new NotSupportedException(); }
			public override void Flush() => destination.Flush();
			public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
			public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
			public override void SetLength(long value) => throw new NotSupportedException();
			public override void Write(byte[] buffer, int offset, int count) => Write(buffer.AsSpan(offset, count));
			public override void Write(ReadOnlySpan<byte> buffer)
			{
				if (buffer.Length > MaximumEnvelopeBytes - length)
					throw new InvalidDataException("Direct-save envelope exceeds its size limit.");
				while (!buffer.IsEmpty)
				{
					var chunk = buffer.Slice(0, Math.Min(buffer.Length, 1024 * 1024));
					destination.Write(chunk);
					digest.AppendData(chunk);
					length += chunk.Length;
					buffer = buffer.Slice(chunk.Length);
					GameSaveProgress.Report(80 + (int)Math.Min(15, 15L * length / progressBytes));
				}
			}
		}

		// Bound both sides of DeflateStream. Never read into the following metadata
		// section or take ownership of the caller's stream.
		sealed class SectionReader : Stream
		{
			readonly Stream source;
			readonly IncrementalHash digest;
			long position;

			public SectionReader(Stream source, int length, IncrementalHash digest = null)
			{
				this.source = source;
				this.digest = digest;
				Length = length;
			}

			public override bool CanRead => true;
			public override bool CanSeek => false;
			public override bool CanWrite => false;
			public override long Length { get; }
			public override long Position { get => position; set => throw new NotSupportedException(); }
			public override void Flush() { }
			public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
			public override void SetLength(long value) => throw new NotSupportedException();
			public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
			public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));
			public override int Read(Span<byte> buffer)
			{
				var count = (int)Math.Min(buffer.Length, Length - position);
				if (count == 0)
					return 0;
				var read = source.Read(buffer[..count]);
				if (read == 0)
					throw new EndOfStreamException();
				digest?.AppendData(buffer[..read]);
				position += read;
				return read;
			}
		}

		public static GameSaveSnapshot Read(Stream source, long sectionEnd, byte[] contextDigest)
		{
			try
			{
				if (sectionEnd < source.Position || sectionEnd > source.Length ||
					sectionEnd - source.Position < HeaderSize || source.ReadInt32() != Marker)
					throw new InvalidDataException("Invalid direct-save header.");
				var rawLength = source.ReadInt32();
				var compressedLength = source.ReadInt32();
				if (rawLength <= 0 || rawLength > MaximumEnvelopeBytes || compressedLength <= 0 ||
					compressedLength > MaximumEnvelopeBytes || compressedLength != sectionEnd - source.Position - 32)
					throw new InvalidDataException("Invalid direct-save section size.");
				var digest = source.ReadBytes(32);
				using var compressed = new SectionReader(source, compressedLength);
				using var decompressor = new DeflateStream(compressed, CompressionMode.Decompress);
				using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
				using var raw = new SectionReader(decompressor, rawLength, hash);
				using var reader = new BinaryReader(raw, Encoding.UTF8);
				var version = reader.ReadInt32();
				if ((version != 1 && version != FormatVersion) || contextDigest == null || contextDigest.Length != 32 ||
					!CryptographicOperations.FixedTimeEquals(raw.ReadBytes(32), contextDigest))
					throw new InvalidDataException("Unsupported direct-save format or mismatched metadata.");
				var worldTick = reader.ReadInt32();
				var syncHash = reader.ReadInt32();
				var defeatState = reader.ReadUInt64();
				var localFrame = reader.ReadInt32();
				var netFrame = reader.ReadInt32();
				var sentFrame = reader.ReadInt32();
				var serverFrame = reader.ReadInt32();
				var latency = reader.ReadInt32();
				var clientId = reader.ReadInt32();
				var centerX = reader.ReadInt32();
				var centerY = reader.ReadInt32();
				var zoom = reader.ReadSingle();
				var slots = new Dictionary<string, int>(StringComparer.Ordinal);
				var slotCount = ReadCount(reader, MaximumPlayers);
				for (var i = 0; i < slotCount; i++)
					if (!slots.TryAdd(StrictUtf8.GetString(ReadBytes(reader, 1024)), reader.ReadInt32()))
						throw new InvalidDataException("Repeated direct-save player slot.");
				var packets = new byte[ReadCount(reader, MaximumPackets)][];
				for (var i = 0; i < packets.Length; i++)
					packets[i] = ReadBytes(reader, MaximumPacketBytes);
				var unsent = ReadBytes(reader, MaximumPacketBytes);
				var graph = ReadBytes(reader, MaximumGraphBytes);
				var ruleBytes = version >= 2 ? ReadBytes(reader, SavedWorldRules.MaximumBytes) : Array.Empty<byte>();
				if (raw.Position != raw.Length)
					throw new InvalidDataException("Unexpected data after the direct-save graph.");
				if (decompressor.ReadByte() != -1 || !CryptographicOperations.FixedTimeEquals(hash.GetHashAndReset(), digest))
					throw new InvalidDataException("The direct-save integrity check failed.");

				// A decoder may finish before consuming all of its input buffer.
				// Preserve the section boundary even on streams that return short reads.
				if (compressed.Position < compressed.Length)
					compressed.CopyTo(Stream.Null);

				// No rule interpretation or snapshot publication until the digest matches.
				var rules = ruleBytes.Length == 0 ? null : SavedWorldRules.FromBytes(ruleBytes);
				return new GameSaveSnapshot(worldTick, syncHash, defeatState, localFrame, netFrame, sentFrame,
					serverFrame, latency, clientId, centerX, centerY, zoom, slots, packets, unsent, graph, rules, ownsGraph: true);
			}
			catch (Exception exception) when (exception is EndOfStreamException or DecoderFallbackException)
			{
				throw new InvalidDataException("The direct save is truncated or contains invalid text.", exception);
			}
		}

		static int ReadCount(BinaryReader reader, int maximum)
		{
			var count = reader.ReadInt32();
			if (count < 0 || count > maximum)
				throw new InvalidDataException("Direct-save section exceeds its count limit.");
			return count;
		}

		static byte[] ReadBytes(BinaryReader reader, int maximum)
		{
			var count = ReadCount(reader, maximum);
			if (count > reader.BaseStream.Length - reader.BaseStream.Position)
				throw new InvalidDataException("Truncated direct-save section.");
			return reader.BaseStream.ReadBytes(count);
		}

		static void WriteBytes(BinaryWriter writer, byte[] bytes)
		{
			writer.Write(bytes.Length);
			writer.Write(bytes);
		}
	}
}

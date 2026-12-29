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
using System.Buffers.Binary;
using System.Collections.Generic;

namespace OpenRA.Server
{
	public enum LiveReplayReadResult { Record, Waiting, Completed, Unavailable, TooSlow, InvalidCursor }

	// Independent of lockstep: bounded retention, no I/O, background workers or participant state.
	// The owner starts a new history with the initial SyncInfo/StartGame pair. Overflow is terminal:
	// retaining only a tail would make deterministic replay impossible.
	public sealed class LiveReplayHistory
	{
		public const int MaximumBytes = 128 * 1024 * 1024;
		public const int DefaultRecords = 262144;
		public const int MaximumRecords = 2097152;
		public const int MaximumPacketBytes = 32768;
		readonly object gate = new();
		readonly List<Record> records = new();
		readonly int byteLimit;
		readonly int recordLimit;
		long storedBytes;
		bool available = true;
		bool completed;

		readonly struct Record
		{
			public readonly int From;
			public readonly byte[] Packet;
			public readonly long Offset;
			public Record(int from, byte[] packet, long offset) { From = from; Packet = packet; Offset = offset; }
		}

		public string Epoch { get; } = Guid.NewGuid().ToString("N");
		public bool Available { get { lock (gate) return available; } }
		public long StoredBytes { get { lock (gate) return storedBytes; } }
		public int ByteCapacity => byteLimit;
		public int RecordCapacity => recordLimit;
		// Full-match reconnect uses at most 128 MiB of packet data and 2,097,152 records.
		// Allow roughly 300 MiB per room including record/array metadata; overflow disables replay.
		// Legacy observation retains its smaller default limits.
		public static LiveReplayHistory CreateForReconnection() => new(MaximumBytes, MaximumRecords);
		public int Count { get { lock (gate) return records.Count; } }

		public LiveReplayHistory(int byteLimit = 32 * 1024 * 1024, int recordLimit = DefaultRecords)
		{
			ValidateLimit(byteLimit, MaximumBytes, nameof(byteLimit));
			ValidateLimit(recordLimit, MaximumRecords, nameof(recordLimit));
			this.byteLimit = byteLimit;
			this.recordLimit = recordLimit;
		}

		static void ValidateLimit(int value, int maximum, string name)
		{
			if (value <= 0 || value > maximum)
				throw new ArgumentOutOfRangeException(name);
		}

		public bool Append(int frame, byte[] data, int from)
		{
			if (data == null)
				throw new ArgumentNullException(nameof(data));
			lock (gate)
			{
				if (!available || completed)
					return false;
				// Include replay client ID and length prefixes in the retained byte budget.
				var length = (long)data.Length + 12;
				if (data.Length > MaximumPacketBytes - 4 || length > byteLimit - storedBytes || records.Count == recordLimit)
				{
					available = false;
					records.Clear();
					storedBytes = 0;
					return false;
				}

				var packet = new byte[data.Length + 4];
				BinaryPrimitives.WriteInt32LittleEndian(packet, frame);
				Buffer.BlockCopy(data, 0, packet, 4, data.Length);
				records.Add(new Record(from, packet, storedBytes));
				storedBytes += length;
				return true;
			}
		}

		public void Complete() { lock (gate) completed = true; }

		// Stateless polling accepts a record index; the caller advances it only after delivering a record.
		// Full-history catch-up uses MaximumBytes. A live reader can impose a smaller backlog budget.
		public LiveReplayReadResult Read(int cursor, out int from, out byte[] packet, int backlogLimit = MaximumBytes)
		{
			ValidateLimit(backlogLimit, MaximumBytes, nameof(backlogLimit));
			from = 0;
			packet = null;
			lock (gate)
			{
				if (!available)
					return LiveReplayReadResult.Unavailable;
				if (cursor < 0 || cursor > records.Count)
					return LiveReplayReadResult.InvalidCursor;
				if (cursor == records.Count)
					return completed ? LiveReplayReadResult.Completed : LiveReplayReadResult.Waiting;
				var record = records[cursor];
				if (storedBytes - record.Offset > backlogLimit)
					return LiveReplayReadResult.TooSlow;
				from = record.From;
				packet = (byte[])record.Packet.Clone();
				return LiveReplayReadResult.Record;
			}
		}

		public Reader CreateReader(int backlogLimit = MaximumBytes)
		{
			ValidateLimit(backlogLimit, MaximumBytes, nameof(backlogLimit));
			return new Reader(this, backlogLimit);
		}

		public sealed class Reader
		{
			readonly LiveReplayHistory history;
			readonly int backlogLimit;
			int cursor;
			bool tooSlow;
			internal Reader(LiveReplayHistory history, int backlogLimit) { this.history = history; this.backlogLimit = backlogLimit; }
			public LiveReplayReadResult TryRead(out int from, out byte[] packet)
			{
				from = 0;
				packet = null;
				if (tooSlow)
					return LiveReplayReadResult.TooSlow;
				var result = history.Read(cursor, out from, out packet, backlogLimit);
				if (result == LiveReplayReadResult.Record)
					cursor++;
				tooSlow = result == LiveReplayReadResult.TooSlow;
				return result;
			}
		}
	}
}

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
using System.Text.Json;
using OpenRA.Network;

namespace OpenRA.Server
{
	public sealed partial class Server
	{
		readonly LiveReplayHistory liveReplayHistory = new();
		volatile bool liveObservationStarted;
		byte[] observationMapBytes;
		string observationMapHash;

		// Private local control socket only. Public access is authenticated/rate limited
		// by the control plane; observers never become Connections or order-buffer participants.
		object HandleObservationControl(string operation, JsonElement arguments)
		{
			var epoch = liveReplayHistory.Epoch;
			var core = ModData.Manifest.Metadata.CompatibilityOrVersion;
			string map;
			bool allowSpectators;
			lock (LobbyInfo)
			{
				map = LobbyInfo.GlobalSettings.Map;
				allowSpectators = rankedServer == null && LobbyInfo.GlobalSettings.AllowSpectators;
			}

			if (arguments.TryGetProperty("public", out var publicAccess) && publicAccess.ValueKind == JsonValueKind.True && !allowSpectators)
				throw new DedicatedServerControlException("observation_disabled");

			if (operation == "observation-status")
				return new { epoch, core, map, started = liveObservationStarted, allowSpectators,
					available = liveReplayHistory.Available };

			if (operation == "observation-map")
			{
				if (!liveObservationStarted || !arguments.TryGetProperty("epoch", out var mapEpoch) ||
					mapEpoch.ValueKind != JsonValueKind.String || mapEpoch.GetString() != epoch ||
					!arguments.TryGetProperty("offset", out var mapOffset) || !mapOffset.TryGetInt32(out var offset) || offset < 0)
					throw new DedicatedServerControlException("invalid_observation_map_request");
				if (observationMapBytes == null)
				{
					observationMapBytes = RoomMapArchive.Export(ModData.MapCache[map].Package, ModData);
					observationMapHash = RoomMapArchive.Hash(observationMapBytes);
				}

				if (offset >= observationMapBytes.Length || offset % RoomMapArchive.ChunkBytes != 0)
					throw new DedicatedServerControlException("invalid_observation_map_offset");
				var count = Math.Min(RoomMapArchive.ChunkBytes, observationMapBytes.Length - offset);
				return new { epoch, map, sha256 = observationMapHash, total = observationMapBytes.Length, offset,
					data = Convert.ToBase64String(observationMapBytes, offset, count) };
			}

			if (!arguments.TryGetProperty("epoch", out var requestedEpoch) || requestedEpoch.ValueKind != JsonValueKind.String ||
				requestedEpoch.GetString() != epoch || !arguments.TryGetProperty("cursor", out var requestedCursor) ||
				!requestedCursor.TryGetInt32(out var cursor) || cursor < 0)
				throw new DedicatedServerControlException("invalid_observation_cursor");

			var nextCursor = cursor;
			var bytes = 0;
			var completed = false;
			var records = new List<object>();
			while (records.Count < 128)
			{
				var result = liveReplayHistory.Read(nextCursor, out var clientId, out var packet);
				if (result == LiveReplayReadResult.Waiting || result == LiveReplayReadResult.Completed)
				{
					completed = result == LiveReplayReadResult.Completed;
					break;
				}

				if (result != LiveReplayReadResult.Record)
					throw new DedicatedServerControlException("observation_history_unavailable");
				if (records.Count != 0 && bytes + packet.Length > 24 * 1024)
					break;
				records.Add(new { clientId, packet = Convert.ToBase64String(packet) });
				bytes += packet.Length;
				nextCursor++;
			}

			return new { epoch, core, map, started = liveObservationStarted, allowSpectators,
				available = liveReplayHistory.Available, cursor, nextCursor, completed, records };
		}
	}
}

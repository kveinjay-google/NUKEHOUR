using System;
using System.Collections.Generic;
using System.Linq;
using OpenRA.Network;

namespace OpenRA.Server
{
	public interface INotifyRoomRuntimeChanged
	{
		void RoomRuntimeChanged(Server server);
	}

	public sealed partial class Server
	{
		int roomRuntimeThreadId;

		void RequireRoomRuntimeThread()
		{
			if (Environment.CurrentManagedThreadId != roomRuntimeThreadId)
				throw new InvalidOperationException("Room runtime changes must run on the server event thread");
		}

		public sealed class RoomRuntimeSnapshot
		{
			internal ModData Data;
			public ModData PreviousModData => Data;
			internal MapStatusCache Cache;
			internal MapPreview Map;
			internal HashSet<string> Pool;
			internal Session Session;
			internal string SettingsMap;
			internal Server Owner;
		}

		/// <summary>Call from the server event loop. The caller publishes lobby synchronization only after commit.</summary>
		public RoomRuntimeSnapshot ApplyRoomRuntime(ModData candidate, string mapUid)
		{
			RequireRoomRuntimeThread();
			if (candidate == null) throw new ArgumentNullException(nameof(candidate));
			lock (LobbyInfo)
			{
				if (internalState != ServerState.WaitingPlayers || IsRanked)
					throw new InvalidOperationException("Runtime changes require an unranked waiting room");
				if (!ModData.Manifest.ServerTraits.SequenceEqual(candidate.Manifest.ServerTraits))
					throw new InvalidOperationException("Runtime must preserve host server services");
				var selected = candidate.MapCache[mapUid];
				if (selected.Status != MapStatus.Available) throw new InvalidOperationException("Selected map is unavailable");
				_ = selected.LoadRuleset();
				var snapshot = new RoomRuntimeSnapshot { Owner = this, Data = ModData, Cache = MapStatusCache,
					Map = Map, Pool = MapPool, SettingsMap = Settings.Map,
					Session = Session.Deserialize(LobbyInfo.Serialize(), "room-runtime-rollback") };
				try
				{
					ModData = candidate;
					playerDatabase = candidate.Manifest.Get<PlayerDatabase>();
					MapStatusCache = new MapStatusCache(candidate, (uid, status) =>
					{
						lock (LobbyInfo)
							if (ReferenceEquals(ModData, candidate)) MapStatusChanged(uid, status);
					}, Type == ServerType.Dedicated && Settings.EnableLintChecks);
					Map = selected;
					Settings.Map = LobbyInfo.GlobalSettings.Map = mapUid;
					foreach (var trait in serverTraits.WithInterface<INotifyRoomRuntimeChanged>()) trait.RoomRuntimeChanged(this);
					return snapshot;
				}
				catch { RestoreRoomRuntime(snapshot); throw; }
			}
		}

		public void RestoreRoomRuntime(RoomRuntimeSnapshot snapshot)
		{
			RequireRoomRuntimeThread();
			if (snapshot == null || !ReferenceEquals(snapshot.Owner, this)) throw new ArgumentException("Snapshot belongs to another room");
			lock (LobbyInfo)
			{
				ModData = snapshot.Data; MapStatusCache = snapshot.Cache; Map = snapshot.Map; MapPool = snapshot.Pool;
				playerDatabase = ModData.Manifest.Get<PlayerDatabase>(); Settings.Map = snapshot.SettingsMap;
				// Preserve current membership and host election: a rollback cannot resurrect departed peers.
				var liveHumans = LobbyInfo.Clients.Where(c => !c.IsBot).ToArray();
				var liveIds = liveHumans.Select(c => c.Index).ToHashSet();
				var restored = new List<Session.Client>();
				foreach (var live in liveHumans)
				{
					var saved = snapshot.Session.Clients.FirstOrDefault(c => !c.IsBot && c.Index == live.Index);
					if (saved == null) { live.Slot = null; live.State = Session.ClientState.Invalid; restored.Add(live); }
					else { saved.IsAdmin = live.IsAdmin; saved.Name = live.Name; restored.Add(saved); }
				}
				restored.AddRange(snapshot.Session.Clients.Where(c => c.IsBot && liveIds.Contains(c.BotControllerClientIndex)));
				LobbyInfo.Clients = restored; LobbyInfo.Slots = snapshot.Session.Slots;
				LobbyInfo.GlobalSettings = snapshot.Session.GlobalSettings; LobbyInfo.DisabledSpawnPoints = snapshot.Session.DisabledSpawnPoints;
			}
		}
	}
}

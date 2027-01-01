using System.Collections.Generic;
using System.IO;
using System.Linq;
using OpenRA.Traits;

namespace OpenRA.Network
{
	public static class LocalSavePreflight
	{
		// Run after resolving the map (including any archived rules), before leaving
		// the current game. Never repair or rewrite the saved lobby in place.
		public static void Validate(GameSave prepared, MapPreview preparedMap, GameSpeeds speeds)
		{
			var settings = prepared?.GlobalSettings;
			if (settings == null || preparedMap?.Players == null || settings.Map != preparedMap.Uid ||
				prepared.SlotClients == null || settings.NetFrameInterval <= 0 || settings.ReconnectionEnabled)
				throw new InvalidDataException("Invalid single-player save or map.");

			// The server indexes the current speed table only for saves without archived rules.
			if (prepared.Snapshot?.Rules == null)
			{
				var name = settings.OptionOrDefault("gamespeed", speeds.DefaultSpeed);
				if (string.IsNullOrEmpty(name) || !speeds.Speeds.ContainsKey(name))
					throw new InvalidDataException("The saved game speed is unavailable.");
			}

			foreach (var slot in prepared.Slots.Values)
				if (!preparedMap.Players.Players.ContainsKey(slot.PlayerReference))
					throw new InvalidDataException("The saved player slot no longer exists on this map.");

			var lobby = new Session { GlobalSettings = settings, Slots = prepared.Slots };
			foreach (var saved in prepared.SlotClients.Values)
			{
				var client = new Session.Client { Index = lobby.Clients.Count + 1, State = Session.ClientState.Ready };
				saved.ApplyTo(client);
				lobby.Clients.Add(client);
			}

			// A local observer is not in SlotClients. An all-bot game is valid.
			if (lobby.NonBotPlayers.Count() > 1)
				throw new InvalidDataException("The save requires more than one local player.");

			// DisabledSpawnPoints are not persisted. As in LobbyUtils, zero markers
			// means a scripted map can provide its own starting locations.
			var spawns = preparedMap.SpawnPoints.Length;
			var availability = LobbyStartAvailability.Evaluate(new LobbyStartInputs
			{
				LobbyInfo = lobby,
				Mode = LobbyStartMode.Automatic,
				RequesterIsAdmin = true,
				RequireCurrentMapReadiness = false,
				InsufficientEnabledSpawnPoints = spawns > 0 && spawns < lobby.Clients.Count
			});
			if (!availability.CanStart)
				throw new InvalidDataException($"The saved lobby cannot start: {availability.Reason}.");

			var world = preparedMap.WorldActorInfo ?? throw new InvalidDataException("Missing saved world rules.");
			var factions = world.TraitInfos<FactionInfo>().Select(f => f.InternalName).ToHashSet();
			var assignSpawns = world.TraitInfos<IAssignSpawnPointsInfo>().Any();
			var occupied = new HashSet<int>();
			foreach (var client in lobby.Clients)
			{
				// CreateMapPlayers resolves the display faction with First, even for locked slots.
				if (!factions.Contains(client.Faction))
					throw new InvalidDataException("The saved player faction is unavailable.");
				if (assignSpawns && client.SpawnPoint != 0 &&
					(client.SpawnPoint < 1 || client.SpawnPoint > spawns || !occupied.Add(client.SpawnPoint)))
					throw new InvalidDataException("Invalid or duplicate saved spawn point.");
			}

			if (prepared.Snapshot is { } snapshot)
			{
				var interval = settings.NetFrameInterval;
				if (snapshot.NetFrame != 1 + ((long)snapshot.LocalFrame + interval - 1) / interval ||
					snapshot.ClientSlots.Count != prepared.SlotClients.Count ||
					snapshot.ClientSlots.Any(p => !prepared.SlotClients.TryGetValue(p.Key, out var client) ||
						(p.Value == snapshot.LocalClientId && client.Bot != null)))
					throw new InvalidDataException("The save does not match its command clock or player slots.");
			}
		}
	}
}

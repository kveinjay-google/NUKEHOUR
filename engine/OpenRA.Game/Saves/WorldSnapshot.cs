using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using OpenRA.FileFormats;
using OpenRA.Saves;
using OpenRA.Traits;

namespace OpenRA
{
	public sealed partial class World
	{
		public GameSaveSnapshotState CaptureSnapshotState()
		{
			if (Disposing || IsLoadingGameSave || frameEndActions.Count != 0)
				throw new InvalidOperationException("A snapshot requires a completed simulation tick.");

			return new GameSaveSnapshotState
			{
				MapUid = Map.Uid,
				Timestep = Timestep,
				WorldTick = WorldTick,
				SyncHash = SyncHash(),
				NextActorId = nextAID,
				Paused = Paused,
				PredictedPaused = PredictedPaused,
				IsGameOver = IsGameOver,
				ReplayTimestep = ReplayTimestep,
				Actors = actors,
				ActorTraits = TraitDict.ActorsWithTrait<object>().GroupBy(pair => pair.Actor)
					.Select(group => new GameSaveSnapshotActor { Actor = group.Key, Traits = group.Select(pair => pair.Trait).ToArray() }).ToArray(),
				Effects = effects,
				UnpartitionedEffects = unpartitionedEffects,
				SyncedEffects = syncedEffects,
				Players = Players,
				WorldActor = WorldActor,
				LocalPlayer = LocalPlayer,
				RenderPlayer = renderPlayer,
				SharedRandom = SharedRandom,
				LocalRandom = LocalRandom,
				AllPlayersMask = AllPlayersMask,
				GameInformation = gameInfo,
				Selection = Selection,
				ControlGroups = ControlGroups,
				ActorAdded = ActorAdded,
				ActorRemoved = ActorRemoved,
				Map = Map.CaptureSnapshotState()
			};
		}

		// This is called on a private, freshly constructed host before its renderer
		// or widgets exist. No Created/WorldLoaded callback runs on saved actors.
		public void RestoreSnapshotState(GameSaveSnapshotState state)
		{
			if (state == null)
				throw new ArgumentNullException(nameof(state));
			if (Disposing || WorldTick != 0 || state.MapUid != Map.Uid || state.Timestep != Timestep || state.WorldTick < 0)
				throw new InvalidDataException("The snapshot does not match a fresh world host.");
			if (state.ActorTraits == null || state.Actors == null || state.Players == null || state.WorldActor == null ||
				state.Effects == null || state.UnpartitionedEffects == null || state.SyncedEffects == null ||
				state.SharedRandom == null || state.LocalRandom == null || state.GameInformation == null ||
				state.Selection == null || state.ControlGroups == null)
				throw new InvalidDataException("The snapshot is missing a required world root.");

			var restoredTraits = new TraitDictionary();
			var restoredActors = new Dictionary<uint, Actor>();
			var traitInstances = new HashSet<object>(ReferenceEqualityComparer.Instance);
			foreach (var entry in state.ActorTraits)
			{
				var actor = entry?.Actor;
				if (actor == null || actor.Disposed || actor.World != this || actor.Info == null || entry.Traits == null ||
					!restoredActors.TryAdd(actor.ActorID, actor) || actor.ActorID >= state.NextActorId)
					throw new InvalidDataException("Invalid actor identity in the snapshot.");
				var actorTraits = new HashSet<object>(ReferenceEqualityComparer.Instance);
				foreach (var trait in entry.Traits)
				{
					// Stateless traits such as EditorOnlyTooltipInfo return their rule definition
					// from Create and legitimately share it across actors of the same type.
					var sharedDefinition = trait is TraitInfo definition &&
						actor.Info.TraitInfos<TraitInfo>().Any(info => ReferenceEquals(info, definition));
					if (trait == null || trait is TraitInfo && !sharedDefinition ||
						!actorTraits.Add(trait) || !traitInstances.Add(trait) && !sharedDefinition)
						throw new InvalidDataException("Invalid trait identity in the snapshot.");
					restoredTraits.AddTrait(actor, trait);
				}
			}

			if (!restoredActors.Values.Contains(state.WorldActor) ||
				state.Players.Any(player => player == null || player.World != this || !restoredActors.Values.Contains(player.PlayerActor)) ||
				(state.LocalPlayer != null && !state.Players.Contains(state.LocalPlayer)) ||
				(state.RenderPlayer != null && !state.Players.Contains(state.RenderPlayer)))
				throw new InvalidDataException("Invalid player ownership in the snapshot.");
			foreach (var actor in restoredActors.Values)
				if (actor.IsInWorld != (state.Actors.TryGetValue(actor.ActorID, out var active) && ReferenceEquals(actor, active)) ||
					(actor.Owner != null && !state.Players.Contains(actor.Owner)))
					throw new InvalidDataException("Invalid active actor membership in the snapshot.");
			if (state.Actors.Any(pair => pair.Key != pair.Value?.ActorID || !restoredActors.ContainsKey(pair.Key)))
				throw new InvalidDataException("Invalid active actor table in the snapshot.");

			Map.ValidateSnapshotState(state.Map);
			var restoredWorldActor = state.WorldActor;
			var restoredActorMap = restoredTraits.Get<IActorMap>(restoredWorldActor);
			var restoredScreenMap = restoredTraits.Get<ScreenMap>(restoredWorldActor);
			var restoredValidators = restoredTraits.WithInterface<IValidateOrder>(restoredWorldActor).ToArray();
			var restoredDisconnectHandlers = restoredTraits.WithInterface<INotifyPlayerDisconnected>(restoredWorldActor).ToArray();
			var hostResources = GameSaveSnapshotHostResources.Prepare(this, state.ActorTraits);

			// Preserve the existing readonly-field API. This fixed, source-owned list
			// never takes a field name or CLR type from the save file.
			SetSnapshotRoot(nameof(TraitDict), restoredTraits);
			SetSnapshotRoot(nameof(actors), state.Actors);
			SetSnapshotRoot(nameof(effects), state.Effects);
			SetSnapshotRoot(nameof(unpartitionedEffects), state.UnpartitionedEffects);
			SetSnapshotRoot(nameof(syncedEffects), state.SyncedEffects);
			SetSnapshotRoot(nameof(WorldActor), restoredWorldActor);
			SetSnapshotRoot(nameof(ActorMap), restoredActorMap);
			SetSnapshotRoot(nameof(ScreenMap), restoredScreenMap);
			SetSnapshotRoot(nameof(OrderValidators), restoredValidators);
			SetSnapshotRoot(nameof(notifyDisconnected), restoredDisconnectHandlers);
			SetSnapshotRoot(nameof(SharedRandom), state.SharedRandom);
			SetSnapshotRoot(nameof(LocalRandom), state.LocalRandom);
			SetSnapshotRoot(nameof(gameInfo), state.GameInformation);
			SetSnapshotRoot(nameof(Selection), state.Selection);
			SetSnapshotRoot(nameof(ControlGroups), state.ControlGroups);
			Players = state.Players;
			LocalPlayer = state.LocalPlayer;
			renderPlayer = state.RenderPlayer;
			AllPlayersMask = state.AllPlayersMask;
			nextAID = state.NextActorId;
			WorldTick = state.WorldTick;
			Paused = state.Paused;
			PredictedPaused = state.PredictedPaused;
			IsGameOver = state.IsGameOver;
			ReplayTimestep = state.ReplayTimestep;
			ActorAdded = state.ActorAdded ?? (_ => { });
			ActorRemoved = state.ActorRemoved ?? (_ => { });
			frameEndActions.Clear();
			gameSaveTraitData.Clear();
			wasLoadingGameSave = false;
			hostResources.Complete();
			Map.RestoreSnapshotState(state.Map);
			foreach (var actor in restoredActors.Values)
				actor.RestoreSnapshotDerivedCaches();

			if (SyncHash() != state.SyncHash)
				throw new InvalidDataException("The restored world does not match its saved simulation checksum.");
		}

		internal void RemapSnapshotClients(IReadOnlyDictionary<int, int> mapping)
		{
			foreach (var player in Players)
				player.RemapSnapshotClient(mapping);
			foreach (var player in gameInfo.Players)
				if (mapping.TryGetValue(player.ClientIndex, out var replacement))
					player.ClientIndex = replacement;
			foreach (var pair in TraitDict.ActorsWithTrait<IGameSaveSnapshotClientRemap>())
				pair.Trait.RemapSnapshotClients(mapping);
			if (IsReplay)
				LocalPlayer = null;
		}

		internal void RecordSnapshotReplayMetadata()
		{
			if (OrderManager.Connection is Network.NetworkConnection { Recorder: not null } connection)
				connection.Recorder.Metadata = new ReplayMetadata(gameInfo);
		}

		void SetSnapshotRoot(string name, object value) => typeof(World)
			.GetField(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic).SetValue(this, value);
	}
}

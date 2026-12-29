using System;
using System.Threading;
using OpenRA.Mods;

namespace OpenRA
{
	public static partial class Game
	{
		public static event Action<ModData> RoomModDataChanged = _ => { };
		static ModData retainedRoomShell;
		static ModData roomBaseRuntime;
		static readonly ModProfileRuntimeSwap<ModData> RoomRuntimeSwap = new(
			() => ModData, value => ModData = value,
			// Host chrome and sound stay live with the existing room UI.
			// World.PrepareMap activates gameplay loaders after the old shell is disposed.
			value => FluentProvider.Restore(value.RoomFluent),
			value => RoomModDataChanged(value));

		/// <summary>Real rules and map preparation without activating global presentation or touching the room transport.</summary>
		public static ModData PrepareRoomRuntime(Manifest manifest, string defaultMapUid, bool dedicatedServer = false)
		{
			RequireRoomRuntimeThread();
			var candidate = PrepareRoomRuntimeCandidate(manifest, Mods, defaultMapUid, dedicatedServer, default);
			candidate.AdoptRoomRuntime();
			return candidate;
		}

		// Runs on the bounded ModIoQueue. Publication and thread adoption happen only after task completion.
		internal static ModData PrepareRoomRuntimeCandidate(Manifest manifest, InstalledMods mods, string mapUid,
			bool dedicatedServer, CancellationToken cancellation)
		{
			cancellation.ThrowIfCancellationRequested();
			var candidate = new ModData(manifest, mods, false, dedicatedServer, initializePresentation: false);
			try
			{
				candidate.DetachRoomRuntime();
				candidate.RoomFluent = FluentProvider.Prepare(candidate, candidate.DefaultFileSystem);
				_ = candidate.DefaultRules;
				cancellation.ThrowIfCancellationRequested();
				candidate.MapCache.LoadMaps();
				var map = candidate.MapCache[mapUid];
				if (map.Status != MapStatus.Available) throw new InvalidOperationException("Selected Mod default map is unavailable");
				_ = map.LoadRuleset();
				cancellation.ThrowIfCancellationRequested();
				return candidate;
			}
			catch { candidate.ModFiles.UnmountAll(); candidate.Dispose(); throw; }
		}

		/// <summary>Returns the previous runtime for explicit rollback. Does not replace the room UI, server, manager or connection.</summary>
		public static ModData ApplyRoomRuntime(ModData candidate)
		{
			RequireRoomRuntimeThread();
			if (OrderManager == null || OrderManager.GameStarted) throw new InvalidOperationException("Runtime changes require an idle room");
			if (candidate == null) throw new ArgumentNullException(nameof(candidate));
			var previous = ModData;
			roomBaseRuntime ??= previous;
			previous.RoomFluent = FluentProvider.Capture();
			candidate.RoomFluent ??= FluentProvider.Prepare(candidate, candidate.DefaultFileSystem);
			if (worldRenderer != null && retainedRoomShell == null) retainedRoomShell = previous;
			return RoomRuntimeSwap.Apply(candidate);
		}

		public static void RollbackRoomRuntime(ModData previous) => ApplyRoomRuntime(previous);

		/// <summary>Call after the transaction commits and its rollback reference is no longer required.</summary>
		public static void ReleaseRoomRuntime(ModData retired)
		{
			RequireRoomRuntimeThread();
			if (retired == null || ReferenceEquals(retired, ModData) || ReferenceEquals(retired, retainedRoomShell) || ReferenceEquals(retired, roomBaseRuntime) || retired.RoomRuntimeReleased) return;
			retired.RoomRuntimeReleased = true;
			retired.ModFiles.UnmountAll(); retired.Dispose();
		}

		static void ReleaseRetainedRoomShell()
		{
			var retired = retainedRoomShell; retainedRoomShell = null;
			if (retired != null) ReleaseRoomRuntime(retired);
		}

		// Called before shell-map selection, including after leaving a completed Mod game.
		static void RestoreRoomBaseRuntimeForShell()
		{
			if (roomBaseRuntime == null) return;
			RequireRoomRuntimeThread();
			var baseline = roomBaseRuntime; roomBaseRuntime = null;
			if (ReferenceEquals(ModData, baseline)) return;
			// The previous game's renderer must finish disposal before its ModData is released.
			retainedRoomShell = ModData;
			ModData = baseline;
			FluentProvider.Restore(baseline.RoomFluent);
		}

		static void RestoreRoomBaseRuntimeAfterLobby()
		{
			if (roomBaseRuntime == null) return;
			RequireRoomRuntimeThread();
			var retired = ModData;
			ModData = roomBaseRuntime; roomBaseRuntime = null;
			FluentProvider.Restore(ModData.RoomFluent);
			// The still-visible original shell already belongs to the restored baseline.
			if (ReferenceEquals(retainedRoomShell, ModData)) retainedRoomShell = null;
			ReleaseRoomRuntime(retired);
		}

		static void ReleaseRoomBaseRuntime()
		{
			var baseline = roomBaseRuntime; roomBaseRuntime = null;
			if (baseline != null) ReleaseRoomRuntime(baseline);
		}

		static void RequireRoomRuntimeThread()
		{
			if (ModData == null || !ModData.IsOnMainThread) throw new InvalidOperationException("Room runtime changes must run on the game thread");
		}
	}
}

using System;
using System.Diagnostics;
using System.IO;
using OpenRA.Graphics;
using OpenRA.Network;
using OpenRA.Saves;
using OpenRA.Support;
using OpenRA.Widgets;

namespace OpenRA
{
	public static partial class Game
	{
		// Host callback services lifecycle events while a private snapshot is being restored.
		public static Action ServiceSnapshotLoadEvents { get; set; }

		public static bool IsWorldActive(World world) => world != null && ReferenceEquals(OrderManager, world.OrderManager);

		static GameSaveSnapshot SnapshotForLocalLoad(OrderManager manager)
		{
			if (manager.Connection is ReplayConnection replay)
				return replay.Snapshot ?? throw new InvalidDataException("The replay has no saved world state.");
			var endpoint = CurrentServerSettings.Target;
			if (manager.Connection is not NetworkConnection { IsLocalSession: true } ||
				!ReferenceEquals(endpoint, localServerTarget) || server == null || server.IsMultiplayer || !endpoint.IsLoopback)
				throw new InvalidDataException("World snapshots may only be restored by the owned local session.");
			return server.GameSave?.Snapshot ?? throw new InvalidDataException("The local save has no world snapshot.");
		}

		static void ReclaimSnapshotScratch(string stage)
		{
			// Snapshot decoding allocates a large, short-lived validation graph. Reclaim
			// it before allocating presentation resources, then reclaim the old UI/world
			// once presentation has detached those roots. The iOS sound backend uses
			// SDL queued audio (no native-to-managed callback), so it can be suspended
			// safely by the collector. Do not compact the unsupported iOS LOH or wait
			// for finalizers here.
			ServiceSnapshotLoadEvents?.Invoke();
			var before = GC.GetTotalMemory(false);
			GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, blocking: true, compacting: false);
			IosLoadStageJournal.Record("snapshot-scratch-reclaimed",
				$"stage={stage} before={before} after={GC.GetTotalMemory(false)}");
			ServiceSnapshotLoadEvents?.Invoke();
		}

		static void StartSnapshotWorld(OrderManager manager, string mapUid, WorldType type)
		{
			World world = null;
			IGameSaveSnapshotProvider provider = null;
			var elapsed = Stopwatch.StartNew();
			try
			{
				if (!GameSaveProgress.Active)
					GameSaveProgress.Begin(true);
				GameSaveProgress.Report(0);
				var snapshot = SnapshotForLocalLoad(manager);
				IosLoadStageJournal.Record("snapshot-create-world", $"graphBytes={snapshot.Graph.Length} managedBytes={GC.GetTotalMemory(false)}");
				world = new World(mapUid, ModData, manager, type, snapshot.Rules);
				manager.World = world;
				world.GameOver += FinishBenchmark;
				var mapping = manager.SnapshotClientMapping(snapshot);
				provider = world.WorldActor.Trait<IGameSaveSnapshotProvider>();
				IosLoadStageJournal.Record("snapshot-restore-graph", $"managedBytes={GC.GetTotalMemory(false)}");
				var state = provider.Restore(world, snapshot.Graph);
				IosLoadStageJournal.Record("snapshot-graph-restored", $"managedBytes={GC.GetTotalMemory(false)}");
				if (state.WorldTick != snapshot.WorldTick || state.SyncHash != snapshot.SyncHash)
					throw new InvalidDataException("The saved world and command checkpoint differ.");
				world.RestoreSnapshotState(state);
				world.RemapSnapshotClients(mapping);
				GameSaveProgress.Report(87);
				ReclaimSnapshotScratch("graph");
				IosLoadStageJournal.Record("snapshot-create-renderer");
				worldRenderer = new WorldRenderer(ModData, world);
				provider.CompletePresentation(world, worldRenderer);
				IosLoadStageJournal.Record("snapshot-restore-presentation");
				Ui.MouseFocusWidget = null;
				Ui.KeyboardFocusWidget = null;
				GameSaveSnapshotPresentation.Restore(world, worldRenderer);
				GameSaveProgress.Report(96);
				ReclaimSnapshotScratch("presentation");
				worldRenderer.Viewport.RestoreSavedView(new int2(snapshot.ViewCenterX, snapshot.ViewCenterY), snapshot.ViewZoom);
				world.RecordSnapshotReplayMetadata();
				if (manager.Connection is NetworkConnection { Recorder: not null } connection)
					connection.Recorder.SetSnapshot(snapshot);
				manager.StartSnapshotGame(snapshot);
				worldRenderer.RefreshPalette();
				Cursor.SetCursor(ChromeMetrics.Get<string>("DefaultCursor"));
				HideCursor = false;
				world.Map.Sequences.FinishShellLoad();
				if (!world.IsReplay)
					world.SetPauseState(false);
				AfterGameStart();
				GameSaveProgress.Complete();
				benchmark?.BeginAutomatic();
				Log.Write("debug", $"Direct load restored tick {world.WorldTick} in {elapsed.ElapsedMilliseconds} ms, graph {snapshot.Graph.Length} bytes.");
				IosLoadStageJournal.Record("snapshot-loaded", $"tick={world.WorldTick} milliseconds={elapsed.ElapsedMilliseconds}");
			}
			catch (Exception exception)
			{
				GameSaveProgress.Cancel();
				Log.Write("debug", "Direct load failed: " + exception);
				manager.FailGameSaveRestore("The saved world could not be restored completely.");
				try
				{
					if (worldRenderer != null)
						worldRenderer.Dispose();
					else
						world?.Dispose();
				}
				catch (Exception cleanupError)
				{
					Log.Write("debug", "Failed snapshot cleanup: " + cleanupError);
				}
				worldRenderer = null;
				manager.World = null;
				if (provider != null)
					provider.HandleRestoreFailure(world);
				else
					RunAfterTick(() =>
					{
						if (!ReferenceEquals(OrderManager, manager))
							return;
						Disconnect();
						Ui.ResetAll();
						HideCursor = false;
						LoadShellMap();
						TextNotificationsManager.AddSystemLine("notification-save-restore-failed");
					});
			}
		}
	}
}

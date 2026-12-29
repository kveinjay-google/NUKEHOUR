using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using OpenRA.Graphics;
using OpenRA.Mods.Common.Saves;
using OpenRA.Mods.Common.Scripting;
using OpenRA.Mods.Common.Widgets.Logic;
using OpenRA.Saves;
using OpenRA.Support;
using OpenRA.Traits;

namespace OpenRA.Mods.Common.Traits
{
	[TraitLocation(SystemActors.World)]
	public sealed class GameSaveSnapshotProviderInfo : TraitInfo, IGameSaveSnapshotProviderInfo
	{
		public override object Create(ActorInitializer init) => new GameSaveSnapshotProvider();
	}

	public sealed class GameSaveSnapshotProvider : IGameSaveSnapshotProvider
	{
		GameSaveSnapshotBindings restoredBindings;

		public static SnapshotTypeRegistry CreateRegistry(World world) => GameSaveSnapshotRegistry.Create();
		public static GameSaveSnapshotBindings CreateBindings(World world) => new GameSaveSnapshotBindings(world);

		public byte[] Capture(World world)
		{
			ValidateRuntimeState(world);
			var bindings = CreateBindings(world);
			bindings.ReleaseRestoreIndex();
			var codec = new SnapshotGraphCodec(CreateRegistry(world));
			return codec.Capture(new Dictionary<string, object>
			{
				["world"] = world.CaptureSnapshotState(),
				["terrain-random"] = bindings.CaptureTerrainRandom(),
				["clock"] = Game.RunTime
			}, bindings, checkpoint: Game.ServiceSnapshotLoadEvents, progress: GameSaveProgress.Report);
		}

		public GameSaveSnapshotState Restore(World world, byte[] payload)
		{
			ValidateRuntimeState(world);
			var bindings = CreateBindings(world);
			bindings.ReleaseCaptureIndex();
			var codec = new SnapshotGraphCodec(CreateRegistry(world));
			var roots = codec.Restore(payload, bindings, checkpoint: Game.ServiceSnapshotLoadEvents, progress: GameSaveProgress.Report);
			if (roots.Count != 3 || !roots.TryGetValue("world", out var root) || root is not GameSaveSnapshotState state ||
				!roots.TryGetValue("terrain-random", out var terrainRandom) || terrainRandom != null && terrainRandom is not MersenneTwister ||
				!roots.TryGetValue("clock", out var clock) || clock is not long savedClock || savedClock < 0)
				throw new InvalidDataException("Invalid snapshot world roots.");
			var clockOffset = checked(Game.RunTime - savedClock);
			foreach (var effect in state.ActorTraits.SelectMany(entry => entry.Traits).OfType<MenuPostProcessEffect>())
			{
				var end = typeof(MenuPostProcessEffect).GetField("endTime", BindingFlags.Instance | BindingFlags.NonPublic);
				if ((long)end.GetValue(effect) == 0)
					continue;
				foreach (var name in new[] { "startTime", "endTime" })
				{
					var field = typeof(MenuPostProcessEffect).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic);
					var value = (long)field.GetValue(effect);
					field.SetValue(effect, checked(value + clockOffset));
				}
			}
			bindings.RestoreTerrainRandom((MersenneTwister)terrainRandom);
			bindings.ReleaseRestoreIndex();
			restoredBindings = bindings;
			return state;
		}

		public static bool SupportsRuntimeState(World world) => !world.WorldActor.TraitsImplementing<LuaScript>().Any();

		static void ValidateRuntimeState(World world)
		{
			if (!SupportsRuntimeState(world))
				throw new InvalidDataException("Direct saves cannot preserve Lua native script state. This scripted map requires a supported script-state snapshot implementation.");
		}

		public void CompletePresentation(World world, WorldRenderer renderer)
		{
			if (renderer.World != world || restoredBindings == null)
				throw new InvalidOperationException("Snapshot presentation is not attached to its restored world.");
			restoredBindings.CompletePresentation(renderer);
			restoredBindings = null;
		}

		public void HandleRestoreFailure(World world)
		{
			restoredBindings = null;
			GameSaveLoadingLogic.HandleRestoreFailure(world);
		}
	}
}

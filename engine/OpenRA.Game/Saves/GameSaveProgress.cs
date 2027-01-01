using System;

namespace OpenRA.Saves
{
	// Presentation-only state. Never serialized into the simulation graph.
	public static class GameSaveProgress
	{
		public static bool Active { get; private set; }
		public static bool Loading { get; private set; }
		public static int Percentage { get; private set; }
		public static bool StorageFailure { get; private set; }

		public static void Begin(bool loading)
		{
			Loading = loading;
			StorageFailure = false;
			Percentage = 0;
			Active = true;
		}

		public static void Report(int percentage)
		{
			if (!Active)
				return;
			Percentage = Math.Max(Percentage, Math.Clamp(percentage, 0, 99));
			Game.ServiceSnapshotLoadEvents?.Invoke();
			Game.ModData?.LoadScreen?.Display();
		}

		public static void Complete()
		{
			if (!Active)
				return;
			// The file is committed or the world has started. Drawing a final frame here
			// can turn an unrelated rendering error into a failed save or restore.
			Percentage = 100;
			Active = false;
		}

		public static void FailSave(Exception error, bool writingFile)
		{
			// Capturing a snapshot may itself throw an I/O exception, before opening a file.
			StorageFailure = writingFile && (error is System.IO.IOException || error is UnauthorizedAccessException);
			Cancel();
		}

		public static void Cancel() => Active = false;
	}
}

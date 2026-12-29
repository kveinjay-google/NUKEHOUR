using System;

namespace OpenRA
{
	public enum IosMemoryMode { Automatic, Standard, Low }

	// Legacy type/setting names retained for compatibility. Used by both mobile hosts.
	// Presentation-only state: never include this in simulation orders or rules.
	public sealed class IosMemoryPolicy
	{
		public static ulong PhysicalMemoryBytes { get; set; }
		public static bool SystemReportsLowMemoryDevice { get; set; }
		public static IosMemoryPolicy Current { get; private set; } = new(false, IosMemoryMode.Automatic, 0);
		readonly bool isMobile;
		bool memoryWarning;

		public IosMemoryMode Mode { get; }
		public bool LowMemory { get; }
		public bool AllowMenuVideo => !isMobile || (!LowMemory && !memoryWarning);

		public IosMemoryPolicy(bool isIos, IosMemoryMode mode, ulong physicalMemoryBytes,
			bool systemLowMemoryDevice = false, bool? isAndroid = null)
		{
			isMobile = isIos;
			Mode = mode;
			LowMemory = ResolveLowMemory(isIos, mode, physicalMemoryBytes, systemLowMemoryDevice, isAndroid);
		}

		public static void StartSession(bool isIos, IosMemoryMode mode)
		{
			Current = new IosMemoryPolicy(isIos, mode, PhysicalMemoryBytes, SystemReportsLowMemoryDevice);
		}

		public static bool ResolveLowMemory(bool isIos, IosMemoryMode mode, ulong memory,
			bool systemLowMemoryDevice = false, bool? isAndroid = null)
		{
			// The legacy isIos parameter enables the shared mobile policy on both hosts.
			var automaticLimit = ((isAndroid ?? OperatingSystem.IsAndroid()) ? 2UL : 4UL) * 1024 * 1024 * 1024;
			return isIos && (mode == IosMemoryMode.Low ||
				(mode != IosMemoryMode.Standard && (systemLowMemoryDevice || memory > 0 && memory <= automaticLimit)));
		}

		// Never change density after a warning: live widgets can still own sprites.
		public float TextureScale(float requested) => LowMemory ? Math.Min(1, requested) : requested;

		public void RecordMemoryWarning()
		{
			if (isMobile)
				memoryWarning = true;
		}
	}
}

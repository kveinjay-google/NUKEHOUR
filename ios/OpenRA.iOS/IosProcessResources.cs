using System.Globalization;
using System.Runtime.InteropServices;

namespace OpenRA.iOS;

static class IosProcessResources
{
	[StructLayout(LayoutKind.Sequential)]
	struct Snapshot
	{
		public ulong AvailableBytes, FootprintBytes, VirtualBytes, ResidentBytes;
		public uint ThreadCount, RegionCount;
		public int VmResult, ThreadsResult, CleanupResult;
		public uint Reserved;
	}

	[DllImport("__Internal", EntryPoint = "OpenRA_iOS_ReadProcessResources")]
	static extern void Read(out Snapshot snapshot);

	public static string Capture() => Capture(out _);

	public static string Capture(out string trend)
	{
		try
		{
			Read(out var value);
			trend = $"nativeThreads={(value.ThreadsResult == 0 ? value.ThreadCount.ToString(CultureInfo.InvariantCulture) : "?")} " +
				$"availableMiB={(value.AvailableBytes == ulong.MaxValue ? "?" : (value.AvailableBytes / 1048576).ToString(CultureInfo.InvariantCulture))} " +
				$"footprintMiB={(value.VmResult == 0 ? (value.FootprintBytes / 1048576).ToString(CultureInfo.InvariantCulture) : "?")}";
			return $"nativeThreads={(value.ThreadsResult == 0 ? value.ThreadCount.ToString(CultureInfo.InvariantCulture) : "unavailable")}; " +
				$"appMemoryAvailableBytes={(value.AvailableBytes == ulong.MaxValue ? "unavailable" : value.AvailableBytes.ToString(CultureInfo.InvariantCulture))}; " +
				$"nativeFootprintBytes={(value.VmResult == 0 ? value.FootprintBytes.ToString(CultureInfo.InvariantCulture) : "unavailable")}; " +
				$"nativeVirtualBytes={(value.VmResult == 0 ? value.VirtualBytes.ToString(CultureInfo.InvariantCulture) : "unavailable")}; " +
				$"nativeResidentBytes={(value.VmResult == 0 ? value.ResidentBytes.ToString(CultureInfo.InvariantCulture) : "unavailable")}; " +
				$"nativeVmRegions={(value.VmResult == 0 ? value.RegionCount.ToString(CultureInfo.InvariantCulture) : "unavailable")}; " +
				$"nativeVmResult={value.VmResult}; nativeThreadsResult={value.ThreadsResult}; nativeCleanupResult={value.CleanupResult}";
		}
		catch (Exception error)
		{
			trend = "nativeResources=unavailable";
			return "nativeResources=unavailable; nativeProbeError=" + error.GetType().Name;
		}
	}
}

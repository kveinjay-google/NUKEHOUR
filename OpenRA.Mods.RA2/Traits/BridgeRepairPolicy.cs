namespace OpenRA.Mods.RA2.Traits
{
	public static class BridgeRepairPolicy
	{
		public static bool IsEnabled(string mode) => mode != "disabled" && mode != "False";

		public static int ScanIntervalTicks(int timestep, string mode = "auto") =>
			1 + (mode == "10" ? 599999 : 299999) / System.Math.Max(1, timestep);

		public static bool CanRepair(bool enabled, bool damaged, bool repairing, bool dangling, bool visible) =>
			enabled && damaged && !repairing && !dangling && visible;
		public static bool CanRequestEngineer(int available, int requested) => available == 0 && requested == 0;
	}
}

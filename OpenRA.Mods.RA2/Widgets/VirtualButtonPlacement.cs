using System;
using System.Collections.Generic;
using System.Linq;

namespace OpenRA.Mods.RA2.Widgets
{
	public sealed class VirtualButtonPlacement
	{
		// Every catalog action may be placed independently on the battlefield.
		public static int MaxRingActions => CommandBarCatalog.AllIds.Count;
		public List<string> Rail { get; }
		public List<string> Ring { get; }
		public VirtualButtonPlacement(IEnumerable<string> rail, IEnumerable<string> ring)
		{
			Ring = ring.Where(CommandBarCatalog.AllIds.Contains).Distinct().Take(MaxRingActions).ToList();
			Rail = rail.Where(CommandBarCatalog.AllIds.Contains).Where(id => !Ring.Contains(id)).Distinct().ToList();
		}
		public bool Move(string id, string region, int index)
		{
			if (!CommandBarCatalog.AllIds.Contains(id) || region is not ("rail" or "ring" or "tray")) return false;
			if (region == "ring" && !Ring.Contains(id) && Ring.Count >= MaxRingActions) return false;
			var target = region == "rail" ? Rail : region == "ring" ? Ring : null;
			var previous = target?.IndexOf(id) ?? -1;
			if (previous >= 0 && previous < index) index--;
			Rail.Remove(id);
			Ring.Remove(id);
			var list = region == "rail" ? Rail : region == "ring" ? Ring : null;
			list?.Insert(Math.Clamp(index, 0, list.Count), id);
			return true;
		}
	}
}

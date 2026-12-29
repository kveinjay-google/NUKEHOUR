using System;
using System.Collections.Generic;

namespace OpenRA.Mods.RA2.Missions
{
	/// <summary>Presentation-only lookup: UI language takes priority over imported CSF language.</summary>
	public static class RetailMissionText
	{
		static readonly HashSet<string> ExpansionObjectiveKeys = new(StringComparer.OrdinalIgnoreCase)
		{
			"MISSION:Alcatraz",
			"MISSION:All6Obj1",
			"MISSION:All6Obj2",
			"MISSION:BuildBase",
			"MISSION:DestroyCloning",
			"MISSION:DestroyLunarCommand",
			"MISSION:DestroyYuri04A",
			"MISSION:DestroyYuri04S",
			"MISSION:DestroyYuri05A",
			"MISSION:DestroyYuri06S",
			"MISSION:FindRomanov",
			"MISSION:GetPower",
			"MISSION:Grinders",
			"MISSION:KillNuke",
			"MISSION:KillPD",
			"MISSION:KillYuri",
			"MISSION:Objective1",
			"MISSION:Radar",
			"MISSION:RecoverRomanov",
			"MISSION:RescueEinstein",
			"MISSION:Sov07Obj01",
			"MISSION:Sov1Obj1",
			"MISSION:Sov1Obj2",
			"MISSION:Sov1Obj2a",
			"MISSION:Sov1Obj3",
			"MISSION:Sov1Obj4",
			"MISSION:Sov1Obj5",
			"MISSION:Sov1Obj6",
			"MISSION:Sov1Obj7",
			"MISSION:Sov2Obj1",
			"MISSION:Sov2Obj2",
			"MISSION:Sov3Obj1",
			"MISSION:Sov3Obj2",
			"MISSION:Sov3Obj3",
			"MISSION:Sov5Obj1",
			"MISSION:Sov5Obj2",
			"MISSION:Sov5Obj3",
			"MISSION:StopYuri",
			"MISSION:TakeRomanov",
			"MISSION:YuriBase",
		};

		public static string CurrentTaskAfterText(string mission, string key, string current, string text)
		{
			if (string.IsNullOrWhiteSpace(text))
				return current;

			if (mission?.StartsWith("yr-", StringComparison.OrdinalIgnoreCase) == true &&
				!ExpansionObjectiveKeys.Contains(key?.Trim() ?? ""))
				return current;

			// The retail first mission interleaves objectives with tutorial/status
			// messages. Preserve these subtitles without erasing the active task.
			if (mission?.Equals("allied-01", StringComparison.OrdinalIgnoreCase) == true)
				switch (key?.Trim().ToUpperInvariant())
				{
					case "MISSION:ALL01I":
					case "MISSION:ALL01Q":
					case "MISSION:ALL01L":
					case "MISSION:ALL01M":
					case "MISSION:ALL01N":
					case "MISSION:ALL01O":
					case "MISSION:ALL01S":
					case "MISSION:ALL01T":
					case "MISSION:ALL01U":
					case "MISSION:OBJECTIVE1":
					case "MISSION:ALL05G":
					case "MISSION:ALL05K":
					case "MISSION:SOV11E":
					case "MISSION:SOV11G":
						return current;
				}

			// Preserve imported/custom instructions unless identified above.
			return text;
		}

		public static string Resolve(string key, Func<string, string> localizedMessage, Func<string, string> importedMessage)
		{
			if (string.IsNullOrWhiteSpace(key))
				return "";

			var id = "retail-" + key.ToLowerInvariant().Replace(':', '-');
			var translated = localizedMessage(id);
			if (!string.IsNullOrWhiteSpace(translated))
				return translated;

			// Preserve unsupported/custom mission text instead of silently dropping instructions.
			return (importedMessage(key) ?? key).TrimEnd('\0');
		}
	}
}

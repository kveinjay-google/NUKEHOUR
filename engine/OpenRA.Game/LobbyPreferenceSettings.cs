using System;
using System.Collections.Generic;
using System.Linq;

namespace OpenRA
{
	public static class LobbyPreferenceSettings
	{
		public static Dictionary<string, string> Read(IEnumerable<string> entries)
		{
			var result = new Dictionary<string, string>(StringComparer.Ordinal);
			foreach (var entry in entries ?? Array.Empty<string>())
			{
				var parts = entry?.Split('=', 2);
				if (parts?.Length == 2 && parts[0].Length > 0)
					result[parts[0]] = parts[1];
			}
			return result;
		}

		public static void Remember(string command)
		{
			if (command == "reset_options")
				Game.Settings.Game.LobbyPreferences = Array.Empty<string>();
			else
			{
				var parts = command?.Split(' ', 3);
				if (parts?.Length != 3 || parts[0] != "option")
					return;
				var values = Read(Game.Settings.Game.LobbyPreferences);
				values[parts[1]] = parts[2];
				Game.Settings.Game.LobbyPreferences = values.OrderBy(p => p.Key, StringComparer.Ordinal)
					.Select(p => p.Key + "=" + p.Value).ToArray();
			}
			Game.Settings.Save();
		}
	}
}

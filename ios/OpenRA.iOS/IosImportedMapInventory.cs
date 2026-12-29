using System.Text.Json;

namespace OpenRA.iOS;

// Read acceptance records, not pending imports. Do not load engine objects on a UI thread.
static class IosImportedMapInventory
{
	public static IReadOnlyList<string> Read(string? supportPath)
	{
		var names = new List<string>();
		if (string.IsNullOrEmpty(supportPath)) return names;
		var root = Path.Combine(supportPath, "Content", "ra2-third-party-maps-v1", "accepted");
		try
		{
			if (!Directory.Exists(root)) return names;
			foreach (var file in Directory.EnumerateFiles(root, "*.json").Take(512))
			{
				try
				{
					var info = new FileInfo(file);
					if ((info.Attributes & FileAttributes.ReparsePoint) != 0) continue;
					var hash = Path.GetFileNameWithoutExtension(file);
					if (hash.Length != 64 || !hash.All(Uri.IsHexDigit)) continue;
					if (!File.Exists(Path.Combine(supportPath, "maps", "ra2", "nukehour-storage-v1", "third-party-" + hash + ".oramap"))) continue;
					using var input = File.OpenRead(file);
					if (ReadAcceptedName(input) is { Length: > 0 } name)
						names.Add(name.Length > 256 ? name[..256] : name);
				}
				catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { }
			}
		}
		catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
		return names.OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToArray();
	}

	// The importer writes SourceName and Status before the large compatibility log.
	static string? ReadAcceptedName(Stream input)
	{
		var buffer = new byte[16384];
		var count = 0;
		while (count < buffer.Length)
		{
			var n = input.Read(buffer, count, buffer.Length - count);
			if (n == 0) break;
			count += n;
		}

		var reader = new Utf8JsonReader(buffer.AsSpan(0, count), count < buffer.Length, default);
		if (!reader.Read() || reader.TokenType != JsonTokenType.StartObject) return null;
		string? name = null;
		var accepted = false;
		while (reader.Read())
		{
			if (reader.CurrentDepth != 1 || reader.TokenType != JsonTokenType.PropertyName) continue;
			var key = reader.GetString();
			if (key != "SourceName" && key != "Status") continue;
			if (!reader.Read() || reader.TokenType != JsonTokenType.String) return null;
			if (key == "SourceName") name = reader.GetString();
			else if (reader.ValueTextEquals("Accepted")) accepted = true;
			else return null;
			if (accepted && name != null) return name;
		}

		return null;
	}
}

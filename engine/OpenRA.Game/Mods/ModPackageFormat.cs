using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;

namespace OpenRA.Mods
{
	internal static class ModPackageFormat
	{
		internal const long MaxArchive = 512L * 1024 * 1024, MaxFile = MaxArchive, MaxTotal = 2L * 1024 * 1024 * 1024;
		internal const int MaxEntries = 4096, MaxJson = 256 * 1024;
		internal sealed class Item { internal string Path, Hash; internal long Size; }
		internal static void Require(bool condition, string message) { if (!condition) throw new InvalidDataException(message); }
		internal static string Hash(byte[] data) => Convert.ToHexString(SHA256.HashData(data)).ToLowerInvariant();
		internal static void Path(string path)
		{
			Require(path.Length > 0 && path.Length <= 240 && path.All(c => c >= 32 && c <= 126 && c != '\\' && c != ':' && c != '"' && c != '<' && c != '>' && c != '|' && c != '?' && c != '*'), "Invalid package path: " + path);
			var parts = path.Split('/');
			Require(parts.Length <= 32, "Path exceeds depth limit");
			foreach (var p in parts)
			{
				Require(p.Length > 0 && p != "." && p != ".." && !p.EndsWith(".", StringComparison.Ordinal) && !p.EndsWith(" ", StringComparison.Ordinal), "Invalid path segment");
				var stem = p.Split('.')[0].ToUpperInvariant();
				Require(!new[] { "CON", "PRN", "AUX", "NUL", "CLOCK$", "CONIN$", "CONOUT$" }.Contains(stem) && !Regex.IsMatch(stem, "^(COM|LPT)[0-9]$", RegexOptions.CultureInvariant), "Reserved path segment");
			}
		}
		internal static JsonDocument Json(byte[] bytes)
		{
			try { return JsonDocument.Parse(bytes, new JsonDocumentOptions { MaxDepth = 40 }); }
			catch (JsonException e) { throw new InvalidDataException("Invalid package JSON", e); }
		}
		internal static Dictionary<string, JsonElement> Object(JsonElement element, string required, string optional = "")
		{
			Require(element.ValueKind == JsonValueKind.Object, "Expected JSON object");
			var result = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
			var allowed = new HashSet<string>((required + " " + optional).Split(' ', StringSplitOptions.RemoveEmptyEntries), StringComparer.Ordinal);
			foreach (var p in element.EnumerateObject()) Require(allowed.Contains(p.Name) && result.TryAdd(p.Name, p.Value), "Unknown or duplicate JSON field: " + p.Name);
			foreach (var key in required.Split(' ', StringSplitOptions.RemoveEmptyEntries)) Require(result.ContainsKey(key), "Missing JSON field: " + key);
			return result;
		}
		static string Text(JsonElement e, int min = 1, int max = 240)
		{
			Require(e.ValueKind == JsonValueKind.String, "Expected string");
			var s = e.GetString();
			Require(s.Length >= min && s.Length <= max && !s.Any(char.IsControl), "Invalid string length or control character");
			return s;
		}
		static IReadOnlyList<string> Strings(JsonElement e)
		{
			Require(e.ValueKind == JsonValueKind.Array, "Expected string array");
			var values = e.EnumerateArray().Select(x => Text(x)).ToArray();
			Require(values.Length <= MaxEntries && values.Distinct(StringComparer.Ordinal).Count() == values.Length, "Duplicate list entries");
			return Array.AsReadOnly(values);
		}
		static IReadOnlyDictionary<string, string> Localized(JsonElement e, int min, int max)
		{
			Require(e.ValueKind == JsonValueKind.Object, "Expected localized strings");
			var values = new Dictionary<string, string>(StringComparer.Ordinal);
			foreach (var p in e.EnumerateObject())
			{
				Require(Regex.IsMatch(p.Name, "^[A-Za-z]{2,8}(-[A-Za-z0-9]{1,8})*$", RegexOptions.CultureInvariant), "Invalid language tag");
				Require(values.TryAdd(p.Name, Text(p.Value, min, max)), "Duplicate language key");
			}
			Require(values.Count > 0, "Empty localized map");
			return new ReadOnlyDictionary<string, string>(values);
		}
		internal static List<Item> Inventory(byte[] bytes)
		{
			using var doc = Json(bytes);
			Require(doc.RootElement.ValueKind == JsonValueKind.Array, "Inventory must be array");
			var items = new List<Item>();
			string previous = null;
			foreach (var e in doc.RootElement.EnumerateArray())
			{
				var o = Object(e, "path size sha256");
				var path = Text(o["path"]); Path(path);
				Require(path != "files.json" && (previous == null || StringComparer.Ordinal.Compare(previous, path) < 0), "Inventory order or self-reference");
				Require(o["size"].ValueKind == JsonValueKind.Number && o["size"].TryGetInt64(out _), "Invalid inventory size");
				var size = o["size"].GetInt64();
				Require(size >= 0 && size <= MaxFile, "Inventory file exceeds limit");
				var hash = Text(o["sha256"]);
				Require(Regex.IsMatch(hash, "^[0-9a-f]{64}$", RegexOptions.CultureInvariant), "Invalid SHA256");
				items.Add(new Item { Path = path, Size = size, Hash = hash }); previous = path;
			}
			Require(items.Count < MaxEntries && items.Sum(x => x.Size) + bytes.Length <= MaxTotal, "Inventory exceeds limits");
			// Paths are ASCII and disallow quotes/backslashes; no escaping is necessary or allowed.
			var canonical = "[" + string.Join(",", items.Select(x => "{\"path\":\"" + x.Path + "\",\"size\":" + x.Size.ToString(System.Globalization.CultureInfo.InvariantCulture) + ",\"sha256\":\"" + x.Hash + "\"}")) + "]\n";
			Require(bytes.SequenceEqual(Encoding.UTF8.GetBytes(canonical)), "Noncanonical files.json");
			return items;
		}
		internal static ModPackage Manifest(byte[] bytes, ModPackagePolicy policy, HashSet<string> files)
		{
			using var doc = Json(bytes);
			var o = Object(doc.RootElement, "format formatVersion id version name description author licenseFile provenanceFile kind modes distribution requires content defaults", "preview");
			Require(Text(o["format"]) == "nukehour-mod" && o["formatVersion"].ValueKind == JsonValueKind.Number && o["formatVersion"].TryGetInt32(out var v) && v == 1 && Text(o["kind"]) == "gameplay", "Unsupported package format");
			var id = Text(o["id"], 3, 128);
			Require(Regex.IsMatch(id, "^[a-z0-9](?:[a-z0-9-]*[a-z0-9])?(?:\\.[a-z0-9](?:[a-z0-9-]*[a-z0-9])?)+$", RegexOptions.CultureInvariant), "Invalid reverse-domain id");
			var version = Text(o["version"], 5, 128);
			Require(Regex.IsMatch(version, "^(0|[1-9][0-9]*)\\.(0|[1-9][0-9]*)\\.(0|[1-9][0-9]*)(?:-([0-9A-Za-z-]+(?:\\.[0-9A-Za-z-]+)*))?$", RegexOptions.CultureInvariant), "Invalid SemVer");
			if (version.Contains('-')) foreach (var part in version.Substring(version.IndexOf('-') + 1).Split('.')) Require(!(part.Length > 1 && part.All(char.IsDigit) && part[0] == '0'), "Leading zero in prerelease");
			Require(Text(o["licenseFile"]) == "LICENSE.txt" && Text(o["provenanceFile"]) == "provenance.json" && files.Contains("LICENSE.txt") && files.Contains("provenance.json"), "Required support files missing");
			var modes = Strings(o["modes"]); Require(modes.Contains("skirmish") && modes.All(x => x == "skirmish" || x == "multiplayer"), "Unsupported modes");
			var distribution = Text(Object(o["distribution"], "redistribution")["redistribution"]); Require(distribution == "room" || distribution == "none", "Invalid redistribution declaration");
			var requires = Object(o["requires"], "engineContract capabilities resourceSets");
			var contract = Text(requires["engineContract"]); var capabilities = Strings(requires["capabilities"]); var resources = Strings(requires["resourceSets"]);
			Require(contract == policy.Contract && capabilities.All(policy.Capabilities.Contains) && resources.All(policy.Resources.Contains), "Unsupported host contract, capability or resource set");
			var content = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal);
			foreach (var p in Object(o["content"], "rules weapons sequences modelSequences voices translations mapDirectories"))
			{
				var list = Strings(p.Value);
				Require((p.Key != "rules" && p.Key != "mapDirectories") || list.Count > 0, "Rules and maps are required");
				foreach (var path in list)
				{
					Path(path); Require(path.StartsWith("content/", StringComparison.Ordinal), "Content reference outside content");
					if (p.Key == "mapDirectories") foreach (var suffix in new[] { "/map.yaml", "/map.bin", "/map.png" }) Require(files.Contains(path + suffix), "Missing map component");
					else Require(files.Contains(path) && path.EndsWith(p.Key == "translations" ? ".ftl" : ".yaml", StringComparison.Ordinal), "Missing or wrong content reference type");
				}
				content.Add(p.Key, list);
			}
			var defaults = Object(o["defaults"], "mapDirectory faction"); var map = Text(defaults["mapDirectory"]);
			Require(content["mapDirectories"].Contains(map), "Default map not declared");
			var preview = o.TryGetValue("preview", out var pv) ? Text(pv) : null;
			if (preview != null) Require(preview == "preview.png" && files.Contains(preview), "Invalid preview");
			return new ModPackage { Id = id, Version = version, Author = Text(o["author"], 1, 128), Name = Localized(o["name"], 1, 80), Description = Localized(o["description"], 0, 2000), Modes = modes, Redistribution = distribution, EngineContract = contract, Capabilities = capabilities, ResourceSets = resources, Content = new ReadOnlyDictionary<string, IReadOnlyList<string>>(content), DefaultMapDirectory = map, DefaultFaction = Text(defaults["faction"]), Preview = preview };
		}
		internal static void Provenance(Stream stream, HashSet<string> files, CancellationToken cancellation)
		{
			var found = new HashSet<string>(StringComparer.Ordinal);
			var expected = new HashSet<string>(files.Where(x => x.StartsWith("content/", StringComparison.Ordinal) || x == "preview.png"), StringComparer.Ordinal);
			foreach (var bytes in ProvenanceRecords(stream, cancellation))
			{
				using var doc = Json(bytes);
				var o = Object(doc.RootElement, "path origin author license source"); var path = Text(o["path"]);
				Require(expected.Contains(path) && found.Add(path), "Unknown or duplicate provenance path");
				Require(new[] { "original", "openra-original", "licensed-third-party" }.Contains(Text(o["origin"])), "Unknown provenance origin");
				Text(o["author"], 1, 2000); Text(o["license"], 1, 2000); Text(o["source"], 1, 8000);
			}
			Require(found.SetEquals(expected), "Missing provenance declaration");
		}
		// Read one provenance record at a time; never materialize a potentially 512 MiB metadata file.
		static IEnumerable<byte[]> ProvenanceRecords(Stream stream, CancellationToken cancellation)
		{
			using (stream)
			using (var reader = new StreamReader(stream, new UTF8Encoding(false, true), false, 4096))
			{
				int consumed = 0;
				int ReadChar() { if ((++consumed & 4095) == 0) cancellation.ThrowIfCancellationRequested(); return reader.Read(); }
				int Next() { int c; do { c = ReadChar(); } while (c == 32 || c == 9 || c == 10 || c == 13); return c; }
				Require(Next() == '[', "Provenance must be array");
				var next = Next(); var count = 0;
				while (next != ']')
				{
					Require(next == '{' && ++count <= MaxEntries, "Invalid provenance record");
					var record = new StringBuilder("{"); var depth = 1; var quoted = false; var escaped = false; var whitespace = false;
					while (depth > 0)
					{
						var value = ReadChar(); Require(value >= 0, "Truncated provenance"); var c = (char)value;
						if (!quoted && (c == ' ' || c == '\t' || c == '\r' || c == '\n')) { if (!whitespace) record.Append(' '); whitespace = true; continue; }
						whitespace = false; record.Append(c); Require(record.Length <= 128 * 1024, "Provenance record exceeds text limits");
						if (quoted) { if (escaped) escaped = false; else if (c == '\\') escaped = true; else if (c == '"') quoted = false; }
						else if (c == '"') quoted = true;
						else if (c == '{' || c == '[') depth++;
						else if (c == '}' || c == ']') depth--;
					}
					yield return Encoding.UTF8.GetBytes(record.ToString());
					next = Next(); if (next == ']') break; Require(next == ',', "Invalid provenance separator"); next = Next(); Require(next != ']', "Trailing provenance comma");
				}
				Require(Next() == -1, "Trailing provenance content");
			}
		}
		internal static void FileType(string path)
		{
			if (new[] { "manifest.json", "files.json", "LICENSE.txt", "provenance.json", "preview.png" }.Contains(path)) return;
			Require(path.StartsWith("content/", StringComparison.Ordinal), "Unexpected root file");
			var ext = System.IO.Path.GetExtension(path);
			Require(new[] { ".yaml", ".ftl", ".png", ".shp", ".vxl", ".hva", ".pal", ".wav", ".ogg", ".aud" }.Contains(ext) || (ext == ".bin" && path.EndsWith("/map.bin", StringComparison.Ordinal)), "Disallowed file type");
		}
	}
}

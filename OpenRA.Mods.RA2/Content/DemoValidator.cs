using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;

namespace OpenRA.Mods.RA2.Content
{
	public static class DemoValidator
	{
		public const int MaxArchiveBytes = 2 * 1024 * 1024;
		public const int MaxExpandedBytes = 8 * 1024 * 1024;
		public const int MaxEntryBytes = 2 * 1024 * 1024;
		public const int MaxJsonBytes = 64 * 1024;
		internal const string PackageId = "com.nukehour.demo";
		internal static readonly string[] Paths =
		{
			"manifest.json", "data/demo.json", "maps/demo_map.json", "textures/background.png", "textures/player.png",
			"textures/target.png", "audio/click.wav", "audio/complete.wav", "README.txt",
		};

		internal sealed class ValidatedPackage
		{
			public Dictionary<string, byte[]> Files { get; }
			public Dictionary<string, string> Hashes { get; }
			public string ContentHash { get; }
			public double[] Map { get; }
			public ValidatedPackage(Dictionary<string, byte[]> files, Dictionary<string, string> hashes, string contentHash, double[] map)
			{ Files = files; Hashes = hashes; ContentHash = contentHash; Map = map; }
			public GameProfile Profile(string root) => new(root, PackageId, "Nuke Hour Demo", "nukehour-demo", "data/demo.json", ContentHash);
		}

		static InvalidDataException Invalid(string reason) => new("Demo package: " + reason);
		internal static string Hash(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();

		internal static void EnsureNoLinks(string path)
		{
			var full = Path.GetFullPath(path);
			if ((File.Exists(full) || Directory.Exists(full)) && (File.GetAttributes(full) & FileAttributes.ReparsePoint) != 0)
				throw Invalid("Symbolic links are not accepted.");
		}

		internal static ValidatedPackage ReadArchive(string path, CancellationToken token, Action<string> phase = null)
		{
			EnsureNoLinks(path); token.ThrowIfCancellationRequested();
			if (!File.Exists(path) || new FileInfo(path).Length > MaxArchiveBytes) throw Invalid("Archive exceeds the 2 MiB limit or is missing.");
			var bytes = ReadBounded(File.OpenRead(path), MaxArchiveBytes, token);
			ValidateZipHeaders(bytes);
			phase?.Invoke("Extracting"); token.ThrowIfCancellationRequested();
			using var memory = new MemoryStream(bytes, false);
			using var zip = new ZipArchive(memory, ZipArchiveMode.Read);
			if (zip.Entries.Count != Paths.Length) throw Invalid("Exactly nine files are required.");
			var files = new Dictionary<string, byte[]>(StringComparer.Ordinal);
			var collision = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
			long total = 0;
			foreach (var entry in zip.Entries)
			{
				token.ThrowIfCancellationRequested();
				var name = entry.FullName;
				if (!name.StartsWith("NukeHourDemo/", StringComparison.Ordinal) || name.Contains('\\') || name.Contains(':') ||
					name.Split('/').Any(part => part.Length == 0 || part == "." || part == "..") || !collision.Add(name))
					throw Invalid("Unsafe, duplicate, or case-colliding file name.");
				var relative = name.Substring("NukeHourDemo/".Length);
				if (!Paths.Contains(relative, StringComparer.Ordinal)) throw Invalid("Unexpected file: " + relative);
				var unixType = (entry.ExternalAttributes >> 16) & 0xf000;
				if ((unixType != 0 && unixType != 0x8000) || (entry.ExternalAttributes & 0x10) != 0) throw Invalid("Only regular files are accepted.");
				var maximum = relative.EndsWith(".json", StringComparison.Ordinal) ? MaxJsonBytes : MaxEntryBytes;
				if (entry.Length < 1 || entry.Length > maximum || (total += entry.Length) > MaxExpandedBytes) throw Invalid("Expanded data exceeds its limit.");
				var payload = ReadBounded(entry.Open(), maximum, token);
				if (payload.Length != entry.Length) throw Invalid("Expanded length does not match archive metadata.");
				files.Add(relative, payload);
			}
			phase?.Invoke("Detecting"); token.ThrowIfCancellationRequested();
			phase?.Invoke("Validating"); token.ThrowIfCancellationRequested();
			return ValidateFiles(files);
		}

		internal static byte[] ReadBounded(Stream input, int maximum, CancellationToken token)
		{
			using (input)
			using (var output = new MemoryStream())
			{
				var buffer = new byte[16384]; int read;
				while ((read = input.Read(buffer, 0, Math.Min(buffer.Length, maximum + 1 - (int)output.Length))) > 0)
				{
					token.ThrowIfCancellationRequested(); output.Write(buffer, 0, read);
					if (output.Length > maximum) throw Invalid("Actual data exceeds its limit.");
				}
				token.ThrowIfCancellationRequested(); return output.ToArray();
			}
		}

		static ushort U16(byte[] bytes, int offset) => (ushort)(bytes[offset] | bytes[offset + 1] << 8);
		static uint U32(byte[] bytes, int offset) => (uint)(bytes[offset] | bytes[offset + 1] << 8 | bytes[offset + 2] << 16 | bytes[offset + 3] << 24);

		// Check flags ourselves: ZipArchive does not expose encryption flags.
		static void ValidateZipHeaders(byte[] bytes)
		{
			var end = -1;
			for (var i = bytes.Length - 22; i >= Math.Max(0, bytes.Length - 65557); i--)
				if (U32(bytes, i) == 0x06054b50 && i + 22 + U16(bytes, i + 20) == bytes.Length) { end = i; break; }
			if (end < 0 || U16(bytes, end + 4) != 0 || U16(bytes, end + 6) != 0 ||
				U16(bytes, end + 8) != Paths.Length || U16(bytes, end + 10) != Paths.Length) throw Invalid("Invalid ZIP directory or file count.");
			var offsetValue = U32(bytes, end + 16); var size = U32(bytes, end + 12);
			if (offsetValue > end || size != end - offsetValue) throw Invalid("Invalid ZIP directory bounds.");
			var offset = (int)offsetValue;
			for (var i = 0; i < Paths.Length; i++)
			{
				if (offset > end - 46 || U32(bytes, offset) != 0x02014b50 || (U16(bytes, offset + 8) & 0x2041) != 0)
					throw Invalid("Encrypted or invalid ZIP entry.");
				var localValue = U32(bytes, offset + 42);
				if (localValue > offsetValue || localValue > bytes.Length - 30) throw Invalid("Invalid ZIP local entry.");
				var local = (int)localValue;
				if (U32(bytes, local) != 0x04034b50 || U16(bytes, local + 6) != U16(bytes, offset + 8)) throw Invalid("Invalid ZIP local flags.");
				var nameLength = U16(bytes, offset + 28); var localNameLength = U16(bytes, local + 26);
				var localExtraLength = U16(bytes, local + 28); var method = U16(bytes, offset + 10);
				if (nameLength != localNameLength || offset + 46 + nameLength > end || local + 30 + localNameLength + localExtraLength > offsetValue ||
					(method != 0 && method != 8) || U16(bytes, local + 8) != method ||
					!bytes.AsSpan(local + 30, localNameLength).SequenceEqual(bytes.AsSpan(offset + 46, nameLength)))
					throw Invalid("ZIP local filename or method does not match directory.");
				offset += 46 + U16(bytes, offset + 28) + U16(bytes, offset + 30) + U16(bytes, offset + 32);
				if (offset > end) throw Invalid("ZIP entry exceeds directory.");
			}
			if (offset != end) throw Invalid("Unexpected ZIP directory data.");
		}

		public static GameProfile ValidateInstalled(string root) => ReadInstalled(root).Profile(root);

		internal static ValidatedPackage ReadInstalled(string root)
		{
			EnsureNoLinks(root);
			if (!Directory.Exists(root)) throw Invalid("Installation is missing.");
			var expectedDirectories = new HashSet<string>(new[] { "data", "maps", "textures", "audio" }, StringComparer.Ordinal);
			foreach (var entry in Directory.EnumerateFileSystemEntries(root))
			{
				EnsureNoLinks(entry);
				if (Directory.Exists(entry) && !expectedDirectories.Contains(Path.GetFileName(entry))) throw Invalid("Unexpected installed directory.");
			}
			var files = new Dictionary<string, byte[]>(StringComparer.Ordinal);
			byte[] receipt = null;
			foreach (var directory in expectedDirectories.Select(name => Path.Combine(root, name)))
			{
				if (!Directory.Exists(directory)) throw Invalid("An installed asset directory is missing.");
				foreach (var entry in Directory.EnumerateFileSystemEntries(directory))
				{
					EnsureNoLinks(entry);
					if (Directory.Exists(entry)) throw Invalid("Unexpected installed directory.");
				}
			}
			long total = 0;
			foreach (var path in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories))
			{
				EnsureNoLinks(path);
				var relative = Path.GetRelativePath(root, path).Replace(Path.DirectorySeparatorChar, '/');
				if (relative == ".profile.json")
				{
					receipt = ReadBounded(File.OpenRead(path), 4096, CancellationToken.None); continue;
				}
				if (!Paths.Contains(relative, StringComparer.Ordinal)) throw Invalid("Unexpected installed file.");
				var maximum = relative.EndsWith(".json", StringComparison.Ordinal) ? MaxJsonBytes : MaxEntryBytes;
				if (new FileInfo(path).Length > maximum) throw Invalid("Installed file exceeds its limit.");
				var bytes = ReadBounded(File.OpenRead(path), maximum, CancellationToken.None);
				if ((total += bytes.Length) > MaxExpandedBytes) throw Invalid("Installed content exceeds its limit.");
				files.Add(relative, bytes);
			}
			var validated = ValidateFiles(files);
			if (receipt == null) throw Invalid("Installed profile receipt is missing.");
			using var descriptor = Json(receipt); var profile = descriptor.RootElement;
			Schema(profile, "packageId", "title", "runtime", "entryPoint", "contentHash");
			String(profile, "packageId", PackageId); String(profile, "title", "Nuke Hour Demo");
			String(profile, "runtime", "nukehour-demo"); String(profile, "entryPoint", "data/demo.json");
			String(profile, "contentHash", validated.ContentHash);
			return validated;
		}

		internal static byte[] ProfileReceipt(ValidatedPackage validated) => JsonSerializer.SerializeToUtf8Bytes(new
		{
			packageId = PackageId, title = "Nuke Hour Demo", runtime = "nukehour-demo", entryPoint = "data/demo.json", contentHash = validated.ContentHash,
		});

		static JsonDocument Json(byte[] data)
		{
			if (data.Length > MaxJsonBytes) throw Invalid("JSON exceeds its limit.");
			try { return JsonDocument.Parse(data, new JsonDocumentOptions { MaxDepth = 8 }); }
			catch (JsonException e) { throw Invalid("Malformed JSON: " + e.Message); }
		}

		static void Schema(JsonElement element, params string[] names)
		{
			if (element.ValueKind != JsonValueKind.Object) throw Invalid("JSON object required.");
			var seen = new HashSet<string>(StringComparer.Ordinal);
			foreach (var property in element.EnumerateObject())
				if (!names.Contains(property.Name, StringComparer.Ordinal) || !seen.Add(property.Name)) throw Invalid("Unknown or duplicate JSON field.");
			if (seen.Count != names.Length) throw Invalid("Required JSON field is missing.");
		}

		static void String(JsonElement element, string name, string value)
		{
			var property = element.GetProperty(name);
			if (property.ValueKind != JsonValueKind.String || property.GetString() != value) throw Invalid("Unsupported " + name + ".");
		}

		static void Number(JsonElement element, string name, double value)
		{
			var property = element.GetProperty(name);
			if (property.ValueKind != JsonValueKind.Number || !property.TryGetDouble(out var number) || !double.IsFinite(number) || number != value)
				throw Invalid("Invalid " + name + ".");
		}

		static ValidatedPackage ValidateFiles(Dictionary<string, byte[]> files)
		{
			if (files.Count != Paths.Length || Paths.Any(path => !files.ContainsKey(path))) throw Invalid("Required asset is missing.");
			using var manifest = Json(files["manifest.json"]); var root = manifest.RootElement;
			Schema(root, "formatVersion", "packageId", "title", "version", "runtime", "contentType", "publisher", "commercialGameAssets", "requiresLicense", "entryPoint", "files");
			Number(root, "formatVersion", 1); String(root, "packageId", PackageId); String(root, "title", "Nuke Hour Demo");
			String(root, "version", "1.0"); String(root, "runtime", "nukehour-demo"); String(root, "contentType", "first-party-demo");
			String(root, "publisher", "Nuke Hour"); String(root, "entryPoint", "data/demo.json");
			if (root.GetProperty("commercialGameAssets").ValueKind != JsonValueKind.False || root.GetProperty("requiresLicense").ValueKind != JsonValueKind.False)
				throw Invalid("Demo licensing policy is invalid.");
			foreach (var payload in files.Values)
			{
				if (payload.Length < 4) continue;
				var magic = (uint)(payload[0] << 24 | payload[1] << 16 | payload[2] << 8 | payload[3]);
				if ((payload[0] == 'M' && payload[1] == 'Z') || magic == 0x7f454c46 || magic == 0xcafebabe ||
					magic == 0xbebafeca || magic == 0xfeedface || magic == 0xcefaedfe || magic == 0xfeedfacf || magic == 0xcffaedfe)
					throw Invalid("Executable payload is not accepted.");
			}
			var hashes = files.ToDictionary(item => item.Key, item => Hash(item.Value), StringComparer.Ordinal);
			var declared = root.GetProperty("files"); Schema(declared, Paths.Skip(1).ToArray());
			foreach (var path in Paths.Skip(1)) String(declared, path, hashes[path]);
			using var data = Json(files["data/demo.json"]); var references = data.RootElement;
			Schema(references, "map", "background", "player", "target", "clickAudio", "completeAudio");
			String(references, "map", "maps/demo_map.json"); String(references, "background", "textures/background.png");
			String(references, "player", "textures/player.png"); String(references, "target", "textures/target.png");
			String(references, "clickAudio", "audio/click.wav"); String(references, "completeAudio", "audio/complete.wav");
			using var map = Json(files["maps/demo_map.json"]); var m = map.RootElement;
			Schema(m, "width", "height", "startX", "startY", "targetX", "targetY", "targetRadius", "speed");
			var mapValues = new double[8];
			var mapKeys = new[] { "width", "height", "startX", "startY", "targetX", "targetY", "targetRadius", "speed" };
			for (var i = 0; i < mapKeys.Length; i++)
			{
				var property = m.GetProperty(mapKeys[i]);
				if (property.ValueKind != JsonValueKind.Number || !property.TryGetDouble(out mapValues[i]) || !double.IsFinite(mapValues[i]))
					throw Invalid("Map values must be finite numbers.");
			}
			if (!m.GetProperty("width").TryGetInt32(out var mapWidth) || !m.GetProperty("height").TryGetInt32(out var mapHeight))
				throw Invalid("Map dimensions must use integer JSON tokens.");
			if (mapWidth < 64 || mapWidth > 1024 || mapHeight < 64 || mapHeight > 1024 ||
				mapValues[2] < 0 || mapValues[2] > mapValues[0] || mapValues[3] < 0 || mapValues[3] > mapValues[1] ||
				mapValues[4] < 0 || mapValues[4] > mapValues[0] || mapValues[5] < 0 || mapValues[5] > mapValues[1] ||
				mapValues[6] < 1 || mapValues[6] > Math.Min(mapValues[0], mapValues[1]) / 4 || mapValues[7] < 1 || mapValues[7] > 1000)
				throw Invalid("Map values exceed their bounds.");
			var startDistanceX = mapValues[2] - mapValues[4]; var startDistanceY = mapValues[3] - mapValues[5];
			if (startDistanceX * startDistanceX + startDistanceY * startDistanceY <= mapValues[6] * mapValues[6])
				throw Invalid("Map starting position must be outside the target radius.");
			foreach (var path in Paths.Where(path => path.EndsWith(".png", StringComparison.Ordinal))) DemoAssetValidator.ValidatePng(files[path]);
			foreach (var path in Paths.Where(path => path.EndsWith(".wav", StringComparison.Ordinal))) DemoAssetValidator.ValidateWav(files[path]);
			try
			{
				var readme = new UTF8Encoding(false, true).GetString(files["README.txt"]);
				if (readme.Length == 0 || readme.Any(c => c == '\0')) throw Invalid("Invalid README text.");
			}
			catch (DecoderFallbackException) { throw Invalid("Invalid README encoding."); }
			var identity = string.Join("\n", hashes.OrderBy(item => item.Key, StringComparer.Ordinal).Select(item => item.Key + ":" + item.Value));
			return new ValidatedPackage(files, hashes, Hash(Encoding.UTF8.GetBytes(identity)), mapValues);
		}
	}
}

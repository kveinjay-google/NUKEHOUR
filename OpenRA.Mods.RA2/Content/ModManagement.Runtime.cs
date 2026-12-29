using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using OpenRA.Mods.Common.FileFormats;

namespace OpenRA.Mods.RA2.Content
{
	public sealed class LegacyModRuntimeOverlay : IRuntimeMapOverlay, IRoomMapValidator
	{
		public void ValidateRoomMap(ModData modData, string path)
		{
			ThirdPartyMapAdmission.ValidatePackageStructure(path, converted: true);
			using var input = File.OpenRead(path);
			if (!modData.ModFiles.TryParsePackage(input, path, out var package))
				throw new InvalidDataException("Map package could not be opened.");
			// Room admission validates rules and geometry without client graphics resources.
			using var map = Map.LoadPreview(modData, package);
			if (map.RequiresMod != "ra2" || !map.Visibility.HasFlag(MapVisibility.Lobby) || map.InvalidCustomRules)
				throw new InvalidDataException("Map is not compatible with this room.", map.InvalidCustomRulesException);
			LegacyMapCompatibilityProfile.ValidateMap(map, modData.RuntimeMapOverlay?.Fingerprint);
		}

		readonly List<byte[]> rules = new();
		ModManagement manager;
		ManagedMod selected;
		string selectedContentDirectory;
		bool disabled;
		IReadOnlyList<string> preparedMapDirectories;
		RepublicContentResources republicResources;
		public bool IsRepublicMode { get; private set; }
		public string ModeId => disabled || selected == null ? null : IsRepublicMode ? "republic" : "legacy";
		public string SelectedModId => disabled ? null : selected?.Id;
		public string Fingerprint { get; private set; }
		public MiniYaml PreviewRules { get; private set; }
		public void Initialize(ModData modData, string directory)
		{
			// A classic launch must not apply or deactivate the user's saved overlay.
			if (modData?.Manifest?.IsClassicYuri == true || !Directory.Exists(directory)) return;
			manager = new ModManagement(directory);
			var active = manager.Active;
			selected = active;
			if (active == null) return;
			if (active.Rules == null || active.Rules.Length == 0 || active.Rules.Length > 32) throw new InvalidDataException("Active Mod has no valid bounded rules inventory.");
			selectedContentDirectory = manager.ContentDirectory(active.Id);
			var content = Path.GetFullPath(selectedContentDirectory) + Path.DirectorySeparatorChar;
			long total = 0;
			using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
			hash.AppendData(Encoding.UTF8.GetBytes("legacy-mod-adapter-v13\0" + active.Fingerprint + "\0"));
			foreach (var path in active.Rules)
			{
				var full = manager.ResolveContentFile(active.Id, path);
				if (!full.StartsWith(content, StringComparison.Ordinal) || (File.GetAttributes(full) & FileAttributes.ReparsePoint) != 0) throw new InvalidDataException("Unsafe active Mod rules path.");
				var length = new FileInfo(full).Length;
				if (length > 4 * 1024 * 1024 || (total += length) > 16 * 1024 * 1024) throw new InvalidDataException("Active Mod rules exceed snapshot limits.");
				var bytes = File.ReadAllBytes(full);
				rules.Add(bytes);
				hash.AppendData(Encoding.UTF8.GetBytes(bytes.Length + "\0"));
				hash.AppendData(bytes);
			}
			Fingerprint = Convert.ToHexString(hash.GetHashAndReset()).ToLowerInvariant();
			foreach (var bytes in rules)
			{
				using var stream = new MemoryStream(bytes, false);
				var source = new IniFile(stream);
				IsRepublicMode |= ModManagement.IsRepublicRules(source);
				PreviewRules ??= ModManagement.RepublicPreviewRules(source);
			}
			foreach (var bytes in rules)
			{
				using var input = new MemoryStream(bytes, false);
				var source = new IniFile(input);
				if (!RepublicModeProfile.IsFullSource(source)) continue;
				IsRepublicMode = true;
				PreviewRules = ModManagement.RepublicPreviewRules(source);
				if (modData != null) republicResources = new RepublicContentResources(modData, selectedContentDirectory, source);
				PreviewRules = RepublicModeProfile.Preview(source, republicResources);
				break;
			}
		}
		public IReadOnlyList<string> PrepareMapDirectories(ModData modData)
		{
			if (disabled || selected == null || selected.Maps.Length == 0) return Array.Empty<string>();
			if (preparedMapDirectories != null) return preparedMapDirectories;
			var profile = Path.Combine(manager.ContentDirectory(selected.Id), "profiles", Fingerprint);
			Directory.CreateDirectory(profile);
			var candidates = new List<string>();
			var temporary = new List<string>();
			try
			{
				foreach (var map in selected.Maps)
				{
					var path = manager.ResolveContentFile(selected.Id, map);
					if (new FileInfo(path).Length > ThirdPartyMapImporter.MaximumSourceBytes) throw new InvalidDataException("Mod map exceeds 64 MiB source limit.");
					if (Path.GetExtension(path).Equals(".mmx", StringComparison.OrdinalIgnoreCase))
					{
						var normalized = Path.Combine(profile, "source-" + Guid.NewGuid().ToString("N") + ".mpr");
						File.Copy(path, normalized, true); temporary.Add(normalized); path = normalized;
					}
					candidates.Add(path);
				}
				ThirdPartyMapImporter.Stage(candidates, profile, refreshAccepted: false);
				ThirdPartyMapImporter.ProcessPending(modData, profile, retailSupportPath: Platform.SupportDir);
				var directory = Path.Combine(profile, "maps", "ra2", "nukehour-storage-v1");
				return preparedMapDirectories = Directory.Exists(directory) && !disabled ? new[] { directory } : Array.Empty<string>();
			}
			catch (Exception e) when (ThirdPartyMapImporter.Recoverable(e))
			{
				Log.Write("debug", "Imported Mod maps remain pending: " + e.Message);
				return preparedMapDirectories = Array.Empty<string>();
			}
			finally { foreach (var path in temporary) if (File.Exists(path)) File.Delete(path); }
		}
		public void ReportFailure(Exception exception)
		{
			disabled = true;
			republicResources?.Unmount();
			IsRepublicMode = false;
			if (manager == null) return;
			try
			{
				var message = "Disabled after compatibility validation failure: " + exception.Message;
				if (message.Length > 2048) message = message[..2048];
				if (selected != null) File.WriteAllText(Path.Combine(selectedContentDirectory ?? manager.ContentDirectory(selected.Id), "runtime-error.txt"), message);
			}
			catch (Exception reportError) when (ThirdPartyMapImporter.Recoverable(reportError)) { Log.Write("debug", "Unable to persist imported Mod error: " + reportError.Message); }
			try { if (manager.Active?.Id == selected?.Id) manager.Deactivate(); }
			catch (Exception selectionError) when (ThirdPartyMapImporter.Recoverable(selectionError)) { Log.Write("debug", "Unable to deactivate failed Mod: " + selectionError.Message); }
		}
		public void Apply(Map map)
		{
			if (disabled) throw new InvalidDataException("Imported Mod was disabled after a compatibility failure. Restart to restore base gameplay.");
			var reports = new List<string>();
			foreach (var bytes in rules)
			{
				using var stream = new MemoryStream(bytes, false);
				var source = new IniFile(stream);
				reports.AddRange(ModManagement.ApplyRulesToMap(map, source, republicResources));
			}
			if (selected != null) PersistReport(reports);
		}
		void PersistReport(IReadOnlyList<string> reports)
		{
			string temporary = null;
			try
			{
				var entries = reports.Where(r => r.Contains("Republic mode:") || r.Contains("Experimental Republic") || r.Contains("created playable actor") || r.Contains("Adaptation limits")).Concat(reports.Where(r => r.Contains("compatibility") || r.Contains("兼容回退") || r.Contains("adapt") || r.Contains("unavailable"))).Concat(reports).Distinct().Take(64).Select(r => r.Length > 512 ? r[..512] : r).ToArray();
				var report = JsonSerializer.Serialize(new { Fingerprint, Count = reports.Count, Entries = entries });
				var path = Path.Combine(selectedContentDirectory, "compatibility-" + Fingerprint + ".json");
				temporary = path + ".tmp-" + Guid.NewGuid().ToString("N");
				File.WriteAllText(temporary, report); File.Move(temporary, path, true);
			}
			catch (Exception e) when (ThirdPartyMapImporter.Recoverable(e)) { Log.Write("debug", "Mod conversion report could not be persisted: " + e.Message); }
			finally { try { if (temporary != null && File.Exists(temporary)) File.Delete(temporary); } catch (Exception e) when (ThirdPartyMapImporter.Recoverable(e)) { Log.Write("debug", e.Message); } }

		}
	}

	public sealed partial class ModManagement
	{
		public static IReadOnlyList<string> ApplyRulesToMap(Map map, IniFile source, RepublicContentResources resources = null)
		{
			if (RepublicModeProfile.IsFullSource(source)) return RepublicModeProfile.Apply(map, source, resources);
			var report = new List<string>(LegacyMapRuleCompatibility.Apply(map, source, Array.Empty<string>()));
			report.AddRange(AddRepublicOverlay(map, source));
			return report;
		}
	}
}

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using OpenRA.Mods.Common.FileFormats;
using OpenRA.GameRules;

namespace OpenRA.Mods.RA2.Content
{
	public static class RepublicSoundProfile
	{
		public static MiniYaml WeaponSounds(MiniYaml weapons, IniFile rules, IniFile sounds, Func<string, bool> exists = null)
		{
			if (weapons == null) return null;
			return new MiniYaml(weapons.Value, weapons.Nodes.Select(weapon =>
			{
				var id = weapon.Key.StartsWith("legacy-custom-", StringComparison.Ordinal) ? weapon.Key[14..] : weapon.Key;
				var clips = Resolve(sounds, RepublicModeProfile.Value(rules.GetSection(id, true), "Report"), exists);
				if (clips == null) return weapon;
				var fields = weapon.Value.Nodes.Where(n => n.Key != "Report").Append(new MiniYamlNode("Report", string.Join(", ", clips)));
				return weapon.WithValue(new MiniYaml(weapon.Value.Value, fields));
			}));
		}

		public static MiniYaml VoiceDefinition(IniFile sounds, IniSection unit, SoundInfo fallback = null, Func<string, bool> exists = null)
		{
			var phrases = fallback?.Voices.ToDictionary(p => p.Key, p => p.Value) ?? new Dictionary<string, string[]>();
			var overrides = 0;
			foreach (var pair in new Dictionary<string, string> { ["VoiceSelect"] = "Select", ["VoiceMove"] = "Move", ["VoiceAttack"] = "Attack", ["VoiceSpecialAttack"] = "Action", ["VoiceFeedback"] = "Feedback", ["VoiceDie"] = "Die" })
			{
				var clips = Resolve(sounds, RepublicModeProfile.Value(unit, pair.Key), exists);
				if (clips != null) { phrases[pair.Value] = clips; overrides++; }
			}
			if (overrides == 0) return null;
			MiniYamlNode Dictionary(string name, Dictionary<string, string[]> values) => new(name, new MiniYaml(null, values.Select(p => new MiniYamlNode(p.Key, string.Join(", ", p.Value)))));
			return new MiniYaml(null, new[] {
				new MiniYamlNode("UseExplicitFilenames", "True"),
				new MiniYamlNode("DefaultVariant", fallback?.DefaultVariant ?? ""),
				new MiniYamlNode("DefaultPrefix", fallback?.DefaultPrefix ?? ""),
				Dictionary("Variants", fallback?.Variants ?? new Dictionary<string, string[]>()),
				Dictionary("Prefixes", fallback?.Prefixes ?? new Dictionary<string, string[]>()),
				new MiniYamlNode("DisableVariants", string.Join(", ", fallback?.DisableVariants ?? new HashSet<string>())),
				new MiniYamlNode("DisablePrefixes", string.Join(", ", fallback?.DisablePrefixes ?? new HashSet<string>())),
				Dictionary("Voices", phrases) });
		}

		public static string[] Resolve(IniFile sounds, string names, Func<string, bool> exists = null)
		{
			if (names == null) return null;
			var clips = new List<string>();
			foreach (var name in names.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
			{
				var samples = RepublicModeProfile.Value(sounds.GetSection(name, true), "Sounds");
				if (samples == null) return null;
				foreach (var sample in samples.Split(new[] { ',', ' ', '\t' }, StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
				{
					var stem = sample.TrimStart('$');
					if (!LegacyMapRuleCompatibility.IsCandidateSection(stem) || clips.Count >= 64) throw new InvalidDataException("Invalid bounded Mod sound sample list: " + stem);
					clips.Add(stem.ToLowerInvariant() + ".wav");
				}
			}
			var result = clips.Distinct().ToArray();
			return exists != null && result.Any(clip => !exists(clip)) ? null : result;
		}
	}
}

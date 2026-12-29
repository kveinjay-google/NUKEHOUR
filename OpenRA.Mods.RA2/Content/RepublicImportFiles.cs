using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using OpenRA.Mods.Common.FileFormats;

namespace OpenRA.Mods.RA2.Content
{
	internal static class RepublicImportFiles
	{
		// Republic's executable data comes from these named overrides. Base game
		// archives are supplied by the existing retail import, independently.
		internal static readonly HashSet<string> Metadata = new(StringComparer.OrdinalIgnoreCase)
		{
			"expand01.mix", "ecache01.mix", "language.mix",
			"rules.ini", "rulesmd.ini", "art.ini", "artmd.ini", "sound.ini", "soundmd.ini", "ra2.csf"
		};

		internal static HashSet<string> ReferencedAssets(string directory)
		{
			var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
			var extensions = new[] { ".shp", ".vxl", ".hva", "tur.vxl", "tur.hva", "barl.vxl", "barl.hva", ".pal", "tem.pal", "sno.pal", "urb.pal", "des.pal", "lun.pal", "ubn.pal", ".aud", ".wav", ".png" };
			foreach (var path in Directory.EnumerateFiles(directory, "*.ini", SearchOption.AllDirectories))
			{
				if (new FileInfo(path).Length > 4 * 1024 * 1024) throw new InvalidDataException("Republic metadata exceeds 4 MiB.");
				using var stream = File.OpenRead(path);
				var ini = new IniFile(stream);
				foreach (var section in ini.Sections)
				{
					foreach (var value in section.Select(p => p.Value).Prepend(section.Name))
						foreach (var token in value.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
						{
							var stem = token.TrimStart('$');
							if (Path.HasExtension(stem))
							{
								if (extensions.Contains(Path.GetExtension(stem), StringComparer.OrdinalIgnoreCase) &&
									LegacyMapRuleCompatibility.IsCandidateSection(Path.GetFileNameWithoutExtension(stem))) names.Add(stem);
								continue;
							}
							if (!LegacyMapRuleCompatibility.IsCandidateSection(stem)) continue;
							foreach (var extension in extensions) names.Add(stem + extension);
							if (names.Count > 131072) throw new InvalidDataException("Republic dependency inventory exceeds 131072 entries.");
						}
				}
			}
			// Sound overrides use an indexed bag when present.
			names.Add("audio.bag");
			names.Add("audio.idx");
			if (names.Count > 131072) throw new InvalidDataException("Republic dependency inventory exceeds 131072 entries.");
			names.ExceptWith(Metadata);
			return names;
		}
	}
}

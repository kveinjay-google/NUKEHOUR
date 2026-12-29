using System;
using System.Globalization;
using System.IO;
using System.Linq;
using OpenRA.Graphics;
using OpenRA.Mods.Common.FileFormats;
namespace OpenRA.Mods.RA2.Content
{
 public static class LegacyMapPresentation
 {
  public static bool UsesExpansionMapRules(string sourceName, string theater) =>
   string.Equals(Path.GetExtension(sourceName), ".yrm", StringComparison.OrdinalIgnoreCase) ||
   theater?.Trim().ToUpperInvariant() is "NEWURBAN" or "LUNAR" or "DESERT";

  public static bool ReferencesExpansionMapActors(IniFile map, IniFile baseline, IniFile expansion)
  {
   foreach (var (placements, registration, typeField) in new[]
   {
    ("Structures", "BuildingTypes", 1), ("Units", "VehicleTypes", 1),
    ("Infantry", "InfantryTypes", 1), ("Aircraft", "AircraftTypes", 1),
    ("Terrain", "TerrainTypes", 0),
   })
   {
    var originalNames = baseline.GetSection(registration, true).Select(row => row.Value.Trim());
    var localNames = map.GetSection(registration, true).Select(row => row.Value.Trim());
    var expansionOnly = expansion.GetSection(registration, true).Select(row => row.Value.Trim())
     .Except(originalNames.Concat(localNames), StringComparer.OrdinalIgnoreCase)
     .Where(name => name.Length != 0).ToHashSet(StringComparer.OrdinalIgnoreCase);
    if (map.GetSection(placements, true).Any(row =>
     expansionOnly.Contains(row.Value.Split(',').ElementAtOrDefault(typeField)?.Trim())))
     return true;
   }

   return false;
  }

  public static (string Animation, int Radius) DropZoneSettings(IniFile map, IniFile rules)
  {
   // RA2 declares the animation in AudioVisual, while Yuri's Revenge declares it in General.
   static string AnimationSetting(IniFile source) =>
    source?.GetSection("AudioVisual", true).GetValue("DropZoneAnim", null)
    ?? source?.GetSection("General", true).GetValue("DropZoneAnim", null);

   static int? RevealRadius(IniFile source) =>
    int.TryParse(source?.GetSection("AudioVisual", true).GetValue("DropZoneRadius", null),
     NumberStyles.Integer, CultureInfo.InvariantCulture, out var radius) && radius >= 0 ? radius : null;

   return ((AnimationSetting(map) ?? AnimationSetting(rules) ?? "beacon").Trim().ToLowerInvariant(),
    RevealRadius(map) ?? RevealRadius(rules) ?? 4);
  }

  public static string AnimationName(IniFile rules, string reference, IniFile map = null)
  {
   if (!int.TryParse(reference, NumberStyles.Integer, CultureInfo.InvariantCulture, out var ordinal))
    return reference.ToLowerInvariant();
   return RegisteredAnimationName(rules, map, "Animations", ordinal);
  }

  internal static string VoxelAnimationName(IniFile rules, string reference, IniFile map) =>
   int.TryParse(reference, NumberStyles.Integer, CultureInfo.InvariantCulture, out var ordinal)
    ? RegisteredAnimationName(rules, map, "VoxelAnims", ordinal) : null;

  static string RegisteredAnimationName(IniFile rules, IniFile map, string section, int ordinal)
  {
   if (ordinal < 0 || ordinal > 4096)
    return null;

   // Registration is by name, so a map entry can reuse an editor key without replacing an existing slot.
   System.Collections.Generic.IEnumerable<string> Names(IniFile source) =>
    source == null ? Enumerable.Empty<string>() : source.GetSection(section, true)
     .Select(row => row.Value.Trim()).Where(name => name.Length != 0);

   return Names(rules).Concat(Names(map)).Distinct(StringComparer.OrdinalIgnoreCase)
    .ElementAtOrDefault(ordinal)?.ToLowerInvariant();
  }
  internal static string AnimationArtValue(IniFile map, IniFile art, string animation, string key, string fallback)
  {
   static string Lookup(IniFile source, string section, string field) =>
    source?.GetSection(section, true).FirstOrDefault(entry => entry.Key.Equals(field, StringComparison.OrdinalIgnoreCase)).Value;

   return Lookup(map, animation, key) ?? Lookup(art, animation, key) ?? fallback;
  }

  internal static int WaypointAnimationFrame(long elapsedFrames, int loopStart, int loopEnd, int? loopbacks)
  {
   if (elapsedFrames <= loopEnd)
    return (int)elapsedFrames;

   var loopLength = loopEnd - loopStart + 1;
   var repeatedFrames = (long?)loopbacks * loopLength;
   var afterFirstPass = elapsedFrames - loopEnd - 1;
   if (repeatedFrames.HasValue && afterFirstPass >= repeatedFrames.Value)
    return (int)(elapsedFrames - repeatedFrames.Value);

   return loopStart + (int)(afterFirstPass % loopLength);
  }

  internal static int WaypointAnimationFrameTicks(int rate) => Math.Max(1, 900 / rate);

  internal static string WaypointAnimationSound(IniFile map, IniFile art, string animation, string fallback)
  {
   string Cue(IniFile source) => AnimationArtValue(source, null, animation, "StartSound", null)
    ?? AnimationArtValue(source, null, animation, "Report", null);

   var cue = (Cue(map) ?? Cue(art) ?? fallback)?.Trim();
   return string.IsNullOrEmpty(cue) || cue.Equals("none", StringComparison.OrdinalIgnoreCase) ||
    cue.Equals("<none>", StringComparison.OrdinalIgnoreCase) ? null : cue;
  }

  internal static (string Expiry, string Trail) MeteorShowerEffects(IniFile map, IniFile art, string animation)
  {
   var small = animation.Equals("metsmall", StringComparison.OrdinalIgnoreCase);
   return (AnimationArtValue(map, art, animation, "ExpireAnim", small ? "TWLT100" : "TWLT070").Trim().ToLowerInvariant(),
    AnimationArtValue(map, art, animation, "TrailerAnim", small ? "METSTRAL" : "SMOKEY2").Trim().ToLowerInvariant());
  }

  internal static string MeteorDebrisName(IniFile map, IniFile art, string animation) =>
   AnimationArtValue(map, art, animation, "Spawns", "METDEBRI").Trim().ToLowerInvariant();

  internal static MiniYamlNode RegisteredAnimationSequence(string name, Func<string, ISpriteFrame[]> loadFrames, string image = null)
  {
   static bool IsSpriteName(string value) => !string.IsNullOrEmpty(value) && value.Length <= 32 &&
    value.All(c => c is >= 'a' and <= 'z' or >= '0' and <= '9' or '_');

   var sprite = image?.Trim().ToLowerInvariant() ?? name;
   if (!IsSpriteName(name) || !IsSpriteName(sprite))
    return null;

   var filename = sprite + ".shp";
   if (loadFrames(filename) is not { Length: > 0 })
    return null;

   return new MiniYamlNode(name, new MiniYaml(null, new[]
   {
    new MiniYamlNode("idle", new MiniYaml(null, new[]
    {
     new MiniYamlNode("Filename", filename),
     new MiniYamlNode("Length", "*"),
    })),
   }));
  }

  public static (string Image, string Sequence)? AnimationSequence(SequenceSet sequences, string animation)
  {
   if (animation != null && sequences.HasImage(animation) && sequences.HasSequence(animation, "idle"))
    return (animation, "idle");

   var effect = animation switch
   {
    "wccloud1" => "weathercloud1",
    "wccloud2" => "weathercloud2",
    "wccloud3" => "weathercloud3",
    "wclbolt1" => "weatherbolt1",
    "wclbolt2" => "weatherbolt2",
    "wclbolt3" => "weatherbolt3",
    "explolb" => "weatherboltexplosion",
    "explomed" => "medium_explosion",
    "twlt036" => "small_twlt",
    "twlt070" => "large_twlt",
    "twlt100" => "verylarge_twlt",
    _ => null,
   };
   return effect != null && sequences.HasImage("explosion") && sequences.HasSequence("explosion", effect)
    ? ("explosion", effect) : null;
  }
  public static (string Image, string Sequence)? DropZoneSequence(SequenceSet sequences, string animation) =>
   animation == "beacon"
    ? sequences.HasImage("beacon") && sequences.HasSequence("beacon", "drop-zone") ? ("beacon", "drop-zone") : null
    : AnimationSequence(sequences, animation);

  public static bool ThemeAvailable(IniFile themes, string reference, Func<string, bool> exists)
  {
   var stem = ThemeFile(themes, reference);
   return !string.IsNullOrWhiteSpace(stem) && (exists(stem + ".wav") || exists(stem + ".aud"));
  }
  public static string ThemeFile(IniFile themes,string reference)
  {
   var rows=themes.GetSection("Themes",true).ToArray();string key=reference;
   if(int.TryParse(reference,out var index))key=rows.FirstOrDefault(p=>p.Key==index.ToString(CultureInfo.InvariantCulture)).Value;
   var entry=themes.Sections.FirstOrDefault(s=>s.Name.Equals(key,StringComparison.OrdinalIgnoreCase));
   return entry?.GetValue("Sound",key)?.Trim().ToLowerInvariant();
  }
 }
}

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using OpenRA.Mods.Common.FileFormats;
using OpenRA.Mods.Common.Traits.Render;
using OpenRA.Mods.Cnc.Traits.Render;

namespace OpenRA.Mods.RA2.Content
{
	public static partial class RepublicModeProfile
	{
		internal static string HighDefinitionCameoPath(string actorName, string donorName, Func<string, bool> exists)
			=> ProductionCameoPath(actorName, donorName, "hd", exists);

		internal static string ProductionCameoPath(string actorName, string donorName, string style, Func<string, bool> exists)
		{
			var dedicated = $"uibits/production-cameos-additions/{actorName?.ToLowerInvariant()}.png";
			if ((string.Equals(actorName, "pla", StringComparison.OrdinalIgnoreCase) || string.Equals(actorName, "caarmr", StringComparison.OrdinalIgnoreCase)) && exists(dedicated))
				return dedicated;
			// The executable template resolves source Image overrides, including China LTNK -> HTNK.
			foreach (var name in new[] { donorName, actorName }.Where(n => !string.IsNullOrWhiteSpace(n)).Distinct(StringComparer.OrdinalIgnoreCase))
				foreach (var faction in new[] { "allies", "soviets", "yuri", "support" })
				{
					var classic = $"uibits/classic-remaster/{faction}/{name.ToLowerInvariant()}.png";
					if (exists(classic)) return classic;
				}
			var folder = style == "wide" ? "production-cameos-wide" : "production-cameos-hd";
			foreach (var name in new[] { actorName, donorName }.Where(n => !string.IsNullOrWhiteSpace(n)).Distinct(StringComparer.OrdinalIgnoreCase))
			{
				foreach (var faction in new[] { "allies", "soviets", "yuri", "support" })
				{
					var path = $"uibits/{folder}/{faction}/{name.ToLowerInvariant()}.png";
					if (exists(path)) return path;
					if (exists("content|" + path)) return "content|" + path;
				}
				var addition = $"uibits/production-cameos-additions/{name.ToLowerInvariant()}.png";
				if (exists(addition)) return addition;
			}
			return null;
		}

		static readonly Dictionary<string, string> AnimationNames = new(StringComparer.OrdinalIgnoreCase) {
			["Ready"] = "stand", ["Guard"] = "stand", ["Walk"] = "run", ["FireUp"] = "shoot", ["Prone"] = "prone-stand",
			["Crawl"] = "prone-run", ["FireProne"] = "prone-shoot", ["Down"] = "liedown", ["Up"] = "standup",
			["Deploy"] = "deploy", ["Undeploy"] = "undeploy", ["Deployed"] = "deployed", ["DeployedFire"] = "shoot-deployed",
			["Tread"] = "swim-stand", ["Swim"] = "swim-run", ["WetAttack"] = "swim-shoot",
			["WetIdle1"] = "swim-idle1", ["WetIdle2"] = "swim-idle2", ["WetDie1"] = "swim-die1", ["WetDie2"] = "swim-die2",
			["Idle1"] = "idle1", ["Idle2"] = "idle2", ["Die1"] = "die1", ["Die2"] = "die2", ["Paradrop"] = "paradrop", ["Cheer"] = "cheer" };
		static void ApplyPresentation(Map map, IniSection source, ActorInfo donor, string name, RepublicContentResources resources, Action<string, MiniYamlNode[]> set)
		{
			if (Value(source, "UIName") is string label && resources.Text?.TryResolve(label, out var title) == true) set("Tooltip", new[] { Field("Name", title) });
			if (name.Equals("PLA", StringComparison.OrdinalIgnoreCase) || name.Equals("CAARMR", StringComparison.OrdinalIgnoreCase))
				set("Buildable", new[] { Field("IconCaption", "republic-production-" + name.ToLowerInvariant()) });
			var voiceSet = donor.TraitInfoOrDefault<OpenRA.Mods.Common.Traits.VoicedInfo>()?.VoiceSet;
			var fallbackVoice = voiceSet != null && map.Rules.Voices.TryGetValue(voiceSet.ToLowerInvariant(), out var originalVoice) ? originalVoice : null;
			var voice = RepublicSoundProfile.VoiceDefinition(resources.Sounds, source, fallbackVoice, resources.Exists);
			if (voice != null)
			{
				var voiceId = ActorName(name) + "-voice";
				map.VoiceDefinitions = (map.VoiceDefinitions ?? new MiniYaml(null)).WithNodesAppended(new[] { new MiniYamlNode(voiceId, voice) });
				set("Voiced", new[] { Field("VoiceSet", voiceId) });
			}
			var image = (Value(source, "Image") ?? name).ToLowerInvariant();
			if (!LegacyMapRuleCompatibility.IsCandidateSection(image)) throw new System.IO.InvalidDataException("Unsafe Republic image identifier.");
			var art = resources.Art.GetSection(image, true);
			var own = ActorName(name);
			var sprites = donor.TraitInfoOrDefault<RenderSpritesInfo>();
			if (sprites != null)
			{
				var baseline = sprites.GetImage(donor, "cuba");
				var nodes = new List<MiniYamlNode> { Field("Inherits", baseline) };
				if (Value(art, "Sequence") is string sequence && resources.Exists(image + ".shp"))
				{
					var frameCount = resources.SpriteFrameCount(image + ".shp");
					resources.BaselineSequences.TryGetValue(baseline, out var baselineNode);
					void ClearDonorFrames(string target, List<MiniYamlNode> fields)
					{
						if (baselineNode?.Value.Nodes.Any(n => (n.Key == target || n.Key == "Defaults") && n.Value.Nodes.Any(f => f.Key == "Frames")) == true)
							fields.Add(Field("-Frames", null));
					}
					nodes.Add(Node("Defaults", Field("Filename", image + ".shp")));
					var animations = new Dictionary<string, MiniYamlNode>();
					var sourceAnimations = resources.Art.GetSection(sequence, true).ToDictionary(p => p.Key, p => p.Value, StringComparer.OrdinalIgnoreCase);
					// This SHP has eight six-frame kneeling fire groups at 292..339,
					// followed by cheer at 340. The stock GI table addresses another layout.
					if (name.Equals("PLA", StringComparison.OrdinalIgnoreCase))
					{
						sourceAnimations["Deploy"] = "292,1,6";
						sourceAnimations["Deployed"] = "292,1,6";
						sourceAnimations["DeployedFire"] = "292,6,6";
						sourceAnimations["Undeploy"] = "0,1,1";
						sourceAnimations["Paradrop"] = "0,1,0";
						sourceAnimations["Cheer"] = "340,8,0";
					}
					foreach (var entry in sourceAnimations)
					{
						if (!AnimationNames.TryGetValue(entry.Key, out var target)) continue;
						var values = entry.Value.Split(',');
						if (values.Length < 3 || !int.TryParse(values[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out var start) ||
							!int.TryParse(values[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var length) || !int.TryParse(values[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out var stride) ||
							start < 0 || start > 65535 || length < 0 || length > 4096 || stride < 0 || stride > 4096) throw new System.IO.InvalidDataException("Invalid bounded Republic infantry animation.");
						if (length == 0) continue;
						if (start + (stride == 0 ? 0 : 7 * stride) + length > frameCount) throw new System.IO.InvalidDataException($"Republic animation {image}/{entry.Key} exceeds its {frameCount} sprite frames.");
						var fields = new List<MiniYamlNode> { Field("Start", start.ToString(CultureInfo.InvariantCulture)), Field("Length", length.ToString(CultureInfo.InvariantCulture)), Field("Facings", stride == 0 ? "1" : "8"), Field("Stride", (stride == 0 ? length : stride).ToString(CultureInfo.InvariantCulture)) };
						// Remove donor reverse tables; source Start/Stride and shadow
						// indices must address the original SHP without compaction.
						ClearDonorFrames(target, fields);
						fields.Add(Field("Filename", image + ".shp"));
						// Source frame tables must not inherit the donor's shadow offset.
						var shadow = frameCount / 2;
						fields.Add(Field("ShadowStart", (start + (stride == 0 ? 0 : 7 * stride) + length <= shadow ? start + shadow : -1).ToString(CultureInfo.InvariantCulture)));
						animations[target] = new MiniYamlNode(target, new MiniYaml(null, fields));
					}
					// The donor can have additional animations (e.g. dog leap) that
					// do not exist in the source animal/infantry. Use its ready pose
					// instead of addressing donor frame numbers in the source SHP.
					if (animations.TryGetValue("stand", out var ready) && baselineNode != null)
						foreach (var animation in baselineNode.Value.Nodes.Where(n => n.Key != "Defaults" && n.Key != "icon" && !n.Key.StartsWith("Inherits", StringComparison.Ordinal)))
								if (!animations.ContainsKey(animation.Key) && !animation.Value.Nodes.Any(n => n.Key == "Filename"))
								{
									var fields = ready.Value.Nodes.Where(n => n.Key != "-Frames").ToList();
									ClearDonorFrames(animation.Key, fields);
									animations[animation.Key] = new MiniYamlNode(animation.Key, new MiniYaml(null, fields));
								}
					nodes.AddRange(animations.Values);
				}
				if (Value(art, "Cameo") is string cameo && LegacyMapRuleCompatibility.IsCandidateSection(cameo) && resources.Exists(cameo.ToLowerInvariant() + ".shp"))
					nodes.Add(Node("icon", Field("Filename", cameo.ToLowerInvariant() + ".shp"), Field("Start", "0"), Field("Length", "1"), Field("Frames", "0"), Field("Facings", "1"), Field("Scale", "1")));
				map.SequenceDefinitions = (map.SequenceDefinitions ?? new MiniYaml(null)).WithNodesAppended(new[] { new MiniYamlNode(own, new MiniYaml(null, nodes)) });
				// Mod aliases need the same wide/retina variants as baseline actors.
				// Registering only the 4:3 HD portrait leaves black sides in a wide cell.
				foreach (var style in new[] { "hd", "wide", "large" })
				{
					var productionCameo = ProductionCameoPath(name, donor.Name, style, candidate => resources.Exists(candidate.Contains("|") ? candidate : "ra2|" + candidate));
					if (productionCameo != null)
						map.SequenceDefinitions = map.SequenceDefinitions.WithNodesAppended(new[]
						{
							Node(style + "-production-" + own,
								Node("icon", Field("Filename", productionCameo.Contains("|") ? productionCameo : "ra2|" + productionCameo)))
						});
				}
				foreach (var style in new[] { "hd", "wide" })
					if (!name.Equals("PLA", StringComparison.OrdinalIgnoreCase) && !name.Equals("CAARMR", StringComparison.OrdinalIgnoreCase) &&
						resources.BaselineSequences.TryGetValue(style + "-production-" + donor.Name + "-en", out var english))
						map.SequenceDefinitions = map.SequenceDefinitions.WithNodesAppended(new[] {
							new MiniYamlNode(style + "-production-" + own + "-en", english.Value) });
				set("RenderSprites", new[] { Field("Image", own), Field("FactionImages", "") });
			}
			var voxels = donor.TraitInfoOrDefault<RenderVoxelsInfo>();
			if (voxels != null && resources.Exists(image + ".vxl") && map.Rules.ModelSequences.TryGetValue(voxels.Image ?? donor.Name, out var model))
			{
				var oldImage = voxels.Image ?? donor.Name;
				var sequences = model.Value.Nodes.Select(n => n.Key == "idle" ? n.WithValue(new MiniYaml(image, n.Value.Nodes)) : n.WithValue(new MiniYaml(n.Value.Value ?? oldImage, n.Value.Nodes)));
				map.ModelSequenceDefinitions = (map.ModelSequenceDefinitions ?? new MiniYaml(null)).WithNodesAppended(new[] { new MiniYamlNode(own, new MiniYaml(null, sequences)) });
				set("RenderVoxels", new[] { Field("Image", own) });
			}
		}
	}
}

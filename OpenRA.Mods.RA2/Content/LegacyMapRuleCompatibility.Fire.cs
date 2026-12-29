using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using OpenRA.Mods.Common.FileFormats;

namespace OpenRA.Mods.RA2.Content
{
	public static partial class LegacyMapRuleCompatibility
	{
		static void ConvertFireParticles(IniFile file, IniSection section, Dictionary<string, MiniYamlNode> fields, List<string> report)
		{
			if (!string.Equals(Clean(Get(section, "UseFireParticles") ?? "no"), "yes", StringComparison.OrdinalIgnoreCase)) return;
			var system = file.GetSection(Clean(Get(section, "AttachedParticleSystem") ?? ""), true);
			var particle = file.GetSection(Clean(Get(system, "HoldsWhat") ?? ""), true);
			if (!string.Equals(Clean(Get(system, "BehavesLike") ?? ""), "Fire", StringComparison.OrdinalIgnoreCase) || !particle.Any())
				throw new System.IO.InvalidDataException("Fire particle weapon requires its Fire particle system and particle definition.");
			int Number(IniSection s, string key, int fallback, int min, int max) => Get(s, key) is string text ? ParseNumber(s.Name, key, text, min, max) : fallback;
			var start = Number(particle, "StartStateAI", 0, 0, 1024);
			var end = Number(particle, "EndStateAI", 19, 1, 1024);
			var advance = Number(particle, "StateAIAdvance", 1, 1, 600);
			var existence = Number(particle, "MaxEC", 500, 1, 500);
			var lifetime = Math.Min(existence, Math.Clamp((end - start) * advance, 1, 600));
			var nodes = new List<MiniYamlNode>();
			void Field(string key, int value) => nodes.Add(new MiniYamlNode(key, value.ToString(CultureInfo.InvariantCulture)));
			Field("Lifetime", Number(system, "Lifetime", 25, 1, 600));
			Field("SpawnFrames", Number(system, "SpawnFrames", 1, 1, 600));
			Field("ParticleLifetime", lifetime);
			Field("MaxEC", existence);
			Field("DamageStartFrames", Number(particle, "MaxDC", 3, 1, 600));
			var finalState = Number(particle, "FinalDamageState", end, start + 1, 1024);
			Field("DamageEndFrames", Math.Min(lifetime, Math.Clamp((finalState - start) * advance, 1, 600)));
			Field("Velocity", Scaled(particle.Name, "Velocity", Get(particle, "Velocity") ?? "28", 0.25m, 1000, 4));
			Field("DamageInterval", Number(particle, "MaxDC", 3, 1, 600));
			var projectile = new OpenRA.Mods.RA2.Projectiles.RepublicFireStreamInfo();
			FieldLoader.Load(projectile, new MiniYaml(null, nodes));
			projectile.ValidateConfiguration();
			fields["Projectile"] = new MiniYamlNode("Projectile", new MiniYaml("RepublicFireStream", nodes));
			foreach (var key in fields.Keys.Where(k => k.StartsWith("Warhead@", StringComparison.Ordinal)).ToArray())
			{
				var wh = fields[key];
				if (!wh.Value.Nodes.Any(n => n.Key == "Damage")) continue;
				var damageType = Number(file.GetSection(Clean(Get(particle, "Warhead") ?? ""), true), "InfDeath", 4, 0, 20);
				if (damageType == 4)
				{
					var types = (wh.Value.Nodes.FirstOrDefault(n => n.Key == "DamageTypes")?.Value.Value ?? "")
						.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
						.Where(type => !type.EndsWith("Death", StringComparison.Ordinal)).Append("FlameDeath");
					fields[key] = wh.WithValue(wh.Value.WithNodes(wh.Value.Nodes.Where(n => n.Key != "DamageTypes")
						.Append(new MiniYamlNode("DamageTypes", string.Join(", ", types)))));
				}
			}
			Note(report, section, "UseFireParticles", "yes", "有界移动火焰粒子兼容模型；使用源生成周期、速度、状态寿命和伤害周期，原引擎随机寿命、环境伤害与状态细节仍需逐项对照");
		}
	}
}

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using OpenRA.Mods.Common.FileFormats;
using OpenRA.Mods.RA2.Missions;
using OpenRA.Mods.RA2.Traits;

namespace OpenRA.Mods.RA2.Content
{
	// Conversion is map-local. The source never supplies engine trait names or executable code.
	public static class LegacyMapCompatibilityProfile
	{
		public const int AdapterVersion = 1;
		public static string[] ReferencedActors(IniFile source, Func<int, int, bool> includePlaced = null)
		{
			var actors = new HashSet<string>(StringComparer.Ordinal);
			void Add(string name)
			{
				if (string.IsNullOrWhiteSpace(name) || name.Equals("<none>", StringComparison.OrdinalIgnoreCase)) return;
				if (actors.Count >= 4096 && !actors.Contains(Ra2ActorTypeCatalog.Normalize(name))) throw new InvalidDataException("自定义地图对象依赖超过4096种。");
				actors.Add(Ra2ActorTypeCatalog.Normalize(name));
			}
			foreach (var section in new[]{"Structures", "Units", "Infantry", "Aircraft"})
				foreach (var pair in source.GetSection(section, true))
				{
					var fields = pair.Value.Split(',');
					if (fields.Length < 5 || !int.TryParse(fields[3], out var x) || !int.TryParse(fields[4], out var y))
						throw new InvalidDataException($"[{section}] {pair.Key}：对象坐标/格式无效。");
					if (includePlaced == null || includePlaced(x,y)) Add(fields[1]);
				}
			foreach (var task in source.GetSection("TaskForces", true))
				foreach (var pair in source.GetSection(task.Value, true).Where(p=>int.TryParse(p.Key,out _)))
				{
					var fields = pair.Value.Split(',');
					if (fields.Length != 2) throw new InvalidDataException("TaskForce 对象格式无效：" + task.Value);
					Add(fields[1]);
				}
			foreach (var pair in source.GetSection("AITriggerTypes", true))
			{
				var fields=pair.Value.Split(',');
				if (fields.Length >= 6 && int.TryParse(fields[4],out var condition) && condition is 0 or 1 or 7) Add(fields[5]);
			}
			foreach (var pair in source.GetSection("Actions", true))
			{
				var fields=pair.Value.Split(',');
				if (fields.Length==0 || !int.TryParse(fields[0],out var count) || count<0 || count>512) continue; // Parser gives precise error.
				for (var i=0;i<count && 1+i*8+3<=fields.Length;i++)
					if(fields[1+i*8].Trim()=="125") Add(fields[3+i*8]);
			}
			return actors.OrderBy(n=>n,StringComparer.Ordinal).ToArray();
		}
		public static void ValidateIdentity(int version, string requiredFingerprint, string activeFingerprint)
		{
			if(version != AdapterVersion) throw new InvalidDataException("自定义地图兼容配置版本不匹配，请重新导入原始地图。");
			if(!string.Equals(requiredFingerprint ?? "",activeFingerprint ?? "",StringComparison.Ordinal))
				throw new InvalidDataException("此自定义地图需要转换时的 MOD 版本。请切换对应 MOD 后重新导入；不会自动改写当前游戏版本。");
		}
		public static string[] ValidateDependencies(Map map, IniFile source, int2 fullSize)
		{
			var required=ReferencedActors(source,(x,y)=>Ra2MissionMapCoordinates.ContainsPlacedCell(map,Ra2MissionMapCoordinates.ToMapPosition(x,y,fullSize).ToCPos(map)));
			var missing=required.Where(n=>!map.Rules.Actors.ContainsKey(n)).ToArray();
			if(missing.Length!=0)
			{
				var details=missing.Select(n=>source.GetSection(n,true).Any()
					? n+"（地图已声明，尚缺对象机制适配）"
					: n+"（地图未提供定义：需要对应 MOD，或补齐原版对象适配）");
				throw new InvalidDataException("自定义地图缺少对象依赖："+string.Join("；",details)+"。未知对象不会被删除或替换成其他单位。");
			}
			return required;
		}
		public static void Attach(Map map, byte[] sourceBytes, string[] required, string fingerprint)
		{
			var fields=new[]{new MiniYamlNode("AdapterVersion",AdapterVersion.ToString()),
				new MiniYamlNode("SourceSha256",Convert.ToHexString(SHA256.HashData(sourceBytes)).ToLowerInvariant()),
				new MiniYamlNode("RequiredModFingerprint",fingerprint ?? ""),new MiniYamlNode("RequiredActors",string.Join(", ",required))};
			map.RuleDefinitions=(map.RuleDefinitions ?? new MiniYaml(null)).WithNodesAppended(new[]{
				new MiniYamlNode("World",new MiniYaml(null,new[]{new MiniYamlNode("LegacyMapCompatibility",new MiniYaml(null,fields))}))});
		}
		public static void ValidateMap(Map map, string activeFingerprint)
		{
			var profile=map.Rules.Actors["world"].TraitInfoOrDefault<LegacyMapCompatibilityInfo>();
			if(profile==null)return; // Existing converted maps remain readable.
			ValidateIdentity(profile.AdapterVersion,profile.RequiredModFingerprint,activeFingerprint);
			if(profile.SourceSha256==null || profile.SourceSha256.Length!=64 || !profile.SourceSha256.All(Uri.IsHexDigit))
				throw new InvalidDataException("自定义地图原始文件身份无效，请重新导入。");
			if(profile.RequiredActors.Length>4096 || profile.RequiredActors.Any(n=>!map.Rules.Actors.ContainsKey(n)))
				throw new InvalidDataException("自定义地图对象依赖与当前规则不匹配，请重新导入。");
		}
	}
}

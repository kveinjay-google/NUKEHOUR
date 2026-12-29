using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using OpenRA.Graphics;
using OpenRA.Mods.Common.Graphics;

namespace OpenRA.Mods.RA2.Graphics
{
	// A presentation-only fallback for the optional Yuri's Revenge Guardian GI.
	// Production permissions are controlled separately by the synchronized room rules.
	public sealed class Ra2SpriteSequenceLoader : ISpriteSequenceLoader
	{
		readonly ISpriteSequenceLoader inner;
		public int BgraSheetSize => inner.BgraSheetSize;
		public int IndexedSheetSize => inner.IndexedSheetSize;

		[ObjectCreator.UseCtor]
		public Ra2SpriteSequenceLoader(ModData modData)
		{
			inner = new TilesetSpecificSpriteSequenceLoader(modData);
		}

		public IReadOnlyDictionary<string, ISpriteSequence> ParseSequences(
			ModData modData, string tileSet, SpriteCache cache, MiniYamlNode node)
		{
			// Action 94 can still apply its damage when the retail beam artwork is absent.
			if (node.Key == "ionbeam" && !modData.DefaultFileSystem.Exists("ionbeam.shp"))
				return new Dictionary<string, ISpriteSequence>();

			if (node.Key == "retail-veins")
			{
				var available = node.Value.Nodes.Where(sequence =>
					sequence.Value.Nodes.First(n => n.Key == "TilesetFilenames").Value.Nodes.Any(
						file => file.Key == tileSet && modData.DefaultFileSystem.Exists(file.Value.Value)));
				return inner.ParseSequences(modData, tileSet, cache, node.WithValue(node.Value.WithNodes(available)));
			}

			if (node.Key == "ggi")
				node = PrepareGuardianSequences(node, modData.DefaultFileSystem.Exists("ggi.shp"),
					modData.DefaultFileSystem.Exists("gdgiicon.shp"));

			node = PrepareExpandedTheaterSequences(node, tileSet, modData.DefaultFileSystem.Exists);
			node = PrepareProductionCameos(node, name => modData.DefaultFileSystem.Exists(name) ||
				modData.DefaultFileSystem.Exists("ra2|" + name));
			return inner.ParseSequences(modData, tileSet, cache, node);
		}

		public static MiniYamlNode PrepareExpandedTheaterSequences(MiniYamlNode node, string theater, Func<string, bool> exists)
		{
			var (extension, code) = theater switch
			{
				"DESERT" => (".des", "d"), "NEWURBAN" => (".ubn", "n"), "LUNAR" => (".lun", "l"),
				_ => (null, null)
			};

			MiniYamlNode Adapt(MiniYamlNode current)
			{
				// Some civilian assets only exist in one theater. Keep the same
				// asset and frame layout instead of requesting a nonexistent variant.
				if (current.Key == "TilesetFilenames")
				{
					var selected = current.Value.Nodes.FirstOrDefault(n => n.Key == theater);
					if (selected != null && !exists(selected.Value.Value))
					{
						var available = current.Value.Nodes.FirstOrDefault(n => exists(n.Value.Value));
						if (available != null)
							return current.WithValue(current.Value.WithNodes(current.Value.Nodes.Select(n =>
								n.Key == theater ? n.WithValue(n.Value.WithValue(available.Value.Value)) : n)));
					}
				}

				if (extension != null && current.Key == "TilesetFilenames" && !current.Value.Nodes.Any(n => n.Key == theater))
				{
					var original = current.Value.Nodes.FirstOrDefault(n => n.Key == "TEMPERATE") ??
						current.Value.Nodes.FirstOrDefault(n => n.Key == "URBAN") ?? current.Value.Nodes.FirstOrDefault(n => n.Key == "SNOW");
					var filename = original?.Value.Value;
					if (!string.IsNullOrEmpty(filename))
					{
						var candidates = new List<string>();
						if (Path.GetExtension(filename) is ".tem" or ".urb" or ".sno") candidates.Add(Path.ChangeExtension(filename, extension));
						else if (filename.Length > 2 && Path.GetExtension(filename) == ".shp" && "atug".Contains(filename[1]))
						{
							candidates.Add(filename[0] + code + filename[2..]);
							candidates.Add(filename[0] + "g" + filename[2..]);
						}
						candidates.Add(filename);
						var chosen = candidates.FirstOrDefault(exists);
						if (chosen != null) return current.WithValue(current.Value.WithNodesAppended(new[] { new MiniYamlNode(theater, chosen) }));
					}
				}
				return current.WithValue(current.Value.WithNodes(current.Value.Nodes.Select(Adapt)));
			}
			return Adapt(node);
		}

		public static MiniYamlNode PrepareProductionCameos(MiniYamlNode node, Func<string, bool> exists)
		{
			MiniYamlNode Adapt(MiniYamlNode current)
			{
				var filename = current.Value.Value;
				if (current.Key == "Filename" && filename != null && !exists(filename))
				{
					// Public bundles retain original project art; restored retail
					// cameos only exist after a successful user-owned import.
					var alternative = filename.Replace("production-cameos-hd/", "production-cameos-large/")
						.Replace("production-cameos-wide/", "production-cameos-large/");
					if (alternative != filename && exists(alternative))
						return current.WithValue(current.Value.WithValue(alternative));
				}

				return current.WithValue(current.Value.WithNodes(current.Value.Nodes.Select(Adapt)));
			}

			return Adapt(node);
		}

		public static MiniYamlNode PrepareGuardianSequences(MiniYamlNode node, bool hasModel, bool hasCameo)
		{
			if (node.Key != "ggi" || (hasModel && hasCameo))
				return node;

			return node.WithValue(node.Value.WithNodes(node.Value.Nodes.Select(sequence =>
			{
				if (sequence.Key == "icon" && !hasCameo)
					return Set(sequence, ("Filename", "giicon.shp"));

				if (hasModel)
					return sequence;

				// GI and GGI share basic locomotion/death frames, but not firing,
				// prone transitions or deployment. Replace the whole differing layout.
				return sequence.Key switch
				{
					"Defaults" => Set(sequence, ("Filename", "gi.shp")),
					"shoot" => Set(sequence, ("Start", "164")),
					"prone-shoot" => Set(sequence, ("Start", "212")),
					"liedown" => Set(sequence, ("Start", "260")),
					"standup" => Set(sequence, ("Start", "276")),
					"deployed" => Set(sequence, ("Start", "292")),
					"shoot-deployed" => Set(sequence, ("Start", "315")),
					"undeploy" => Set(sequence, ("Start", "0"), ("Length", "15"), ("Facings", "1"),
						("Frames", "314, 313, 312, 311, 310, 309, 308, 307, 306, 305, 304, 303, 302, 301, 300")),
					"paradrop" => Set(sequence, ("Start", "363")),
					"cheer" => Set(sequence, ("Start", "364")),
					_ => sequence
				};
			})));
		}

		static MiniYamlNode Set(MiniYamlNode node, params (string Key, string Value)[] fields)
		{
			var replacements = fields.ToDictionary(f => f.Key, f => f.Value);
			return node.WithValue(node.Value.WithNodes(node.Value.Nodes.Where(n => !replacements.ContainsKey(n.Key))
				.Concat(fields.Select(f => new MiniYamlNode(f.Key, f.Value)))));
		}
	}
}

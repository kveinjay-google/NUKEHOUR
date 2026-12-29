#region Copyright & License Information
/*
 * Copyright (c) The OpenRA Developers and Contributors
 * This file is part of OpenRA, which is free software. It is made
 * available to you under the terms of the GNU General Public License
 * as published by the Free Software Foundation, either version 3 of
 * the License, or (at your option) any later version. For more
 * information, see COPYING.
 */
#endregion

using System;
using System.Collections.Generic;
using System.Linq;
using OpenRA.FileSystem;
using OpenRA.Primitives;

namespace OpenRA.Graphics
{
	public interface ISpriteSequence
	{
		string Name { get; }
		int Length { get; }
		int Facings { get; }
		int Tick { get; }
		int ZOffset { get; }
		int ShadowZOffset { get; }
		Rectangle Bounds { get; }
		bool IgnoreWorldTint { get; }
		float Scale { get; }
		void ResolveSprites(SpriteCache cache);
		Sprite GetSprite(int frame);
		Sprite GetSprite(int frame, WAngle facing);
		(Sprite Sprite, WAngle Rotation) GetSpriteWithRotation(int frame, WAngle facing);
		Sprite GetShadow(int frame, WAngle facing);
		float GetAlpha(int frame);
	}

	public interface ISpriteSequenceLoader
	{
		int BgraSheetSize { get; }
		int IndexedSheetSize { get; }
		IReadOnlyDictionary<string, ISpriteSequence> ParseSequences(ModData modData, string tileSet, SpriteCache cache, MiniYamlNode node);
	}

	public sealed class SequenceSet : IDisposable
	{
		readonly ModData modData;
		readonly string tileSet;
		readonly IReadOnlyDictionary<string, IReadOnlyDictionary<string, ISpriteSequence>> images;
		readonly Dictionary<string, Lazy<IReadOnlyDictionary<string, ISpriteSequence>>> shellImages;
		bool shellLoadFinished;
		public SpriteCache SpriteCache { get; }
		internal string SourceDefinitions { get; private set; }

		public SequenceSet(IReadOnlyFileSystem fileSystem, ModData modData, string tileSet, MiniYaml additionalSequences)
			: this(fileSystem, modData, tileSet, additionalSequences, false) { }

		internal SequenceSet(IReadOnlyFileSystem fileSystem, ModData modData, string tileSet, MiniYaml additionalSequences, bool deferShellSprites, string savedDefinitions = null)
		{
			if (deferShellSprites)
				shellImages = new Dictionary<string, Lazy<IReadOnlyDictionary<string, ISpriteSequence>>>();
			this.modData = modData;
			this.tileSet = tileSet;
			SpriteCache = new SpriteCache(fileSystem, modData.SpriteLoaders, modData.SpriteSequenceLoader.BgraSheetSize, modData.SpriteSequenceLoader.IndexedSheetSize);
			using (new Support.PerfTimer("LoadSequences"))
				images = Load(fileSystem, additionalSequences, savedDefinitions);
		}

		public ISpriteSequence GetSequence(string image, string sequence)
		{
			if (!TryGetSequences(image, out var sequences))
				throw new InvalidOperationException($"Image `{image}` does not have any sequences defined.");

			if (!sequences.TryGetValue(sequence, out var seq))
				throw new InvalidOperationException($"Image `{image}` does not have a sequence named `{sequence}`.");

			return seq;
		}

		public IEnumerable<string> Images => shellImages?.Keys ?? images.Keys;

		public bool HasImage(string image)
		{
			return shellImages?.ContainsKey(image) ?? images.ContainsKey(image);
		}

		public bool HasSequence(string image, string sequence)
		{
			if (!TryGetSequences(image, out var sequences))
				throw new InvalidOperationException($"Image `{image}` does not have any sequences defined.");

			return sequences.ContainsKey(sequence);
		}

		public IEnumerable<string> Sequences(string image)
		{
			if (!TryGetSequences(image, out var sequences))
				throw new InvalidOperationException($"Image `{image}` does not have any sequences defined.");

			return sequences.Keys;
		}

		IReadOnlyDictionary<string, IReadOnlyDictionary<string, ISpriteSequence>> Load(IReadOnlyFileSystem fileSystem, MiniYaml additionalSequences, string savedDefinitions)
		{
			List<MiniYamlNode> nodes;
			if (savedDefinitions != null)
				nodes = MiniYaml.FromString(savedDefinitions, "saved-sequences");
			else
			{
				nodes = MiniYaml.Load(fileSystem, modData.Manifest.Sequences, additionalSequences);
				// Only trusted mod metadata is parsed. Optional images live in user storage;
				// missing restorations must not reserve missing PNGs or break startup.
				foreach (var file in modData.Manifest.OptionalSequences)
					foreach (var node in MiniYaml.Load(fileSystem, new[] { file }, null))
						if (OptionalImageAvailable(node, fileSystem.Exists))
						{
							nodes.RemoveAll(n => n.Key == node.Key);
							nodes.Add(node);
						}
			}
			SourceDefinitions = savedDefinitions ?? nodes.WriteToString();

			var images = new Dictionary<string, IReadOnlyDictionary<string, ISpriteSequence>>();
			foreach (var node in nodes)
			{
				// Nodes starting with ^ are inheritable but never loaded directly
				if (node.Key.StartsWith(ActorInfo.AbstractActorPrefix))
					continue;

				// The empty menu world requests a small subset of map artwork. Reserve and
				// resolve each requested image together so gameplay-only atlases stay unloaded.
				if (shellImages == null)
					images[node.Key] = modData.SpriteSequenceLoader.ParseSequences(modData, tileSet, SpriteCache, node);
				else
					shellImages[node.Key] = new Lazy<IReadOnlyDictionary<string, ISpriteSequence>>(() =>
					{
						lock (SpriteCache)
						{
							var sequences = modData.SpriteSequenceLoader.ParseSequences(modData, tileSet, SpriteCache, node);
							SpriteCache.LoadReservations(modData, releaseBuffers: shellLoadFinished);
							foreach (var sequence in sequences.Values)
								sequence.ResolveSprites(SpriteCache);
							return sequences;
						}
					});
			}

			return images;
		}

		public static bool OptionalImageAvailable(MiniYamlNode node, Func<string, bool> exists)
		{
			// Optional declarations are deliberately standalone: no inheritance or
			// dynamic filenames that could bypass the missing-resource check.
			return node.Value.Nodes.Length > 0 && node.Value.Nodes.All(sequence =>
				sequence.Key == "icon" && sequence.Value.Nodes.Length == 1 &&
				sequence.Value.Nodes[0].Key == "Filename" &&
				!string.IsNullOrEmpty(sequence.Value.Nodes[0].Value.Value) &&
				exists(sequence.Value.Nodes[0].Value.Value));
		}

		bool TryGetSequences(string image, out IReadOnlyDictionary<string, ISpriteSequence> sequences)
		{
			if (shellImages == null)
				return images.TryGetValue(image, out sequences);

			sequences = shellImages.TryGetValue(image, out var entry) ? entry.Value : null;
			return sequences != null;
		}

		internal void FinishShellLoad()
		{
			if (shellImages == null)
				return;

			lock (SpriteCache)
			{
				shellLoadFinished = true;
				foreach (var builder in SpriteCache.SheetBuilders.Values)
					builder.Current.ReleaseBuffer();
			}
		}

		public void LoadSprites()
		{
			if (shellImages != null)
				return;

			SpriteCache.LoadReservations(modData);
			foreach (var sequences in images.Values)
				foreach (var sequence in sequences)
					sequence.Value.ResolveSprites(SpriteCache);
		}

		public void Dispose()
		{
			SpriteCache.Dispose();
		}
	}
}

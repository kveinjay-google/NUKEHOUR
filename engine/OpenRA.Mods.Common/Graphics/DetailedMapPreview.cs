using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using OpenRA.Graphics;
using OpenRA.Mods.Common.Terrain;
using OpenRA.Mods.Common.Traits;
using OpenRA.Mods.Common.Traits.Render;
using OpenRA.Primitives;
using OpenRA.Traits;

namespace OpenRA.Mods.Common.Graphics
{
	// Owns only a local preview image. No World, player masks, orders or simulation RNG
	// are created or modified while inspecting a room's map.
	public sealed class DetailedMapPreview : IDisposable
	{
		sealed class Frame : ISpriteFrame
		{
			public SpriteFrameType Type { get; set; }
			public Size Size { get; set; }
			public Size FrameSize => Size;
			public float2 Offset { get; set; }
			public byte[] Data { get; set; }
			public bool DisableExportPadding => false;
		}

		sealed class DrawCommand
		{
			public ISpriteFrame Frame;
			public IPalette Palette;
			public float2 Position;
			public float Scale = 1;
			public float Depth;
			public bool IncludeInBounds = true;
		}

		readonly ModData modData;
		readonly MapPreview preview;
		readonly Dictionary<string, IPalette> palettes = new();
		readonly List<DrawCommand> commands = new();
		IEnumerator<bool> work;
		Map map;
		Sheet sheet;
		long retainedBytes;
		public Sprite Image { get; private set; }
		public Rectangle WorldBounds { get; private set; }
		public string Error { get; private set; }
		public int TerrainCount { get; private set; }
		public int ActorCount { get; private set; }
		public int ResourceCount { get; private set; }
		public int MissingArtCount { get; private set; }
		public bool Complete => work == null;

		public DetailedMapPreview(ModData modData, MapPreview preview)
		{
			this.modData = modData;
			this.preview = preview;
			work = Build().GetEnumerator();
		}

		public void Tick()
		{
			if (work == null)
				return;
			try
			{
				var timer = Stopwatch.StartNew();
				while (timer.ElapsedMilliseconds < 5)
					if (!work.MoveNext())
					{
						work.Dispose();
						work = null;
						commands.Clear();
						return;
					}
			}
			catch (Exception e)
			{
				Error = e.ToString();
				Log.Write("debug", $"Detailed map preview failed for {preview.Uid}: {e}");
				work.Dispose();
				work = null;
				commands.Clear();
			}
		}

		public float2 ProjectCell(CPos cell) => Project(map.CenterOfCell(cell));

		float2 Project(WPos position) => new(
			map.Grid.TileSize.Width * position.X / (float)map.Grid.TileScale,
			map.Grid.TileSize.Height * (position.Y - position.Z) / (float)map.Grid.TileScale);

		float2 TerrainPosition(CPos cell) => Project(map.CenterOfCell(cell) -
			new WVec(0, 0, map.Grid.Ramps[map.Ramp[cell]].CenterHeightOffset));

		IPalette Palette(string name)
		{
			if (name != null && palettes.TryGetValue(name, out var palette))
				return palette;
			throw new InvalidDataException($"Missing map preview palette '{name}'.");
		}

		void Add(ISpriteFrame frame, IPalette palette, float2 position, float depth, float scale = 1, bool includeInBounds = true)
		{
			commands.Add(new DrawCommand { Frame = frame, Palette = palette, Position = position, Depth = depth, Scale = scale, IncludeInBounds = includeInBounds });
		}

		IEnumerable<bool> Build()
		{
			map = Map.LoadPreview(modData, preview.Package);
			var terrain = map.Rules.TerrainInfo as DefaultTerrain ?? throw new InvalidDataException("Unsupported terrain renderer.");
			var world = map.Rules.Actors["world"];
			foreach (var info in world.TraitInfos<PaletteFromFileInfo>())
				if (info.Tileset == null || string.Equals(info.Tileset, map.Tileset, StringComparison.OrdinalIgnoreCase))
					palettes[info.Name] = ((IProvidesCursorPaletteInfo)info).ReadPalette(map);
			foreach (var info in world.TraitInfos<PaletteFromPaletteWithAlphaInfo>())
				if (palettes.TryGetValue(info.BasePalette, out var basis))
					palettes[info.Name] = new ImmutablePalette(basis, new AlphaPaletteRemap(info.Alpha, false));
			var players = new MapPlayers(map.PlayerDefinitions).Players;
			foreach (var info in world.TraitInfos<PlayerColorPaletteInfo>())
				foreach (var player in players.Values)
					palettes[info.BaseName + player.Name] = new ImmutablePalette(Palette(info.BasePalette),
						new PlayerColorRemap(info.RemapIndex.Length == 0 ? Enumerable.Range(0, 256).ToArray() : info.RemapIndex, player.Color));
			yield return true;

			var cells = map.AllCells.Where(map.Contains).ToArray();
			var visibleCells = cells.ToHashSet();
			var positions = cells.Select(TerrainPosition).ToArray();
			// Stored padding tiles fill the half-diamonds around the playable rectangle.
			// They are clipped to the original artwork bounds and cannot enlarge the map.
			var paddingBounds = Rectangle.FromLTRB(
				(int)positions.Min(p => p.X) - 512, (int)positions.Min(p => p.Y) - 512,
				(int)positions.Max(p => p.X) + 512, (int)positions.Max(p => p.Y) + 512);
			var terrainCells = map.AllCells.Where(c => visibleCells.Contains(c) || paddingBounds.Contains(TerrainPosition(c).ToInt2()));
			foreach (var group in terrainCells.GroupBy(c => map.Tiles[c].Type))
			{
				if (!terrain.Templates.TryGetValue(group.Key, out var template))
				{
					if (group.Any(visibleCells.Contains))
						throw new InvalidDataException($"Unknown map tile {group.Key}.");
					continue;
				}
				var t = (DefaultTerrainTemplateInfo)template;
				var frames = FrameLoader.GetFrames(map, t.Images[0], modData.SpriteLoaders, out _);
				foreach (var cell in group)
				{
					var index = map.Tiles[cell].Index;
					var frame = frames[t.Frames == null ? index : t.Frames[index]];
					if (terrain.IgnoreTileSpriteOffsets)
						frame = new Frame { Type = frame.Type, Size = frame.Size, Data = frame.Data };
					Add(frame, Palette(t.Palette ?? terrain.Palette), TerrainPosition(cell), cell.ToMPos(map.Grid.Type).V, includeInBounds: visibleCells.Contains(cell));
					TerrainCount++;
				}
				retainedBytes += frames.Sum(f => f?.Data?.LongLength ?? 0);
				CheckBudget();
				yield return true;
			}

			// Resolve only the sequences used by this map, with a disposable atlas per image.
			var nodes = MiniYaml.Load(map, modData.Manifest.Sequences, map.SequenceDefinitions).ToDictionary(n => n.Key);
			var requests = new List<(string Image, string Sequence, int Frame, WAngle Facing, string Palette, float2 Position, float Depth)>();
			var actors = map.ActorDefinitions.Select(n => new ActorReference(n.Value.Value, n.Value.ToDictionary())).ToArray();
			var walls = actors.Where(a => a.GetOrDefault<LocationInit>() != null && map.Rules.Actors.ContainsKey(a.Type))
				.SelectMany(a => map.Rules.Actors[a.Type].TraitInfos<WithWallSpriteBodyInfo>()
					.Where(b => b.EnabledByDefault).Select(b => (Cell: a.Get<LocationInit>().Value, b.Type))).ToHashSet();
			foreach (var actor in actors)
			{
				var location = actor.GetOrDefault<LocationInit>();
				if (location == null || !map.Rules.Actors.TryGetValue(actor.Type, out var info))
					continue;
				var render = info.TraitInfoOrDefault<RenderSpritesInfo>();
				if (render == null)
					continue;
				var owner = actor.GetOrDefault<OwnerInit>()?.InternalName ?? "Neutral";
				players.TryGetValue(owner, out var player);
				var image = render.GetImage(info, player?.Faction);
				var pos = map.CenterOfCell(location.Value);
				var building = info.TraitInfoOrDefault<BuildingInfo>();
				if (building != null)
				{
					var offset = (map.CenterOfCell(new CPos(building.Dimensions.X, building.Dimensions.Y)) - map.CenterOfCell(new CPos(1, 1))) / 2;
					pos += offset - new WVec(0, 0, offset.Z) + building.LocalCenterOffset;
				}
				var facing = actor.GetOrDefault<FacingInit>()?.Value ?? WAngle.Zero;
				var depth = Project(pos).Y + 100000;
				var count = requests.Count;
				string ActorPalette(string custom, bool remap) => custom == null ? render.Palette ?? render.PlayerPalette + owner : remap ? custom + owner : custom;
				foreach (var body in info.TraitInfos<WithSpriteBodyInfo>().Where(b => b.EnabledByDefault))
				{
					var sequence = body is WithBridgeSpriteBodyInfo bridge ? bridge.Sequences[0] : body.Sequence;
					var frame = 0;
					if (body is WithWallSpriteBodyInfo wall)
					{
						var offsets = new[] { new CVec(0, -1), new CVec(1, 0), new CVec(0, 1), new CVec(-1, 0) };
						for (var i = 0; i < offsets.Length; i++)
							if (walls.Contains((location.Value + offsets[i], wall.Type))) frame |= 1 << i;
					}
					if ((actor.GetOrDefault<HealthInit>()?.Value ?? 100) < 50 && nodes.TryGetValue(image, out var imageNode) && imageNode.Value.Nodes.Any(n => n.Key == "damaged-" + sequence))
						sequence = "damaged-" + sequence;
					requests.Add((image, sequence, frame, facing, ActorPalette(body.Palette, body.IsPlayerPalette), Project(pos), depth));
				}
				foreach (var body in info.TraitInfos<WithInfantryBodyInfo>().Where(b => b.EnabledByDefault))
					requests.Add((image, body.StandSequences[0], 0, facing, ActorPalette(body.Palette, body.IsPlayerPalette), Project(pos), depth));
				foreach (var overlay in info.TraitInfos<WithIdleOverlayInfo>().Where(b => b.EnabledByDefault && !b.IsDecoration))
					requests.Add((overlay.Image ?? image, overlay.Sequence, 0, facing, ActorPalette(overlay.Palette, overlay.IsPlayerPalette), Project(pos + overlay.Offset), depth + .1f));
				if (requests.Count > count) ActorCount++;
			}

			var layer = world.TraitInfoOrDefault<ResourceLayerInfo>();
			foreach (var renderer in world.TraitInfos<ResourceRendererInfo>())
				foreach (var resource in renderer.ResourceTypes)
					if (layer != null && layer.ResourceTypes.TryGetValue(resource.Key, out var type) && resource.Value.Sequences.Length > 0)
						foreach (var cell in cells.Where(c => map.Resources[c].Type == type.ResourceIndex))
						{
							// Negative frame values encode a percentage until the sequence length is known.
							var density = Math.Clamp(100 * map.Resources[cell].Index / Math.Max(1, type.MaxDensity), 0, 100);
							requests.Add((resource.Value.Image, resource.Value.Sequences[0], -density - 1, WAngle.Zero, resource.Value.Palette, TerrainPosition(cell), 90000 + cell.ToMPos(map.Grid.Type).V));
							ResourceCount++;
						}
			yield return true;

			foreach (var group in requests.GroupBy(r => r.Image))
			{
				if (!nodes.TryGetValue(group.Key, out var node))
				{
					MissingArtCount += group.Count();
					continue;
				}
				var names = group.Select(r => r.Sequence).ToHashSet();
				var filtered = node.WithValue(node.Value.WithNodes(node.Value.Nodes.Where(n => n.Key == "Defaults" || names.Contains(n.Key))));
				using var cache = new SpriteCache(map, modData.SpriteLoaders, 1024, 1024);
				var sequences = modData.SpriteSequenceLoader.ParseSequences(modData, map.Tileset, cache, filtered);
				cache.LoadReservations(modData, false, false);
				foreach (var seq in sequences.Values) seq.ResolveSprites(cache);
				var extracted = new Dictionary<Sprite, ISpriteFrame>();
				foreach (var request in group)
				{
					if (!sequences.TryGetValue(request.Sequence, out var seq))
					{
						MissingArtCount++;
						continue;
					}
					var frameIndex = request.Frame < 0 ? (-request.Frame - 1) * (seq.Length - 1) / 100 : request.Frame % seq.Length;
					var sprite = seq.GetSprite(frameIndex, request.Facing);
					if (!extracted.TryGetValue(sprite, out var frame))
					{
						frame = Extract(sprite);
						extracted.Add(sprite, frame);
						retainedBytes += frame.Data.Length;
						CheckBudget();
					}
					Add(frame, Palette(request.Palette), request.Position, request.Depth + seq.ZOffset * .001f, seq.Scale);
				}
				yield return true;
			}

			if (TerrainCount == 0) throw new InvalidDataException("Map has no visible terrain.");
			var boundedCommands = commands.Where(c => c.IncludeInBounds).ToArray();
			var left = boundedCommands.Min(c => c.Position.X + c.Scale * (c.Frame.Offset.X - c.Frame.Size.Width / 2f));
			var top = boundedCommands.Min(c => c.Position.Y + c.Scale * (c.Frame.Offset.Y - c.Frame.Size.Height / 2f));
			var right = boundedCommands.Max(c => c.Position.X + c.Scale * (c.Frame.Offset.X + c.Frame.Size.Width / 2f));
			var bottom = boundedCommands.Max(c => c.Position.Y + c.Scale * (c.Frame.Offset.Y + c.Frame.Size.Height / 2f));
			WorldBounds = Rectangle.FromLTRB((int)Math.Floor(left), (int)Math.Floor(top), (int)Math.Ceiling(right), (int)Math.Ceiling(bottom));
			var raster = new MapPreviewRaster(WorldBounds, 3072);
			foreach (var command in commands.OrderBy(c => c.Depth))
			{
				raster.DrawFrame(command.Frame, command.Palette, command.Position, command.Scale);
				yield return true;
			}
			sheet = new Sheet(SheetType.BGRA, raster.Size.NextPowerOf2());
			var output = sheet.GetData();
			for (var y = 0; y < raster.Size.Height; y++)
				Buffer.BlockCopy(raster.Pixels, y * raster.Size.Width * 4, output, y * sheet.Size.Width * 4, raster.Size.Width * 4);
			sheet.CommitBufferedData();
			Image = new Sprite(sheet, new Rectangle(int2.Zero, raster.Size), TextureChannel.RGBA);
			sheet.ReleaseBuffer();
		}

		void CheckBudget()
		{
			if (retainedBytes > 96L * 1024 * 1024)
				throw new InvalidDataException("Map preview artwork exceeds its memory budget.");
		}

		static ISpriteFrame Extract(Sprite sprite)
		{
			var bounds = sprite.Bounds;
			var width = Math.Abs(bounds.Width);
			var height = Math.Abs(bounds.Height);
			var indexed = sprite.Channel != TextureChannel.RGBA;
			var data = new byte[checked(width * height * (indexed ? 1 : 4))];
			var source = sprite.Sheet.GetData();
			for (var y = 0; y < height; y++)
				for (var x = 0; x < width; x++)
				{
					var sx = bounds.Width < 0 ? bounds.Left - x - 1 : bounds.Left + x;
					var sy = bounds.Height < 0 ? bounds.Top - y - 1 : bounds.Top + y;
					var offset = (sy * sprite.Sheet.Size.Width + sx) * 4;
					if (indexed) data[y * width + x] = source[offset + (int)sprite.Channel];
					else
					{
						var target = (y * width + x) * 4;
						var alpha = source[offset + 3];
						for (var c = 0; c < 3; c++) data[target + c] = alpha == 0 ? (byte)0 : (byte)Math.Min(255, source[offset + c] * 255 / alpha);
						data[target + 3] = alpha;
					}
				}
			return new Frame { Type = indexed ? SpriteFrameType.Indexed8 : SpriteFrameType.Bgra32, Size = new Size(width, height), Offset = sprite.Offset.XY, Data = data };
		}

		public void Dispose()
		{
			work?.Dispose();
			work = null;
			commands.Clear();
			sheet?.Dispose();
			map?.Dispose();
		}
	}
}

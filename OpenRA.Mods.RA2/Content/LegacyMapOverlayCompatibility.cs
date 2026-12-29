using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using OpenRA.Mods.Common.FileFormats;

namespace OpenRA.Mods.RA2.Content
{
	// Retail RA2 and YR have different OverlayTypes indices. Resolve identity before geometry.
	public static class LegacyMapOverlayCompatibility
	{
		static readonly System.Collections.Generic.Dictionary<string,int> CanonicalIndices = new(StringComparer.OrdinalIgnoreCase)
		{
			{"GASAND",1},
			{"GAWALL",3},
			{"NAWALL",26},
			{"GAFWLL",247},
			{"LUNRK1",248},
			{"LUNRK2",249},
			{"LUNRK3",250},
			{"LUNRK4",251},
			{"LUNRK5",252},
			{"LUNRK6",253},
			{"BRIDGE1",24},
			{"BRIDGE2",25},
			{"BRIDGEB1",237},
			{"BRIDGEB2",238},
			{"CAFNCB",203},
			{"CAFNCW",204},
			{"CAKRMW",240},
			{"CAFNCP",241},
			{"CRATE",179},
			{"WCRATE",242},
			{"RUBBLE_OVERLAY",243},
			{"PALET01",70},
			{"PALET02",71},
			{"PALET03",72},
			{"PALET04",73},
			{"LOBRDG01",74},
			{"LOBRDG02",75},
			{"LOBRDG03",76},
			{"LOBRDG04",77},
			{"LOBRDG05",78},
			{"LOBRDG06",79},
			{"LOBRDG07",80},
			{"LOBRDG08",81},
			{"LOBRDG09",82},
			{"LOBRDG10",83},
			{"LOBRDG11",84},
			{"LOBRDG12",85},
			{"LOBRDG13",86},
			{"LOBRDG14",87},
			{"LOBRDG15",88},
			{"LOBRDG16",89},
			{"LOBRDG17",90},
			{"LOBRDG18",91},
			{"LOBRDG19",92},
			{"LOBRDG20",93},
			{"LOBRDG21",94},
			{"LOBRDG22",95},
			{"LOBRDG23",96},
			{"LOBRDG24",97},
			{"LOBRDG25",98},
			{"LOBRDG26",99},
			{"LOBRDG27",100},
			{"LOBRDG28",101},
			{"LOBRDB01",205},
			{"LOBRDB02",206},
			{"LOBRDB03",207},
			{"LOBRDB04",208},
			{"LOBRDB05",209},
			{"LOBRDB06",210},
			{"LOBRDB07",211},
			{"LOBRDB08",212},
			{"LOBRDB09",213},
			{"LOBRDB10",214},
			{"LOBRDB11",215},
			{"LOBRDB12",216},
			{"LOBRDB13",217},
			{"LOBRDB14",218},
			{"LOBRDB15",219},
			{"LOBRDB16",220},
			{"LOBRDB17",221},
			{"LOBRDB18",222},
			{"LOBRDB19",223},
			{"LOBRDB20",224},
			{"LOBRDB21",225},
			{"LOBRDB22",226},
			{"LOBRDB23",227},
			{"LOBRDB24",228},
			{"LOBRDB25",229},
			{"LOBRDB26",230},
			{"LOBRDB27",231},
			{"LOBRDB28",232},
			{"SROCK01",168},
			{"SROCK02",169},
			{"SROCK03",170},
			{"SROCK04",171},
			{"SROCK05",172},
			{"TROCK01",173},
			{"TROCK02",174},
			{"TROCK03",175},
			{"TROCK04",176},
			{"TROCK05",177},
			{"TIB01",102},
			{"TIB02",103},
			{"TIB03",104},
			{"TIB04",105},
			{"TIB05",106},
			{"TIB06",107},
			{"TIB07",108},
			{"TIB08",109},
			{"TIB09",110},
			{"TIB10",111},
			{"TIB11",112},
			{"TIB12",113},
			{"TIB13",114},
			{"TIB14",115},
			{"TIB15",116},
			{"TIB16",117},
			{"TIB17",118},
			{"TIB18",119},
			{"TIB19",120},
			{"TIB20",121},
			{"TIB2_01",127},
			{"TIB2_02",128},
			{"TIB2_03",129},
			{"TIB2_04",130},
			{"TIB2_05",131},
			{"TIB2_06",132},
			{"TIB2_07",133},
			{"TIB2_08",134},
			{"TIB2_09",135},
			{"TIB2_10",136},
			{"TIB2_11",137},
			{"TIB2_12",138},
			{"TIB2_13",139},
			{"TIB2_14",140},
			{"TIB2_15",141},
			{"TIB2_16",142},
			{"TIB2_17",143},
			{"TIB2_18",144},
			{"TIB2_19",145},
			{"TIB2_20",146},
			{"TIB3_01",147},
			{"TIB3_02",148},
			{"TIB3_03",149},
			{"TIB3_04",150},
			{"TIB3_05",151},
			{"TIB3_06",152},
			{"TIB3_07",153},
			{"TIB3_08",154},
			{"TIB3_09",155},
			{"TIB3_10",156},
			{"TIB3_11",157},
			{"TIB3_12",158},
			{"TIB3_13",159},
			{"TIB3_14",160},
			{"TIB3_15",161},
			{"TIB3_16",162},
			{"TIB3_17",163},
			{"TIB3_18",164},
			{"TIB3_19",165},
			{"TIB3_20",166},
			{"GEM01",27},
			{"GEM02",28},
			{"GEM03",29},
			{"GEM04",30},
			{"GEM05",31},
			{"GEM06",32},
			{"GEM07",33},
			{"GEM08",34},
			{"GEM09",35},
			{"GEM10",36},
			{"GEM11",37},
			{"GEM12",38},
			{"LOBRDGE1",122},
			{"LOBRDGB1",233},
			{"LOBRDGE2",123},
			{"LOBRDGB2",234},
			{"LOBRDGE3",124},
			{"LOBRDGB3",235},
			{"LOBRDGE4",125},
			{"LOBRDGB4",236},
		};
		internal const string VeinOverlayMetadata = "retail-vein-overlays.bin";
		internal const byte VeinBlockingOverlay = 4;

		// Retail LandType ordinals: Water, Rock, Beach and Ice prevent vein expansion.
		// A null overlay flag means the cell has no overlay.
		internal static bool AllowsVeinCandidateCell(int retailLandType, int retailSlope, bool? overlayIsVeins)
			=> retailSlope <= 4 && AllowsVeinLandAndOverlay(retailLandType, overlayIsVeins);

		static bool AllowsVeinLandAndOverlay(int land, bool? isVeins)
			=> land is not (2 or 3 or 6 or 8) && isVeins != false;

		internal static ReadOnlySpan<CVec> VeinExpansionDirections => veinExpansionDirections;
		static readonly CVec[] veinExpansionDirections = { new(0, -1), new(1, 0), new(0, 1), new(-1, 0) };

		internal const byte MatureVeinStageThreshold = 0x30;

		internal static byte MatureVeinStage(int slope, int random)
			=> slope == 0 ? (byte)(MatureVeinStageThreshold + Math.Abs(random % 3)) :
				(byte)(0x33 + 2 * slope + (random & 1));

		internal static byte FlatVeinEdgeStage(int connectionMask, int random)
			=> (byte)(3 * connectionMask + Math.Abs(random % 3));

		internal static int VeinConnectionMask(CPos cell,
			Func<CPos, (bool RegularVein, bool IsVeins, byte Stage, int Slope)?> readOverlay)
		{
			var mask = 0;
			for (var i = 0; i < VeinExpansionDirections.Length; i++)
			{
				if (readOverlay(cell + VeinExpansionDirections[i]) is not { } neighbor ||
					(neighbor.Slope > 0 && !neighbor.IsVeins))
					continue;

				if (neighbor.RegularVein ? neighbor.Stage >= MatureVeinStageThreshold : neighbor.IsVeins)
					mask |= 1 << i;
			}

			return mask;
		}

		internal static bool RetractVein(Dictionary<CPos, (byte Kind, byte Stage)> overlays,
			CPos cell, Func<CPos, int> readSlope, Func<int> nextRandom)
		{
			if (!overlays.TryGetValue(cell, out var overlay) || overlay.Kind != 1 ||
				overlay.Stage < MatureVeinStageThreshold)
				return false;

			(bool RegularVein, bool IsVeins, byte Stage, int Slope)? ReadOverlay(CPos location)
				=> overlays.TryGetValue(location, out var neighbor) ?
					(neighbor.Kind == 1, neighbor.Kind != VeinBlockingOverlay, neighbor.Stage, readSlope(location)) : null;

			void UpdateEdge(CPos location, int connections)
			{
				if (connections == 0)
					overlays.Remove(location);
				else
					overlays[location] = (1, FlatVeinEdgeStage(connections, nextRandom()));
			}

			UpdateEdge(cell, readSlope(cell) == 0 ? VeinConnectionMask(cell, ReadOverlay) : 0);
			foreach (var direction in VeinExpansionDirections)
			{
				var neighbor = cell + direction;
				if (ReadOverlay(neighbor) is { RegularVein: true, Slope: 0, Stage: < MatureVeinStageThreshold })
					UpdateEdge(neighbor, VeinConnectionMask(neighbor, ReadOverlay));
			}

			return true;
		}

		internal static bool GrowVein(Dictionary<CPos, (byte Kind, byte Stage)> overlays, CPos cell,
			Func<CPos, (int Land, int Slope, int Height)?> readTerrain, Func<int> nextRandom, Action<CPos> onMatured = null)
		{
			(int Land, int Slope, int Height, bool? IsVeins)? ReadCell(CPos location)
				=> readTerrain(location) is { } terrain ?
					(terrain.Land, terrain.Slope, terrain.Height, overlays.TryGetValue(location, out var overlay) ?
						overlay.Kind != VeinBlockingOverlay : null) : null;

			(bool RegularVein, bool IsVeins, byte Stage, int Slope)? ReadOverlay(CPos location)
				=> overlays.TryGetValue(location, out var overlay) && readTerrain(location) is { } terrain ?
					(overlay.Kind == 1, overlay.Kind != VeinBlockingOverlay, overlay.Stage, terrain.Slope) : null;

			if ((overlays.TryGetValue(cell, out var previous) && (previous.Kind != 1 || previous.Stage >= MatureVeinStageThreshold)) ||
				readTerrain(cell) is not { } center || !AllowsVeinExpansion(center.Height, cell, ReadCell))
				return false;

			overlays[cell] = (1, MatureVeinStage(center.Slope, nextRandom()));
			onMatured?.Invoke(cell);
			if (center.Slope != 0)
				return true;

			foreach (var direction in VeinExpansionDirections)
			{
				var neighbor = cell + direction;
				if (readTerrain(neighbor) is not { } terrain ||
					(ReadOverlay(neighbor) is { } existing &&
						(!existing.RegularVein || existing.Stage >= MatureVeinStageThreshold)))
					continue;

				if (terrain.Slope != 0)
				{
					overlays[neighbor] = (1, MatureVeinStage(terrain.Slope, nextRandom()));
					onMatured?.Invoke(neighbor);
				}
				else
				{
					var connections = VeinConnectionMask(neighbor, ReadOverlay);
					if (!overlays.TryGetValue(neighbor, out var edge) || edge.Stage / 3 != connections)
						overlays[neighbor] = (1, FlatVeinEdgeStage(connections, nextRandom()));
				}
			}

			return true;
		}

		internal static bool AllowsVeinExpansion(int sourceHeight, CPos candidate,
			Func<CPos, (int Land, int Slope, int Height, bool? IsVeins)?> readCell)
		{
			if (readCell(candidate) is not { } center ||
				Math.Abs(sourceHeight - center.Height) >= 2 ||
				!AllowsVeinCandidateCell(center.Land, center.Slope, center.IsVeins))
				return false;

			foreach (var direction in VeinExpansionDirections)
				if (readCell(candidate + direction) is not { } neighbor ||
					!AllowsVeinLandAndOverlay(neighbor.Land, neighbor.IsVeins) ||
					(center.Slope == 0 && neighbor.Slope > 4 && neighbor.IsVeins != true))
					return false;

			return true;
		}

		internal static Dictionary<CPos, (byte Kind, byte Stage)> ReadVeinOverlays(Stream stream, Func<CPos, bool> contains)
		{
			var cells = new Dictionary<CPos, (byte Kind, byte Stage)>();
			if (stream == null)
				return cells;

			// Retail OverlayPack contains at most one record per cell of a 512×512 plane.
			const int maximumRecords = 512 * 512;
			Span<byte> record = stackalloc byte[10];
			while (true)
			{
				var read = stream.Read(record);
				if (read == 0)
					return cells;
				if (cells.Count == maximumRecords)
					throw new InvalidDataException("Retail vein overlay metadata exceeds the overlay plane size.");

				while (read < record.Length)
				{
					var count = stream.Read(record[read..]);
					if (count == 0)
						throw new InvalidDataException("Truncated retail vein overlay record.");
					read += count;
				}

				var x = BinaryPrimitives.ReadInt32LittleEndian(record);
				var y = BinaryPrimitives.ReadInt32LittleEndian(record[4..]);
				var cell = new CPos(x, y);
				var kind = record[8];
				if (cell.X != x || cell.Y != y || kind is < 1 or > VeinBlockingOverlay ||
					(kind == VeinBlockingOverlay && record[9] != 0) || !contains(cell) ||
					!cells.TryAdd(cell, (kind, record[9])))
					throw new InvalidDataException($"Invalid or duplicate retail vein overlay at ({x}, {y}).");
			}
		}

		internal static byte VeinOverlayKind(string name) => name.Trim().ToUpperInvariant() switch
		{
			"VEINS" => 1,
			"VEINHOLE" => 2,
			"VEINHOLEDUMMY" => 3,
			_ => 0,
		};

		internal static byte[] VeinOverlayKinds(IniFile rules, IniFile map)
		{
			var registered = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
			return rules.GetSection("OverlayTypes", true).Concat(map.GetSection("OverlayTypes", true))
				.Select(entry => entry.Value.Trim())
				.Where(name => name.Length != 0 && registered.Add(name))
				.Select(VeinOverlayKind).ToArray();
		}

		public static bool UsesExpansionOverlayTail(IniFile baseline, IniFile expansion, int[] usedIndices)
		{
			var original = baseline.GetSection("OverlayTypes", true).Select(p => p.Value.Trim()).ToArray();
			var extended = expansion.GetSection("OverlayTypes", true).Select(p => p.Value.Trim()).ToArray();
			// Renamed .map files have no reliable edition extension. Infer YR only
			// from its appended indices after proving all referenced shared indices identical.
			return original.Length > 0 && extended.Length > original.Length &&
				usedIndices.Any(i => i >= original.Length) &&
				usedIndices.All(i => i >= 0 && i < extended.Length &&
					(i >= original.Length || original[i].Equals(extended[i], StringComparison.OrdinalIgnoreCase)));
		}

		public static int ResolveIndex(IniFile baseline, IniFile source, IniFile map, int sourceIndex)
		{
			// INI entry keys are labels, not engine array indices. Sparse keys must stay compact.
			var entries=source.GetSection("OverlayTypes",true).Select(p=>p.Value.Trim()).ToArray();
			if(sourceIndex<0 || sourceIndex>=entries.Length) throw new InvalidDataException("覆盖层编号超出原版对象表："+sourceIndex);
			var name=entries[sourceIndex];
			var mapEntries = map.GetSection("OverlayTypes", true);
			if (mapEntries.Any() && !entries.SequenceEqual(mapEntries.Select(row => row.Value.Trim()), StringComparer.OrdinalIgnoreCase))
				throw new InvalidDataException("地图自定义 OverlayTypes 需要对应 MOD 的完整覆盖层表，不能按基础版本猜测编号。");
			if ((name.Equals("CYCL", StringComparison.OrdinalIgnoreCase) || name.StartsWith("DUMMY", StringComparison.OrdinalIgnoreCase) ||
				name.Equals("USELESS", StringComparison.OrdinalIgnoreCase) || name.Equals("GAWRONG", StringComparison.OrdinalIgnoreCase) ||
				name.Equals("GAFWLL", StringComparison.OrdinalIgnoreCase)) &&
				!source.GetSection(name, true).Any() && !map.GetSection(name, true).Any())
				return -1;
			if(CanonicalIndices.TryGetValue(name,out var canonical)) return canonical;
			throw new InvalidDataException($"覆盖层 {sourceIndex} ({name}) 需要对应对象/地形适配，不能套用其他版本的覆盖层编号。");
		}
	}
}

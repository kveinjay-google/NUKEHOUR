using System;
using System.Buffers.Binary;
using System.Globalization;
using System.IO;
using System.Linq;

namespace OpenRA.Mods.RA2.Content
{
	// FinalAlert's 32-byte comparator begins with two little-endian int32 values.
	public sealed record LegacyMapAiTrigger(string Key, string Team, string SecondTeam, string House,
		int Condition, string Actor, int Threshold, int Comparison, double InitialWeight, double MinimumWeight, double MaximumWeight,
		int Side, bool Enabled, bool Easy, bool Normal, bool Hard)
	{
		public double Weight { get; private set; } = InitialWeight;
		long successfulTeams;
		long completedTeams;

		internal void RecordTeamResult(bool success, double successDelta, double failureDelta, double trackRecordCoefficient)
		{
			var record = successfulTeams - completedTeams * 0.5;
			var delta = success ? successDelta + Math.Max(0, record) :
				failureDelta + Math.Min(0, record * trackRecordCoefficient);
			Weight = Math.Clamp(Weight + delta, MinimumWeight, MaximumWeight);
			completedTeams++;
			if (success)
				successfulTeams++;
		}
	}
	public static class LegacyMapAiSemantics
	{
		public static LegacyMapAiTrigger Parse(string key, string value, bool enabled)
		{
			var f = value.Split(',').Select(x => x.Trim()).ToArray();
			if (f.Length != 18 || !int.TryParse(f[4], out var condition) || condition is < -1 or > 7 ||
				!int.TryParse(f[12], out var side) || side is < 0 or > 3 || f[6].Length != 64 ||
				!TryParseWeight(f[7], out var weight) || !TryParseWeight(f[8], out var minimumWeight) ||
				!TryParseWeight(f[9], out var maximumWeight) || minimumWeight > maximumWeight)
				throw new InvalidDataException("无效或超限的AI触发器：" + key);
			byte[] data;
			try { data = Convert.FromHexString(f[6]); }
			catch (FormatException) { throw new InvalidDataException("AI比较条件不是有效的32字节十六进制数据：" + key); }
			var threshold = BinaryPrimitives.ReadInt32LittleEndian(data);
			var comparison = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(4));
			if (threshold < 0 || threshold > 1000000000 || comparison is < 0 or > 5)
				throw new InvalidDataException("AI比较条件超限：" + key);
			return new(key, f[1], f[14], f[2], condition, f[5], threshold, comparison,
				weight, minimumWeight, maximumWeight, side, enabled, f[15] != "0", f[16] != "0", f[17] != "0");
		}

		static bool TryParseWeight(string raw, out double weight)
			=> double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out weight) && weight is >= 0 and <= 10000;
		public static bool Compare(int actual, int expected, int comparison) => comparison switch
		{ 0 => actual < expected, 1 => actual <= expected, 2 => actual == expected,
			3 => actual >= expected, 4 => actual > expected, 5 => actual != expected,
			_ => throw new ArgumentOutOfRangeException(nameof(comparison)) };
		public static bool CanReinforce(int worldActors, int createdThisTick, int count) =>
			worldActors >= 0 && createdThisTick >= 0 && count >= 0 && count <= 128 &&
			(long)worldActors + count <= 8192 && (long)createdThisTick + count <= 128;
		// Static source scenery has its own admission limit. Reserve the existing 8192-actor
		// dynamic budget, capped at 24576 total actors and 128 new actors per tick.
		public static bool CanReinforce(int worldActors, int createdThisTick, int count, int initialMapActors) =>
			initialMapActors >= 0 && initialMapActors <= 16384 && worldActors >= 0 && createdThisTick >= 0 &&
			count >= 0 && count <= 128 && (long)createdThisTick + count <= 128 &&
			(long)worldActors + count <= initialMapActors + 8192L;
		public static int MissingProduction(int desired, int owned, int queued)
		{
			if (desired < 0 || desired > 128 || owned < 0 || queued < 0) throw new ArgumentOutOfRangeException(nameof(desired));
			return (int)Math.Max(0L, desired - (long)owned - queued);
		}
	}
}

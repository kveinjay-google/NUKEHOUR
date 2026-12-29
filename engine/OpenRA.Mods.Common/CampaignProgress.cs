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
using System.Diagnostics;
using System.IO;
using System.Linq;
using OpenRA.Mods.Common.Traits;

namespace OpenRA.Mods.Common
{
	public static class CampaignProgress
	{
		internal static string FindMapSuccessor(string missionId, string currentUid, IEnumerable<MapPreview> maps)
		{
			if (string.IsNullOrWhiteSpace(missionId))
				return null;

			using var trace = DiagnosticTrace.Scope(DiagnosticSubsystem.Logic, "Campaign.FindSuccessor");
			var timer = Stopwatch.StartNew();
			var normalized = missionId.Trim();
			var checkedMaps = 0;
			var candidates = 0;
			var cold = 0;
			IEnumerable<(string MapUid, string Prerequisite)> Missions()
			{
				foreach (var map in maps)
				{
					checkedMaps++;
					if (map.Status != MapStatus.Available || map.Uid == currentUid || !map.IsMissionCandidate)
						continue;

					if (map.MissionPrerequisiteHint is string hint && !string.Equals(hint, normalized, StringComparison.OrdinalIgnoreCase))
						continue;

					// Reuse the browser's cached mission rules. Reading WorldActorInfo
					// before the filter would eagerly merge every skirmish map on iOS.
					candidates++;
					if (!map.ActorInfoLoaded)
						cold++;
					trace.Progress(candidates, checkedMaps);
					yield return (map.Uid, map.WorldActorInfo?.TraitInfoOrDefault<MissionDataInfo>()?.UnlockPrerequisite);
				}
			}

			var nextMap = FindSuccessor(missionId, Missions());
			Log.Write("debug", $"Campaign successor: checked={checkedMaps}, candidates={candidates}, cold={cold}, found={nextMap != null}, elapsedMs={timer.ElapsedMilliseconds}");
			return nextMap;
		}

		public static string FindSuccessor(string missionId, IEnumerable<(string MapUid, string Prerequisite)> availableMissions)
		{
			if (string.IsNullOrWhiteSpace(missionId))
				return null;

			var successors = availableMissions
				.Where(mission => string.Equals(mission.Prerequisite?.Trim(), missionId.Trim(), StringComparison.OrdinalIgnoreCase))
				.Select(mission => mission.MapUid).Distinct().Take(2).ToArray();
			return successors.Length == 1 ? successors[0] : null;
		}

		public static bool IsUnlocked(string prerequisite, IEnumerable<string> completedMissions)
		{
			if (string.IsNullOrWhiteSpace(prerequisite))
				return true;

			return completedMissions != null && completedMissions.Any(
				mission => string.Equals(mission?.Trim(), prerequisite.Trim(), StringComparison.OrdinalIgnoreCase));
		}

		public static string[] AddCompletion(IEnumerable<string> completedMissions, string missionId)
		{
			var result = (completedMissions ?? Array.Empty<string>())
				.Where(mission => !string.IsNullOrWhiteSpace(mission))
				.Select(mission => mission.Trim())
				.Distinct(StringComparer.OrdinalIgnoreCase)
				.ToList();

			if (string.IsNullOrWhiteSpace(missionId))
				return result.ToArray();

			var normalized = missionId.Trim();
			if (!result.Contains(normalized, StringComparer.OrdinalIgnoreCase))
				result.Add(normalized);

			return result.ToArray();
		}

		public static bool IsCompleted(string missionId, IEnumerable<string> completedMissions)
			=> !string.IsNullOrWhiteSpace(missionId) && completedMissions != null && completedMissions.Any(
				mission => string.Equals(mission, missionId, StringComparison.OrdinalIgnoreCase));

		static string ProgressDirectory => Path.Combine(Platform.SupportDir, "CampaignProgress", Game.ModData?.Manifest.Id ?? "ra2");

		public static string[] ReadCompletions(string directory)
		{
			if (!Directory.Exists(directory))
				return Array.Empty<string>();
			var completed = new List<string>();
			foreach (var path in Directory.EnumerateFiles(directory, "*.completed"))
			{
				var id = Path.GetFileNameWithoutExtension(path);
				if (File.ReadAllText(path).Trim() == id)
					completed.Add(id);
			}
			return completed.ToArray();
		}

		public static void PersistCompletion(string directory, string missionId)
		{
			var id = missionId?.Trim().ToLowerInvariant();
			if (string.IsNullOrEmpty(id) || id.Any(c => !(c is >= 'a' and <= 'z' or >= '0' and <= '9' or '-' or '_')))
				throw new ArgumentException("Invalid campaign mission identifier.", nameof(missionId));
			Directory.CreateDirectory(directory);
			var destination = Path.Combine(directory, id + ".completed");
			var temporary = destination + "." + Guid.NewGuid().ToString("N") + ".tmp";
			try
			{
				using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
				{
					var bytes = System.Text.Encoding.UTF8.GetBytes(id);
					stream.Write(bytes);
					stream.Flush(true);
				}
				File.Move(temporary, destination, true);
			}
			finally
			{
				if (File.Exists(temporary))
					File.Delete(temporary);
			}
		}

		public static bool IsCompleted(string missionId)
			=> IsCompleted(missionId, Game.Settings.Game.CompletedCampaignMissions) || IsCompleted(missionId, ReadCompletions(ProgressDirectory));

		public static bool IsUnlocked(string prerequisite)
			=> string.IsNullOrWhiteSpace(prerequisite) || IsCompleted(prerequisite);

		public static bool RecordCompleted(string missionId)
		{
			if (string.IsNullOrWhiteSpace(missionId))
				return false;

			PersistCompletion(ProgressDirectory, missionId);
			var current = Game.Settings.Game.CompletedCampaignMissions;
			var updated = AddCompletion(current, missionId);
			if (updated.SequenceEqual(current ?? Array.Empty<string>(), StringComparer.Ordinal))
				return false;

			Game.Settings.Game.CompletedCampaignMissions = updated;
			Game.Settings.Save();
			return true;
		}
	}
}

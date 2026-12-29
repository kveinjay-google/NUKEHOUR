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
using System.Collections.ObjectModel;
using System.Linq;
using OpenRA.Mods.Common.Traits;
using OpenRA.Mods.RA2.Traits;

namespace OpenRA.Mods.RA2.Missions
{
	public readonly struct Ra2BuildingWithProperty
	{
		public int BuildingIndex { get; }
		public int SelectionMode { get; }

		public Ra2BuildingWithProperty(int buildingIndex, int selectionMode)
		{
			BuildingIndex = buildingIndex;
			SelectionMode = selectionMode;
		}
	}

	public static class Ra2MissionRuntimeSemantics
	{
		static readonly int[] CampaignActions =
		{
			1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16, 17, 18, 19, 20, 21, 22, 23, 24,
			25, 26, 27, 28, 29, 30, 31, 32, 33, 34, 35, 36, 37, 38, 39, 40, 41, 42, 43, 44, 45, 46, 47, 48, 49, 50, 51, 52, 53, 54, 55, 56, 57, 58, 59,
			60, 61, 62, 63, 64, 65, 66, 67, 68, 69, 70, 71, 72, 73, 74, 75, 76, 77, 78, 79, 80, 81, 82, 83, 84, 85, 86, 87, 88, 89, 90, 91, 92, 93, 94, 95, 96, 97, 98, 99, 100, 101, 102, 103, 104, 105, 106, 107, 108, 109, 110, 111, 112, 113, 114, 115, 116, 117,
			118, 119, 120, 121, 122, 123, 124, 125, 126, 127, 128, 129, 130, 131, 132, 133, 134, 135, 136, 137, 138, 139, 140, 141, 142, 143, 144, 145,
		};

		static readonly int[] CampaignScripts =
		{
			0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16, 17, 18, 19, 20, 21, 22, 23, 24, 25, 26, 27, 28, 29, 30, 31, 32, 33, 34, 35, 36, 37, 38, 39, 40, 41, 42, 43, 44, 45, 46, 47,
			48, 49, 50, 51, 52, 53, 54, 55, 56, 57, 58, 59, 60, 61, 62, 63, 64,
		};

		static readonly int[] AlliedFirstMissionActions =
		{
			1, 2, 3, 4, 5, 7, 11, 12, 14, 17, 19, 21, 32, 36, 41, 46, 47, 48,
			53, 54, 55, 63, 74, 80, 99, 100, 101, 104, 108, 111, 113, 114, 115, 116, 117,
		};

		static readonly int[] AlliedFirstMissionScripts =
		{
			0, 1, 3, 5, 6, 8, 11, 19, 20, 37, 39, 46, 48, 49, 50,
		};

		public static IReadOnlyCollection<int> AlliedFirstMissionActionOpcodes { get; } =
			new ReadOnlyCollection<int>(AlliedFirstMissionActions);

		public static IReadOnlyCollection<int> AlliedFirstMissionScriptOpcodes { get; } =
			new ReadOnlyCollection<int>(AlliedFirstMissionScripts);

		public static IReadOnlyCollection<int> CampaignActionOpcodes { get; } =
			new ReadOnlyCollection<int>(CampaignActions);

		public static IReadOnlyCollection<int> CampaignScriptOpcodes { get; } =
			new ReadOnlyCollection<int>(CampaignScripts);

		public static bool HasUnsupportedOperations(Ra2MissionSource source)
			=> source != null && (
				source.Actions.Values.SelectMany(a => a.Operations).Any(o =>
					(o.Opcode != 0 && !CampaignActions.Contains(o.Opcode)) ||
					(o.Opcode == 88 && !RetailCampaignRuntime.SupportsWaypointParticleSystem(o.Parameters.ElementAtOrDefault(1)))) ||
				source.Events.Values.SelectMany(a => a.Operations).Any(o => !Ra2MissionEventSemantics.SupportedOpcodes.Contains(o.Opcode)) ||
				source.ScriptTypes.Values.SelectMany(s => s.Steps).Any(s => !CampaignScripts.Contains(s.Opcode)));

		public static int StartingCash(IEnumerable<int> retailCredits)
			=> Math.Max(0, retailCredits.DefaultIfEmpty(0).Max()) * 100;

		public static bool MatchesHouseDestruction(int opcode, bool battlefield, bool building, bool aircraft, bool naval)
			=> battlefield && (opcode switch
			{
				119 => true,
				120 => building,
				121 => !building && !aircraft && !naval,
				122 => !building && !aircraft && naval,
				_ => false,
			});

		public static int? SuperweaponChargePercentage(string raw)
			=> SuperweaponWaypointValue(raw, 2, 100);

		public static int? SuperweaponRechargeTicks(string raw)
			=> SuperweaponWaypointValue(raw, 6, SupportPowerInstance.MaximumRechargeTicks);

		// FinalAlert stores these numeric fields in the waypoint slot, often encoded as letters.
		static int? SuperweaponWaypointValue(string raw, int maxLetters, int maximum)
		{
			var value = int.TryParse(raw, out var number) ? number :
				raw?.Trim().Length <= maxLetters ? Ra2MissionSource.ParseWaypoint(raw) : -1;
			return value >= 0 && value <= maximum ? value : null;
		}

		public static int GuardDurationTicks(int tenthsOfMinute, int ticksPerSecond)
			=> Math.Max(0, tenthsOfMinute) * 6 * Math.Max(1, ticksPerSecond);

		public static int ScriptLineIndex(int oneBasedLine)
			=> Math.Max(0, oneBasedLine - 1);

		public static bool KeepPlayerInputAvailableDuringOpening(string mission)
			=> mission?.Equals("allied-01", StringComparison.OrdinalIgnoreCase) == true;

		public static bool FastTrackAlliedFirstFortControlTransfer(string mission, string trigger)
			=> KeepPlayerInputAvailableDuringOpening(mission) &&
				trigger?.Equals("0965E07C", StringComparison.OrdinalIgnoreCase) == true;

		public static Ra2BuildingWithProperty DecodeBuildingWithProperty(int selector)
			=> new Ra2BuildingWithProperty(selector & 0xFFFF, (selector >> 16) & 3);
	}
}

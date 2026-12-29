#region Copyright & License Information
/*
 * Copyright (c) The OpenRA Developers and Contributors
 * This file is part of OpenRA, which is free software. It is made
 * available to you under the terms of the GNU General Public License
 * as published by the Free Software Foundation, either version 3 of
 * the License, or (at your option) any later version.
 */
#endregion

using System.Collections.Generic;
using System.Collections.ObjectModel;

namespace OpenRA.Mods.RA2.Missions
{
	public static class Ra2MissionEventSemantics
	{
		static readonly int[] Supported =
		{
			0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16, 17, 18,
			19, 20, 21, 22, 23, 24, 25, 26, 27, 28, 29, 30, 31, 32, 33, 34, 35,
			36, 37, 38, 39, 40, 41, 42, 43, 44, 45, 46, 47, 48, 49, 50, 51, 52, 53, 54, 55, 56, 57, 58, 59, 60, 61,
		};

		static readonly HashSet<int> ParameterHouseOpcodes = new()
		{
			1, 3, 5, 9, 10, 11, 24, 30, 44, 53, 55, 56, 58, 59,
		};

		public static IReadOnlyCollection<int> SupportedOpcodes { get; } =
			new ReadOnlyCollection<int>(Supported);

		// A missing actor definition is an unsupported condition, not proof of absence.
		public static bool MatchesTypePresence(int opcode, bool knownType, bool exists)
			=> knownType && (opcode == 60 ? exists : opcode == 61 && !exists);

		public static bool MatchesHouseBuildingPresence(int opcode, bool knownHouse, bool knownType, bool exists)
			=> knownHouse && knownType && (opcode == 32 ? exists : opcode == 57 && !exists);

		public static string OwnerReference(int opcode, string triggerHouse, string parameter)
			=> ParameterHouseOpcodes.Contains(opcode) ? parameter : triggerHouse;
	}
}

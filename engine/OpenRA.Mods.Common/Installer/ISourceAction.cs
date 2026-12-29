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

namespace OpenRA.Mods.Common.Installer
{
	// Optional non-fatal publication details; successful actions must not throw to report rejected files.
	public interface ISourceActionWarnings
	{
		IReadOnlyList<string> Warnings { get; }
	}

	public interface ISourceAction
	{
		void RunActionOnSource(MiniYaml actionYaml, string path, ModData modData, List<string> extracted, Action<string> updateMessage);
	}
}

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

namespace OpenRA.Support
{
	public static class DisplayLinkRenderPolicy
	{
		// nextLogic already includes the interval for the tick about to run.
		// A pre-existing forced render is handled by the ordinary loop.
		public static bool IsLateFrameDue(long now, long nextLogic, long nextRender, bool forced) =>
			!forced && now >= nextLogic && now >= nextRender;

		// Waiting for orders must never count as advancing the world.
		public static bool CanPair(bool renderBeforeNextTick, int before, int after) =>
			renderBeforeNextTick && after == unchecked(before + 1);
		// Only a heavy, completed refresh may borrow a single main-loop turn.
		// Exclude light frames and long interruptions (e.g. a map transition).
		public static bool IsHeavyRefresh(double milliseconds) => milliseconds >= 28 && milliseconds <= 58;

		public static bool CanWake(long now, long nextLogic, long nextRender, int maxBehind,
			int timestep, bool pendingDraw, bool tickDue) =>
			timestep == 40 && tickDue && !pendingDraw && nextLogic >= 0 && nextRender >= 0 &&
			now >= nextLogic && now - nextLogic <= maxBehind && now >= nextRender;
	}
}

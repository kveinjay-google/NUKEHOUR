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

namespace OpenRA.Platforms.Default
{
	public static class MouseCoordinateMapper
	{
		public static int2 ToEffective(PlatformType platform, int2 position, float nativeScale, float effectiveScale)
		{
			// UIKit and Cocoa send window points, not drawable pixels. The native Retina
			// scale cancels here; only the user-selected UI scale changes pointer positions.
			var scale = platform == PlatformType.iOS || platform == PlatformType.OSX
				? nativeScale / effectiveScale : 1f / effectiveScale;
			return new int2(Round(position.X * scale), Round(position.Y * scale));
		}

		static int Round(float value) => (int)Math.Round(value, MidpointRounding.AwayFromZero);
	}
}

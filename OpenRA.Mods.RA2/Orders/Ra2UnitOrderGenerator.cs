// Copyright (c) The OpenRA Developers and Contributors
// This file is part of OpenRA, which is free software. It is made
// available to you under the terms of the GNU General Public License
// as published by the Free Software Foundation, either version 3 of
// the License, or (at your option) any later version.

using OpenRA.Mods.Common.Orders;

namespace OpenRA.Mods.RA2.Orders
{
	public sealed class Ra2UnitOrderGenerator : UnitOrderGenerator
	{
		protected override bool UseGroundMoveFormation => true;
	}
}

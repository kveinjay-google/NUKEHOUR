// Copyright (c) The OpenRA Developers and Contributors
// This file is part of OpenRA, which is free software. It is made
// available under the terms of the GNU General Public License
// as published by the Free Software Foundation, either version 3 of
// the License, or (at your option) any later version.

using OpenRA.Activities;

namespace OpenRA.Mods.Common.Traits
{
	// Checked both when an armament fires and when a delayed projectile is emitted.
	public interface IAttackDisabled
	{
		bool AttackDisabled { get; }
	}

	// An optional replacement for a mobile unit's ordinary production exit walk.
	public interface IProductionMoveOverride
	{
		Activity GetProductionMoveActivity(Actor self, int delay, CPos[] rallyPoint);
	}
}

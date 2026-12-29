// Copyright (c) The OpenRA Developers and Contributors
// Licensed under the GNU General Public License, version 3 or later.

using OpenRA.Activities;
using OpenRA.Primitives;
using OpenRA.Traits;

namespace OpenRA.Mods.Common.Traits
{
	public enum MobileMoveKind { Cell, Range, Follow, Adjacent, Enter, Onto, Local, Return }

	// Describes movement intent before Mobile chooses a walking activity.
	public sealed class MobileMoveRequest
	{
		public MobileMoveKind Kind;
		public Target Target;
		public CPos Cell;
		public WDist MinRange;
		public WDist MaxRange;
		public WVec Offset;
		public WPos? InitialTargetPosition;
		public WAngle? Facing;
		public Actor IgnoreActor;
		public bool NearestCell;
		public Color? TargetLineColor;
	}

	public interface IMobileMoveOverride
	{
		bool OverridesMovement { get; }
		Activity GetMoveActivity(Actor self, MobileMoveRequest request);
		int? EstimatedMoveDuration(WPos from, WPos to);
	}
}

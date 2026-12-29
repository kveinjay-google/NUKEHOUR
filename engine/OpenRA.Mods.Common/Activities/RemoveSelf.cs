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

using OpenRA.Activities;

namespace OpenRA.Mods.Common.Activities
{
	public interface INotifyActorDepartedMap
	{
		void ActorDepartedMap(Actor actor);
	}

	public class RemoveSelf : Activity
	{
		public override bool Tick(Actor self)
		{
			if (IsCanceling) return true;
			if (self.IsInWorld && !self.IsDead && self.OccupiesSpace != null && !self.World.Map.Contains(self.Location))
				foreach (var listener in self.World.WorldActor.TraitsImplementing<INotifyActorDepartedMap>())
					listener.ActorDepartedMap(self);

			self.Dispose();
			Cancel(self);
			return true;
		}
	}
}

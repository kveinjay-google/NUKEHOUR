// Copyright (c) The OpenRA Developers and Contributors. GPL-3.0-or-later.
namespace OpenRA.Mods.RA2.Traits
{
	// Per-commando state: an interrupted flight still occupies its slots until it leaves.
	public sealed class BorisAirstrikeState
	{
		public int Aircraft { get; private set; }
		public int Cooldown { get; private set; }
		int recharge;
		public int TryLaunch(bool elite)
		{
			if (Aircraft != 0 || Cooldown != 0)
				return 0;
			recharge = elite ? 50 : 100;
			return Aircraft = elite ? 4 : 2;
		}
		public void AircraftLeft()
		{
			if (Aircraft > 0 && --Aircraft == 0)
				Cooldown = recharge;
		}
		public void Tick()
		{
			if (Cooldown > 0)
				Cooldown--;
		}
	}
}

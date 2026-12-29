using System;

namespace OpenRA.iOS
{
	// Owned by the UIKit thread. Kept independent of UIKit so expiration and cleanup
	// can be tested without granting actual background time or running a simulator.
	public sealed class IosBackgroundTaskLease
	{
		readonly nint invalid;
		readonly Func<Action, nint> begin;
		readonly Action<nint> end;
		readonly Action expired;
		nint task;
		long generation;
		bool starting;

		public IosBackgroundTaskLease(nint invalid, Func<Action, nint> begin, Action<nint> end, Action expired)
		{
			this.invalid = invalid;
			this.begin = begin;
			this.end = end;
			this.expired = expired;
			task = invalid;
		}

		public void Begin()
		{
			if (starting || task != invalid) return;
			var current = ++generation;
			starting = true;
			nint acquired;
			try { acquired = begin(() => Expire(current)); }
			finally { starting = false; }
			if (generation == current) task = acquired;
			else if (acquired != invalid) end(acquired);
		}

		void Expire(long current)
		{
			if (generation != current) return;
			try { expired(); }
			finally { End(); }
		}

		public void End()
		{
			generation++;
			var previous = task;
			task = invalid;
			if (previous != invalid) end(previous);
		}
	}
}

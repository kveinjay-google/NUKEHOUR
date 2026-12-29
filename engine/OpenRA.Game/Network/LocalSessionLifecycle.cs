using System.Threading;

namespace OpenRA.Network
{
	// UI lifecycle and socket callbacks run on different threads. Terminal reasons
	// must survive late queued acknowledgements and later activation callbacks.
	public sealed class LocalSessionLifecycle
	{
		const int Active = 0, InactiveState = 1, Recovering = 2, Lost = 3, BackgroundLost = 4;
		int state;
		public bool InterruptedByBackground => Volatile.Read(ref state) == BackgroundLost;

		public void Inactive()
		{
			while (true)
			{
				var previous = Volatile.Read(ref state);
				if (previous >= Lost || Interlocked.CompareExchange(ref state, InactiveState, previous) == previous) return;
			}
		}

		public void Activated() => Interlocked.CompareExchange(ref state, Recovering, InactiveState);
		public void GameplayProgress() => Interlocked.CompareExchange(ref state, Active, Recovering);

		public void TransportLost()
		{
			while (true)
			{
				var previous = Volatile.Read(ref state);
				if (previous >= Lost) return;
				var next = previous == Active ? Lost : BackgroundLost;
				if (Interlocked.CompareExchange(ref state, next, previous) == previous) return;
			}
		}
	}
}

using System;
namespace OpenRA.Mods
{
	/// <summary>Serial reversible ownership change; presentation and UI publication are part of the transaction.</summary>
	public sealed class ModProfileRuntimeSwap<T> where T : class
	{
		readonly Func<T> current;
		readonly Action<T> publish;
		readonly Action<T> activate;
		readonly Action<T> notify;
		bool changing;
		public ModProfileRuntimeSwap(Func<T> current, Action<T> publish, Action<T> activate, Action<T> notify)
		{ this.current = current; this.publish = publish; this.activate = activate; this.notify = notify; }
		public T Apply(T next)
		{
			if (next == null) throw new ArgumentNullException(nameof(next));
			if (changing) throw new InvalidOperationException("Runtime change already in progress");
			var previous = current(); if (ReferenceEquals(previous, next)) return previous;
			changing = true;
			try { publish(next); activate(next); notify(next); return previous; }
			catch (Exception failure)
			{
				publish(previous);
				try { activate(previous); notify(previous); }
				catch (Exception rollback) { throw new AggregateException("Runtime activation and rollback failed", failure, rollback); }
				throw;
			}
			finally { changing = false; }
		}
	}
}

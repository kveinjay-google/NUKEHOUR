using System;
using System.Threading;
using System.Threading.Tasks;

namespace OpenRA.Mods
{
	/// <summary>Shared limit across a local client and its hosted server.</summary>
	public static class ModIoQueue
	{
		static readonly SemaphoreSlim Workers = new(2, 2);
		public static Task<T> Run<T>(Func<T> work, CancellationToken cancellation = default) => Task.Run(async () =>
		{
			await Workers.WaitAsync(cancellation).ConfigureAwait(false);
			try { cancellation.ThrowIfCancellationRequested(); return work(); }
			finally { Workers.Release(); }
		}, cancellation);
	}
}

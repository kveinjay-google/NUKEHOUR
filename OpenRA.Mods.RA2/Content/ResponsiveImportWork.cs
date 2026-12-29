using System;
using System.Threading.Tasks;

namespace OpenRA.Mods.RA2.Content
{
	public static class ResponsiveImportWork
	{
		// The host services lifecycle events only between CPU-only conversion work.
		// Progress and rendering remain on the caller. Always join before returning.
		public static void Run(Action work, Action progress, Action serviceEvents, Func<bool> isActive)
		{
			var task = Task.Run(work);
			try
			{
				while (!task.IsCompleted || !isActive())
				{
					serviceEvents();
					if (isActive()) progress();
				}
			}
			finally { task.GetAwaiter().GetResult(); }
			progress();
		}
	}
}

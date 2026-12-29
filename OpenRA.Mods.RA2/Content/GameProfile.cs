using System;
using System.IO;

namespace OpenRA.Mods.RA2.Content
{
	public sealed class GameProfile
	{
		public string RootPath { get; }
		public string PackageId { get; }
		public string Title { get; }
		public string RuntimeId { get; }
		public string EntryPoint { get; }
		public string ContentHash { get; }

		public GameProfile(string rootPath, string packageId, string title, string runtimeId, string entryPoint, string contentHash)
		{
			RootPath = Path.GetFullPath(rootPath ?? throw new ArgumentNullException(nameof(rootPath)));
			PackageId = packageId ?? throw new ArgumentNullException(nameof(packageId));
			Title = title ?? throw new ArgumentNullException(nameof(title));
			RuntimeId = runtimeId ?? throw new ArgumentNullException(nameof(runtimeId));
			EntryPoint = entryPoint ?? throw new ArgumentNullException(nameof(entryPoint));
			ContentHash = contentHash ?? throw new ArgumentNullException(nameof(contentHash));
		}
	}
}

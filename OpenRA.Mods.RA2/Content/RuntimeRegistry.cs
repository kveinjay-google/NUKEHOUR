using System;
using System.IO;

namespace OpenRA.Mods.RA2.Content
{
	public static class RuntimeRegistry
	{
		public static DemoRuntime Launch(GameProfile profile)
		{
			if (profile == null) throw new ArgumentNullException(nameof(profile));
			if (profile.RuntimeId != "nukehour-demo") throw new InvalidDataException("Unknown Demo runtime.");
			var installed = DemoValidator.ReadInstalled(profile.RootPath);
			var validated = installed.Profile(profile.RootPath);
			if (validated.PackageId != profile.PackageId || validated.Title != profile.Title ||
				validated.RuntimeId != profile.RuntimeId || validated.EntryPoint != profile.EntryPoint || validated.ContentHash != profile.ContentHash)
				throw new InvalidDataException("Demo profile identity no longer matches installed content.");
			return new DemoRuntime(installed.Map);
		}
	}
}

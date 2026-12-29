using System.Threading;

namespace OpenRA.Mods
{
	/// <summary>Implemented only by compiled host code, never loaded from a downloaded package.</summary>
	public interface IModProfileProvider
	{
		ModProfile Resolve(ModData baseRuntime, ModPackage package, string supportDirectory, CancellationToken cancellation);
	}
}

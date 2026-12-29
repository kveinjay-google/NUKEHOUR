using System.Collections.Generic;
using OpenRA.Traits;

namespace OpenRA.Saves
{
	// Marks a mod that saves complete world state instead of retaining order history.
	public interface IGameSaveSnapshotProviderInfo : ITraitInfoInterface { }

	public interface IGameSaveSnapshotClientRemap
	{
		void RemapSnapshotClients(IReadOnlyDictionary<int, int> mapping);
	}
}

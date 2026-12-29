namespace OpenRA.Traits
{
	/// <summary>
	/// Transfers constructor-owned resources from a fresh host trait to its restored replacement.
	/// Validation must leave both instances unchanged. Completion runs after the restored actor
	/// table is installed and must relinquish shared ownership before releasing discarded resources.
	/// </summary>
	[RequireExplicitImplementation]
	public interface IGameSaveSnapshotHostResource
	{
		void ValidateSnapshotHostResource(object restoredTrait);
		void TransferSnapshotHostResource(object restoredTrait);
	}
}

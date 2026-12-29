namespace OpenRA.Network
{
	// Keep the recorded checkpoint separate from the local simulation. A local
	// network echo must never count as confirmation of the saved world state.
	public sealed class GameSaveCheckpoint
	{
		(int Hash, ulong Defeated)? expected;
		(int Hash, ulong Defeated)? actual;

		public bool IsVerified => !IsFailed && expected.HasValue && expected == actual;
		public bool IsFailed { get; private set; }

		public void SetExpected(int hash, ulong defeated)
		{
			var value = (hash, defeated);
			IsFailed |= expected.HasValue && expected.Value != value;
			expected = value;
			Compare();
		}

		public void SetActual(int hash, ulong defeated)
		{
			var value = (hash, defeated);
			IsFailed |= actual.HasValue && actual.Value != value;
			actual = value;
			Compare();
		}

		void Compare()
		{
			IsFailed |= expected.HasValue && actual.HasValue && expected != actual;
		}
	}
}

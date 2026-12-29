using System;
using System.Collections.Generic;
using System.IO;
using OpenRA.Saves;
using OpenRA.Traits;

namespace OpenRA
{
	public sealed class GameSaveSnapshotHostResources
	{
		readonly List<(IGameSaveSnapshotHostResource Fresh, object Restored)> transfers = new();
		bool completed;

		GameSaveSnapshotHostResources() { }

		/// <summary>
		/// Captures and validates the resource handoff before the host's trait table is replaced.
		/// Each owner is matched by actor ID, concrete trait type and same-type ordinal.
		/// </summary>
		public static GameSaveSnapshotHostResources Prepare(World host, GameSaveSnapshotActor[] restoredActors)
		{
			if (host == null)
				throw new ArgumentNullException(nameof(host));
			if (restoredActors == null)
				throw new ArgumentNullException(nameof(restoredActors));
			if (host.Disposing || host.WorldTick != 0)
				throw new InvalidOperationException("Snapshot resources require a fresh world host.");

			var restored = new Dictionary<(uint Actor, Type Type, int Ordinal), object>();
			foreach (var entry in restoredActors)
			{
				if (entry?.Actor == null || entry.Actor.World != host || entry.Traits == null)
					throw new InvalidDataException("Invalid restored actor resource owner.");

				var ordinals = new Dictionary<Type, int>();
				foreach (var trait in entry.Traits)
				{
					if (trait == null)
						throw new InvalidDataException("Invalid restored trait resource owner.");
					var type = trait.GetType();
					ordinals.TryGetValue(type, out var ordinal);
					ordinals[type] = ordinal + 1;
					if (!restored.TryAdd((entry.Actor.ActorID, type, ordinal), trait))
						throw new InvalidDataException("Duplicate restored trait resource identity.");
				}
			}

			var handoff = new GameSaveSnapshotHostResources();
			var freshOrdinals = new Dictionary<(uint Actor, Type Type), int>();
			foreach (var pair in host.TraitDict.ActorsWithTrait<object>())
			{
				var type = pair.Trait.GetType();
				var identity = (pair.Actor.ActorID, type);
				freshOrdinals.TryGetValue(identity, out var ordinal);
				freshOrdinals[identity] = ordinal + 1;
				if (pair.Trait is not IGameSaveSnapshotHostResource owner)
					continue;
				if (!restored.TryGetValue((pair.Actor.ActorID, type, ordinal), out var replacement))
					throw new InvalidDataException($"Snapshot resource owner '{type.FullName}' is missing.");

				owner.ValidateSnapshotHostResource(replacement);
				if (!ReferenceEquals(owner, replacement))
					handoff.transfers.Add((owner, replacement));
			}

			return handoff;
		}

		/// <summary>
		/// Call immediately after installing the restored world roots, before map restoration or
		/// renderer construction can fail. The installed graph owns retained resources from here.
		/// All discarded owners are processed even if one cleanup reports an error.
		/// </summary>
		public void Complete()
		{
			if (completed)
				return;
			completed = true;

			List<Exception> errors = null;
			foreach (var transfer in transfers)
			{
				try
				{
					transfer.Fresh.TransferSnapshotHostResource(transfer.Restored);
				}
				catch (Exception error)
				{
					(errors ??= new List<Exception>()).Add(error);
				}
			}

			transfers.Clear();
			if (errors != null)
				throw new AggregateException("Snapshot host resource cleanup failed.", errors);
		}
	}
}

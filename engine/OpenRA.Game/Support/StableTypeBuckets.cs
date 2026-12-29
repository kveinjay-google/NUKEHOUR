using System;
using System.Collections.Generic;

namespace OpenRA.Support
{
	// Renderer-owned reusable grouping. Preserve LINQ GroupBy's first-seen key
	// and element order, without retaining frame renderables between draws.
	public sealed class StableTypeBuckets<T>
	{
		readonly Dictionary<Type, List<T>> buckets = new();
		readonly List<List<T>> active = new();

		public IReadOnlyList<List<T>> Build(IReadOnlyList<T> input, Func<T, Type> keySelector)
		{
			Clear();
			try
			{
				for (var i = 0; i < input.Count; i++)
				{
					var item = input[i];
					var key = keySelector(item);
					if (!buckets.TryGetValue(key, out var bucket))
						buckets.Add(key, bucket = new List<T>());
					if (bucket.Count == 0)
						active.Add(bucket);
					bucket.Add(item);
				}

				return active;
			}
			catch
			{
				Clear();
				throw;
			}
		}

		public void Clear()
		{
			for (var i = 0; i < active.Count; i++)
				active[i].Clear();
			active.Clear();
		}
	}
}

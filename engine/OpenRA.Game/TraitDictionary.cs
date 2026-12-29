#region Copyright & License Information
/*
 * Copyright (c) The OpenRA Developers and Contributors
 * This file is part of OpenRA, which is free software. It is made
 * available to you under the terms of the GNU General Public License
 * as published by the Free Software Foundation, either version 3 of
 * the License, or (at your option) any later version. For more
 * information, see COPYING.
 */
#endregion

using System;
using System.Collections.Generic;
using System.Linq;
using OpenRA.Primitives;
using OpenRA.Support;

namespace OpenRA
{
	static class ListExts
	{
		public static int BinarySearchMany(this List<Actor> list, uint searchFor)
		{
			var start = 0;
			var end = list.Count;
			while (start != end)
			{
				var mid = (start + end) / 2;
				if (list[mid].ActorID < searchFor)
					start = mid + 1;
				else
					end = mid;
			}

			return start;
		}
	}

	/// <summary>
	/// Provides efficient ways to query a set of actors by their traits.
	/// </summary>
	sealed class TraitDictionary
	{
		static readonly Func<Type, ITraitContainer> CreateTraitContainer = t =>
			(ITraitContainer)typeof(TraitContainer<>).MakeGenericType(t).GetConstructor(Type.EmptyTypes).Invoke(null);

		readonly Dictionary<Type, ITraitContainer> traits = new();
		int removalBatchDepth;
		bool hasBatchedRemovals;

		ITraitContainer InnerGet(Type t)
		{
			return traits.GetOrAdd(t, CreateTraitContainer);
		}

		TraitContainer<T> InnerGet<T>()
		{
			return (TraitContainer<T>)InnerGet(typeof(T));
		}

		public void PrintReport()
		{
			Log.AddChannel("traitreport", "traitreport.log");
			foreach (var t in traits.OrderByDescending(t => t.Value.Queries).TakeWhile(t => t.Value.Queries > 0))
				Log.Write("traitreport", $"{t.Key.Name}: {t.Value.Queries}");
		}

		public void AddTrait(Actor actor, object val)
		{
			var t = val.GetType();

			foreach (var i in t.GetInterfaces())
				InnerAdd(actor, i, val);
			foreach (var tt in t.BaseTypes())
				InnerAdd(actor, tt, val);
		}

		void InnerAdd(Actor actor, Type t, object val)
		{
			InnerGet(t).Add(actor, val);
		}

		static void CheckDestroyed(Actor actor)
		{
			if (actor.Disposed)
				throw new InvalidOperationException($"Attempted to get trait from destroyed object ({actor})");
		}

		public T Get<T>(Actor actor)
		{
			CheckDestroyed(actor);
			return InnerGet<T>().Get(actor);
		}

		public T GetOrDefault<T>(Actor actor)
		{
			CheckDestroyed(actor);
			return InnerGet<T>().GetOrDefault(actor);
		}

		public IEnumerable<T> WithInterface<T>(Actor actor)
		{
			CheckDestroyed(actor);
			return InnerGet<T>().GetMultiple(actor.ActorID);
		}

		public bool AnyTrait<T, TState>(Actor actor, TState state, Func<T, Actor, TState, bool> predicate)
		{
			CheckDestroyed(actor);
			if (predicate == null)
				throw new ArgumentNullException(nameof(predicate));

			return InnerGet<T>().Any(actor, state, predicate);
		}

		public bool HasAnyTrait<T>()
		{
			return traits.TryGetValue(typeof(T), out var container) && container.HasAny;
		}

		public IEnumerable<TraitPair<T>> ActorsWithTrait<T>()
		{
			return InnerGet<T>().All();
		}

		public IEnumerable<Actor> ActorsHavingTrait<T>()
		{
			return InnerGet<T>().Actors();
		}

		public IEnumerable<Actor> ActorsHavingTrait<T>(Func<T, bool> predicate)
		{
			return InnerGet<T>().Actors(predicate);
		}

		// Frame-end callbacks still see every removal immediately. Only the cost of
		// moving the surviving entries can be shared across consecutive removals.
		public void BeginActorRemovalBatch() { ++removalBatchDepth; }

		public void EndActorRemovalBatch()
		{
			if (removalBatchDepth == 0)
				throw new InvalidOperationException("No actor removal batch is active.");

			if (--removalBatchDepth != 0 || !hasBatchedRemovals)
				return;

			foreach (var t in traits)
				t.Value.FlushRemovals();

			hasBatchedRemovals = false;
		}

		public void RemoveActor(Actor a)
		{
			var defer = removalBatchDepth != 0;
			hasBatchedRemovals |= defer;
			foreach (var t in traits)
				t.Value.RemoveActor(a.ActorID, defer);
		}

		public void ApplyToActorsWithTrait<T>(Action<Actor, T> action)
		{
			InnerGet<T>().ApplyToAll(action, removalBatchDepth != 0);
		}

		public void ApplyToActorsWithTraitTimed<T>(Action<Actor, T> action, string text)
		{
			InnerGet<T>().ApplyToAllTimed(action, text, removalBatchDepth != 0);
		}

		interface ITraitContainer
		{
			void Add(Actor actor, object trait);
			void RemoveActor(uint actor, bool defer);
			void FlushRemovals();

			bool HasAny { get; }
			int Queries { get; }
		}

		sealed class TraitContainer<T> : ITraitContainer
		{
			readonly List<Actor> actors = new();
			readonly List<T> traits = new();
			List<(int Start, int End)> removals;
			bool pending;

			// Recheck after every yield or callback. Existing enumerators retain their
			// numeric index, just as they did when RemoveRange ran immediately.
			int Count
			{
				get
				{
					FlushRemovals();
					return actors.Count;
				}
			}

			int FindActor(uint actor)
			{
				FlushRemovals();
				return actors.BinarySearchMany(actor);
			}

			public bool HasAny => Count != 0;
			public int Queries { get; private set; }

			public void Add(Actor actor, object trait)
			{
				var insertIndex = FindActor(actor.ActorID + 1);
				actors.Insert(insertIndex, actor);
				traits.Insert(insertIndex, (T)trait);
			}

			public T Get(Actor actor)
			{
				var result = GetOrDefault(actor);
				if (result == null)
					throw new InvalidOperationException($"Actor {actor.Info.Name} does not have trait of type `{typeof(T)}`");

				return result;
			}

			public T GetOrDefault(Actor actor)
			{
				++Queries;
				var index = FindActor(actor.ActorID);
				if (index >= actors.Count || actors[index] != actor)
					return default;

				if (index + 1 < actors.Count && actors[index + 1] == actor)
					throw new InvalidOperationException($"Actor {actor.Info.Name} has multiple traits of type `{typeof(T)}`");

				return traits[index];
			}

			public IEnumerable<T> GetMultiple(uint actor)
			{
				// PERF: Custom enumerator for efficiency - using `yield` is slower.
				++Queries;
				return new MultipleEnumerable(this, actor);
			}

			public bool Any<TState>(Actor actor, TState state, Func<T, Actor, TState, bool> predicate)
			{
				++Queries;
				var it = new MultipleEnumerator(this, actor.ActorID);
				while (it.MoveNext())
					if (predicate(it.Current, actor, state))
						return true;

				return false;
			}

			sealed class MultipleEnumerable : IEnumerable<T>
			{
				readonly TraitContainer<T> container;
				readonly uint actor;
				public MultipleEnumerable(TraitContainer<T> container, uint actor) { this.container = container; this.actor = actor; }
				public IEnumerator<T> GetEnumerator() { return new MultipleEnumerator(container, actor); }
				System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() { return GetEnumerator(); }
			}

			struct MultipleEnumerator : IEnumerator<T>
			{
				readonly TraitContainer<T> container;
				readonly uint actor;
				int index;
				public MultipleEnumerator(TraitContainer<T> container, uint actor)
					: this()
				{
					this.container = container;
					this.actor = actor;
					Reset();
				}

				public void Reset() { index = container.FindActor(actor) - 1; }
				public bool MoveNext() { return ++index < container.Count && container.actors[index].ActorID == actor; }

				public readonly T Current
				{
					get
					{
						container.FlushRemovals();
						return container.traits[index];
					}
				}

				readonly object System.Collections.IEnumerator.Current => Current;
				public readonly void Dispose() { }
			}

			public IEnumerable<TraitPair<T>> All()
			{
				// PERF: Custom enumerator for efficiency - using `yield` is slower.
				++Queries;
				return new AllEnumerable(this);
			}

			public IEnumerable<Actor> Actors()
			{
				++Queries;
				Actor last = null;
				for (var i = 0; i < Count; i++)
				{
					var current = actors[i];
					if (current == last)
						continue;

					yield return current;
					last = current;
				}
			}

			public IEnumerable<Actor> Actors(Func<T, bool> predicate)
			{
				++Queries;
				Actor last = null;

				for (var i = 0; i < Count; i++)
				{
					var current = actors[i];
					if (current == last || !predicate(traits[i]))
						continue;

					yield return current;
					last = current;
				}
			}

			readonly struct AllEnumerable : IEnumerable<TraitPair<T>>
			{
				readonly TraitContainer<T> container;
				public AllEnumerable(TraitContainer<T> container) { this.container = container; }
				public IEnumerator<TraitPair<T>> GetEnumerator() { return new AllEnumerator(container); }
				System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() { return GetEnumerator(); }
			}

			struct AllEnumerator : IEnumerator<TraitPair<T>>
			{
				readonly TraitContainer<T> container;
				int index;
				public AllEnumerator(TraitContainer<T> container)
					: this()
				{
					this.container = container;
					Reset();
				}

				public void Reset() { index = -1; }
				public bool MoveNext() { return ++index < container.Count; }

				public readonly TraitPair<T> Current
				{
					get
					{
						container.FlushRemovals();
						return new(container.actors[index], container.traits[index]);
					}
				}

				readonly object System.Collections.IEnumerator.Current => Current;
				public readonly void Dispose() { }
			}

			public void RemoveActor(uint actor, bool defer)
			{
				var startIndex = actors.BinarySearchMany(actor);
				if (startIndex >= actors.Count || actors[startIndex].ActorID != actor)
					return;

				var endIndex = startIndex + 1;
				while (endIndex < actors.Count && actors[endIndex].ActorID == actor)
					endIndex++;

				// Subsequent removals search the same sorted, unmodified lists. A tail
				// removal requires no shifting if there are no pending ranges.
				if (defer && (endIndex != actors.Count || pending))
				{
					removals ??= new List<(int Start, int End)>();
					removals.Add((startIndex, endIndex));
					pending = true;
				}
				else
					RemoveRange(startIndex, endIndex - startIndex);
			}

			void RemoveRange(int start, int count)
			{
				actors.RemoveRange(start, count);
				traits.RemoveRange(start, count);
			}

			public void FlushRemovals()
			{
				if (pending)
					Compact();
			}

			void Compact()
			{
				if (removals.Count > 1)
					removals.Sort();

				// Move each surviving run once. Equal ranges are repeated removals
				// of the same actor and must only open a single gap.
				var (write, read) = removals[0];
				for (var i = 1; i < removals.Count; i++)
				{
					var (start, end) = removals[i];
					if (start > read)
					{
						var length = start - read;
#if NET5_0_OR_GREATER
						var actorSpan = System.Runtime.InteropServices.CollectionsMarshal.AsSpan(actors);
						var traitSpan = System.Runtime.InteropServices.CollectionsMarshal.AsSpan(traits);
						actorSpan.Slice(read, length).CopyTo(actorSpan.Slice(write));
						traitSpan.Slice(read, length).CopyTo(traitSpan.Slice(write));
#else
						for (var j = 0; j < length; j++)
						{
							actors[write + j] = actors[read + j];
							traits[write + j] = traits[read + j];
						}
#endif
						write += length;
					}

					read = Math.Max(read, end);
				}

				// RemoveRange moves the final run and clears the trailing references.
				RemoveRange(write, read - write);
				removals.Clear();
				pending = false;
			}

			public void ApplyToAll(Action<Actor, T> action, bool batched)
			{
				// Outside a frame-end drain any nested drain has flushed before the
				// action returns. Keep the common path free of per-trait flush checks.
				if (!batched)
				{
					for (var i = 0; i < actors.Count; i++)
						action(actors[i], traits[i]);

					return;
				}

				for (var i = 0; i < Count; i++)
					action(actors[i], traits[i]);
			}

			public void ApplyToAllTimed(Action<Actor, T> action, string text, bool batched)
			{
				var start = PerfTickLogger.GetTimestamp();
				var profiler = PerformanceCategoryProfiler.Global;
				var i = 0;
				if (Count != 0 && start == PerfTickLogger.TimestampDisabled && !DiagnosticTrace.DetailedSimulationEnabled)
				{
					// A trait can start category profiling mid-pass. Continue at the first
					// profiled trait, keeping the live list and the original tick timestamp.
					if (!batched)
					{
						for (; i < actors.Count && !profiler.Enabled; i++)
							action(actors[i], traits[i]);
					}
					else
					{
						for (; i < Count && !profiler.Enabled; i++)
							action(actors[i], traits[i]);
					}
				}

				for (; i < Count; i++)
				{
					var actor = actors[i];
					var trait = traits[i];
					if (DiagnosticTrace.DetailedSimulationEnabled)
					{
						using var trace = DiagnosticTrace.Scope(DiagnosticSubsystem.Simulation,
							$"World.TraitTick.{actor.Info.Name}#{actor.ActorID}.{trait.GetType().Name}");
						action(actor, trait);
					}
					else if (profiler.Enabled)
					{
						using (profiler.Measure(text, trait.GetType()))
							action(actor, trait);
					}
					else
						action(actor, trait);

					start = PerfTickLogger.LogLongTick(start, text, trait);
				}
			}
		}
	}
}

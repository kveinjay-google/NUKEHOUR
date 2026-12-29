#region Copyright & License Information
/*
 * Copyright (c) The OpenRA Developers and Contributors
 * This file is part of OpenRA, which is free software. It is made available
 * to you under the terms of the GNU General Public License as published by
 * the Free Software Foundation, either version 3 of the License, or
 * (at your option) any later version. For more information, see COPYING.
 */
#endregion

using System;
using System.Collections;
using System.Collections.Generic;

namespace OpenRA.Saves
{
	// Queries retained in simulation state use application-owned iterators. Their
	// source, callbacks and enumeration position are stable across CLR versions.
	public static class SnapshotQuery
	{
		public static IEnumerable<TResult> Select<TSource, TResult>(TSource[] source, Func<TSource, TResult> selector)
		{
			if (source == null)
				throw new ArgumentNullException(nameof(source));
			if (selector == null)
				throw new ArgumentNullException(nameof(selector));
			return new ArrayIterator<TSource, TResult>(source, null, selector);
		}

		public static IEnumerable<TSource> Where<TSource>(TSource[] source, Func<TSource, bool> predicate)
		{
			if (source == null)
				throw new ArgumentNullException(nameof(source));
			if (predicate == null)
				throw new ArgumentNullException(nameof(predicate));
			return new ArrayIterator<TSource, TSource>(source, predicate, null);
		}

		public static IEnumerable<TResult> WhereSelect<TSource, TResult>(TSource[] source,
			Func<TSource, bool> predicate, Func<TSource, TResult> selector)
		{
			if (source == null)
				throw new ArgumentNullException(nameof(source));
			ValidateCallbacks(predicate, selector);
			return new ArrayIterator<TSource, TResult>(source, predicate, selector);
		}

		public static IEnumerable<TResult> WhereSelect<TSource, TResult>(IEnumerable<TSource> source,
			Func<TSource, bool> predicate, Func<TSource, TResult> selector)
		{
			if (source == null)
				throw new ArgumentNullException(nameof(source));
			ValidateCallbacks(predicate, selector);
			return new EnumerableIterator<TSource, TResult>(source, predicate, selector);
		}

		static void ValidateCallbacks<TSource, TResult>(Func<TSource, bool> predicate, Func<TSource, TResult> selector)
		{
			if (predicate == null)
				throw new ArgumentNullException(nameof(predicate));
			if (selector == null)
				throw new ArgumentNullException(nameof(selector));
		}

		abstract class Iterator<TResult> : IEnumerable<TResult>, IEnumerator<TResult>
		{
			readonly int initialThreadId = Environment.CurrentManagedThreadId;
			protected int state;
			protected TResult current;

			public TResult Current => current;
			object IEnumerator.Current => Current;
			protected abstract Iterator<TResult> Clone();
			public abstract bool MoveNext();

			public IEnumerator<TResult> GetEnumerator()
			{
				var iterator = state == 0 && initialThreadId == Environment.CurrentManagedThreadId ? this : Clone();
				iterator.state = 1;
				return iterator;
			}

			IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
			void IEnumerator.Reset() => throw new NotSupportedException();

			public virtual void Dispose()
			{
				current = default;
				state = -1;
			}
		}

		sealed class ArrayIterator<TSource, TResult> : Iterator<TResult>
		{
			readonly TSource[] source;
			readonly Func<TSource, bool> predicate;
			readonly Func<TSource, TResult> selector;
			int index;

			public ArrayIterator(TSource[] source, Func<TSource, bool> predicate, Func<TSource, TResult> selector)
			{
				this.source = source;
				this.predicate = predicate;
				this.selector = selector;
			}

			protected override Iterator<TResult> Clone() => new ArrayIterator<TSource, TResult>(source, predicate, selector);

			// Once the retained iterator has completed, normal enumeration clones it.
			// A local traversal leaves its serialized cursor and nested consumers alone.
			public bool CanFold => state == -1 && selector != null;

			// First and active enumerations must retain their original snapshot cursor.
			// The fast path replaces a clone for unfiltered projections only.
			public bool CanCopySelection => state == -1 && selector != null && predicate == null;

			public TResult[] CopySelection()
			{
				if (source.Length == 0)
					return Array.Empty<TResult>();

				// A delayed projectile may retain this array after the next shot.
				var result = new TResult[source.Length];
				for (var i = 0; i < result.Length; i++)
					result[i] = selector(source[i]);

				return result;
			}

			public bool CanFilter => state == -1 && selector == null && predicate != null;
			public FilterCursor<TSource> OpenFilter() => new(source, predicate);

			public TAccumulate Fold<TAccumulate>(TAccumulate value, Func<TAccumulate, TResult, TAccumulate> apply)
			{
				foreach (var item in source)
					if (predicate == null || predicate(item))
						value = apply(value, selector(item));

				return value;
			}

			public override bool MoveNext()
			{
				if (state != 1)
					return false;
				while (index < source.Length)
				{
					var item = source[index++];
					if (predicate != null && !predicate(item))
						continue;
					current = selector == null ? (TResult)(object)item : selector(item);
					return true;
				}
				Dispose();
				return false;
			}
		}

		sealed class EnumerableIterator<TSource, TResult> : Iterator<TResult>
		{
			readonly IEnumerable<TSource> source;
			readonly Func<TSource, bool> predicate;
			readonly Func<TSource, TResult> selector;
			IEnumerator<TSource> enumerator;

			public EnumerableIterator(IEnumerable<TSource> source, Func<TSource, bool> predicate, Func<TSource, TResult> selector)
			{
				this.source = source;
				this.predicate = predicate;
				this.selector = selector;
			}

			protected override Iterator<TResult> Clone() => new EnumerableIterator<TSource, TResult>(source, predicate, selector);

			public override bool MoveNext()
			{
				if (state != 1)
					return false;
				enumerator ??= source.GetEnumerator();
				while (enumerator.MoveNext())
				{
					var item = enumerator.Current;
					if (!predicate(item))
						continue;
					current = selector(item);
					return true;
				}
				Dispose();
				return false;
			}

			public override void Dispose()
			{
				enumerator?.Dispose();
				enumerator = null;
				base.Dispose();
			}
		}

		// Only replace a clone. A first or active enumeration must keep its original
		// serialized cursor semantics. Each copy of the local cursor is independent.
		public static bool TryOpenFilter<T>(IEnumerable<T> query, out FilterCursor<T> cursor)
		{
			if (query is ArrayIterator<T, T> array && array.CanFilter)
			{
				cursor = array.OpenFilter();
				return true;
			}

			cursor = default;
			return false;
		}

		public struct FilterCursor<T>
		{
			readonly T[] source;
			readonly Func<T, bool> predicate;
			int index;

			internal FilterCursor(T[] source, Func<T, bool> predicate)
			{
				this.source = source;
				this.predicate = predicate;
				index = 0;
			}

			public bool TryNext(out T item)
			{
				while (index < source.Length)
				{
					item = source[index++];
					if (predicate(item))
						return true;
				}

				item = default;
				return false;
			}
		}

		public static TResult[] CopySelection<TSource, TResult>(IEnumerable<TResult> query)
		{
			if (query is ArrayIterator<TSource, TResult> array && array.CanCopySelection)
				return array.CopySelection();

			return System.Linq.Enumerable.ToArray(query);
		}

		public static TAccumulate Fold<TSource, TResult, TAccumulate>(IEnumerable<TResult> query,
			TAccumulate value, Func<TAccumulate, TResult, TAccumulate> apply)
		{
			if (query is ArrayIterator<TSource, TResult> array && array.CanFold)
				return array.Fold(value, apply);

			foreach (var item in query)
				value = apply(value, item);

			return value;
		}
	}
}

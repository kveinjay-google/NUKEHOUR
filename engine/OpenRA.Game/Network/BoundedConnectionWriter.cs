using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace OpenRA.Network
{
	public enum ConnectionWriteFailure { None, Overflow, Deadline, WriteFailure }

	// One asynchronous writer owns the stream. Limits include the active write.
	public sealed class BoundedConnectionWriter : IDisposable
	{
		public const int DefaultBatchLimit = 256;
		public const int DefaultByteLimit = 4 * 1024 * 1024;
		public const int DefaultDeadlineMilliseconds = 5000;
		readonly object gate = new();
		readonly Queue<(byte[] Data, long Timestamp)> pending = new();
		readonly SemaphoreSlim available = new(0);
		readonly CancellationTokenSource cancellation = new();
		readonly TaskCompletionSource<bool> shutdownFinished = new(TaskCreationOptions.RunContinuationsAsynchronously);
		readonly Stream stream;
		readonly Action close;
		readonly int batchLimit, byteLimit, deadlineMilliseconds, client;
		readonly bool ownedLocalSession;
		int batches, bytes, failureReason;
		public ConnectionWriteFailure FailureReason => (ConnectionWriteFailure)Volatile.Read(ref failureReason);
		bool completing, stopped;
		public Task Completion { get; }

		public BoundedConnectionWriter(Stream stream, Action close, int client = -1,
			int batchLimit = DefaultBatchLimit, int byteLimit = DefaultByteLimit,
			int deadlineMilliseconds = DefaultDeadlineMilliseconds, bool ownedLocalSession = false)
		{
			if (batchLimit < 1 || batchLimit > DefaultBatchLimit) throw new ArgumentOutOfRangeException(nameof(batchLimit));
			if (byteLimit < 1 || byteLimit > DefaultByteLimit) throw new ArgumentOutOfRangeException(nameof(byteLimit));
			if (deadlineMilliseconds < 1 || deadlineMilliseconds > DefaultDeadlineMilliseconds) throw new ArgumentOutOfRangeException(nameof(deadlineMilliseconds));
			this.stream = stream ?? throw new ArgumentNullException(nameof(stream));
			this.close = close ?? throw new ArgumentNullException(nameof(close));
			this.client = client;
			this.batchLimit = batchLimit;
			this.byteLimit = byteLimit;
			this.deadlineMilliseconds = deadlineMilliseconds;
			this.ownedLocalSession = ownedLocalSession;
			Completion = Task.Run(WriteLoop);
		}

		public bool Enqueue(byte[] data)
		{
			if (data == null) throw new ArgumentNullException(nameof(data));
			lock (gate)
			{
				if (stopped || completing) return false;
				if (batches < batchLimit && data.Length <= byteLimit - bytes)
				{
					pending.Enqueue(((byte[])data.Clone(), Stopwatch.GetTimestamp()));
					batches++;
					bytes += data.Length;
					available.Release();
					return true;
				}
			}

			RecordFailure(ConnectionWriteFailure.Overflow);
			Dispose();
			return false;
		}

		// The last accepted batch has already been enqueued. Completion closes the transport.
		public void Complete()
		{
			lock (gate)
			{
				if (stopped || completing) return;
				completing = true;
				// Leaving must still reclaim a blocked local writer. Normal local traffic
				// has no wall-clock deadline because both endpoints suspend with the app.
				if (ownedLocalSession) cancellation.CancelAfter(deadlineMilliseconds);
				available.Release();
			}
		}

		async Task WriteLoop()
		{
			try
			{
				while (true)
				{
					await available.WaitAsync(cancellation.Token).ConfigureAwait(false);
					(byte[] Data, long Timestamp) batch;
					lock (gate)
					{
						if (stopped || pending.Count == 0) break;
						batch = pending.Dequeue();
					}

					var age = (Stopwatch.GetTimestamp() - batch.Timestamp) * 1000d / Stopwatch.Frequency;
					if (!ownedLocalSession && age >= deadlineMilliseconds) throw new TimeoutException("Connection send queue deadline expired.");
					using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellation.Token);
					if (!ownedLocalSession) deadline.CancelAfter(TimeSpan.FromMilliseconds(deadlineMilliseconds - age));
					using (MultiplayerTiming.Measure(MultiplayerMetric.ClientSocketWrite, client, value: batch.Data.Length))
						await stream.WriteAsync(batch.Data.AsMemory(), deadline.Token).ConfigureAwait(false);
					lock (gate)
					{
						batches--;
						bytes -= batch.Data.Length;
					}
				}
			}
			catch (Exception ex) when (ex is IOException || ex is OperationCanceledException || ex is ObjectDisposedException || ex is TimeoutException || ex is InvalidOperationException)
			{
				// Closing the transport wakes the reader and enters the existing reconnect path.
				if (!cancellation.IsCancellationRequested)
					RecordFailure(ex is OperationCanceledException || ex is TimeoutException
						? ConnectionWriteFailure.Deadline : ConnectionWriteFailure.WriteFailure);
			}
			finally
			{
				try { Dispose(); }
				finally
				{
					await shutdownFinished.Task.ConfigureAwait(false);
					cancellation.Dispose();
					available.Dispose();
				}
			}
		}

		void RecordFailure(ConnectionWriteFailure reason)
		{
			if (Interlocked.CompareExchange(ref failureReason, (int)reason, 0) == 0)
			{
				MultiplayerTiming.Record(MultiplayerMetric.ClientSendFailure, client: client, value: (int)reason);
				Log.Write("client", $"[{DateTime.UtcNow:O}] Connection writer stopped: reason={reason}; ownedLocalSession={ownedLocalSession}.");
			}
		}

		public void Dispose()
		{
			lock (gate)
			{
				if (stopped) return;
				stopped = true;
				pending.Clear();
			}

			try { cancellation.Cancel(); }
			finally
			{
				try { close(); }
				finally { shutdownFinished.TrySetResult(true); }
			}
		}
	}
}

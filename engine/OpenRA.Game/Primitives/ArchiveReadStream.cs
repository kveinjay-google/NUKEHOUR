using System;
using System.IO;
using System.Threading;
using Microsoft.Win32.SafeHandles;

namespace OpenRA.Primitives
{
	// Positional reads keep an archive's index and bytes tied to the same open file,
	// even when an importer atomically replaces or removes its original pathname.
	sealed class ArchiveReadStream : Stream
	{
		sealed class FileLease : IDisposable
		{
			readonly SafeFileHandle source;
			public readonly SafeFileHandle Handle;
			int readers;
			int released = 1;

			public FileLease(FileStream stream)
			{
				source = stream.SafeFileHandle;
				var retained = false;
				source.DangerousAddRef(ref retained);
				try { Handle = new SafeFileHandle(source.DangerousGetHandle(), false); }
				catch { source.DangerousRelease(); throw; }
				released = 0;
			}

			public void Retain() => Interlocked.Increment(ref readers);
			public void Release()
			{
				if (Interlocked.Decrement(ref readers) == 0)
					Dispose();
			}

			public void Dispose()
			{
				if (Interlocked.Exchange(ref released, 1) != 0)
					return;
				Handle.Dispose();
				source.DangerousRelease();
				GC.SuppressFinalize(this);
			}

			~FileLease() => Dispose();
		}

		readonly FileLease lease;
		long position;
		bool disposed;

		public ArchiveReadStream(FileStream source) : this(new FileLease(source)) { }
		ArchiveReadStream(FileLease lease)
		{
			this.lease = lease;
			lease.Retain();
		}

		public ArchiveReadStream Clone()
		{
			if (disposed) throw new ObjectDisposedException(nameof(ArchiveReadStream));
			return new ArchiveReadStream(lease);
		}

		public override bool CanRead => !disposed;
		public override bool CanSeek => !disposed;
		public override bool CanWrite => false;
		public override long Length => RandomAccess.GetLength(lease.Handle);
		public override long Position
		{
			get => position;
			set
			{
				if (disposed) throw new ObjectDisposedException(nameof(ArchiveReadStream));
				if (value < 0) throw new ArgumentOutOfRangeException(nameof(value));
				position = value;
			}
		}

		public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));
		public override int Read(Span<byte> buffer)
		{
			if (disposed) throw new ObjectDisposedException(nameof(ArchiveReadStream));
			var count = RandomAccess.Read(lease.Handle, buffer, position);
			position += count;
			return count;
		}

		public override long Seek(long offset, SeekOrigin origin)
		{
			Position = checked(offset + (origin switch
			{
				SeekOrigin.Begin => 0,
				SeekOrigin.Current => Position,
				SeekOrigin.End => Length,
				_ => throw new ArgumentOutOfRangeException(nameof(origin))
			}));
			return Position;
		}

		public override void Flush() { }
		public override void SetLength(long value) => throw new NotSupportedException();
		public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
		protected override void Dispose(bool disposing)
		{
			if (!disposed)
			{
				disposed = true;
				lease.Release();
			}
			base.Dispose(disposing);
		}
	}
}

using System;
using System.IO;
using System.Threading;

namespace OpenRA.Mods.RA2.Content
{
	// Keeps a durable partial file. On reopening, compare its prefix against the
	// source (including non-seekable document providers) before appending anything.
	public static class ResumableImportCopy
	{
		public static void Copy(Func<Stream> openSource, string destination, long expectedSize,
			CancellationToken cancellationToken, Action<long> progress = null, int attempts = 3)
		{
			if (attempts < 1 || attempts > 3) throw new ArgumentOutOfRangeException(nameof(attempts));
			var partial = destination + ".partial";
			if (File.Exists(destination)) File.Move(destination, partial, true);
			var buffer = new byte[65536];
			var existing = new byte[buffer.Length];
			for (var attempt = 0; ; attempt++)
			{
				cancellationToken.ThrowIfCancellationRequested();
				try
				{
					using var input = openSource() ?? throw new IOException("Source stream unavailable.");
					using (var output = new FileStream(partial, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None))
					{
						long offset = 0;
						int read;
						while ((read = input.Read(buffer, 0, buffer.Length)) > 0)
						{
							cancellationToken.ThrowIfCancellationRequested();
							if (expectedSize >= 0 && offset + read > expectedSize)
								throw new InvalidDataException("Source size changed; reselect the source.");
							output.Position = offset;
							var matched = 0;
							while (matched < read)
							{
								var n = output.Read(existing, matched, read - matched);
								if (n == 0) break;
								matched += n;
							}
							if (matched != read || !buffer.AsSpan(0, read).SequenceEqual(existing.AsSpan(0, matched)))
							{
								output.Position = offset;
								output.Write(buffer, 0, read);
							}
							offset += read;
							progress?.Invoke(offset);
						}
						if (expectedSize >= 0 && offset != expectedSize)
							throw new EndOfStreamException("Source ended before its declared size.");
						cancellationToken.ThrowIfCancellationRequested();
						output.SetLength(offset);
						output.Flush(true);
					}
					File.Move(partial, destination, true);
					return;
				}
				catch (IOException) when (attempt + 1 < attempts)
				{
					cancellationToken.ThrowIfCancellationRequested();
				}
			}
		}
	}
}

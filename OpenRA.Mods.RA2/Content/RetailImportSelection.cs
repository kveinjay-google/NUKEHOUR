using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading;

namespace OpenRA.Mods.RA2.Content
{
	public sealed class RetailImportConflictException : IOException
	{
		public RetailImportConflictException(string message) : base(message) { }
	}

	// Streams may come from Android document providers: never require seeking,
	// never load a complete archive into memory, and do not identify editions by size.
	public static class RetailImportSelection
	{
		public static IReadOnlyList<T> Resolve<T>(IEnumerable<T> sources, Func<T, string> name,
			Func<T, long> size, Func<T, Stream> open, Func<T, string> location, CancellationToken cancellationToken)
		{
			var result = new List<T>();
			foreach (var group in sources.GroupBy(name, StringComparer.OrdinalIgnoreCase))
			{
				cancellationToken.ThrowIfCancellationRequested();
				var first = group.First();
				string firstHash = null;
				foreach (var other in group.Skip(1))
				{
					cancellationToken.ThrowIfCancellationRequested();
					if ((size(first) >= 0 && size(other) >= 0 && size(first) != size(other)) ||
						(firstHash ??= Fingerprint(first, size, open, cancellationToken)) != Fingerprint(other, size, open, cancellationToken))
						throw new RetailImportConflictException($"同名文件内容不同 / Conflicting versions: {group.Key}\n{location(first)}\n{location(other)}\n请选择一个版本或语言的游戏目录 / Select one edition or language folder.");
				}
				result.Add(first);
			}
			return result;
		}

		static string Fingerprint<T>(T source, Func<T, long> size, Func<T, Stream> open, CancellationToken token)
		{
			using var input = open(source) ?? throw new IOException("Cannot read resource / 无法读取资源");
			using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
			var buffer = new byte[65536];
			long length = 0;
			int read;
			while ((read = input.Read(buffer, 0, buffer.Length)) > 0)
			{
				token.ThrowIfCancellationRequested();
				length = checked(length + read);
				hash.AppendData(buffer, 0, read);
			}
			token.ThrowIfCancellationRequested();
			if (size(source) >= 0 && length != size(source))
				throw new IOException("Source size changed or read was incomplete / 源文件已变化或读取不完整，请重新选择目录。");
			return length + ":" + Convert.ToBase64String(hash.GetHashAndReset());
		}
	}
}

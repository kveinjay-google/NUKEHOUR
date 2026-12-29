using System;
using System.IO;
using System.Security.Cryptography;

namespace OpenRA.Network
{
	/// <summary>One disk-backed receiver. Caller must authorize room/epoch before every append.</summary>
	public sealed class RoomModDownload : IDisposable
	{
		public const int MaximumChunk = 256 * 1024;
		public const long MaximumArchive = 512L * 1024 * 1024;
		readonly FileStream stream;
		readonly ModTransferCache reservation;
		readonly string hash;
		readonly string path;
		string completedPath;
		readonly long length;
		bool complete;
		public string ArchiveHash => hash;
		public long Length => length;
		public long Offset => complete ? length : stream.Length;
		public RoomModDownload(string privateDirectory, string archiveSha256, long archiveBytes)
		{
			if (!RoomModTransaction.ValidDigest(archiveSha256) || archiveBytes <= 0 || archiveBytes > MaximumArchive)
				throw new InvalidDataException("Invalid archive identity or size.");
			hash = archiveSha256; length = archiveBytes;
			for (var current = Path.GetFullPath(privateDirectory); current != null; current = Path.GetDirectoryName(current))
				if ((Directory.Exists(current) || File.Exists(current)) && (File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0)
					throw new InvalidDataException("Transfer directory contains a link.");
			Directory.CreateDirectory(privateDirectory);
			if ((File.GetAttributes(privateDirectory) & FileAttributes.ReparsePoint) != 0) throw new InvalidDataException("Transfer directory cannot be a link.");
			path = Path.Combine(privateDirectory, hash + "-" + length + ".partial");
			if (File.Exists(path) && (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0) throw new InvalidDataException("Transfer file cannot be a link.");
			stream = new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, MaximumChunk);
			try
			{
				if (stream.Length > length) throw new InvalidDataException("Invalid saved transfer length.");
				reservation = new ModTransferCache(privateDirectory, length - stream.Length);
				CheckSpace(length - stream.Length);
				stream.Position = stream.Length;
			}
			catch { stream.Dispose(); reservation?.Dispose(); throw; }
		}
		void CheckSpace(long remaining)
		{
			var root = Path.GetDirectoryName(Path.GetFullPath(path));
			if (new DriveInfo(root).AvailableFreeSpace < remaining + 64L * 1024 * 1024)
				throw new IOException("Not enough storage for Mod download.");
		}
		public void Append(long offset, ReadOnlySpan<byte> bytes)
		{
			if (complete || offset != stream.Length || bytes.Length == 0 || bytes.Length > MaximumChunk || offset > length - bytes.Length)
				throw new InvalidDataException("Invalid Mod download chunk.");
			CheckSpace(length - offset);
			stream.Position = offset; stream.Write(bytes); stream.Flush();
		}
		public string Finish()
		{
			if (complete) return completedPath;
			if (stream.Length != length) throw new InvalidDataException("Mod download is incomplete.");
			stream.Flush(true); stream.Position = 0;
			using var sha = SHA256.Create();
			var actual = Convert.ToHexString(sha.ComputeHash(stream)).ToLowerInvariant();
			if (actual != hash)
			{
				stream.SetLength(0); stream.Flush(true);
				throw new InvalidDataException("Downloaded Mod checksum failed. Retry download.");
			}
			stream.Dispose();
			completedPath = Path.ChangeExtension(path, ".nhmod");
			if (File.Exists(completedPath) && (File.GetAttributes(completedPath) & FileAttributes.ReparsePoint) != 0)
				throw new InvalidDataException("Completed download cannot be a link.");
			File.Move(path, completedPath, true);
			complete = true; reservation.Dispose();
			return completedPath;
		}
		public void Dispose() { stream.Dispose(); reservation?.Dispose(); }
	}
}

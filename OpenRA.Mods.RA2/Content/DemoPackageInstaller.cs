using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace OpenRA.Mods.RA2.Content
{
	public static class DemoPackageInstaller
	{
		static string FirstPartyRoot(string contentRoot) => Path.Combine(Path.GetFullPath(contentRoot), "first-party");
		static string Current(string contentRoot) => Path.Combine(FirstPartyRoot(contentRoot), DemoValidator.PackageId);
		static string Previous(string contentRoot) => Path.Combine(FirstPartyRoot(contentRoot), ".demo-previous");

		public static void RecoverInterruptedPublication(string contentRoot)
		{
			DemoValidator.EnsureNoLinks(contentRoot); DemoValidator.EnsureNoLinks(FirstPartyRoot(contentRoot));
			var current = Current(contentRoot); var previous = Previous(contentRoot);
			DemoValidator.EnsureNoLinks(current); DemoValidator.EnsureNoLinks(previous);
			if (!Directory.Exists(current) && Directory.Exists(previous))
			{
				DemoValidator.ValidateInstalled(previous); Directory.Move(previous, current);
			}
		}

		public static GameProfile LoadInstalledProfile(string contentRoot)
		{
			RecoverInterruptedPublication(contentRoot);
			return Directory.Exists(Current(contentRoot)) ? DemoValidator.ValidateInstalled(Current(contentRoot)) : null;
		}

		public static async Task<string> StageBundledPackageAsync(string zipPath, string contentRoot, CancellationToken token)
		{
			DemoValidator.EnsureNoLinks(contentRoot); DemoValidator.EnsureNoLinks(zipPath);
			if (new FileInfo(zipPath).Length > DemoValidator.MaxArchiveBytes) throw new InvalidDataException("Demo bundle exceeds its limit.");
			var directory = Path.Combine(Path.GetFullPath(contentRoot), ".incoming", "demo-" + Guid.NewGuid().ToString("N"));
			DemoValidator.EnsureNoLinks(Path.GetDirectoryName(directory)); DemoValidator.EnsureNoLinks(directory); Directory.CreateDirectory(directory);
			var path = Path.Combine(directory, "NukeHourDemo.zip");
			try
			{
				using var input = File.OpenRead(zipPath); using var output = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None, 16384, true);
				var buffer = new byte[16384]; var total = 0; int read;
				while ((read = await input.ReadAsync(buffer, 0, buffer.Length, token).ConfigureAwait(false)) > 0)
				{
					total = checked(total + read); if (total > DemoValidator.MaxArchiveBytes) throw new InvalidDataException("Demo bundle exceeds its limit.");
					await output.WriteAsync(buffer, 0, read, token).ConfigureAwait(false);
				}
				token.ThrowIfCancellationRequested(); return path;
			}
			catch { Directory.Delete(directory, true); throw; }
		}

		public static void CleanupIncoming(string path)
		{
			if (string.IsNullOrEmpty(path)) return;
			var directory = Path.GetDirectoryName(Path.GetFullPath(path));
			if (Path.GetFileName(path) != "NukeHourDemo.zip" || !Path.GetFileName(directory).StartsWith("demo-", StringComparison.Ordinal) ||
				Path.GetFileName(Path.GetDirectoryName(directory)) != ".incoming") throw new ArgumentException("Not a staged Demo package.", nameof(path));
			DemoValidator.EnsureNoLinks(directory);
			if (Directory.Exists(directory)) Directory.Delete(directory, true);
		}

		internal static async Task<RetailImportResult> ImportAsync(RetailImportRequest request, CancellationToken token, Action<long, long> progress, Action<string> phase = null)
		{
			var staging = string.Empty;
			try
			{
				var source = request.SourceFiles.Single();
				var safety = PublicContentSafetyPolicy.ValidateImportFile(source);
				if (safety == ContentSafetyViolation.ExecutableContent) return Failure(RetailImportError.ExecutableContent, "Demo executable content is not accepted.");
				if (safety != ContentSafetyViolation.None) return Failure(RetailImportError.InvalidArchive, "Demo package must be a readable ZIP.");
				phase?.Invoke("Copying");
				var validated = DemoValidator.ReadArchive(source, token, phase);
				DemoValidator.EnsureNoLinks(request.ContentRoot);
				var receipt = DemoValidator.ProfileReceipt(validated);
				var required = validated.Files.Sum(file => (long)file.Value.Length) + receipt.Length;
				var available = request.AvailableBytes ?? new DriveInfo(Path.GetPathRoot(Path.GetFullPath(request.ContentRoot))).AvailableFreeSpace;
				if (available < required) return Failure(RetailImportError.InsufficientSpace, "Not enough free space to stage Demo content.");
				RecoverInterruptedPublication(request.ContentRoot);
				var firstParty = FirstPartyRoot(request.ContentRoot); DemoValidator.EnsureNoLinks(firstParty); Directory.CreateDirectory(firstParty);
				var stagingRoot = Path.Combine(firstParty, ".demo-staging"); DemoValidator.EnsureNoLinks(stagingRoot);
				Directory.CreateDirectory(stagingRoot);
				staging = Path.Combine(stagingRoot, Guid.NewGuid().ToString("N")); Directory.CreateDirectory(staging);
				long copied = 0;
				foreach (var file in validated.Files)
				{
					token.ThrowIfCancellationRequested();
					var destination = Path.Combine(staging, file.Key.Replace('/', Path.DirectorySeparatorChar));
					Directory.CreateDirectory(Path.GetDirectoryName(destination));
					await File.WriteAllBytesAsync(destination, file.Value, token).ConfigureAwait(false);
					copied += file.Value.Length; progress?.Invoke(copied, required);
				}
				await File.WriteAllBytesAsync(Path.Combine(staging, ".profile.json"), receipt, token).ConfigureAwait(false);
				progress?.Invoke(required, required);
				DemoValidator.ValidateInstalled(staging); progress?.Invoke(0, 0); token.ThrowIfCancellationRequested();
				phase?.Invoke("Publishing"); token.ThrowIfCancellationRequested();
				var current = Current(request.ContentRoot); var previous = Previous(request.ContentRoot);
				DemoValidator.EnsureNoLinks(current); DemoValidator.EnsureNoLinks(previous);
				if (Directory.Exists(previous)) Directory.Delete(previous, true);
				if (Directory.Exists(current)) Directory.Move(current, previous);
				try { Directory.Move(staging, current); staging = string.Empty; }
				catch { if (!Directory.Exists(current) && Directory.Exists(previous)) Directory.Move(previous, current); throw; }
				// Cleanup after publication cannot make a successful atomic install report failure.
				try { if (Directory.Exists(previous)) Directory.Delete(previous, true); }
				catch (IOException) { }
				catch (UnauthorizedAccessException) { }
				phase?.Invoke("Ready");
				return new RetailImportResult(true, RetailImportError.None, string.Empty, null, validated.Hashes, validated.Profile(current));
			}
			catch (OperationCanceledException) { return Failure(RetailImportError.Cancelled, "Demo import cancelled."); }
			catch (InvalidDataException e) { return Failure(RetailImportError.InvalidArchive, "Demo validation failed: " + e.Message); }
			catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is ArgumentException || e is NotSupportedException)
			{ return Failure(RetailImportError.IoFailure, "Demo import failed: " + e.Message); }
			finally
			{
				if (!string.IsNullOrEmpty(staging) && Directory.Exists(staging))
				{
					try { Directory.Delete(staging, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
				}
				var stagingRoot = Path.Combine(FirstPartyRoot(request.ContentRoot), ".demo-staging");
				try { if (Directory.Exists(stagingRoot) && !Directory.EnumerateFileSystemEntries(stagingRoot).Any()) Directory.Delete(stagingRoot); }
				catch (IOException) { } catch (UnauthorizedAccessException) { }
			}
		}

		static RetailImportResult Failure(RetailImportError error, string message) => new(false, error, message, null, new Dictionary<string, string>());
	}
}

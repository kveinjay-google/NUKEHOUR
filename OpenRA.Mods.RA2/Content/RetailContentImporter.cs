#region Copyright & License Information
/*
 * Copyright (c) The OpenRA Developers and Contributors
 * This file is part of OpenRA, which is free software. It is
 * made available under the terms of the GNU General Public License
 * as published by the Free Software Foundation, either version 3 of
 * the License, or (at your option) any later version. For more
 * information, see COPYING.
 */
#endregion

using System;
using System.Buffers;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;

namespace OpenRA.Mods.RA2.Content
{
	public sealed class RetailContentImporter
	{
		static readonly HashSet<string> CanonicalizedExtensions = new(StringComparer.OrdinalIgnoreCase)
		{
			".aud", ".bag", ".idx", ".map", ".mix", ".mpr", ".oramap", ".wav", ".yrm", ".zip",
		};

		static readonly SemaphoreSlim ImportGate = new(1, 1);

		readonly RetailContentCatalog catalog;

		public RetailContentImporter()
			: this(new RetailContentCatalog()) { }

		public RetailContentImporter(RetailContentCatalog catalog)
		{
			this.catalog = catalog ?? throw new ArgumentNullException(nameof(catalog));
		}

		public static void NormalizeInstalledContent(string contentRoot)
		{
			if (string.IsNullOrWhiteSpace(contentRoot))
				throw new ArgumentException("The content root is unavailable.", nameof(contentRoot));

			RecoverInterruptedPublication(contentRoot);
			var retailRoot = Path.Combine(Path.GetFullPath(contentRoot), "ra2");
			if (!Directory.Exists(retailRoot))
				return;

			var files = Directory.EnumerateFiles(retailRoot, "*", SearchOption.TopDirectoryOnly).ToArray();
			var duplicates = files
				.Where(path => CanonicalizedExtensions.Contains(Path.GetExtension(path)))
				.GroupBy(Path.GetFileName, StringComparer.OrdinalIgnoreCase)
				.FirstOrDefault(group => group.Count() > 1);
			if (duplicates != null)
				throw new IOException($"Conflicting retail content file names: {string.Join(", ", duplicates.Select(Path.GetFileName))}");

			foreach (var source in files)
			{
				if (!CanonicalizedExtensions.Contains(Path.GetExtension(source)))
					continue;

				var canonicalName = CanonicalName(source);
				if (Path.GetFileName(source).Equals(canonicalName, StringComparison.Ordinal))
					continue;

				var destination = Path.Combine(retailRoot, canonicalName);
				var temporary = Path.Combine(retailRoot, ".rename-" + Guid.NewGuid().ToString("N"));
				File.Move(source, temporary);
				try
				{
					File.Move(temporary, destination);
				}
				catch
				{
					if (!File.Exists(source) && File.Exists(temporary))
						File.Move(temporary, source);

					throw;
				}
			}
		}

		public static void RecoverInterruptedPublication(string contentRoot)
		{
			var current = Path.Combine(contentRoot, "ra2");
			var previous = Path.Combine(contentRoot, ".previous");
			if (!Directory.Exists(current) && Directory.Exists(previous))
				Directory.Move(previous, current);
		}

		static string SaveStorageVersion(string supportPath)
		{
			const string standard = "nukehour-storage-v1";
			const string unavailable = "无法确认当前 MOD，请重新选择后再导入 / Select a valid mod before importing saves.";
			// Never access Platform.SupportDir before engine startup. Doing so would
			// prevent the native launcher from overriding the default location.
			var live = Game.ModData;
			if (live?.Manifest?.Id == "ra2" && Path.TrimEndingDirectorySeparator(Path.GetFullPath(Platform.SupportDir)) == supportPath)
			{
				// The running rules are frozen until ModData is recreated.
				if (live.Manifest.IsClassicYuri != Game.UseClassicYuri ||
					live.RuntimeMapOverlay is LegacyModRuntimeOverlay { Fingerprint: not null, SelectedModId: null })
					throw new InvalidDataException(unavailable);

				return live.UserContentStorageVersion;
			}

			if (Game.UseClassicYuri)
				return Manifest.ClassicYuriStorageVersion;

			var directory = Path.Combine(supportPath, "Mods");
			var selection = Path.Combine(directory, "active.txt");
			try
			{
				if ((File.GetAttributes(directory) & FileAttributes.ReparsePoint) != 0 ||
					(File.GetAttributes(selection) & (FileAttributes.Directory | FileAttributes.ReparsePoint)) != 0)
					throw new InvalidDataException(unavailable);
			}
			catch (FileNotFoundException) { return standard; }
			catch (DirectoryNotFoundException) { return standard; }

			if (new FileInfo(selection).Length == 0)
				return standard;

			// Use the same bounded rules snapshot as ModData. ManagedMod.Id alone
			// does not include adapter version or changes to installed rule bytes.
			var overlay = new LegacyModRuntimeOverlay();
			try { overlay.Initialize(null, directory); }
			catch (Exception e) when (ThirdPartyMapImporter.Recoverable(e))
			{
				throw new InvalidDataException(unavailable, e);
			}

			if (overlay.SelectedModId == null || string.IsNullOrEmpty(overlay.Fingerprint))
				throw new InvalidDataException(unavailable);

			return RuntimeMapOverlayIdentity.StorageVersion(standard, overlay.Fingerprint);
		}

		public async Task<RetailImportResult> ImportAsync(
			RetailImportRequest request, CancellationToken cancellationToken, Action<long, long> progress = null, Action<string> phase = null)
		{
			try { await ImportGate.WaitAsync(cancellationToken).ConfigureAwait(false); }
			catch (OperationCanceledException) { return Failure(RetailImportError.Cancelled, "Import cancelled."); }
			try
			{
				if (request == null) throw new ArgumentNullException(nameof(request));
				var saves = request.SourceFiles.Where(OpenRA.Network.GameSavePackage.IsCandidate).ToArray();
				if (saves.Length != 0)
				{
					if (saves.Length != request.SourceFiles.Count)
						return Failure(RetailImportError.UnsupportedFile, "请分别导入存档和游戏资源 / Import saves and game resources separately.");
					var results = new List<RetailImportFileResult>();
					var supportPath = Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(Path.GetFullPath(request.ContentRoot)));
					cancellationToken.ThrowIfCancellationRequested();
					var storage = SaveStorageVersion(supportPath);
					foreach (var save in saves)
					{
						cancellationToken.ThrowIfCancellationRequested();
						try
						{
							OpenRA.Network.GameSavePackage.Import(save, supportPath, "ra2", storage);
							results.Add(new RetailImportFileResult(Path.GetFileName(save), save, RetailImportFileState.Imported, "存档已导入 / Save imported.", SafeLength(save)));
						}
						catch (Exception e) when (e is IOException || e is InvalidDataException || e is UnauthorizedAccessException || e is YamlException || e is FormatException || e is ArgumentException || e is InvalidOperationException)
						{
							results.Add(new RetailImportFileResult(Path.GetFileName(save), save, RetailImportFileState.Failed, e.Message, SafeLength(save)));
						}
					}

					var imported = results.Any(file => file.State == RetailImportFileState.Imported);
					return new RetailImportResult(imported, imported ? RetailImportError.None : RetailImportError.IoFailure,
						imported ? "存档已导入，可在读取存档中选择 / Save imported. Open Load Game to select it."
							: string.Join("\n", results.Select(file => file.Message)), null, null, files: results);
				}
				using var zip = new RetailZipImport(request.ContentRoot);
				var files = await zip.ExpandAsync(request, cancellationToken, progress, phase).ConfigureAwait(false);
				if (zip.ExtractedBytes > 0) phase?.Invoke("正在校验并保存资源 / Verifying and saving resources");
				zip.CheckSources(cancellationToken);
				return await ImportCoreAsync(new RetailImportRequest(files, request.ContentRoot,
					request.AvailableBytes.HasValue ? request.AvailableBytes.Value - zip.ExtractedBytes : null),
					zip, cancellationToken, progress, phase).ConfigureAwait(false);
			}
			catch (RetailZipSpaceException e) { return Failure(RetailImportError.InsufficientSpace, e.Message); }
			catch (OperationCanceledException) { return Failure(RetailImportError.Cancelled, "Import cancelled."); }
			catch (Exception e) when (e is IOException || e is InvalidDataException || e is UnauthorizedAccessException)
			{ return Failure(RetailImportError.IoFailure, e.Message); }
			finally { ImportGate.Release(); }
		}

		async Task<RetailImportResult> ImportCoreAsync(
			RetailImportRequest request, RetailZipImport zip, CancellationToken cancellationToken, Action<long, long> progress = null, Action<string> phase = null)
		{
			if (request == null)
				throw new ArgumentNullException(nameof(request));

			if (cancellationToken.IsCancellationRequested)
				return Failure(RetailImportError.Cancelled, "Import cancelled.");

			var skipped = request.SourceFiles
				.Where(path => !PublicContentSafetyPolicy.IsSupportedDataFileName(path))
				.Select(path => new RetailImportFileResult(Path.GetFileName(path), path,
					RetailImportFileState.Skipped, "无关文件，已跳过 / Not a supported game data file; skipped.", SafeLength(path)))
				.ToList();
			var supported = request.SourceFiles
				.Where(PublicContentSafetyPolicy.IsSupportedDataFileName)
				.ToArray();
			if (supported.Length == 0)
				return Failure(RetailImportError.UnsupportedFile,
					"未找到可导入的游戏资源，已跳过所有不相关文件。 / No supported game data files were selected; unrelated files were skipped.", files: skipped);

			var selected = new List<string>();
			RetailImportError selectionError = RetailImportError.None;
			foreach (var group in supported.GroupBy(Path.GetFileName, StringComparer.OrdinalIgnoreCase))
			{
				try
				{
					selected.AddRange(RetailImportSelection.Resolve(group, Path.GetFileName,
						path => new FileInfo(path).Length, File.OpenRead, path => path, cancellationToken));
				}
				catch (OperationCanceledException) { return Failure(RetailImportError.Cancelled, "Import cancelled.", files: skipped); }
				catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
				{
					selectionError = e is RetailImportConflictException ? RetailImportError.DuplicateFile : RetailImportError.IoFailure;
					skipped.AddRange(group.Select(path => new RetailImportFileResult(Path.GetFileName(path), path,
						RetailImportFileState.Failed, e.Message, SafeLength(path))));
				}
			}
			if (selected.Count == 0)
				return Failure(selectionError, "No readable, unambiguous files were selected.", files: skipped);
			request = new RetailImportRequest(selected, request.ContentRoot, request.AvailableBytes);

			try
			{
				var demos = request.SourceFiles.Where(DemoDetector.IsCandidate).ToArray();
				if (demos.Length != 0)
				{
					if (request.SourceFiles.Count != 1)
					{
						return Failure(RetailImportError.UnsupportedFile, "请分别导入演示包和游戏资源 / Import Demo and retail content separately.", files: skipped);
					}
					else
					{
						var demo = await DemoPackageInstaller.ImportAsync(request, cancellationToken, progress, phase).ConfigureAwait(false);
						var demoFile = request.SourceFiles.Single();
						var demoState = demo.Published ? RetailImportFileState.Imported : RetailImportFileState.Failed;
						var report = skipped.Concat(demo.Files).Append(new RetailImportFileResult(Path.GetFileName(demoFile), demoFile,
							demoState, demo.Message, SafeLength(demoFile), demo.Hashes.GetValueOrDefault(Path.GetFileName(demoFile))));
						return CopyWithFiles(demo, report);
					}
				}
			}
			catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
			{ return Failure(RetailImportError.IoFailure, e.Message, files: skipped); }

			RecoverInterruptedPublication(request.ContentRoot);
			var validation = Validate(request, out var validatedFiles, zip);
			if (validation != null)
				return CopyWithFiles(validation, skipped.Concat(validation.Files));

			// Only admitted files may replace installed data. Failed replacements leave the old file intact.
			skipped.AddRange(validatedFiles.Where(file => file.State == RetailImportFileState.Failed));
			validatedFiles = validatedFiles.Where(file => file.State == RetailImportFileState.Validated).ToList();
			request = new RetailImportRequest(validatedFiles.Select(file => file.SourcePath), request.ContentRoot, request.AvailableBytes);
			var contentRoot = Path.GetFullPath(request.ContentRoot);
			var stagingRoot = Path.Combine(contentRoot, ".staging");
			var staging = Path.Combine(stagingRoot, Guid.NewGuid().ToString("N"));
			var current = Path.Combine(contentRoot, "ra2");
			var previous = Path.Combine(contentRoot, ".previous");
			var hashes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
			string copyingSource = null;

			try
			{
				Directory.CreateDirectory(contentRoot);
				CleanStaging(stagingRoot);
				Directory.CreateDirectory(staging);
				if (Directory.Exists(current))
					foreach (var existing in Directory.EnumerateFiles(current, "*", SearchOption.TopDirectoryOnly))
						{
							cancellationToken.ThrowIfCancellationRequested();
							File.Copy(existing, Path.Combine(staging, CanonicalName(existing)));
						}

				var totalBytes = validatedFiles.Sum(file => file.Bytes);
				long copiedBytes = 0;
				var lastPercentage = -1;
				foreach (var source in request.SourceFiles)
				{
					cancellationToken.ThrowIfCancellationRequested();
					copyingSource = source;
					var name = CanonicalName(source);
					var destination = Path.Combine(staging, name);
					var temporary = Path.Combine(staging, ".copy-" + Guid.NewGuid().ToString("N"));
					try
					{
						var moved = zip.TryStage(source, temporary);
						var hash = await CopyAndHashAsync(moved ? temporary : source, moved ? null : temporary, cancellationToken, read =>
						{
							copiedBytes += read;
							var percentage = totalBytes > 0 ? (int)(copiedBytes * 100 / totalBytes) : 100;
							if (percentage != lastPercentage)
							{
								lastPercentage = percentage;
								progress?.Invoke(copiedBytes, totalBytes);
							}
						});
						cancellationToken.ThrowIfCancellationRequested();
						if (moved)
							zip.VerifyStaged(source, temporary, hash);

						// Keep the final name for content-specific validation, without touching the installed file.
						var checkDirectory = Path.Combine(staging, ".check-" + Guid.NewGuid().ToString("N"));
						Directory.CreateDirectory(checkDirectory);
						var checkedPath = Path.Combine(checkDirectory, name);
						File.Move(temporary, checkedPath);
						try
						{
							var check = Validate(new RetailImportRequest(new[] { checkedPath }, checkDirectory, long.MaxValue), out _);
							if (check != null) throw new InvalidDataException(check.Message);
							File.Move(checkedPath, destination, true);
							hashes[name] = hash;
						}
						finally { DeleteDirectory(checkDirectory); }
					}
					catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is InvalidDataException)
					{
						if (File.Exists(temporary)) File.Delete(temporary);
						skipped.Add(new RetailImportFileResult(name, source, RetailImportFileState.Failed, e.Message, SafeLength(source)));
					}
				}
				if (hashes.Count == 0)
				{
					DeleteDirectory(staging);
					return Failure(RetailImportError.IoFailure, "No selected files could be copied; installed resources were preserved.", files: skipped);
				}
				validatedFiles = validatedFiles.Where(file => hashes.ContainsKey(CanonicalName(file.SourcePath))).ToList();
				progress?.Invoke(0, 0); // Validation/publishing is not byte-counted.

				cancellationToken.ThrowIfCancellationRequested();
				Publish(staging, current, previous);
				var publishedStatus = catalog.Inspect(current);
				var importedFiles = validatedFiles.Select(file => new RetailImportFileResult(file.FileName, file.SourcePath,
					RetailImportFileState.Imported, "已导入 / Imported", file.Bytes, hashes.GetValueOrDefault(file.FileName)));
				var message = publishedStatus.CanLaunchBaseGame ? string.Empty :
					"有效文件已保存；缺少基础资源 / Valid files saved; missing base resources: " + string.Join(", ", publishedStatus.MissingBaseFiles);
				if (skipped.Any(file => file.State == RetailImportFileState.Failed))
					message += "\n部分文件被拒绝，有效文件已保留 / Some files were rejected; valid files were retained.";
				return new RetailImportResult(true, publishedStatus.CanLaunchBaseGame ? RetailImportError.None : RetailImportError.IncompleteBaseContent, message, publishedStatus, hashes,
					files: skipped.Concat(importedFiles));
			}
			catch (OperationCanceledException)
			{
				DeleteDirectory(staging);
				return Failure(RetailImportError.Cancelled, "Import cancelled.", hashes,
					files: skipped.Concat(validatedFiles.Select(file => new RetailImportFileResult(file.FileName, file.SourcePath,
						RetailImportFileState.Validated, "导入已取消，未安装 / Cancelled before publication; not installed.", file.Bytes, file.Sha256))));
			}
			catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
			{
				DeleteDirectory(staging);
				var files = validatedFiles.Select(file => new RetailImportFileResult(file.FileName, file.SourcePath,
					copyingSource == file.SourcePath ? RetailImportFileState.Failed : RetailImportFileState.Validated,
					copyingSource == file.SourcePath ? e.Message : "复制未完成 / Copy did not complete.", file.Bytes, file.Sha256));
				return Failure(RetailImportError.IoFailure, e.Message, hashes, skipped.Concat(files));
			}
		}

		static RetailImportResult Validate(RetailImportRequest request, out List<RetailImportFileResult> fileResults, RetailZipImport zip = null)
		{
			fileResults = new List<RetailImportFileResult>();
			var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
			long requiredBytes = zip?.ReserveBytes ?? 0;
			RetailImportResult firstFailure = null;
			foreach (var source in request.SourceFiles)
			{
				var name = string.IsNullOrEmpty(source) ? string.Empty : Path.GetFileName(source);
				RetailImportError error = RetailImportError.None;
				string message = string.Empty;
				long length = 0;
				if (string.IsNullOrEmpty(source) || !File.Exists(source))
				{ error = RetailImportError.IoFailure; message = $"Source file is missing: {source}"; }
				else if (!names.Add(name))
				{ error = RetailImportError.DuplicateFile; message = $"Duplicate file name: {name}"; }
				else
				{
					try
					{
						var safety = PublicContentSafetyPolicy.ValidateImportFile(source);
						if (safety == ContentSafetyViolation.ExecutableContent)
						{ error = RetailImportError.ExecutableContent; message = $"Executable content is not accepted: {name}"; }
						else if (safety != ContentSafetyViolation.None)
						{ error = RetailImportError.UnsupportedFile; message = $"Unsupported retail content file: {name}"; }
						else if (!RetailArchiveCompatibility.TryValidate(source, out var archiveError))
						{ error = RetailImportError.InvalidArchive; message = archiveError; }
						else if (RetailMapInstaller.IsOpenRaMapPackage(source) &&
							!RetailMapInstaller.TryValidateOpenRaMapPackage(source, out var mapError))
						{ error = RetailImportError.InvalidArchive; message = mapError; }
						if (error == RetailImportError.None && new[] { ".map", ".mpr", ".yrm" }.Contains(Path.GetExtension(source).ToLowerInvariant()))
							ThirdPartyMapAdmission.ValidateLegacyStructure(source);
						if (error == RetailImportError.None)
							length = new FileInfo(source).Length;
					}
					catch (Exception e) when (e is InvalidDataException || e is FormatException || e is InvalidOperationException)
					{ error = RetailImportError.InvalidArchive; message = e.Message; }
					catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
					{ error = RetailImportError.IoFailure; message = e.Message; }
				}

				fileResults.Add(new RetailImportFileResult(name, source,
					error == RetailImportError.None ? RetailImportFileState.Validated : RetailImportFileState.Failed,
					error == RetailImportError.None ? "校验通过 / Validation passed" : message, length));
				if (error != RetailImportError.None && firstFailure == null)
					firstFailure = Failure(error, name + ": " + message);
				if (error != RetailImportError.None)
					continue;

				try
				{
					// Private ZIP entries are already on disk. All external and retained files still need copies.
					if (zip?.Owns(source) != true)
						requiredBytes = checked(requiredBytes + length);
				}
				catch (OverflowException)
				{
					return CopyWithFiles(Failure(RetailImportError.InsufficientSpace, "Selected content size is invalid."), fileResults);
				}
			}
			if (firstFailure != null && !fileResults.Any(file => file.State == RetailImportFileState.Validated))
				return CopyWithFiles(firstFailure, fileResults);

			var current = Path.Combine(request.ContentRoot, "ra2");
			if (Directory.Exists(current))
				foreach (var retained in Directory.EnumerateFiles(current))
					{
						try { requiredBytes = checked(requiredBytes + new FileInfo(retained).Length); }
						catch (OverflowException) { return CopyWithFiles(Failure(RetailImportError.InsufficientSpace, "Content size exceeds the storage budget."), fileResults); }
					}

			// The second check must use the same volume as expansion, even for a mounted content directory.
			var availableBytes = request.AvailableBytes ?? (zip?.ReserveBytes > 0
				? new DriveInfo(Path.GetFullPath(request.ContentRoot)).AvailableFreeSpace : AvailableBytes(request.ContentRoot));
			return availableBytes < requiredBytes
				? CopyWithFiles(Failure(RetailImportError.InsufficientSpace, "Not enough free space to stage the selected content."), fileResults)
				: null;
		}

		static long SafeLength(string path)
		{
			try { return File.Exists(path) ? new FileInfo(path).Length : 0; }
			catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { return 0; }
		}

		static RetailImportResult CopyWithFiles(RetailImportResult result, IEnumerable<RetailImportFileResult> files)
			=> new(result.Published, result.Error, result.Message, result.Status,
				result.Hashes.ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.OrdinalIgnoreCase), result.Profile, files);

		static long AvailableBytes(string path)
		{
			var root = Path.GetPathRoot(Path.GetFullPath(path));
			return new DriveInfo(root).AvailableFreeSpace;
		}

		static string CanonicalName(string path) => Path.GetFileName(path).ToLowerInvariant();

		static async Task<string> CopyAndHashAsync(
			string source, string destination, CancellationToken cancellationToken, Action<int> copied)
		{
			using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
			using var input = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.Read, 64 * 1024, true);
			using var output = destination == null ? null : new FileStream(destination, FileMode.CreateNew, FileAccess.Write, FileShare.None, 64 * 1024, true);
			var buffer = ArrayPool<byte>.Shared.Rent(64 * 1024);
			try
			{
				int read;
				while ((read = await input.ReadAsync(buffer, 0, buffer.Length, cancellationToken)) != 0)
				{
					hash.AppendData(buffer, 0, read);
					if (output != null)
						await output.WriteAsync(buffer, 0, read, cancellationToken);
					copied(read);
				}
			}
			finally
			{
				ArrayPool<byte>.Shared.Return(buffer);
			}

			return BitConverter.ToString(hash.GetHashAndReset()).Replace("-", "").ToLowerInvariant();
		}

		static void Publish(string staging, string current, string previous)
		{
			DeleteDirectory(previous);
			var movedCurrent = false;
			try
			{
				if (Directory.Exists(current))
				{
					Directory.Move(current, previous);
					movedCurrent = true;
				}

				Directory.Move(staging, current);
				// Publication succeeded; leftover backup cleanup must not report import failure.
				try { DeleteDirectory(previous); }
				catch (IOException) { }
				catch (UnauthorizedAccessException) { }
			}
			catch
			{
				if (movedCurrent && !Directory.Exists(current) && Directory.Exists(previous))
					Directory.Move(previous, current);

				throw;
			}
		}

		static void CleanStaging(string stagingRoot)
		{
			if (Directory.Exists(stagingRoot))
			{
				RetailZipImport.CheckDirectory(stagingRoot);
				foreach (var path in Directory.EnumerateFileSystemEntries(stagingRoot).ToArray())
				{
					if (Directory.Exists(path))
						Directory.Delete(path, true);
					else
						File.Delete(path);
				}
			}
			else
				Directory.CreateDirectory(stagingRoot);
		}

		static void DeleteDirectory(string path)
		{
			if (Directory.Exists(path))
				Directory.Delete(path, true);
		}

		static RetailImportResult Failure(
			RetailImportError error, string message, IDictionary<string, string> hashes = null,
			IEnumerable<RetailImportFileResult> files = null)
		{
			return new RetailImportResult(false, error, message, null, hashes, files: files);
		}
	}
}

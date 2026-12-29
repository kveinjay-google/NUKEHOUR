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
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;

namespace OpenRA.Mods.RA2.Content
{
	public enum ContentState
	{
		Missing,
		Incomplete,
		Ready,
		Unsupported,
	}

	public enum RetailContentProfile
	{
		Incomplete,
		RedAlert2,
		CombinedCollection,
		SteamComplete, // Legacy value retained; publisher cannot be inferred from archives.
		CompleteCollection,
		YuriExpansion,
	}

	public sealed class RetailContentFileStatus
	{
		public string FileName { get; }
		public bool Imported { get; }

		public RetailContentFileStatus(string fileName, bool imported)
		{
			FileName = fileName ?? throw new ArgumentNullException(nameof(fileName));
			Imported = imported;
		}
	}

	public sealed class RetailContentStatus
	{
		public ContentState Base { get; }
		public ContentState Yuri { get; }
		public ContentState Audio { get; }
		public ContentState Maps { get; }
		public ContentState CampaignSources { get; }
		public IReadOnlyList<string> MissingBaseFiles { get; }
		public IReadOnlyList<string> MissingYuriFiles { get; }
		public IReadOnlyList<string> MissingAudioFiles { get; }
		public IReadOnlyList<string> MissingCampaignFiles { get; }
		public IReadOnlyList<RetailContentFileStatus> Files { get; }
		public IReadOnlyList<string> InvalidFiles { get; }
		public RetailContentProfile Profile { get; }

		public bool CanLaunchBaseGame => Base == ContentState.Ready;
		public bool CanLaunchYuriGame => CanLaunchBaseGame && Yuri == ContentState.Ready;
		public bool CanEnterGame => CanLaunchBaseGame && Maps == ContentState.Ready;
		public bool CanEnterCampaign { get; }

		public RetailContentStatus(
			ContentState baseState,
			ContentState yuriState,
			ContentState audioState,
			ContentState mapsState,
			ContentState campaignSourcesState,
			string[] missingBaseFiles,
			string[] missingYuriFiles,
			string[] missingAudioFiles,
			string[] missingCampaignFiles,
			bool canEnterCampaign,
			IEnumerable<RetailContentFileStatus> files,
			RetailContentProfile profile,
			IEnumerable<string> invalidFiles = null)
		{
			Base = baseState;
			Yuri = yuriState;
			Audio = audioState;
			Maps = mapsState;
			CampaignSources = campaignSourcesState;
			MissingBaseFiles = Array.AsReadOnly((string[])missingBaseFiles.Clone());
			MissingYuriFiles = Array.AsReadOnly((string[])missingYuriFiles.Clone());
			MissingAudioFiles = Array.AsReadOnly((string[])missingAudioFiles.Clone());
			MissingCampaignFiles = Array.AsReadOnly((string[])missingCampaignFiles.Clone());
			CanEnterCampaign = CanLaunchBaseGame && canEnterCampaign;
			Files = Array.AsReadOnly((files ?? throw new ArgumentNullException(nameof(files))).ToArray());
			Profile = profile;
			InvalidFiles = Array.AsReadOnly((invalidFiles ?? Array.Empty<string>()).ToArray());
		}
	}

	public enum RetailImportError
	{
		None,
		Cancelled,
		UnsupportedFile,
		ExecutableContent,
		InsufficientSpace,
		IncompleteBaseContent,
		DuplicateFile,
		InvalidArchive,
		IoFailure,
	}

	public enum RetailImportFileState
	{
		Imported,
		Skipped,
		Validated,
		Failed,
	}

	public sealed class RetailImportFileResult
	{
		public string FileName { get; }
		public string SourcePath { get; }
		public RetailImportFileState State { get; }
		public string Message { get; }
		public long Bytes { get; }
		public string Sha256 { get; }

		public RetailImportFileResult(string fileName, string sourcePath, RetailImportFileState state,
			string message, long bytes = 0, string sha256 = null)
		{
			FileName = fileName ?? throw new ArgumentNullException(nameof(fileName));
			SourcePath = sourcePath ?? string.Empty;
			State = state;
			Message = message ?? string.Empty;
			Bytes = bytes;
			Sha256 = sha256 ?? string.Empty;
		}
	}

	public sealed class RetailImportRequest
	{
		public IReadOnlyList<string> SourceFiles { get; }
		public string ContentRoot { get; }
		public long? AvailableBytes { get; }

		public RetailImportRequest(IEnumerable<string> sourceFiles, string contentRoot, long? availableBytes = null)
		{
			if (sourceFiles == null)
				throw new ArgumentNullException(nameof(sourceFiles));

			SourceFiles = Array.AsReadOnly(sourceFiles.ToArray());
			ContentRoot = contentRoot ?? throw new ArgumentNullException(nameof(contentRoot));
			AvailableBytes = availableBytes;
		}
	}

	public sealed class RetailImportResult
	{
		public bool Published { get; }
		public RetailImportError Error { get; }
		public string Message { get; }
		public RetailContentStatus Status { get; }
		public IReadOnlyDictionary<string, string> Hashes { get; }
		public GameProfile Profile { get; }
		public IReadOnlyList<RetailImportFileResult> Files { get; }

		public RetailImportResult(
			bool published,
			RetailImportError error,
			string message,
			RetailContentStatus status,
			IDictionary<string, string> hashes,
			GameProfile profile = null,
			IEnumerable<RetailImportFileResult> files = null)
		{
			Profile = profile;
			Published = published;
			Error = error;
			Message = message ?? string.Empty;
			Status = status;
			Hashes = new ReadOnlyDictionary<string, string>(
				new Dictionary<string, string>(hashes ?? new Dictionary<string, string>(), StringComparer.OrdinalIgnoreCase));
			Files = Array.AsReadOnly((files ?? Array.Empty<RetailImportFileResult>()).ToArray());
		}
	}
}

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using OpenRA.Mods.Common.Installer;
using OpenRA.Mods.RA2.Content;

namespace OpenRA.Mods.RA2.Installer
{
	public sealed class RetailImportSourceAction : ISourceAction, ISourceActionWarnings
	{
		public IReadOnlyList<string> Warnings { get; private set; } = Array.Empty<string>();

		public static RetailImportResult ImportDirectory(string source, string contentRoot, Action<string> updateMessage)
		{
			var files = Directory.EnumerateFiles(source, "*", SearchOption.TopDirectoryOnly)
				.Where(PublicContentSafetyPolicy.IsSupportedDataFileName).ToArray();
			var result = new RetailContentImporter().ImportAsync(
				new RetailImportRequest(files, contentRoot), CancellationToken.None,
				(copied, total) => updateMessage($"{(total == 0 ? 0 : copied * 100 / total)}%"),
				updateMessage).GetAwaiter().GetResult();
			if (!result.Published)
				throw new InvalidDataException(result.Message);

			return result;
		}

		public void RunActionOnSource(MiniYaml actionYaml, string path, ModData modData,
			List<string> extracted, Action<string> updateMessage)
		{
			var result = ImportDirectory(Path.Combine(path, actionYaml.Value),
				Path.Combine(Platform.SupportDir, "Content"), updateMessage);
			Warnings = result.Files.Where(file => file.State == RetailImportFileState.Failed)
				.Select(file => file.FileName + ": " + file.Message).ToArray();
			if (!string.IsNullOrWhiteSpace(result.Message))
				Warnings = new[] { result.Message }.Concat(Warnings).ToArray();
		}
	}
}

#region Copyright & License Information
/*
 * Copyright (c) The OpenRA Developers and Contributors
 * This file is part of OpenRA, which is free software. It is made
 * available to you under the terms of the GNU General Public License
 * as published by the Free Software Foundation, either version 3 of
 * the License, or (at your option) any later version. For more
 * information, see COPYING.
 */
#endregion

using System;
using OpenRA.FileFormats;

namespace OpenRA.Mods.Common.Widgets.Logic
{
	public static class ReplayUtils
	{
		[FluentReference]
		const string IncompatibleReplayTitle = "dialog-incompatible-replay.title";

		[FluentReference]
		const string IncompatibleReplayPrompt = "dialog-incompatible-replay.prompt";

		[FluentReference]
		const string IncompatibleReplayAccept = "dialog-incompatible-replay.confirm";

		[FluentReference]
		const string UnknownVersion = "dialog-incompatible-replay.prompt-unknown-version";

		[FluentReference]
		const string UnknownMod = "dialog-incompatible-replay.prompt-unknown-mod";

		[FluentReference("mod")]
		const string UnvailableMod = "dialog-incompatible-replay.prompt-unavailable-mod";

		[FluentReference("version")]
		const string IncompatibleVersion = "dialog-incompatible-replay.prompt-incompatible-version";

		[FluentReference("map")]
		const string UnvailableMap = "dialog-incompatible-replay.prompt-unavailable-map";

		static readonly Action DoNothing = () => { };

		public static bool PromptConfirmReplayCompatibility(ReplayMetadata replayMeta, ModData modData, Action onCancel = null, Action<string, object[]> showInline = null)
		{
			onCancel ??= DoNothing;
			bool Fail(string message, params object[] arguments)
			{
				if (showInline == null) return IncompatibleReplayDialog(modData, onCancel, message, arguments);
				showInline(message, arguments);
				return false;
			}

			if (replayMeta == null)
				return Fail(IncompatibleReplayPrompt);

			var version = replayMeta.GameInfo.Version;
			if (version == null)
				return Fail(UnknownVersion);

			var mod = replayMeta.GameInfo.Mod;
			if (mod == null)
				return Fail(UnknownMod);

			if (!Game.Mods.ContainsKey(mod))
				return Fail(UnvailableMod, "mod", mod);

			var manifest = modData.Manifest.Id == mod ? modData.Manifest : Game.Mods[mod];
			if (manifest.Metadata.CompatibilityOrVersion != version)
				return Fail(IncompatibleVersion, "version", ReplayCompatibilityPresentation.ReadableVersion(replayMeta.GameInfo.ProductVersion, version) ?? FluentProvider.GetMessage("replay-version-legacy"));

			if (replayMeta.GameInfo.MapPreview.Status != MapStatus.Available)
				return Fail(UnvailableMap, "map", replayMeta.GameInfo.MapTitle ?? FluentProvider.GetMessage("replay-map-unknown"));

			return true;
		}

		static bool IncompatibleReplayDialog(ModData modData, Action onCancel, string text, params object[] args)
		{
			ConfirmationDialogs.ButtonPrompt(
				modData, IncompatibleReplayTitle, text, textArguments: args, onCancel: onCancel, cancelText: IncompatibleReplayAccept);
			return false;
		}
	}
}

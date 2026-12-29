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
using System.Collections.Generic;
using System.IO;
using System.Text;
using OpenRA.FileSystem;

namespace OpenRA
{
	public static class FluentProvider
	{
		// Ensure thread-safety.
		static readonly object SyncObject = new();
		static readonly object InitializeSyncObject = new();
		static FluentBundle modFluentBundle;
		static FluentBundle mapFluentBundle;
		static string currentLanguage = LanguageSelectionPolicy.English;

		public static string CurrentLanguage
		{
			get
			{
				lock (SyncObject)
					return currentLanguage;
			}
		}

		static string[] WithLanguageOverrides(string[] paths, string language, IReadOnlyFileSystem fileSystem)
		{
			if (paths == null || string.IsNullOrEmpty(language) || language == "en")
				return paths;

			var combined = new List<string>(paths);
			foreach (var path in paths)
			{
				var directory = Path.GetDirectoryName(path)?.Replace('\\', '/');
				var filename = Path.GetFileName(path);
				if (string.IsNullOrEmpty(directory) || string.IsNullOrEmpty(filename))
					continue;

				var overridePath = $"{directory}/{language}/{filename}";
				if (fileSystem.Exists(overridePath))
					combined.Add(overridePath);
			}

			return combined.ToArray();
		}

		public sealed class Snapshot
		{
			internal FluentBundle ModBundle, MapBundle;
			internal string Language;
		}

		public static Snapshot Capture()
		{
			lock (SyncObject) return new Snapshot { ModBundle = modFluentBundle, MapBundle = mapFluentBundle, Language = currentLanguage };
		}

		public static void Restore(Snapshot snapshot)
		{
			if (snapshot == null) throw new ArgumentNullException(nameof(snapshot));
			lock (SyncObject)
			{ modFluentBundle = snapshot.ModBundle; mapFluentBundle = snapshot.MapBundle; currentLanguage = snapshot.Language; }
		}

		public static void Initialize(ModData modData, IReadOnlyFileSystem fileSystem) => Restore(Prepare(modData, fileSystem));

		// Builds translations without publishing any global state.
		public static Snapshot Prepare(ModData modData, IReadOnlyFileSystem fileSystem) => Prepare(modData.Manifest.FluentMessages, fileSystem);

		public static Snapshot Prepare(string[] messages, IReadOnlyFileSystem fileSystem)
		{
			lock (InitializeSyncObject)
			{
				var resolvedLanguage = LanguageSelectionPolicy.Resolve(
					Game.Settings?.Game?.Language,
					Game.Settings?.SystemLanguageTag);
				var culture = resolvedLanguage;
				var paths = WithLanguageOverrides(messages, resolvedLanguage, fileSystem);
				var nextModFluentBundle = new FluentBundle(culture, paths, fileSystem);
				FluentBundle nextMapFluentBundle = null;
				if (fileSystem is Map map && map.FluentMessageDefinitions != null)
				{
					var files = Array.Empty<string>();
					if (map.FluentMessageDefinitions.Value != null)
						files = FieldLoader.GetValue<string[]>("value", map.FluentMessageDefinitions.Value);

					string text = null;
					if (map.FluentMessageDefinitions.Nodes.Length > 0)
					{
						var builder = new StringBuilder();
						foreach (var node in map.FluentMessageDefinitions.Nodes)
							if (node.Key == "base64")
								builder.Append(Encoding.UTF8.GetString(Convert.FromBase64String(node.Value.Value)));

						text = builder.ToString();
					}

					nextMapFluentBundle = new FluentBundle(culture, files, fileSystem, text);
				}

				return new Snapshot { ModBundle = nextModFluentBundle, MapBundle = nextMapFluentBundle, Language = resolvedLanguage };
			}
		}

		public static string GetMessage(string key, params object[] args)
		{
			lock (SyncObject)
			{
				// By prioritizing mod-level fluent bundles we prevent maps from overwriting string keys. We do not want to
				// allow maps to change the UI nor any other strings not exposed to the map.
				if (modFluentBundle.TryGetMessage(key, out var message, args))
					return message;

				if (mapFluentBundle != null)
					return mapFluentBundle.GetMessage(key, args);

				return key;
			}
		}

		public static bool TryGetMessage(string key, out string message, params object[] args)
		{
			lock (SyncObject)
			{
				// By prioritizing mod-level bundle we prevent maps from overwriting string keys. We do not want to
				// allow maps to change the UI nor any other strings not exposed to the map.
				if (modFluentBundle.TryGetMessage(key, out message, args))
					return true;

				if (mapFluentBundle != null && mapFluentBundle.TryGetMessage(key, out message, args))
					return true;

				return false;
			}
		}

		/// <summary>Should only be used by <see cref="MapPreview"/>.</summary>
		internal static bool TryGetModMessage(string key, out string message, params object[] args)
		{
			lock (SyncObject)
			{
				return modFluentBundle.TryGetMessage(key, out message, args);
			}
		}
	}
}

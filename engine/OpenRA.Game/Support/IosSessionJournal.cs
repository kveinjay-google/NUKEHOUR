#region Copyright & License Information
/*
 * Copyright (c) The OpenRA Developers and Contributors
 * This file is part of OpenRA, which is free software. It is
 * made available under the terms of the GNU General Public License
 * as published by the Free Software Foundation, either version 3 of
 * the License, or (at your option) any later version.
 */
#endregion

using System;
using System.IO;

namespace OpenRA
{
	// Process lifetime, independent of world teardown or engine restarts.
	public sealed class IosSessionJournal
	{
		const int Limit = 512 * 1024;
		readonly object gate = new();
		readonly string path;
		readonly string previous;
		readonly string session = Guid.NewGuid().ToString("N");
		bool ended;

		public IosSessionJournal(string directory)
		{
			path = Path.Combine(directory, "ios-session.log");
			previous = Path.Combine(directory, "ios-session-previous.log");
			Record("launch", "previous=" + PreviousEnd());
		}

		string PreviousEnd()
		{
			try
			{
				if (!File.Exists(path))
					return "unavailable";

				// A missing UIKit callback is ambiguous (suspension, force quit, OS kill, crash).
				using var input = File.OpenRead(path);
				input.Seek(Math.Max(0, input.Length - 4096), SeekOrigin.Begin);
				using var reader = new StreamReader(input);
				var tail = reader.ReadToEnd().TrimEnd();
				var last = tail.Substring(tail.LastIndexOf('\n') + 1);
				if (last.Contains(" event=will-terminate "))
					return "will-terminate";
				if (last.Contains(" event=unhandled-terminating "))
					return "unhandled-terminating";
			}
			catch { }

			return "unknown";
		}

		public static string Resources(Func<string> sampler)
		{
			try
			{
				var value = sampler?.Invoke();
				if (!string.IsNullOrEmpty(value))
					return value;
			}
			catch { }

			return "resources=unavailable";
		}

		public void Sample(string details, Func<string> sampler)
		{
			var resources = Resources(sampler);
			Record("sample", $"{details} managedBytes={GC.GetTotalMemory(false)} {resources}");
		}

		public void Record(string kind, string details = null)
		{
			lock (gate)
			{
				if (ended)
					return;

				try
				{
					var info = new FileInfo(path);
					if (info.Exists && info.Length >= Limit)
						File.Move(path, previous, true);

					File.AppendAllText(path, $"{DateTime.UtcNow:O} session={session} event={kind} " +
						$"pid={Environment.ProcessId} {details}{Environment.NewLine}");
					ended = kind == "will-terminate" || kind == "unhandled-terminating";
				}
				catch
				{
					// Optional evidence. No recursion into Log or the crash handler on failure.
				}
			}
		}
	}
}

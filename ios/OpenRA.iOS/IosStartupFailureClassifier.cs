using System;
using System.IO;
using System.Collections.Generic;

namespace OpenRA.iOS;

enum IosStartupFailureCategory
{
	General,
	Graphics,
	Network,
	Content,
	Map,
	Memory,
	Runtime
}

readonly record struct IosStartupFailureInfo(string Code, IosStartupFailureCategory Category);

static class IosStartupFailureClassifier
{
	internal static IEnumerable<Exception> Enumerate(Exception error)
	{
		var pending = new Stack<Exception>();
		var seen = new HashSet<Exception>(ReferenceEqualityComparer.Instance);
		pending.Push(error);
		while (pending.Count > 0 && seen.Count < 128)
		{
			var current = pending.Pop();
			if (!seen.Add(current))
				continue;
			yield return current;
			if (current is AggregateException aggregate)
			{
				for (var i = Math.Min(aggregate.InnerExceptions.Count, 128) - 1; i >= 0; i--)
					pending.Push(aggregate.InnerExceptions[i]);
			}
			else if (current.InnerException != null)
				pending.Push(current.InnerException);
		}
	}

	public static IosStartupFailureInfo Classify(Exception error)
	{
		// Memory failure wins even when a wrapper mentions graphics or content.
		foreach (var current in Enumerate(error))
			if (current is OutOfMemoryException)
				return new IosStartupFailureInfo("NH-IOS-MEM-4001", IosStartupFailureCategory.Memory);

		foreach (var current in Enumerate(error))
		{
			var result = ClassifyNode(current);
			if (result.Category != IosStartupFailureCategory.General)
				return result;
		}

		return new IosStartupFailureInfo("NH-IOS-START-0001", IosStartupFailureCategory.General);
	}

	internal static string SafeMessage(Exception error)
	{
		if (error is AggregateException aggregate)
			return $"Aggregate failure ({aggregate.InnerExceptions.Count} inner exceptions); see individual causes";
		try { return error.Message ?? string.Empty; }
		catch (Exception) { return "[message unavailable: exception getter failed]"; }
	}

	internal static IosStartupFailureInfo ClassifyNode(Exception current)
	{
		if (current is OutOfMemoryException)
			return new IosStartupFailureInfo("NH-IOS-MEM-4001", IosStartupFailureCategory.Memory);

		var message = SafeMessage(current);
		if (current is InvalidProgramException ||
			message.Contains("shader", StringComparison.OrdinalIgnoreCase) ||
			message.Contains("OpenGL", StringComparison.OrdinalIgnoreCase) ||
			message.Contains("Native Metal", StringComparison.OrdinalIgnoreCase) ||
			message.Contains("CAMetalLayer", StringComparison.OrdinalIgnoreCase) ||
			message.Contains("OpenRAMetal", StringComparison.OrdinalIgnoreCase) ||
			message.Contains(".metallib", StringComparison.OrdinalIgnoreCase))
			return new IosStartupFailureInfo("NH-IOS-GFX-1001", IosStartupFailureCategory.Graphics);

		if (current is ExecutionEngineException ||
			message.Contains("aot-only mode", StringComparison.OrdinalIgnoreCase))
			return new IosStartupFailureInfo("NH-IOS-RUNTIME-5001", IosStartupFailureCategory.Runtime);

		if (message.Contains("disconnected client", StringComparison.OrdinalIgnoreCase) ||
			message.Contains("connection", StringComparison.OrdinalIgnoreCase) &&
			current.GetType().Namespace?.StartsWith("OpenRA.Network", StringComparison.Ordinal) == true)
			return new IosStartupFailureInfo("NH-IOS-NET-2001", IosStartupFailureCategory.Network);

		if (message.Contains("Could not find map", StringComparison.OrdinalIgnoreCase) ||
			message.Contains("map is unavailable", StringComparison.OrdinalIgnoreCase) ||
			message.Contains("map package", StringComparison.OrdinalIgnoreCase))
			return new IosStartupFailureInfo("NH-IOS-MAP-3101", IosStartupFailureCategory.Map);

		if (current is IOException || current is UnauthorizedAccessException ||
			message.Contains("MIX", StringComparison.OrdinalIgnoreCase) ||
			message.Contains("content", StringComparison.OrdinalIgnoreCase))
			return new IosStartupFailureInfo("NH-IOS-CONTENT-3001", IosStartupFailureCategory.Content);
		return new IosStartupFailureInfo("NH-IOS-START-0001", IosStartupFailureCategory.General);
	}
}

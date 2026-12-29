using System;
using System.Collections.Generic;
using System.IO;

namespace OpenRA.Platforms.Default
{
	static class MetalShaderPrograms
	{
		// Order is the native draw-packet ABI program index.
		static readonly (string Vertex, string Fragment)[] Programs =
		{
			("combined", "combined"),
			("model", "model"),
			("postprocess", "postprocess_tint"),
			("postprocess", "postprocess_flash"),
			("postprocess", "postprocess_chronoshift"),
			("postprocess", "postprocess_menufade"),
			("postprocess_textured", "postprocess_textured_vortex")
		};

		internal static int Resolve(string vertex, string fragment)
		{
			for (var i = 0; i < Programs.Length; i++)
				if (Programs[i].Vertex == vertex && Programs[i].Fragment == fragment)
					return i;
			throw new NotSupportedException($"Native Metal shader mapping is missing for {vertex}/{fragment}.");
		}

		internal static void ValidateAssets(string engineDirectory)
		{
			var directory = Path.Combine(engineDirectory, "glsl");
			if (!Directory.Exists(directory))
				throw new NotSupportedException($"Native Metal shader coverage cannot be verified: missing {directory}.");

			var expected = new HashSet<string>(StringComparer.Ordinal);
			foreach (var program in Programs)
			{
				expected.Add(program.Vertex + ".vert");
				expected.Add(program.Fragment + ".frag");
			}

			var unknown = new List<string>();
			foreach (var path in Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories))
			{
				var extension = Path.GetExtension(path);
				if (!extension.Equals(".vert", StringComparison.OrdinalIgnoreCase) &&
					!extension.Equals(".frag", StringComparison.OrdinalIgnoreCase))
					continue;
				var relative = Path.GetRelativePath(directory, path);
				if (!expected.Remove(relative))
					unknown.Add(relative);
			}

			if (unknown.Count == 0 && expected.Count == 0)
				return;
			unknown.Sort(StringComparer.Ordinal);
			var missing = new List<string>(expected);
			missing.Sort(StringComparer.Ordinal);
			throw new NotSupportedException("Native Metal shader asset coverage failed. Unknown assets: " +
				string.Join(", ", unknown) + ". Missing assets: " + string.Join(", ", missing) + ".");
		}
	}
}

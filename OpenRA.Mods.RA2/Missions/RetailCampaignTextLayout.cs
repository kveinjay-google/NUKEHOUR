using System;
using System.Globalization;
using System.Text;

namespace OpenRA.Mods.RA2.Missions
{
	public static class RetailCampaignTextLayout
	{
		// Fallback after normal word wrapping: Chinese has no word spaces.
		// Preserve grapheme clusters, existing lines and all visible characters.
		public static string WrapLongLines(string text, int width, Func<string, int> measure)
		{
			if (string.IsNullOrEmpty(text) || width <= 0) return text;
			var output = new StringBuilder();
			var firstLine = true;
			foreach (var line in text.Split('\n'))
			{
				if (!firstLine) output.Append('\n');
				firstLine = false;
				if (measure(line) <= width) { output.Append(line); continue; }
				var part = new StringBuilder();
				var elements = StringInfo.GetTextElementEnumerator(line);
				while (elements.MoveNext())
				{
					var element = elements.GetTextElement();
					if (part.Length > 0 && measure(part.ToString() + element) > width)
					{
						output.Append(part).Append('\n');
						part.Clear();
					}
					part.Append(element);
				}
				output.Append(part);
			}
			return output.ToString();
		}
	}
}

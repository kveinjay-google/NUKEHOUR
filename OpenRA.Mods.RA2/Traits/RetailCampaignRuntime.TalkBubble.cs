using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using OpenRA.Graphics;
using OpenRA.Traits;

namespace OpenRA.Mods.RA2.Traits
{
	public sealed partial class RetailCampaignRuntime
	{
		Actor talkBubbleSpeaker;
		int talkBubbleStyle;
		long talkBubbleExpires;
		ISpriteFrame[] talkBubbleFrames;
		bool talkBubbleArtRead;
		readonly Dictionary<int, Sprite> talkBubbleSprites = new();

		void ShowTriggerTalkBubble(string team, int style)
		{
			if (string.IsNullOrEmpty(team) || team.Equals("<none>", StringComparison.OrdinalIgnoreCase))
			{
				SetTalkBubble(null, 0);
				return;
			}

			var active = teamScripts.FirstOrDefault(script => script.TeamId.Equals(team, StringComparison.OrdinalIgnoreCase)
				&& script.Actors.Any(HasLocation));
			if (active != null)
				SetTalkBubble(active.Actors.LastOrDefault(HasLocation), style);
			else if (teams.TryGetValue(team, out var members) && members.LastOrDefault(HasLocation) is { } speaker)
				SetTalkBubble(speaker, style);
		}

		void SetTalkBubble(Actor speaker, int style)
		{
			talkBubbleSpeaker = style == 0 ? null : speaker;
			talkBubbleStyle = style;
			if (talkBubbleSpeaker == null)
				return;

			const string key = "TalkBubbleTime";
			var original = retailRulesIni?.GetSection("General", true).GetValue(key, "5") ?? "5";
			var text = missionIni.GetSection("General", true).GetValue(key, original).Split(';', 2)[0].Trim();
			var seconds = double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) &&
				double.IsFinite(value) ? Math.Clamp(value, 0, 3600) : 5;
			talkBubbleExpires = Game.RunTime + (long)(seconds * 960);

			var cells = Shroud.ProjectedCellsInRange(world.Map, speaker.Location, WDist.FromCells(2)).ToArray();
			foreach (var viewer in world.Players.Where(p => !p.IsBot && (p == player || p.PlayerReference.Playable)))
				viewer.Shroud.ExploreProjectedCells(cells);
		}

		bool IRenderAnnotations.SpatiallyPartitionable => false;

		IEnumerable<IRenderable> IRenderAnnotations.RenderAnnotations(Actor self, WorldRenderer wr)
		{
			if (talkBubbleStyle <= 0 || Game.RunTime >= talkBubbleExpires || !HasLocation(talkBubbleSpeaker))
				yield break;

			var cache = world.Map.Sequences.SpriteCache;
			if (!talkBubbleArtRead)
			{
				talkBubbleArtRead = true;
				try
				{
					talkBubbleFrames = cache.LoadFramesUncached("talkbubl.shp");
				}
				catch (InvalidDataException)
				{
					ReportPresentationFallback(105, "invalid talkbubl.shp");
				}
			}

			var index = talkBubbleStyle - 1;
			if (talkBubbleFrames == null || index >= talkBubbleFrames.Length)
				yield break;

			var frame = talkBubbleFrames[index];
			if (frame.Size.Width is <= 0 or > 256 || frame.Size.Height is <= 0 or > 256)
				yield break;

			if (!talkBubbleSprites.TryGetValue(index, out var sprite))
			{
				sprite = cache.SheetBuilders[SheetBuilder.FrameTypeToSheetType(frame.Type)].Add(frame);
				talkBubbleSprites.Add(index, sprite);
			}

			yield return new SpriteRenderable(sprite, talkBubbleSpeaker.CenterPosition, new WVec(0, 0, 768),
				0, wr.Palette("effect"), 1f, 1f, float3.Ones, TintModifiers.IgnoreWorldTint, true);
		}
	}
}

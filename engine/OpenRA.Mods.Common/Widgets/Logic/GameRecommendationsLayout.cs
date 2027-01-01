using System;
using OpenRA.Primitives;
using OpenRA.Widgets;

namespace OpenRA.Mods.Common.Widgets.Logic
{
	// Versioned with the application. Opening the catalog never makes a network request.
	public static class GameRecommendationsCatalog
	{
		public static readonly string[] ProjectIds = { "ra2", "ra95", "diablo", "mm7", "meteor" };
		public static string ProjectUrl(string id)
		{
			if (Array.IndexOf(ProjectIds, id) < 0)
				throw new ArgumentException("Unknown bundled project", nameof(id));
			return "https://nukehour.com/project.html?id=nukehour-" + id;
		}
	}

	public sealed class GameRecommendationsLayout
	{
		public WidgetBounds Title { get; }
		public int Columns { get; }
		public WidgetBounds Scroll { get; }
		public WidgetBounds Back { get; }
		public WidgetBounds[] Cards { get; }
		public int GridWidth { get; }
		public int GridHeight { get; }
		readonly IosScreenSnapshot screen;
		readonly int gap;

		public GameRecommendationsLayout(IosScreenSnapshot screen, int? projectCount = null)
		{
			this.screen = screen;
			var content = MultiplayerScreenLayout.ContentBounds(screen);
			gap = screen.LogicalPoints(10);
			Title = new WidgetBounds(content.X, content.Y + screen.LogicalPoints(12), content.Width, screen.LogicalPoints(48));
			var frameClearance = screen.LogicalPoints(screen.IsCompactPhone ? 34 : 24);
			var backWidth = Math.Min(content.Width - 2 * gap, screen.LogicalPoints(180));
			var backHeight = screen.LogicalPoints(48);
			Back = new WidgetBounds(content.Right - Math.Max(gap, frameClearance) - backWidth, content.Bottom - gap - frameClearance - backHeight, backWidth, backHeight);
			Scroll = new WidgetBounds(content.X, Title.Bottom + gap, content.Width, Math.Max(1, Back.Top - gap - Title.Bottom - gap));

			var preferredHeight = Math.Min(screen.LogicalPoints(360), Math.Min(Scroll.Height * .94, Scroll.Width * .33));
			var cardHeight = Math.Max(3, (int)(preferredHeight / 3) * 3);
			var cardWidth = cardHeight * 2 / 3;
			var count = projectCount ?? GameRecommendationsCatalog.ProjectIds.Length;
			if (count < 0 || count > 256)
				throw new ArgumentOutOfRangeException(nameof(projectCount));

			Columns = count;
			Cards = new WidgetBounds[count];
			GridWidth = count == 0 ? 0 : count * (cardWidth + gap) + gap;
			GridHeight = Scroll.Height;
			var y = Math.Max(0, (Scroll.Height - cardHeight - screen.LogicalPoints(12)) / 2);
			for (var i = 0; i < count; i++)
				Cards[i] = new WidgetBounds(gap + i * (cardWidth + gap), y, cardWidth, cardHeight);
		}

		public static WidgetBounds FitPoster(Size tile, Size source)
		{
			var scale = Math.Min(tile.Width / (double)source.Width, tile.Height / (double)source.Height);
			var width = Math.Max(1, (int)Math.Round(source.Width * scale));
			var height = Math.Max(1, (int)Math.Round(source.Height * scale));
			return new WidgetBounds((tile.Width - width) / 2, (tile.Height - height) / 2, width, height);
		}

		public void Apply(Widget root)
		{
			root.Bounds = new WidgetBounds(0, 0, screen.EffectiveSize.Width, screen.EffectiveSize.Height);
			root.Get("SURFACE").Visible = false;
			root.Get("TITLE_FRAME").Visible = false;
			var heading = root.GetOrNull<LabelWidget>("TACTICAL_TITLE");
			if (heading == null)
			{
				heading = new LabelWidget(Game.ModData) { Id = "TACTICAL_TITLE", Text = "button-game-recommendations", Font = "SettingsTitle", Align = TextAlign.Center };
				root.AddChild(heading);
			}
			heading.Bounds = Title;
			var chinese = FluentProvider.CurrentLanguage.StartsWith("zh", StringComparison.OrdinalIgnoreCase);
			heading.Visible = !chinese;
			var titleArt = root.GetOrNull<ImageWidget>("TACTICAL_TITLE_ART");
			if (titleArt == null)
			{
				titleArt = new ImageWidget { Id = "TACTICAL_TITLE_ART", ImageCollection = "recommendations-title", ImageName = "title", StretchToFit = true };
				root.AddChild(titleArt);
			}
			titleArt.Visible = chinese;
			titleArt.Bounds = FitPoster(Title.ToRectangle().Size, titleArt.GetSprite().Bounds.Size);
			titleArt.Bounds = new WidgetBounds(Title.X + titleArt.Bounds.X, Title.Y + titleArt.Bounds.Y, titleArt.Bounds.Width, titleArt.Bounds.Height);

			if (SovietOnlineLayout.Enabled)
			{
				titleArt.Visible = false;
				heading.Visible = true;
				SovietOnlineLayout.Title(root, heading, "G A M E S");
			}

			var back = root.Get<ButtonWidget>("BACK_BUTTON");
			back.Bounds = Back;
			back.Background = SovietOnlineLayout.Enabled ? SovietOnlineLayout.Primary : "settings-v2-control";
			back.GetText = () => FluentProvider.GetMessage("button-back");
			back.Font = "SettingsBold";
			back.VisualHeight = 0;

			var scroll = root.Get<CoverCarouselWidget>("CATALOG_SCROLL");
			scroll.Bounds = Scroll;
			var grid = root.Get("CATALOG_GRID");
			grid.Bounds = new WidgetBounds(Math.Max(0, (Scroll.Width - GridWidth) / 2), 0, GridWidth, GridHeight);
			for (var i = 0; i < Cards.Length; i++)
			{
				var card = grid.Get<ButtonWidget>("PROJECT_" + GameRecommendationsCatalog.ProjectIds[i]);
				card.Bounds = Cards[i];
				var poster = card.Get<ImageWidget>("POSTER");
				poster.Bounds = FitPoster(Cards[i].ToRectangle().Size, poster.GetSprite().Bounds.Size);
			}
			scroll.SetContentWidth(GridWidth);
		}
	}
}

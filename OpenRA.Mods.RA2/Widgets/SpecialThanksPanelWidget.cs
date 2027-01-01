using System;
using OpenRA.Mods.Common.Widgets.Logic;
using OpenRA.Mods.Common.Widgets;
using OpenRA.Primitives;
using OpenRA.Widgets;

namespace OpenRA.Mods.RA2.Widgets
{
	// Responsive full-screen honor wall, shared by the actual game-menu entry points.
	public sealed class SpecialThanksPanelWidget : StretchBackgroundWidget
	{
		public SpecialThanksPanelWidget() { }
		SpecialThanksPanelWidget(SpecialThanksPanelWidget other) : base(other) { }
		public override Widget Clone() => new SpecialThanksPanelWidget(this);

		public static Rectangle MapRegion(Size source, Size target, double x, double y, double w, double h)
		{
			if (source.Width <= 0 || source.Height <= 0 || target.Width <= 0 || target.Height <= 0)
				return Rectangle.Empty;

			var crop = CalculateAspectFillCrop(new Rectangle(0, 0, source.Width, source.Height), target);
			return new Rectangle((int)Math.Round((x * source.Width - crop.X) * target.Width / crop.Width),
				(int)Math.Round((y * source.Height - crop.Y) * target.Height / crop.Height),
				(int)Math.Round(w * source.Width * target.Width / crop.Width),
				(int)Math.Round(h * source.Height * target.Height / crop.Height));
		}

		public static Size SourceSizeFor(string profile) => profile switch
		{
			"phone" => new Size(1844, 853),
			"tablet" => new Size(1448, 1086),
			_ => new Size(1672, 941),
		};

		static int Margin(Size target) => Math.Clamp(target.Width / 30, 24, 48);

		public static Rectangle TitleBoundsFor(string profile, Size target)
			=> new Rectangle(Margin(target), Margin(target), Math.Max(0, target.Width - 2 * Margin(target)), 48);

		public static Rectangle SupporterRollBoundsFor(string profile, Size target)
		{
			if (target.Width <= 0 || target.Height <= 0) return Rectangle.Empty;
			var margin = Margin(target);
			var top = margin + 60;
			var bottom = ActionButtonBoundsFor(profile, target, 0).Top - 44;
			return new Rectangle(margin + 16, top, Math.Max(0, target.Width - 2 * (margin + 16)), Math.Max(0, bottom - top));
		}

		public static Rectangle ActionButtonBoundsFor(string profile, Size target, int index)
		{
			if ((uint)index >= 3) throw new ArgumentOutOfRangeException(nameof(index));
			var margin = Margin(target);
			const int gap = 16;
			var width = Math.Max(0, (target.Width - 2 * margin - 2 * gap) / 3);
			var snapshot = IosScreenMetrics.SnapshotFor(target);
			var height = Math.Min(Math.Max(48, snapshot.LogicalPoints(48)), Math.Max(48, target.Height / 4));
			return new Rectangle(margin + index * (width + gap), target.Height - margin - height, width, height);
		}

		public static string ProfileFor(bool isIos, IosScreenSnapshot snapshot)
		{
			if (!isIos)
				return "desktop";

			return IosMenuLayoutPolicy.Create(true, snapshot).IsPhone ? "phone" : "tablet";
		}

		void UpdateLayout()
		{
			var size = Bounds.ToRectangle().Size;
			var snapshot = IosScreenMetrics.SnapshotFor(size);
			var profile = ProfileFor(Platform.IsIOS, snapshot);
			var safe = Platform.IsIOS ? snapshot.SafeBounds : new Rectangle(0, 0, size.Width, size.Height);
			size = safe.Size;
			void SetBounds(string id, Rectangle rect)
			{
				var child = GetOrNull(id);
				if (child != null) child.Bounds = new WidgetBounds(rect.X + safe.X, rect.Y + safe.Y, rect.Width, rect.Height);
			}

			// One wide honor wall: scenery and baked miniature buttons no longer
			// dictate the usable space. Names remain plain text, never individual cards.
			if (GetOrNull("INTRO") is LabelWidget intro) intro.Visible = false;
			SetBounds("TITLE", TitleBoundsFor(profile, size));
			if (LobbyPosterArt.SovietConsole && GetOrNull("TITLE") is LabelWidget title)
			{
				title.TextColor = Color.FromArgb(255, 249, 242, 222);
				title.Shadow = false;
				title.CenterVerticallyOnGlyphs = true;
			}
			SetBounds("SUPPORTER_ROLL", SupporterRollBoundsFor(profile, size));
			var firstButton = ActionButtonBoundsFor(profile, size, 0);
			SetBounds("PRIVACY_NOTE", new Rectangle(Margin(size), firstButton.Top - 36,
				Math.Max(0, size.Width - 2 * Margin(size)), 24));
			var ids = new[] { "SUPPORT_BUTTON", "MORE_BUTTON", "BACK_BUTTON" };
			for (var i = 0; i < ids.Length; i++)
			{
				SetBounds(ids[i], ActionButtonBoundsFor(profile, size, i));
				if (GetOrNull(ids[i]) is ButtonWidget button)
				{
					button.Background = LobbyPosterArt.SovietConsole && button.Id == "BACK_BUTTON" ? LobbyPosterArt.RoomPrimary : "settings-v2-control";
					button.Font = "SettingsBold";
					button.VisualHeight = 0;
				}
			}
		}

		public override void Tick() { UpdateLayout(); base.Tick(); }
		public override void Draw()
		{
			UpdateLayout();
			LobbyPosterArt.DrawPanel(Game.Settings.Game.MenuTheme == MenuThemeMode.TacticalRounded
				? "tactical-theme-lobby-metal-panel" : "thanks-honor-surface", RenderBounds, 16);
		}
	}
}

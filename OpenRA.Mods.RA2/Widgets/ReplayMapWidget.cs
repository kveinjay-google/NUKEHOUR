using OpenRA.Mods.Common.Widgets;
using OpenRA.Primitives;
using OpenRA.Widgets;
namespace OpenRA.Mods.RA2.Widgets
{
	public sealed class ReplayMapWidget : MapPreviewWidget
	{
		public ReplayMapWidget() { }
		ReplayMapWidget(ReplayMapWidget other) : base(other) { }
		public override Widget Clone() => new ReplayMapWidget(this);
		public override void Draw()
		{
			WidgetUtils.FillRectWithColor(RenderBounds, Color.FromArgb(12, 17, 22));
			if (Preview()?.GetMinimap() != null) { base.Draw(); return; }
			var font = Game.Renderer.Fonts["Small"];
			var text = WidgetUtils.TruncateText(FluentProvider.GetMessage("replay-map-preview-missing"), Bounds.Width - 8, font);
			var size = font.Measure(text);
			font.DrawText(text, new int2(RenderBounds.X + (Bounds.Width - size.X) / 2,
				RenderBounds.Y + (Bounds.Height - size.Y) / 2), Color.FromArgb(150, 163, 174));
		}
	}
}

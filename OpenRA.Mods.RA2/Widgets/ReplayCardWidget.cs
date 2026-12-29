using OpenRA.Mods.Common.Widgets;
using OpenRA.Primitives;
using OpenRA.Widgets;
namespace OpenRA.Mods.RA2.Widgets
{
	public sealed class ReplayCardWidget : ScrollItemWidget
	{
		readonly ReplaySkin skin = new();
		[ObjectCreator.UseCtor]
		public ReplayCardWidget(ModData modData) : base(modData) { }
		ReplayCardWidget(ReplayCardWidget other) : base(other) { }
		public override Widget Clone() => new ReplayCardWidget(this);
		public override void Draw()
		{
			var active = IsSelected();
			var hover = Ui.MouseOverWidget == this || Children.Contains(Ui.MouseOverWidget);
			skin.Draw(new Rectangle(RenderBounds.X, RenderBounds.Y, RenderBounds.Width, RenderBounds.Height - 3), active ? 7 : hover ? 1 : 6);
		}
		public override void Removed() { skin.Dispose(); base.Removed(); }
	}
}

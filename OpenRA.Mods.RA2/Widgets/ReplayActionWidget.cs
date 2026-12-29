using OpenRA.Mods.Common.Widgets;
using OpenRA.Primitives;
using OpenRA.Widgets;
namespace OpenRA.Mods.RA2.Widgets
{
	public sealed class ReplayActionWidget : ButtonWidget
	{
		public bool Primary;
		readonly ReplaySkin skin = new();
		[ObjectCreator.UseCtor]
		public ReplayActionWidget(ModData modData) : base(modData) { }
		ReplayActionWidget(ReplayActionWidget other) : base(other) { Primary = other.Primary; }
		public override Widget Clone() => new ReplayActionWidget(this);
		public override void DrawBackground(Rectangle rect, bool disabled, bool pressed, bool hover, bool highlighted)
		{
			skin.Draw(rect, ReplaySkin.ButtonState(Primary, disabled, pressed, hover, highlighted));
		}
		public override void Removed() { skin.Dispose(); base.Removed(); }
	}
}

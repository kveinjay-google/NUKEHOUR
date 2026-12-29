using System;
using OpenRA.Primitives;
using OpenRA.Widgets;
namespace OpenRA.Mods.Common.Widgets
{
	// Child modal: keeps the archive and its selection visible, while consuming background input.
	public sealed class ReplayArchiveModalWidget : Widget
	{
		public Action OnDismiss = () => { };
		public override void Draw() => WidgetUtils.FillRectWithColor(RenderBounds, Color.FromArgb(190, 5, 8, 12));
		public override bool HandleMouseInput(MouseInput mi) => true;
		public override bool HandleKeyPress(KeyInput e)
		{
			if (e.Event == KeyInputEvent.Down && e.Key == Keycode.ESCAPE) OnDismiss();
			return true;
		}
		public override bool HandleTextInput(string text) => true;
	}
}

using System;
using OpenRA.Widgets;

namespace OpenRA.Mods.Common.Widgets
{
	// Keep the established scroll behavior; only a stationary completed click opens reading mode.
	public sealed class CampaignIntelWidget : ScrollPanelWidget
	{
		public Action OnContentClick = () => { };
		int2 clickOrigin;
		bool clickCandidate;

		[ObjectCreator.UseCtor]
		public CampaignIntelWidget(ModData modData) : base(modData) { }

		public override bool HandleMouseInput(MouseInput mi)
		{
			if (mi.Button == MouseButton.Left && mi.Event == MouseInputEvent.Down && RenderBounds.Contains(mi.Location))
			{
				clickOrigin = mi.Location;
				clickCandidate = true;
			}
			if (mi.Event == MouseInputEvent.Move && clickCandidate &&
				(Math.Abs(mi.Location.X - clickOrigin.X) > ContentDragThreshold || Math.Abs(mi.Location.Y - clickOrigin.Y) > ContentDragThreshold))
				clickCandidate = false;
			if (mi.Event == MouseInputEvent.Cancel) clickCandidate = false;
			var click = HasMouseFocus && mi.Button == MouseButton.Left && mi.Event == MouseInputEvent.Up && clickCandidate &&
				RenderBounds.Contains(mi.Location) && Math.Abs(mi.Location.X - clickOrigin.X) <= ContentDragThreshold &&
				Math.Abs(mi.Location.Y - clickOrigin.Y) <= ContentDragThreshold;
			var handled = base.HandleMouseInput(mi);
			if (mi.Event == MouseInputEvent.Down && clickCandidate && !HasMouseFocus)
				handled = TakeMouseFocus(mi);
			if (mi.Event == MouseInputEvent.Up)
			{
				clickCandidate = false;
				if (click) OnContentClick();
			}
			return handled || click;
		}
	}
}

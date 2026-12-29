using OpenRA.Mods.Common.Widgets;
using OpenRA.Primitives;
using OpenRA.Widgets;

namespace OpenRA.Mods.RA2.Widgets
{
	public sealed class ReplayPanelWidget : BackgroundWidget
	{
		readonly ReplaySkin skin = new();
		public ReplayPanelWidget() { }
		ReplayPanelWidget(ReplayPanelWidget other) : base(other) { }
		public override Widget Clone() => new ReplayPanelWidget(this);
		public override void Draw() => skin.Draw(RenderBounds, 6);
		public override void Removed() { skin.Dispose(); base.Removed(); }
	}

	public sealed class ReplayDropDownWidget : DropDownButtonWidget
	{
		readonly ReplaySkin skin = new();
		[ObjectCreator.UseCtor]
		public ReplayDropDownWidget(ModData modData) : base(modData) { }
		ReplayDropDownWidget(ReplayDropDownWidget other) : base(other) { }
		public override Widget Clone() => new ReplayDropDownWidget(this);
		public override void DrawBackground(Rectangle rect, bool disabled, bool pressed, bool hover, bool highlighted) =>
			skin.Draw(rect, ReplaySkin.ButtonState(false, disabled, pressed, hover, highlighted));
		public override void Removed() { skin.Dispose(); base.Removed(); }
	}

	public sealed class ReplayMenuButtonWidget : MenuButtonWidget
	{
		readonly ReplaySkin skin = new();
		[ObjectCreator.UseCtor]
		public ReplayMenuButtonWidget(ModData modData, World world) : base(modData, world) { }
		ReplayMenuButtonWidget(ReplayMenuButtonWidget other) : base(other) { }
		public override Widget Clone() => new ReplayMenuButtonWidget(this);
		public override void DrawBackground(Rectangle rect, bool disabled, bool pressed, bool hover, bool highlighted) =>
			skin.Draw(rect, ReplaySkin.ButtonState(false, disabled, pressed, hover, highlighted));
		public override void Removed() { skin.Dispose(); base.Removed(); }
	}
}

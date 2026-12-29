using OpenRA.Graphics;
using OpenRA.Mods.Common.Widgets.Logic.Ingame;
using OpenRA.Primitives;
using OpenRA.Widgets;

namespace OpenRA.Mods.Common.Widgets
{
	public sealed class VirtualViewportJoystickWidget : Widget, ITouchFactionSkinTarget, IIndependentTouchInput
	{
		public readonly int Radius = 50;
		public readonly float DeadZone = 0.15f;
		public readonly float MaxSpeed = 18f;

		readonly WorldRenderer worldRenderer;
		readonly VirtualViewportJoystickState state;
		Sprite baseSprite;
		Sprite thumbSprite;
		Sprite activeThumbSprite;
		string imageCollection = "ios-touch-joystick-allies";
		string controlSkin = "allies";
		int thumbDiameter = 48;
		int2? editStart;
		Rectangle editOriginal;
		ICustomViewportActionsOwner Editor => Ui.Root.GetOrNull("COMMAND_BAR_BACKGROUND") as ICustomViewportActionsOwner;
		Rectangle PlacementBounds => Editor != null && !Editor.ControlPlacementBounds.IsEmpty
			? Editor.ControlPlacementBounds : IosScreenMetrics.SnapshotFor(Game.Renderer.Resolution, forTouchControls: true).SafeBounds;
		public Rectangle ControlPlacementBounds => PlacementBounds;
		bool BeginEditDrag(int2 position)
		{
			if (Editor?.IsEditingControls != true) return false;
			state.End();
			editStart = position;
			editOriginal = RenderBounds;
			return true;
		}
		void MoveEditDrag(int2 position)
		{
			if (!editStart.HasValue) return;
			var delta = position - editStart.Value;
			var rect = TouchControlPositions.Clamp(new Rectangle(editOriginal.X + delta.X, editOriginal.Y + delta.Y, editOriginal.Width, editOriginal.Height), PlacementBounds);
			var origin = Parent == null ? int2.Zero : Parent.ChildOrigin;
			Bounds.X = rect.X - origin.X;
			Bounds.Y = rect.Y - origin.Y;
		}
		bool EndEditDrag(int2 position)
		{
			if (!editStart.HasValue) return false;
			MoveEditDrag(position);
			TouchControlPositions.Save("JOYSTICK", RenderBounds, PlacementBounds, Game.Settings.Game.LeftHandedMode);
			editStart = null;
			return true;
		}

		[ObjectCreator.UseCtor]
		public VirtualViewportJoystickWidget(WorldRenderer worldRenderer)
		{
			this.worldRenderer = worldRenderer;
			state = new VirtualViewportJoystickState(Radius, DeadZone);
			CacheSprites();
			IsVisible = ControlsVisible;
		}

		public void ApplySkin(string skin)
		{
			if (skin == controlSkin)
				return;

			controlSkin = skin;
			imageCollection = TouchFactionSkin.JoystickCollection(skin);
			CacheSprites();
		}

		void CacheSprites()
		{
			Sprite CountryPart(string name) => ChromeProvider.TryGetImage(
				TouchFactionSkin.JoystickPartCollection(controlSkin, name), name);
			baseSprite = CountryPart("base") ?? ChromeProvider.GetImage(imageCollection, "base");
			thumbSprite = CountryPart("thumb") ?? ChromeProvider.GetImage(imageCollection, "thumb");
			activeThumbSprite = CountryPart("thumb-active") ?? ChromeProvider.GetImage(imageCollection, "thumb-active");
		}

		bool ControlsVisible()
		{
			var visible = Platform.IsIOS && IosFloatingControlsPreferences.Visible;
			if (!visible)
				CancelActiveInput();

			return visible;
		}

		public void ApplyLayout(Rectangle bounds, int thumbDiameter, int movementRadius)
		{
			if (editStart.HasValue) return;
			bounds = TouchControlPositions.Restore("JOYSTICK", bounds, PlacementBounds, Game.Settings.Game.LeftHandedMode);
			var parentOrigin = Parent == null ? int2.Zero : Parent.ChildOrigin;
			var newBounds = new WidgetBounds(
				bounds.X - parentOrigin.X, bounds.Y - parentOrigin.Y, bounds.Width, bounds.Height);
			var normalizedThumbDiameter = System.Math.Max(1, thumbDiameter);
			var normalizedMovementRadius = System.Math.Max(1, movementRadius);
			if (SameBounds(Bounds, newBounds) && this.thumbDiameter == normalizedThumbDiameter &&
				state.Radius == normalizedMovementRadius)
				return;

			CancelActiveInput();
			state.SetRadius(normalizedMovementRadius);
			Bounds = newBounds;
			this.thumbDiameter = normalizedThumbDiameter;
		}

		public void CancelActiveInput()
		{
			state.End();
			if (HasMouseFocus)
				base.YieldMouseFocus(default);
		}

		static bool SameBounds(WidgetBounds a, WidgetBounds b) =>
			a.X == b.X && a.Y == b.Y && a.Width == b.Width && a.Height == b.Height;

		static bool InscribedCircleContains(Rectangle bounds, int2 location)
		{
			if (bounds.Width <= 0 || bounds.Height <= 0)
				return false;

			var diameter = (double)System.Math.Min(bounds.Width, bounds.Height);
			var dx = 2.0 * location.X - (2.0 * bounds.X + bounds.Width);
			var dy = 2.0 * location.Y - (2.0 * bounds.Y + bounds.Height);
			return dx * dx + dy * dy <= diameter * diameter;
		}

		public override bool EventBoundsContains(int2 location)
		{
			if (InscribedCircleContains(RenderBounds, location))
				return true;

			foreach (var child in Children)
				if (child.IsVisible() && child.EventBoundsContains(location))
					return true;

			return false;
		}

		public override bool HandleMouseInput(MouseInput mi)
		{
			if (!ControlsVisible())
				return false;

			if (mi.Event == MouseInputEvent.Down && mi.Button == MouseButton.Left)
			{
				if (!TakeMouseFocus(mi))
					return false;

				if (BeginEditDrag(mi.Location)) return true;
				var bounds = RenderBounds;
				state.Begin(new int2(bounds.X + bounds.Width / 2, bounds.Y + bounds.Height / 2));
				state.Move(mi.Location);
				return true;
			}

			if (HasMouseFocus && mi.Event == MouseInputEvent.Move)
			{
				if (editStart.HasValue) MoveEditDrag(mi.Location);
				else state.Move(mi.Location);
				return true;
			}

			if (HasMouseFocus && mi.Event == MouseInputEvent.Up)
			{
				EndEditDrag(mi.Location);
				state.End();
				YieldMouseFocus(mi);
				return true;
			}

			return state.Active;
		}

		public bool BeginIndependentTouch(int2 position)
		{
			if (!ControlsVisible() || !EventBoundsContains(position))
				return false;

			if (BeginEditDrag(position)) return true;
			var bounds = RenderBounds;
			state.Begin(new int2(bounds.X + bounds.Width / 2, bounds.Y + bounds.Height / 2));
			state.Move(position);
			return true;
		}

		public void MoveIndependentTouch(int2 position)
		{
			if (editStart.HasValue) MoveEditDrag(position);
			else if (state.Active)
				state.Move(position);
		}

		public void EndIndependentTouch(int2 position)
		{
			EndEditDrag(position);
			state.End();
		}

		public void CancelIndependentTouch()
		{
			if (editStart.HasValue) MoveEditDrag(editStart.Value);
			editStart = null;
			state.End();
		}

		public static float SpeedMultiplier(float value) =>
			float.IsFinite(value) ? System.Math.Clamp(value, 0.5f, 3f) : 1f;

		public override void Draw()
		{
			if (!ControlsVisible())
				return;

			var bounds = RenderBounds;
			WidgetUtils.DrawSprite(baseSprite, new float2(bounds.X, bounds.Y), bounds.Size);
			var center = new int2(bounds.X + bounds.Width / 2, bounds.Y + bounds.Height / 2) + state.ThumbOffset;
			var currentThumbSprite = state.Active ? activeThumbSprite : thumbSprite;
			WidgetUtils.DrawSprite(currentThumbSprite,
				new float2(center.X - thumbDiameter / 2f, center.Y - thumbDiameter / 2f),
				new Size(thumbDiameter, thumbDiameter));

			if (state.Speed > 0)
				worldRenderer.Viewport.Scroll(new float2(state.Direction.X * (Game.Settings.Game.TouchJoystickInvertX ? -1 : 1),
					state.Direction.Y * (Game.Settings.Game.TouchJoystickInvertY ? -1 : 1)) * state.Speed * MaxSpeed * SpeedMultiplier(Game.Settings.Game.TouchJoystickSpeed), false);

			base.Draw();
		}

		public override bool YieldMouseFocus(MouseInput mi)
		{
			state.End();
			return base.YieldMouseFocus(mi);
		}
	}
}

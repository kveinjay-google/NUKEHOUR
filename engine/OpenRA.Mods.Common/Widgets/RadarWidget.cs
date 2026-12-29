#region Copyright & License Information
/*
 * Copyright (c) The OpenRA Developers and Contributors
 * This file is part of OpenRA, which is free software. It is made
 * available to you under the terms of the GNU General Public License
 * as published by the Free Software Foundation, either version 3 of
 * the License, or (at your option) any later version. For more
 * information, see COPYING.
 */
#endregion

using System;
using System.Collections.Generic;
using System.Linq;
using OpenRA.Graphics;
using OpenRA.Mods.Common.Traits;
using OpenRA.Primitives;
using OpenRA.Traits;
using OpenRA.Widgets;

namespace OpenRA.Mods.Common.Widgets
{
	public sealed class RadarWidget : Widget, IDisposable
	{
		public readonly uint ColorFog = Color.FromArgb(128, Color.Black).ToArgb();
		public readonly uint ColorShroud = Color.Black.ToArgb();

		public string WorldInteractionController = null;
		public int AnimationLength = 5;
		public string RadarOnlineSound = null;
		public string RadarOfflineSound = null;
		public string SoundUp;
		public string SoundDown;
		public Func<bool> IsEnabled = () => true;
		// Optional full-screen tactical input; normal minimap behavior stays unchanged.
		public Action<CPos, MouseInput> OnMapClick;
		public bool ShowControlGroups;
		public int HighlightedControlGroup = -1;
		bool tacticalPressed;
		int2 tacticalPressLocation;
		MouseButton tacticalButton;
		Animation orderFeedback;
		CPos feedbackCell;
		string feedbackPalette;

		public void ShowOrderFeedback(Order order)
		{
			if (order.SuppressVisualFeedback) return;
			var target = order.VisualFeedbackTarget.Type != TargetType.Invalid ? order.VisualFeedbackTarget : order.Target;
			var info = world.WorldActor.Info.TraitInfoOrDefault<OrderEffectsInfo>();
			var sequence = info?.GetOrderFeedbackSequence(order.OrderString, target.Type);
			if (sequence == null) return;
			feedbackCell = world.Map.CellContaining(target.CenterPosition);
			feedbackPalette = info.OrderFeedbackPalette;
			orderFeedback = new Animation(world, info.OrderFeedbackImage);
			orderFeedback.PlayThen(sequence, () => orderFeedback = null);
		}

		RadarMapProjection projection;
		int2 lastRenderOrigin;

		public Action AfterOpen = () => { };
		public Action AfterClose = () => { };
		public Action<float> Animating = _ => { };

		readonly World world;
		readonly WorldRenderer worldRenderer;
		readonly RadarPings radarPings;
		readonly IRadarTerrainLayer[] radarTerrainLayers;
		readonly bool isRectangularIsometric;
		readonly int cellWidth;
		readonly int previewWidth;
		readonly int previewHeight;
		readonly string worldDefaultCursor = ChromeMetrics.Get<string>("WorldDefaultCursor");

		float radarMinimapHeight;
		int frame;
		bool hasRadar;
		bool cachedEnabled;
		bool disposed;

		float previewScale = 0;
		int2 previewOrigin = int2.Zero;
		Rectangle mapRect = Rectangle.Empty;

		public Rectangle MapRenderBounds
		{
			get
			{
				if (lastMapBounds != world.Map.Bounds || lastWidgetSize != RenderBounds.Size || lastRenderOrigin != RenderOrigin)
					MapBoundsChanged();
				return mapRect;
			}
		}

		Sheet radarSheet;
		byte[] radarData;

		Sprite terrainSprite;
		Sprite actorSprite;
		Sprite shroudSprite;
		Shroud shroud;
		PlayerRadarTerrain playerRadarTerrain;
		Player currentPlayer;

		[ObjectCreator.UseCtor]
		public RadarWidget(World world, WorldRenderer worldRenderer)
		{
			this.world = world;
			this.worldRenderer = worldRenderer;

			radarPings = world.WorldActor.TraitOrDefault<RadarPings>();
			radarTerrainLayers = world.WorldActor.TraitsImplementing<IRadarTerrainLayer>().ToArray();
			isRectangularIsometric = world.Map.Grid.Type == MapGridType.RectangularIsometric;
			cellWidth = isRectangularIsometric ? 2 : 1;
			previewWidth = world.Map.MapSize.X;
			previewHeight = world.Map.MapSize.Y;
			if (isRectangularIsometric)
				previewWidth = 2 * previewWidth - 1;
		}

		void CellTerrainColorChanged(MPos uv)
		{
			UpdateTerrainColor(uv);
		}

		void CellTerrainColorChanged(CPos cell)
		{
			UpdateTerrainColor(cell.ToMPos(world.Map));
		}

		public override void Initialize(WidgetArgs args)
		{
			base.Initialize(args);

			// The four layers are stored in a 2x2 grid within a single texture
			radarSheet = new Sheet(SheetType.BGRA, new Size(2 * previewWidth, 2 * previewHeight).NextPowerOf2());
			radarData = radarSheet.GetData();

			MapBoundsChanged();

			var player = world.Type == WorldType.Regular ? world.LocalPlayer ?? world.RenderPlayer : null;
			SetPlayer(player, true);

			// A restored world already has remembered terrain and will not emit
			// the first-world terrain events again for a newly created radar.
			foreach (var uv in world.Map.AllCells.MapCoords)
				UpdateTerrainColor(uv);

			world.RenderPlayerChanged += WorldOnRenderPlayerChanged;
		}

		void WorldOnRenderPlayerChanged(Player player)
		{
			SetPlayer(player);

			// Set initial terrain data
			foreach (var uv in world.Map.AllCells.MapCoords)
				UpdateTerrainColor(uv);
		}

		void SetPlayer(Player player, bool forceUpdate = false)
		{
			currentPlayer = player;

			var newShroud = player?.Shroud;

			if (newShroud != shroud)
			{
				if (shroud != null)
					shroud.OnShroudChanged -= UpdateShroudCell;

				if (newShroud != null)
				{
					newShroud.OnShroudChanged += UpdateShroudCell;
					foreach (var puv in world.Map.ProjectedCells)
						UpdateShroudCell(puv);
				}

				shroud = newShroud;
			}

			var newPlayerRadarTerrain = currentPlayer?.PlayerActor.TraitOrDefault<PlayerRadarTerrain>();

			if (forceUpdate || newPlayerRadarTerrain != playerRadarTerrain)
			{
				if (playerRadarTerrain != null)
					playerRadarTerrain.CellTerrainColorChanged -= CellTerrainColorChanged;
				else
				{
					world.Map.Tiles.CellEntryChanged -= CellTerrainColorChanged;
					foreach (var rtl in radarTerrainLayers)
						rtl.CellEntryChanged -= CellTerrainColorChanged;
				}

				if (newPlayerRadarTerrain != null)
					newPlayerRadarTerrain.CellTerrainColorChanged += CellTerrainColorChanged;
				else
				{
					world.Map.Tiles.CellEntryChanged += CellTerrainColorChanged;
					foreach (var rtl in radarTerrainLayers)
						rtl.CellEntryChanged += CellTerrainColorChanged;
				}

				playerRadarTerrain = newPlayerRadarTerrain;
			}
		}

		Rectangle lastMapBounds;
		Size lastWidgetSize;

		void MapBoundsChanged()
		{
			var map = world.Map;
			lastMapBounds = map.Bounds;

			// Use the same height-aware extent as the importer-generated preview.
			var (top, bottom) = map.Grid.MaximumTerrainHeight > 0 ? map.GetCellSpaceBounds() :
				(map.Bounds.Top, map.Bounds.Bottom);
			if (top == int.MaxValue || bottom == int.MinValue)
			{
				top = map.Bounds.Top;
				bottom = map.Bounds.Bottom;
			}
			var left = map.Bounds.Left * cellWidth;
			var right = map.Bounds.Right * cellWidth;

			var b = Rectangle.FromLTRB(left, top, right, bottom);
			var rb = RenderBounds;
			lastWidgetSize = rb.Size;
			lastRenderOrigin = RenderOrigin;
			projection = new RadarMapProjection(rb, b, cellWidth);
			previewScale = projection.Scale;
			mapRect = projection.MapRect;
			previewOrigin = new int2(mapRect.X - rb.X, mapRect.Y - rb.Y);

			terrainSprite = new Sprite(radarSheet, b, TextureChannel.RGBA);
			shroudSprite = new Sprite(radarSheet, new Rectangle(b.Location + new Size(previewWidth, 0), b.Size), TextureChannel.RGBA);
			actorSprite = new Sprite(radarSheet, new Rectangle(b.Location + new Size(0, previewHeight), b.Size), TextureChannel.RGBA);
		}

		void UpdateTerrainColor(MPos uv)
		{
			radarSheet.CommitBufferedData();
			var (leftColor, rightColor) = playerRadarTerrain != null && playerRadarTerrain.IsInitialized ?
				playerRadarTerrain[uv] : PlayerRadarTerrain.GetColor(world.Map, radarTerrainLayers, uv);

			var stride = radarSheet.Size.Width;

			unsafe
			{
				fixed (byte* colorBytes = &radarData[0])
				{
					var colors = (uint*)colorBytes;
					if (isRectangularIsometric)
					{
						// Odd rows are shifted right by 1px
						var dx = uv.V & 1;
						if (uv.U + dx > 0)
							colors[uv.V * stride + 2 * uv.U + dx - 1] = leftColor;

						if (2 * uv.U + dx < stride)
							colors[uv.V * stride + 2 * uv.U + dx] = rightColor;
					}
					else
						colors[uv.V * stride + uv.U] = leftColor;
				}
			}
		}

		void UpdateShroudCell(PPos puv)
		{
			radarSheet.CommitBufferedData();
			var color = 0u;
			var cv = currentPlayer.Shroud.GetVisibility(puv);
			if (!cv.HasFlag(Shroud.CellVisibility.Explored))
				color = ColorShroud;
			else if (!cv.HasFlag(Shroud.CellVisibility.Visible))
				color = ColorFog;

			var stride = radarSheet.Size.Width;
			unsafe
			{
				fixed (byte* colorBytes = &radarData[0])
				{
					var colors = (uint*)colorBytes;
					foreach (var iuv in world.Map.Unproject(puv))
					{
						if (isRectangularIsometric)
						{
							// Odd rows are shifted right by 1px
							var dx = iuv.V & 1;
							if (iuv.U + dx > 0)
								colors[iuv.V * stride + 2 * iuv.U + dx - 1 + previewWidth] = color;

							if (2 * iuv.U + dx < stride)
								colors[iuv.V * stride + 2 * iuv.U + dx + previewWidth] = color;
						}
						else
							colors[iuv.V * stride + iuv.U + previewWidth] = color;
					}
				}
			}
		}

		public override string GetCursor(int2 pos)
		{
			if (world == null || !hasRadar)
				return null;

			var cell = MinimapPixelToCell(pos);
			var worldPixel = worldRenderer.ScreenPxPosition(world.Map.CenterOfCell(cell));
			var location = worldRenderer.Viewport.WorldToViewPx(worldPixel);

			var mi = new MouseInput
			{
				Location = location,
				Button = Game.Settings.Game.MouseButtonPreference.Action,
				Modifiers = Game.GetModifierKeys()
			};

			var cursor = world.OrderGenerator.GetCursor(world, cell, worldPixel, mi);
			if (cursor == null)
				return worldDefaultCursor;

			return Game.ModData.CursorProvider.HasCursorSequence(cursor + "-minimap") ? cursor + "-minimap" : cursor;
		}

		public override bool YieldMouseFocus(MouseInput mi)
		{
			tacticalPressed = false;
			return base.YieldMouseFocus(mi);
		}

		public override bool HandleMouseInput(MouseInput mi)
		{
			if (OnMapClick != null)
			{
				if (mi.Event == MouseInputEvent.Down && (mi.Button == MouseButton.Left || mi.Button == MouseButton.Right) &&
					mapRect.Contains(mi.Location) && hasRadar && TakeMouseFocus(mi))
				{
					tacticalPressed = true;
					tacticalPressLocation = mi.Location;
					tacticalButton = mi.Button;
				}
				else if (mi.Event == MouseInputEvent.Move && tacticalPressed &&
					(mi.Location - tacticalPressLocation).LengthSquared > 144)
					tacticalPressed = false;
				else if (mi.Event == MouseInputEvent.Up)
				{
					var send = tacticalPressed && mi.Button == tacticalButton && hasRadar && mapRect.Contains(mi.Location) &&
						(mi.Location - tacticalPressLocation).LengthSquared <= 144;
					tacticalPressed = false;
					YieldMouseFocus(mi);
					if (send)
						OnMapClick(world.Map.Clamp(MinimapPixelToCell(mi.Location)), mi);
				}
				return true;
			}

			if (!mapRect.Contains(mi.Location))
				return false;

			if (!hasRadar)
				return true;

			var cell = MinimapPixelToCell(mi.Location);
			var pos = world.Map.CenterOfCell(cell);
			var gs = Game.Settings.Game;

			// Jump/drag the viewport to the clicked minimap cell:
			// - modern: left (Cancel)
			// - classic RA2: left AND right both jump the view (left may also order below)
			var isViewClick = gs.UseClassicMouseStyle
				? (mi.Button == MouseButton.Left || mi.Button == MouseButton.Right)
				: mi.Button == gs.MouseButtonPreference.Cancel;
			if ((mi.Event == MouseInputEvent.Down || mi.Event == MouseInputEvent.Move) && isViewClick)
				worldRenderer.Viewport.Center(pos);

			if (mi.Event == MouseInputEvent.Down && mi.Button == gs.MouseButtonPreference.Action)
			{
				// fake a mousedown/mouseup here
				var location = worldRenderer.Viewport.WorldToViewPx(worldRenderer.ScreenPxPosition(pos));
				var fakemi = new MouseInput
				{
					Event = MouseInputEvent.Down,
					Button = gs.MouseButtonPreference.Action,
					Modifiers = mi.Modifiers,
					Location = location
				};

				if (WorldInteractionController != null)
				{
					var controller = Ui.Root.Get<WorldInteractionControllerWidget>(WorldInteractionController);
					controller.HandleMouseInput(fakemi);
					fakemi.Event = MouseInputEvent.Up;
					controller.HandleMouseInput(fakemi);
				}
			}

			return true;
		}

		public override void Draw()
		{
			if (world == null)
				return;

			var o = new float2(mapRect.Location.X, mapRect.Location.Y + world.Map.Bounds.Height * previewScale * (1 - radarMinimapHeight) / 2);
			var s = new float2(mapRect.Size.Width, mapRect.Size.Height * radarMinimapHeight);

			WidgetUtils.DrawSprite(terrainSprite, o, s);
			WidgetUtils.DrawSprite(actorSprite, o, s);

			if (shroud != null)
				WidgetUtils.DrawSprite(shroudSprite, o, s);

			// Draw viewport rect
			if (hasRadar)
			{
				var tl = CellToMinimapPixel(world.Map.CellContaining(worldRenderer.ProjectedPosition(worldRenderer.Viewport.TopLeft)));
				var br = CellToMinimapPixel(world.Map.CellContaining(worldRenderer.ProjectedPosition(worldRenderer.Viewport.BottomRight)));

				Game.Renderer.EnableScissor(mapRect);
				DrawEnemyMarkers();
				if (ShowControlGroups) DrawControlGroups();
				DrawRadarPings();
				if (orderFeedback != null)
					WidgetUtils.DrawSpriteCentered(orderFeedback.Image, worldRenderer.Palette(feedbackPalette),
						CellToMinimapPixel(feedbackCell));
				Game.Renderer.RgbaColorRenderer.DrawRect(tl, br, 1, Color.White);
				Game.Renderer.DisableScissor();
			}
		}

		public static bool ShouldMarkEnemy(bool enabled, bool permitted, bool inWorld, bool dead, PlayerRelationship relationship)
		{
			return enabled && permitted && inWorld && !dead && relationship == PlayerRelationship.Enemy;
		}

		void DrawEnemyMarkers()
		{
			var player = world.LocalPlayer;
			var enabled = world.WorldActor.TraitOrDefault<DebugVisualizations>()?.EnemyRadarMarkers == true;
			var permitted = player != null && world.RenderPlayer == player &&
				MultiplayerCheatPolicy.AllowsCheats(world.LobbyInfo) &&
				player.PlayerActor.TraitOrDefault<DeveloperMode>()?.Enabled == true;
			if (!enabled || !permitted)
				return;

			// Read live health-bearing actors directly: radar signatures intentionally omit cloaked/submerged units.
			foreach (var actor in world.Actors)
			{
				if (!ShouldMarkEnemy(enabled, permitted, actor.IsInWorld, actor.IsDead || actor.Disposed,
					player.RelationshipWith(actor.Owner)) || actor.TraitOrDefault<Health>() == null)
					continue;
				var position = CellToMinimapPixel(world.Map.CellContaining(actor.CenterPosition));
				var renderer = Game.Renderer.RgbaColorRenderer;
				var radius = 4;
				renderer.DrawRect(position - new float2(radius, radius), position + new float2(radius, radius), 3, Color.Black);
				renderer.DrawRect(position - new float2(radius, radius), position + new float2(radius, radius), 1, Color.Yellow);
				renderer.DrawLine(position - new float2(2, 0), position + new float2(2, 0), 2, Color.Red);
				renderer.DrawLine(position - new float2(0, 2), position + new float2(0, 2), 2, Color.Red);
			}
		}

		void DrawRadarPings()
		{
			if (radarPings == null)
				return;

			foreach (var radarPing in radarPings.Pings.Where(e => e.IsVisible()))
			{
				var c = radarPing.Color;
				var pingCell = world.Map.CellContaining(radarPing.Position);
				var points = radarPing.Points(CellToMinimapPixel(pingCell)).ToArray();
				Game.Renderer.RgbaColorRenderer.DrawPolygon(points, 2, c);
			}
		}

		public override void Tick()
		{
			if (orderFeedback != null) orderFeedback.Tick();
			if (lastMapBounds != world.Map.Bounds || lastWidgetSize != RenderBounds.Size || lastRenderOrigin != RenderOrigin)
				MapBoundsChanged();
			// Enable/Disable the radar
			var enabled = IsEnabled();
			if (enabled != cachedEnabled)
				Game.Sound.Play(SoundType.UI, enabled ? RadarOnlineSound : RadarOfflineSound);
			cachedEnabled = enabled;

			if (enabled)
			{
				// The actor layer is updated every tick
				// Upload only changed data, not on every 60/120 Hz render frame.
				radarSheet.CommitBufferedData();
				var stride = radarSheet.Size.Width;
				Array.Clear(radarData, 4 * actorSprite.Bounds.Top * stride, 4 * actorSprite.Bounds.Height * stride);

				var cells = new List<(CPos Cell, Color Color)>();

				unsafe
				{
					fixed (byte* colorBytes = &radarData[0])
					{
						var colors = (uint*)colorBytes;

						foreach (var t in world.ActorsWithTrait<IRadarSignature>())
						{
							if (!t.Actor.IsInWorld || world.FogObscures(t.Actor))
								continue;

							cells.Clear();
							t.Trait.PopulateRadarSignatureCells(t.Actor, cells);
							foreach (var cell in cells)
							{
								if (!world.Map.Contains(cell.Cell))
									continue;

								var uv = cell.Cell.ToMPos(world.Map.Grid.Type);
								var color = cell.Color.ToArgb();
								if (isRectangularIsometric)
								{
									// Odd rows are shifted right by 1px
									var dx = uv.V & 1;
									if (uv.U + dx > 0)
										colors[(uv.V + previewHeight) * stride + 2 * uv.U + dx - 1] = color;

									if (2 * uv.U + dx < stride)
										colors[(uv.V + previewHeight) * stride + 2 * uv.U + dx] = color;
								}
								else
									colors[(uv.V + previewHeight) * stride + uv.U] = color;
							}
						}
					}
				}
			}

			var targetFrame = enabled ? AnimationLength : 0;
			hasRadar = enabled && frame == AnimationLength;
			if (frame == targetFrame)
				return;

			frame += enabled ? 1 : -1;
			radarMinimapHeight = float2.Lerp(0, 1, (float)frame / AnimationLength);

			Animating(frame * 1f / AnimationLength);

			// Update map rectangle for event handling
			var ro = RenderOrigin;
			mapRect = new Rectangle(previewOrigin.X + ro.X, previewOrigin.Y + ro.Y, mapRect.Width, mapRect.Height);

			// Animation is complete
			if (frame == targetFrame)
			{
				if (enabled)
					AfterOpen();
				else
					AfterClose();
			}
		}

		public int2 CellToMinimapPixel(CPos p) => projection.PixelAt(p.ToMPos(world.Map));

		public CPos MinimapPixelToCell(int2 p) => projection.CellAt(p).ToCPos(world.Map);

		void DrawControlGroups()
		{
			var groups = world.WorldActor.TraitOrDefault<IControlGroups>();
			if (groups == null || world.LocalPlayer == null) return;
			var font = Game.Renderer.Fonts["Bold"];
			for (var group = 0; group < groups.Groups.Length; group++)
			{
				foreach (var actor in groups.GetActorsInControlGroup(group))
				{
					if (!actor.IsInWorld || actor.IsDead || actor.Disposed || actor.Owner != world.LocalPlayer) continue;
					var p = CellToMinimapPixel(world.Map.CellContaining(actor.CenterPosition));
					if (!mapRect.Contains(p)) continue;
					var text = groups.Groups[group];
					var size = font.Measure(text);
					font.DrawTextWithContrast(text, new float2(p.X - size.X / 2, p.Y - size.Y / 2),
						group == HighlightedControlGroup ? Color.Yellow : Color.White, Color.Black, 2);
				}
			}
		}

		public override void Removed()
		{
			base.Removed();
			Dispose();
		}

		public void Dispose()
		{
			if (disposed)
				return;
			disposed = true;

			// A removed radar can outlive its UI while the world still ticks.
			// Detach every subscription before invalidating its backing pixels.
			world.RenderPlayerChanged -= WorldOnRenderPlayerChanged;
			if (shroud != null)
				shroud.OnShroudChanged -= UpdateShroudCell;
			if (playerRadarTerrain != null)
				playerRadarTerrain.CellTerrainColorChanged -= CellTerrainColorChanged;
			else
			{
				world.Map.Tiles.CellEntryChanged -= CellTerrainColorChanged;
				foreach (var rtl in radarTerrainLayers)
					rtl.CellEntryChanged -= CellTerrainColorChanged;
			}

			shroud = null;
			playerRadarTerrain = null;
			currentPlayer = null;
			radarSheet?.Dispose();
			radarData = null;
			terrainSprite = actorSprite = shroudSprite = null;
		}
	}
}

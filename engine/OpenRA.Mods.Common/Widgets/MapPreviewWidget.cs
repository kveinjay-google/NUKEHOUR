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
using OpenRA.Network;
using OpenRA.Mods.Common.Graphics;
using OpenRA.Primitives;
using OpenRA.Widgets;

namespace OpenRA.Mods.Common.Widgets
{
	public class SpawnOccupant
	{
		public readonly Color Color;
		public readonly string PlayerName;
		public readonly int Team;
		public readonly string Faction;
		public readonly int SpawnPoint;

		public SpawnOccupant(Session.Client client)
		{
			Color = client.Color;
			PlayerName = client.IsBot ? FluentProvider.GetMessage(client.Name) : client.Name;
			Team = client.Team;
			Faction = client.Faction;
			SpawnPoint = client.SpawnPoint;
		}

		public SpawnOccupant(GameInformation.Player player)
		{
			Color = player.Color;
			PlayerName = player.IsBot ? FluentProvider.GetMessage(player.Name) : player.Name;
			Team = player.Team;
			Faction = player.FactionId;
			SpawnPoint = player.SpawnPoint;
		}

		public SpawnOccupant(GameClient player, bool suppressFaction)
		{
			Color = player.Color;
			PlayerName = player.IsBot ? FluentProvider.GetMessage(player.Name) : player.Name;
			Team = player.Team;
			Faction = !suppressFaction ? player.Faction : null;
			SpawnPoint = player.SpawnPoint;
		}
	}

	public class MapPreviewWidget : Widget, IWidgetTouchMapGestureTarget
	{
		static readonly int[] NoDisabledSpawnPoints = Array.Empty<int>();

		public readonly bool IgnoreMouseInput = false;
		public bool ShowSpawnPoints = true;

		public readonly string TooltipContainer;
		public readonly string TooltipTemplate = "SPAWN_TOOLTIP";
		readonly Lazy<TooltipContainerWidget> tooltipContainer;

		readonly Sprite spawnClaimed, spawnUnclaimed, spawnDisabled;
		readonly SpriteFont spawnFont;
		readonly Color spawnColor, spawnContrastColor;
		readonly int2 spawnLabelOffset;

		public Func<MapPreview> Preview = () => null;
		public Func<Dictionary<int, SpawnOccupant>> SpawnOccupants = () => new Dictionary<int, SpawnOccupant>();
		public Func<IEnumerable<int>> DisabledSpawnPoints = () => NoDisabledSpawnPoints;
		public Action<MouseInput> OnMouseDown = _ => { };
		public Action<int> OnPreviewSwipe;
		public int TooltipSpawnIndex = -1;
		public bool ShowUnoccupiedSpawnpoints = true;
		public bool ShowSpawnNames;
		public bool ShowSpawnTeams;
		public bool PulseUnoccupiedSpawns;
		public bool ShowTerrain;
		public Func<int> HighlightedSpawn = () => 0;
		public Func<Color> HighlightColor = () => Color.White;
		DetailedMapPreview terrainPreview;
		string terrainUid;
		float zoom = 1;
		float2 pan;
		int2 dragOrigin, previousMouse;
		bool dragged;
		public bool DetailedPreviewReady => terrainPreview?.Image != null;
		public DetailedMapPreview TerrainPreview => terrainPreview;

		Rectangle mapRect;
		float previewScale = 0;
		Sprite minimap;

		public int CornerRadius;

		public MapPreviewWidget()
		{
			tooltipContainer = Exts.Lazy(() => Ui.Root.Get<TooltipContainerWidget>(TooltipContainer));

			spawnClaimed = ChromeProvider.GetImage("lobby-bits", "spawn-claimed");
			spawnUnclaimed = ChromeProvider.GetImage("lobby-bits", "spawn-unclaimed");
			spawnDisabled = ChromeProvider.GetImage("lobby-bits", "spawn-disabled") ?? spawnUnclaimed;
			spawnFont = Game.Renderer.Fonts[ChromeMetrics.Get<string>("SpawnFont")];
			spawnColor = ChromeMetrics.Get<Color>("SpawnColor");
			spawnContrastColor = ChromeMetrics.Get<Color>("SpawnContrastColor");
			spawnLabelOffset = ChromeMetrics.Get<int2>("SpawnLabelOffset");
		}

		protected MapPreviewWidget(MapPreviewWidget other)
			: base(other)
		{
			OnPreviewSwipe = other.OnPreviewSwipe;
			CornerRadius = other.CornerRadius;
			SpawnHitRadius = other.SpawnHitRadius;
			Preview = other.Preview;

			IgnoreMouseInput = other.IgnoreMouseInput;
			ShowSpawnPoints = other.ShowSpawnPoints;
			TooltipTemplate = other.TooltipTemplate;
			TooltipContainer = other.TooltipContainer;
			SpawnOccupants = other.SpawnOccupants;
			ShowSpawnNames = other.ShowSpawnNames;
			ShowSpawnTeams = other.ShowSpawnTeams;
			PulseUnoccupiedSpawns = other.PulseUnoccupiedSpawns;
			ShowTerrain = other.ShowTerrain;

			tooltipContainer = Exts.Lazy(() => Ui.Root.Get<TooltipContainerWidget>(TooltipContainer));

			spawnClaimed = ChromeProvider.GetImage("lobby-bits", "spawn-claimed");
			spawnUnclaimed = ChromeProvider.GetImage("lobby-bits", "spawn-unclaimed");
			spawnDisabled = ChromeProvider.GetImage("lobby-bits", "spawn-disabled") ?? spawnUnclaimed;
			spawnFont = Game.Renderer.Fonts[ChromeMetrics.Get<string>("SpawnFont")];
			spawnColor = ChromeMetrics.Get<Color>("SpawnColor");
			spawnContrastColor = ChromeMetrics.Get<Color>("SpawnContrastColor");
			spawnLabelOffset = ChromeMetrics.Get<int2>("SpawnLabelOffset");
		}

		public bool AcceptsTouch(int2 position) => !IgnoreMouseInput && ShowTerrain && DetailedPreviewReady && RenderBounds.Contains(position);
		public void BeginTouch(int2 position) { }
		public void HandleTouchLongPress(int2 origin, int2 position) { }
		public void HandleTouchPan(int2 delta)
		{
			if (zoom > 1) pan += delta.ToFloat2();
		}
		public void HandleTouchPinch(int direction)
		{
			var next = Math.Clamp(zoom * (float)Math.Pow(1.2, direction), 1, 6);
			pan *= next / zoom;
			zoom = next;
		}

		public override Widget Clone() { return new MapPreviewWidget(this); }

		public override bool HandleMouseInput(MouseInput mi)
		{
			if (OnPreviewSwipe != null)
			{
				if (mi.Event == MouseInputEvent.Down && mi.Button == MouseButton.Left)
				{
					if (!TakeMouseFocus(mi)) return false;
					dragOrigin = mi.Location;
					return true;
				}

				if (HasMouseFocus && mi.Event == MouseInputEvent.Move)
					return true;

				if (HasMouseFocus && (mi.Event == MouseInputEvent.Up || mi.Event == MouseInputEvent.Cancel))
				{
					YieldMouseFocus(mi);
					var direction = PreviewSwipeDirection(mi.Location - dragOrigin, 32);
					if (mi.Event == MouseInputEvent.Up && direction != 0)
						OnPreviewSwipe(direction);
					return true;
				}

				return false;
			}

			if (IgnoreMouseInput)
				return base.HandleMouseInput(mi);

			if (ShowTerrain && DetailedPreviewReady)
			{
				if (mi.Event == MouseInputEvent.Scroll)
				{
					var next = Math.Clamp(zoom * (float)Math.Pow(1.2, mi.Delta.Y), 1, 6);
					var center = new float2(RenderBounds.X + RenderBounds.Width / 2f, RenderBounds.Y + RenderBounds.Height / 2f);
					pan = (pan - (mi.Location.ToFloat2() - center)) * (next / zoom) + mi.Location.ToFloat2() - center;
					zoom = next;
					return true;
				}
				if (mi.Event == MouseInputEvent.Down && (mi.Button == MouseButton.Left || mi.Button == MouseButton.Middle))
				{
					if (!TakeMouseFocus(mi)) return false;
					dragOrigin = previousMouse = mi.Location;
					dragged = false;
					return true;
				}
				if (HasMouseFocus && mi.Event == MouseInputEvent.Move)
				{
					dragged |= (mi.Location - dragOrigin).LengthSquared > 36;
					if (dragged && !mi.IsTouch) pan += (mi.Location - previousMouse).ToFloat2();
					previousMouse = mi.Location;
					return true;
				}
				if (HasMouseFocus && (mi.Event == MouseInputEvent.Up || mi.Event == MouseInputEvent.Cancel))
				{
					YieldMouseFocus(mi);
					if (!dragged && mi.Event == MouseInputEvent.Up && mi.Button == MouseButton.Left) OnMouseDown(mi);
					return true;
				}
				return false;
			}

			if (mi.Event != MouseInputEvent.Down)
				return false;

			OnMouseDown(mi);
			return true;
		}

		public static int PreviewSwipeDirection(int2 delta, int threshold)
		{
			var dominant = Math.Abs(delta.X) >= Math.Abs(delta.Y) ? delta.X : delta.Y;
			return Math.Abs(dominant) < threshold ? 0 : dominant < 0 ? 1 : -1;
		}

		public override void MouseEntered()
		{
			if (TooltipContainer != null)
				tooltipContainer.Value.SetTooltip(TooltipTemplate, new WidgetArgs()
					{
						{ "preview", this },
						{ "showUnoccupiedSpawnpoints", ShowUnoccupiedSpawnpoints }
					});
		}

		public override void MouseExited()
		{
			if (TooltipContainer != null)
				tooltipContainer.Value.RemoveTooltip();
		}

		// Shared hit test for taps and drag drops, including zoom and pan projection.
		public int SpawnHitRadius = 22;

		public int SpawnAt(int2 location)
		{
			var preview = Preview();
			if (!Loaded || preview == null || !RenderBounds.Contains(location) || !mapRect.Contains(location)) return 0;
			return preview.SpawnPoints.Select((cell, index) => (Spawn: index + 1, Distance: (ConvertToPreview(cell, preview.GridType) - location).LengthSquared))
				.Where(point => point.Distance <= (long)Math.Clamp(SpawnHitRadius, 22, 256) * Math.Clamp(SpawnHitRadius, 22, 256)).OrderBy(point => point.Distance).Select(point => point.Spawn).FirstOrDefault();
		}

		public static int2 ConstrainSpawnPosition(int2 position, Rectangle area, int radius)
		{
			// Keep the complete marker, color ring and pulse clear of the rounded map edge.
			var insetX = Math.Min(Math.Max(0, radius) + 8, Math.Max(0, area.Width / 2));
			var insetY = Math.Min(Math.Max(0, radius) + 8, Math.Max(0, area.Height / 2));
			return new int2(Math.Clamp(position.X, area.Left + insetX, area.Right - insetX),
				Math.Clamp(position.Y, area.Top + insetY, area.Bottom - insetY));
		}

		public int2 ConvertToPreview(CPos cell, MapGridType gridType)
		{
			// Drawing and hit testing must agree even at the rounded edges of the slot preview.
			if (Id == "CONFIG_SPAWN_MAP")
				return ConstrainSpawnPosition(ProjectToPreview(cell, gridType), mapRect, ConfigMarkerRadius + 7);

			var radius = Math.Max(18, (int)Math.Ceiling(Math.Max(Math.Max(spawnClaimed.Size.X, spawnClaimed.Size.Y),
				Math.Max(Math.Max(spawnUnclaimed.Size.X, spawnUnclaimed.Size.Y), Math.Max(spawnDisabled.Size.X, spawnDisabled.Size.Y))) / 2) + 9);
			return ConstrainSpawnPosition(ProjectToPreview(cell, gridType), mapRect, radius);
		}

		int2 ProjectToPreview(CPos cell, MapGridType gridType)
		{
			if (DetailedPreviewReady)
			{
				var pointOnMap = terrainPreview.ProjectCell(cell) - new float2(terrainPreview.WorldBounds.X, terrainPreview.WorldBounds.Y);
				return mapRect.Location + new int2((int)(pointOnMap.X * mapRect.Width / terrainPreview.WorldBounds.Width), (int)(pointOnMap.Y * mapRect.Height / terrainPreview.WorldBounds.Height));
			}
			var preview = Preview();
			var point = cell.ToMPos(gridType);
			var cellWidth = gridType == MapGridType.RectangularIsometric ? 2 : 1;
			var dx = (int)(previewScale * cellWidth * (point.U - preview.Bounds.Left));
			var dy = (int)(previewScale * (point.V - preview.Bounds.Top));

			// Odd rows are shifted right by 1px
			if ((point.V & 1) == 1)
				dx++;

			return new int2(mapRect.X + dx, mapRect.Y + dy);
		}

		public override void Tick()
		{
			var preview = Preview();
			if (!ShowTerrain || preview == null) return;
			if (terrainUid != preview.Uid)
			{
				terrainPreview?.Dispose();
				terrainUid = preview.Uid;
				terrainPreview = new DetailedMapPreview(Game.ModData, preview);
				zoom = 1;
				pan = float2.Zero;
			}
			terrainPreview.Tick();
		}

		public override void Removed()
		{
			terrainPreview?.Dispose();
			terrainPreview = null;
			base.Removed();
		}

		public override void Draw()
		{
			if (!ShowTerrain) { DrawMap(); return; }
			Game.Renderer.EnableScissor(RenderBounds);
			try { DrawMap(); }
			finally { Game.Renderer.DisableScissor(); }
			if (!DetailedPreviewReady)
			{
				var text = FluentProvider.GetMessage(terrainPreview?.Complete == true ? "map-preview-detail-unavailable" : "map-preview-detail-loading");
				var font = Game.Renderer.Fonts["Bold"];
				var size = font.Measure(text);
				var position = new int2(RenderBounds.X + (RenderBounds.Width - size.X) / 2, RenderBounds.Y + 8);
				font.DrawTextWithContrast(text, position, Color.White, Color.Black, 2);
			}
		}

		void DrawMap()
		{
			var preview = Preview();
			if (preview == null)
				return;

			// Stash a copy of the minimap to ensure consistency
			// (it may be modified by another thread)
			minimap = terrainPreview?.Image ?? preview.GetMinimap();
			if (minimap == null)
				return;

			// Update map rect
			const int mapBorder = 3;
			var frameInset = ShowTerrain ? mapBorder : 0;
			previewScale = Math.Min(Math.Max(1, RenderBounds.Width - 2 * frameInset) / minimap.Size.X,
				Math.Max(1, RenderBounds.Height - 2 * frameInset) / minimap.Size.Y);
			var w = (int)(previewScale * minimap.Size.X * zoom);
			var h = (int)(previewScale * minimap.Size.Y * zoom);
			pan = new float2(Math.Clamp(pan.X, -Math.Max(0, (w - RenderBounds.Width) / 2f), Math.Max(0, (w - RenderBounds.Width) / 2f)),
				Math.Clamp(pan.Y, -Math.Max(0, (h - RenderBounds.Height) / 2f), Math.Max(0, (h - RenderBounds.Height) / 2f)));
			var x = RenderBounds.X + (RenderBounds.Width - w) / 2 + (int)pan.X;
			var y = RenderBounds.Y + (RenderBounds.Height - h) / 2 + (int)pan.Y;
			mapRect = new Rectangle(x, y, w, h);

			if (ShowTerrain)
			{
				var frame = new Rectangle(x - mapBorder, y - mapBorder, w + 2 * mapBorder, h + 2 * mapBorder);
				LobbyPosterArt.DrawPanel("lobby-deployment-map-frame", frame, CornerRadius + mapBorder);
			}
			RoundedWidgetClip.Draw(mapRect, CornerRadius, () => WidgetUtils.DrawSprite(minimap, mapRect.Location, mapRect.Size));

			TooltipSpawnIndex = -1;
			if (ShowSpawnPoints)
			{
				var spawnPoints = preview.SpawnPoints;
				var occupants = SpawnOccupants();
				var disabledSpawnPoints = DisabledSpawnPoints();
				var gridType = preview.GridType;
				for (var i = 0; i < spawnPoints.Length; i++)
				{
					var p = spawnPoints[i];

					// Spawn numbers are 1 indexed with 0 meaning "random spawn".
					var occupied = occupants.TryGetValue(i + 1, out var occupant);
					var disabled = disabledSpawnPoints.Contains(i + 1);
					var pos = ConvertToPreview(p, gridType);
					if (ShowTerrain && !RenderBounds.Contains(pos)) continue;

					var sprite = disabled ? spawnDisabled : occupied ? spawnClaimed : spawnUnclaimed;
					if (Id == "CONFIG_SPAWN_MAP")
					{
						DrawConfigSpawn(pos, i + 1, sprite, occupant, disabled);
						continue;
					}

					var offset = sprite.Size.XY.ToInt2() / 2;
					if (PulseUnoccupiedSpawns && !occupied && !disabled)
					{
						var pulse = (1 + Math.Sin(Environment.TickCount64 * Math.PI / 1100)) / 2;
						var glowRadius = Math.Max(offset.X, offset.Y) + 4 + (int)(5 * pulse);
						WidgetUtils.FillEllipseWithColor(new Rectangle(pos.X - glowRadius, pos.Y - glowRadius, 2 * glowRadius, 2 * glowRadius),
							Color.FromArgb(35 + (int)(45 * pulse), 35, 195, 245));
					}
					if (HighlightedSpawn() == i + 1)
						WidgetUtils.FillEllipseWithColor(new Rectangle(pos.X - 18, pos.Y - 18, 36, 36), HighlightColor());

					if (((pos - Viewport.LastMousePos).ToFloat2() / offset.ToFloat2()).LengthSquared <= 1)
						TooltipSpawnIndex = spawnPoints.IndexOf(p) + 1;

					if (disabled)
					{
						WidgetUtils.DrawSprite(spawnDisabled, pos - offset);
						continue;
					}

					if (occupied)
						WidgetUtils.FillEllipseWithColor(
							new Rectangle(
								pos.X - offset.X + 1,
								pos.Y - offset.Y + 1,
								(int)sprite.Size.X - 2,
								(int)sprite.Size.Y - 2),
							occupant.Color);

					// Draw the owner color outside the opaque marker face, so chrome cannot hide it.
					if (occupied)
						WidgetUtils.FillEllipseWithColor(new Rectangle(pos.X-offset.X-3,pos.Y-offset.Y-3,2*offset.X+6,2*offset.Y+6),occupant.Color);
					WidgetUtils.DrawSprite(sprite, pos - offset);

					var number = Convert.ToChar('A' + spawnPoints.IndexOf(p)).ToString();
					var textOffset = spawnFont.Measure(number) / 2 + spawnLabelOffset;

					spawnFont.DrawTextWithContrast(number, pos - textOffset, spawnColor, spawnContrastColor, 1);
				}

				if (ShowSpawnNames)
					DrawSpawnNames(preview, occupants);
			}
		}

		int ConfigMarkerRadius
		{
			get
			{
				var edge = Math.Min(mapRect.Width, mapRect.Height);
				return Math.Min(Math.Clamp((edge + 11) / 22, 13, 22), Math.Max(1, edge / 2 - 8));
			}
		}

		void DrawConfigSpawn(int2 pos, int spawn, Sprite sprite, SpawnOccupant occupant, bool disabled)
		{
			var radius = ConfigMarkerRadius;
			Rectangle Disc(int r) => new Rectangle(pos.X - r, pos.Y - r, 2 * r, 2 * r);
			if ((pos - Viewport.LastMousePos).LengthSquared <= radius * radius)
				TooltipSpawnIndex = spawn;

			var selected = !disabled && occupant != null && HighlightedSpawn() == spawn;
			if (!disabled && occupant != null && !selected)
				WidgetUtils.FillEllipseWithColor(Disc(radius), occupant.Color);

			// The unclaimed disc has a transparent two-pixel gutter within its 22px tile.
			var art = Disc(!disabled && occupant == null ? (radius * 11 + 4) / 9 : radius);
			WidgetUtils.DrawSprite(sprite, art.Location, art.Size);
			if (disabled || radius < 7)
				return;

			if (selected)
			{
				var light = new LobbySelectionLight(pos);
				var width = Math.Clamp(radius / 12f, 1, 1.65f);
				var color = occupant.Color;
				light.Band(0, radius - 1.7f * width, color, color);
				light.DrawHalo(radius, width, 7, color, 165);
			}

			var label = Convert.ToChar('A' + spawn - 1).ToString();
			var fontName = radius >= 20 ? "SettingsTitle" : radius >= 17 ? "BigBold" : radius >= 12 ? "MediumBold" : "Bold";
			var font = Game.Renderer.Fonts.TryGetValue(fontName, out var available) ? available : spawnFont;
			var ink = font.MeasureGlyphBounds(label);
			var origin = pos - new int2(ink.X + ink.Width / 2, ink.Y + ink.Height / 2);
			font.DrawTextWithContrast(label, origin, spawnColor, spawnContrastColor, radius >= 17 ? 2 : 1);
		}

		void DrawSpawnNames(MapPreview preview, Dictionary<int, SpawnOccupant> occupants)
		{
			var font = Game.Renderer.Fonts[ShowTerrain && mapRect.Height < 160 ? "Tiny" : "Small"];
			var maxWidth = Math.Max(1, Math.Min(180, mapRect.Width / 2) - 12);
			var labels = new List<Rectangle>();
			var radius = (int)spawnClaimed.Size.Y / 2 + 5;
			foreach (var spawn in preview.SpawnPoints)
			{
				var position = ConvertToPreview(spawn, preview.GridType);
				labels.Add(new Rectangle(position.X - radius, position.Y - radius, 2 * radius, 2 * radius));
			}
			for (var i = 0; i < preview.SpawnPoints.Length; i++)
			{
				if (!occupants.TryGetValue(i + 1, out var occupant))
					continue;

				var text = WidgetUtils.TruncateText(occupant.PlayerName, maxWidth, font);
				var textSize = font.Measure(text);
				var team = ShowSpawnTeams ? occupant.Team == 0 ? FluentProvider.GetMessage("lobby-poster-no-team")
					: FluentProvider.GetMessage("map-deployment-team", "team", occupant.Team) : "";
				var teamSize = font.Measure(team);
				var pos = ConvertToPreview(preview.SpawnPoints[i], preview.GridType);
				if (ShowTerrain && !RenderBounds.Contains(pos)) continue;
				var area = ShowTerrain ? Rectangle.Intersect(mapRect, RenderBounds) : mapRect;
				var insetX = Math.Min(8, Math.Max(0, (area.Width - 1) / 2));
				var insetY = Math.Min(8, Math.Max(0, (area.Height - 1) / 2));
				area = new Rectangle(area.X + insetX, area.Y + insetY, Math.Max(1, area.Width - 2 * insetX), Math.Max(1, area.Height - 2 * insetY));
				var label = GetSpawnNameBounds(pos, new Size(Math.Max(textSize.X, teamSize.X) + 18, textSize.Y + 6 + (ShowSpawnTeams ? teamSize.Y + 2 : 0)), area, radius, labels);
				labels.Add(label);
				RoundedWidgetClip.Draw(label, 7, () =>
				{
					WidgetUtils.FillRectWithColor(label, Color.FromArgb(225, 8, 12, 16));
				});
				font.DrawTextWithContrast(text, new int2(label.X + 9, label.Y + 3), Color.White, Color.Black, 1);
				if (ShowSpawnTeams)
					font.DrawTextWithContrast(team, new int2(label.X + 9, label.Y + 5 + textSize.Y), Color.White, Color.Black, 1);
			}
		}

		public static Rectangle GetSpawnNameBounds(int2 position, Size size, Rectangle area, int radius)
			=> GetSpawnNameBounds(position, size, area, radius, Array.Empty<Rectangle>());

		public static Rectangle GetSpawnNameBounds(int2 position, Size size, Rectangle area, int radius, IReadOnlyList<Rectangle> occupied)
		{
			var width = Math.Min(size.Width, area.Width);
			var height = Math.Min(size.Height, area.Height);
			var marker = new Rectangle(position.X - radius, position.Y - radius, 2 * radius, 2 * radius);
			var candidates = new[]
			{
				new int2(position.X + radius, position.Y - height / 2),
				new int2(position.X - radius - width, position.Y - height / 2),
				new int2(position.X - width / 2, position.Y + radius),
				new int2(position.X - width / 2, position.Y - radius - height),
				new int2(position.X + radius, position.Y + radius),
				new int2(position.X - radius - width, position.Y + radius),
				new int2(position.X + radius, position.Y - radius - height),
				new int2(position.X - radius - width, position.Y - radius - height)
			};
			var best = Rectangle.Empty;
			var bestOverlap = long.MaxValue;
			foreach (var candidate in candidates)
			{
				var bounds = new Rectangle(Math.Clamp(candidate.X, area.Left, area.Right - width),
					Math.Clamp(candidate.Y, area.Top, area.Bottom - height), width, height);
				long Overlap(Rectangle obstacle)
				{
					var intersection = Rectangle.Intersect(bounds, obstacle);
					return (long)intersection.Width * intersection.Height;
				}
				var overlap = Overlap(marker);
				foreach (var obstacle in occupied) overlap += Overlap(obstacle);
				if (overlap >= bestOverlap) continue;
				best = bounds;
				bestOverlap = overlap;
				if (overlap == 0) break;
			}
			return best;
		}

		public bool Loaded => minimap != null;
	}
}

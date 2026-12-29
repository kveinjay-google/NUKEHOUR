using System;
using System.Collections.Generic;
using OpenRA.Graphics;
using OpenRA.Mods.Common.Widgets;
using OpenRA.Primitives;
using OpenRA.Widgets;

namespace OpenRA.Mods.RA2.Widgets
{
	// All icon and shell artwork comes from generated PNGs. No vector icon fallback.
	sealed class MacCommandDockArt
	{
		readonly World world;
		string skin;
		Sprite[] frame;
		readonly Dictionary<string, Sprite> icons = new();
		readonly Dictionary<string, Sprite> activeIcons = new();
		static readonly string[] Names =
		{
			"ATTACK_MOVE", "STOP", "DEPLOY", "SCATTER", "GUARD",
			"REPAIR", "SELL", "MORE", "CLOSE", "GROUP",
			"FORCE_MOVE", "FORCE_ATTACK", "QUEUE_ORDERS", "STANCE_ATTACKANYTHING", "STANCE_DEFEND",
			"STANCE_RETURNFIRE", "STANCE_HOLDFIRE", "BEACON", "SELECT_ALL", "SELECT_BY_TYPE",
			"CYCLE_BASE", "TO_SELECTION", "TO_LAST_EVENT", "CYCLE_HARVESTERS", "REMOVE_FROM_GROUP"
		};

		public Color Accent { get; private set; }
		public MacCommandDockArt(World world) { this.world = world; }

		public void Refresh()
		{
			// Resolve only: never change the mobile skin's global state.
			var next = TouchFactionSkin.ResolveForPlayer(world?.LocalPlayer?.Faction.InternalName, world?.LocalPlayer == null);
			if (skin == next) return;
			skin = next;
			Accent = skin == "soviets" ? Color.FromArgb(241, 128, 106) :
				skin == "yuri" ? Color.FromArgb(205, 158, 246) : Color.FromArgb(137, 190, 242);
			foreach (var name in Names)
			{
				icons[name] = ChromeProvider.GetImage("mac-dock-clean-icons-" + skin, name);
				activeIcons[name] = icons[name];
			}

			for (var group = 1; group <= 5; group++)
				icons["GROUP_0" + group] = ChromeProvider.GetImage("mac-dock-squads-" + skin, "GROUP_0" + group);

			icons["BUY_CRATE"] = ChromeProvider.GetImage("commandbar-round-" + skin, "buy-crate");
			icons["COLLAPSE"] = ChromeProvider.GetImage("mac-dock-collapse-arrows-v2", skin + "-down");
			icons["EXPAND"] = ChromeProvider.GetImage("mac-dock-collapse-arrows-v2", skin + "-up");
			icons["AUTO_REPAIR"] = ChromeProvider.GetImage("commandbar-round-" + skin, "auto-repair");
			activeIcons["AUTO_REPAIR"] = ChromeProvider.GetImage("commandbar-round-" + skin + "-highlighted", "auto-repair");

			var panel = ChromeProvider.GetImage("mac-dock-panel-" + skin, "panel");
			var b = panel.Bounds;
			const int edge = 64;
			var xs = new[] { b.Left, b.Left + edge, b.Right - edge, b.Right };
			var ys = new[] { b.Top, b.Top + edge, b.Bottom - edge, b.Bottom };
			frame = new Sprite[9];
			for (var y = 0; y < 3; y++)
				for (var x = 0; x < 3; x++)
					frame[y * 3 + x] = new Sprite(panel.Sheet,
						new Rectangle(xs[x], ys[y], xs[x + 1] - xs[x], ys[y + 1] - ys[y]), panel.Channel);
		}

		public void DrawPanel(Rectangle b)
		{
			const int edge = 8;
			var xs = new[] { b.Left, b.Left + edge, b.Right - edge, b.Right };
			var ys = new[] { b.Top, b.Top + edge, b.Bottom - edge, b.Bottom };
			for (var y = 0; y < 3; y++)
				for (var x = 0; x < 3; x++)
					WidgetUtils.DrawSprite(frame[y * 3 + x], new float2(xs[x], ys[y]),
						new float2(xs[x + 1] - xs[x], ys[y + 1] - ys[y]));
		}

		public void DrawIcon(string id, Rectangle rect, bool disabled, bool activated = false)
		{
			var name = id;
			var icon = activated && !disabled && activeIcons.TryGetValue(name, out var lit) ? lit : icons[name];
			// Fade the sprite itself; a black rectangle also darkens transparent pixels
			// and leaves a conspicuous square on the continuous rail.
			var opacity = disabled ? 0.5f : 1f;
			Game.Renderer.RgbaSpriteRenderer.DrawSprite(icon,
				new float3(rect.Left, rect.Top, 0), new float3(rect.Right, rect.Top, 0),
				new float3(rect.Right, rect.Bottom, 0), new float3(rect.Left, rect.Bottom, 0),
				new float3(opacity, opacity, opacity), opacity);
			if (activated && !disabled) ButtonActivationOverlayWidget.DrawLight(rect, skin);
		}
	}
}

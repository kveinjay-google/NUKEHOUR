using System;
using OpenRA.Primitives;

namespace OpenRA.Mods.Common.Widgets.Logic
{
	public sealed class ReplayArchiveLayout
	{
		public bool IsPhone { get; private set; }
		public static ReplayArchiveLayout ForScreen(bool mobile, IosScreenSnapshot screen) =>
			mobile ? Build(screen.SafeBounds, screen.IsCompactPhone, !screen.IsCompactPhone, screen.LogicalPerPoint) :
			Create(new Rectangle(0, 0, screen.EffectiveSize.Width, screen.EffectiveSize.Height), false, 1);
		internal static ReplayArchiveLayout ForConsole(bool mobile, IosScreenSnapshot screen) =>
			Build(screen.SafeBounds, mobile && screen.IsCompactPhone, mobile && !screen.IsCompactPhone,
				mobile ? screen.LogicalPerPoint : 1, true);

		internal Rectangle Search => new Rectangle(List.Left, Header.Bottom - RowHeight, List.Width, RowHeight);
		internal Rectangle Recording => new Rectangle(Details.Left, Search.Y, Details.Width, RowHeight);
		public Rectangle Header { get; private set; }
		public Rectangle Filters { get; private set; }
		public Rectangle List { get; private set; }
		public Rectangle Details { get; private set; }
		public Rectangle Back { get; private set; }
		public Rectangle Watch { get; private set; }
		public int RowHeight { get; private set; }
		public static ReplayArchiveLayout Create(Rectangle safe, bool phone, double scale) => Build(safe, phone, false, scale);
		public static ReplayArchiveLayout CreateTablet(Rectangle safe, double scale) => Build(safe, false, true, scale);
		static ReplayArchiveLayout Build(Rectangle safe, bool phone, bool tablet, double scale, bool console = false)
		{
			var gap = Math.Max(8, (int)(8 * scale));
			var inset = phone ? Math.Max(2, (int)(2 * scale)) : Math.Max(16, (int)(16 * scale));
			var x = safe.X + (console ? Math.Max(inset, safe.Width / (phone ? 64 : 24)) : inset);
			var width = Math.Max(1, safe.Width - (x - safe.X) * 2);
			var row = Math.Max(36, (int)((phone ? 48 : tablet ? 56 : 40) * scale));
			var top = safe.Y + inset;
			var header = new Rectangle(x, top, width, console ? 2 * row + gap : row + 48);
			var footer = safe.Bottom - inset - row;
			var y = header.Bottom + gap;
			var height = Math.Max(1, footer - gap - y);
			var detailsWidth = Math.Max(1, (width - gap) * (phone ? 36 : 34) / 100);
			var list = new Rectangle(x, y, Math.Max(1, width - detailsWidth - gap), height);
			var buttonWidth = Math.Min(width / 3, (int)(220 * scale));
			return new ReplayArchiveLayout
			{
				IsPhone = phone,
				Header = header,
				Filters = list,
				List = list,
				Details = new Rectangle(list.Right + gap, y, detailsWidth, height),
				Back = new Rectangle(x, top, Math.Min(width / 5, (int)(160 * scale)), row),
				Watch = new Rectangle(x + width - buttonWidth, footer, buttonWidth, row),
				RowHeight = row
			};
		}
	}
}

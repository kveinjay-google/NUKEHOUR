using System;
using System.Globalization;
using System.Linq;
using OpenRA.Activities;
using OpenRA.Mods.Common.Activities;
using OpenRA.Mods.Common.Traits;
using OpenRA.Traits;

namespace OpenRA.Mods.RA2.Traits
{
	public static class RetailPatrolPath
	{
		public static bool TryParse(string text, out CPos[] cells)
		{
			cells = Array.Empty<CPos>();
			if (string.IsNullOrEmpty(text) || text.Length > 4096) return false;
			var tokens = text.Split(';');
			if (tokens.Length < 2 || tokens.Length > 256) return false;
			var parsed = new CPos[tokens.Length];
			for (var i = 0; i < tokens.Length; i++)
			{
				if (!int.TryParse(tokens[i], NumberStyles.Integer, CultureInfo.InvariantCulture, out var bits)) return false;
				parsed[i] = new CPos(bits);
			}
			if (parsed.Distinct().Count() < 2) return false;
			cells = parsed;
			return true;
		}
	}

	// One child move at a time: a closed plan never allocates an endless activity queue.
	public sealed class RetailPatrolActivity : Activity
	{
		readonly CPos[] cells;
		readonly IMove move;
		int next;
		public RetailPatrolActivity(IMove move, CPos[] cells) { this.move = move; this.cells = cells; }
		public override bool Tick(Actor self)
		{
			if (IsCanceling || self.IsDead || !self.IsInWorld) return true;
			var destination = move.NearestMoveableCell(self.World.Map.Clamp(cells[next]));
			next = (next + 1) % cells.Length;
			QueueChild(new AttackMoveActivity(self, () => move.MoveTo(destination, 1)));
			return false;
		}
	}
}

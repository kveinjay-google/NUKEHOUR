using System.Collections.Generic;
using System.Linq;
using OpenRA.Mods.Common.Traits;
using OpenRA.Primitives;
using OpenRA.Traits;

namespace OpenRA.Mods.RA2.Traits
{
	[TraitLocation(SystemActors.Player)]
	public sealed class Ra2CratePurchaseInfo : TraitInfo, Requires<PlayerResourcesInfo>
	{
		[ActorReference]
		public readonly string CrateActor = "crate";
		public readonly string SuccessSound = "ra2|audio/nukehour-crate-purchase.wav";
		public override object Create(ActorInitializer init) => new Ra2CratePurchase(this);
	}

	public enum CratePurchaseResult { Success, Unavailable, InsufficientFunds, NoBase, NoSpace }

	public sealed class Ra2CratePurchase : IResolveOrder, IProductionPaletteAction
	{
		public const string OrderId = "BuySupplyCrate";
		public const int Price = 500;
		public string PaletteActor => "equipment-crate-purchase";
		public string Caption => "equipment-crate-purchase.caption";
		public string QueueType => "Support";
		public string OrderString => OrderId;
		public int Cost => Price;
		public bool IsVisible(Actor playerActor) => IsAvailable(playerActor);
		const int Radius = 8;
		readonly Ra2CratePurchaseInfo info;
		static readonly CVec[] Neighbors = { new(0, -1), new(1, 0), new(0, 1), new(-1, 0) };
		static readonly HashSet<string> Land = new() { "Clear", "Rough", "Road", "Ore", "Gems" };

		public Ra2CratePurchase(Ra2CratePurchaseInfo info) { this.info = info; }

		public static bool IsAvailable(Actor self) => self != null && self.IsInWorld && !self.IsDead &&
			self == self.Owner.PlayerActor && !self.Owner.NonCombatant && self.Owner.WinState == WinState.Undefined &&
			!self.World.IsGameOver && self.World.Type == WorldType.Regular &&
			self.World.WorldActor.TraitOrDefault<Ra2CrateRules>()?.CanPurchase == true;

		CPos? FindCell(Actor self, Actor building)
		{
			var world = self.World;
			var origin = building.Location;
			var crateInfo = world.Map.Rules.Actors[info.CrateActor].TraitInfoOrDefault<CrateInfo>();
			var seen = new HashSet<CPos>();
			var queue = new Queue<CPos>();
			// Start at the entire foundation, so a large construction yard is not treated as one occupied cell.
			var foundation = building.Trait<Building>().OccupiedCells().OrderBy(c => c.Item1.Y).ThenBy(c => c.Item1.X).ToArray();
			// World-space down is the visible front in both rectangular and isometric maps.
			// Never use a local camera/player value in this synchronized placement decision.
			var front = foundation.Max(c => world.Map.CenterOfCell(c.Item1).Y);
			foreach (var (cell, _) in foundation)
				if (seen.Add(cell)) queue.Enqueue(cell);
			while (queue.Count > 0)
			{
				var cell = queue.Dequeue();
				foreach (var offset in Neighbors)
				{
					var next = cell + offset;
					if (System.Math.Abs(next.X - origin.X) > Radius || System.Math.Abs(next.Y - origin.Y) > Radius ||
						!seen.Add(next) || !world.Map.Contains(next) || world.Map.Height[next] != world.Map.Height[cell] || !Land.Contains(world.Map.GetTerrainInfo(next).Type) ||
						(crateInfo != null && !crateInfo.CanExistInCell(world, next))) continue;
					var occupants = world.ActorMap.GetActorsAt(next).ToArray();
					if (occupants.Length == 0 && world.Map.CenterOfCell(next).Y > front) return next;
					// Search through moving units, never through walls, cliffs or buildings. Crates themselves are traversable pickups.
					if (occupants.All(a => a.TraitOrDefault<Mobile>() != null || a.TraitOrDefault<Crate>() != null)) queue.Enqueue(next);
				}
			}
			return null;
		}

		// Called at frame end: placement and debit are a single serialized transaction.
		public CratePurchaseResult TryPurchase(Actor self)
		{
			if (!IsAvailable(self)) return CratePurchaseResult.Unavailable;
			var resources = self.Trait<PlayerResources>();
			if (resources.GetCashAndResources() < Price) return CratePurchaseResult.InsufficientFunds;
			var bases = self.World.ActorsHavingTrait<BaseBuilding>().Where(a => a.Owner == self.Owner &&
				a.IsInWorld && !a.IsDead && a.TraitOrDefault<Building>() != null).OrderBy(a => a.ActorID).Take(32).ToArray();
			if (bases.Length == 0) return CratePurchaseResult.NoBase;
			foreach (var building in bases)
			{
				var cell = FindCell(self, building);
				if (!cell.HasValue) continue;
				if (!resources.TakeCash(Price)) return CratePurchaseResult.InsufficientFunds;
				self.World.CreateActor(info.CrateActor, new TypeDictionary
				{
					new OwnerInit(self.World.WorldActor.Owner),
					new LocationInit(cell.Value),
					new CrateSkipPickupReplacementInit(true),
				});
				return CratePurchaseResult.Success;
			}
			return CratePurchaseResult.NoSpace;
		}

		void IResolveOrder.ResolveOrder(Actor self, Order order)
		{
			if (order.OrderString != OrderId || order.Subject != self || order.IsImmediate) return;
			self.World.AddFrameEndTask(_ =>
			{
				var result = TryPurchase(self);
				if (result == CratePurchaseResult.Success)
					Game.Sound.PlayToPlayer(SoundType.UI, self.Owner, info.SuccessSound);
				else
					TextNotificationsManager.AddTransientLine(self.Owner, result switch
					{
						CratePurchaseResult.InsufficientFunds => "crate-purchase-no-funds",
						CratePurchaseResult.NoBase => "crate-purchase-no-base",
						CratePurchaseResult.NoSpace => "crate-purchase-no-space",
						_ => "crate-purchase-unavailable"
					});
			});
		}
	}
}

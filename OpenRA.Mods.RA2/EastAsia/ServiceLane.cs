using System.Collections.Generic;
using System.Linq;
using OpenRA.Activities;
using OpenRA.Mods.Common.Activities;
using OpenRA.Mods.Common.Traits;
using OpenRA.Traits;

namespace OpenRA.Mods.ServiceLane.Traits
{
    public sealed class ServiceLaneInfo : TraitInfo
    {
        public override object Create(ActorInitializer init) => new ServiceLane();
    }

    public sealed class ServiceLane
    {
        readonly List<Actor> requests = new List<Actor>();
        public void Leave(Actor actor) => requests.Remove(actor);
        public bool Enter(Actor host, Actor actor)
        {
            requests.RemoveAll(a => a.IsDead || !a.IsInWorld);
            if (!requests.Contains(actor))
                requests.Add(actor);
            if (requests[0] != actor)
                return false;
            // A cancelled repair can still be moving off the ramp.
            for (var i = 2; i <= 3; i++)
                if (host.World.ActorMap.GetActorsAt(host.Location + new CVec(i, 1))
                    .Any(a => a != actor && a != host && a.TraitOrDefault<Mobile>() != null))
                    return false;
            return true;
        }
    }

    public sealed class LaneRepairableInfo : RepairableInfo
    {
        public override object Create(ActorInitializer init) => new LaneRepairable(init.Self, this);
    }

    public sealed class LaneRepairable : Repairable, IResolveOrder
    {
        public LaneRepairable(Actor self, LaneRepairableInfo info) : base(self, info) { }
        void IResolveOrder.ResolveOrder(Actor self, Order order)
        {
            if (order.OrderString != "Repair" || order.Target.Type != TargetType.Actor ||
                self.Info.HasTraitInfo<AircraftInfo>())
                return;
            var host = order.Target.Actor;
            if (!Info.RepairActors.Contains(host.Info.Name) ||
                (self.Trait<IHealth>().DamageState == DamageState.Undamaged &&
                self.TraitOrDefault<Rearmable>()?.RearmableAmmoPools.Any(pool => !pool.HasFullAmmo) != true))
                return;
            var lane = host.TraitOrDefault<ServiceLane>();
            Activity activity = lane == null ? new Resupply(self, host, new WDist(512)) :
                new WaitForLane(host, lane);
            self.QueueActivity(order.Queued, activity);
            self.ShowTargetLines();
        }
    }

    sealed class WaitForLane : Activity
    {
        readonly Actor host;
        readonly ServiceLane lane;
        bool entered;
        bool parked;
        void ClearDefaultExit(Actor self)
        {
            var rally = host.TraitOrDefault<RallyPoint>();
            var center = host.Location + new CVec(6, 1);
            if (NextActivity != null || rally == null || rally.Path.Count != 1 ||
                rally.Path[0] != center || (self.Location - center).LengthSquared > 2)
                return;
            var mobile = self.TraitOrDefault<Mobile>();
            if (mobile == null)
                return;
            foreach (var side in new[] { 2, -2 })
            {
                var cell = center + new CVec(0, side);
                if (!self.World.Map.Contains(cell) || !mobile.CanEnterCell(cell) || !mobile.CanStayInCell(cell))
                    continue;
                var clear = true;
                for (var x = -1; x <= 1; x++)
                    for (var y = -1; y <= 1; y++)
                        if (self.World.ActorMap.GetActorsAt(cell + new CVec(x,y))
                            .Any(a => a != self && a.TraitOrDefault<Mobile>() != null))
                            clear = false;
                if (!clear)
                    continue;
                QueueChild(mobile.MoveTo(cell));
                return;
            }
        }
        public WaitForLane(Actor host, ServiceLane lane) { this.host = host; this.lane = lane; }
        public override bool Tick(Actor self)
        {
            if (IsCanceling || host.IsDead || !host.IsInWorld || !host.Owner.IsAlliedWith(self.Owner))
                return true;
            if (entered)
            {
                if (parked)
                    return true;
                parked = true;
                ClearDefaultExit(self);
                return false;
            }
            if (lane.Enter(host, self))
            {
                entered = true;
                QueueChild(new Resupply(self, host, new WDist(512)));
            }
            return false;
        }
        protected override void OnLastRun(Actor self) => lane.Leave(self);
        protected override void OnActorDispose(Actor self) => lane.Leave(self);
    }
}

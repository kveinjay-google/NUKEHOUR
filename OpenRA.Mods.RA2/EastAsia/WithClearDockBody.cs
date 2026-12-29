using System.Linq;
using System.Collections.Generic;
using OpenRA.Traits;
using OpenRA.Mods.Common.Traits;

using OpenRA.Mods.EastAsia.Traits;
namespace OpenRA.Mods.LayerSync.Traits
{
    public class WithClearDockBodyInfo : WithRetainedSpriteBodyInfo
    {
        public override object Create(ActorInitializer init) => new WithClearDockBody(init, this);
    }

    public class WithClearDockBody : WithRetainedSpriteBody, ITick, INotifyProduction
    {
        readonly HashSet<string> types;
        readonly Dictionary<Actor, (CPos Exit, int Produced)> departing = new();
        Player owner;
        ProductionQueue[] queues;

        public WithClearDockBody(ActorInitializer init, WithClearDockBodyInfo info)
            : base(init, info)
        {
            types = init.Self.Info.TraitInfos<ProductionInfo>().SelectMany(p => p.Produces).ToHashSet();
        }

        void INotifyProduction.UnitProduced(Actor self, Actor ship, CPos exit)
        {
            departing[ship] = (exit, self.World.WorldTick);
        }

        void ITick.Tick(Actor self)
        {
            foreach (var ship in departing.Keys.ToArray())
                if (!ship.IsInWorld || ship.IsDead ||
                    (ship.Location - departing[ship].Exit).LengthSquared > 9 ||
                    // Short rallies can leave a stationary ship inside the exit radius indefinitely.
                    (self.World.WorldTick - departing[ship].Produced >= 60 && ship.IsIdle))
                    departing.Remove(ship);
            if (IsTraitDisabled || DefaultAnimation.CurrentSequence == null)
                return;
            var name = DefaultAnimation.CurrentSequence.Name;
            var idle = NormalizeSequence(self, Info.Sequence);
            var assembly = NormalizeSequence(self, "ship-assembly");
            if (name != idle && name != assembly)
                return;
            if (owner != self.Owner)
            {
                owner = self.Owner;
                queues = self.TraitsImplementing<ProductionQueue>().Where(q => types.Contains(q.Info.Type)).ToArray();
                if (queues.Length == 0)
                    queues = owner.PlayerActor.TraitsImplementing<ProductionQueue>().Where(q => types.Contains(q.Info.Type)).ToArray();
            }
            var active = departing.Count == 0 && !IsTraitPaused &&
                queues.Any(q => q.Enabled && q.AllQueued().Any(i => i.Started && !i.Paused)
                    && q.MostLikelyProducer().Actor == self);
            var target = active ? assembly : idle;
            if (target != name)
                DefaultAnimation.ReplaceAnim(target);
        }
    }
}

using OpenRA.Mods.Common.Traits;
using OpenRA.Mods.RA2.Traits;
using OpenRA.Traits;

namespace OpenRA.Mods.EastAsia
{
    public class UpgradableCarrierParentInfo : CarrierParentInfo
    {
        [ActorReference]
        [FieldLoader.Require]
        public readonly string UpgradeActor;

        [ActorReference]
        public readonly string UpgradeFromActor;

        [FieldLoader.Require]
        public readonly string[] UpgradePrerequisites;

        public override object Create(ActorInitializer init) => new UpgradableCarrierParent(init, this);
    }

    public class UpgradableCarrierParent : CarrierParent
    {
        readonly UpgradableCarrierParentInfo info;

        public UpgradableCarrierParent(ActorInitializer init, UpgradableCarrierParentInfo info)
            : base(init, info)
        {
            this.info = info;
        }

        public override void Replenish(Actor self, BaseSpawnerChildEntry entry)
        {
            // Keep the slot and existing aircraft lifecycle under CarrierParent's control.
            var index = System.Array.IndexOf(ChildEntries, entry);
            var baseActor = info.Actors[index];
            var upgradeFromActor = info.UpgradeFromActor ?? info.Actors[0];
            entry.ActorName = baseActor == upgradeFromActor &&
                self.Owner.PlayerActor.Trait<TechTree>().HasPrerequisites(info.UpgradePrerequisites)
                ? info.UpgradeActor
                : baseActor;
            base.Replenish(self, entry);
        }
    }
}

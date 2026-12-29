using OpenRA.Mods.Common.Traits;
using OpenRA.Traits;

namespace OpenRA.Mods.EastAsia.Traits
{
    public class DeployableVoxelMotionInfo : TraitInfo, Requires<GrantConditionOnDeployInfo>
    {
        public readonly int OpenTicks = 30;
        public readonly int CloseTicks = 25;
        public override object Create(ActorInitializer init) { return new DeployableVoxelMotion(init, this); }
    }

    // Uses the native deployment activity: movement waits for the finished-close callback.
    public class DeployableVoxelMotion : INotifyDeployTriggered, ITick, ISync
    {
        readonly DeploymentMotion motion;
        bool opening;
        [Sync] public int Position => motion.Position;
        [Sync] public bool Opening => opening;

        public DeployableVoxelMotion(ActorInitializer init, DeployableVoxelMotionInfo info)
        {
            var state = init.GetValue<DeployStateInit, DeployState>(DeployState.Undeployed);
            motion = new DeploymentMotion(info.OpenTicks, info.CloseTicks,
                state == DeployState.Deployed || state == DeployState.Undeploying);
        }

        void INotifyDeployTriggered.Deploy(Actor self, bool skipMakeAnim)
        {
            opening = true;
            motion.Start(true, skipMakeAnim);
        }

        void INotifyDeployTriggered.Undeploy(Actor self, bool skipMakeAnim)
        {
            opening = false;
            motion.Start(false, skipMakeAnim);
        }

        void ITick.Tick(Actor self)
        {
            if (!motion.Tick())
                return;
            foreach (var listener in self.TraitsImplementing<INotifyDeployComplete>())
            {
                if (opening)
                    listener.FinishedDeploy(self);
                else
                    listener.FinishedUndeploy(self);
            }
        }
    }
}

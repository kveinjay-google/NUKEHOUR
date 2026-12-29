using System;
using System.Linq;
using OpenRA.Mods.Common.Traits;
using OpenRA.Primitives;
using OpenRA.Traits;

namespace OpenRA.Mods.EastAsia.Traits
{
 public class SupplyRecoveryInfo : ConditionalTraitInfo, Requires<GrantConditionOnDeployInfo>, Requires<DeployableVoxelMotionInfo>, Requires<IMoveInfo>
 {
  public readonly WDist Range = new WDist(3072);
  public readonly int Interval = 25;
  public readonly int HpPerStep = 2;
  public readonly bool Audit = false;
  public override object Create(ActorInitializer init) { return new SupplyRecovery(init.Self,this); }
 }
 public class SupplyRecovery : ConditionalTrait<SupplyRecoveryInfo>, ITick, ISync
 {
  static readonly BitSet<TargetableType> Vehicle = new BitSet<TargetableType>("Vehicle");
  readonly SupplyPulse pulse;
  readonly GrantConditionOnDeploy deploy;
  readonly DeployableVoxelMotion motion;
  readonly IMove movement;
  [Sync] public int Elapsed => pulse.Elapsed;
  public SupplyRecovery(Actor self, SupplyRecoveryInfo info) : base(info)
  {
   if(info.Range.Length<1 || info.Range.Length>5120 || info.HpPerStep<1 || info.HpPerStep>100)
    throw new ArgumentOutOfRangeException(nameof(info));
   pulse=new SupplyPulse(info.Interval);
   deploy=self.Trait<GrantConditionOnDeploy>();
   motion=self.Trait<DeployableVoxelMotion>();
   movement=self.Trait<IMove>();
  }
  bool Active(Actor self) => !IsTraitDisabled && !self.IsDead && self.IsInWorld
   && deploy.DeployState==DeployState.Deployed && motion.Position==1024
   && movement.CurrentMovementTypes==MovementType.None;
  bool Eligible(Actor self, Actor target)
  {
   if(target==self || target.IsDead || !target.IsInWorld || !self.Owner.IsAlliedWith(target.Owner)
    || !Vehicle.Overlaps(target.GetEnabledTargetTypes())) return false;
   var health=target.TraitOrDefault<Health>();
   var mobile=target.TraitOrDefault<IMove>();
   return health!=null && health.HP>0 && health.HP<health.MaxHP && mobile!=null
    && mobile.CurrentMovementTypes==MovementType.None
    && (target.CenterPosition-self.CenterPosition).HorizontalLengthSquared<=(long)Info.Range.Length*Info.Range.Length;
  }
  void ITick.Tick(Actor self)
  {
   if(!pulse.Tick(Active(self))) return;
   var repairClaims=self.World.ActorsWithTrait<RecoveryRepair>()
    .Where(p=>!p.Actor.IsDead && p.Actor.IsInWorld).Select(p=>p.Trait.TargetId).ToHashSet();
   var suppliers=self.World.ActorsWithTrait<SupplyRecovery>()
    .Where(p=>p.Trait.Active(p.Actor)).OrderBy(p=>p.Actor.ActorID).ToArray();
   foreach(var target in self.World.ActorsWithTrait<Health>().Select(p=>p.Actor).OrderBy(a=>a.ActorID))
   {
    if(!Eligible(self,target) || repairClaims.Contains(checked((int)target.ActorID))) continue;
    // Lowest eligible actor ID owns this target, independent of pulse timing and enumeration order.
    if(suppliers.First(p=>p.Trait.Eligible(p.Actor,target)).Actor!=self) continue;
    var health=target.Trait<Health>();int before=health.HP;
    health.InflictDamage(target,self,new Damage(-Info.HpPerStep),true);
    if(Info.Audit) Console.WriteLine($"SUPPLY_HEAL tick={self.World.WorldTick} unit={self.ActorID} target={target.ActorID} before={before} after={health.HP}");
   }
  }
 }
}

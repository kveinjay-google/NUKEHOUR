using System;
namespace OpenRA.Mods.EastAsia
{
 public sealed class SupplyPulse
 {
  readonly int interval;
  public int Elapsed { get; private set; }
  public SupplyPulse(int interval)
  {
   if(interval<1 || interval>3600) throw new ArgumentOutOfRangeException(nameof(interval));
   this.interval=interval;
  }
  public bool Tick(bool active)
  {
   if(!active) { Elapsed=0; return false; }
   if(++Elapsed<interval) return false;
   Elapsed=0; return true;
  }
 }
}

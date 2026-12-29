#region Copyright & License Information
/*
 * Copyright (c) The OpenRA Developers and Contributors
 * This file is part of OpenRA, which is free software. It is
 * made available under the terms of the GNU General Public License
 * as published by the Free Software Foundation, either version 3 of
 * the License, or (at your option) any later version.
 */
#endregion

using System;
using OpenRA.Traits;
using OpenRA.Mods.Common.Traits;

namespace OpenRA.Mods.RA2.Traits
{
	[TraitLocation(SystemActors.Player)]
	public sealed class RetailCampaignDamageEventsInfo : TraitInfo<RetailCampaignDamageEvents> { }

	// Player-level damage notifications include the attacking house, unlike HP polling.
	public sealed class RetailCampaignDamageEvents : INotifyDamage, INotifyKilled
	{
		readonly bool trace = bool.TryParse(Environment.GetEnvironmentVariable("OPENRA_RA2_CAMPAIGN_DAMAGE_TRACE"), out var enabled) && enabled;
		readonly bool tracePlants = Environment.GetEnvironmentVariable("OPENRA_RA2_CAMPAIGN_PLANT_DAMAGE_TRACE") == "1";
		readonly bool traceTimeMachine = Environment.GetEnvironmentVariable("OPENRA_RA2_CAMPAIGN_TIME_MACHINE_DAMAGE_TRACE") == "1";
		readonly bool traceHollywood = Environment.GetEnvironmentVariable("OPENRA_RA2_CAMPAIGN_HOLLYWOOD_DAMAGE_TRACE") == "1";
		int traceCount;
		int timeMachineTraceCount;
		int hollywoodHits;
		int hollywoodLosses;

		static bool ShouldTraceActor(bool enabled, bool plants, string actor)
			=> enabled && (actor == "tany" || (plants && actor != null && actor.Length == 8 &&
				actor.StartsWith("capowr0", StringComparison.Ordinal) && actor[7] >= '1' && actor[7] <= '8'));

		void INotifyKilled.Killed(Actor self, AttackInfo e)
		{
			Trace(self, e, "killed");
			var runtime = self.World.WorldActor.TraitOrDefault<RetailCampaignRuntime>();
			runtime?.TraceBrainWashLoss(self, e);
			runtime?.RecordCampaignDeath(self);
		}

		void INotifyDamage.Damaged(Actor self, AttackInfo e)
		{
			if (e.Damage.Value > 0)
			{
				Trace(self, e, "damaged");
				self.World.WorldActor.TraitOrDefault<RetailCampaignRuntime>()?.RecordCampaignDamage(self, e);
			}
		}

		void Trace(Actor self, AttackInfo e, string kind)
		{
			// Separate the objective budget from plant and infantry damage, and
			// reserve entries for destruction even if routine damage fills its budget.
			if (traceHollywood && !self.World.IsReplay && !self.World.LobbyInfo.GlobalSettings.Multiplayer &&
				self.World.LocalPlayer != null && (self.Owner == self.World.LocalPlayer || self.Info.Name == "yagrnd"))
			{
				if (kind == "killed")
				{
					if (hollywoodLosses >= 64) return;
					hollywoodLosses++;
				}
				else
				{
					if (hollywoodHits >= 256) return;
					hollywoodHits++;
				}
			}
			else if (traceTimeMachine && self.Info.Name == "catime01")
			{
				var limit = kind == "killed" ? 128 : 120;
				if (timeMachineTraceCount >= limit)
					return;

				timeMachineTraceCount++;
			}
			else
			{
				if (traceCount >= 128 || !ShouldTraceActor(trace, tracePlants, self.Info.Name))
					return;

				traceCount++;
			}
			Log.Write("debug", $"Campaign damage trace: tick={self.World.WorldTick}; kind={kind}; " +
				$"victim={self.ActorID}/{self.Info.Name}@{self.Location}; owner={self.Owner.InternalName}; damage={e.Damage.Value}; " +
				$"hp={self.TraitOrDefault<IHealth>()?.HP}; attacker={e.Attacker?.ActorID}/{e.Attacker?.Info.Name}; attackerOwner={e.Attacker?.Owner.InternalName}; " +
				$"activity={self.CurrentActivity?.GetType().Name}; types={e.Damage.DamageTypes}.");
		}
	}
}

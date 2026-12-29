using System.Collections.Generic;
using System.Linq;
using OpenRA.Graphics;
using OpenRA.Mods.RA2.Missions;

namespace OpenRA.Mods.RA2.Traits
{
	public sealed partial class RetailCampaignRuntime
	{
		string campaignOverallObjective = "";
		string campaignCurrentTask = "";
		bool campaignCompatibilityWarning;
		readonly Dictionary<Actor, int> pendingCampaignHandoffs = new();
		int lastGuidanceTick = -1;
		int guidanceLockStart;
		bool guidanceWasLocked;
		int guidanceTraceCount;
		readonly bool guidanceDiagnostic = System.Environment.GetEnvironmentVariable("OPENRA_RA2_CAMPAIGN_GUIDANCE_DIAGNOSTIC") == "1";
		readonly RetailCampaignGuidanceProgress guidanceProgress = new();
		readonly RetailCampaignHandoffPolicy handoffPolicy = new();
		int2? lastHandoffCamera;

		void TraceCampaignGuidance(string detail)
		{
			if ((guidanceDiagnostic || (legalPlaythroughRequested && info.Mission == "allied-01")) && guidanceTraceCount++ < 256)
				Log.Write("debug", $"Campaign guidance trace: mission={info.Mission}; tick={ticks}; {detail}");
		}

		public bool HasCampaignGuidance => !info.MapScenario && player != null && world.RenderPlayer == player;
		public string CampaignOverallObjective => campaignOverallObjective;
		public string CampaignCurrentTask
		{
			get
			{
				var currentTask = campaignCurrentTask;
				if (guidanceProgress.ShowsHollywoodGrinderProgress(info.Mission))
				{
					// Retail all02umd sets local flags 2–5 when the four Grinders are destroyed.
					var destroyed = 0;
					for (var flag = 2; flag <= 5; flag++)
						if (locals.Contains(flag))
							destroyed++;
					currentTask = FluentProvider.GetMessage("campaign-guidance-hollywood-grinders", "destroyed", destroyed);
				}

				var task = inputLocked ? FluentProvider.GetMessage("campaign-guidance-scripted-progress",
					"seconds", System.Math.Max(0, ticks - guidanceLockStart) / RuntimeTicksPerSecond,
					"task", currentTask) : currentTask;
				return campaignCompatibilityWarning
					? FluentProvider.GetMessage("campaign-guidance-incomplete", "task", task) : task;
			}
		}

		void QueueCampaignHandoff(IEnumerable<Actor> actors)
		{
			if (info.MapScenario) return;
			foreach (var actor in actors)
				if (actor.Owner == player && pendingCampaignHandoffs.Count < 512)
					pendingCampaignHandoffs.TryAdd(actor, ticks);
		}

		// Presentation only: no selection, orders, activities or simulation state are changed.
		void UpdateCampaignHandoff(WorldRenderer renderer)
		{
			if (!HasCampaignGuidance || resolved || lastGuidanceTick == ticks) return;
			lastGuidanceTick = ticks;
			var cameraMoved = lastHandoffCamera.HasValue && lastHandoffCamera.Value != renderer.Viewport.CenterLocation;
			lastHandoffCamera = renderer.Viewport.CenterLocation;
			if (cameraMoved) handoffPolicy.NoteCameraActivity(ticks);
			if (inputLocked)
			{
				if (!guidanceWasLocked) guidanceLockStart = ticks;
				guidanceWasLocked = true;
				return;
			}

			if (guidanceWasLocked)
			{
				guidanceWasLocked = false;
				var cue = info.Mission == "yr-allied-02" &&
					world.Actors.Any(a => IsLive(a) && a.Owner == player && a.Info.Name == "amcv")
					? "campaign-guidance-hollywood-deploy"
					: "campaign-guidance-control-ready";
				TextNotificationsManager.AddMissionLine(FluentProvider.GetMessage("retail-mission-prefix"),
					FluentProvider.GetMessage(cue));
				TraceCampaignGuidance($"control-ready={cue}");

				// The authored Brain Wash ping expires before the opening unlock.
				// Repeat the existing objective marker once the player can act on it.
				if (info.Mission == "yr-soviet-03" && firedTriggers.Contains("09AF146C") &&
					!firedTriggers.Contains("09A29C5C"))
				{
					const int beaconWaypoint = 12; // Retail waypoint M, used by the opening reveal.
					CreateRadarEvent(5, beaconWaypoint);
					TraceCampaignGuidance($"control-ready-objective=psychic-beacon; waypoint={beaconWaypoint}");
				}
			}

			if (ticks % RuntimeTicksPerSecond != 0) return;
			var ready = new List<Actor>();
			foreach (var entry in pendingCampaignHandoffs.ToArray())
			{
				var actor = entry.Key;
				if (actor.Disposed || actor.IsDead || actor.Owner != player || ticks - entry.Value > 15000)
				{
					pendingCampaignHandoffs.Remove(actor);
					continue;
				}

				if (!IsPlayerControllableActor(actor) || teamScripts.Any(script => script.Actors.Contains(actor))) continue;
				ready.Add(actor);
			}

			var action = handoffPolicy.Observe(ticks, ready.Count > 0, cameraMoved, world.Selection.Actors.Any());
			if (action == 0) return;
			foreach (var actor in ready) pendingCampaignHandoffs.Remove(actor);
			TextNotificationsManager.AddMissionLine(FluentProvider.GetMessage("retail-mission-prefix"),
				FluentProvider.GetMessage(action == 2 ? "campaign-guidance-handoff" : "campaign-guidance-handoff-notice", "count", ready.Count));
			if (action == 2)
			{
				Sync.RunUnsynced(world, () => renderer.Viewport.Center(ready[0].CenterPosition));
				lastHandoffCamera = renderer.Viewport.CenterLocation;
			}
		}
	}
}

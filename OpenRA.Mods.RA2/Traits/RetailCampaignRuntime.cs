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
using System.Buffers;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using OpenRA.Effects;
using OpenRA.Graphics;
using OpenRA.Mods.Cnc.Traits;
using OpenRA.Mods.Cnc.Traits.Render;
using OpenRA.Mods.Common;
using OpenRA.Mods.Common.Effects;
using OpenRA.Mods.Common.Activities;
using OpenRA.Mods.Common.Projectiles;
using OpenRA.Mods.Common.FileFormats;
using OpenRA.Mods.Common.Traits;
using OpenRA.Mods.Common.Traits.Render;
using OpenRA.Mods.Common.Widgets;
using OpenRA.Mods.Common.Widgets.Logic;
using OpenRA.Mods.RA2.Missions;
using OpenRA.Mods.RA2.Content;
using OpenRA.Mods.RA2.Widgets.Logic;
using OpenRA.Orders;
using OpenRA.Primitives;
using OpenRA.Traits;
using OpenRA.Widgets;

namespace OpenRA.Mods.RA2.Traits
{
	[TraitLocation(SystemActors.World)]
	[Desc("Runs the open-source compatibility layer for converted user-owned RA2 campaign maps.")]
	public sealed class RetailCampaignRuntimeInfo : TraitInfo
	{
		[Desc("Source house controlled by the human player.")]
		public readonly string Player = "Player House";

		[Desc("Stable NUKE HOUR campaign mission identifier.")]
		public readonly string Mission = "";
		public readonly bool MapScenario;
		public readonly bool RetailExpansion;
		public readonly string SourceBase64 = "";

		public override object Create(ActorInitializer init) => new RetailCampaignRuntime(this);
	}

	public sealed partial class RetailCampaignRuntime : IWorldLoaded, ITick, ITickRender, INotifyOwnerChanged, INotifyAnyInfiltrated, INotifyOtherProduction, INotifyCrateCollected, INotifyInfiltrationCashStolen, INotifyActorDepartedMap, IRenderPostProcessPass, IRenderAnnotations, IRenderOverlay, INotifyActorDisposing, IProductionTechLevel, ICratePlacementOverlay, IGameSaveSnapshotPresentation
	{
		readonly Dictionary<CPos, List<(string Cue, ISound Sound)>> scriptedWaypointSounds = new();
		const int MaxScriptedWaypointAudioLoops = 256;
		readonly Dictionary<CPos, List<Ra2WaypointAudioPlayback>> scriptedWaypointAudioLoops = new();
		internal IReadOnlyDictionary<CPos, (byte Kind, byte Stage)> VeinOverlays { get; private set; }
		Dictionary<CPos, (byte Kind, byte Stage)> mutableVeinOverlays;
		internal bool VeinGrowthEnabled { get; private set; } = true;
		MapScenarioLighting importedCampaignLighting;
		ChronoshiftPostProcessEffect scriptedChronoScreen;

		readonly bool commandTrace = Environment.GetEnvironmentVariable("OPENRA_RA2_CAMPAIGN_DAMAGE_TRACE") == "true";
		int commandTraceCount;
		int quarryTraceCount;
		Actor enteringTanya;
		CPos tanyaEntryCell;
		int tanyaEntryDeadline;
		bool tanyaEntryActive;
		const int RuntimeTicksPerSecond = 25;
		const int MaxImmediateScriptSteps = 32;
		const int RetailCrateSlotCapacity = 256;
		int campaignCrateSlotsUsed;

		sealed class TriggerState
		{
			public readonly Ra2MissionTrigger Trigger;
			public readonly List<Actor> Actors = new();
			public readonly HashSet<CPos> Cells = new();
			public readonly Dictionary<uint, int> PreviousHealth = new();
			public readonly Dictionary<(string Owner, string ActorType), long> ConsumedProduction = new();
			public Dictionary<Ra2MissionOperation, int> RandomDelays;
			public bool Enabled;
			public bool Repeat;
			public bool AllAttachments;
			public bool Destroyed;
			public int EnabledAt;

			public TriggerState(Ra2MissionTrigger trigger)
			{
				Trigger = trigger;
				Enabled = !trigger.Disabled;
			}
		}

		readonly Dictionary<TriggerState, Player> victoryBlockers = new();
		readonly HashSet<Player> pendingRetailVictories = new();
		bool pendingCampaignVictory;

		sealed class TeamScriptState
		{
			public readonly string TeamId;
			public readonly List<Actor> Actors;
			public Ra2MissionScript Script;
			public readonly HashSet<Actor> DepartureMembers;
			public int Step;
			public int ResumeAt;
			public bool Succeeded;
			public bool WaitForIdle;
			public bool WaitForMembersInWorld;
			public bool WaitForTransportLoad;
			public bool WaitForFullTransports;
			public bool WaitForBioReactor;
			public Actor WaypointAttackTarget;
			public Player WaypointAttackOwner;
			public HashSet<Player> ScoutVisitedHouses;
			public CPos? IronCurtainRallyCell;
			public Actor IronCurtainRallyMember;

			public TeamScriptState(string teamId, List<Actor> actors, Ra2MissionScript script, HashSet<Actor> departureMembers)
			{
				TeamId = teamId;
				Actors = actors;
				Script = script;
				DepartureMembers = departureMembers;
			}
			public void InvalidateIronCurtainRally()
			{
				IronCurtainRallyCell = null;
				IronCurtainRallyMember = null;
			}

			// The parser exposes a read-only list. Index it to avoid boxing an
			// enumerator on every tick, including while a team is waiting.
			public bool AnyStep(Func<Ra2MissionScriptStep, bool> predicate)
			{
				var steps = Script.Steps;
				for (var i = 0; i < steps.Count; i++)
					if (predicate(steps[i]))
						return true;

				return false;
			}
		}

		sealed class LockedOrderGenerator : IOrderGenerator
		{
			public IEnumerable<Order> Order(World world, CPos cell, int2 worldPixel, MouseInput mi)
				=> Enumerable.Empty<Order>();

			public void Tick(World world) { }
			public IEnumerable<IRenderable> Render(WorldRenderer wr, World world) => SpriteRenderable.None;
			public IEnumerable<IRenderable> RenderAboveShroud(WorldRenderer wr, World world) => SpriteRenderable.None;
			public IEnumerable<IRenderable> RenderAnnotations(WorldRenderer wr, World world) => SpriteRenderable.None;
			public string GetCursor(World world, CPos cell, int2 worldPixel, MouseInput mi) => null;
			public void Deactivate() { }
			public bool HandleKeyPress(KeyInput e) => true;
			public void SelectionChanged(World world, IEnumerable<Actor> selected) { }
		}

		readonly RetailCampaignRuntimeInfo info;
		// Human control is not retail script-house identity. Weak keys do not retain dead actors;
		// generation invalidates the alias after capture or an explicit ownership change.
		readonly ConditionalWeakTable<Actor, Tuple<Player, int>> controlHouseOrigins = new();

		Player ScriptHouse(Actor actor)
			=> actor.Owner == player && controlHouseOrigins.TryGetValue(actor, out var origin) &&
				origin.Item2 == actor.Generation ? origin.Item1 : actor.Owner;

		void RememberControlHouse(Actor actor, Player house, int generation)
		{
			if (house == null || house == player) return;
			controlHouseOrigins.Remove(actor);
			controlHouseOrigins.Add(actor, Tuple.Create(house, generation));
		}

		readonly Dictionary<string, TriggerState> triggers = new(StringComparer.OrdinalIgnoreCase);
		readonly Dictionary<string, List<Actor>> teams = new(StringComparer.OrdinalIgnoreCase);
		readonly List<TeamScriptState> teamScripts = new();
		readonly HashSet<string> watchedDepartureTeams = new(StringComparer.OrdinalIgnoreCase);
		readonly List<(string TeamId, HashSet<Actor> Members)> departureTeams = new();
		readonly HashSet<string> departedTeams = new(StringComparer.OrdinalIgnoreCase);
		readonly Dictionary<Player, List<TriggerState>> zoneEntryTriggers = new();
		readonly Dictionary<Actor, CPos> previousZoneCells = new();
		readonly HashSet<(TriggerState Trigger, Player Owner)> enteredZones = new();
		readonly HashSet<int> reportedActionOpcodes = new();
		readonly HashSet<int> reportedScriptOpcodes = new();
		readonly HashSet<string> reportedImmediateScriptLoops = new(StringComparer.OrdinalIgnoreCase);
		readonly HashSet<ModularBot> openingPausedBots = new();
		readonly HashSet<uint> auditOpeningAttackers = new();
		readonly HashSet<(uint Actor, string AttackerHouse)> campaignAttacks = new();
		bool scriptedFullMapReveal;
		readonly HashSet<int> globals = new();
		readonly HashSet<int> locals = new();
		readonly LegacyMapTriggerExecutionGuard triggerExecutionGuard = new();
		readonly Dictionary<(string Owner, bool Building), int> destroyedActorCounts = new();
		readonly HashSet<uint> countedDeaths = new();
		readonly HashSet<string> firedTriggers = new(StringComparer.OrdinalIgnoreCase);
		readonly HashSet<string> displayedMissionTextKeys = new(StringComparer.OrdinalIgnoreCase);
		readonly HashSet<string> playerControlledHouses = new(StringComparer.OrdinalIgnoreCase);
		readonly Dictionary<(string Owner, bool Building), int> initialActorCounts = new();
		readonly Dictionary<(string Owner, string ActorType), long> producedActors = new();
		readonly HashSet<uint> observedCampaignBuildings = new();
		readonly HashSet<uint> damagedCampaignActors = new();
		readonly Dictionary<uint, int> combatDamageHealth = new();
		readonly HashSet<uint> crateCollectors = new();
		readonly HashSet<(uint Target, Player House, string Type)> disguisedInfiltrations = new();
		readonly HashSet<Player> stolenFundsFrom = new();
		readonly HashSet<Player> housesWithEvacuatedCivilians = new();
		readonly Ra2MissionObjectEventTracker objectEvents = new();

		World world;
		WorldRenderer worldRenderer;
		Player player;
		MissionObjectives objectives;
		Ra2MissionSource source;
		IniFile missionIni;
		int2 retailMapSize;
		IniFile retailRulesIni;
		string[] baseGameSharedTypeRegistry;
		readonly Dictionary<string, string[]> retailTypeRegistries = new(StringComparer.Ordinal);
		IniFile retailArtIni;
		IniFile retailEvaIni;
		IniFile retailSoundIni;
		Ra2CsfTable missionText;
		int objective = -1;
		int ticks;
		readonly Dictionary<Player, long> radarBlackoutUntil = new();

		public bool IsRadarBlackedOut(Player owner)
			=> owner != null && radarBlackoutUntil.TryGetValue(owner, out var until) && world.WorldTick < until;
		int globalTimerTicks = -1;
		string campaignTimerLabel = "";
		LabelWidget campaignTimerWidget;
		string CampaignTimerText
		{
			get
			{
				if (resolved || globalTimerTicks < 0) return "";
				var seconds = (globalTimerTicks + (long)RuntimeTicksPerSecond - 1) / RuntimeTicksPerSecond;
				return $"{campaignTimerLabel}  {seconds / 60:00}:{seconds % 60:00}".TrimStart();
			}
		}
		// Retail missions may set a timer without a separate Timer Start action.
		bool globalTimerRunning = true;
		bool resolved;
		bool scriptedOutcomeActions;
		bool inputLocked;
		bool openingAudit;
		bool openingAuditUnlockObserved;
		bool openingAuditPassed;
		bool accessAudit;
		bool accessAuditPassed;
		bool playerTeamAudit;
		bool playerTeamAuditStarted;
		bool playerTeamAuditPassed;
		int playerTeamAuditStartedAt = -1;
		int playerTeamAuditCount;
		int expectedStartingCash;
		bool objectiveAudit;
		bool objectiveAuditTargetsDestroyed;
		int objectiveAuditStartedAt = -1;
		string completionAuditWinningTrigger;
		string objectiveAuditWinningTrigger;
		Player objectiveAuditTargetOwner;

		public RetailCampaignRuntime(RetailCampaignRuntimeInfo info)
		{
			this.info = info;
		}

		void IWorldLoaded.WorldLoaded(World w, WorldRenderer wr)
		{
			world = w;
			worldRenderer = wr;
			player = info.MapScenario ? w.Players.FirstOrDefault(p => p.InternalName == info.Player) : w.LocalPlayer ??
				w.Players.FirstOrDefault(p => p.InternalName.Equals(info.Player, StringComparison.OrdinalIgnoreCase));
			if (player == null)
				throw new InvalidOperationException($"Campaign mission {info.Mission} has no playable house {info.Player}.");

			objectives = player.PlayerActor.Trait<MissionObjectives>();
			if (!info.MapScenario)
				objective = objectives.Add(player,
					FluentProvider.GetMessage($"mission-{info.Mission}-objectives"), "Primary");
			LoadMissionControlData();
			InitializeVeinRendering(wr);
		}

		GameSaveSnapshotPresentationStage IGameSaveSnapshotPresentation.SnapshotPresentationStage => GameSaveSnapshotPresentationStage.RenderLayers;
		void IGameSaveSnapshotPresentation.RestoreSnapshotPresentation(World world, WorldRenderer renderer)
		{
			this.world = world;
			worldRenderer = renderer;
			campaignTimerWidget = null;
			RestoreVeinRendering(renderer);
			((IGameSaveSnapshotPresentation)scriptedChronoScreen)?.RestoreSnapshotPresentation(world, renderer);
		}

		void LoadMissionControlData()
		{
			var alliedFirstMission = info.Mission.Equals("allied-01", StringComparison.OrdinalIgnoreCase);
			objectiveAudit = alliedFirstMission &&
				bool.TryParse(Environment.GetEnvironmentVariable("OPENRA_RA2_CAMPAIGN_OBJECTIVE_AUDIT"),
					out var requestedObjectiveAudit) && requestedObjectiveAudit;
			openingAudit = alliedFirstMission &&
				((bool.TryParse(Environment.GetEnvironmentVariable("OPENRA_RA2_CAMPAIGN_OPENING_AUDIT"),
					out var requestedOpeningAudit) && requestedOpeningAudit) || objectiveAudit);

			if (info.MapScenario && info.SourceBase64.Length > (LegacyMapScenarioCompatibility.MaximumSourceBytes + 2) / 3 * 4)
				throw new InvalidDataException("Map scenario metadata exceeds its bounded source size.");
			using var missionStream = info.MapScenario ?
				new MemoryStream(Convert.FromBase64String(info.SourceBase64), writable: false) : world.Map.Package.GetStream("mission.ini");
			if (missionStream == null)
			{
				Log.Write("debug", $"Campaign mission {info.Mission} has no private mission.ini; using fallback objectives.");
				return;
			}

			missionIni = new IniFile(missionStream);
			if (!info.MapScenario && LegacyMapAiSource.HasSwitches(missionIni))
				missionIni = LegacyMapAiSource.IncludeReferencedTeams(missionIni, Game.ModData.DefaultFileSystem, info.RetailExpansion);
			var basic = missionIni.GetSection("Basic", true);
			using (var veins = world.Map.Package.GetStream(LegacyMapOverlayCompatibility.VeinOverlayMetadata))
				VeinOverlays = mutableVeinOverlays = LegacyMapOverlayCompatibility.ReadVeinOverlays(veins, cell => world.Map.Contains(cell));
			VeinGrowthEnabled = IsIniTrue(basic.GetValue("VeinGrowthEnabled", "yes").Trim());
			TrainCargoEnabled = IsIniTrue(basic.GetValue("TrainCrate", "no"));
			TruckCargoEnabled = IsIniTrue(basic.GetValue("TruckCrate", "no"));
			var mapSize = missionIni.GetSection("Map", true).GetValue("Size", "0,0,0,0")
				.Split(',').Select(ParseInt).ToArray();
			if (mapSize.Length >= 4)
				retailMapSize = new int2(mapSize[2], mapSize[3]);
			source = info.MapScenario ? LegacyMapScenarioCompatibility.Validate(missionIni) : Ra2MissionSource.Parse(missionIni);
			foreach (var operation in source.Events.Values.SelectMany(events => events.Operations))
				if (operation.Opcode == 23)
					watchedDepartureTeams.Add(Parameter(operation, 1));
			if (!info.MapScenario)
			{
				LoadPlayerControlDomain();
				ApplyRetailPlayerControlDomain();
				ApplyRetailStartingCash();
			}
			accessAudit = bool.TryParse(Environment.GetEnvironmentVariable("OPENRA_RA2_CAMPAIGN_ACCESS_AUDIT"),
				out var requestedAccessAudit) && requestedAccessAudit;
			playerTeamAudit = bool.TryParse(Environment.GetEnvironmentVariable("OPENRA_RA2_CAMPAIGN_TEAM_AUDIT"),
				out var requestedPlayerTeamAudit) && requestedPlayerTeamAudit;
			var expansion = info.RetailExpansion && !(Game.ModData.RuntimeMapOverlay is LegacyModRuntimeOverlay overlay && overlay.IsRepublicMode);
			if (Game.ModData.DefaultFileSystem.TryOpen(expansion ? "rulesmd.ini" : "rules.ini", out var rulesStream) ||
				Game.ModData.DefaultFileSystem.TryOpen(expansion ? "rules.ini" : "rulesmd.ini", out rulesStream))
				using (rulesStream)
					retailRulesIni = new IniFile(rulesStream);
			InitializeRetailProductionTechLevels();
			InitializeVeinGrowth();
			if (Game.ModData.DefaultFileSystem.TryOpen(expansion ? "artmd.ini" : "art.ini", out var artStream) ||
				Game.ModData.DefaultFileSystem.TryOpen(expansion ? "art.ini" : "artmd.ini", out artStream))
				using (artStream)
					retailArtIni = new IniFile(artStream);
			if (Game.ModData.DefaultFileSystem.TryOpen(expansion ? "evamd.ini" : "eva.ini", out var evaStream) ||
				Game.ModData.DefaultFileSystem.TryOpen(expansion ? "eva.ini" : "evamd.ini", out evaStream))
				using (evaStream)
					retailEvaIni = new IniFile(evaStream);
			if (Game.ModData.DefaultFileSystem.TryOpen(expansion ? "soundmd.ini" : "sound.ini", out var soundStream) ||
				Game.ModData.DefaultFileSystem.TryOpen(expansion ? "sound.ini" : "soundmd.ini", out soundStream))
				using (soundStream)
					retailSoundIni = new IniFile(soundStream);

			if (Game.ModData.DefaultFileSystem.TryOpen(expansion ? "ra2md.csf" : "ra2.csf", out var csfStream) ||
				Game.ModData.DefaultFileSystem.TryOpen(expansion ? "ra2.csf" : "ra2md.csf", out csfStream))
				using (csfStream)
					try
					{
						missionText = Ra2CsfTable.Parse(csfStream);
					}
					catch (Exception ex) when (ex is InvalidDataException || ex is EndOfStreamException)
					{
						Log.Write("debug", $"Campaign mission text could not be read: {ex.Message}");
					}

			if (info.MapScenario) LoadMapAi();

			foreach (var trigger in source.Triggers.Values)
				triggers.Add(trigger.Key, new TriggerState(trigger));
			var difficulty = world.LobbyInfo.GlobalSettings.OptionOrDefault("difficulty", "normal");
			foreach (var state in triggers.Values)
				if (state.Trigger.IsEnabledForDifficulty(difficulty) &&
					source.Actions.TryGetValue(state.Trigger.Key, out var actions) &&
					actions.Operations.Any(action => action.Opcode == 15) &&
					ResolvePlayer(state.Trigger.House) is { } owner)
					victoryBlockers.Add(state, owner);

			scriptedOutcomeActions = source.Actions.Values.Any(actions =>
				actions.Operations.Any(action => action.Opcode is 1 or 2)) ||
				source.ScriptTypes.Values.Any(script => script.Steps.Any(step => step.Opcode is 7 or 23));

			foreach (var tag in source.Tags.Values)
				if (triggers.TryGetValue(tag.Trigger, out var state))
					foreach (var attached in AttachedTriggerChain(state))
					{
						attached.Repeat |= tag.Repeating == 2;
						attached.AllAttachments |= tag.Repeating == 1;
					}

			var spawned = world.WorldActor.Trait<SpawnMapActors>().Actors;
			RememberStartingTechnos(spawned, info.MapScenario ? ApplyScenarioActorOwners(spawned) : null);
			AttachObjectTags(spawned, "Structures", 6);
			AttachObjectTags(spawned, "Units", 7);
			AttachObjectTags(spawned, "Infantry", 8);
			AttachObjectTags(spawned, "Aircraft", 7);
			AttachCellTags();
			InitializeZoneEntryTriggers();
			InitializeWakeupActors(spawned);
			InitializeSpotlights(spawned);

			foreach (var actor in world.Actors.Where(IsBattlefieldActor))
			{
				var key = (actor.Owner.InternalName, IsBuilding(actor));
				initialActorCounts[key] = initialActorCounts.GetValueOrDefault(key) + 1;
			}

			foreach (var state in triggers.Values)
				foreach (var actor in state.Actors)
					if (actor.TraitOrDefault<IHealth>() is { } health)
						state.PreviousHealth[actor.ActorID] = health.HP;

			if (!info.MapScenario)
			{
				var eligibleWinners = world.Players
					.Where(candidate => candidate == player ||
						player.RelationshipWith(candidate) == PlayerRelationship.Ally)
					.Select(candidate => candidate.InternalName)
					.ToArray();
				var completion = Ra2CampaignCompletionAnalyzer.Analyze(source, missionIni, eligibleWinners,
					Ra2MissionEventSemantics.SupportedOpcodes, info.RetailExpansion);
				if (!completion.CanComplete || completion.UnresolvedWinningTriggers.Count > 0 ||
					completion.UnreachableWinningTriggers.Count > 0)
					throw new InvalidDataException($"Campaign mission {info.Mission} has no valid completion path.");

				var winningRoute = completion.Routes.First(route =>
					route.ResolvedWinner != null && eligibleWinners.Contains(route.ResolvedWinner,
						StringComparer.OrdinalIgnoreCase) && route.UnsupportedEventOpcodes.Count == 0);
				if (bool.TryParse(Environment.GetEnvironmentVariable("OPENRA_RA2_CAMPAIGN_COMPLETION_AUDIT"),
					out var completionAudit) && completionAudit)
					completionAuditWinningTrigger = winningRoute.WinningTrigger;

				if (objectiveAudit)
				{
					objectiveAuditWinningTrigger = winningRoute.WinningTrigger;
					objectiveAuditTargetOwner = ResolveObjectiveAuditTargetOwner(winningRoute);
					if (objectiveAuditTargetOwner == null)
						throw new InvalidDataException(
							$"Campaign objective audit cannot resolve the structure target for {info.Mission}.");
				}
			}

			foreach (var building in world.Actors.Where(IsBuilding)) observedCampaignBuildings.Add(building.ActorID);
			world.ActorAdded += RecordCampaignBuildingAddition;

			Log.Write("debug", $"Campaign runtime {info.Mission}: triggers={triggers.Count}, " +
				$"teams={source.TeamTypes.Count}, taggedActors={triggers.Values.Sum(t => t.Actors.Count)}, " +
				$"taggedCells={triggers.Values.Sum(t => t.Cells.Count)}");
		}

		void LoadPlayerControlDomain()
		{
			playerControlledHouses.Clear();
			playerControlledHouses.Add(player.InternalName);
			playerControlledHouses.Add(info.Player);
			foreach (var entry in missionIni.GetSection("Houses", true))
			{
				var house = entry.Value.Trim();
				var enabled = missionIni.GetSection(house, true).GetValue("PlayerControl", "no");
				if (IsIniTrue(enabled))
					playerControlledHouses.Add(house);
			}
		}

		void ApplyRetailPlayerControlDomain()
		{
			var transferred = 0;
			foreach (var actor in world.Actors.Where(actor => IsLive(actor) && actor.Owner != player &&
				playerControlledHouses.Contains(actor.Owner.InternalName)).ToArray())
			{
				RememberControlHouse(actor, actor.Owner, actor.Generation + 1);
				actor.ChangeOwner(player);
				transferred++;
			}

			if (transferred > 0)
				Log.Write("debug", $"Campaign runtime {info.Mission}: transferred {transferred} actors from " +
					"secondary PlayerControl houses to the human player.");
		}

		void ApplyRetailStartingCash()
		{
			var playerCredits = new List<int>();
			foreach (var entry in missionIni.GetSection("Houses", true))
			{
				var house = entry.Value.Trim();
				var credits = Math.Max(0, ParseInt(
					missionIni.GetSection(house, true).GetValue("Credits", "0")));
				var owner = world.Players.FirstOrDefault(candidate =>
					candidate.InternalName.Equals(house, StringComparison.OrdinalIgnoreCase));
				if (owner != null && !playerControlledHouses.Contains(house))
					SetStartingCash(owner, credits * 100);

				if (playerControlledHouses.Contains(house))
					playerCredits.Add(credits);
			}

			expectedStartingCash = Ra2MissionRuntimeSemantics.StartingCash(playerCredits);
			SetStartingCash(player, expectedStartingCash);
		}

		static void SetStartingCash(Player owner, int cash)
		{
			var resources = owner?.PlayerActor.TraitOrDefault<PlayerResources>();
			if (resources == null)
				return;

			resources.Cash = Math.Max(0, cash);
			resources.Resources = 0;
		}

		internal static bool IsIniTrue(string value)
			=> value.Equals("yes", StringComparison.OrdinalIgnoreCase) ||
				value.Equals("true", StringComparison.OrdinalIgnoreCase) || value == "1";

		IEnumerable<TriggerState> AttachedTriggerChain(TriggerState first)
		{
			var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
			var state = first;
			while (state != null && visited.Add(state.Trigger.Key))
			{
				yield return state;
				triggers.TryGetValue(state.Trigger.LinkedTrigger ?? "", out state);
			}
		}

		void AttachObjectTags(IReadOnlyDictionary<string, Actor> spawned, string sectionName, int tagIndex)
		{
			foreach (var entry in missionIni.GetSection(sectionName, true))
			{
				var fields = entry.Value.Split(',');
				if (fields.Length <= tagIndex || !source.Tags.TryGetValue(fields[tagIndex].Trim(), out var tag) ||
					!triggers.TryGetValue(tag.Trigger, out var state))
					continue;

				if (spawned.TryGetValue($"{sectionName}@{entry.Key}", out var actor))
					foreach (var attached in AttachedTriggerChain(state))
						if (!attached.Actors.Contains(actor)) attached.Actors.Add(actor);
			}
		}

		void AttachCellTags()
		{
			if (retailMapSize.X <= 0 || retailMapSize.Y <= 0)
				return;
			foreach (var entry in missionIni.GetSection("CellTags", true))
			{
				if (!int.TryParse(entry.Key, out var encoded) || !source.Tags.TryGetValue(entry.Value.Trim(), out var tag) ||
					!triggers.TryGetValue(tag.Trigger, out var state))
					continue;

				var raw = Ra2MissionMapCoordinates.DecodePacked(encoded);
				var mapPosition = Ra2MissionMapCoordinates.ToMapPosition(raw.X, raw.Y, retailMapSize);
				if (world.Map.Tiles.Contains(mapPosition))
					foreach (var attached in AttachedTriggerChain(state))
						attached.Cells.Add(mapPosition.ToCPos(world.Map));
			}
		}

		void ITick.Tick(Actor self)
		{
			((ITick)scriptedChronoScreen)?.Tick(self);
			importedCampaignLighting?.Advance();
			if (resolved || world == null)
				return;

			ticks++;
			if (!info.MapScenario && !inputLocked && (ticks == 125 || ticks % 1500 == 0))
			{
				if (Platform.IsIOS)
					CampaignMenuAutosave.Request(world);
				else
					Game.RunAfterTick(AutosaveCampaign);
			}
			TickRetailWaypointAudio();
			TickVeinGrowth();
			if (ticks == 1 && !info.MapScenario)
				ShowInitialMissionObjective();
			if (guidanceDiagnostic && ticks % 250 == 0)
				TraceCampaignGuidance($"inputLocked={inputLocked}; controllable={world.Actors.Count(a => a.Owner == player && IsPlayerControllableActor(a))}; task={CampaignCurrentTask}");
			if (ticks == 1 && Ra2MissionRuntimeSemantics.KeepPlayerInputAvailableDuringOpening(info.Mission))
				EnsureAlliedFirstMissionPlayerAccess();
			if (ticks == 1 && playerTeamAudit)
				StartPlayerTeamAudit();

			if (ticks == 1 && completionAuditWinningTrigger != null)
			{
				if (!triggers.TryGetValue(completionAuditWinningTrigger, out var winningTrigger))
					throw new InvalidDataException($"Campaign completion audit cannot find trigger {completionAuditWinningTrigger}.");

				FireTrigger(winningTrigger);
				if (!resolved || objectives.Objectives[objective].State != ObjectiveState.Completed)
					throw new InvalidDataException($"Campaign completion audit did not complete mission {info.Mission}.");

				Log.Write("debug", $"Campaign completion audit passed: {info.Mission}; " +
					$"trigger={completionAuditWinningTrigger}; player={player.InternalName}.");
				return;
			}

			if (globalTimerRunning && globalTimerTicks > 0)
				globalTimerTicks--;

			mapScenarioCreatedThisTick = 0;
			TickTeamScripts();
			if (resolved)
				return;
			TickMapAi();
			ObserveZoneEntries();
			TickSpotlights();
			if (playerTeamAuditStarted && !playerTeamAuditPassed && ticks > playerTeamAuditStartedAt)
				ValidatePlayerTeamAudit();

			if (ticks % 5 == 0 && source != null)
				EvaluateTriggers();
			TickCampaignWeather();
			TickTanyaEntry();
			TickLegalPlaythrough();
			TickExpansionCaptureProbe();
			TickProductionAudit();
			TickSovietFlowAudit();

			if (openingAuditUnlockObserved && !openingAuditPassed && !tanyaEntryActive)
				ValidateAlliedFirstMissionOpening();

			if (accessAudit && !accessAuditPassed)
				ValidateCampaignAccess();

			if (objectiveAudit && openingAuditPassed && !objectiveAuditTargetsDestroyed)
				DestroyAlliedFirstMissionObjectiveTargets();
			else if (objectiveAuditTargetsDestroyed &&
				ticks - objectiveAuditStartedAt > SecondsToTicks(30))
				throw new InvalidDataException(
					$"Campaign objective audit timed out before the retail victory chain completed {info.Mission}.");

			if (ticks % 25 == 0 && !scriptedOutcomeActions && !info.MapScenario)
				EvaluateFallbackObjectives();
		}

		void ValidateCampaignAccess()
		{
			if (ticks % 250 == 0)
				Log.Write("debug", $"Campaign access audit waiting: {info.Mission}; tick={ticks}; inputLocked={inputLocked}; " +
					$"actors={world.Actors.Count(a => a.Owner == player && IsPlayerControllableActor(a))}; " +
					$"scripts={string.Join(",", teamScripts.Where(s => s.Actors.Any(a => a.Owner == player)).Select(s => $"{s.TeamId}:step{s.Step}:resume{s.ResumeAt}"))}.");
			if (ticks % 250 == 0)
				foreach (var script in teamScripts.Where(s => s.Actors.Any(a => a.Owner == player)))
					Log.Write("debug", $"Campaign team audit detail: {script.TeamId}; " + string.Join(";", script.Actors.Where(IsLive).Select(a =>
						$"{a.ActorID}:{a.Info.Name}@{a.Location}:{a.CurrentActivity?.GetType().Name ?? "idle"}")));
			// Opening lock actions first run in EvaluateTriggers at tick 5.
			// Checking on tick 1 falsely accepts missions before their opening starts.
			if (ticks < 5 || inputLocked)
				return;

			var controlled = world.Actors.Where(actor => actor.Owner == player && IsPlayerControllableActor(actor))
				.ToArray();
			if (controlled.Length == 0)
				return;

			var cash = player.PlayerActor.TraitOrDefault<PlayerResources>()?.GetCashAndResources() ?? 0;
			if (cash < expectedStartingCash)
				throw new InvalidDataException($"Campaign access audit found {cash} credits for {info.Mission}; " +
					$"expected at least {expectedStartingCash}.");

			accessAuditPassed = true;
			Log.Write("debug", $"Campaign access audit passed: {info.Mission}; tick={ticks}; " +
				$"actors={controlled.Length} ({string.Join(",", controlled.Select(actor => actor.Info.Name))}); " +
				$"cash={cash}; input=unlocked.");
		}

		void StartPlayerTeamAudit()
		{
			var playerTeams = source.TeamTypes.Values
				.Where(team => ResolvePlayer(team.House) == player)
				.ToArray();

			foreach (var team in playerTeams)
			{
				if (!source.TaskForces.TryGetValue(team.TaskForce, out var taskForce))
					throw new InvalidDataException(
						$"Campaign player-team audit cannot find task force {team.TaskForce} for team {team.Key}.");

				foreach (var entry in taskForce.Entries)
				{
					var actorType = Ra2ActorTypeCatalog.Normalize(entry.ActorType);
					if (string.IsNullOrWhiteSpace(actorType) || !world.Map.Rules.Actors.ContainsKey(actorType))
						throw new InvalidDataException(
							$"Campaign player-team audit cannot deliver {entry.ActorType} ({actorType}) " +
							$"for team {team.Key} in {info.Mission}.");
				}

				CreateTeam(team.Key, team.Waypoint >= 0 ? team.Waypoint : null, reinforce: true);
				if (!teams.TryGetValue(team.Key, out var delivered) || delivered.Count == 0)
					throw new InvalidDataException(
						$"Campaign player-team audit created no controllable units for team {team.Key} in {info.Mission}.");
				if (delivered.Any(actor => actor == null || actor.Owner != player))
					throw new InvalidDataException(
						$"Campaign player-team audit delivered team {team.Key} outside player control in {info.Mission}.");
			}

			playerTeamAuditCount = playerTeams.Length;
			playerTeamAuditStartedAt = ticks;
			playerTeamAuditStarted = true;
		}

		void AutosaveCampaign()
		{
			if (Platform.IsIOS && !CampaignMenuAutosave.Consume(world))
				return;

			if (world == null || resolved || world.Disposing || world.IsReplay || world.IsLoadingGameSave ||
				!Game.IsCurrentWorld(world) || !world.LobbyInfo.GlobalSettings.GameSavesEnabled ||
				world.LobbyInfo.GlobalSettings.ReconnectionEnabled ||
				!GameSaveSnapshotProvider.SupportsRuntimeState(world))
				return;
			try
			{
				world.RequestGameSave("Campaign-" + info.Mission + "-autosave.orasav");
				if (Platform.IsIOS)
					SaveProgressPresentation.Begin(false, info.Mission, null);
			}
			catch (InvalidOperationException ex)
			{
				// A manual save or a session transition may already own the save barrier.
				Log.Write("debug", $"Campaign autosave deferred: {info.Mission}; {ex.Message}");
			}
		}

		void ValidatePlayerTeamAudit()
		{
			playerTeamAuditPassed = true;
			Log.Write("debug", $"Campaign player-team audit passed: {info.Mission}; " +
				$"teams={playerTeamAuditCount}; tick={ticks}; owner={player.InternalName}.");
		}

		void EvaluateTriggers()
		{
			// Actions may queue ownership changes for frame end. Newly enabled
			// conditions must observe those changes on the next evaluation.
			var pending = triggers.Values.Where(s => s.Enabled && !s.Destroyed).ToArray();
			var ordered = new List<TriggerState>(pending.Length);
			var absent = new List<TriggerState>();
			foreach (var state in pending)
			{
				var checksAbsence = false;
				if (source.Events.TryGetValue(state.Trigger.Key, out var conditions))
					foreach (var condition in conditions.Operations)
						checksAbsence |= condition.Opcode == 57;
				if (checksAbsence)
					absent.Add(state);
				else
					ordered.Add(state);
			}
			// Retail capture/entry actions can cancel a building-loss trigger.
			// Observe these before testing the former owner's building count.
			ordered.AddRange(absent);
			foreach (var state in ordered)
			{
				if (!state.Enabled || state.Destroyed ||
					!state.Trigger.IsEnabledForDifficulty(world.LobbyInfo.GlobalSettings.OptionOrDefault("difficulty", "normal")) ||
					!source.Events.TryGetValue(state.Trigger.Key, out var events) ||
					events.Operations.Count == 0 || !events.Operations.All(operation => EvaluateEvent(state, operation)))
					continue;

				// Keep the dead attachments available to this firing's actions. A
				// replacement can attach to the same repeating trigger later.
				var consumedDeaths = state.Repeat && events.Operations.Any(operation => operation.Opcode is 7 or 31 or 48)
					? state.Actors.Where(IsDestroyedAttachment).ToArray() : null;
				FireTrigger(state);
				if (consumedDeaths != null)
					foreach (var actor in consumedDeaths)
					{
						state.Actors.Remove(actor);
						if (actor != null)
							state.PreviousHealth.Remove(actor.ActorID);
					}

				if (resolved)
					return;
			}

			TickBaseConstruction();
			campaignAttacks.Clear();
			damagedCampaignActors.Clear();
			combatDamageHealth.Clear();
			crateCollectors.Clear();
			disguisedInfiltrations.Clear();
			stolenFundsFrom.Clear();
			departedTeams.Clear();
			enteredZones.Clear();
			departureTeams.RemoveAll(team => team.Members.All(member => member.Disposed || member.IsDead));
			foreach (var state in triggers.Values)
				foreach (var actor in state.Actors.Where(IsLive))
					if (actor.TraitOrDefault<IHealth>() is { } health)
						state.PreviousHealth[actor.ActorID] = health.HP;
		}

		bool EvaluateEvent(TriggerState state, Ra2MissionOperation operation)
		{
			var p2 = Parameter(operation, 1);
			var owner = ResolvePlayer(Ra2MissionEventSemantics.OwnerReference(
				operation.Opcode, state.Trigger.House, p2));
			switch (operation.Opcode)
			{
				case 0:
					// A null event never fires on its own. Force Trigger bypasses event evaluation.
					return false;
				case 1:
					return EnteredTaggedArea(state, owner);
				case 59:
					return owner != null && world.Actors.Any(actor => HasLocation(actor) &&
						actor.Owner == owner && state.Cells.Contains(actor.Location));
				case 2:
					return state.Actors.Any(actor => objectEvents.WasInfiltrated(actor.ActorID));
				case 3:
					return owner != null && stolenFundsFrom.Contains(owner);
				case 6:
					return AttachedWasDamaged(state);
				case 44:
					return owner != null && state.Actors.Any(actor =>
						campaignAttacks.Contains((actor.ActorID, owner.InternalName)) ||
						(IsLive(actor) && IsScriptedBaseControlledBy(actor, owner)) ||
						(IsLive(actor) && actor.TraitOrDefault<MindControllable>()?.Master?.Owner == owner));
				case 4:
					return state.Actors.Any(actor => HasLocation(actor) && player.Shroud.IsExplored(actor.Location));
				case 5:
					return world.Actors.Any(actor => HasLocation(actor) && actor.Owner == owner &&
						player.Shroud.IsExplored(actor.Location));
				case 7:
				case 29:
				case 31:
					return HasAnyDestroyedAttachment(state);
				case 48:
					return HasAnyDestroyedAttachment(state);
				case 49:
					return state.Actors.Any(actor => crateCollectors.Contains(actor.ActorID));
				case 50:
					return crateCollectors.Count != 0;
				case 8:
					return true;
				case 9:
					// The Soviet 07 propaganda script converts snow civilians into BadGuy1.
					// Keep these non-military survivors out of this mission's final army check.
					return CountLive(owner, building: false, ignoreCivilians:
						!info.MapScenario && !info.RetailExpansion && info.Mission.Equals("soviet-07", StringComparison.OrdinalIgnoreCase)) == 0;
				case 10:
					return CountLive(owner, building: true) == 0;
				case 11:
					return CountLive(owner, building: null) == 0;
				case 12:
					return owner?.PlayerActor.TraitOrDefault<PlayerResources>()?.GetCashAndResources() > ParseInt(p2);
				case 45:
					return RetailAmbientLightingLevel() * 100 <= ParseInt(p2);
				case 46:
					return RetailAmbientLightingLevel() * 100 >= ParseInt(p2);
				case 13:
					return ticks - state.EnabledAt >= SecondsToTicks(ParseInt(p2));
				case 47:
					return ticks >= SecondsToTicks(ParseInt(p2));
				case 14:
					return globalTimerRunning && globalTimerTicks == 0;
				case 15:
					return DestroyedCount(owner, building: true) >= ParseInt(p2);
				case 16:
					return DestroyedCount(owner, building: false) >= ParseInt(p2);
				case 17:
					return !world.Actors.Any(actor => IsLive(actor) && actor.Owner == owner &&
						actor.Info.HasTraitInfo<ProductionInfo>());
				case 18:
					return owner != null && housesWithEvacuatedCivilians.Contains(owner);
				case 19:
					return HasBuilt(state, owner, "BuildingTypes", p2);
				case 20:
					return HasBuilt(state, owner, "VehicleTypes", p2);
				case 21:
					return HasBuilt(state, owner, "InfantryTypes", p2);
				case 22:
					return HasBuilt(state, owner, "AircraftTypes", p2);
				case 23:
					return departedTeams.Contains(p2);
				case 24:
					return ResolveScriptHouse(p2) is { } zoneOwner && enteredZones.Contains((state, zoneOwner));
				case 25:
					return CrossedTaggedLine(state, owner, horizontal: true);
				case 26:
					return CrossedTaggedLine(state, owner, horizontal: false);
				case 27:
					return globals.Contains(ParseInt(p2));
				case 28:
					return !globals.Contains(ParseInt(p2));
				case 30:
					return owner?.PlayerActor.TraitOrDefault<PowerManager>()?.ExcessPower < 0;
				case 32:
					return MatchesBuildingPresence(operation.Opcode, owner, p2);
				case 33:
					return state.Actors.Any(world.Selection.Contains);
				case 34:
					// The Westwood engine lineage uses a five-cell object-to-waypoint radius.
					if (WaypointCell(DecodeWaypoint(p2)) is not { } nearWaypoint || !world.Map.Contains(nearWaypoint))
						return false;

					var waypointCenter = world.Map.CenterOfCell(nearWaypoint);
					const int nearWaypointRadius = 5 * 1024;
					return state.Actors.Any(actor => HasLocation(actor) &&
						(actor.CenterPosition - waypointCenter).HorizontalLengthSquared <= (long)nearWaypointRadius * nearWaypointRadius);
				case 35:
					return EnemyEnteredSpotlight(state);
				case 36:
					return locals.Contains(ParseInt(p2));
				case 37:
					return !locals.Contains(ParseInt(p2));
				case 38:
					return AttachedTookCombatDamage(state, 100);
				case 39:
					return AttachedTookCombatDamage(state, 50);
				case 40:
					return AttachedTookCombatDamage(state, 25);
				case 41:
					return AttachedWasDamaged(state);
				case 42:
					return AttachedBelowHealth(state, 50);
				case 43:
					return AttachedBelowHealth(state, 25);
				case 51:
					return RandomDelayElapsed(state, operation, ParseInt(p2));
				case 52:
					return owner?.PlayerActor.TraitOrDefault<PlayerResources>()?.GetCashAndResources() < ParseInt(p2);
				case 53:
					return owner != null && state.Actors.Any(actor => disguisedInfiltrations.Any(
						entry => entry.Target == actor.ActorID && entry.House == owner));
				case 54:
					var disguisedType = ResolveRetailActorType("InfantryTypes", p2);
					return disguisedType != null && state.Actors.Any(actor => disguisedInfiltrations.Any(
						entry => entry.Target == actor.ActorID && entry.Type == disguisedType));
				case 55:
					return CountLiveNaval(owner) == 0;
				case 56:
					return CountLiveLand(owner) == 0;
				case 57:
					return MatchesBuildingPresence(operation.Opcode, owner, p2);
				case 58:
					return owner?.PlayerActor.TraitOrDefault<PowerManager>()?.ExcessPower >= 0;
				case 60:
				case 61:
					// The second parameter is the minimum count for 60. Event 61
					// ignores it and tests whether the type is completely absent.
					var type = Ra2ActorTypeCatalog.Normalize(Parameter(operation, 2));
					var minimum = operation.Opcode == 60 ? Math.Max(1, ParseInt(p2)) : 1;
					return Ra2MissionEventSemantics.MatchesTypePresence(operation.Opcode,
						world.Map.Rules.Actors.ContainsKey(type),
						LivingCampaignActors().Where(actor => actor.Info.Name == type).Take(minimum).Count() == minimum);
				default:
					return false;
			}
		}

		bool RandomDelayElapsed(TriggerState state, Ra2MissionOperation operation, int seconds)
		{
			var duration = (long)Math.Max(0, seconds) * RuntimeTicksPerSecond;
			var earliest = duration / 2;
			if (earliest >= int.MaxValue)
				return false;

			// Keep one synchronized draw per event and trigger cycle.
			state.RandomDelays ??= new();
			if (!state.RandomDelays.TryGetValue(operation, out var delay))
			{
				var exclusiveEnd = (int)Math.Min(int.MaxValue, duration * 3 / 2 + 1);
				delay = world.SharedRandom.Next((int)earliest, exclusiveEnd);
				state.RandomDelays.Add(operation, delay);
			}

			return (long)ticks - state.EnabledAt >= delay;
		}

		void FireTrigger(TriggerState state)
		{
			if (!state.Trigger.IsEnabledForDifficulty(world.LobbyInfo.GlobalSettings.OptionOrDefault("difficulty", "normal")))
				return;
			if (!triggerExecutionGuard.TryEnter(state.Trigger.Key)) return;
			try
			{
				if (SovietFlowAudit)
					Log.Write("debug", $"Campaign trigger fired: {info.Mission}; {ticks}; {state.Trigger.Key}; {state.Trigger.Name}.");
				// Repeating ambience/effect triggers must not exhaust the bounded guidance log.
				if (firedTriggers.Add(state.Trigger.Key))
				{
					TraceCampaignGuidance($"trigger={state.Trigger.Key}; name={state.Trigger.Name}");
					TraceExpansionMilestone($"trigger={state.Trigger.Key}; name={state.Trigger.Name}");
				}
				var taskKey = guidanceProgress.Observe(info.Mission, "TRIGGER:" + state.Trigger.Key);
				if (!string.IsNullOrEmpty(taskKey))
				{
					campaignCurrentTask = ResolveMissionText(taskKey);
					TextNotificationsManager.AddMissionLine(FluentProvider.GetMessage("retail-mission-prefix"), campaignCurrentTask);
					TraceCampaignGuidance($"stage-trigger={state.Trigger.Key}; task={campaignCurrentTask}");
				}
				if (source.Actions.TryGetValue(state.Trigger.Key, out var actions))
					foreach (var action in actions.Operations)
					{
						ExecuteAction(state, action);
						if (resolved)
							break;
					}

				ResolveUnblockedVictories();
				foreach (var production in producedActors) state.ConsumedProduction[production.Key] = production.Value;

				if (state.Repeat)
				{
					state.EnabledAt = ticks;
					state.RandomDelays?.Clear();
				}
				else
					state.Enabled = false;
			}
			finally { triggerExecutionGuard.Exit(state.Trigger.Key); }
		}

		void ExecuteAction(TriggerState state, Ra2MissionOperation action)
		{
			var p2 = Parameter(action, 1);
			var p7 = Parameter(action, 6);
			if (info.MapScenario && ExecuteMapScenarioAction(state, action)) return;
			switch (action.Opcode)
			{
				case 0:
					break;
				// Both retail executables return success without changing radar zoom or Firestorm defense.
				case 39:
				case 92:
				case 93:
					break;
				case 91:
					foreach (var actor in state.Actors.Where(IsLive))
						actor.TraitOrDefault<RetailPermanentBerserk>()?.Activate();
					break;
				// Retail reads the ice growth flag when handling scenario settings, not during simulation.
				case 87:
					break;
				case 1:
					ResolveWinner(ResolvePlayer(p2));
					break;
				case 2:
					ResolveLoser(ResolvePlayer(p2));
					break;
				case 3:
					StartBaseConstruction(ResolvePlayer(p2) ?? ResolvePlayer(state.Trigger.House));
					EnsureHouseCanAct(ResolvePlayer(p2) ?? ResolvePlayer(state.Trigger.House));
					break;
				case 13:
				case 74:
					EnsureHouseCanAct(ResolvePlayer(p2) ?? ResolvePlayer(state.Trigger.House));
					break;
				case 30:
					if (int.TryParse(p2, NumberStyles.Integer, CultureInfo.InvariantCulture, out var autoBuild))
						SetAutonomousBaseBuilding(ResolvePlayer(state.Trigger.House), autoBuild != 0);
					break;
				case 4:
					CreateTeam(p2, null, reinforce: false);
					break;
				case 5:
					teams.Remove(p2);
					foreach (var script in teamScripts.Where(script => script.TeamId.Equals(p2, StringComparison.OrdinalIgnoreCase)).ToArray())
						EndTeamScript(script);
					departureTeams.RemoveAll(team => team.TeamId.Equals(p2, StringComparison.OrdinalIgnoreCase));
					break;
				case 6:
					OrderHouseToHunt(ResolvePlayer(p2) ?? ResolvePlayer(state.Trigger.House));
					break;
				case 7:
					// Retail action 7 uses the TeamType waypoint; only action 80 overrides it.
					CreateTeam(p2, null, reinforce: true);
					break;
				case 8:
					DropZoneFlare(DecodeWaypoint(p7));
					break;
				case 9:
					IssueHouseOrder(ResolvePlayer(p2), "Sell", buildingsOnly: true);
					break;
				case 11:
					DisplayMissionText(p2);
					break;
				case 12:
					if (triggers.TryGetValue(p2, out var destroyed))
						DestroyRetailTrigger(destroyed);
					break;
				case 70:
					if (source.Tags.TryGetValue(p2, out var removedTag) && triggers.TryGetValue(removedTag.Trigger, out var taggedTrigger))
						foreach (var attached in AttachedTriggerChain(taggedTrigger))
							DestroyRetailTrigger(attached);
					break;
				case 15:
					victoryBlockers.Remove(state);
					break;
				case 14:
					ChangeAttachedOwner(state, ResolvePlayer(p2));
					break;
				case 16:
					scriptedFullMapReveal = true;
					player.Shroud.ExploreAll();
					break;
				case 17:
					if (!scriptedFullMapReveal)
						player.Shroud.ExploreProjectedCells(RetailTriggerWaypointArea(DecodeWaypoint(p2), RetailRevealTriggerRadius()));
					break;
				case 18:
					RevealWaypointZone(DecodeWaypoint(p2));
					break;
				case 19:
					PlayRetailAudio(p2, null);
					break;
				case 20:
					if (!TryPlayRetailTheme(p2))
						ReportPresentationFallback(20, $"music-theme={p2}; retail theme or music file unavailable");
					break;
				case 21:
					PlayRetailSpeech(p2);
					break;
				case 22:
					if (triggers.TryGetValue(p2, out var forced))
						FireTrigger(forced);
					break;
				case 23:
					globalTimerRunning = true;
					break;
				case 24:
					globalTimerRunning = false;
					break;
				case 25:
					globalTimerTicks = (int)Math.Min(int.MaxValue, Math.Max(0, globalTimerTicks) + (long)SecondsToTicks(ParseInt(p2)));
					break;
				case 26:
					globalTimerTicks = Math.Max(0, globalTimerTicks - SecondsToTicks(ParseInt(p2)));
					break;
				case 27:
					globalTimerTicks = SecondsToTicks(ParseInt(p2));
					break;
				case 28:
					globals.Add(ParseInt(p2));
					break;
				case 29:
					globals.Remove(ParseInt(p2));
					break;
				case 31:
					var shroudOwner = info.MapScenario ? ResolvePlayer(state.Trigger.House) : player;
					shroudOwner?.Shroud.GrowShroudOneCell();
					break;
				case 32:
					DestroyAttached(state, erase: false);
					break;
				case 36:
					ChangeHouseActors(ResolvePlayer(state.Trigger.House), ResolvePlayer(p2));
					break;
				case 37:
					SetRelationship(ResolvePlayer(state.Trigger.House), ResolvePlayer(p2), allied: true, reciprocal: true);
					break;
				case 38:
					SetRelationship(ResolvePlayer(state.Trigger.House), ResolvePlayer(p2), allied: false, reciprocal: true);
					break;
				case 40:
					ResizeCampaignArea(action);
					break;
				case 41:
					if (!TryPlayWaypointAnimation(p2, DecodeWaypoint(p7)))
						ReportPresentationFallback(action.Opcode,
							$"animation={p2}; waypoint={DecodeWaypoint(p7)}");
					break;
				case 42:
					ExplodeAtRetailWaypoint(p2, DecodeWaypoint(p7));
					break;
				case 43:
					StartRetailVoxelMeteor(p2, DecodeWaypoint(p7));
					break;
				case 46:
					if (!Ra2MissionRuntimeSemantics.KeepPlayerInputAvailableDuringOpening(info.Mission))
						LockPlayerInput();
					break;
				case 47:
					if (!tanyaEntryActive)
						UnlockPlayerInput();
					openingAuditUnlockObserved |= openingAudit;
					break;
				case 48:
					CenterCamera(DecodeWaypoint(p7), ParseInt(p2));
					break;
				case 49:
				case 50:
					if (worldRenderer != null)
						Sync.RunUnsynced(world, () => worldRenderer.Viewport.AdjustZoom(action.Opcode == 49 ? 0.25f : -0.25f));
					break;
				case 112:
					CenterCamera(DecodeWaypoint(p7));
					break;
				case 145:
					if (worldRenderer != null)
						Sync.RunUnsynced(world, () => BaseCyclePolicy.JumpToBase(
							world, worldRenderer.Viewport, world.LocalPlayer));
					break;
				case 51:
					scriptedFullMapReveal = false;
					player.Shroud.ResetExploration();
					break;
				case 52:
					ChangeSpotlightMode(state, p2);
					break;
				case 53:
					if (triggers.TryGetValue(p2, out var enabled))
						EnableTrigger(enabled);
					break;
				case 54:
					if (triggers.TryGetValue(p2, out var disabled))
						disabled.Enabled = false;
					break;
				case 55:
					CreateRadarEvent(ParseInt(p2), DecodeWaypoint(p7));
					break;
				case 56:
					locals.Add(ParseInt(p2));
					break;
				case 57:
					locals.Remove(ParseInt(p2));
					break;
				case 58:
					if (int.TryParse(p2, NumberStyles.Integer, CultureInfo.InvariantCulture, out var meteorSize))
						StartRetailMeteorShower(meteorSize, DecodeWaypoint(p7));
					break;
				case 59:
					// Both retail versions repeatedly subtract from the input cell, exhausting it.
					if (int.TryParse(p2, NumberStyles.Integer, CultureInfo.InvariantCulture, out var oreWaypoint) &&
						WaypointCell(oreWaypoint) is { } oreCell && world.Map.Contains(oreCell) &&
						world.WorldActor.TraitOrDefault<IResourceLayer>() is { } oreLayer)
						oreLayer.ClearResources(oreCell);
					break;
				case 60:
					IssueAttachedOrder(state, "Sell");
					break;
				case 61:
					SetAttachedBuildingPower(state, false);
					break;
				case 62:
					SetAttachedBuildingPower(state, true);
					break;
				case 63:
					DamageAroundWaypoint(DecodeWaypoint(p2), 100);
					break;
				case 64:
				case 65:
				case 66:
					FlashTerrainAtWaypoint(DecodeWaypoint(p2), action.Opcode - 64);
					break;
				case 67:
					PlayRetailSpeech("EvaMissionAccomplished");
					break;
				case 68:
					PlayRetailSpeech("EvaMissionFailed");
					break;
				case 69:
					world.EndGame();
					break;
				case 71:
				case 72:
				case 73:
					ApplyRetailAmbientLighting(action.Opcode, p2);
					break;
				case 75:
					break;
				case 76:
					if (int.TryParse(p2, NumberStyles.Integer, CultureInfo.InvariantCulture, out var teamRatio))
						SetMapAiTeamRatio(ResolvePlayer(state.Trigger.House), teamRatio);
					break;
				// Retail stores these three ratios but does not consult them when recruiting units.
				case 77:
				case 78:
				case 79:
					break;
				case 80:
					CreateTeam(p2, DecodeWaypoint(p7), reinforce: true);
					break;
				case 97:
					TrainCargoEnabled = !TrainCargoEnabled;
					break;
				case 81:
					WakeAttachedActors(state);
					break;
				case 82:
					WakeActorsOnMission(DormantMission.Sleep);
					break;
				case 83:
					WakeActorsOnMission(DormantMission.Harmless);
					break;
				case 84:
					if (int.TryParse(p2, out var wakeupGroup) && wakeupGroup >= 0)
						WakeActorGroup(wakeupGroup);
					break;
				case 85:
					if (int.TryParse(p2, NumberStyles.Integer, CultureInfo.InvariantCulture, out var veinGrowth))
						VeinGrowthEnabled = unchecked((byte)veinGrowth) != 0;
					break;
				case 86:
					if (int.TryParse(p2, out var growth) && growth is 0 or 1)
						world.WorldActor.TraitOrDefault<Ra2EconomyRules>()?.SetScriptedGrowth(growth == 1);
					break;
				case 88:
					StartWaypointParticleSystem(p2, DecodeWaypoint(p7));
					break;
				case 89:
					StopWaypointParticleSystems(DecodeWaypoint(p7));
					break;
				case 44:
					if (int.TryParse(p2, NumberStyles.Integer, CultureInfo.InvariantCulture, out var stormDuration))
						StartScenarioIonStorm(ResolvePlayer(state.Trigger.House), stormDuration);
					break;
				case 45:
					StopActiveCampaignStorms();
					break;
				case 90:
					StartCampaignWeather(ResolvePlayer(state.Trigger.House), DecodeWaypoint(p2), sustained: false);
					break;
				case 102:
					StartCampaignWeather(ResolvePlayer(state.Trigger.House), DecodeWaypoint(p7), sustained: true);
					break;
				case 95:
					LaunchRetailNuke(ResolvePlayer(state.Trigger.House) ?? world.WorldActor.Owner, DecodeWaypoint(p7));
					break;
				case 96:
					if (int.TryParse(p2, NumberStyles.Integer, CultureInfo.InvariantCulture, out var chemicalWaypoint) && chemicalWaypoint >= 0)
						LaunchRetailChemicalMissile(chemicalWaypoint);
					break;
				case 94:
					if (int.TryParse(p2, NumberStyles.Integer, CultureInfo.InvariantCulture, out var ionWaypoint) && ionWaypoint >= 0)
						StrikeWithRetailIonCannon(ionWaypoint);
					break;
				case 98:
					PlayRetailAudioAtRandomWaypoint(p2);
					break;
				case 99:
					PlayRetailWaypointAudio(p2, DecodeWaypoint(p7));
					break;
				case 10:
					PlayRetailMovie(p2, action.Opcode, paused: true, fullscreen: true);
					break;
				case 100:
					PlayRetailMovie(p2, action.Opcode, paused: false);
					break;
				case 101:
					var reshroudOwner = info.MapScenario ? ResolvePlayer(state.Trigger.House) : player;
					if (!scriptedFullMapReveal || reshroudOwner != player)
						reshroudOwner?.Shroud.ResetExploration(RetailTriggerWaypointArea(DecodeWaypoint(p2), RetailRevealTriggerRadius()));
					break;
				case 103:
					campaignTimerLabel = ResolveMissionText(p2);
					break;
				case 104:
					FlashTeam(p2, ParseInt(p7));
					break;
				case 105:
					ShowTriggerTalkBubble(p2, ParseInt(Parameter(action, 0)) == 4 ? ParseInt(p7) : 0);
					break;
				case 106:
					ChangeRetailProductionTechLevel(ResolvePlayer(state.Trigger.House), p2, p7);
					break;
				case 107:
					CreateTeam(p2, DecodeWaypoint(p7), reinforce: true);
					break;
				case 108:
					CreateCrate(p2, DecodeWaypoint(p7));
					break;
				case 109:
					ApplyScriptedIronCurtain(DecodeWaypoint(p7));
					break;
				case 110:
					PauseForRetailTrigger(ParseInt(p2));
					break;
				case 111:
					IssueAttachedOrder(state, "Unload");
					break;
				case 113:
					CheerHouse(ResolvePlayer(p2) ?? ResolvePlayer(state.Trigger.House));
					break;
				case 114:
					if (int.TryParse(p2, out var productionTab))
						SelectRetailProductionTab(info.MapScenario ? ResolvePlayer(state.Trigger.House) : player, productionTab);
					break;
				case 115:
					FlashRetailProductionCameo(info.MapScenario ? ResolvePlayer(state.Trigger.House) : player, p2, ParseInt(p7));
					break;
				case 116:
					if (WaypointCell(DecodeWaypoint(p7)) is { } soundCell)
						StopRetailWaypointAudio(soundCell);
					break;
				case 117:
					PlayRetailMovie(p2, action.Opcode, paused: true);
					break;
				case 118:
					foreach (var layer in world.WorldActor.TraitsImplementing<SmudgeLayer>())
						layer.ClearSmudges();
					break;
				case 119:
				case 120:
				case 121:
				case 122:
					DestroyCampaignHouseActors(ResolveScriptHouse(p2), action.Opcode);
					break;
				case 123:
				case 124:
					UpdateScriptedBaseControl(ResolvePlayer(state.Trigger.House), ResolveScriptHouse(p2), action.Opcode == 124);
					break;
				case 125:
					// Same authored placement as map scenarios; the trigger house owns the result.
					var buildingOwner = ResolvePlayer(state.Trigger.House);
					if (buildingOwner != null)
						CreateScenarioBuilding(buildingOwner, Ra2ActorTypeCatalog.Normalize(p2), DecodeWaypoint(p7));
					break;
				case 127:
					PlayRetailChronoScreen(ParseInt(p2));
					break;
				case 128:
					TeleportScenarioUnits(ResolveScriptHouse(state.Trigger.House), DecodeWaypoint(p2), DecodeWaypoint(p7));
					break;
				case 126:
				case 130:
					RestoreStartingTechnos(ResolveScriptHouse(p2), buildingsOnly: action.Opcode == 130);
					break;
				case 131:
					FlashCampaignBuildingType(ResolvePlayer(state.Trigger.House), p2, ParseInt(p7));
					break;
				case 33:
				case 34:
					if (int.TryParse(p2, out var grantType))
						GrantScenarioSuperweapon(ResolvePlayer(state.Trigger.House), grantType, action.Opcode == 33);
					break;
				case 129:
				case 132:
				case 133:
				case 134:
					var value = action.Opcode == 129 ? Ra2MissionRuntimeSemantics.SuperweaponChargePercentage(p7) :
						action.Opcode == 132 ? Ra2MissionRuntimeSemantics.SuperweaponRechargeTicks(p7) : null;
					if ((value.HasValue || action.Opcode is 133 or 134) && int.TryParse(p2, out var superweaponType))
						UpdateScenarioSuperweaponCharge(ResolvePlayer(state.Trigger.House), superweaponType, action.Opcode, value);
					break;
				case 35:
					SetPreferredSuperweaponQuarry(ResolvePlayer(state.Trigger.House), ParseInt(p2));
					break;
				case 135:
					SetPreferredSuperweaponTarget(ResolvePlayer(state.Trigger.House), DecodeWaypoint(p7));
					break;
				case 136:
					ClearPreferredSuperweaponTarget(ResolvePlayer(state.Trigger.House));
					break;
				case 137:
					SetScriptedBaseCenter(ResolvePlayer(state.Trigger.House), DecodeWaypoint(p7));
					break;
				case 138:
					ClearScriptedBaseCenter(ResolvePlayer(state.Trigger.House));
					break;
				case 139:
					var radarOwner = ResolvePlayer(state.Trigger.House);
					var blackoutDuration = ParseInt(p2);
					if (radarOwner != null && blackoutDuration > 0)
						radarBlackoutUntil[radarOwner] = (long)world.WorldTick + blackoutDuration;
					break;
				case 140:
					SetPreferredForceShieldTarget(ResolvePlayer(state.Trigger.House), DecodeWaypoint(p7));
					break;
				case 141:
					SetPreferredForceShieldTarget(ResolvePlayer(state.Trigger.House), null);
					break;
				case 142:
				case 143:
				case 144:
					var lighting = world.WorldActor.Trait<TerrainLighting>();
					var tint = lighting.GlobalTint;
					var component = Math.Clamp(ParseInt(p2), 0, 400) / 100f;
					lighting.SetGlobalTint(action.Opcode switch
					{
						142 => new float3(component, tint.Y, tint.Z),
						143 => new float3(tint.X, component, tint.Z),
						_ => new float3(tint.X, tint.Y, component)
					});
					break;
				default:
					if (reportedActionOpcodes.Add(action.Opcode))
						Log.Write("debug", $"Campaign mission {info.Mission} has no action adapter for opcode {action.Opcode}.");
					break;
			}
		}

		void DisplayMissionText(string key)
		{
			if (string.IsNullOrWhiteSpace(key))
				return;
			if (info.Mission.Equals("allied-01", StringComparison.OrdinalIgnoreCase) &&
				key.Equals("MISSION:ALL01A", StringComparison.OrdinalIgnoreCase) &&
				!displayedMissionTextKeys.Add(key))
				return;

			var text = ResolveMissionText(key);

			if (!string.IsNullOrWhiteSpace(text))
			{
				var taskKey = guidanceProgress.Observe(info.Mission, key);
				if (taskKey == null)
					campaignCurrentTask = RetailMissionText.CurrentTaskAfterText(info.Mission, key, campaignCurrentTask, text);
				else if (taskKey.Length != 0)
					campaignCurrentTask = ResolveMissionText(taskKey);
				TraceCampaignGuidance($"text={key}; task={campaignCurrentTask}");
				TextNotificationsManager.AddMissionLine(FluentProvider.GetMessage("retail-mission-prefix"), text);
			}
		}

		string ResolveMissionText(string key)
			=> RetailMissionText.Resolve(key,
				id => FluentProvider.TryGetMessage(id, out var translated) ? translated : null,
				label => missionText != null && missionText.TryResolve(label, out var imported) ? imported : null);

		void ShowInitialMissionObjective()
		{
			campaignCompatibilityWarning = info.RetailExpansion &&
				(Ra2MissionRuntimeSemantics.HasUnsupportedOperations(source) ||
					source.Actions.Values.SelectMany(actions => actions.Operations).Any(action => action.Opcode == 106 &&
						(ResolveRetailSharedActor(Parameter(action, 1))?.HasTraitInfo<BuildableInfo>() != true ||
							!int.TryParse(Parameter(action, 6), NumberStyles.Integer, CultureInfo.InvariantCulture, out _))));
			campaignOverallObjective = FluentProvider.GetMessage($"mission-{info.Mission}-objectives");
			campaignCurrentTask = FluentProvider.TryGetMessage($"mission-{info.Mission}-initial-task", out var initialTask)
				? initialTask : campaignOverallObjective;
			TraceCampaignGuidance($"overall={campaignOverallObjective}; task={campaignCurrentTask}; compatibilityWarning={campaignCompatibilityWarning}");
			QueueCampaignHandoff(world.Actors.Where(actor => actor.Owner == player && IsPlayerControllableActor(actor)));
			if (info.Mission.Equals("allied-01", StringComparison.OrdinalIgnoreCase))
				DisplayMissionText("MISSION:ALL01A");
			TextNotificationsManager.AddMissionLine(FluentProvider.GetMessage("retail-mission-prefix"), campaignOverallObjective);
		}

		void PlayRetailSpeech(string key)
		{
			var subtitle = RetailCampaignSpeechText.MessageId(info.Mission, key);
			if (subtitle != null && FluentProvider.TryGetMessage(subtitle, out var translated))
			{
				var taskKey = guidanceProgress.Observe(info.Mission, key);
				if (taskKey == null)
					campaignCurrentTask = RetailCampaignSpeechText.CurrentTaskAfterSpeech(info.Mission, key, campaignCurrentTask, translated);
				else if (taskKey.Length != 0)
					campaignCurrentTask = ResolveMissionText(taskKey);
				TraceCampaignGuidance($"speech={key}; task={campaignCurrentTask}");
				TextNotificationsManager.AddMissionLine(FluentProvider.GetMessage("retail-mission-prefix"), translated);
			}

			try
			{
				if (Game.Sound.PlayNotification(world.Map.Rules, player, "Speech", Ra2MissionAudioCatalog.NotificationKey(key),
					player.Faction.InternalName))
					return;
			}
			catch (InvalidOperationException ex)
			{
				// Retail mission dialogue labels are not necessarily registered in
				// the OpenRA notification pool. Fall through to the imported audio
				// lookup instead of aborting the entire mission tick.
				Log.Write("debug", $"Campaign mission {info.Mission} notification pool does not contain " +
					$"{key}; trying imported retail audio instead ({ex.Message}).");
			}

			PlayRetailAudio(key, null);
		}

		void PlayRetailAudioAtRandomWaypoint(string key)
		{
			var waypoints = world.WorldActor.Trait<SpawnMapActors>().Actors
				.Where(entry => entry.Key.StartsWith("Waypoint@", StringComparison.OrdinalIgnoreCase) && HasLocation(entry.Value))
				.Select(entry => entry.Value.Location)
				.ToArray();
			if (waypoints.Length != 0)
				PlayRetailAudio(key, waypoints[Game.CosmeticRandom.Next(waypoints.Length)]);
		}

		void PlayRetailWaypointAudio(string key, int waypoint)
		{
			var cell = WaypointCell(waypoint);
			if (cell == null)
				return;

			var settings = retailSoundIni?.GetSection(key, true);
			if (int.TryParse(settings?.GetValue("Limit", ""), NumberStyles.Integer, CultureInfo.InvariantCulture, out var limit) &&
				limit > 0 && WaypointAudioLimitReached(key, limit))
				return;

			var control = settings?.GetValue("Control", string.Empty).Split((char[])null, StringSplitOptions.RemoveEmptyEntries);
			if (control?.Contains("loop", StringComparer.OrdinalIgnoreCase) == true)
			{
				if (scriptedWaypointAudioLoops.Values.Sum(loops => loops.Count) >= MaxScriptedWaypointAudioLoops)
					return;

				var files = settings.GetValue("Sounds", string.Empty)
					.Split(new[] { ' ', '\t', ',' }, StringSplitOptions.RemoveEmptyEntries)
					.Select(sample => FindRetailAudioFile(sample.TrimStart('$'))).Where(file => file != null).ToArray();
				if (files.Length == 0)
					return;

				var delay = settings.GetValue("Delay", string.Empty).Split((char[])null, StringSplitOptions.RemoveEmptyEntries);
				var minimum = delay.Length != 0 ? Math.Clamp(ParseInt(delay[0]), 0, 60000) : 0;
				var maximum = delay.Length > 1 ? Math.Clamp(ParseInt(delay[1]), minimum, 60000) : minimum;
				var volume = Math.Clamp(ParseInt(settings.GetValue("Volume", "100")), 0, 100) / 100f;
				var playback = new Ra2WaypointAudioPlayback(files, control.Contains("all", StringComparer.OrdinalIgnoreCase),
					control.Contains("random", StringComparer.OrdinalIgnoreCase), minimum, maximum, volume, key);
				if (AdvanceRetailWaypointAudio(cell.Value, playback))
				{
					if (!scriptedWaypointAudioLoops.TryGetValue(cell.Value, out var loops))
						scriptedWaypointAudioLoops.Add(cell.Value, loops = new List<Ra2WaypointAudioPlayback>());

					loops.Add(playback);
				}

				return;
			}

			if (PlayRetailAudio(key, cell) is not { } sound)
				return;

			if (!scriptedWaypointSounds.TryGetValue(cell.Value, out var sounds))
				scriptedWaypointSounds.Add(cell.Value, sounds = new List<(string Cue, ISound Sound)>());

			sounds.RemoveAll(previous => previous.Sound.Complete);
			sounds.Add((key, sound));
		}

		bool WaypointAudioLimitReached(string cue, int limit)
		{
			var loops = scriptedWaypointAudioLoops.Values.Sum(entries =>
				entries.Count(entry => string.Equals(entry.Cue, cue, StringComparison.OrdinalIgnoreCase)));
			var sounds = scriptedWaypointSounds.Values.Sum(entries =>
				entries.Count(entry => !entry.Sound.Complete && string.Equals(entry.Cue, cue, StringComparison.OrdinalIgnoreCase)));
			return loops + sounds >= limit;
		}

		bool AdvanceRetailWaypointAudio(CPos cell, Ra2WaypointAudioPlayback playback) =>
			Game.Sound.DisableAllSounds || Game.Sound.DisableWorldSounds ||
			playback.Advance((long)ticks * world.Timestep,
				file => Game.Sound.Play(SoundType.World, file, world.Map.CenterOfCell(cell), playback.Volume));

		void TickRetailWaypointAudio()
		{
			if (scriptedWaypointAudioLoops.Count == 0)
				return;

			foreach (var (cell, loops) in scriptedWaypointAudioLoops)
				loops.RemoveAll(playback => !AdvanceRetailWaypointAudio(cell, playback));
		}

		void StopRetailWaypointAudio(CPos cell)
		{
			if (scriptedWaypointAudioLoops.Remove(cell, out var loops))
				foreach (var playback in loops)
					if (playback.Current is { Complete: false } current)
						Game.Sound.StopSound(current);

			if (scriptedWaypointSounds.Remove(cell, out var sounds))
				foreach (var (_, sound) in sounds)
					if (!sound.Complete)
						Game.Sound.StopSound(sound);
		}

		readonly Dictionary<string, int> retailProductionTechLevels = new(StringComparer.Ordinal);

		readonly Dictionary<Player, int> retailHouseTechLevels = new();

		bool IProductionTechLevel.BlocksProduction(Player owner, string actor)
			=> retailProductionTechLevels.TryGetValue(actor, out var level) &&
				(level == -1 || level > RetailHouseTechLevel(owner));

		void InitializeRetailProductionTechLevels()
		{
			foreach (var action in source.Actions.Values.SelectMany(actions => actions.Operations))
			{
				if (action.Opcode != 106)
					continue;

				var type = ResolveRetailSharedType(Parameter(action, 1));
				var actor = FindRetailSharedActor(type);
				if (actor == null || !actor.HasTraitInfo<BuildableInfo>() || retailProductionTechLevels.ContainsKey(actor.Name))
					continue;

				// The beacon has a map-local build definition but starts locked in both retail editions.
				var initialLevel = ReadRetailTechLevel(retailRulesIni, type, actor.Name == "napsyb" ? -1 : null);
				initialLevel = ReadRetailTechLevel(missionIni, type, initialLevel);
				if (initialLevel.HasValue)
					retailProductionTechLevels.Add(actor.Name, initialLevel.Value);
			}

			if (retailProductionTechLevels.Count != 0)
				foreach (var house in world.Players)
					house.PlayerActor.TraitOrDefault<TechTree>()?.Update();
		}

		static int? ReadRetailTechLevel(IniFile ini, string section, int? fallback)
		{
			var value = ini?.GetSection(section, true).GetValue("TechLevel", "")?.Split(';', 2)[0];
			return int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed) ? parsed : fallback;
		}

		int RetailHouseTechLevel(Player owner)
		{
			if (retailHouseTechLevels.TryGetValue(owner, out var level))
				return level;

			const string settings = "MultiplayerDialogSettings";
			var defaultLevel = ReadRetailTechLevel(retailRulesIni, settings, 10);
			var mapLevel = ReadRetailTechLevel(missionIni, settings, defaultLevel);
			level = ReadRetailTechLevel(missionIni, owner.InternalName, mapLevel) ?? 10;
			retailHouseTechLevels.Add(owner, level);
			return level;
		}

		void ChangeRetailProductionTechLevel(Player owner, string retailType, string levelText)
		{
			if (!int.TryParse(levelText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var level) ||
				(!info.RetailExpansion && !int.TryParse(retailType, NumberStyles.Integer, CultureInfo.InvariantCulture, out _)))
				return;

			var actor = ResolveRetailSharedActor(retailType);
			if (actor == null)
				return;

			retailProductionTechLevels[actor.Name] = level;
			if (info.RetailExpansion)
			{
				foreach (var house in world.Players)
					house.PlayerActor.TraitOrDefault<TechTree>()?.Update();
			}
			else
				owner?.PlayerActor.TraitOrDefault<TechTree>()?.Update();
		}

		void FlashRetailProductionCameo(Player owner, string retailType, int duration)
		{
			if (owner == null || world.LocalPlayer != owner || world.RenderPlayer != owner ||
				duration <= 0 || worldRenderer == null)
				return;

			var actor = ResolveRetailSharedActor(retailType);
			if (actor == null || !actor.HasTraitInfo<BuildableInfo>())
				return;

			Sync.RunUnsynced(world, () =>
			{
				// The retail sidebar only flashes entries already present, including those on inactive tabs.
				if (owner.PlayerActor.TraitsImplementing<ProductionQueue>().Any(queue =>
					queue.MostLikelyProducer().Trait != null && queue.AllItems().Contains(actor)))
					Ui.Root.GetOrNull<ProductionPaletteWidget>("PRODUCTION_PALETTE")?.FlashCameo(actor.Name, duration);
			});
		}

		ActorInfo ResolveRetailSharedActor(string retailType) => FindRetailSharedActor(ResolveRetailSharedType(retailType));

		string ResolveRetailSharedType(string retailType)
			=> Ra2MissionTypeRegistry.ResolveSharedType(retailType, info.RetailExpansion,
				() => baseGameSharedTypeRegistry ??= Ra2MissionTypeRegistry.LoadBaseGameShared(Game.ModData.DefaultFileSystem, missionIni));

		ActorInfo FindRetailSharedActor(string registeredType)
		{
			if (string.IsNullOrWhiteSpace(registeredType))
				return null;

			var actors = world.Map.Rules.Actors;
			return actors.TryGetValue(registeredType.Trim().ToLowerInvariant(), out var exact) ? exact :
				actors.TryGetValue(Ra2ActorTypeCatalog.Normalize(registeredType), out var alias) ? alias : null;
		}

		void SelectRetailProductionTab(Player owner, int tab)
		{
			if (owner == null || world.LocalPlayer != owner || world.RenderPlayer != owner ||
				tab < 0 || tab > 3 || worldRenderer == null)
				return;

			Sync.RunUnsynced(world, () =>
			{
				var palette = Ui.Root.GetOrNull<ProductionPaletteWidget>("PRODUCTION_PALETTE");
				if (palette == null)
					return;

				var compactPhone = Platform.IsIOS && IosScreenMetrics.SnapshotFor(Game.Renderer.Resolution).IsCompactPhone;
				var consolidated = IosProductionCategoryPolicy.UsesConsolidatedCategories(Game.Settings.Game.EffectiveInterfaceStyle);
				var group = IosProductionCategoryPolicy.VisibleGroups(compactPhone, consolidated)[tab];
				var groups = IosProductionCategoryPolicy.SourceGroups(group, compactPhone, consolidated);
				var queues = owner.PlayerActor.TraitsImplementing<ProductionQueue>()
					.Where(queue => groups.Contains(queue.Info.Group ?? queue.Info.Type))
					.OrderBy(queue => Array.IndexOf(groups, queue.Info.Group ?? queue.Info.Type));
				palette.SetCurrentQueues(queues);
				palette.ScrollToTop();
			});
		}

		ISound PlayRetailAudio(string key, CPos? cell)
		{
			var file = ResolveRetailAudioFile(key);
			if (file == null)
			{
				Log.Write("debug", $"Campaign mission {info.Mission} could not resolve audio cue {key}.");
				return null;
			}

			return cell != null
				? Game.Sound.Play(SoundType.World, file, world.Map.CenterOfCell(cell.Value))
				: Game.Sound.Play(SoundType.UI, file);
		}

		string ResolveRetailAudioFile(string key)
		{
			if (string.IsNullOrWhiteSpace(key))
				return null;

			var sovietEva = new[] { "cuba", "iraq", "libya", "russia", "yuri" }
				.Contains(player.Faction.InternalName, StringComparer.OrdinalIgnoreCase);
			var evaSide = sovietEva ? "Russian" : "Allied";
			foreach (var candidate in Ra2MissionAudioCatalog.Candidates(
				key, evaSide, retailEvaIni, retailSoundIni))
				if (FindRetailAudioFile(candidate) is { } file)
					return file;

			return null;
		}

		static string FindRetailAudioFile(string candidate)
		{
			foreach (var filename in Ra2MissionAudioCatalog.FileNames(candidate))
				if (Game.ModData.DefaultFileSystem.TryOpen(filename, out var stream))
				{
					stream.Dispose();
					return filename;
				}

			return null;
		}

		void PauseForRetailTrigger(int seconds)
		{
			if (seconds <= 0 || world.LobbyInfo.GlobalSettings.Multiplayer || world.IsReplay)
				return;

			Sync.RunUnsynced(world, () =>
			{
				if (world.PredictedPaused || world.IsGameOver)
					return;

				world.SetPauseState(true);
				// Simulation ticks stop during a pause, so schedule the resume on the game clock.
				var milliseconds = (int)Math.Min((long)seconds * 1000, int.MaxValue);
				Game.RunAfterDelay(milliseconds, () =>
				{
					if (Game.IsCurrentWorld(world) && world.PredictedPaused)
						world.SetPauseState(false);
				});
			});
		}

		bool retailMovieOwnsPause;

		void PlayRetailMovie(string key, int opcode, bool paused, bool fullscreen = false)
		{
			var movie = string.IsNullOrWhiteSpace(key) ? null :
				retailArtIni?.GetSection("Movies", true).GetValue(key, string.Empty);

			// Playback duration and available assets may differ between multiplayer clients.
			if (!TryPlayRetailMovie(movie, paused && !world.LobbyInfo.GlobalSettings.Multiplayer, fullscreen))
				ReportPresentationFallback(opcode, $"movie={key}; optional retail movie archive not imported");
		}

		bool TryPlayRetailMovie(string movie, bool paused, bool fullscreen = false)
		{
			var file = ResolveRetailMovieFile(movie?.Trim());
			if (file == null)
				return false;

			Sync.RunUnsynced(world, () =>
			{
				if (retailMovieOwnsPause || Ui.CurrentWindow()?.Id == "FMVPLAYER")
					return;

				var window = fullscreen ? Game.OpenWindow(world, "FMVPLAYER") : null;
				var videoPlayer = (window ?? Ui.Root).GetOrNull<VideoPlayerWidget>("PLAYER");
				var ownsPause = false;

				void Finish()
				{
					if (window != null && Ui.CurrentWindow() == window)
						Ui.CloseWindow();
					if (ownsPause)
					{
						retailMovieOwnsPause = false;
						if (Game.IsCurrentWorld(world))
							world.SetPauseState(false);
					}
				}

				try
				{
					videoPlayer?.LoadAndPlay(file);
					if (videoPlayer?.Video == null)
					{
						Finish();
						Log.Write("debug", $"Campaign mission {info.Mission} has no playable video for {file}.");
						return;
					}

					if (paused && !world.IsReplay && !world.PredictedPaused)
					{
						world.SetPauseState(true);
						ownsPause = retailMovieOwnsPause = true;
					}

					videoPlayer.PlayThen(Finish);
				}
				catch (Exception ex) when (ex is IOException || ex is InvalidDataException || ex is NotSupportedException)
				{
					Finish();
					Log.Write("debug", $"Campaign mission {info.Mission} could not play retail movie {file}: {ex.Message}");
				}
			});
			return true;
		}

		static string ResolveRetailMovieFile(string movie)
		{
			if (string.IsNullOrWhiteSpace(movie))
				return null;

			foreach (var candidate in new[]
			{
				movie + ".vqa",
				$"retailmovies01|{movie}.vqa",
				$"retailmovies02|{movie}.vqa",
				$"retailmoviesmd03|{movie}.vqa",
			})
				if (Game.ModData.DefaultFileSystem.TryOpen(candidate, out var stream))
				{
					stream.Dispose();
					return candidate;
				}

			return null;
		}

		void LockPlayerInput()
		{
			// Skirmish squad managers must not commandeer the map's cinematic actors.
			// Scripted campaign orders continue running while player input is locked.
			foreach (var bot in world.Players.Where(p => p != player)
				.SelectMany(p => p.PlayerActor.TraitsImplementing<ModularBot>()).Where(b => b.IsEnabled))
			{
				openingPausedBots.Add(bot);
				bot.IsEnabled = false;
			}
			Sync.RunUnsynced(world, () =>
			{
				if (world.OrderGenerator is LockedOrderGenerator)
					return;
				world.OrderGenerator = new LockedOrderGenerator();
				inputLocked = true;
			});
		}

		void UnlockPlayerInput()
		{
			foreach (var bot in openingPausedBots)
				bot.IsEnabled = true;
			openingPausedBots.Clear();
			Sync.RunUnsynced(world, () =>
			{
				if (!inputLocked)
					return;
				world.CancelInputMode();
				inputLocked = false;
			});
		}

		void EnsureAlliedFirstMissionPlayerAccess()
		{
			var tanya = world.Actors.FirstOrDefault(actor => IsLive(actor) &&
				actor.Info.Name.Equals("tany", StringComparison.OrdinalIgnoreCase));
			if (tanya == null)
			{
				if (!world.Map.Rules.Actors.ContainsKey("tany"))
					throw new InvalidDataException(
						$"Campaign mission {info.Mission} cannot provide the required Tanya actor.");

				var spawnCell = world.Map.FindTilesInCircle(player.HomeLocation, 4)
					.FirstOrDefault(world.Map.Contains);
				if (!world.Map.Contains(spawnCell))
					throw new InvalidDataException(
						$"Campaign mission {info.Mission} has no valid Tanya starting cell.");

				tanya = world.CreateActor(true, "tany", new TypeDictionary
				{
					new OwnerInit(player),
					new LocationInit(spawnCell),
					new FacingInit(WAngle.Zero),
				});
				Log.Write("debug", $"Campaign mission {info.Mission}: restored missing staged Tanya at {spawnCell}.");
			}
			else if (tanya.Owner != player)
				tanya.ChangeOwner(player);

			if (!IsPlayerControllableActor(tanya))
				throw new InvalidDataException(
					$"Campaign mission {info.Mission} staged Tanya is not selectable by the local player.");

			var mobile = tanya.Trait<Mobile>();
			var destination = WaypointCell(36) ?? player.HomeLocation;
			bool Land(CPos cell) => world.Map.Contains(cell) &&
				world.Map.GetTerrainInfo(cell).Type != "Water" && mobile.CanEnterCell(cell);
			var entry = world.Map.Contains(tanya.Location) && Land(tanya.Location) ? tanya.Location :
				world.Map.AllEdgeCells.Where(Land).OrderBy(cell => (cell - tanya.Location).LengthSquared)
				.Select(cell => (CPos?)cell).FirstOrDefault()
				?? throw new InvalidDataException("Tanya entry has no passable land boundary.");
			var route = TanyaLandEntry.FindPath(entry, destination, Land);
			tanyaEntryCell = route.Count > 0 ? route[0] : entry;
			enteringTanya = tanya;
			tanyaEntryActive = true;
			tanyaEntryDeadline = ticks + SecondsToTicks(15);
			LockPlayerInput();
			tanya.CancelActivity();
			if (!world.Map.Contains(tanya.Location))
			{
				// Stage just outside the land boundary, not at the remote retail spawn:
				// ReturnToCell is a straight entry animation, not terrain pathfinding.
				var staging = CVec.Directions.Select(step => entry + step)
					.Where(cell => world.Map.Tiles.Contains(cell) && !world.Map.Contains(cell) &&
						world.Map.GetTerrainInfo(cell).Type != "Water")
					.OrderBy(cell => (cell - tanya.Location).LengthSquared)
					.Select(cell => (CPos?)cell).FirstOrDefault() ?? entry;
				mobile.SetPosition(tanya, entry);
				mobile.SetCenterPosition(tanya, world.Map.CenterOfCell(staging));
				tanya.QueueActivity(mobile.ReturnToCell(tanya));
			}
			tanya.QueueActivity(mobile.MoveTo(check => (tanya.Location == tanyaEntryCell,
				TanyaLandEntry.FindPath(tanya.Location, tanyaEntryCell,
					cell => world.Map.Contains(cell) && world.Map.GetTerrainInfo(cell).Type != "Water" &&
						mobile.CanEnterCell(cell, check: check)))));
			RevealTanyaEntry();
			Sync.RunUnsynced(world, () => worldRenderer.Viewport.Center(world.Map.CenterOfCell(tanyaEntryCell)));
		}

		void RevealTanyaEntry()
		{
			var projected = world.Map.FindTilesInCircle(tanyaEntryCell, 6)
				.SelectMany(cell => world.Map.ProjectedCellsCovering(cell.ToMPos(world.Map)));
			player.Shroud.ExploreProjectedCells(projected);
		}

		void TickTanyaEntry()
		{
			if (!tanyaEntryActive)
				return;
			RevealTanyaEntry();
			if (!IsLive(enteringTanya))
			{
				FinishTanyaEntry();
				return;
			}

			var arrived = (enteringTanya.CenterPosition - world.Map.CenterOfCell(tanyaEntryCell)).HorizontalLength < 512;
			if (ticks >= tanyaEntryDeadline && !arrived)
			{
				// A blocked path must not leave the player permanently locked in the intro.
				var mobile = enteringTanya.Trait<Mobile>();
				var cell = enteringTanya.Location;
				enteringTanya.CancelActivity();
				mobile.SetPosition(enteringTanya, cell);
				tanyaEntryCell = cell;
				Log.Write("debug", "Tanya entry recovered from a blocked opening path.");
				arrived = true;
			}
			if (arrived)
				FinishTanyaEntry();
		}

		void FinishTanyaEntry()
		{
			var tanya = enteringTanya;
			if (IsLive(tanya))
			{
				tanya.CancelActivity();
				Sync.RunUnsynced(world, () =>
				{
					world.Selection.Combine(world, new[] { tanya }, false, true);
					worldRenderer.Viewport.Center(tanya.CenterPosition);
				});
			}
			tanyaEntryActive = false;
			UnlockPlayerInput();
			Log.Write("debug", $"Campaign Tanya entry handed off; tick={ticks}; cell={tanya?.Location}.");
		}

		void ITickRender.TickRender(WorldRenderer wr, Actor self)
		{
			if (Platform.IsIOS && CampaignMenuAutosave.Ready(world))
				Game.RunAfterTick(AutosaveCampaign);

			UpdateVeinRendering();
			UpdateCampaignHandoff(wr);
			if (scriptedCameraPan is { } pan)
			{
				var elapsed = Math.Clamp(world.WorldTick - pan.StartTick, 0, pan.Duration);
				Sync.RunUnsynced(world, () => wr.Viewport.Center(WPos.Lerp(pan.Start, pan.Target, (long)elapsed, pan.Duration)));
				if (elapsed == pan.Duration)
					scriptedCameraPan = null;
			}
			if (globalTimerTicks >= 0 && world.RenderPlayer == player)
			{
				var label = Ui.Root.GetOrNull<LabelWidget>("MISSION_TEXT");
				if (label != null && label != campaignTimerWidget)
				{
					campaignTimerWidget = label;
					label.GetText = () => CampaignTimerText;
				}
			}
			if (resolved || !tanyaEntryActive || world.RenderPlayer != player)
				return;
			Sync.RunUnsynced(world, () =>
			{
				wr.Viewport.Center(world.Map.CenterOfCell(tanyaEntryCell));
			});
		}

		void ResizeCampaignArea(Ra2MissionOperation action)
		{
			// Retail LocalSize uses half-height rows; match the importer's projection.
			var x = ParseInt(Parameter(action, 2));
			var y = ParseInt(Parameter(action, 3));
			var width = ParseInt(Parameter(action, 4));
			var height = ParseInt(Parameter(action, 5));
			if (x < 0 || y < 0 || width <= 0 || height <= 0 ||
				(long)x + width > world.Map.MapSize.X || 2L * (y + (long)height) > world.Map.MapSize.Y)
				throw new InvalidDataException("Campaign playable area is outside the imported map.");
			world.Map.SetBounds(new PPos(x, 2 * y), new PPos(x + width - 1, 2 * (y + height) - 1));
			if (worldRenderer != null)
				Sync.RunUnsynced(world, () => worldRenderer.Viewport.RefreshMapBounds());
			Log.Write("debug", $"Campaign playable area changed: {info.Mission}; bounds={world.Map.Bounds}.");
		}

		(WPos Start, WPos Target, int StartTick, int Duration)? scriptedCameraPan;

		void CenterCamera(int waypoint, int? speed = null)
		{
			// The first mission's retail camera track belongs to its replaced intro.
			// Once handed off, never steal the player's camera back for that track.
			if (Ra2MissionRuntimeSemantics.KeepPlayerInputAvailableDuringOpening(info.Mission))
				return;
			var cell = WaypointCell(waypoint);
			if (cell == null || worldRenderer == null)
				return;

			var target = world.Map.CenterOfCell(cell.Value);
			Sync.RunUnsynced(world, () =>
			{
				scriptedCameraPan = null;
				if (!speed.HasValue)
				{
					worldRenderer.Viewport.Center(target);
					return;
				}

				var start = worldRenderer.Viewport.CenterPosition;
				var distance = (target - start).HorizontalLength;
				// Convert the editor speed to world units per simulation tick.
				var step = Math.Clamp(speed.Value, 1, 100) * 128;
				var duration = Math.Max(1, (int)(((long)distance + step - 1) / step));
				scriptedCameraPan = (start, target, world.WorldTick, duration);
			});
		}

		void CreateRadarEvent(int type, int waypoint)
		{
			var cell = WaypointCell(waypoint);
			var radar = world.WorldActor.TraitOrDefault<RadarPings>();
			if (cell == null || radar == null)
				return;

			var color = type == 3 ? Color.Yellow : type is 4 or 5 ? Color.Red : Color.White;
			radar.Add(() => player == world.RenderPlayer, world.Map.CenterOfCell(cell.Value), color, RuntimeTicksPerSecond * 4);
		}

		void FlashTeam(string teamId, int duration)
		{
			if (!teams.TryGetValue(teamId, out var actors))
				return;

			var flashes = Math.Max(2, duration / 4);
			foreach (var actor in actors.Where(IsLive))
				world.Add(new FlashTarget(actor, Color.White, count: flashes, interval: 2));
		}

		void FlashCampaignBuildingType(Player owner, string retailType, int duration)
		{
			var type = Ra2ActorTypeCatalog.Normalize(retailType);
			if (owner == null || string.IsNullOrEmpty(type) || !world.Map.Rules.Actors.TryGetValue(type, out var definition) ||
				!definition.HasTraitInfo<BuildingInfo>())
				return;

			// FinalAlert2 action 131 targets this building type owned by the trigger's house.
			// Highlighting neither reveals shroud nor changes simulation state.
			var flashes = Math.Clamp(duration / 4, 2, 2250);
			foreach (var actor in world.Actors.Where(actor => IsLive(actor) && actor.Owner == owner && actor.Info.Name == type))
				world.Add(new FlashTarget(actor, Color.White, count: flashes, interval: 2));
		}

		void PlayRetailChronoScreen(int duration)
		{
			if (duration <= 0 || worldRenderer == null || Game.Renderer == null)
				return;

			Sync.RunUnsynced(world, () =>
			{
				scriptedChronoScreen ??= new ChronoshiftPostProcessEffect(new ChronoshiftPostProcessEffectInfo());
				scriptedChronoScreen.Enable(duration);
			});
		}

		PostProcessPassType IRenderPostProcessPass.Type => PostProcessPassType.AfterWorld;
		bool IRenderPostProcessPass.Enabled => ((IRenderPostProcessPass)scriptedChronoScreen)?.Enabled == true;
		void IRenderPostProcessPass.Draw(WorldRenderer wr) => ((IRenderPostProcessPass)scriptedChronoScreen)?.Draw(wr);
		void INotifyActorDisposing.Disposing(Actor self)
		{
			foreach (var cell in scriptedWaypointAudioLoops.Keys.Union(scriptedWaypointSounds.Keys).ToArray())
				StopRetailWaypointAudio(cell);

			veinRenderLayer?.Dispose();
			((INotifyActorDisposing)scriptedChronoScreen)?.Disposing(self);
		}

		float? RetailAmbientLightingLevel() =>
			(world.WorldActor.TraitOrDefault<MapScenarioLighting>() ?? importedCampaignLighting)?.Level ??
			world.WorldActor.TraitOrDefault<TerrainLighting>()?.GlobalIntensity;

		void ApplyRetailAmbientLighting(int opcode, string parameter)
		{
			if (!int.TryParse(parameter, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value))
				return;

			var lighting = world.WorldActor.TraitOrDefault<MapScenarioLighting>() ?? importedCampaignLighting;
			if (lighting == null)
			{
				// Older imported campaigns lack the lighting trait in their generated map YAML.
				var terrainLighting = world.WorldActor.TraitOrDefault<TerrainLighting>();
				if (terrainLighting == null)
					return;

				importedCampaignLighting = lighting = new MapScenarioLighting();
				lighting.Initialize(terrainLighting);
			}

			if (opcode == 73)
			{
				lighting.SetTarget(value);
				return;
			}

			var decoded = BitConverter.Int32BitsToSingle(value);
			if (!float.IsFinite(decoded) || decoded < 0 || decoded > 4)
				return;

			if (opcode == 71)
				lighting.SetStep(value);
			else
				lighting.SetRate(value);
		}

		void LaunchRetailNuke(Player owner, int waypoint)
		{
			var cell = WaypointCell(waypoint);
			if (cell == null || !world.Map.Rules.Actors.TryGetValue("namisl", out var silo) ||
				silo.TraitInfos<NukePowerInfo>().FirstOrDefault() is not { } nuke)
				return;

			world.AddFrameEndTask(w => w.Add(new NukeLaunch(owner, nuke.MissileImage, nuke.WeaponInfo,
				nuke.IsPlayerPalette ? nuke.MissilePalette + owner.InternalName : nuke.MissilePalette,
				nuke.MissileUp, nuke.MissileDown, WPos.Zero, w.Map.CenterOfCell(cell.Value),
				nuke.DetonationAltitude, nuke.RemoveMissileOnDetonation, nuke.FlightVelocity, nuke.MissileDelay,
				nuke.FlightDelay, true, nuke.TrailImage, nuke.TrailSequences, nuke.TrailPalette,
				nuke.TrailUsePlayerPalette, nuke.TrailDelay, nuke.TrailInterval)));
		}

		void ApplyScriptedIronCurtain(int waypoint)
		{
			var center = WaypointCell(waypoint);
			if (center == null || !world.Map.Rules.Actors.TryGetValue("nairon", out var building) ||
				building.TraitInfos<GrantExternalConditionPowerInfo>().FirstOrDefault() is not { } curtain)
				return;

			foreach (var target in world.Map.FindTilesInCircle(center.Value, 1)
				.SelectMany(cell => world.ActorMap.GetActorsAt(cell)).Distinct())
			{
				var condition = target.TraitsImplementing<ExternalCondition>()
					.FirstOrDefault(trait => trait.Info.Condition == curtain.Condition);
				if (condition?.CanGrantCondition(this) == true)
					condition.GrantCondition(target, this, curtain.Duration);
			}
		}

		void CreateCrate(string powerup, int waypoint)
		{
			if (WaypointCell(waypoint) is { } origin)
				PlaceScriptedCrate(powerup, origin);
		}

		bool ICratePlacementOverlay.HasOverlay(CPos cell) =>
			mutableVeinOverlays != null && mutableVeinOverlays.TryGetValue(cell, out var overlay) &&
			overlay.Kind != LegacyMapOverlayCompatibility.VeinBlockingOverlay;

		internal void PlaceScriptedCrate(string powerup, CPos origin, Actor ignoredActor = null)
		{
			var campaign = !info.MapScenario;
			var usedSlots = campaign ? campaignCrateSlotsUsed :
				world.WorldActor.TraitOrDefault<CrateSpawner>()?.UsedPlacementSlots ??
				world.ActorsHavingTrait<Crate>().Count(actor => actor.Trait<Crate>().UsesPlacementSlot);
			if (usedSlots >= RetailCrateSlotCapacity)
				return;

			var neutral = world.Players.FirstOrDefault(candidate => candidate.NonCombatant);
			if (neutral == null ||
				!world.Map.Rules.Actors.TryGetValue("crate", out var crate) ||
				CrateSpawner.FindRetailCrateCell(world, origin, crate.TraitInfoOrDefault<CrateInfo>(), ignoredActor) is not { } cell)
				return;

			// Retail validates the overlay after choosing the destination, so existing
			// overlays cancel placement instead of restarting the search.
			if (CrateSpawner.HasCratePlacementOverlay(world, cell) || ((ICratePlacementOverlay)this).HasOverlay(cell))
				return;

			// Retail placement leaves the default reward byte untouched for operand 20.
			// Other operands are stored as a byte; the collector randomizes bytes >= 19.
			var parsed = int.TryParse(powerup, NumberStyles.Integer, CultureInfo.InvariantCulture, out var operand);
			var rewardId = parsed && operand != 20 ? unchecked((byte)operand) : (byte)19;
			var reward = campaign && rewardId == 0
				? RetailCrateRewards.CampaignSpawnReward(missionIni, retailRulesIni, world.Map.GetTerrainInfo(cell).Type == "Water")
				: RetailCrateRewards.FromId(rewardId);

			var inits = new TypeDictionary
			{
				new OwnerInit(neutral),
				new LocationInit(cell),
			};

			if (!campaign)
				inits.Add(new CratePlacementSlotInit(true));

			// Retail only processes crate expiry in noncampaign games with random crates enabled.
			if (campaign || !world.LobbyInfo.GlobalSettings.OptionOrDefault("crates", true))
				inits.Add(new CrateDurationInit(0));

			if (reward != null)
				inits.Add(new CrateRewardTypeInit(reward));
			else if (!parsed)
				ReportPresentationFallback(108, $"crate-powerup={powerup}; cell={origin}");

			if (campaign && rewardId == 0 && reward == "cash")
			{
				var amount = RetailCrateRewards.CampaignCash(missionIni, retailRulesIni);
				if (amount != 0)
					inits.Add(new CrateCashAmountInit(amount));
			}

			world.CreateActor(true, "crate", inits);

			// Campaign pickup clears the overlay directly, leaving the placement record occupied.
			if (campaign)
				campaignCrateSlotsUsed++;
		}

		void CheerHouse(Player owner)
		{
			if (owner == null)
				return;

			foreach (var actor in world.Actors.Where(actor => IsLive(actor) && actor.Owner == owner &&
				actor.Info.HasTraitInfo<WithInfantryBodyInfo>()))
				world.Add(new FlashTarget(actor, owner.Color, count: 4, interval: 3));
		}

		void ReportPresentationFallback(int opcode, string detail)
		{
			if (reportedActionOpcodes.Add(opcode))
				Log.Write("debug", $"Campaign mission {info.Mission} preserved action {opcode} as a non-blocking presentation fallback ({detail}).");
		}

		void ValidateAlliedFirstMissionOpening()
		{
			if (resolved)
				throw new InvalidDataException("Campaign opening audit resolved the mission before control reached the player.");
			if (inputLocked)
				throw new InvalidDataException("Campaign opening audit input remained locked after the opening sequence.");
			if (!teams.TryGetValue("094F68EC", out var tanyaTeam) ||
				!tanyaTeam.Any(actor => IsLive(actor) &&
					actor.Info.Name.Equals("tany", StringComparison.OrdinalIgnoreCase)))
				throw new InvalidDataException("Campaign opening audit could not find the live staged Tanya in her scripted team.");

			var openingDreadnoughts = teams.TryGetValue("0A67F6CC", out var dreadnoughtTeam)
				? dreadnoughtTeam.Count(actor => actor != null &&
					actor.Info.Name.Equals("dred", StringComparison.OrdinalIgnoreCase))
				: 0;
			if (openingDreadnoughts != 4)
				throw new InvalidDataException(
					$"Campaign opening audit expected four opening dreadnought instances, but found {openingDreadnoughts}.");
			var liveDreadnoughts = dreadnoughtTeam.Count(actor => IsLive(actor) &&
				actor.Info.Name.Equals("dred", StringComparison.OrdinalIgnoreCase));
			if (liveDreadnoughts == 0)
				throw new InvalidDataException("Campaign opening audit lost every dreadnought before control reached the player.");

			openingAuditPassed = true;
			Log.Write("debug", $"Campaign opening audit passed: {info.Mission}; " +
				$"tick={ticks}; tanya={tanyaTeam.Count(IsLive)}; dreadnoughts={liveDreadnoughts}; input=unlocked.");
		}

		Player ResolveObjectiveAuditTargetOwner(Ra2CampaignCompletionRoute winningRoute)
		{
			foreach (var triggerKey in winningRoute.TriggerPath)
			{
				if (!source.Triggers.TryGetValue(triggerKey, out var trigger) ||
					!source.Events.TryGetValue(triggerKey, out var events))
					continue;

				foreach (var operation in events.Operations.Where(operation => operation.Opcode == 10))
				{
					var ownerReference = Ra2MissionEventSemantics.OwnerReference(
						operation.Opcode, trigger.House, Parameter(operation, 1));
					var owner = ResolvePlayer(ownerReference);
					if (owner != null)
						return owner;
				}
			}

			return null;
		}

		void DestroyAlliedFirstMissionObjectiveTargets()
		{
			var targets = world.Actors.Where(actor => IsLive(actor) &&
				actor.Owner == objectiveAuditTargetOwner && IsBuilding(actor) && !IsInsignificant(actor)).ToArray();
			if (targets.Length == 0)
				throw new InvalidDataException(
					$"Campaign objective audit found no live target buildings for {objectiveAuditTargetOwner.InternalName}.");

			objectiveAuditStartedAt = ticks;
			objectiveAuditTargetsDestroyed = true;
			foreach (var target in targets)
				target.Kill(world.WorldActor);

			Log.Write("debug", $"Campaign objective audit destroyed {targets.Length} target buildings " +
				$"for {objectiveAuditTargetOwner.InternalName}; waiting for the retail victory trigger.");
		}

		void EnableTrigger(TriggerState state)
		{
			state.Enabled = true;
			state.Destroyed = false;
			state.EnabledAt = ticks;
			state.RandomDelays?.Clear();
			if (Ra2MissionRuntimeSemantics.FastTrackAlliedFirstFortControlTransfer(
				info.Mission, state.Trigger.Key))
				state.EnabledAt -= SecondsToTicks(2);

			foreach (var production in producedActors) state.ConsumedProduction[production.Key] = production.Value;
		}

		void CreateTeam(string teamId, int? actionWaypoint, bool reinforce, Player ownerOverride = null)
		{
			if (!source.TeamTypes.TryGetValue(teamId, out var team) ||
				!source.TaskForces.TryGetValue(team.TaskForce, out var taskForce))
				return;

			if (info.MapScenario && reinforce)
			{
				var count = taskForce.Entries.Sum(entry => entry.Count);
				if (count < 1 || count > 128 || mapScenarioCreatedThisTick > 128 - count) return;
				var actorCount = world.Actors.Sum(a => 1 + (a.TraitOrDefault<Cargo>()?.Passengers.Count() ?? 0));
				var frozenMap = world.Map.Rules.Actors["world"].HasTraitInfo<LegacyMapCompatibilityInfo>();
				if (!(frozenMap ? LegacyMapAiSemantics.CanReinforce(actorCount, mapScenarioCreatedThisTick, count, world.Map.ActorDefinitions.Count()) :
					LegacyMapAiSemantics.CanReinforce(actorCount, mapScenarioCreatedThisTick, count))) return;
				mapScenarioCreatedThisTick += count;
			}
			var owner = ownerOverride ?? ResolvePlayer(team.House);
			var scriptHouse = ownerOverride ?? ResolveScriptHouse(team.House);
			if (owner == null)
				return;

			var actors = new List<Actor>();
			if (!reinforce)
			{
				foreach (var entry in taskForce.Entries)
				{
					var actorType = Ra2ActorTypeCatalog.Normalize(entry.ActorType);
					actors.AddRange(world.Actors.Where(actor => IsLive(actor) && actor.Owner == owner &&
						ScriptHouse(actor) == scriptHouse &&
						actor.Info.Name.Equals(actorType, StringComparison.OrdinalIgnoreCase) &&
						!teams.Values.Any(list => list.Contains(actor))).Take(entry.Count));
				}
			}

			var waypoint = actionWaypoint ?? (team.Waypoint >= 0 ? team.Waypoint : null);
			var spawnCell = WaypointCell(waypoint) ?? owner.HomeLocation;
			if (reinforce && team.Full)
				CreateFullTransportTeam(owner, taskForce, spawnCell, actors);

			foreach (var entry in taskForce.Entries)
			{
				var actorType = Ra2ActorTypeCatalog.Normalize(entry.ActorType);
				var missing = Math.Max(0, entry.Count - actors.Count(actor =>
					actor.Info.Name.Equals(actorType, StringComparison.OrdinalIgnoreCase)));
				if (!world.Map.Rules.Actors.ContainsKey(actorType))
					continue;

				for (var i = 0; i < missing; i++)
				{
					var cell = CampaignSpawnCell(actorType, spawnCell, allowDistant: !reinforce);
					var created = world.CreateActor(true, actorType, new TypeDictionary
					{
						new OwnerInit(owner),
						new LocationInit(cell),
						new FacingInit(WAngle.Zero),
					});
					actors.Add(created);
				}
			}

			if (ownerOverride == null && owner == player)
			{
				var house = ResolveScriptHouse(team.House);
				foreach (var actor in actors)
					if (!controlHouseOrigins.TryGetValue(actor, out _))
						RememberControlHouse(actor, house, actor.Generation);
			}

			if (!teams.TryGetValue(teamId, out var instances))
				teams.Add(teamId, instances = new List<Actor>());
			instances.AddRange(actors);
			var tagKey = missionIni.GetSection(teamId, true).GetValue("Tag", "");
			if (source.Tags.TryGetValue(tagKey, out var tag) && triggers.TryGetValue(tag.Trigger, out var tagged))
				foreach (var attachment in AttachedTriggerChain(tagged))
					foreach (var actor in actors)
						if (!attachment.Actors.Contains(actor)) attachment.Actors.Add(actor);
			StartTeamScript(teamId, team, actors);
			QueueCampaignHandoff(actors);
		}

		CPos CampaignSpawnCell(string actorType, CPos waypoint, bool allowDistant = false)
		{
			// Retail reinforcement waypoints can be outside the playable rectangle.
			// FirstOrDefault on an empty search silently placed these teams at (0,0).
			var mobile = world.Map.Rules.Actors[actorType].TraitInfoOrDefault<MobileInfo>();
			var physicalEntry = mobile?.LocomotorInfo.AllowOutsidePlayableBounds == true;
			var center = physicalEntry && world.Map.Tiles.Contains(waypoint) ? waypoint : world.Map.Clamp(waypoint);
			bool Usable(CPos cell) => (physicalEntry ? world.Map.Tiles.Contains(cell) : world.Map.Contains(cell)) && (mobile == null ||
				(mobile.CanEnterCell(world, null, cell) && mobile.CanStayInCell(world, cell) &&
				!world.ActorMap.GetActorsAt(cell).Any(a => a.Info.HasTraitInfo<MobileInfo>())));
			foreach (var cell in world.Map.FindTilesInCircle(center, 12, physicalEntry))
				if (Usable(cell))
					return cell;

			// Create Team can use a land-based house's home for missing naval units.
			// Search the finite map once, keeping deterministic nearest-cell ordering.
			// Explicit reinforcement entries retain their local spawn contract.
			if (allowDistant)
			{
				CPos? nearest = null;
				var distance = long.MaxValue;
				foreach (var cell in world.Map.AllCells)
				{
					var delta = cell - center;
					var candidateDistance = (long)delta.X * delta.X + (long)delta.Y * delta.Y;
					if (candidateDistance >= distance || !Usable(cell))
						continue;
					nearest = cell;
					distance = candidateDistance;
				}

				if (nearest.HasValue)
					return nearest.Value;
			}
			throw new InvalidDataException($"Campaign {info.Mission}: no usable reinforcement cell for {actorType} near {waypoint}.");
		}

		void ResolveCampaignOrder(Order order)
		{
			ClearSleepingMission(order.Subject);
			if (commandTrace && commandTraceCount < 128 && order.Subject.Info.Name == "tany")
			{
				commandTraceCount++;
				Log.Write("debug", $"Campaign scripted order trace: tick={world.WorldTick}; order={order.OrderString}; " +
					$"actor={order.Subject.ActorID}/{order.Subject.Info.Name}/{order.Subject.Owner.InternalName}; " +
					$"teams={string.Join(",", teamScripts.Where(s => s.Actors.Contains(order.Subject)).Select(s => s.TeamId))}.");
			}

			// Mission scripts already execute on the synchronized simulation thread.
			// Routing them through player input delays execution and rejects orders for
			// scripted houses without a lobby client (and drops them during replay).
			order.IsWorldScript = true;
			order.Subject.ResolveOrder(order);
		}

		void CreateFullTransportTeam(Player owner, Ra2MissionTaskForce taskForce, CPos spawnCell, List<Actor> actors)
		{
			var entries = taskForce.Entries.Select(e => (Type: Ra2ActorTypeCatalog.Normalize(e.ActorType), e.Count))
				.Where(e => world.Map.Rules.Actors.ContainsKey(e.Type)).ToArray();
			var remaining = entries.SelectMany(e => Enumerable.Repeat(e.Type, Math.Max(0, e.Count))).ToList();
			// Outer transports first, independent of TaskForce entry order. A loaded
			// carrier is never recursively inserted into another carrier.
			var carriers = entries.Where(e => world.Map.Rules.Actors[e.Type].HasTraitInfo<CargoInfo>())
				.OrderByDescending(e => world.Map.Rules.Actors[e.Type].TraitInfo<CargoInfo>().AllowEmptyTransports);
			foreach (var entry in carriers)
			{
				var cargoInfo = world.Map.Rules.Actors[entry.Type].TraitInfo<CargoInfo>();
				for (var i = 0; i < entry.Count; i++)
				{
					if (!remaining.Remove(entry.Type))
						continue; // This empty carrier was already loaded into an outer transport.
					var weights = remaining.Select(type => cargoInfo.CanAcceptPassenger(world.Map.Rules.Actors[type])
						? world.Map.Rules.Actors[type].TraitInfo<PassengerInfo>().Weight : 0).ToArray();
					var selected = LegacyMapTransportAllocation.SelectPassengers(weights, cargoInfo.MaxWeight);
					var cargo = selected.Select(index => remaining[index]).ToArray();
					var cell = CampaignSpawnCell(entry.Type, spawnCell);
					var transport = world.CreateActor(true, entry.Type, new TypeDictionary
					{
						new OwnerInit(owner), new LocationInit(cell), new FacingInit(WAngle.Zero), new CargoInit(cargoInfo, cargo),
					});
					actors.Add(transport);
					actors.AddRange(transport.Trait<Cargo>().Passengers);
					foreach (var index in selected.Reverse()) remaining.RemoveAt(index);
				}
			}
			// Unloaded or incompatible members are created by the normal missing-member loop.
		}

		void StartTeamScript(string teamId, Ra2MissionTeamType team, List<Actor> actors)
		{
			if (team.Group >= 0)
				foreach (var actor in actors)
					retailActorGroups[actor] = team.Group;

			foreach (var instance in departureTeams)
				instance.Members.ExceptWith(actors);
			HashSet<Actor> departureMembers = null;
			if (watchedDepartureTeams.Contains(teamId))
			{
				departureMembers = new HashSet<Actor>(actors);
				departureTeams.Add((teamId, departureMembers));
			}

			// The opening controller owns Tanya's entry and releases her directly to
			// the player. Do not replay the retail move/three-minute guard over orders.
			if (teamId == "094F68EC" && Ra2MissionRuntimeSemantics.KeepPlayerInputAvailableDuringOpening(info.Mission))
				return;
			if (!source.ScriptTypes.TryGetValue(team.Script, out var script))
				return;
			teamScripts.Add(new TeamScriptState(teamId, actors, script, departureMembers));
		}

		void TickTeamScripts()
		{
			foreach (var actor in retailActorGroups.Keys)
				if (actor.Disposed || actor.IsDead)
					retailActorGroups.Remove(actor);

			foreach (var actor in sleepingWakeupActors.Keys)
				if (actor.Disposed || actor.IsDead)
					sleepingWakeupActors.Remove(actor);

			var count = teamScripts.Count;
			if (count == 0)
				return;

			// Scripts can add or remove teams as they execute. Keep the tick's
			// original order and membership without allocating a new array each time.
			var snapshot = ArrayPool<TeamScriptState>.Shared.Rent(count);
			try
			{
				teamScripts.CopyTo(snapshot);
				for (var i = 0; i < count; i++)
				{
					TickTeamScript(snapshot[i]);
					if (resolved)
						break;
				}
			}
			finally
			{
				ArrayPool<TeamScriptState>.Shared.Return(snapshot, clearArray: true);
			}
		}

		void TickTeamScript(TeamScriptState state)
		{
			if (state.Actors.RemoveAll(actor => actor == null || actor.Disposed || actor.IsDead) != 0)
				state.InvalidateIronCurtainRally();

			if (state.Actors.Count == 0)
			{
				EndTeamScript(state);
				return;
			}

			if (state.IronCurtainRallyCell == null &&
				state.AnyStep(step => step.Opcode == 55))
				RefreshIronCurtainRally(state);

			if (ticks < state.ResumeAt)
				return;
			if (state.WaypointAttackTarget != null)
			{
				if (IsLive(state.WaypointAttackTarget) && state.WaypointAttackTarget.Owner == state.WaypointAttackOwner)
					return;

				state.WaypointAttackTarget = null;
				state.WaypointAttackOwner = null;
			}

			if (state.WaitForMembersInWorld)
			{
				if (!state.Actors.Any(IsLive))
					return;
				state.WaitForMembersInWorld = false;
			}

			if (state.WaitForIdle)
			{
				if (state.Actors.Any(actor => IsLive(actor) && !actor.IsIdle &&
					!(actor.CurrentActivity is FlyIdle && actor.CurrentActivity.NextActivity == null)))
					return;
				state.WaitForIdle = false;
			}

			if (state.ScoutVisitedHouses != null)
			{
				if (ScoutNextBase(state))
					return;
				state.ScoutVisitedHouses = null;
			}

			if (state.WaitForBioReactor)
			{
				if (!BoardTeamBioReactors(state))
					return;
				state.WaitForBioReactor = false;
			}

			if (state.WaitForTransportLoad)
			{
				if (state.Actors.Any(actor => IsLive(actor) && actor.Info.HasTraitInfo<PassengerInfo>()))
					return;
				state.WaitForTransportLoad = false;
			}

			if (state.WaitForFullTransports)
			{
				if (HasUnfilledTeamTransport(state))
					return;
				state.WaitForFullTransports = false;
			}

			for (var immediate = 0; immediate < MaxImmediateScriptSteps; immediate++)
			{
				if (state.Step < 0 || state.Step >= state.Script.Steps.Count)
				{
					EndTeamScript(state);
					return;
				}

				var step = state.Script.Steps[state.Step++];
				switch (step.Opcode)
				{
					case 0:
						OrderActorsToHuntQuarry(state.Actors, step.Argument, attackSelectedActor: true);
						WaitForTeamActivity(state);
						return;
					case 2:
						// Both retail executables leave this obsolete step incomplete.
						state.Step--;
						return;
					case 48:
						state.ScoutVisitedHouses = new HashSet<Player>();
						if (ScoutNextBase(state))
							return;
						state.ScoutVisitedHouses = null;
						continue;
					case 1:
					case 3:
						OrderTeamToWaypoint(state, step.Argument, step.Opcode == 1 ? "AttackMove" : "Move");
						return;
					case 4:
						OrderTeamToCell(state, ScriptDestinationCell(step.Argument), "Move");
						return;
					case 15:
						if (WaypointCell(step.Argument) is not { } attackCell || !world.Map.Contains(attackCell))
							continue;

						if (!AttackWaypointOccupant(state, attackCell))
							state.Step--;
						return;
					case 5:
						state.ResumeAt = ticks + Math.Max(1,
							Ra2MissionRuntimeSemantics.GuardDurationTicks(step.Argument, RuntimeTicksPerSecond));
						return;
					case 6:
						state.Step = Ra2MissionRuntimeSemantics.ScriptLineIndex(step.Argument);
						continue;
					case 7:
					case 23:
						if (info.MapScenario)
							ResolveScenarioOutcome(player, victory: step.Opcode == 7);
						else if (step.Opcode == 7)
							CompleteMission();
						else
							FailMission();
						// Retail completes the current step even if the outcome is still pending.
						return;
					case 8:
						UnloadTeam(state, step.Argument);
						return;
					case 9:
						DeployTeam(state);
						return;
					case 10:
						FollowNearestFriendly(state);
						return;
					case 11:
						ApplyAssignedMission(state, step.Argument);
						return;
					case 12:
						globals.Add(step.Argument);
						continue;
					case 13:
						foreach (var actor in state.Actors.Where(IsLive))
							foreach (var body in actor.TraitsImplementing<WithInfantryBody>())
								body.PlayScriptedIdleAnimation(actor);
						continue;
					case 14:
						LoadTeamTransport(state);
						return;
					case 16:
						OrderTeamToWaypoint(state, step.Argument, "AttackMove");
						return;
					case 17:
						var nextScript = LegacyMapAiSource.SwitchTarget(missionIni, step.Opcode, step.Argument);
						if (source.ScriptTypes.TryGetValue(nextScript, out var replacement))
						{
							state.Script = replacement;
							state.Step = 0;
							state.ResumeAt = ticks + 1;
							return;
						}
						continue;
					case 18:
						var nextTeam = LegacyMapAiSource.SwitchTarget(missionIni, step.Opcode, step.Argument);
						if (source.TeamTypes.TryGetValue(nextTeam, out var replacementTeam))
						{
							EndTeamScript(state);
							foreach (var actor in state.Actors)
								retailActorGroups.Remove(actor);
							StartTeamScript(replacementTeam.Key, replacementTeam, state.Actors);
							return;
						}
						continue;
					case 19:
					case 41:
						foreach (var actor in state.Actors.Where(IsLive))
						foreach (var panic in actor.TraitsImplementing<IControlPanic>())
							if (step.Opcode == 19) panic.Panic();
							else panic.Calm();
						continue;
					case 21:
						IssueActorsOrder(state.Actors, "Scatter", false);
						WaitForTeamActivity(state);
						return;
					case 22:
						RetreatTeamIntoShroud(state);
						return;
					case 20:
						ChangeTeamOwner(state.Actors,
							ResolvePlayer(step.Argument.ToString(CultureInfo.InvariantCulture)));
						continue;
					case 24:
						var speech = Ra2MissionAudioCatalog.SpeechEventAt(retailEvaIni, step.Argument);
						if (!string.IsNullOrWhiteSpace(speech))
							PlayRetailSpeech(speech);
						else if (reportedScriptOpcodes.Add(step.Opcode))
							Log.Write("debug", $"Campaign mission {info.Mission} could not resolve team speech index {step.Argument}.");
						continue;
					case 26:
						// FinalAlert stores the movie's registration position, not its INI key.
						var movie = step.Argument >= 0
							? retailArtIni?.GetSection("Movies", true).ElementAtOrDefault(step.Argument).Value
							: null;
						if (!TryPlayRetailMovie(movie, paused: false) && reportedScriptOpcodes.Add(step.Opcode))
							Log.Write("debug", $"Campaign mission {info.Mission} could not play team movie index {step.Argument}.");
						continue;
					case 27:
						var theme = step.Argument.ToString(CultureInfo.InvariantCulture);
						if (!TryPlayRetailTheme(theme) && reportedScriptOpcodes.Add(step.Opcode))
							Log.Write("debug", $"Campaign mission {info.Mission} could not play team music theme {theme}.");
						continue;
					case 25:
						var sound = Ra2MissionAudioCatalog.SoundEventAt(retailSoundIni, step.Argument);
						if (sound != null)
							PlayRetailAudio(sound, null);
						else if (reportedScriptOpcodes.Add(step.Opcode))
							Log.Write("debug", $"Campaign mission {info.Mission} could not resolve team sound index {step.Argument}.");
						continue;
					case 28:
						if (world.WorldActor.TraitOrDefault<IResourceLayer>() is { } resources)
							foreach (var actor in state.Actors.Where(HasLocation))
								resources.ClearResources(actor.Location);
						continue;
					case 29:
						var producingHouse = state.Actors[0].Owner;
						StartBaseConstruction(producingHouse);
						EnsureHouseCanAct(producingHouse);
						continue;
					case 30:
						var sellingHouse = state.Actors[0].Owner;
						IssueHouseOrder(sellingHouse, "Sell", buildingsOnly: true);
						OrderHouseToHunt(sellingHouse);
						continue;
					case 34:
						// Retail Center Focus targets this team, not a building type.
						// Camera presentation must never issue movement orders or delay its script.
						if (worldRenderer != null && !info.MapScenario && world.RenderPlayer == player)
							Sync.RunUnsynced(world, () => worldRenderer.Viewport.Center(state.Actors.Where(IsLive)));
						continue;
					case 35:
						state.Actors[0].Owner.Shroud.ResetExploration();
						continue;
					case 36:
						state.Actors[0].Owner.Shroud.ExploreAll();
						continue;
					case 31:
						foreach (var actor in state.Actors.Where(IsLive).ToArray()) actor.Kill(actor);
						EndTeamScript(state);
						return;
					case 32:
						StartScenarioIonStorm(null, step.Argument);
						state.ResumeAt = ticks + 1;
						return;
					case 33:
						StopActiveCampaignStorms();
						state.ResumeAt = ticks + 1;
						return;
					case 38: globals.Remove(step.Argument); continue;
					case 40: locals.Remove(step.Argument); continue;
					case 37:
						DeleteTeamMembers(state);
						return;
					case 39:
						locals.Add(step.Argument);
						continue;
					case 42:
						var desiredFacing = WAngle.FromFacing((step.Argument & 7) * 32);
						foreach (var actor in state.Actors.Where(IsLive))
							if (actor.TraitOrDefault<IFacing>() is { } facing && facing.Facing != desiredFacing)
								actor.QueueActivity(false, new Turn(actor, desiredFacing));
						WaitForTeamActivity(state);
						return;
					case 43:
						state.WaitForFullTransports = HasUnfilledTeamTransport(state);
						if (state.WaitForFullTransports)
							return;
						continue;
					case 44:
					case 45:
						SetTeamTruckAppearance(state, step.Opcode == 44 ? "trucka" : "truckb");
						continue;
					case 46:
					case 47:
						OrderTeamToStructure(state, step.Argument, step.Opcode == 46 ? "Attack" : "Move");
						return;
					case 49:
						state.Succeeded = true;
						state.ResumeAt = ticks + 1;
						return;
					case 50:
						foreach (var actor in state.Actors.Where(IsLive))
							world.Add(new FlashTarget(actor, Color.White,
								count: Math.Max(2, step.Argument / 4), interval: 2));
						continue;
					case 51:
						var animationName = LegacyMapPresentation.AnimationName(retailRulesIni, step.Argument.ToString(CultureInfo.InvariantCulture), missionIni);
						if (LegacyMapPresentation.AnimationSequence(world.Map.Sequences, animationName) is { } animation)
							foreach (var actor in state.Actors.Where(HasLocation))
								world.Add(new SpriteEffect(actor, world, animation.Image, animation.Sequence, "effect"));
						continue;
					case 52:
						SetTalkBubble(state.Actors.LastOrDefault(HasLocation), step.Argument);
						return;
					case 53:
					case 54:
						RegroupTeam(state);
						return;
					case 55:
						if (WaitForTeamIronCurtain(state))
						{
							state.Step--;
							return;
						}

						continue;
					case 56:
					case 57:
						if (ChronoshiftTeam(state, step))
						{
							// Let the queued teleport complete before the next attack replaces it.
							WaitForTeamActivity(state);
							return;
						}

						continue;
					case 62:
						state.WaitForBioReactor = true;
						BoardTeamBioReactors(state);
						return;
					case 60:
						OrderTeamIntoGrinders(state);
						continue;
					case 61:
						OrderTeamIntoTankBunkers(state);
						return;
					case 63:
						OrderTeamIntoGarrisons(state, owned: true);
						state.ResumeAt = ticks + 1;
						return;
					case 64:
						OrderTeamIntoGarrisons(state, owned: false);
						WaitForTeamActivity(state);
						return;
					case 59:
						OrderTeamToWaypointBuilding(state, step.Argument);
						return;
					case 58:
						OrderTeamToFriendlyStructure(state, step.Argument);
						return;
					default:
						if (reportedScriptOpcodes.Add(step.Opcode))
							Log.Write("debug", $"Campaign mission {info.Mission} has no team-script adapter for opcode {step.Opcode}.");
						continue;
				}
			}

			if (reportedImmediateScriptLoops.Add(state.TeamId))
				Log.Write("debug", $"Campaign mission {info.Mission} yielded a zero-delay script loop in {state.TeamId}; further identical warnings suppressed.");
			state.ResumeAt = ticks + 1;
		}

		void DeployTeam(TeamScriptState state)
		{
			foreach (var actor in state.Actors.Where(IsLive))
				foreach (var deploy in actor.TraitsImplementing<IIssueDeployOrder>())
					if (deploy.CanIssueDeployOrder(actor, false))
					{
						var order = deploy.IssueDeployOrder(actor, false);
						if (order != null)
							ResolveCampaignOrder(order);
						break;
					}

			WaitForTeamActivity(state);
		}

		static bool HasUnfilledTeamTransport(TeamScriptState state)
		{
			foreach (var actor in state.Actors)
				if (IsLive(actor) && actor.TraitOrDefault<Cargo>() is { IsTraitDisabled: false } cargo &&
					cargo.Passengers.Sum(passenger => (long)passenger.Info.TraitInfo<PassengerInfo>().Weight) < cargo.Info.MaxWeight)
					return true;

			return false;
		}

		void LoadTeamTransport(TeamScriptState state)
		{
			var transports = state.Actors.Where(actor => IsLive(actor) &&
				actor.TraitOrDefault<Cargo>() != null).ToArray();
			foreach (var passengerActor in state.Actors.Where(actor => IsLive(actor) &&
				actor.TraitOrDefault<Passenger>() != null))
			{
				var passenger = passengerActor.Trait<Passenger>();
				var transport = transports.FirstOrDefault(candidate =>
				{
					var cargo = candidate.Trait<Cargo>();
					return !cargo.IsTraitDisabled && cargo.Info.Types.Contains(passenger.Info.CargoType) &&
						cargo.HasSpace(passenger.Info.Weight);
				});
				if (transport != null)
					ResolveCampaignOrder(new Order("EnterTransport", passengerActor, Target.FromActor(transport), false));
			}

			state.ResumeAt = ticks + 1;
			state.WaitForTransportLoad = true;
		}

		// Retail script 62: enter the nearest own infantry-absorbing power plant.
		// Keep the step pending until real Cargo boarding completes. Re-evaluate
		// idle infantry after a reactor fills or disappears; never teleport/load it.
		bool BoardTeamBioReactors(TeamScriptState state)
		{
			var remaining = state.Actors.Where(actor => IsLive(actor) &&
				actor.TraitOrDefault<Passenger>() != null).ToArray();
			if (remaining.Length == 0)
				return true;

			var reactors = world.Actors.Where(actor => IsLive(actor) && IsBuilding(actor) &&
				actor.TraitOrDefault<Cargo>() != null && IsRetailBioReactor(actor.Info.Name)).ToArray();
			foreach (var actor in remaining.Where(actor => actor.IsIdle))
			{
				var target = reactors.Where(candidate => candidate.Owner == actor.Owner && candidate.Trait<Cargo>().CanLoad(actor))
					.OrderBy(candidate => (candidate.CenterPosition - actor.CenterPosition).HorizontalLengthSquared)
					.ThenBy(candidate => candidate.ActorID).FirstOrDefault();
				if (target != null)
					ResolveCampaignOrder(new Order("EnterTransport", actor, Target.FromActor(target), false));
			}

			state.ResumeAt = ticks + RuntimeTicksPerSecond;
			return false;
		}

		bool IsRetailBioReactor(string actorType)
		{
			var rules = retailRulesIni?.GetSection(actorType, true);
			var mapRules = missionIni.GetSection(actorType, true);
			var absorb = mapRules.GetValue("InfantryAbsorb", rules?.GetValue("InfantryAbsorb", "no") ?? "no");
			var extraPower = mapRules.GetValue("ExtraPower", rules?.GetValue("ExtraPower", "0") ?? "0");
			return (absorb.Equals("yes", StringComparison.OrdinalIgnoreCase) ||
				absorb.Equals("true", StringComparison.OrdinalIgnoreCase)) && ParseInt(extraPower) > 0;
		}

		void OrderTeamIntoGrinders(TeamScriptState state)
		{
			var grinders = world.Actors.Where(actor => IsLive(actor) &&
				actor.TraitOrDefault<AcceptsDeliveredCash>() is { IsTraitDisabled: false } receiver &&
				receiver.Info.ValidTypes.Contains("Recycling")).ToArray();
			foreach (var actor in state.Actors.Where(HasLocation))
			{
				var order = actor.TraitsImplementing<IIssueOrder>().SelectMany(trait => trait.Orders)
					.FirstOrDefault(targeter => targeter.OrderID == "DeliverCash");
				if (order == null)
					continue;

				foreach (var grinder in grinders.OrderBy(candidate =>
					(candidate.CenterPosition - actor.CenterPosition).HorizontalLengthSquared).ThenBy(candidate => candidate.ActorID))
				{
					var target = Target.FromActor(grinder);
					var modifiers = TargetModifiers.None;
					var cursor = "";
					if (!order.CanTarget(actor, target, ref modifiers, ref cursor))
						continue;

					ResolveCampaignOrder(new Order("DeliverCash", actor, target, false));
					break;
				}
			}
		}

		void RegroupTeam(TeamScriptState state)
		{
			var leader = state.Actors.FirstOrDefault(HasLocation);
			if (leader != null)
				foreach (var actor in state.Actors.Where(actor => HasLocation(actor) && actor != leader))
					ResolveCampaignOrder(new Order("Move", actor, Target.FromCell(world, leader.Location), false));
			WaitForTeamActivity(state);
		}

		void FollowNearestFriendly(TeamScriptState state)
		{
			var leader = state.Actors.FirstOrDefault(HasLocation);
			if (leader == null)
				return;

			var target = world.Actors.Where(actor => HasLocation(actor) && !state.Actors.Contains(actor) &&
				leader.Owner.RelationshipWith(actor.Owner) != PlayerRelationship.Enemy)
				.OrderBy(actor => (actor.Location - leader.Location).LengthSquared).FirstOrDefault();
			if (target != null)
				foreach (var actor in state.Actors.Where(HasLocation))
					ResolveCampaignOrder(new Order("Move", actor, Target.FromCell(world, target.Location), false));
			WaitForTeamActivity(state);
		}

		void RetreatTeamIntoShroud(TeamScriptState state)
		{
			var pathFinder = world.WorldActor.Trait<IPathFinder>();
			foreach (var actor in state.Actors.Where(HasLocation))
			{
				if (actor.Owner.Shroud.Disabled)
					continue;

				var mobile = actor.TraitOrDefault<Mobile>();
				if (mobile == null && actor.TraitOrDefault<Aircraft>() == null)
					continue;

				foreach (var cell in world.Map.FindTilesInCircle(actor.Location, 32))
				{
					if (actor.Owner.Shroud.IsExplored(cell) || cell == actor.Location)
						continue;

					if (mobile != null && (!mobile.CanStayInCell(cell) ||
						!mobile.CanEnterCell(cell, check: BlockedByActor.Immovable) ||
						!pathFinder.PathMightExistForLocomotorBlockedByImmovable(mobile.Locomotor, actor.Location, cell)))
						continue;

					ResolveCampaignOrder(new Order("Move", actor, Target.FromCell(world, cell), false));
					break;
				}
			}

			WaitForTeamActivity(state);
		}

		bool ScoutNextBase(TeamScriptState state)
		{
			var members = state.Actors.Where(actor => HasLocation(actor) &&
				(actor.Info.HasTraitInfo<MobileInfo>() || actor.Info.HasTraitInfo<AircraftInfo>())).ToArray();
			if (members.Length == 0)
				return false;

			var leader = members[0];
			var house = leader.Owner;
			var pathFinder = world.WorldActor.Trait<IPathFinder>();
			var bases = world.Actors.Where(actor => HasLocation(actor) && IsBuilding(actor) &&
				house.RelationshipWith(actor.Owner) == PlayerRelationship.Enemy &&
				!state.ScoutVisitedHouses.Contains(actor.Owner))
				.GroupBy(actor => actor.Owner)
				.Where(buildings => buildings.All(building => !house.Shroud.IsExplored(building.Location)))
				.SelectMany(buildings => buildings)
				.OrderBy(building => (building.Location - leader.Location).LengthSquared)
				.ThenBy(building => building.ActorID);

			foreach (var building in bases)
			{
				var cells = world.Map.FindTilesInCircle(building.Location, 3).ToArray();
				var ordered = false;
				foreach (var member in members)
				{
					var mobile = member.TraitOrDefault<Mobile>();
					foreach (var cell in cells)
					{
						if (mobile != null && (!mobile.CanStayInCell(cell) ||
							!mobile.CanEnterCell(cell, check: BlockedByActor.Immovable) ||
							!pathFinder.PathMightExistForLocomotorBlockedByImmovable(mobile.Locomotor, member.Location, cell)))
							continue;

						ResolveCampaignOrder(new Order("Move", member, Target.FromCell(world, cell), false));
						ordered = true;
						break;
					}
				}

				if (ordered)
				{
					state.ScoutVisitedHouses.Add(building.Owner);
					WaitForTeamActivity(state);
					return true;
				}
			}

			return false;
		}

		void OrderTeamToWaypoint(TeamScriptState state, int waypoint, string order)
		{
			OrderTeamToCell(state, WaypointCell(waypoint), order);
		}

		CPos? ScriptDestinationCell(int encoded)
		{
			if (encoded < 0 || retailMapSize.X <= 0 || retailMapSize.Y <= 0)
				return null;

			var raw = Ra2MissionMapCoordinates.DecodeScriptCell(encoded);
			var mapPosition = Ra2MissionMapCoordinates.ToMapPosition(raw.X, raw.Y, retailMapSize);
			return world.Map.Tiles.Contains(mapPosition) ? mapPosition.ToCPos(world.Map) : (CPos?)null;
		}

		void OrderTeamToCell(TeamScriptState state, CPos? destination, string order)
		{
			if (destination != null)
				foreach (var actor in state.Actors.Where(IsLive))
					ResolveCampaignOrder(new Order(order, actor, Target.FromCell(world, destination.Value), false));
			WaitForTeamActivity(state);
		}

		void ApplyAssignedMission(TeamScriptState state, int mission)
		{
			// YR refreshes the rally on entering this instruction. RA2 uses the existing rally.
			if (info.RetailExpansion)
				RefreshIronCurtainRally(state);

			if (mission == 15)
				OrderActorsToHunt(state.Actors);
			else if (mission == 16)
				IssueActorsOrder(state.Actors, "Unload", false);
			else
				IssueActorsOrder(state.Actors, "Stop", false);

			if (mission is 0 or 23)
				foreach (var actor in state.Actors.Where(IsLive))
					PutActorToSleep(actor, mission == 0 ? DormantMission.Sleep : DormantMission.Harmless);

			WaitForTeamActivity(state);
		}

		void UnloadTeam(TeamScriptState state, int behavior)
		{
			var transports = state.Actors.Where(actor => IsLive(actor) &&
				actor.Info.HasTraitInfo<CargoInfo>()).ToArray();
			IssueActorsOrder(transports, "Unload", false);
			var detached = state.Actors.RemoveAll(actor =>
			{
				var isTransport = actor.Info.HasTraitInfo<CargoInfo>();
				var detach = isTransport ? (behavior & 2) != 0 : (behavior & 1) != 0;
				if (detach)
					state.DepartureMembers?.Remove(actor);
				return detach;
			});
			if (detached != 0)
				state.InvalidateIronCurtainRally();

			state.ResumeAt = ticks + 1;
			state.WaitForMembersInWorld = behavior is 2;
			state.WaitForIdle = true;
		}

		void SetTeamTruckAppearance(TeamScriptState state, string truckType)
		{
			if (!world.Map.Rules.Actors.TryGetValue(truckType, out var target) ||
				target.TraitInfoOrDefault<WithVoxelBodyInfo>() is not { } body ||
				target.TraitInfoOrDefault<RenderVoxelsInfo>() is not { } render)
				return;

			foreach (var actor in state.Actors.Where(IsLive))
				if (actor.Info.Name is "trucka" or "truckb")
					actor.TraitOrDefault<WithVoxelBody>()?.SetBodySequence(render.Image ?? target.Name, body.Sequence);
		}

		void ChangeTeamOwner(IEnumerable<Actor> actors, Player owner)
		{
			if (owner == null)
				return;
			foreach (var actor in actors.Where(IsLive))
				actor.ChangeOwner(owner);
		}

		void DeleteTeamMembers(TeamScriptState state)
		{
			foreach (var actor in state.Actors.Where(IsLive).ToArray())
				world.AddFrameEndTask(_ => actor.Dispose());
			EndTeamScript(state);
		}

		void OrderTeamToStructure(TeamScriptState state, int selector, string order)
		{
			if (TryGetStructure(selector, state.Actors, friendly: false, out var target))
				foreach (var actor in state.Actors.Where(IsLive))
					ResolveCampaignOrder(new Order(order, actor, Target.FromActor(target), false));
			WaitForTeamActivity(state);
		}

		void OrderTeamIntoGarrisons(TeamScriptState state, bool owned)
		{
			// EnterGarrison reserves on its first activity tick, after this batch.
			// Account for issued orders locally without taking engine reservations early.
			var assignedWeight = new Dictionary<Actor, int>();
			foreach (var actor in state.Actors.Where(IsLive))
			{
				var passenger = actor.TraitOrDefault<Garrisoner>();
				if (passenger == null) continue;
				foreach (var building in world.Actors.Where(a => IsLive(a) && IsBuilding(a) &&
					(owned ? a.Owner == actor.Owner : a.Owner.NonCombatant))
					.OrderBy(a => (a.CenterPosition - actor.CenterPosition).LengthSquared).ThenBy(a => a.ActorID))
				{
					assignedWeight.TryGetValue(building, out var plannedWeight);
					if (owned && building.Info.Name == "nabnkr" &&
						actor.TraitOrDefault<Passenger>() is { } infantry &&
						building.TraitOrDefault<Cargo>() is { } cargo &&
						cargo.CanLoad(actor) && cargo.HasSpace(plannedWeight + infantry.Info.Weight))
					{
						ResolveCampaignOrder(new Order("EnterTransport", actor, Target.FromActor(building), false));
						assignedWeight[building] = plannedWeight + infantry.Info.Weight;
						break;
					}

					var garrison = building.TraitOrDefault<Garrisonable>();
					if (garrison == null || garrison.IsTraitDisabled || garrison.IsTraitPaused ||
						!garrison.HasSpace(plannedWeight + passenger.Info.Weight)) continue;
					var issuer = (IIssueOrder)passenger;
					var target = Target.FromActor(building);
					var accepted = false;
					foreach (var targeter in issuer.Orders)
					{
						var modifiers = TargetModifiers.None;
						string cursor = null;
						if (!targeter.CanTarget(actor, target, ref modifiers, ref cursor)) continue;
						var order = issuer.IssueOrder(actor, targeter, target, false);
						if (order == null) continue;
						ResolveCampaignOrder(order);
						assignedWeight[building] = plannedWeight + passenger.Info.Weight;
						accepted = true;
						break;
					}
					if (accepted) break;
				}
			}
		}

		void OrderTeamIntoTankBunkers(TeamScriptState state)
		{
			var bunkers = world.Actors.Where(a => HasLocation(a) && a.Info.Name == "natbnk" &&
				a.TraitOrDefault<Cargo>() != null).ToArray();
			var assignedWeight = new Dictionary<Actor, int>();
			foreach (var actor in state.Actors.Where(HasLocation))
			{
				var passenger = actor.TraitOrDefault<Passenger>();
				if (passenger == null)
					continue;

				foreach (var bunker in bunkers.Where(a => a.Owner == actor.Owner)
					.OrderBy(a => (a.CenterPosition - actor.CenterPosition).HorizontalLengthSquared).ThenBy(a => a.ActorID))
				{
					var cargo = bunker.Trait<Cargo>();
					assignedWeight.TryGetValue(bunker, out var plannedWeight);
					if (!cargo.CanLoad(actor) || !cargo.HasSpace(plannedWeight + passenger.Info.Weight))
						continue;

					ResolveCampaignOrder(new Order("EnterTransport", actor, Target.FromActor(bunker), false));
					assignedWeight[bunker] = plannedWeight + passenger.Info.Weight;
					break;
				}
			}

			WaitForTeamActivity(state);
		}

		bool AttackWaypointOccupant(TeamScriptState state, CPos cell)
		{
			// Retail queries the ground chain using the cell's local origin (0, 0).
			var origin = world.Map.CenterOfCell(cell) - (world.Map.Grid.Type == MapGridType.Rectangular
				? new WVec(512, 512, 0) : new WVec(0, 724, 0));
			var occupant = world.ActorMap.GetActorsAt(cell)
				.Where(a => IsLive(a) && !state.Actors.Contains(a) && a.TraitOrDefault<Aircraft>() is not { AtLandAltitude: false })
				.Select(a => (Actor: a, Aircraft: a.Info.HasTraitInfo<AircraftInfo>(), Terrain: a.Info.HasTraitInfo<RetailTerrainObjectInfo>()))
				// Aircraft and fallback terrain use the first match in occupancy order.
				.OrderByDescending(candidate => candidate.Aircraft)
				.ThenBy(candidate => candidate.Terrain)
				.ThenBy(candidate => candidate.Aircraft || candidate.Terrain
					? 0 : (candidate.Actor.CenterPosition - origin).HorizontalLengthSquared)
				.Select(candidate => candidate.Actor)
				.FirstOrDefault();
			if (occupant == null)
				return false;

			state.WaypointAttackTarget = occupant;
			state.WaypointAttackOwner = occupant.Owner;
			var target = Target.FromActor(occupant);
			var capturable = occupant.TraitOrDefault<CaptureManager>();
			foreach (var member in state.Actors.Where(IsLive))
			{
				if (capturable != null && member.TraitOrDefault<CaptureManager>()?.CanTarget(capturable) == true)
					ResolveCampaignOrder(new Order("CaptureActor", member, target, false));
				else if (member.TraitsImplementing<AttackBase>().Any(a => a.HasAnyValidWeapons(target)))
				{
					var approach = member.TraitOrDefault<Mobile>() != null && !occupant.CanBeViewedByPlayer(member.Owner);
					if (approach)
						ResolveCampaignOrder(new Order("Move", member, Target.FromCell(world, cell), false));
					ResolveCampaignOrder(new Order("Attack", member, target, approach));
				}
			}

			return true;
		}

		void OrderTeamToWaypointBuilding(TeamScriptState state, int waypoint)
		{
			var cell = WaypointCell(waypoint);
			var building = cell.HasValue ? world.Actors.Where(IsLive).OrderBy(a => a.ActorID)
				.FirstOrDefault(a => a.TraitOrDefault<Building>() is { } footprint &&
					footprint.OccupiedCells().Any(c => c.Item1 == cell.Value)) : null;
			if (building != null)
				foreach (var actor in state.Actors.Where(IsLive))
				{
					var target = Target.FromActor(building);
					Order accepted = null;
					// Bridge huts accept demolition orders. The retail SEAL bridge team
					// uses this same waypoint-building action for its demolition target.
					var orderIds = building.TraitOrDefault<BridgeHut>() != null
						? new[] { "C4", "Attack" }
						: new[] { "EnterGarrison", "Attack" };
					foreach (var orderId in orderIds)
					{
						// CanTarget intentionally accepts the blocked cursor for UI feedback.
						// Scripts need an executable entry before preferring it to attack.
						if (orderId == "EnterGarrison")
						{
							var passenger = actor.TraitOrDefault<Garrisoner>();
							var garrison = building.TraitOrDefault<Garrisonable>();
							if (passenger == null || garrison == null || garrison.IsTraitDisabled ||
								garrison.IsTraitPaused || !garrison.HasSpace(passenger.Info.Weight)) continue;
						}

						foreach (var issuer in actor.TraitsImplementing<IIssueOrder>())
						{
							foreach (var targeter in issuer.Orders.Where(o => o.OrderID == orderId))
							{
								var modifiers = orderId == "Attack" ? TargetModifiers.ForceAttack : TargetModifiers.None;
								string cursor = null;
								if (!targeter.CanTarget(actor, target, ref modifiers, ref cursor)) continue;
								accepted = issuer.IssueOrder(actor, targeter, target, false);
								if (accepted != null) break;
							}
							if (accepted != null) break;
						}
						if (accepted != null) break;
					}
					if (accepted != null)
					{
						if (state.TeamId == "093AD32C" && BrainWashTraceEnabled())
							TraceExpansionMilestone($"bridge-script-order={accepted.OrderString}; actor={actor.ActorID}/{actor.Info.Name}; target={building.ActorID}/{building.Info.Name}");
						ResolveCampaignOrder(accepted);
					}
				}
			WaitForTeamActivity(state);
		}

		void OrderTeamToFriendlyStructure(TeamScriptState state, int selector)
		{
			if (TryGetStructure(selector, state.Actors, friendly: true, out var target))
				foreach (var actor in state.Actors.Where(IsLive))
					ResolveCampaignOrder(new Order("Move", actor, Target.FromActor(target), false));
			WaitForTeamActivity(state);
		}

		void WaitForTeamActivity(TeamScriptState state)
		{
			state.ResumeAt = ticks + 1;
			state.WaitForIdle = true;
		}

		void IssueActorsOrder(IEnumerable<Actor> actors, string order, bool queued)
		{
			foreach (var actor in actors.Where(IsLive))
				ResolveCampaignOrder(new Order(order, actor, queued));
		}

		bool TryGetStructure(int selector, IReadOnlyCollection<Actor> team, bool friendly, out Actor actor)
		{
			actor = null;
			var decoded = Ra2MissionRuntimeSemantics.DecodeBuildingWithProperty(selector);
			var actorType = ResolveRetailActorType("BuildingTypes",
				decoded.BuildingIndex.ToString(CultureInfo.InvariantCulture));
			var teamActor = team.FirstOrDefault(HasLocation);
			if (teamActor == null || string.IsNullOrEmpty(actorType))
				return false;

			var candidates = world.Actors.Where(candidate => HasLocation(candidate) && IsBuilding(candidate) &&
				candidate.Info.Name.Equals(actorType, StringComparison.OrdinalIgnoreCase) &&
				(friendly
					? teamActor.Owner.RelationshipWith(candidate.Owner) != PlayerRelationship.Enemy
					: teamActor.Owner.RelationshipWith(candidate.Owner) == PlayerRelationship.Enemy)).ToArray();
			if (candidates.Length == 0)
				return false;

			var origin = teamActor.Location;
			actor = decoded.SelectionMode == 3
				? candidates.OrderByDescending(candidate => (candidate.Location - origin).LengthSquared).First()
				: candidates.OrderBy(candidate => (candidate.Location - origin).LengthSquared).First();
			return true;
		}

		void OrderHouseToHunt(Player owner)
		{
			if (owner != null)
				OrderActorsToHunt(world.Actors.Where(actor => IsLive(actor) && actor.Owner == owner));
		}

		void OrderActorsToHunt(IEnumerable<Actor> actors, bool queued = false)
			=> OrderActorsToHuntQuarry(actors, 1, queued);

		void OrderActorsToHuntQuarry(IEnumerable<Actor> actors, int quarry, bool queued = false, bool attackSelectedActor = false)
		{
			HashSet<string> quarryTypes = null;
			if (quarry == 4 || quarry == 5)
			{
				// Use the original rule/map type registry, including normalized aliases,
				// rather than guessing infantry/vehicles from artwork or locomotors.
				var section = quarry == 4 ? "InfantryTypes" : "VehicleTypes";
				ResolveRetailActorType(section, "0");
				quarryTypes = new HashSet<string>(retailTypeRegistries.TryGetValue(section, out var types)
					? types : Array.Empty<string>(), StringComparer.OrdinalIgnoreCase);
			}

			foreach (var actor in actors.Where(HasLocation))
			{
				// AttackMoveInfo is internal to Common; use its existing runtime metadata.
				var attackMove = actor.Info.TraitInfos<TraitInfo>().Any(trait =>
					trait.GetType().FullName == "OpenRA.Mods.Common.Traits.AttackMoveInfo");
				var attacks = actor.TraitsImplementing<AttackBase>().ToArray();
				// Both enumerations are ordered by ActorID, preserving equal-distance
				// ties. Query current membership per attacker and recheck IsInWorld
				// through HasLocation: removed actors can still have registered traits.
				var candidates = quarry == 2 ? world.ActorsHavingTrait<Building>() : world.Actors;
				var enemy = candidates.Where(target => HasLocation(target) &&
						// Retail QuarryType.Buildings is 2. Do not replace an authored
						// building attack with a closer mobile enemy.
						(quarry != 2 || IsBuilding(target)) &&
						(quarryTypes == null || quarryTypes.Contains(target.Info.Name)) &&
						actor.Owner.RelationshipWith(target.Owner) == PlayerRelationship.Enemy &&
						// AttackMove provides travel, not permission to attack arbitrary map
						// objects. A team must seek a target its weapons can actually affect.
						attacks.Any(attack => attack.HasAnyValidWeapons(Target.FromActor(target))))
					.OrderBy(target => (target.Location - actor.Location).LengthSquared).FirstOrDefault();
				var traceQuarry = guidanceDiagnostic && quarryTraceCount < 256;
				if (traceQuarry)
				{
					quarryTraceCount++;
					if (enemy == null)
					{
						var hostile = world.Actors.Where(target => HasLocation(target) &&
							actor.Owner.RelationshipWith(target.Owner) == PlayerRelationship.Enemy).ToArray();
						Log.Write("debug", $"Campaign quarry rejection: tick={world.WorldTick}; actor={actor.ActorID}; " +
							$"hostile={hostile.Length}; registry={quarryTypes?.Count}; attacks={attacks.Length}; " +
							$"relationships={string.Join(",", world.Players.Select(p => $"{p.InternalName}:{actor.Owner.RelationshipWith(p)}"))}; " +
							$"samples={string.Join(",", hostile.OrderBy(t => (t.Location - actor.Location).LengthSquared).Take(4).Select(t => $"{t.ActorID}/{t.Info.Name}:weapons={attacks.Any(a => a.HasAnyValidWeapons(Target.FromActor(t)))}"))}.");
					}
					Log.Write("debug", $"Campaign quarry trace: tick={world.WorldTick}; quarry={quarry}; " +
						$"actor={actor.ActorID}/{actor.Info.Name}/{actor.Owner.InternalName}@{actor.Location}; " +
						$"target={(enemy == null ? "none" : $"{enemy.ActorID}/{enemy.Info.Name}/{enemy.Owner.InternalName}@{enemy.Location}")}; " +
						$"visible={(enemy != null && enemy.CanBeViewedByPlayer(actor.Owner))}; actorAttack={attackSelectedActor}; " +
						$"activityBefore={actor.CurrentActivity?.GetType().Name}.");
				}

				if (enemy != null)
				{
					// Script Attack targets the actor, not a destination cell whose movement
					// tolerance can complete before the weapon is in range.
					if (attackSelectedActor && actor.TraitOrDefault<Mobile>() != null && !enemy.CanBeViewedByPlayer(actor.Owner))
					{
						// Attack drops an actor that has never been visible. An authored
						// quarry may be hidden: approach using ordinary Move first, then
						// let Attack enforce its normal visibility and weapon checks.
						ResolveCampaignOrder(new Order("Move", actor, Target.FromCell(world, enemy.Location), queued));
						ResolveCampaignOrder(new Order("Attack", actor, Target.FromActor(enemy), true));
					}
					else
						ResolveCampaignOrder(attackMove && !attackSelectedActor
							? new Order("AttackMove", actor, Target.FromCell(world, enemy.Location), queued)
							: new Order("Attack", actor, Target.FromActor(enemy), queued));
					if (traceQuarry)
						Log.Write("debug", $"Campaign quarry result: tick={world.WorldTick}; actor={actor.ActorID}; " +
							$"activityAfter={actor.CurrentActivity?.GetType().Name}; idle={actor.IsIdle}.");
				}
			}
		}

		void EnsureHouseCanAct(Player owner)
		{
			if (owner == null || owner == player)
				return;
			// Production/autocreate activation is not the all-hunt action (6).
			// Preserve the map defenders and scripted teams' current orders.
			var bot = owner.PlayerActor.TraitsImplementing<ModularBot>()
				.FirstOrDefault(candidate => ((IBot)candidate).Info.Type == owner.BotType);
			if (bot != null && !bot.IsEnabled && !openingPausedBots.Contains(bot))
				bot.Activate(owner);
		}

		void ChangeAttachedOwner(TriggerState state, Player newOwner)
		{
			if (newOwner == null)
				return;
			foreach (var actor in state.Actors.Where(IsLive))
				TransferCampaignActor(actor, newOwner);
		}

		void ChangeHouseActors(Player oldOwner, Player newOwner)
		{
			if (oldOwner == null || newOwner == null)
				return;
			foreach (var actor in world.Actors.Where(actor => IsLive(actor) && actor.Owner == oldOwner).ToArray())
				TransferCampaignActor(actor, newOwner);
		}

		void TransferCampaignActor(Actor actor, Player newOwner)
		{
			var announce = newOwner == player && actor.Owner != player && actor.Info.HasTraitInfo<MobileInfo>();
			actor.ChangeOwner(newOwner);
			if (announce && !info.MapScenario)
				world.AddFrameEndTask(_ =>
				{
					if (IsPlayerControllableActor(actor))
						QueueCampaignHandoff(new[] { actor });
				});
		}

		void DestroyAttached(TriggerState state, bool erase)
		{
			foreach (var actor in state.Actors.Where(IsLive).ToArray())
				if (erase)
					world.AddFrameEndTask(_ => actor.Dispose());
				else
					actor.Kill(actor);
		}

		void DestroyCampaignHouseActors(Player owner, int opcode)
		{
			if (owner == null) return;
			// Snapshot membership before Kill invokes death traits or linked triggers.
			// Do not erase: scripted destruction must retain normal death notifications.
			var victims = world.Actors.Where(actor => ScriptHouse(actor) == owner &&
				Ra2MissionRuntimeSemantics.MatchesHouseDestruction(opcode, IsBattlefieldActor(actor),
					IsBuilding(actor), actor.Info.HasTraitInfo<AircraftInfo>(), IsNaval(actor))).ToArray();
			foreach (var actor in victims)
				if (IsLive(actor) && ScriptHouse(actor) == owner)
					actor.Kill(actor);
		}

		void SetAttachedBuildingPower(TriggerState state, bool powered)
		{
			foreach (var actor in state.Actors.Where(actor => IsLive(actor) && IsBuilding(actor)))
				foreach (var toggle in actor.TraitsImplementing<ToggleConditionOnOrder>())
					if (toggle.Info.OrderName == "PowerDown")
						toggle.SetEnabled(actor, !powered);
		}

		void IssueAttachedOrder(TriggerState state, string order)
		{
			foreach (var actor in state.Actors.Where(IsLive))
				ResolveCampaignOrder(new Order(order, actor, false));
		}

		void IssueHouseOrder(Player owner, string order, bool buildingsOnly)
		{
			if (owner == null)
				return;
			foreach (var actor in world.Actors.Where(actor => IsLive(actor) && actor.Owner == owner &&
				(!buildingsOnly || IsBuilding(actor))))
				ResolveCampaignOrder(new Order(order, actor, false));
		}

		void SetRelationship(Player from, Player to, bool allied, bool reciprocal)
		{
			if (from == null || to == null || from == to)
				return;
			SetOneWayRelationship(from, to, allied);
			if (reciprocal)
				SetOneWayRelationship(to, from, allied);
		}

		static void SetOneWayRelationship(Player from, Player to, bool allied)
		{
			if (allied)
			{
				from.AlliedPlayersMask = from.AlliedPlayersMask.Union(to.PlayerMask);
				from.EnemyPlayersMask = from.EnemyPlayersMask.Except(to.PlayerMask);
			}
			else
			{
				from.AlliedPlayersMask = from.AlliedPlayersMask.Except(to.PlayerMask);
				from.EnemyPlayersMask = from.EnemyPlayersMask.Union(to.PlayerMask);
			}
		}

		void DamageAroundWaypoint(int waypoint, int amount)
		{
			var center = WaypointCell(waypoint);
			if (center == null)
				return;
			foreach (var actor in world.Actors.Where(actor => HasLocation(actor) && actor.Location == center.Value).ToArray())
				actor.InflictDamage(world.WorldActor, new Damage(amount));
		}

		void FlashTerrainAtWaypoint(int waypoint, int size)
		{
			var cell = WaypointCell(waypoint);
			var lighting = world.WorldActor.TraitOrDefault<TerrainLighting>();
			if (cell == null || !world.Map.Contains(cell.Value) || lighting == null)
				return;

			var position = world.Map.CenterOfCell(cell.Value);
			var range = WDist.FromCells(3 + 2 * size);
			var intensity = 0.35f + 0.2f * size;
			var token = lighting.AddLightSource(position, range, intensity, new float3(1, 1, 1));
			world.Add(new DelayedAction(8, () => lighting.RemoveLightSource(token)));
		}

		void RevealAroundWaypoint(int waypoint, int radius)
			=> player.Shroud.ExploreProjectedCells(RetailWaypointArea(waypoint, radius));

		void RevealWaypointZone(int waypoint)
		{
			var map = world.Map;
			if (scriptedFullMapReveal || WaypointCell(waypoint) is not { } center || !map.Contains(center) ||
				world.WorldActor.TraitOrDefault<PathFinder>() is not { } pathFinder ||
				world.WorldActor.TraitsImplementing<Locomotor>().FirstOrDefault(l => l.Info.Name == "tracked") is not { } locomotor)
				return;

			// The retail command looks up the Crusher movement zone and reveals
			// a two-cell perimeter around each cell in that zone.
			var explored = new HashSet<PPos>();
			foreach (var cell in map.AllCells)
			{
				if (!map.Contains(cell) ||
					!pathFinder.PathExistsForLocomotor(locomotor, center, cell) ||
					!pathFinder.PathExistsForLocomotor(locomotor, cell, center))
					continue;

				explored.UnionWith(RetailTriggerArea(cell, 2));
			}

			player.Shroud.ExploreProjectedCells(explored);
		}

		int RetailRevealTriggerRadius()
		{
			const string key = "RevealTriggerRadius";
			var original = retailRulesIni?.GetSection("General", true).GetValue(key, "9") ?? "9";
			var raw = missionIni.GetSection("General", true).GetValue(key, original).Split(';', 2)[0].Trim();
			return Math.Clamp(int.TryParse(raw, out var radius) ? radius : 9, 0,
				Math.Min(10, world.Map.Grid.MaximumTileSearchRange));
		}

		IEnumerable<PPos> RetailWaypointArea(int waypoint, int radius)
		{
			var center = WaypointCell(waypoint);
			if (center == null || !world.Map.Contains(center.Value))
				return Enumerable.Empty<PPos>();

			return world.Map.FindTilesInCircle(center.Value, radius)
				.SelectMany(cell => world.Map.ProjectedCellsCovering(cell.ToMPos(world.Map)));
		}

		IEnumerable<PPos> RetailTriggerWaypointArea(int waypoint, int radius)
			=> WaypointCell(waypoint) is { } center && world.Map.Contains(center)
				? RetailTriggerArea(center, radius)
				: Enumerable.Empty<PPos>();

		IEnumerable<PPos> RetailTriggerArea(CPos center, int radius)
		{
			// Retail rounds the distance down before comparing it with RevealTriggerRadius.
			var limitSquared = (radius + 1) * (radius + 1);
			for (var y = -radius; y <= radius; y++)
				for (var x = -radius; x <= radius; x++)
				{
					var cell = center + new CVec(x, y);
					if (x * x + y * y >= limitSquared || !world.Map.Contains(cell))
						continue;

					foreach (var projected in world.Map.ProjectedCellsCovering(cell.ToMPos(world.Map)))
						yield return projected;
				}
		}

		CPos? WaypointCell(int? waypoint)
		{
			if (waypoint == null)
				return null;
			var spawned = world.WorldActor.Trait<SpawnMapActors>().Actors;
			return spawned.TryGetValue($"Waypoint@{waypoint.Value}", out var actor) && HasLocation(actor) ? actor.Location : null;
		}

		Player ResolveScriptHouse(string value)
		{
			if (info.MapScenario) return ResolvePlayer(value);
			var house = Ra2MissionHouseReference.Resolve(missionIni, value, info.RetailExpansion);
			return house == null ? null : world.Players.FirstOrDefault(p =>
				p.InternalName.Equals(house, StringComparison.OrdinalIgnoreCase));
		}

		Player ResolvePlayer(string value)
		{
			if (string.IsNullOrWhiteSpace(value) || value.Equals("<none>", StringComparison.OrdinalIgnoreCase))
				return null;
			var direct = world.Players.FirstOrDefault(p => p.InternalName.Equals(value, StringComparison.OrdinalIgnoreCase));
			if (direct != null)
				return playerControlledHouses.Contains(direct.InternalName) ? player : direct;

			if (info.MapScenario) return ResolveScenarioPlayer(value);
			var house = Ra2MissionHouseReference.Resolve(missionIni, value, info.RetailExpansion);
			if (house != null && playerControlledHouses.Contains(house))
				return player;
			return house == null ? null : world.Players.FirstOrDefault(p =>
				p.InternalName.Equals(house, StringComparison.OrdinalIgnoreCase));
		}

		void INotifyOtherProduction.UnitProducedByOther(Actor self, Actor producer, Actor produced, string productionType, TypeDictionary init)
			=> RecordCampaignProduction(produced);

		void RecordCampaignProduction(Actor produced)
		{
			var key = (produced.Owner.InternalName, produced.Info.Name);
			producedActors[key] = producedActors.GetValueOrDefault(key) + 1;
		}

		void RecordCampaignBuildingAddition(Actor actor)
		{
			// Placement and MCV deployment do not send unit-production notifications.
			// Owner changes remove/add the same actor, and must not count as building it.
			if (IsBuilding(actor) && observedCampaignBuildings.Add(actor.ActorID)) RecordCampaignProduction(actor);
		}

		bool HasBuilt(TriggerState state, Player owner, string typeSection, string typeIndex)
		{
			if (owner == null) return false;
			var type = ResolveRetailActorType(typeSection, typeIndex);
			return type != null && producedActors.GetValueOrDefault((owner.InternalName, type)) >
				state.ConsumedProduction.GetValueOrDefault((owner.InternalName, type));
		}

		bool MatchesBuildingPresence(int opcode, Player owner, string typeIndex)
		{
			var actorType = ResolveRetailActorType("BuildingTypes", typeIndex);
			var knownType = !string.IsNullOrEmpty(actorType) &&
				world.Map.Rules.Actors.TryGetValue(actorType, out var definition) &&
				definition.HasTraitInfo<BuildingInfo>();
			var exists = owner != null && knownType && world.Actors.Any(actor =>
				IsLive(actor) && actor.Owner == owner && IsBuilding(actor) &&
				actor.Info.Name.Equals(actorType, StringComparison.OrdinalIgnoreCase));
			// An unresolved house/type is not evidence that a required building was destroyed.
			return Ra2MissionEventSemantics.MatchesHouseBuildingPresence(opcode, owner != null, knownType, exists);
		}

		int CountLiveNaval(Player owner)
		{
			if (owner == null)
				return int.MaxValue;
			return LivingCampaignActors().Count(actor =>
				(IsBuilding(actor) || actor.Info.HasTraitInfo<MobileInfo>() || actor.Info.HasTraitInfo<AircraftInfo>()) && actor.Owner == owner && IsNaval(actor));
		}

		int CountLiveLand(Player owner)
		{
			if (owner == null)
				return int.MaxValue;
			return LivingCampaignActors().Count(actor =>
				(IsBuilding(actor) || actor.Info.HasTraitInfo<MobileInfo>() || actor.Info.HasTraitInfo<AircraftInfo>()) && actor.Owner == owner && !IsBuilding(actor) && !IsNaval(actor));
		}

		string ResolveRetailActorType(string sectionName, string rawIndex)
		{
			if (retailRulesIni == null || !int.TryParse(rawIndex, out var index) || index < 0)
				return null;

			if (!retailTypeRegistries.TryGetValue(sectionName, out var registry))
			{
				registry = Ra2MissionTypeRegistry.Build(
					retailRulesIni.GetSection(sectionName, true).Where(kv => int.TryParse(kv.Key, out _)).Select(kv => kv.Value),
					missionIni.GetSection(sectionName, true).Where(kv => int.TryParse(kv.Key, out _)).Select(kv => kv.Value));
				retailTypeRegistries.Add(sectionName, registry);
			}

			return index < registry.Length ? registry[index] : null;
		}

		internal void RecordCampaignDamage(Actor victim, AttackInfo hit)
		{
			RecordCampaignAttack(victim, hit.Attacker, damaged: true);
			if (world == null || !(hit.Damage is WeaponDamage) ||
				!(victim.TraitOrDefault<IHealth>() is { } health) || health.MaxHP <= 0)
				return;

			// Keep the lowest HP reached by a hit in this trigger pass, even if repaired later.
			var percent = (int)((health.HP * 100L + health.MaxHP - 1) / health.MaxHP);
			if (!combatDamageHealth.TryGetValue(victim.ActorID, out var previous) || percent < previous)
				combatDamageHealth[victim.ActorID] = percent;
		}

		public void RecordCampaignAttack(Actor victim, Actor attacker, bool damaged = false)
		{
			// Map actors (notably bridges) may inflict damage before WorldLoaded.
			if (world == null || victim == null)
				return;
			if (damaged) damagedCampaignActors.Add(victim.ActorID);
			if (attacker?.Owner != null)
			{
				campaignAttacks.Add((victim.ActorID, attacker.Owner.InternalName));
				if (SovietFlowAudit && victim == sovietTowerWitness && attacker.Info.Name == "capars01") sovietTowerHit = true;
				if (accessAudit && inputLocked && victim.Owner == player && auditOpeningAttackers.Add(attacker.ActorID))
					Log.Write("debug", $"Campaign opening attacker: {attacker.ActorID}/{attacker.Info.Name}/{attacker.Owner.InternalName}; " +
						$"victim={victim.ActorID}/{victim.Info.Name}; team={string.Join(",", teamScripts.Where(s => s.Actors.Contains(attacker)).Select(s => s.TeamId))}.");
			}
		}

		bool EnteredTaggedArea(TriggerState state, Player owner)
		{
			if (owner != null && state.Actors.Any(actor => IsLive(actor) && actor.Owner == owner &&
				objectEvents.WasCapturedOrInfiltrated(actor.ActorID)))
				return true;
			if (state.Cells.Count == 0)
				return false;
			return world.Actors.Any(actor => HasLocation(actor) && (owner == null || actor.Owner == owner) &&
				state.Cells.Contains(actor.Location));
		}

		void InitializeZoneEntryTriggers()
		{
			foreach (var state in triggers.Values.Where(state => state.Cells.Count != 0))
			{
				if (!source.Events.TryGetValue(state.Trigger.Key, out var events))
					continue;

				foreach (var operation in events.Operations.Where(operation => operation.Opcode == 24))
				{
					var owner = ResolveScriptHouse(Parameter(operation, 1));
					if (owner == null)
						continue;

					if (!zoneEntryTriggers.TryGetValue(owner, out var states))
						zoneEntryTriggers.Add(owner, states = new List<TriggerState>());
					if (!states.Contains(state))
						states.Add(state);
				}
			}
		}

		void ObserveZoneEntries()
		{
			if (zoneEntryTriggers.Count == 0 || world.WorldActor.TraitOrDefault<PathFinder>() is not { } pathFinder)
				return;

			foreach (var actor in previousZoneCells.Keys)
				if (!HasLocation(actor))
					previousZoneCells.Remove(actor);

			foreach (var actor in world.Actors)
			{
				var owner = ScriptHouse(actor);
				if (!HasLocation(actor) || !zoneEntryTriggers.TryGetValue(owner, out var states) ||
					actor.TraitOrDefault<Mobile>()?.Locomotor is not { } locomotor)
					continue;

				var cell = actor.Location;
				var moved = previousZoneCells.TryGetValue(actor, out var previous) && previous != cell;
				previousZoneCells[actor] = cell;
				if (!moved || !world.Map.Contains(cell))
					continue;

				// Retail movement zones are terrain-connected components for the unit's movement class.
				foreach (var state in states)
				{
					var entry = (state, owner);
					if (state.Enabled && !state.Destroyed && !enteredZones.Contains(entry) &&
						state.Cells.Any(tag => world.Map.Contains(tag) &&
							pathFinder.PathExistsForLocomotor(locomotor, tag, cell) &&
							pathFinder.PathExistsForLocomotor(locomotor, cell, tag)))
						enteredZones.Add(entry);
				}
			}
		}

		bool CrossedTaggedLine(TriggerState state, Player owner, bool horizontal)
		{
			if (state.Cells.Count == 0)
				return false;
			var coordinates = horizontal ? state.Cells.Select(c => c.Y).ToHashSet() : state.Cells.Select(c => c.X).ToHashSet();
			return world.Actors.Any(actor => HasLocation(actor) && (owner == null || actor.Owner == owner) &&
				(horizontal ? coordinates.Contains(actor.Location.Y) : coordinates.Contains(actor.Location.X)));
		}

		bool AttachedWasDamaged(TriggerState state)
			=> state.Actors.Any(actor => damagedCampaignActors.Contains(actor.ActorID) ||
				(IsLive(actor) && actor.TraitOrDefault<IHealth>() is { } health &&
				state.PreviousHealth.TryGetValue(actor.ActorID, out var previous) && health.HP < previous));

		static bool HasAnyDestroyedAttachment(TriggerState state)
			=> state.Actors.Count > 0 && (state.AllAttachments
				? state.Actors.All(IsDestroyedAttachment)
				: state.Actors.Any(IsDestroyedAttachment));

		static bool IsDestroyedAttachment(Actor actor) => actor == null || actor.IsDead || actor.Disposed;

		bool AttachedTookCombatDamage(TriggerState state, int percent)
			=> state.Actors.Any(actor => combatDamageHealth.TryGetValue(actor.ActorID, out var remaining) &&
				remaining <= percent);

		static bool AttachedBelowHealth(TriggerState state, int percent)
			=> state.Actors.Any(actor => IsLive(actor) && actor.TraitOrDefault<IHealth>() is { } health &&
				health.HP * 100L <= health.MaxHP * percent);

		IEnumerable<Actor> LivingCampaignActors()
		{
			// Embarking and entering a garrison remove actors from World.Actors without killing them.
			// Only follow actual containment, so unspawned reinforcement actors stay excluded.
			var pending = new Queue<Actor>(world.Actors);
			var visited = new HashSet<Actor>();
			while (pending.Count > 0)
			{
				var actor = pending.Dequeue();
				if (actor == null || actor.IsDead || actor.Disposed || !visited.Add(actor))
					continue;

				yield return actor;
				foreach (var cargo in actor.TraitsImplementing<Cargo>())
					foreach (var passenger in cargo.Passengers)
						pending.Enqueue(passenger);
				foreach (var garrison in actor.TraitsImplementing<Garrisonable>())
					foreach (var occupant in garrison.Garrisoners)
						pending.Enqueue(occupant);
			}
		}

		int CountLive(Player owner, bool? building, bool ignoreCivilians = false)
		{
			if (owner == null)
				return int.MaxValue;
			return LivingCampaignActors().Count(actor =>
				(IsBuilding(actor) || actor.Info.HasTraitInfo<MobileInfo>() || actor.Info.HasTraitInfo<AircraftInfo>()) && actor.Owner == owner && !IsInsignificant(actor) &&
				(building == null || IsBuilding(actor) == building.Value) &&
				(!ignoreCivilians || !HasRetailActorFlag(actor, "Civilian")));
		}

		bool IsInsignificant(Actor actor) => HasRetailActorFlag(actor, "Insignificant");

		bool HasRetailActorFlag(Actor actor, string flag)
		{
			// Scenario overrides take precedence over the imported global rules.
			var rules = retailRulesIni?.GetSection(actor.Info.Name, true);
			var value = missionIni.GetSection(actor.Info.Name, true)
				.GetValue(flag, rules?.GetValue(flag, "no") ?? "no");
			return value.Equals("yes", StringComparison.OrdinalIgnoreCase) ||
				value.Equals("true", StringComparison.OrdinalIgnoreCase) || value == "1";
		}

		public void RecordCampaignDeath(Actor actor)
		{
			if (actor == null || !actor.IsDead || actor.Owner == null ||
				!(IsBuilding(actor) || actor.Info.HasTraitInfo<MobileInfo>() || actor.Info.HasTraitInfo<AircraftInfo>()) ||
				!countedDeaths.Add(actor.ActorID)) return;
			var key = (actor.Owner.InternalName, IsBuilding(actor));
			destroyedActorCounts[key] = (int)Math.Min(int.MaxValue, (long)destroyedActorCounts.GetValueOrDefault(key) + 1);
		}

		int DestroyedCount(Player owner, bool building)
		{
			if (owner == null)
				return 0;
			return destroyedActorCounts.GetValueOrDefault((owner.InternalName, building));
		}

		void EvaluateFallbackObjectives()
		{
			if (player.HasNoRequiredUnits(shortGame: false))
			{
				FailMission();
				return;
			}

			var enemies = world.Players.Where(p => !p.NonCombatant && player.RelationshipWith(p) == PlayerRelationship.Enemy);
			if (enemies.All(enemy => enemy.HasNoRequiredUnits(shortGame: false)))
				CompleteMission();
		}

		void ResolveWinner(Player winner)
		{
			if (winner == null)
			{
				Log.Write("debug", $"Campaign mission {info.Mission} ignored an unresolved winner reference.");
				return;
			}

			if (winner == player || player.RelationshipWith(winner) == PlayerRelationship.Ally)
				CompleteMission();
			else if (player.RelationshipWith(winner) == PlayerRelationship.Enemy)
				FailMission();
		}

		void ResolveLoser(Player loser)
		{
			if (loser == null)
			{
				Log.Write("debug", $"Campaign mission {info.Mission} ignored an unresolved loser reference.");
				return;
			}

			if (loser == player)
				FailMission();
			else if (player.RelationshipWith(loser) == PlayerRelationship.Enemy)
				CompleteMission();
		}

		void DestroyRetailTrigger(TriggerState state)
		{
			state.Destroyed = true;
			victoryBlockers.Remove(state);
		}

		bool VictoryBlocked(Player house) => victoryBlockers.ContainsValue(house);

		void ResolveUnblockedVictories()
		{
			if (resolved)
				return;

			if (pendingCampaignVictory && !VictoryBlocked(player))
				CompleteMission();

			foreach (var house in pendingRetailVictories.ToArray())
				if (!VictoryBlocked(house))
				{
					pendingRetailVictories.Remove(house);
					ResolveScenarioOutcome(house, victory: true);
				}
		}

		void CompleteMission()
		{
			if (resolved)
				return;
			if (VictoryBlocked(player))
			{
				pendingCampaignVictory = true;
				return;
			}

			pendingCampaignVictory = false;
			if (objectiveAudit && (!objectiveAuditTargetsDestroyed ||
				!firedTriggers.Contains(objectiveAuditWinningTrigger)))
				throw new InvalidDataException(
					$"Campaign objective audit bypassed the retail victory trigger for {info.Mission}.");
			UnlockPlayerInput();
			CampaignProgress.RecordCompleted(info.Mission);
			resolved = true;
			objectives.MarkCompleted(player, objective);
			TraceExpansionMilestone("outcome=VICTORY", true);
			if (SovietFlowAudit)
			{
				if (sovietFlowStage == 0) throw new InvalidDataException("Victory occurred before the objective fixture supplied its conditions.");
				Log.Write("debug", $"Soviet objective-chain audit passed: {info.Mission}; stage={sovietFlowStage}; winner=player; injectedVictory=false.");
			}
			if (legalPlaythroughRequested)
				Log.Write("debug", $"Campaign legal input: tick={ticks}; outcome=VICTORY; mission={info.Mission}; originalTriggers={string.Join(",", firedTriggers.OrderBy(id => id))}");
			if (objectiveAudit)
				Log.Write("debug", $"Campaign objective audit passed: {info.Mission}; " +
					$"trigger={objectiveAuditWinningTrigger}; player={player.InternalName}.");
		}

		void FailMission()
		{
			if (resolved)
				return;
			if (objectiveAudit)
				throw new InvalidDataException(
					$"Campaign objective audit reached a failure outcome for {info.Mission}.");
			UnlockPlayerInput();
			resolved = true;
			objectives.MarkFailed(player, objective);
			TraceExpansionMilestone("outcome=DEFEAT", true);
			if (legalPlaythroughRequested) Log.Write("debug", $"Campaign legal input: tick={ticks}; outcome=DEFEAT; mission={info.Mission}");
		}

		void INotifyOwnerChanged.OnOwnerChanged(Actor self, Player oldOwner, Player newOwner)
		{
			if (oldOwner != newOwner && triggers.Values.Any(state => state.Actors.Contains(self)))
				{
				objectEvents.RecordOwnershipChange(self.ActorID);
				if (self.TraitOrDefault<MindControllable>()?.Master?.Owner == newOwner)
					campaignAttacks.Add((self.ActorID, newOwner.InternalName));
			}
		}

		void INotifyCrateCollected.CrateCollected(Actor collector) => crateCollectors.Add(collector.ActorID);

		void INotifyInfiltrationCashStolen.InfiltrationCashStolen(Player victim) => stolenFundsFrom.Add(victim);

		void INotifyActorDepartedMap.ActorDepartedMap(Actor actor)
		{
			var departing = new HashSet<Actor> { actor };
			if (actor.TraitOrDefault<Cargo>() is { } cargo)
				departing.UnionWith(cargo.Passengers.Where(passenger => !passenger.IsDead && !passenger.Disposed));

			foreach (var member in departing)
				if (HasRetailActorFlag(member, "Civilian"))
					housesWithEvacuatedCivilians.Add(member.Owner);

			for (var i = departureTeams.Count - 1; i >= 0; i--)
			{
				var team = departureTeams[i];
				if (!team.Members.Overlaps(departing))
					continue;

				team.Members.ExceptWith(departing);
				if (team.Members.Any(member => !member.Disposed && !member.IsDead))
					continue;

				departedTeams.Add(team.TeamId);
				departureTeams.RemoveAt(i);
			}
		}

		void INotifyAnyInfiltrated.Infiltrated(
			Actor target, Actor infiltrator, BitSet<TargetableType> types)
		{
			if (!triggers.Values.Any(state => state.Actors.Contains(target)))
				return;

			objectEvents.RecordInfiltration(target.ActorID);
			if (infiltrator.TraitOrDefault<IDisguise>() is { Disguised: true } disguise)
				disguisedInfiltrations.Add((target.ActorID, disguise.Owner, disguise.AsActor.Name));
		}

		static bool IsBuilding(Actor actor) => actor.Info.HasTraitInfo<BuildingInfo>();

		static bool IsNaval(Actor actor)
			=> actor.Info.TraitInfoOrDefault<MobileInfo>()?.Locomotor.Equals(
				"naval", StringComparison.OrdinalIgnoreCase) == true;

		static bool IsLive(Actor actor) => actor != null && !actor.Disposed && actor.IsInWorld && !actor.IsDead;

		static bool IsBattlefieldActor(Actor actor) => IsLive(actor) && (IsBuilding(actor) ||
			actor.Info.HasTraitInfo<MobileInfo>() || actor.Info.HasTraitInfo<AircraftInfo>());

		static bool HasLocation(Actor actor) => IsLive(actor) && actor.OccupiesSpace != null;

		static bool IsPlayerControllableActor(Actor actor)
			=> HasLocation(actor) && actor.Info.HasTraitInfo<ISelectableInfo>() &&
				(actor.Info.HasTraitInfo<MobileInfo>() || actor.Info.HasTraitInfo<ProductionInfo>());

		static string Parameter(Ra2MissionOperation operation, int index)
			=> index >= 0 && index < operation.Parameters.Count ? operation.Parameters[index] : "";

		static int ParseInt(string value) => int.TryParse(value, out var parsed) ? parsed : 0;

		static int DecodeWaypoint(string value) => Ra2MissionSource.ParseWaypoint(value);

		static int SecondsToTicks(int seconds)
			=> (int)Math.Min(int.MaxValue, (long)Math.Max(0, seconds) * RuntimeTicksPerSecond);
	}

	// Keep menu scheduling out of the serialized simulation graph. A snapshot
	// traverses live objects synchronously, so wait for a player-initiated pause.
	static class CampaignMenuAutosave
	{
		static readonly ConditionalWeakTable<World, object> Pending = new();

		public static void Request(World world) => Pending.GetOrCreateValue(world);

		public static bool Ready(World world) => world != null && world.Paused && world.PredictedPaused &&
			Pending.TryGetValue(world, out _) && Game.IsCurrentWorld(world) &&
			Ui.Root.GetOrNull<Widget>("INGAME_MENU")?.IsVisible() == true;

		// Recheck after the delayed action runs in case the menu was dismissed.
		public static bool Consume(World world) => Ready(world) && Pending.Remove(world);
	}
}

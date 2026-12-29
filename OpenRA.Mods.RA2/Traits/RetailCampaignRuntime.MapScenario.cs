using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using OpenRA.Effects;
using OpenRA.Graphics;
using OpenRA.Mods.Common.Effects;
using OpenRA.Mods.Common.Traits;
using OpenRA.Mods.RA2.Missions;
using OpenRA.Primitives;
using OpenRA.Traits;

namespace OpenRA.Mods.RA2.Traits
{
	public sealed partial class RetailCampaignRuntime
	{
		const int MaxPersistentWaypointAnimations = 1024;
		int persistentWaypointAnimations;

		void DropZoneFlare(int waypoint)
		{
			var cell = WaypointCell(waypoint);
			if (!cell.HasValue)
				return;

			var settings = Content.LegacyMapPresentation.DropZoneSettings(missionIni, retailRulesIni);
			RevealAroundWaypoint(waypoint, Math.Min(settings.Radius, world.Map.Grid.MaximumTileSearchRange));
			if (Content.LegacyMapPresentation.DropZoneSequence(world.Map.Sequences, settings.Animation) is not { } sequence)
			{
				ReportPresentationFallback(8, $"animation={settings.Animation}; no compatible sequence");
				return;
			}

			var position = world.Map.CenterOfCell(cell.Value);
			if (sequence.Sequence == "drop-zone")
				world.Add(new RepeatingWaypointEffect(world, position, sequence.Image, sequence.Sequence, loopbacks: 99, visibleThroughFog: true));
			else
				world.Add(new SpriteEffect(position, world, sequence.Image, sequence.Sequence, "effect", visibleThroughFog: true));
		}

		sealed class RepeatingWaypointEffect : IEffect
		{
			const int FrameMilliseconds = 40;
			readonly Animation animation;
			readonly WPos position;
			readonly bool visibleThroughFog;
			readonly long? totalFrames;
			readonly int frameDuration;
			long elapsedMilliseconds;

			public RepeatingWaypointEffect(World world, WPos position, string image, string sequence,
				int? loopbacks, bool visibleThroughFog, int loopStart = 0, int? loopEnd = null, int? rate = null)
			{
				this.position = position;
				this.visibleThroughFog = visibleThroughFog;
				animation = new Animation(world, image);
				animation.PlayRepeating(sequence);
				frameDuration = rate.HasValue
					? FrameMilliseconds * Content.LegacyMapPresentation.WaypointAnimationFrameTicks(rate.Value)
					: Math.Max(1, animation.CurrentSequence.Tick);
				var finalFrame = animation.CurrentSequence.Length - 1;
				var start = Math.Clamp(loopStart, 0, finalFrame);
				var end = Math.Clamp(loopEnd ?? finalFrame, start, finalFrame);
				totalFrames = animation.CurrentSequence.Length + (long?)loopbacks * (end - start + 1);
				animation.PlayFetchIndex(sequence, () =>
					Content.LegacyMapPresentation.WaypointAnimationFrame(elapsedMilliseconds / frameDuration, start, end, loopbacks));
			}

			public void Tick(World world)
			{
				elapsedMilliseconds += FrameMilliseconds;
				if (elapsedMilliseconds / frameDuration >= totalFrames)
					world.AddFrameEndTask(w => w.Remove(this));
				else
					animation.Tick(FrameMilliseconds);
			}

			public IEnumerable<IRenderable> Render(WorldRenderer renderer) =>
				(visibleThroughFog ? renderer.World.ShroudObscures(position) : renderer.World.FogObscures(position))
					? SpriteRenderable.None : animation.Render(position, renderer.Palette("effect"));
		}

		bool TryPlayWaypointAnimation(string reference, int waypoint, string fallbackSound = null)
		{
			var cell = WaypointCell(waypoint);
			var name = Content.LegacyMapPresentation.AnimationName(retailRulesIni, reference, missionIni);
			if (!cell.HasValue || Content.LegacyMapPresentation.AnimationSequence(world.Map.Sequences, name) is not { } animation)
				return false;

			var position = world.Map.CenterOfCell(cell.Value);
			int? ArtNumber(string key) => int.TryParse(
				Content.LegacyMapPresentation.AnimationArtValue(missionIni, retailArtIni, name, key, ""),
				NumberStyles.Integer, CultureInfo.InvariantCulture, out var number) && number >= 0 ? number : null;

			var rate = ArtNumber("Rate");
			if (rate == 0)
				rate = null;

			var loopCount = Content.LegacyMapPresentation.AnimationArtValue(missionIni, retailArtIni, name, "LoopCount", "");
			int.TryParse(loopCount, NumberStyles.Integer, CultureInfo.InvariantCulture, out var repetitions);
			if (repetitions == -1)
			{
				if (persistentWaypointAnimations >= MaxPersistentWaypointAnimations)
					return false;

				persistentWaypointAnimations++;
			}

			if (repetitions == -1 || repetitions > 0 || rate.HasValue)
				world.Add(new RepeatingWaypointEffect(world, position, animation.Image, animation.Sequence,
					loopbacks: repetitions == -1 ? null : Math.Max(0, repetitions), visibleThroughFog: false,
					loopStart: ArtNumber("LoopStart") ?? 0, loopEnd: ArtNumber("LoopEnd"), rate: rate));
			else
				world.Add(new SpriteEffect(position, world, animation.Image, animation.Sequence, "effect"));

			var sound = Content.LegacyMapPresentation.WaypointAnimationSound(missionIni, retailArtIni, name, fallbackSound);
			if (sound != null)
				PlayRetailAudio(sound, cell);

			return true;
		}

		IReadOnlyDictionary<Actor, Player> ApplyScenarioActorOwners(IReadOnlyDictionary<string, Actor> actors)
		{
			var assignments = new Dictionary<Actor, Player>();
			foreach (var section in new[] { "Structures", "Units", "Infantry", "Aircraft" })
				foreach (var row in missionIni.GetSection(section, true))
				{
					var house = row.Value.Split(',')[0].Trim();
					var assigned = ResolvePlayer(house);
					if (assigned != null && actors.TryGetValue($"{section}@{row.Key}", out var actor) && actor.Owner != assigned)
						{
						assignments.Add(actor, assigned);
						actor.ChangeOwner(assigned);
					}
				}

			return assignments;
		}

		Player ResolveScenarioPlayer(string value)
		{
			if (int.TryParse(value, out var index) && index >= 4475 && index <= 4482)
				return world.Players.FirstOrDefault(p => p.InternalName == "Multi" + (index - 4475));
			if (value.StartsWith("<Player @ ", StringComparison.OrdinalIgnoreCase) && value.Length >= 12)
				return world.Players.FirstOrDefault(p => p.InternalName == "Multi" + (char.ToUpperInvariant(value[10]) - 'A'));
			var normalizedHouse = Content.LegacyMapScenarioCompatibility.ResolveHouseReference(missionIni, value);
			if (!string.IsNullOrWhiteSpace(normalizedHouse)) value = normalizedHouse;
			var directHouse = world.Players.FirstOrDefault(p => p.InternalName.Equals(value, StringComparison.OrdinalIgnoreCase));
			if (directHouse != null) return directHouse;
			if (value.Equals("Civilian", StringComparison.OrdinalIgnoreCase))
				return world.Players.FirstOrDefault(p => p.InternalName == "Neutral");
			var faction = ScenarioFaction(value);
			if (faction != null) return world.Players.FirstOrDefault(p => !p.NonCombatant && p.Faction.InternalName == faction);
			var house = Content.LegacyMapScenarioCompatibility.ResolveHouseReference(missionIni, value);
			return house == null ? null : world.Players.FirstOrDefault(p => p.InternalName.Equals(house, StringComparison.OrdinalIgnoreCase));
		}

		void ResolveScenarioOutcome(Player house, bool victory)
		{
			if (house == null || house.NonCombatant || house.WinState != WinState.Undefined)
				return;

			if (!victory)
			{
				pendingRetailVictories.Remove(house);
				ScenarioOutcomeObjectives(house)?.ForceDefeat(house);
				return;
			}

			if (VictoryBlocked(house))
			{
				pendingRetailVictories.Add(house);
				return;
			}

			var missionObjectives = ScenarioOutcomeObjectives(house);
			if (missionObjectives == null)
				return;

			for (var i = 0; i < missionObjectives.Objectives.Count; i++)
				if (missionObjectives.Objectives[i].Required)
					missionObjectives.MarkCompleted(house, i);

			if (house.WinState == WinState.Won)
				foreach (var opponent in world.Players.Where(candidate => !candidate.NonCombatant &&
					candidate.WinState == WinState.Undefined && house.RelationshipWith(candidate) == PlayerRelationship.Enemy))
					ResolveScenarioOutcome(opponent, victory: false);
		}

		MissionObjectives ScenarioOutcomeObjectives(Player house)
		{
			var playerActor = house.PlayerActor;
			var objectives = playerActor.TraitOrDefault<MissionObjectives>();
			if (objectives != null && !objectives.Objectives.Any(objective => objective.Required))
			{
				// A time-zero trigger can run before ConquestVictoryConditions adds its objective.
				var description = playerActor.Info.TraitInfoOrDefault<ConquestVictoryConditionsInfo>()?.Objective ??
					"checkbox-stats-objective";
				objectives.Add(house, description, "Primary", inhibitAnnouncement: true);
			}

			return objectives;
		}

		bool ExecuteMapScenarioAction(TriggerState state, Ra2MissionOperation action)
		{
			var p2 = Parameter(action, 1);
			var waypoint = DecodeWaypoint(Parameter(action, 6));
			var owner = ResolvePlayer(state.Trigger.House) ?? world.WorldActor.Owner;
			switch (action.Opcode)
			{
				case 0: return true;
				case 4:
					if (source.TeamTypes.TryGetValue(p2, out var recruited)) TryRecruitMapTeam(p2, ResolvePlayer(recruited.House) ?? owner, false);
					return true;
				case 7: case 80: case 107:
					if (source.TeamTypes.TryGetValue(p2, out var reinforced))
					{
						// Action 7 uses the TeamType's waypoint; only 80 and 107 author a destination here.
						var destination = action.Opcode == 7 ? (int?)null : waypoint;
						CreateTeam(p2, destination, reinforce: true, ownerOverride: ResolvePlayer(reinforced.House) ?? owner);
					}
					return true;
				case 1:
				case 2:
					ResolveScenarioOutcome(ResolvePlayer(p2), victory: action.Opcode == 1);
					return true;
				case 20:
					if (!TryPlayRetailTheme(p2))
						throw new System.IO.InvalidDataException("Map music theme or file is missing: " + p2);
					return true;
				case 41:
					if (!TryPlayWaypointAnimation(p2, waypoint))
						throw new System.IO.InvalidDataException("Map animation has no compatible sequence: " + p2);
					return true;
				case 74:
				case 75:
					var aiHouse = ResolvePlayer(p2);
					if (aiHouse != null)
					{
						if (action.Opcode == 75)
							housesWithStoppedMapAi.Add(aiHouse);
						else
							housesWithStoppedMapAi.Remove(aiHouse);
					}
					return true;
				case 119:
					var destroyedOwner = ResolvePlayer(p2);
					if (destroyedOwner != null)
						foreach (var actor in world.Actors.Where(a => IsBattlefieldActor(a) && a.Owner == destroyedOwner).ToArray()) actor.Kill(actor);
					return true;
				case 125:
					CreateScenarioBuilding(owner, Ra2ActorTypeCatalog.Normalize(p2), waypoint);
					return true;
				case 131:
					var name = Ra2ActorTypeCatalog.Normalize(p2);
					foreach (var actor in world.Actors.Where(a => IsLive(a) && a.Owner == owner && a.Info.Name == name))
						world.Add(new FlashTarget(actor, Color.White, count: Math.Clamp(ParseInt(Parameter(action, 6)) / 4, 2, 2250), interval: 2));
					return true;
				default: return false;
			}
		}

		bool TryPlayRetailTheme(string reference)
		{
			var expansion = info.RetailExpansion && !(Game.ModData.RuntimeMapOverlay is Content.LegacyModRuntimeOverlay overlay && overlay.IsRepublicMode);
			if (!Game.ModData.DefaultFileSystem.TryOpen(expansion ? "thememd.ini" : "theme.ini", out var input))
				return false;
			string name;
			using (input) name = Content.LegacyMapPresentation.ThemeFile(new OpenRA.Mods.Common.FileFormats.IniFile(input), reference);
			if (string.IsNullOrWhiteSpace(name))
				return false;

			foreach (var extension in new[] { "wav", "aud" })
			{
				var music = new OpenRA.GameRules.MusicInfo(name, new MiniYaml(reference, new[] { new MiniYamlNode("Extension", extension) }));
				music.Load(Game.ModData.DefaultFileSystem);
				if (!music.Exists) continue;
				if (world.WorldActor.TraitOrDefault<MusicPlaylist>() is { } playlist)
					playlist.PlayInterlude(music);
				else
					Game.Sound.PlayMusic(music);
				return true;
			}
			return false;
		}

		void CreateScenarioBuilding(Player owner, string type, int waypoint)
		{
			var cell = WaypointCell(waypoint);
			if (cell == null || !world.Map.Rules.Actors.TryGetValue(type, out var ai) || !ai.HasTraitInfo<BuildingInfo>()) return;
			world.AddFrameEndTask(w =>
			{
				if (PrepareScenarioBuildingSite(ai, cell.Value))
					w.CreateActor(type, new TypeDictionary { new OwnerInit(owner), new LocationInit(cell.Value) });
			});
		}

		bool PrepareScenarioBuildingSite(ActorInfo ai, CPos cell)
		{
			var footprint = ai.TraitInfo<BuildingInfo>().Tiles(cell).ToHashSet();
			if (footprint.Any(c => !world.Map.Contains(c))) return false;
			BumpScenarioMobileActors(footprint);
			if (!LegacyMapBuildingPlacement.CanPlace(world, ai, cell)) return false;
			LegacyMapBuildingPlacement.ClearMatchingRubble(world, ai, cell);
			if (world.WorldActor.TraitOrDefault<IResourceLayer>() is { } resources)
				foreach (var tile in footprint.OrderBy(tile => tile.Y).ThenBy(tile => tile.X))
					resources.ClearResources(tile);

			return true;
		}

		void TeleportScenarioUnits(Player owner, int waypoint, int alternateWaypoint)
		{
			var center = WaypointCell(waypoint) ?? WaypointCell(alternateWaypoint);
			if (owner == null || !center.HasValue || !world.Map.Contains(center.Value))
				return;

			var radius = Math.Min(10, world.Map.Grid.MaximumTileSearchRange);
			var destinations = world.Map.FindTilesInCircle(center.Value, radius).ToArray();
			var units = world.Actors.Where(actor => IsBattlefieldActor(actor) && !IsBuilding(actor) &&
				ScriptHouse(actor) == owner).OrderBy(actor => actor.ActorID).ToArray();

			foreach (var unit in units)
			{
				if (unit.TraitOrDefault<IPositionable>() is not { } positionable)
					continue;

				foreach (var destination in destinations)
				{
					if (!positionable.CanEnterCell(destination, unit) || !positionable.CanExistInCell(destination))
						continue;

					// Aircraft do not use subcells and preserve altitude when repositioned.
					var subCell = positionable is Aircraft ? SubCell.Any :
						positionable.GetAvailableSubCell(destination, ignoreActor: unit);
					if (subCell == SubCell.Invalid)
						continue;

					unit.CancelActivity();
					positionable.SetPosition(unit, destination, subCell);
					break;
				}
			}
		}

		void BumpScenarioMobileActors(HashSet<CPos> footprint)
		{
			foreach (var blocker in footprint.SelectMany(c => world.ActorMap.GetActorsAt(c)).Distinct().ToArray())
			{
				var mobile = blocker.TraitOrDefault<Mobile>();
				if (mobile == null) continue;
				foreach (var destination in world.Map.FindTilesInCircle(blocker.Location, 8))
					if (!footprint.Contains(destination) && mobile.CanEnterCell(destination) && mobile.CanStayInCell(destination))
					{ blocker.CancelActivity(); mobile.SetPosition(blocker, destination); break; }
			}
		}

	}
}

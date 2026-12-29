#region Copyright & License Information
/*
 * Copyright (c) The OpenRA Developers and Contributors
 * This file is part of OpenRA, which is free software. It is
 * made available under the terms of the GNU General Public License
 * as published by the Free Software Foundation, either version 3 of
 * the License, or (at your option) any later version. For more
 * information, see COPYING.
 */
#endregion

using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using OpenRA.Graphics;
using OpenRA.Mods.Common;
using OpenRA.Mods.Common.Traits;
using OpenRA.Mods.Common.Traits.Render;
using OpenRA.Primitives;
using OpenRA.Traits;

namespace OpenRA.Mods.RA2.Traits
{
	// An explicit isolated-launch diagnostic. It never starts in multiplayer or replays.
	public sealed class ElevatedBridgeRuntimeAudit
	{
		const int MaximumTicks = 3000;
		const byte BridgeLayer = CustomMovementLayerType.ElevatedBridge;
		readonly World world;
		readonly WorldRenderer renderer;
		readonly string directory;
		readonly bool screenshots;
		readonly bool exitWhenComplete;
		readonly bool artSweep;
		readonly bool lifecycle;
		Actor attackTarget;
		IHealth attackHealth;
		Actor engineer;
		int completedCycles;
		int attackInitialHp;
		bool attackDamageObserved;
		int engineerOrders;
		int cycleRepairedAt = -1;
		int cycleDestroyedAt = -1;
		CPos[] artSweepCells;
		readonly Trace[] trace = new Trace[MaximumTicks];
		int traceCount;
		int ticks;
		string phase = "prepare";
		string detail = "Waiting for map actors and bridge huts to initialize.";
		bool completed;
		bool passed;
		Actor unit;
		Mobile mobile;
		CPos destination;
		int legInteriorSamples;
		int legVisitedColumns;
		int intactForwardSamples;
		int intactReverseSamples;
		int repairedSamples;
		int brokenBlockedCells;
		int repairedPassableCells;
		int deckZ;
		int checkpoints;
		bool legMiddleCaptured;
		int midSpanCheckpoints;
		int repairPassableAtTick = -1;
		string brokenEnd102Sequence;
		string brokenEnd107Sequence;
		string repairedEnd102Sequence;
		string repairedEnd107Sequence;

		readonly struct Trace
		{
			public readonly int Tick;
			public readonly string Phase;
			public readonly CPos From;
			public readonly CPos To;
			public readonly WPos Center;
			public readonly int GroundZ;

			public Trace(int tick, string phase, Mobile mobile, int groundZ)
			{
				Tick = tick;
				Phase = phase;
				From = mobile.FromCell;
				To = mobile.ToCell;
				Center = mobile.CenterPosition;
				GroundZ = groundZ;
			}
		}

		ElevatedBridgeRuntimeAudit(World world, WorldRenderer renderer)
		{
			this.world = world;
			this.renderer = renderer;
			screenshots = Environment.GetEnvironmentVariable("OPENRA_BRIDGE_AUDIT_SCREENSHOTS") == "1";
			exitWhenComplete = ShouldExit(Environment.GetEnvironmentVariable("OPENRA_BRIDGE_AUDIT_EXIT"), Platform.CurrentPlatform);
			artSweep = Environment.GetEnvironmentVariable("OPENRA_BRIDGE_AUDIT_ART_SWEEP") == "1";
			lifecycle = Environment.GetEnvironmentVariable("OPENRA_BRIDGE_AUDIT_LIFECYCLE") == "1";
			var id = DateTime.UtcNow.ToString("yyyyMMddTHHmmssfffZ", CultureInfo.InvariantCulture) + "-" + Guid.NewGuid().ToString("N");
			directory = Path.Combine(Platform.SupportDir, "Logs", "BridgeAudit", id);
			Directory.CreateDirectory(directory);
			WriteEvidence();
			Log.Write("perf", $"Bridge audit started: {directory}");
		}

		public static bool ShouldStart(string requested, WorldType type, bool multiplayer, bool replay) =>
			requested == "1" && type == WorldType.Regular && !multiplayer && !replay;

		public static bool ShouldExit(string requested, PlatformType platform) =>
			requested == "1" && platform is PlatformType.OSX or PlatformType.Windows or PlatformType.Linux;

		public static ElevatedBridgeRuntimeAudit TryCreate(World world, WorldRenderer renderer)
		{
			if (!ShouldStart(Environment.GetEnvironmentVariable("OPENRA_BRIDGE_AUDIT"), world.Type,
				world.LobbyInfo.GlobalSettings.Multiplayer, world.IsReplay))
				return null;

			return new ElevatedBridgeRuntimeAudit(world, renderer);
		}

		public void Tick()
		{
			if (completed)
				return;

			try
			{
				if (++ticks >= MaximumTicks)
				{
					Finish(false, $"Timed out in {phase} at the {MaximumTicks}-tick limit.");
					return;
				}

				if (artSweep)
				{
					TickArtSweep();
					return;
				}

				if (phase == "prepare")
				{
					if (ticks == 25)
						Prepare();
					return;
				}

				if (unit == null || unit.IsDead || unit.Disposed || !unit.IsInWorld)
				{
					Finish(false, "The audit-owned tank was removed or killed.");
					return;
				}

				trace[traceCount++] = new Trace(ticks, phase, mobile,
					world.Map.CenterOfCell(world.Map.CellContaining(mobile.CenterPosition)).Z);
				if (phase == "repair-wait")
				{
					repairedPassableCells = CountPassable(103, 106, -6);
					if (repairedPassableCells == 4)
					{
						if (repairPassableAtTick < 0)
							repairPassableAtTick = ticks;
						// Sprite-body neighbor refresh is deferred to frame end. Allow two
						// complete ticks after passability changes before observing its result.
						if (ticks - repairPassableAtTick >= 2)
						{
							repairedEnd102Sequence = BridgeSequenceAt(new CPos(102, -6));
							repairedEnd107Sequence = BridgeSequenceAt(new CPos(107, -6));
							if (repairedEnd102Sequence != "idle" || repairedEnd107Sequence != "idle")
								Finish(false, $"Repaired bridge end art did not refresh to idle: {repairedEnd102Sequence}/{repairedEnd107Sequence}.");
							else
								BeginLeg("repaired-forward", new CPos(109, -6));
						}
					}
					return;
				}

				if (phase == "cycle-attack" || phase == "cycle-engineer")
				{
					TickLifecycle();
					return;
				}

				var intact = phase.StartsWith("intact", StringComparison.Ordinal);
				var first = intact ? 135 : 101;
				var last = intact ? 139 : 108;
				var y = intact ? 28 : -6;
				if (IsInterior(mobile.FromCell, first, last, y) || IsInterior(mobile.ToCell, first, last, y))
				{
					if (mobile.FromCell.Layer != BridgeLayer || mobile.ToCell.Layer != BridgeLayer ||
						Math.Abs(mobile.CenterPosition.Z - deckZ) > 1)
					{
						Finish(false, $"Ground snap or incorrect layer in {phase}: from={mobile.FromCell}, " +
							$"to={mobile.ToCell}, z={mobile.CenterPosition.Z}, expected={deckZ}.");
						return;
					}

					if (IsInterior(mobile.FromCell, first, last, y))
						legVisitedColumns |= 1 << (mobile.FromCell.X - first);
					if (IsInterior(mobile.ToCell, first, last, y))
						legVisitedColumns |= 1 << (mobile.ToCell.X - first);
					legInteriorSamples++;
					if (legInteriorSamples == 1)
						Checkpoint("Entered elevated interior.");

					var currentCell = world.Map.CellContaining(mobile.CenterPosition);
					if (!legMiddleCaptured && currentCell.X == (first + last) / 2 &&
						Math.Abs(currentCell.Y - y) <= 1 &&
						(mobile.CenterPosition - world.Map.CenterOfCell(currentCell)).HorizontalLengthSquared <= 256 * 256)
					{
						legMiddleCaptured = true;
						midSpanCheckpoints++;
						Checkpoint($"Tank physically at mid-span cell {currentCell}, z={mobile.CenterPosition.Z}, both movement layers elevated.");
					}
				}

				if (mobile.FromCell == destination && mobile.ToCell == destination && unit.IsIdle)
				{
					if (legInteriorSamples == 0 || legVisitedColumns != (1 << (last - first + 1)) - 1)
					{
						Finish(false, $"Reached {destination} without observing every bridge interior column in {phase}.");
						return;
					}

					if (phase == "intact-forward")
					{
						intactForwardSamples = legInteriorSamples;
						BeginLeg("intact-reverse", new CPos(134, 28));
					}
					else if (phase == "intact-reverse")
					{
						intactReverseSamples = legInteriorSamples;
						PrepareRepair();
					}
					else
					{
						repairedSamples = legInteriorSamples;
						if (lifecycle)
						{
							if (phase == "cycle-forward") { BeginLeg("cycle-return", new CPos(109, -6)); return; }
							if (phase == "cycle-return") completedCycles++;
							if (completedCycles == 2)
								Finish(true, "Two real tank-attack / engineer RepairBridge / Move cycles passed, including restored end sprites and deck height.");
							else BeginDestruction();
						}
						else Finish(true, "Real Move orders crossed intact bridge both ways and the repaired bridge; all interior samples stayed on deck.");
					}
				}
			}
			catch (Exception e)
			{
				Finish(false, e.ToString());
			}
		}

		void Prepare()
		{
			var placeholders = world.WorldActor.Info.TraitInfos<ElevatedBridgePlaceholderInfo>().ToArray();
			if (world.Map.Title != "xmp02t2" ||
				!placeholders.Any(p => Matches(p, new CPos(134, 27), 6)) ||
				!placeholders.Any(p => Matches(p, new CPos(100, -7), 9)))
			{
				Finish(false, "Audit requires the imported retail xmp02t2 map and its expected two height-8 X bridge footprints.");
				return;
			}

			if (world.LocalPlayer == null || world.LocalPlayer.NonCombatant)
			{
				Finish(false, "A local playable owner is required for real Move orders.");
				return;
			}

			deckZ = 8 * world.Map.CellHeightStep.Length;
			var unitInfo = world.Map.Rules.Actors["mtnk"].TraitInfo<MobileInfo>();
			if (!unitInfo.CanEnterCell(world, null, new CPos(134, 28)))
			{
				Finish(false, "The intact bridge starting bank is occupied or impassable.");
				return;
			}

			world.AddFrameEndTask(w =>
			{
				if (completed)
					return;
				unit = w.CreateActor("mtnk", new TypeDictionary
				{
					new OwnerInit(w.LocalPlayer), new LocationInit(new CPos(134, 28)),
					new FacingInit(WAngle.Zero), new SpawnedByMapInit(),
				});
				mobile = unit.Trait<Mobile>();
				BeginLeg("intact-forward", new CPos(140, 28));
			});
		}

		static bool Matches(ElevatedBridgePlaceholderInfo p, CPos location, int length) =>
			p.Location == location && p.Length == length && p.Height == 8 && p.Orientation == ElevatedBridgePlaceholderOrientation.X;

		static bool IsInterior(CPos cell, int first, int last, int y) => cell.X >= first && cell.X <= last && Math.Abs(cell.Y - y) <= 1;

		int CountPassable(int first, int last, int y)
		{
			var count = 0;
			for (var x = first; x <= last; x++)
				if (mobile.CanEnterCell(new CPos(x, y, BridgeLayer), check: BlockedByActor.None))
					count++;
			return count;
		}

		void BeginLeg(string nextPhase, CPos target)
		{
			phase = nextPhase;
			destination = target;
			legInteriorSamples = 0;
			legVisitedColumns = 0;
			legMiddleCaptured = false;
			world.IssueOrder(new Order("Move", unit, Target.FromCell(world, destination), false));
			Checkpoint($"Issued Move to {destination}; awaiting physical arrival and elevated interior evidence.");
		}

		void PrepareRepair()
		{
			brokenBlockedCells = 4 - CountPassable(103, 106, -6);
			if (brokenBlockedCells != 4)
			{
				Finish(false, $"Expected all four destroyed bridge cells to block movement; blocked={brokenBlockedCells}.");
				return;
			}

			brokenEnd102Sequence = BridgeSequenceAt(new CPos(102, -6));
			brokenEnd107Sequence = BridgeSequenceAt(new CPos(107, -6));
			if (brokenEnd102Sequence != "bdead" || brokenEnd107Sequence != "adead")
			{
				Finish(false, $"Broken bridge end art must show bdead/adead (retail frames 8/7): {brokenEnd102Sequence}/{brokenEnd107Sequence}.");
				return;
			}

			var segment = world.Actors.FirstOrDefault(a => a.Info.Name == "bridge1.destroyed" && a.Location == new CPos(103, -6));
			var hut = world.Actors.Select(a => a.TraitOrDefault<BridgeHut>())
				.FirstOrDefault(h => h != null && segment != null && h.ContainsSegmentActor(segment));
			if (hut == null || !mobile.CanEnterCell(new CPos(100, -6)))
			{
				Finish(false, "No connected repair hut, or repaired-bridge starting bank is occupied/impassable.");
				return;
			}

			// Fixture setup between separate bridges, never counted as traversal evidence.
			unit.CancelActivity();
			mobile.SetPosition(unit, new CPos(100, -6));
			phase = "repair-wait";
			hut.Repair(unit);
			Checkpoint("Four destroyed interior cells blocked; relocated audit tank to second bank and invoked connected BridgeHut.Repair.");
		}

		void BeginDestruction()
		{
			attackTarget = world.Actors.FirstOrDefault(a => a.Info.Name == "bridge1" && a.Location == new CPos(106, -6));
			if (attackTarget == null) { Finish(false, "No restored span to attack."); return; }
			attackHealth = attackTarget.Trait<IHealth>();
			attackInitialHp = attackHealth.HP;
			attackDamageObserved = false;
			cycleRepairedAt = -1;
			cycleDestroyedAt = -1;
			phase = "cycle-attack";
			world.IssueOrder(new Order("ForceAttack", unit, Target.FromActor(attackTarget), false));
			Checkpoint($"Cycle {completedCycles + 1}: tank ordered to fire at bridge, HP={attackInitialHp}.");
		}

		void TickLifecycle()
		{
			if (phase == "cycle-attack")
			{
				attackDamageObserved |= attackHealth.HP < attackInitialHp;
				if (ticks % 100 == 0) { detail = $"Attack cycle {completedCycles + 1}: HP={attackHealth.HP}; tank={unit.Location}; idle={unit.IsIdle}."; WriteEvidence(); }
				var broken = world.Actors.FirstOrDefault(a => a.Info.Name == "bridge1.destroyed" && a.Location == new CPos(106, -6));
				if (broken == null) return;
				unit.CancelActivity();
				if (cycleDestroyedAt < 0) cycleDestroyedAt = ticks;
				// Hut references refresh on the next world tick after actor replacement.
				if (ticks - cycleDestroyedAt < 2) return;
				if (!attackDamageObserved || mobile.CanEnterCell(new CPos(106, -6, BridgeLayer), check: BlockedByActor.None))
				{ Finish(false, "Attack did not record damage or destroyed cell stayed passable."); return; }
				unit.CancelActivity();
				var hutActor = world.Actors.FirstOrDefault(a => a.TraitOrDefault<BridgeHut>()?.ContainsSegmentActor(broken) == true);
				if (hutActor == null) { Finish(false, "Destroyed bridge lost its hut association."); return; }
				var info = world.Map.Rules.Actors["engineer"].TraitInfo<MobileInfo>();
				var spawn = world.Map.FindTilesInCircle(hutActor.Location, 4)
					.Where(c => c != hutActor.Location && info.CanEnterCell(world, null, c))
					.OrderBy(c => (c - hutActor.Location).LengthSquared).FirstOrDefault();
				phase = "cycle-engineer";
				Checkpoint($"Cycle {completedCycles + 1}: bridge shot down, cell blocked; engineer will approach hut at {hutActor.Location} from {spawn}.");
				world.AddFrameEndTask(w =>
				{
					engineer = w.CreateActor("engineer", new TypeDictionary { new OwnerInit(w.LocalPlayer), new LocationInit(spawn), new SpawnedByMapInit() });
					w.IssueOrder(new Order("RepairBridge", engineer, Target.FromActor(hutActor), false));
					engineerOrders++;
				});
				return;
			}

			var restored = world.Actors.FirstOrDefault(a => a.Info.Name == "bridge1" && a.Location == new CPos(106, -6));
			if (restored == null || CountPassable(103, 106, -6) != 4) return;
			if (cycleRepairedAt < 0) cycleRepairedAt = ticks;
			if (ticks - cycleRepairedAt < 2) return;
			if (engineer == null || !engineer.Disposed || restored.Trait<IHealth>().HP != restored.Trait<IHealth>().MaxHP ||
				BridgeSequenceAt(new CPos(105, -6)) != "idle" || BridgeSequenceAt(new CPos(107, -6)) != "idle")
			{ Finish(false, "Engineer not consumed, health not restored, or adjacent end sprites not idle."); return; }
			Checkpoint($"Cycle {completedCycles + 1}: engineer entered hut and was consumed; health, passability and neighboring sprites restored.");
			// The tank starts at the opposite bank; return across the restored span.
			BeginLeg("cycle-forward", new CPos(100, -6));
		}

		string BridgeSequenceAt(CPos cell)
		{
			var actor = world.Actors.FirstOrDefault(a => a.Info.Name == "bridge1" && a.Location == cell);
			return actor?.TraitsImplementing<WithSpriteBody>().FirstOrDefault()?.DefaultAnimation.CurrentSequence?.Name ?? "missing";
		}

		void TickArtSweep()
		{
			phase = "art-sweep";
			if (ticks < 25) return;
			artSweepCells ??= world.WorldActor.Info.TraitInfos<ElevatedBridgePlaceholderInfo>()
				.SelectMany(span => span.EndCells().Where((_, index) => index < 2))
				.Take(64).ToArray();
			var index = (ticks - 25) / 30;
			if (index >= artSweepCells.Length)
			{
				Finish(artSweepCells.Length > 0, "Art sweep captured bridge ends; visual inspection is required (no movement assertion).");
				return;
			}

			if ((ticks - 25) % 30 != 0) return;
			var cell = artSweepCells[index];
			renderer.Viewport.Center(world.Map.CenterOfCell(cell));
			Checkpoint($"Art sweep {index}: bridge endpoint {cell}.");
			File.AppendAllText(Path.Combine(directory, "art-sweep.txt"), $"{ticks}: {cell}\n");
		}

		void Checkpoint(string message)
		{
			detail = message;
			File.AppendAllText(Path.Combine(directory, "checkpoints.txt"), $"{ticks}: {message}\n");
			checkpoints++;
			if (unit != null)
				renderer.Viewport.Center(unit.CenterPosition);
			if (screenshots)
				Game.TakeScreenshot();
			WriteEvidence();
		}

		public void AbortForWorldDisposal()
		{
			if (!completed)
				Finish(false, "World disposed before audit completion.");
		}

		void Finish(bool success, string message)
		{
			if (completed)
				return;
			completed = true;
			passed = success;
			detail = message;
			WriteEvidence();
			Log.Write("perf", $"Bridge audit {(success ? "PASSED" : "FAILED")}: {message}; evidence={directory}");
			if (exitWhenComplete)
				Game.Exit();
		}

		void WriteEvidence()
		{
			var json = JsonSerializer.Serialize(new
			{
				SchemaVersion = 1, LifecycleCycles = completedCycles, EngineerRepairOrders = engineerOrders, AttackDamageObserved = attackDamageObserved, MapUid = world.Map.Uid, MapTitle = world.Map.Title,
				Completed = completed, Passed = passed, Phase = phase, Detail = detail, Ticks = ticks,
				TimeoutTicks = MaximumTicks, TraceSamples = traceCount, DeckZ = deckZ, Checkpoints = checkpoints,
				CurrentLegVisitedColumnsMask = legVisitedColumns, MidSpanCheckpoints = midSpanCheckpoints,
				BridgeEndSequencesBeforeRepair = new { At102Minus6 = brokenEnd102Sequence, At107Minus6 = brokenEnd107Sequence },
				BridgeEndSequencesAfterRepair = new { At102Minus6 = repairedEnd102Sequence, At107Minus6 = repairedEnd107Sequence },
				IntactForwardInteriorSamples = intactForwardSamples, IntactReverseInteriorSamples = intactReverseSamples,
				BrokenBlockedCells = brokenBlockedCells, RepairedPassableCells = repairedPassableCells,
				RepairedInteriorSamples = repairedSamples,
				FixtureRelocation = "Between intact-reverse and repair-wait only; not counted as movement evidence",
			}, new JsonSerializerOptions { WriteIndented = true });
			using (var stream = new FileStream(Path.Combine(directory, "summary.json"), FileMode.Create, FileAccess.Write, FileShare.Read))
			{
				var bytes = Encoding.UTF8.GetBytes(json);
				stream.Write(bytes, 0, bytes.Length);
				stream.Flush(true);
			}

			using var csv = new FileStream(Path.Combine(directory, "trajectory.csv"), FileMode.Create, FileAccess.Write, FileShare.Read);
			using var writer = new StreamWriter(csv, new UTF8Encoding(false), 4096, true);
			writer.WriteLine("tick,phase,from_x,from_y,from_layer,to_x,to_y,to_layer,center_x,center_y,center_z,ground_z,deck_z");
			for (var i = 0; i < traceCount; i++)
			{
				var p = trace[i];
				writer.WriteLine(FormattableString.Invariant($"{p.Tick},{p.Phase},{p.From.X},{p.From.Y},{p.From.Layer},{p.To.X},{p.To.Y},{p.To.Layer},{p.Center.X},{p.Center.Y},{p.Center.Z},{p.GroundZ},{deckZ}"));
			}

			writer.Flush();
			csv.Flush(true);
		}
	}
}

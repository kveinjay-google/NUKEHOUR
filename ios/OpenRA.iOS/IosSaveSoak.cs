#nullable enable
using OpenRA;
using OpenRA.Mods.Common.Traits.Render;
using OpenRA.Mods.Common.Traits;
using OpenRA.Mods.Common.Widgets;
using OpenRA.Network;
using OpenRA.Primitives;
using OpenRA.Traits;
using OpenRA.Widgets;

namespace OpenRA.iOS;

// Explicitly launched device acceptance, never enabled by a saved preference.
// Lives outside the synchronized world and is not part of a save's object graph.
internal sealed class IosSaveSoak
{
    readonly string log;
    readonly string name = "device-soak-" + DateTime.UtcNow.ToString("yyyyMMdd-HHmmss");
    readonly DateTime deadline = DateTime.UtcNow.AddMinutes(15);
    readonly HashSet<uint> baseline = new();
    readonly HashSet<uint> moved = new();
    readonly string[] buildingTypes = { "gapowr", "gaweap", "garefn", "gatech", "gapile", "gapowr" };
    readonly string[] infantryTypes = { "e1", "ggi", "engineer" };
    readonly string[] vehicleTypes = { "mtnk", "fv" };
    string phase = "initial";
    int lastTick = -1, nextOrder, buildings, infantry, vehicles, round, partialTick;
    int expectedTick, expectedHash;
    string[] expectedActors = Array.Empty<string>(), expectedQueues = Array.Empty<string>();
    bool saveComplete, stopped;
    public bool IsFinished => stopped;
    public bool Passed { get; private set; }
    int continuationInfantry, continuationVehicles;
    string? pendingBuilding;
    HashSet<uint> priorBuildings = new();
    int infantryBatch, vehicleBatch, pendingSince, heartbeat;
    Widget? browser;

    public static IosSaveSoak? Create()
    {
        if (Environment.GetEnvironmentVariable("OPENRA_IOS_SAVE_SOAK") != "1" ||
            Environment.GetEnvironmentVariable("OPENRA_IOS_AUTOTEST_SAVE") != "large-save-qa-20261210.orasav")
            return null;
        return new IosSaveSoak();
    }

    IosSaveSoak()
    {
        log = Path.Combine(Platform.SupportDir, "Logs", name + ".log");
        Directory.CreateDirectory(Path.GetDirectoryName(log)!);
        Game.AfterGameStart += Restored;
        Note("START bounded single-player production/save acceptance");
    }

    void Note(string message) => File.AppendAllText(log, DateTime.UtcNow.ToString("O") + " " + message + "\n");
    static ProductionQueue Queue(World w, string type) => w.LocalPlayer.PlayerActor.TraitsImplementing<ProductionQueue>().Single(q => q.Info.Type == type);
    static string[] Actors(World w) => w.Actors.OrderBy(a => a.ActorID).Select(a => $"{a.ActorID}|{a.Info.Name}|{a.Owner?.InternalName}|{a.OccupiesSpace?.CenterPosition}|{a.TraitOrDefault<IHealth>()?.HP}|{a.CurrentActivity?.GetType().FullName}").ToArray();
    static string[] Queues(World w) => w.LocalPlayer.PlayerActor.TraitsImplementing<ProductionQueue>().OrderBy(q => q.Info.Type)
        .SelectMany(q => q.AllQueued().Select(i => $"{q.Info.Type}|{i.Item}|{i.RemainingTime}|{i.TotalTime}|{i.RemainingCost}|{i.ResourcesPaid}|{i.Done}")).ToArray();
    static void Issue(Order o) => Game.ActiveOrderManager.IssueOrder(o);
    static void Click(Widget widget)
    {
        var b = widget.RenderBounds;
        var point = new int2(b.Left + b.Width / 2, b.Top + b.Height / 2);
        foreach (var e in new[] { MouseInputEvent.Down, MouseInputEvent.Up })
            if (!Ui.HandleInput(new MouseInput(e, MouseButton.Left, point, int2.Zero, Modifiers.None, 1), synthetic: true))
                throw new InvalidOperationException("Button input rejected: " + widget.Id);
    }

    void Restored()
    {
        if (phase != "loading") return;
        try
        {
            var w = Game.ActiveOrderManager.World;
            if (w.WorldTick != expectedTick || w.SyncHash() != expectedHash ||
                !Actors(w).SequenceEqual(expectedActors) || !Queues(w).SequenceEqual(expectedQueues))
                throw new InvalidOperationException("Restored world/tick/hash/actors/production differs from saved checkpoint");
            Note($"RESTORE PASS round={round} tick={w.WorldTick} actors={expectedActors.Length} hash={expectedHash}");
            Game.Renderer.SaveScreenshot(Path.Combine(Platform.SupportDir, "Logs", name + $"-restored-{round}.png"));
            round++;
            continuationInfantry = w.Actors.Count(a => a.Owner == w.LocalPlayer && !baseline.Contains(a.ActorID) && a.Info.HasTraitInfo<WithInfantryBodyInfo>());
            continuationVehicles = w.Actors.Count(a => a.Owner == w.LocalPlayer && !baseline.Contains(a.ActorID) && vehicleTypes.Contains(a.Info.Name));
            phase = round == 2 ? "continuation" : "resume";
            nextOrder = w.WorldTick + 20;
            lastTick = -1;
        }
        catch (Exception e) { Fail(e); }
    }

    void Fail(Exception e)
    {
        Note("FAIL " + e);
        stopped = true;
        Game.AfterGameStart -= Restored;
    }

    public void Tick()
    {
        if (stopped) return;
        try { Step(); } catch (Exception e) { Fail(e); }
    }

    void Step()
    {
        if (DateTime.UtcNow > deadline) throw new TimeoutException($"phase={phase} buildings={buildings} infantry={infantry} vehicles={vehicles}");
        var w = Game.ActiveOrderManager?.World;
        if (w == null || w.Type != WorldType.Regular || w.IsLoadingGameSave || w.LocalPlayer == null) return;
        if (phase == "saving")
        {
            if (!saveComplete) return;
            if (browser == null || browser.Get<ButtonWidget>("SAVE_BUTTON").IsDisabled()) return;
            Note("SAVE UI completed; loading through browser");
            Click(browser.Get("CANCEL_BUTTON"));
            Game.Disconnect();
            browser = Ui.OpenWindow("GAMESAVE_BROWSER_PANEL", new WidgetArgs { { "isSavePanel", false }, { "world", null }, { "onExit", () => { } }, { "onStart", () => { } } });
            var row = browser.Get<ScrollPanelWidget>("GAME_LIST").Children.OfType<ScrollItemWidget>()
                .Single(r => Path.GetFileName(r.ItemKey) == name + $"-{round}.orasav");
            Click(row);
            phase = "loading";
            Click(browser.Get("LOAD_BUTTON"));
            return;
        }
        if (phase == "loading") return;
        if (phase == "initial")
        {
            if (w.Map.Uid != "1469c917381b61bc450580d4b05602877ea81cf0" || w.LobbyInfo.NonBotPlayers.Count() != 1)
                throw new InvalidOperationException("Refusing to modify a world other than the isolated QA fixture");
            foreach (var a in w.Actors) baseline.Add(a.ActorID);
            var dev = w.LocalPlayer.PlayerActor.Trait<DeveloperMode>();
            if (!dev.Enabled) throw new InvalidOperationException("Single-player debug commands unavailable");
            if (!dev.FastBuild) Issue(new Order("DevAll", w.LocalPlayer.PlayerActor, false) { ExtraData = 1000000 });
            phase = "grow";
            nextOrder = w.WorldTick + 20;
            Note($"BASELINE tick={w.WorldTick} actors={baseline.Count}");
        }
        if (w.Paused) { if (w.PredictedPaused) w.SetPauseState(false); return; }
        if (w.WorldTick == lastTick || w.WorldTick < nextOrder) return;
        lastTick = w.WorldTick;
        if (w.WorldTick >= heartbeat) { Note($"PROGRESS phase={phase} tick={w.WorldTick} buildings={buildings} infantry={infantry} vehicles={vehicles} pending={pendingBuilding}"); heartbeat = w.WorldTick + 250; }
        nextOrder = w.WorldTick + 8;
        var owned = w.Actors.Where(a => a.Owner == w.LocalPlayer && a.IsInWorld && !a.IsDead && !baseline.Contains(a.ActorID)).ToArray();
        infantry = owned.Count(a => a.Info.HasTraitInfo<WithInfantryBodyInfo>());
        vehicles = owned.Count(a => vehicleTypes.Contains(a.Info.Name));
        foreach (var a in owned.Where(a => a.TraitOrDefault<Mobile>() != null && !moved.Contains(a.ActorID)))
        {
            var mobile = a.Trait<Mobile>();
            var target = w.Map.FindTilesInCircle(a.Location, 18).Reverse().FirstOrDefault(c => mobile.CanEnterCell(c) && !w.ActorMap.GetActorsAt(c).Any());
            Issue(new Order("Move", a, Target.FromCell(w, target), false));
            moved.Add(a.ActorID);
        }
        if (phase == "continuation")
        {
            if (infantry <= continuationInfantry || vehicles <= continuationVehicles) { Feed(w, "Infantry", "e1", 4); Feed(w, "Vehicle", "mtnk", 2); return; }
            Note($"PASS completed two save/load cycles with continued production/control; buildings={buildings} infantry={infantry} vehicles={vehicles} tick={w.WorldTick}");
            Game.Renderer.SaveScreenshot(Path.Combine(Platform.SupportDir, "Logs", name + "-complete.png"));
            Passed = true;
            stopped = true;
            Game.AfterGameStart -= Restored;
            return;
        }
        if (phase == "resume")
        {
            if (!w.LocalPlayer.PlayerActor.Trait<DeveloperMode>().FastBuild) Issue(new Order("DevFastBuild", w.LocalPlayer.PlayerActor, false));
            phase = "grow";
            return;
        }
        if (phase == "partial")
        {
            Feed(w, "Infantry", "e1", 8);
            Feed(w, "Vehicle", "mtnk", 4);
            Feed(w, "Building", "gapowr", 1);
            var item = Queue(w, "Infantry").CurrentItem();
            if (w.WorldTick - partialTick < 20 || item == null || !item.Started || item.Done || item.RemainingTime >= item.TotalTime) return;
            saveComplete = false;
            phase = "saving";
            w.GameSaveCompleted += Saved;
            browser = Ui.OpenWindow("GAMESAVE_BROWSER_PANEL", new WidgetArgs { { "isSavePanel", true }, { "world", w }, { "onExit", () => { } }, { "onStart", () => { } } });
            browser.Get<TextFieldWidget>("SAVE_TEXTFIELD").Text = name + $"-{round}";
            Click(browser.Get("SAVE_BUTTON"));
            Note($"SAVE requested round={round} buildings={buildings} infantry={infantry} vehicles={vehicles} tick={w.WorldTick}");
            return;
        }
        if (!w.LocalPlayer.PlayerActor.Trait<DeveloperMode>().FastBuild) throw new InvalidOperationException("Fast build did not activate");
        if (buildings >= 48 + round * 8 && infantry >= 256 + round * 32 && vehicles >= 96 + round * 16)
        {
            Issue(new Order("DevFastBuild", w.LocalPlayer.PlayerActor, false));
            phase = "partial";
            partialTick = w.WorldTick;
            Note($"GROWN buildings={buildings} infantry={infantry} vehicles={vehicles}; disable fast build to retain partial queues");
            return;
        }
        if (infantry < 256 + round * 32) Feed(w, "Infantry", infantryTypes[infantryBatch++ % infantryTypes.Length], 8);
        if (vehicles < 96 + round * 16) Feed(w, "Vehicle", vehicleTypes[vehicleBatch++ % vehicleTypes.Length], 4);
        if (pendingBuilding != null)
        {
            var placed = owned.FirstOrDefault(a => a.Info.Name == pendingBuilding && !priorBuildings.Contains(a.ActorID));
            if (placed == null)
            {
                if (w.WorldTick - pendingSince < 60) return;
                Note("RETRY placement blocked by moving actor: " + pendingBuilding);
                pendingBuilding = null;
            }
            else
            {
            buildings++;
            Note($"BUILD placed={buildings} type={pendingBuilding} actor={placed.ActorID} tick={w.WorldTick} infantry={infantry} vehicles={vehicles}");
            pendingBuilding = null;
            }
        }
        if (buildings >= 48 + round * 8) return;
        var queue = Queue(w, "Building");
        var current = queue.CurrentItem();
        if (current == null) { Feed(w, "Building", buildingTypes[buildings % buildingTypes.Length], 1); return; }
        if (!current.Done) return;
        var def = w.Map.Rules.Actors[current.Item];
        var info = def.TraitInfo<BuildingInfo>();
        var location = w.Map.AllCells.FirstOrDefault(c => w.CanPlaceBuilding(c, def, info, null) && info.IsCloseEnoughToBase(w, w.LocalPlayer, def, c) &&
            !w.Map.FindTilesInCircle(c, 4).Any(t => w.ActorMap.GetActorsAt(t).Any(a => a.Info.HasTraitInfo<BuildingInfo>())));
        if (!w.CanPlaceBuilding(location, def, info, null)) throw new InvalidOperationException("No unobstructed construction site");
        priorBuildings = owned.Select(a => a.ActorID).ToHashSet();
        pendingBuilding = current.Item;
        pendingSince = w.WorldTick;
        Issue(new Order("PlaceBuilding", w.LocalPlayer.PlayerActor, Target.FromCell(w, location), false) { TargetString = current.Item, ExtraData = queue.Actor.ActorID });
    }

    void Saved(bool success)
    {
        var w = Game.ActiveOrderManager.World;
        w.GameSaveCompleted -= Saved;
        if (!success) { Fail(new InvalidOperationException("Normal save operation failed")); return; }
        expectedTick = w.WorldTick;
        expectedHash = w.SyncHash();
        expectedActors = Actors(w);
        expectedQueues = Queues(w);
        Note($"SAVE PASS round={round} tick={expectedTick} actors={expectedActors.Length} hash={expectedHash}");
        saveComplete = true;
    }

    void Feed(World w, string type, string actor, int count)
    {
        var q = Queue(w, type);
        if (q.AllQueued().Any()) return;
        var info = w.Map.Rules.Actors[actor];
        if (!q.BuildableItems().Contains(info) || !q.CanQueue(info, out _, out _)) return;
        Issue(Order.StartProduction(q.Actor, actor, count));
    }
}

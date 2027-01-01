using Godot;
using VesperInquest.Core;
using VesperInquest.TestSupport;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

/// <summary>
/// Real-input Game2D playtest: drives Game2D.tscn with viewport mouse and
/// keyboard events, captures milestone screenshots, writes report.json, and
/// fuzzes multiple seeds for softlocks and runtime errors.
/// </summary>
public partial class Game2DRealInputSuite : Node
{
    static readonly Regex OddsLeak = new(
        @"target\s+\d|\b\d+\s*%|\bodds\b|difficulty\s*[+\-−]?\d",
        RegexOptions.IgnoreCase);

    public override async void _Ready()
    {
        var options = PlaytestOptions.Parse();
        if (!options.Valid)
        {
            GD.Print("GAME2D REAL INPUT FAIL: " + options.Error);
            GetTree().Quit(2);
            return;
        }
        PrepareArtifactDir(options);
        Directory.CreateDirectory(options.ArtifactDir);
        if (!string.IsNullOrWhiteSpace(options.ScreenshotDir))
            Directory.CreateDirectory(options.ScreenshotDir);

        var report = new PlaytestReport
        {
            Mode = options.Mode,
            Seed = options.Seed,
            ViewportWidth = options.Width,
            ViewportHeight = options.Height,
            Headless = DisplayServer.GetName().Equals("headless", StringComparison.OrdinalIgnoreCase),
            ScreenshotDir = options.ScreenshotDir,
        };

        var failures = 0;
        try
        {
            if (options.Mode is "walk" or "all")
            {
                foreach (var resolution in options.Resolutions)
                {
                    var name = $"walkthrough {resolution.Width}x{resolution.Height}";
                    var scenario = await RunScenario(name, options, resolution.Width, resolution.Height, options.Seed,
                        harness => Walkthrough(harness, options, report, true, resolution.Width, resolution.Height));
                    report.Scenarios.Add(scenario);
                    if (scenario.Status != "pass") failures++;

                    var defeatName = $"defeat retry window {resolution.Width}x{resolution.Height}";
                    var defeat = await RunScenario(defeatName, options, resolution.Width, resolution.Height, options.Seed,
                        harness => CheckDefeatClearsLeave(harness, report, true, resolution.Width, resolution.Height));
                    report.Scenarios.Add(defeat);
                    if (defeat.Status != "pass") failures++;
                }
            }

            if (options.Mode is "fuzz" or "all")
            {
                var probeScenario = RunInvalidActionProbes(report);
                report.Scenarios.Add(probeScenario);
                if (probeScenario.Status != "pass") failures++;

                for (var i = 0; i < options.FuzzSeeds; i++)
                {
                    var seed = options.Seed + 17 * (i + 1);
                    var name = $"fuzz seed {seed}";
                    var fuzz = new FuzzSeedResult { Seed = seed, MaxSteps = options.FuzzSteps };
                    var scenario = await RunScenario(name, options, options.Width, options.Height, seed,
                        harness => FuzzWalk(harness, seed, options.FuzzSteps, fuzz));
                    fuzz.Status = scenario.Status;
                    fuzz.Error = scenario.Error;
                    report.Fuzz.Add(fuzz);
                    report.Scenarios.Add(scenario);
                    if (scenario.Status != "pass") failures++;
                }
            }
        }
        catch (Exception ex)
        {
            failures++;
            report.Errors.Messages.Add(ex.ToString());
            GD.Print("GAME2D REAL INPUT FAIL: " + ex);
        }

        report.Errors.Unhandled = report.Scenarios.Count(row => row.Status != "pass" && (row.Error ?? "").Contains("Exception", StringComparison.OrdinalIgnoreCase));
        report.Errors.Ui = report.Scenarios.Sum(row => row.UiErrors.Count);
        if (report.Scenarios.Count == 0)
        {
            failures++;
            report.Errors.Messages.Add("no scenarios executed");
        }
        report.Status = failures == 0 ? "pass" : "fail";
        report.ScreenshotsAvailable = report.Screenshots.Count > 0;
        var reportPath = string.IsNullOrWhiteSpace(options.ReportPath)
            ? Path.Combine(options.ArtifactDir, "report.json")
            : options.ReportPath;
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(reportPath)) ?? options.ArtifactDir);
        File.WriteAllText(reportPath, JsonSerializer.Serialize(report, new JsonSerializerOptions
        {
            WriteIndented = true,
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        }));
        GD.Print("GAME2D REAL INPUT REPORT: " + reportPath);

        if (failures == 0)
        {
            GD.Print("GAME2D REAL INPUT ALL PASSED");
            GetTree().Quit(0);
        }
        else
        {
            GD.Print($"GAME2D REAL INPUT FAILED: {failures} scenario(s) failed");
            GetTree().Quit(1);
        }
    }

    static void PrepareArtifactDir(PlaytestOptions options)
    {
        Directory.CreateDirectory(options.ArtifactDir);
        var reportPath = string.IsNullOrWhiteSpace(options.ReportPath)
            ? Path.Combine(options.ArtifactDir, "report.json")
            : options.ReportPath;
        if (File.Exists(reportPath))
            File.Delete(reportPath);
        if (!string.IsNullOrWhiteSpace(options.ScreenshotDir) && Directory.Exists(options.ScreenshotDir))
        {
            foreach (var png in Directory.GetFiles(options.ScreenshotDir, "*.png", SearchOption.AllDirectories))
                File.Delete(png);
        }
    }

    async Task<ScenarioResult> RunScenario(
        string name,
        PlaytestOptions options,
        int width,
        int height,
        int seed,
        Func<Game2DRealInputHarness, Task> run)
    {
        var scenario = new ScenarioResult
        {
            Name = name,
            ViewportWidth = width,
            ViewportHeight = height,
            Seed = seed,
        };
        Game2DRealInputHarness? harness = null;
        try
        {
            harness = await Game2DRealInputHarness.Boot(this, seed, width, height);
            scenario.ViewportWidth = (int)harness.ViewportSize().X;
            scenario.ViewportHeight = (int)harness.ViewportSize().Y;
            await run(harness);
            scenario.UiErrors.AddRange(harness.Errors);
            harness.Assert(harness.Errors.Count == 0, "Game2D reported UI errors: " + string.Join(" | ", harness.Errors));
            scenario.Status = "pass";
            GD.Print($"GAME2D REAL INPUT OK: {name}");
        }
        catch (Exception e)
        {
            scenario.Status = "fail";
            scenario.Error = e.ToString();
            scenario.ErrorCategory = (e is FuzzStepReportedException
                ? (e.Message.StartsWith("HARNESS ERROR", StringComparison.Ordinal) ? FuzzErrorKind.Harness : FuzzErrorKind.Game)
                : FuzzErrorClassifier.Classify(e)) == FuzzErrorKind.Harness ? "harness" : "game";
            if (harness is not null) scenario.UiErrors.AddRange(harness.Errors);
            GD.Print($"GAME2D REAL INPUT FAIL: {name}: {e.Message}");
        }
        finally
        {
            harness?.Dispose();
        }
        return scenario;
    }

    async Task Walkthrough(Game2DRealInputHarness h, PlaytestOptions options, PlaytestReport report, bool capture, int width, int height)
    {
        await Milestone(h, report, capture, "00_title.png", "title", width, height);
        h.Assert(h.Screen == ShellScreen.Title, "cold start did not open the title screen");
        h.Assert(h.ButtonLabels().Any(label => label.Contains("Start New Emberreach Campaign")), "New Game missing");

        await h.FinishCharGen();
        h.Assert(h.Ui.ExploreVisible, "isometric exploration room was not shown");
        h.Assert(h.Ui.ExplorationSidebarCollapsed, "exploration sidebar stayed open");
        h.Assert(!h.Ui.ConversationPanelVisible, "conversation panel opened during free exploration");
        h.Assert(!h.Ui.MapClickBlocked(), "a full-rect Stop control blocked the exploration map: " + h.Ui.FirstBlockingFullRect());
        await Milestone(h, report, capture, "01_study.png", "study", width, height);
        await CheckExitLabels(h, "Magister's Study");

        await h.AssertMenuLayout($"menu {h.ViewportSize().X:0}x{h.ViewportSize().Y:0}");
        await h.OpenMenuAction("Safe House");
        h.Assert(h.Screen == ShellScreen.Hub, "Safe House menu action did not open the hub");
        h.Assert(h.Ui.ExploreVisible, "Safe House isometric room was not shown");
        h.Assert(h.Ui.ExplorationSidebarCollapsed, "Safe House sidebar stayed open");
        await Milestone(h, report, capture, "01_safe_house.png", "safe house", width, height);
        await CheckExitLabels(h, "Safe House");

        var downtime = h.Ui.Explore.View.Interactables.FirstOrDefault(item => item.Action == "downtime");
        h.Assert(downtime is not null, "Downtime board hotspot missing");
        await h.ClickExploreTile(downtime!.X, downtime.Y);
        h.Assert(h.Ui.ActionPopupVisible, "Downtime board click did not open an action popup");
        await h.ClickButton("Downtime");
        h.Assert(h.Ui.StationPanelVisible, "Safe House station panel did not open");
        h.Assert(h.ButtonLabels().Any(label => label == "Close"), "Safe House station Close button missing");
        var brenToggle = h.VisibleButtons().FirstOrDefault(button => button.Text.Contains("Acolyte Bren"));
        h.Assert(brenToggle is not null, "Safe House station panel hid the Bren duty toggle");
        var stationView = h.ViewportSize();
        h.Assert(brenToggle!.GetGlobalRect().Position.Y >= 0
            && brenToggle.GetGlobalRect().End.Y <= stationView.Y,
            "Bren duty toggle is outside the visible station panel: " + brenToggle.GetGlobalRect());
        await Milestone(h, report, capture, "02_station_panel.png", "station panel", width, height);
        await h.ClickButton("Close");
        h.Assert(!h.Ui.StationPanelVisible, "Close did not hide the Safe House station panel");
        h.Assert(h.Screen == ShellScreen.Hub, "Close left the Safe House");
        h.Assert(h.Ui.ExplorationSidebarCollapsed, "Safe House sidebar stayed open after Close");
        h.Assert(!h.Ui.MapClickBlocked(), "a full-rect Stop control blocked the Safe House map after Close: " + h.Ui.FirstBlockingFullRect());

        await h.OpenMenuAction("Leave the Safe House");
        h.Assert(h.Screen == ShellScreen.Case, "Leave did not return to the case");

        h.Assert(h.Ui.Explore.View.Actors.Any(actor => actor.Name.Contains("Magister Ivelle")),
            "Magister Ivelle token missing");
        await h.HoverExploreActor("Magister Ivelle");
        var hover = h.Ui.Explore.HoverText;
        h.Assert(hover.Contains("Ivelle", StringComparison.OrdinalIgnoreCase) || hover.Contains("Magister", StringComparison.OrdinalIgnoreCase),
            "hovering Magister Ivelle did not show hover feedback: " + hover);
        h.Assert(!h.Ui.Explore.HoverHighlightsBackgroundTile, "hovering Magister Ivelle highlighted the tile behind her");
        h.Assert(h.Ui.Explore.View.Actors.Count(actor => actor.Name == "Acolyte Bren") == 1,
            "Magister's Study spawned Acolyte Bren more than once");
        await h.ClickExploreActor("Magister Ivelle");
        h.Assert(h.Ui.ActionPopupVisible, "clicking Ivelle's upright body did not open the on-map action popup");
        h.Assert(h.Ui.ExplorationSidebarCollapsed, "sidebar opened before the conversation started");
        h.Assert(h.ButtonLabels().Any(label => label.Contains("Speak with Magister Ivelle")),
            "Speak with Magister Ivelle missing: " + string.Join(" | ", h.ButtonLabels()));
        await Milestone(h, report, capture, "03_npc_popup.png", "npc popup", width, height);

        var prop = h.Ui.Explore.View.Props.FirstOrDefault();
        if (prop is not null)
        {
            await h.PressKey(Key.Escape);
            var centre = IsoMath.TileToScreen(prop.X, prop.Y);
            await h.HoverWorld(h.Ui.Explore, new Vector2(centre.X, centre.Y - 12f));
            h.Assert(!string.IsNullOrWhiteSpace(h.Ui.Explore.HoverText), "hovering a study prop produced no hover label");
        }

        if (!h.Ui.ActionPopupVisible)
            await h.ClickExploreActor("Magister Ivelle");
        await h.ClickButton("Speak with Magister Ivelle");
        h.Assert(h.Ui.ConversationPanelVisible, "conversation panel did not open");
        h.Assert(h.VisibleText().Contains("Conversation with Magister Ivelle"), "dialogue submenu did not open");
        await Milestone(h, report, capture, "04_conversation_panel.png", "conversation panel", width, height);
        await h.ClickButton("Ask why Pier Nine matters");
        h.Assert(h.VisibleText().Contains("Pier Nine"), "Ivelle's answer omitted Pier Nine");
        foreach (var label in h.ButtonLabels())
            h.Assert(!OddsLeak.IsMatch(label), "dialogue choice leaked odds: " + label);
        await h.ClickButton("Finish speaking / Step back");
        h.Assert(!h.Ui.ConversationPanelVisible, "conversation panel stayed open after step back");
        h.Assert(h.Ui.ExplorationSidebarCollapsed, "sidebar stayed open after leaving conversation");

        await TravelToPierNine(h);
        await CheckExitLabels(h, "Pier Nine");
        await CheckHoverPlates(h, "Pier Nine");
        await ClickExploreChoice(h, "plain clothes");
        await h.DismissOutcome();
        h.ForceRoll(100);
        await ClickExploreChoice(h, "Search the pilings");
        h.Assert(h.Ui.OutcomeDrawerVisible, "failed test did not open the outcome drawer");
        h.Assert(h.ContinueButtonCount() <= 1, "outcome drawer showed duplicate Continue buttons");
        h.Assert(h.ButtonLabels().Any(label => label == "Close"), "outcome drawer Close button missing");
        var failed = h.VisibleText();
        h.Assert(!OddsLeak.IsMatch(failed), "failed test leaked odds: " + failed);
        h.Assert(h.Shell.Case().PendingReroll, "failed test did not offer a Lantern-Spark reroll");
        h.Assert(h.ButtonLabels().Any(label => label.Contains("Lantern-Spark")), "Lantern-Spark reroll button missing");
        h.AssertOutcomeActionsUnclipped();
        await CheckExitLabelsDrawerOpen(h, "Pier Nine");
        await Milestone(h, report, capture, "05_outcome_drawer.png", "outcome drawer", width, height);
        await CheckDrawerClickThrough(h);
        await h.ClickButton("Close");
        h.Assert(!h.Ui.OutcomeDrawerVisible, "Close did not dismiss the outcome drawer");
        h.Assert(string.IsNullOrEmpty(h.Ui.ExploreNotice), "closing the drawer repeated the outcome in the notice strip: " + h.Ui.ExploreNotice);
        await Milestone(h, report, capture, "05b_drawer_closed.png", "drawer closed", width, height);
        h.Assert(h.Shell.Case().PendingReroll, "dismissing the drawer spent or cleared the Lantern-Spark reroll");
        h.Assert(h.Ui.RerollRecoverVisible, "Lantern-Spark Reroll recover control missing after dismissing the drawer");
        h.Assert(h.ButtonLabels().Any(label => label == "Lantern-Spark Reroll"), "Lantern-Spark Reroll button missing from the exploration HUD");
        await Milestone(h, report, capture, "06_reroll_hud.png", "reroll hud", width, height);
        await h.ClickButton("Lantern-Spark Reroll");
        h.Assert(h.Ui.OutcomeDrawerVisible, "Lantern-Spark Reroll did not reopen the outcome drawer");
        h.ForceRoll(1);
        await h.ClickButton("Spend Lantern-Spark");
        h.Assert(!h.Shell.Case().PendingReroll, "Lantern-Spark reroll stayed pending after it was spent");
        await h.DismissOutcome();

        var scene = h.Shell.Case().SceneId;
        var lead = h.Shell.Party!.Members[0].Name;
        await h.ClickButton("Save Game");
        h.Assert(h.Screen == ShellScreen.Save, "Save Game did not open from the case");
        if (h.ButtonLabels().Any(label => label.Contains("Overwrite slot_1")))
            await h.ClickButton("Overwrite slot_1");
        else
            await h.ClickButton("Save to slot_1");
        h.AssertSaveV2("slot_1");
        await h.OpenMenuAction("Safe House");
        await h.OpenMenuAction("Return to Title");
        h.Assert(h.Screen == ShellScreen.Title, "Return to Title did not leave the Safe House");
        await h.ClickButton("Load Saved Game");
        await h.ClickButton("Load slot_1");
        h.Assert(h.Screen == ShellScreen.Case, "v2 load did not restore the case: " + h.Screen + " " + h.Shell.LastError);
        h.Assert(h.Shell.Party!.Members[0].Name == lead, "v2 load lost the lead acolyte");
        h.Assert(h.Shell.Case().SceneId == scene, "v2 load restored the wrong scene: expected " + scene + " got " + h.Shell.Case().SceneId + " screen " + h.Screen);

        await AdvanceToWarehouse(h);
        await ClickExploreChoice(h, "Kick the warehouse doors");
        h.Assert(h.Screen == ShellScreen.Battle, "warehouse fight did not open");
        await Milestone(h, report, capture, "07_combat_intro.png", "combat intro", width, height);
        h.Assert(h.Ui.BattleIntroVisible, "first warehouse battle did not show the combat intro");
        await h.ConfirmBattleIntro(required: true);
        h.Assert(h.Ui.BoardVisible, "isometric board was not shown");
        h.Assert(!h.Ui.BattleIntroVisible, "combat intro stayed open after confirmation");
        h.Assert(h.Ui.Hud.HotbarLabels().Any(label => label.Contains("Attack")), "Attack hotbar missing");
        h.Assert(h.Ui.Hud.HotbarLabels().Any(label => label.Contains("Aim")), "Aim hotbar missing");
        h.Assert(h.Ui.Hud.HotbarLabels().Any(label => label.Contains("Reload")), "Reload hotbar missing");
        h.Assert(h.Ui.Hud.HotbarLabels().Any(label => label.Contains("End Turn")), "End Turn hotbar missing");
        await Milestone(h, report, capture, "07_tactical_combat.png", "tactical combat", width, height);
        await PlayCombatTurns(h);
        await FightToEnd(h);
        h.Assert(h.Screen == ShellScreen.Case, "victory/defeat did not return to the case");
        h.Assert(h.Ui.ExploreVisible, "exploration room did not return after combat");
        await Milestone(h, report, capture, "08_after_combat.png", "after combat", width, height);
        await CheckExitLabelsDrawerOpen(h, "Cinder Warehouse (after combat)");
        await CheckExitLabels(h, "Cinder Warehouse (after combat)");

        await h.OpenMenuAction("Return to Title");
        h.Assert(h.Screen == ShellScreen.Title, "Return to Title failed after combat");
        await h.ClickButton("Quick Tactical Skirmish");
        h.Assert(h.Screen == ShellScreen.Battle, "Quick Tactical Skirmish did not open a second battle");
        h.Assert(h.Ui.BattleIntroVisible, "second battle on the same map did not show the combat intro");
        await h.ConfirmBattleIntro(required: true);
        h.Assert(!h.Ui.BattleIntroVisible, "second-battle intro stayed open after confirmation");
        await FightToEnd(h);
        await CastPowerThroughUi(h);
    }

    async Task CastPowerThroughUi(Game2DRealInputHarness h)
    {
        await h.ClickButton("Start New Emberreach Campaign");
        await h.ClickButton("Continue");
        await h.ClickButton("Lantern Archive");
        await h.ClickButton("Continue");
        await h.ClickButton("Archive Copyist");
        await h.ClickButton("Continue");
        await h.ClickButton("Wick-Listener");
        await h.ClickButton("Continue");
        await h.ClickButton("Rolled characteristics");
        await h.ClickButton("Continue");
        var gen = h.Shell.CharGenScreen();
        await h.ClickButton(gen.Skills[0].Label);
        await h.ClickButton(gen.Talents[0].Label);
        await h.ClickButton("Continue");
        await h.ClickButton("Roll wounds, Lantern-Sparks, and omen");
        await h.ClickButton("Continue");
        await h.ClickButton("Enforcer kit");
        await h.ClickButton("Continue");
        await h.ClickButton("Begin the Emberreach Arc");
        h.Shell.ChooseCase("take_bren_along");
        var lead = h.Shell.Party!.Members[0];
        lead.Snapshot.Xp = 400;
        lead.Snapshot.XpTotal = 400;
        await h.OpenMenuAction("Safe House");
        var boardSpot = h.Ui.Explore.View.Interactables.FirstOrDefault(item => item.Action == "downtime");
        h.Assert(boardSpot is not null, "Downtime board hotspot missing for the power cast");
        await h.ClickExploreTile(boardSpot!.X, boardSpot.Y);
        await h.ClickButton("Downtime");
        h.Assert(h.ButtonLabels().Any(label => label.Contains("Learn Wick-Spark")), "Learn Wick-Spark missing: " + string.Join(" | ", h.ButtonLabels()));
        await h.ClickButton("Learn Wick-Spark");
        h.Shell.StartHubSkirmish();
        h.Ui.Refresh();
        await h.Frames(4);
        h.Assert(h.Screen == ShellScreen.Battle, "hub skirmish did not open for the power cast: " + h.Shell.LastError);
        if (h.Ui.BattleIntroVisible) await h.ConfirmBattleIntro(required: true);
        h.Assert(h.Screen == ShellScreen.Battle, "power cast left battle after the intro: " + h.Screen + " " + h.Shell.LastError);
        var guard = 0;
        while (h.Screen == ShellScreen.Battle && guard++ < 12 && !h.Ui.Hud.HotbarLabels().Any(label => label.Contains("Focus Power")))
        {
            if (h.Shell.Battle().PlayerTurn) await h.ClickButton("End Turn");
            else h.Shell.StepAiUntilPlayer();
        }
        h.Assert(h.Screen == ShellScreen.Battle, "power cast was not in battle: " + h.Screen);
        h.Assert(h.Ui.Hud.HotbarLabels().Any(label => label.Contains("Focus Power")), "Focus Power hotbar missing: " + string.Join(" | ", h.Ui.Hud.HotbarLabels()));
        await h.ClickButton("Focus Power");
        h.Assert(h.ButtonLabels().Any(label => label.Contains("Cast Wick-Spark")), "power picker missing: " + string.Join(" | ", h.ButtonLabels()));
        await h.ClickButton("Cast Wick-Spark");
        var foe = h.Shell.Battle().Roster.First(row => row.IsFoe && row.Alive);
        await h.ClickButton(foe.Callsign);
        h.Assert(h.Shell.LastMessage.Contains("Wick-Spark") || h.Shell.LastError.Contains("power") || h.Shell.LastMessage.Contains("focus"),
            "power cast did not resolve: " + h.Shell.LastMessage + " " + h.Shell.LastError);
    }

    // With the outcome drawer open, clicking the Cinder Warehouse exit
    // must reach the board and open its popup (the drawer is click-through
    // except for its buttons and scrollbar). The drawer then dismisses
    // itself, so restore it via the Lantern-Spark Reroll recover control
    // to keep the walkthrough's Close flow intact.
    async Task CheckDrawerClickThrough(Game2DRealInputHarness h)
    {
        h.Assert(h.Ui.OutcomeDrawerVisible, "drawer click-through: outcome drawer is not open");
        var exit = h.Ui.Explore.View.Interactables.FirstOrDefault(item =>
            item.Kind == "exit" && item.Label.Contains("warehouse", StringComparison.OrdinalIgnoreCase));
        h.Assert(exit is not null, "drawer click-through: Cinder Warehouse exit missing from the Pier Nine view");
        var centre = IsoMath.TileToScreen(exit!.X, exit.Y);
        var point = h.Ui.Explore.GetGlobalTransformWithCanvas() * new Vector2(centre.X, centre.Y);
        var underDrawer = h.Ui.OutcomeDrawerRect.HasPoint(point);
        if (h.ViewportSize() == new Vector2(1280, 720))
            h.Assert(underDrawer, $"drawer click-through: the Cinder Warehouse exit at {point} should be under the drawer at 1280x720");
        await h.ClickExploreTile(exit.X, exit.Y);
        h.Assert(h.Ui.ActionPopupVisible,
            $"drawer click-through: clicking the Cinder Warehouse exit at {point} under the open drawer did not open its popup (underDrawer={underDrawer})");
        h.Assert(!h.Ui.OutcomeDrawerVisible, "drawer click-through: opening a popup should dismiss the drawer");
        if (underDrawer)
            GD.Print($"  DRAWER CLICK-THROUGH: exit click at {point} passed through the drawer");
        await h.PressKey(Key.Escape);
        h.Assert(!h.Ui.ActionPopupVisible, "drawer click-through: Escape did not dismiss the action popup");
        await h.ClickButton("Lantern-Spark Reroll");
        h.Assert(h.Ui.OutcomeDrawerVisible, "drawer click-through: Lantern-Spark Reroll did not reopen the drawer");
    }

    // After a defeat, the stale "Return to Case" button must be hidden and
    // mouse-ignored while the retry window shows (ClearBattleResult, run
    // from ShowCombatTransition). Forces the defeat the same way the C#
    // wipe-recovery tests do, then drives Return with a real click.
    async Task CheckDefeatClearsLeave(Game2DRealInputHarness h, PlaytestReport report, bool capture, int width, int height)
    {
        await h.FinishCharGen();
        await AdvanceToWarehouse(h);
        await ClickExploreChoice(h, "Kick the warehouse doors");
        h.Assert(h.Screen == ShellScreen.Battle, "defeat check: warehouse fight did not open");
        await h.ConfirmBattleIntro(required: true);
        h.Assert(h.Shell.Encounter is { Status: "active" }, "defeat check: battle is not active");
        foreach (var unit in h.Shell.Encounter!.Combatants.Values.Where(c => TacticalLoop.IsPlayerFaction(c.Faction)))
        {
            unit.Wounds = 0;
            unit.Alive = false;
        }
        h.Assert(TacticalLoop.RefreshStatus(h.Shell.Encounter) == "defeat",
            "defeat check: forcing every player combatant down did not set defeat");
        // A hover change makes _Process re-render the DEFEAT banner and
        // the leave button, the way a player moving the mouse would.
        var board = h.Ui.Board;
        var first = IsoMath.TileToScreen(0, 0);
        var last = IsoMath.TileToScreen(board.View.Width - 1, board.View.Height - 1);
        await h.MoveMouse(board.GetGlobalTransformWithCanvas() * new Vector2(first.X, first.Y));
        await h.MoveMouse(board.GetGlobalTransformWithCanvas() * new Vector2(last.X, last.Y));
        await h.Frames(4);
        h.Assert(h.VisibleText().Contains("DEFEAT"), "defeat check: DEFEAT banner did not show");
        h.Assert(h.Ui.Hud.LeaveVisible, "defeat check: Return to Case should show before leaving the battle");
        await h.ClickButton("Return");
        h.Assert(h.Screen == ShellScreen.Case, "defeat check: Return did not return to the case");
        h.Assert(h.Ui.BattleIntroVisible, "defeat check: retry window did not show after defeat");
        h.Assert(h.ButtonLabels().Any(label => label.Contains("Retinue down: recover at the Safe House")),
            "defeat check: wiped retry window has no recover-at-Safe-House button");
        h.Assert(string.IsNullOrEmpty(h.Ui.ExploreNotice),
            "defeat check: notice strip stayed up during the pending confrontation: " + h.Ui.ExploreNotice);
        h.Assert(!h.Ui.Hud.LeaveVisible, "defeat check: stale Return to Case stayed visible under the retry window");
        h.Assert(h.Ui.Hud.LeaveIgnoresMouse, "defeat check: stale Return to Case still intercepts the mouse");
        await Milestone(h, report, capture, "09_wiped_retry.png", "wiped retry", width, height);
    }

    static async Task TravelToPierNine(Game2DRealInputHarness h)
    {
        await h.DismissOutcome();
        var travel = h.Ui.Explore.View.Interactables.FirstOrDefault(item => item.Kind == "exit" || item.Label.Contains("[Travel"));
        if (travel is not null)
        {
            await h.ClickExploreTile(travel.X, travel.Y);
            if (h.Ui.ActionPopupVisible)
                await h.ClickButton(travel.Label.Contains("Pier Nine") ? "Pier Nine" : travel.Label);
        }
        if (h.Shell.Case().SceneId == "magister_briefing")
            await ClickExploreChoice(h, "[Travel → Pier Nine]");
        h.Assert(h.Shell.Case().SceneTitle.Contains("Pier Nine"), "did not reach Pier Nine: " + h.Shell.Case().SceneTitle);
        await h.DismissOutcome();
    }

    async Task AdvanceToWarehouse(Game2DRealInputHarness h)
    {
        if (h.Shell.Case().SceneId == "magister_briefing")
            await TravelToPierNine(h);
        if (h.Ui.Explore.View.Interactables.Any(item => item.Label.Contains("plain clothes")))
        {
            await ClickExploreChoice(h, "plain clothes");
            await h.DismissOutcome();
        }
        if (h.Ui.Explore.View.Interactables.Any(item => item.Label.Contains("Search the pilings")))
        {
            h.ForceRoll(1);
            await ClickExploreChoice(h, "Search the pilings");
            await h.DismissOutcome();
        }
        h.ForceRoll(1);
        await ClickExploreChoice(h, "Follow the ash-stain");
        await h.DismissOutcome();
        await CheckExitLabels(h, "Harbour Tally Office");
        h.ForceRoll(1);
        await ClickExploreChoice(h, "missing tally");
        await h.DismissOutcome();
        await ClickExploreChoice(h, "Leave for the cinder warehouse");
        await h.DismissOutcome();
        await CheckExitLabels(h, "Cinder Warehouse");
    }

    static readonly string[] ChromeButtons = ["Journal", "Inspect Loadout", "Save Game", "Menu", "Lantern-Spark Reroll"];

    static async Task ClickExploreChoice(Game2DRealInputHarness h, string substring)
    {
        var interactable = h.Ui.Explore.View.Interactables.FirstOrDefault(item =>
            item.Label.Equals(substring, StringComparison.OrdinalIgnoreCase)
            || item.Label.Contains(substring, StringComparison.OrdinalIgnoreCase)
            || item.ChoiceId.Contains(substring, StringComparison.OrdinalIgnoreCase));
        if (interactable is not null)
        {
            await h.DismissOutcome();
            await h.ClickExploreTile(interactable.X, interactable.Y);
            if (h.Ui.ActionPopupVisible)
            {
                var popupButtons = h.ButtonLabels()
                    .Where(label => !ChromeButtons.Contains(label) && label != "Close")
                    .ToList();
                var popup = popupButtons.FirstOrDefault(label =>
                                label.Equals(interactable.Label, StringComparison.OrdinalIgnoreCase)
                                || label.Contains(substring, StringComparison.OrdinalIgnoreCase)
                                || interactable.Label.Contains(label, StringComparison.OrdinalIgnoreCase))
                            ?? popupButtons.FirstOrDefault();
                h.Assert(popup is not null, "action popup had no choice for " + substring + ". Hover: " + h.Ui.Explore.HoverText);
                await h.ClickButton(popup!);
            }
            return;
        }
        await h.ClickButton(substring);
    }

    static async Task PlayCombatTurns(Game2DRealInputHarness h)
    {
        await ReachPlayerTurn(h);
        if (h.Screen != ShellScreen.Battle || !h.Shell.Battle().PlayerTurn) return;

        var actor = TacticalLoop.CurrentCombatant(h.Shell.Encounter!)!;
        var beforeX = actor.X;
        var beforeY = actor.Y;
        var reachable = h.Shell.ReachableMoveTiles()
            .Where(tile => h.Shell.Encounter!.Board.UnitAt(tile.X, tile.Y) is null)
            .ToList();
        h.Assert(reachable.Count > 0, "no reachable tiles on player turn");
        var cover = reachable.FirstOrDefault(tile =>
        {
            var boardTile = h.Ui.Board.View.TileAt(tile.X, tile.Y);
            return boardTile is { HalfCover: true } or { FullCover: true };
        });
        var dest = reachable.Any(tile => tile.X == cover.X && tile.Y == cover.Y) ? cover : reachable[0];
        await h.ClickBoardTile(dest.X, dest.Y);
        actor = h.Shell.Encounter!.Combatants[actor.Id];
        h.Assert(actor.X != beforeX || actor.Y != beforeY || h.Shell.Battle().PendingReaction,
            "tile click did not move the active unit");

        if (h.Screen == ShellScreen.Battle && h.Shell.Battle().PendingReaction)
            await React(h);

        if (h.Screen == ShellScreen.Battle && h.Shell.Battle().PlayerTurn && h.Shell.Battle().HalfActionsLeft > 0)
        {
            if (h.ButtonLabels().Any(label => label.Contains("Aim")) && h.Shell.Battle().Actions.Any(action => action.Id == "aim" && action.Enabled))
                await h.ClickButton("Aim");
        }

        if (h.Screen == ShellScreen.Battle && h.Shell.Battle().PlayerTurn && h.Shell.Battle().HalfActionsLeft > 0)
        {
            var attackable = h.Shell.AttackableEnemyIds();
            if (attackable.Count > 0)
            {
                var foe = h.Shell.Encounter!.Combatants[attackable[0]];
                await h.ClickBoardTile(foe.X, foe.Y);
            }
            else if (h.Shell.Battle().Actions.Any(action => action.Id == "reload" && action.Enabled)
                     && h.ButtonLabels().Any(label => label.Contains("Reload")))
            {
                await h.ClickButton("Reload");
            }
        }

        if (h.Screen == ShellScreen.Battle && h.Shell.Battle().PendingReaction)
            await React(h);

        if (h.ButtonLabels().Any(label => label.Contains("Volley"))
            && h.Shell.Battle().Actions.Any(action => action.Id == "semi_burst" && action.Enabled)
            && h.Shell.Battle().PlayerTurn)
        {
            var attackable = h.Shell.AttackableEnemyIds();
            if (attackable.Count > 0)
            {
                await h.ClickButton("Volley");
            }
        }

        if (h.Screen == ShellScreen.Battle && h.Shell.Encounter is { Status: "active" } && h.Shell.Battle().PlayerTurn)
            await h.ClickButton("End Turn");

        await ReachPlayerTurn(h);
    }

    static async Task FightToEnd(Game2DRealInputHarness h)
    {
        await h.ConfirmBattleIntro();
        var guard = 0;
        while (h.Screen == ShellScreen.Battle && h.Shell.Encounter is { Status: "active" } && guard++ < 180)
        {
            await h.ConfirmBattleIntro();
            if (h.Shell.Battle().PendingReaction)
            {
                await React(h);
                continue;
            }
            if (h.Shell.Battle().PlayerTurn)
            {
                var battle = h.Shell.Battle();
                var actor = h.Shell.Encounter is null ? null : TacticalLoop.CurrentCombatant(h.Shell.Encounter);
                var jammed = actor is { Jammed: true, WeaponRange: > 1 };
                var empty = actor is { WeaponSpent: true, WeaponRange: > 1 } || (actor is { WeaponRange: > 1 } && actor.Ammo <= 0);
                if (jammed && battle.Actions.Any(a => a.Id == "clear_jam" && a.Enabled) && h.ButtonLabels().Any(label => label.Contains("Clear")))
                {
                    await h.ClickButton("Clear");
                    continue;
                }
                if (empty && battle.Actions.Any(a => a.Id == "reload" && a.Enabled))
                {
                    await h.ClickButton("Reload");
                    continue;
                }
                var attackable = h.Shell.AttackableEnemyIds();
                if (attackable.Count > 0 && battle.Actions.Any(a => a.Id == "attack" && a.Enabled))
                {
                    var remainingBefore = h.Shell.Battle().EnemiesRemaining;
                    var foe = h.Shell.Encounter!.Combatants[attackable[0]];
                    var before = h.ProgressKey();
                    await h.ClickBoardTile(foe.X, foe.Y);
                    if (h.Screen == ShellScreen.Battle && h.Shell.Battle().EnemiesRemaining < remainingBefore)
                        h.Assert(!h.Ui.BattleIntroVisible, "killing a hostile reopened the combat intro");
                    if (h.ProgressKey() == before)
                    {
                        var roster = h.VisibleButtons().FirstOrDefault(button =>
                            !button.Disabled && button.Text.Contains("E", StringComparison.Ordinal) && button.Text.Contains("/"));
                        if (roster is not null)
                            await h.ClickControl(roster, roster.Text);
                    }
                    continue;
                }
                var reachable = h.Shell.ReachableMoveTiles()
                    .Where(tile => h.Shell.Encounter!.Board.UnitAt(tile.X, tile.Y) is null)
                    .ToList();
                if (reachable.Count > 0)
                {
                    await h.ClickBoardTile(reachable[0].X, reachable[0].Y);
                    continue;
                }
                await h.ClickButton("End Turn");
                continue;
            }
            await h.Frames(2);
        }
        h.Assert(h.Screen == ShellScreen.Battle, "fight left the board before a banner");
        var text = h.VisibleText();
        h.Assert(text.Contains("VICTORY") || text.Contains("DEFEAT"), "missing victory/defeat banner: " + text);
        await h.ClickButton("Return");
        h.Assert(h.Screen is ShellScreen.Case or ShellScreen.Hub or ShellScreen.Epilogue or ShellScreen.Title, "fight did not return cleanly");
    }

    static async Task ReachPlayerTurn(Game2DRealInputHarness h)
    {
        var guard = 0;
        while (h.Screen == ShellScreen.Battle && h.Shell.Encounter is { Status: "active" } && guard++ < 48)
        {
            if (h.Shell.Battle().PendingReaction)
            {
                await React(h);
                continue;
            }
            if (!h.Shell.Battle().PlayerTurn)
            {
                await h.Frames(2);
                continue;
            }
            return;
        }
    }

    static async Task React(Game2DRealInputHarness h)
    {
        if (h.Shell.Battle().CanParry && h.ButtonLabels().Any(label => label.Contains("Parry")))
            await h.TryClickButton("Parry");
        else if (h.ButtonLabels().Any(label => label.Contains("Dodge")))
            await h.TryClickButton("Dodge");
        else
            await h.TryClickButton("Take the Hit");
    }

    // Invalid-action probes use isolated shells, so they never touch a fuzz walk's RNG.
    ScenarioResult RunInvalidActionProbes(PlaytestReport report)
    {
        var scenario = new ScenarioResult { Name = "invalid-action probes", Seed = 42 };
        try
        {
            var dataDir = Path.GetFullPath(Path.Combine(ProjectSettings.GlobalizePath("res://"), "..", "data"));
            var results = InvalidActionProbes.RunIsolated(dataDir);
            foreach (var probe in results)
            {
                report.Probes.Add(InvalidActionProbes.Describe(probe));
                GD.Print("  PROBE " + InvalidActionProbes.Describe(probe));
                if (InvalidActionProbes.FailsRun(probe))
                    scenario.Error = (scenario.Error is null ? "" : scenario.Error + "\n")
                        + InvalidActionProbes.Describe(probe);
            }
            scenario.Status = scenario.Error is null ? "pass" : "fail";
        }
        catch (Exception ex)
        {
            scenario.Status = "fail";
            scenario.Error = ex.ToString();
        }
        return scenario;
    }

    async Task FuzzWalk(Game2DRealInputHarness h, int seed, int maxSteps, FuzzSeedResult fuzz)
    {
        var reportData = new FuzzReportData();
        try
        {
            await FuzzSteps(h, seed, maxSteps, fuzz, reportData);
        }
        catch (Exception ex)
        {
            if (ex is not FuzzStepReportedException)
            {
                var entry = reportData.RecordError(ex, Math.Max(0, fuzz.Steps - 1), seed, h.Screen.ToString());
                var label = entry.Kind == FuzzErrorKind.Harness ? "HARNESS ERROR" : "GAME ERROR";
                GD.Print($"  {label} fuzz seed {seed} step {entry.Step} screen {entry.Screen}: {ex.Message}");
                throw new FuzzStepReportedException($"{label} fuzz seed {seed} step {entry.Step} screen {entry.Screen}: {ex.Message}", ex);
            }
            throw;
        }
        finally
        {
            h.ClearSkips();
            fuzz.SkipCount = reportData.Skips.Count;
            fuzz.SkipDetails = reportData.Skips.Select(skip =>
                $"step {skip.Step} seed {skip.Seed} screen {skip.Screen}: {skip.Target} ({skip.Reason})").ToList();
            fuzz.HarnessErrorCount = reportData.HarnessErrors.Count;
            fuzz.HarnessErrors = reportData.HarnessErrors.Select(DescribeError).ToList();
            fuzz.GameErrorCount = reportData.GameErrors.Count;
            fuzz.GameErrors = reportData.GameErrors.Select(DescribeError).ToList();
            fuzz.StuckReports = reportData.StuckReports.Select(StuckDetector.Describe).ToList();
            GD.Print($"  FUZZ SUMMARY seed {seed}: steps {fuzz.Steps}, skips {fuzz.SkipCount}, " +
                $"harness errors {fuzz.HarnessErrorCount}, game errors {fuzz.GameErrorCount}, stuck reports {fuzz.StuckReports.Count}");
        }
    }

    static string DescribeError(FuzzStepError error) =>
        $"step {error.Step} seed {error.Seed} screen {error.Screen}: {error.ExceptionType}: {error.Message}\n{error.StackTrace}";

    async Task FuzzSteps(Game2DRealInputHarness h, int seed, int maxSteps, FuzzSeedResult fuzz, FuzzReportData reportData)
    {
        var rng = new Random(seed);
        var coverage = new FuzzCoverage();
        var detector = new StuckDetector();
        // Coverage milestones stay strict: a missing control there is a game regression.
        await h.FinishCharGen();

        // UI-level wrong-screen input: exploration is hidden during combat,
        // and combat input must not be sent here before a battle exists.
        var battleUiProbed = false;
        var popupProbed = false;
        await CoverFuzzMilestones(h, coverage);
        h.Tolerant = true;
        var lastKey = h.ProgressKey();
        var unchanged = 0;
        var consecutiveHarnessErrors = 0;
        detector.Initialize(h.Shell);

        for (var step = 0; step < maxSteps; step++)
        {
            fuzz.Steps = step + 1;
            var startScreen = h.Screen;
            h.InputLog.Clear();
            var titleStep = false;
            try
            {
                if (step % 20 == 0)
                    await CheckValidatedSkips(h, seed, step, reportData);

                if (!battleUiProbed && h.Screen == ShellScreen.Battle)
                {
                    battleUiProbed = true;
                    CheckUiIgnored(h, fuzz, "exploration input during combat", () => h.Ui.ClickExploreTile(-1, -1));
                }
                if (!popupProbed && h.Screen == ShellScreen.Case && h.Shell.Case().InDialogue)
                {
                    popupProbed = true;
                    var tile = h.Ui.Explore.View.Interactables.FirstOrDefault();
                    if (tile is not null)
                        CheckUiIgnored(h, fuzz, "exploration input during dialogue", () => h.Ui.ClickExploreTile(tile.X, tile.Y));
                    else
                        popupProbed = false;
                }

                await RecoverIfNeeded(h);
                if (h.Screen == ShellScreen.Title)
                {
                    if (h.ButtonLabels().Any(label => label.Contains("Start New Emberreach Campaign")))
                        await h.FinishCharGen();
                    else if (h.ButtonLabels().Any(label => label.Contains("Quick Tactical Skirmish")))
                        await h.TryClickButton("Quick Tactical Skirmish");
                    coverage.Exploration++;
                    titleStep = true;
                }
                else if (h.Screen == ShellScreen.Battle)
                {
                    await FuzzCombatStep(h, rng);
                    coverage.Combat++;
                }
                else if (h.Screen is ShellScreen.Case or ShellScreen.Hub)
                {
                    await FuzzExploreStep(h, rng);
                    coverage.Exploration++;
                    if (h.Ui.ConversationPanelVisible) coverage.Dialogue++;
                    if (h.Ui.StationPanelVisible) coverage.Stations++;
                }
                else
                    await FuzzOverlayStep(h, rng);
                consecutiveHarnessErrors = 0;
            }
            catch (FuzzSkipSignal)
            {
                // The harness already logged why this action was skipped.
                consecutiveHarnessErrors = 0;
            }
            catch (Exception ex) when (FuzzErrorClassifier.Classify(ex) == FuzzErrorKind.Harness)
            {
                reportData.RecordError(ex, step, seed, startScreen.ToString(), FuzzErrorKind.Harness);
                GD.Print($"  HARNESS ERROR fuzz seed {seed} step {step} screen {startScreen}: {ex}");
                consecutiveHarnessErrors++;
            }
            catch (Exception ex)
            {
                reportData.RecordError(ex, step, seed, startScreen.ToString(), FuzzErrorKind.Game);
                GD.Print($"  GAME ERROR fuzz seed {seed} step {step} screen {startScreen}: {ex.Message}");
                DrainHarnessSkips(h, reportData, step, seed, startScreen);
                throw new FuzzStepReportedException($"GAME ERROR fuzz seed {seed} step {step} screen {startScreen}: {ex.Message}", ex);
            }
            DrainHarnessSkips(h, reportData, step, seed, startScreen);

            if (h.Errors.Count > 0)
                throw new FuzzGameException("Game2D reported UI errors: " + string.Join(" | ", h.Errors));
            if (reportData.GameErrors.Count > 0)
                throw new FuzzGameException(reportData.GameErrors[^1].Message);
            if (consecutiveHarnessErrors >= 5)
                throw new FuzzStepReportedException(
                    $"HARNESS ERROR fuzz seed {seed} step {step} screen {h.Screen}: five consecutive harness errors",
                    new FuzzHarnessException("five consecutive harness errors"));

            var actionDescription = $"step {step} {startScreen}->{h.Screen}: " +
                (h.InputLog.Count > 0 ? string.Join(", ", h.InputLog) : "no input");
            if (detector.Observe(h.Shell, step, seed, actionDescription) is { } stuckReport)
            {
                reportData.StuckReports.Add(stuckReport);
                GD.Print("  STUCK " + StuckDetector.Describe(stuckReport));
            }
            if (titleStep) continue;

            try
            {
                var layout = await h.CheckOcclusion($"fuzz-{seed}-{step}");
                h.Assert(layout.Passed, "fuzz layout failed: " + string.Join(" | ", layout.Issues));
                var key = h.ProgressKey();
                if (key == lastKey) unchanged++;
                else unchanged = 0;
                lastKey = key;
                if (unchanged >= 18)
                {
                    await RecoverIfNeeded(h);
                    if (h.ProgressKey() == lastKey)
                    {
                        var recent = $"fuzz seed {seed} step {step} scene {StuckDetector.SceneKey(h.Shell)} screen {h.Screen}";
                        reportData.StuckReports.Add(new FuzzStuckReport(seed, step, StuckDetector.SceneKey(h.Shell),
                            h.Screen.ToString(), 0, unchanged, "softlock: state did not change", [actionDescription]));
                        throw new FuzzGameException($"softlock at {recent}: unchanged progress key {key}");
                    }
                    unchanged = 0;
                }
            }
            catch (Exception ex)
            {
                var kind = FuzzErrorClassifier.Classify(ex);
                reportData.RecordError(ex, step, seed, h.Screen.ToString(), kind);
                var label = kind == FuzzErrorKind.Harness ? "HARNESS ERROR" : "GAME ERROR";
                throw new FuzzStepReportedException($"{label} fuzz seed {seed} step {step} screen {h.Screen}: {ex.Message}", ex);
            }
            finally
            {
                DrainHarnessSkips(h, reportData, step, seed, startScreen);
            }
        }
        h.Assert(coverage.Exploration > 0, "fuzz seed hit 0 exploration interactions");
        h.Assert(coverage.Dialogue > 0, "fuzz seed hit 0 dialogue interactions");
        h.Assert(coverage.Stations > 0, "fuzz seed hit 0 station interactions");
        h.Assert(coverage.Combat > 0, "fuzz seed hit 0 combat interactions");
        fuzz.FinalScreen = h.Screen.ToString();
        fuzz.Exploration = coverage.Exploration;
        fuzz.Dialogue = coverage.Dialogue;
        fuzz.Stations = coverage.Stations;
        fuzz.Combat = coverage.Combat;
    }

    /// <summary>Exercises the harness's own validation with invalid targets.
    /// These requests must be skipped without changing the game.</summary>
    static async Task CheckValidatedSkips(Game2DRealInputHarness h, int seed, int step, FuzzReportData reportData)
    {
        var before = GameShellStateSnapshot.Capture(h.Shell);
        var actions = h.Validated;
        var results = new List<bool>();
        switch ((step / 20) % 4)
        {
            case 0:
                results.Add(actions.Choose("zz_no_such_choice"));
                results.Add(actions.Travel("zz_no_such_room"));
                break;
            case 1:
                results.Add(actions.Choose("depart_for_pier_nine", expectedScene: "zz_previous_scene"));
                results.Add(actions.UseItem(h.Shell.Party?.Members.FirstOrDefault()?.Id, "zz_no_such_item"));
                break;
            case 2:
                results.Add(await h.TryClickExploreActor("zz_no_such_npc"));
                results.Add(await h.TryClickExploreInteraction("zz_no_such_interaction"));
                break;
            default:
                results.Add(await h.TryClickExploreTile(-1, -1));
                results.Add(await h.TryClickBoardTile(-1, -1));
                break;
        }
        if (results.Any(result => result))
            throw new FuzzHarnessException("harness validation did not skip an invalid target");
        if (before != GameShellStateSnapshot.Capture(h.Shell))
            throw new FuzzGameException("skipped invalid harness action changed game state");
        DrainHarnessSkips(h, reportData, step, seed, h.Screen);
    }

    static void CheckUiIgnored(Game2DRealInputHarness h, FuzzSeedResult fuzz, string name, Action input)
    {
        var before = GameShellStateSnapshot.Capture(h.Shell);
        var walking = h.Ui.ExploreWalking;
        try { input(); }
        catch (Exception ex) { throw new FuzzGameException(name + " threw: " + ex.Message, ex); }
        if (before != GameShellStateSnapshot.Capture(h.Shell) || (!walking && h.Ui.ExploreWalking))
            throw new FuzzGameException(name + " changed game state");
        fuzz.UiProbeDetails.Add(name + ": ignored; state unchanged");
    }

    static void DrainHarnessSkips(Game2DRealInputHarness h, FuzzReportData reportData, int step, int seed, ShellScreen screen)
    {
        foreach (var skip in h.Skips)
            reportData.RecordSkip(step, seed, screen.ToString(), skip.Target, skip.Reason);
        h.ClearSkips();
    }

    static async Task CoverFuzzMilestones(Game2DRealInputHarness h, FuzzCoverage coverage)
    {
        await h.ClickExploreActor("Magister Ivelle");
        coverage.Exploration++;
        if (h.Ui.ActionPopupVisible)
            await h.ClickButton("Speak with Magister Ivelle");
        h.Assert(h.Ui.ConversationPanelVisible, "fuzz coverage did not open Magister dialogue");
        coverage.Dialogue++;
        await h.ClickButton("Finish speaking / Step back");

        await h.OpenMenuAction("Safe House");
        h.Assert(h.Screen == ShellScreen.Hub, "fuzz coverage did not open the Safe House");
        var downtime = h.Ui.Explore.View.Interactables.FirstOrDefault(item => item.Action == "downtime");
        h.Assert(downtime is not null, "fuzz coverage missing Downtime board");
        await h.ClickExploreTile(downtime!.X, downtime.Y);
        if (h.Ui.ActionPopupVisible)
            await h.ClickButton("Downtime");
        h.Assert(h.Ui.StationPanelVisible, "fuzz coverage did not open the station panel");
        coverage.Stations++;
        coverage.Exploration++;
        await h.ClickButton("Close");
        await h.OpenMenuAction("Leave the Safe House");

        h.ForceRoll(1);
        await ClickExploreChoice(h, "[Travel → Pier Nine]");
        await h.DismissOutcome();
        await ClickExploreChoice(h, "plain clothes");
        await h.DismissOutcome();
        // ForceRoll is single-use and cleared by every choice, including travel,
        // so re-arm it immediately before each skill check. Without this the
        // search roll depends on the fuzz seed and Follow the ash-stain never
        // unlocks when the real dice fail.
        h.ForceRoll(1);
        await ClickExploreChoice(h, "Search the pilings");
        await h.DismissOutcome();
        h.ForceRoll(1);
        await ClickExploreChoice(h, "Follow the ash-stain");
        await h.DismissOutcome();
        h.ForceRoll(1);
        await ClickExploreChoice(h, "missing tally");
        await h.DismissOutcome();
        await ClickExploreChoice(h, "Leave for the cinder warehouse");
        await h.DismissOutcome();
        await ClickExploreChoice(h, "Kick the warehouse doors");
        h.Assert(h.Screen == ShellScreen.Battle, "fuzz coverage did not enter tactical combat");
        await h.ConfirmBattleIntro(required: true);
        coverage.Combat++;
        if (h.Shell.Battle().PlayerTurn)
        {
            var reachable = h.Shell.ReachableMoveTiles()
                .Where(tile => h.Shell.Encounter!.Board.UnitAt(tile.X, tile.Y) is null)
                .ToList();
            if (reachable.Count > 0)
                await h.ClickBoardTile(reachable[0].X, reachable[0].Y);
        }
    }

    static async Task RecoverIfNeeded(Game2DRealInputHarness h)
    {
        if (h.Ui.ActionPopupVisible && h.ButtonLabels().Any(label => label == "Close"))
        {
            if (h.Tolerant) await h.TryClickButton("Close");
            else await h.ClickButton("Close");
        }
        if (h.Screen == ShellScreen.Battle && h.Shell.Battle().PendingReaction)
            await React(h);
        if (h.Screen is ShellScreen.Save or ShellScreen.Load or ShellScreen.Loadout or ShellScreen.SpendXp or ShellScreen.Requisition
            && h.ButtonLabels().Any(label => label is "Back" or "Return to the Safe House" or "Close"))
        {
            if (h.ButtonLabels().Any(label => label == "Back"))
            {
                if (h.Tolerant) await h.TryClickButton("Back");
                else await h.ClickButton("Back");
            }
            else if (h.ButtonLabels().Any(label => label == "Return to the Safe House"))
            {
                if (h.Tolerant) await h.TryClickButton("Return to the Safe House");
                else await h.ClickButton("Return to the Safe House");
            }
        }
    }

    static async Task FuzzExploreStep(Game2DRealInputHarness h, Random rng)
    {
        if (!string.IsNullOrEmpty(h.Shell.PendingSparksMemberId))
        {
            var choices = h.VisibleButtons()
                .Where(button => !button.Disabled && button.Text is "Burn a Lantern-Spark" or "Accept the death")
                .ToList();
            if (choices.Count > 0)
            {
                var choice = choices[rng.Next(choices.Count)];
                await h.TryClickControl(choice, choice.Text);
            }
            return;
        }
        if (h.Ui.OutcomeDrawerVisible)
        {
            if (h.Shell.Case().PendingReroll && rng.Next(2) == 0 && h.ButtonLabels().Any(label => label.Contains("Lantern-Spark")))
                await h.TryClickButton("Lantern-Spark");
            else if (h.ButtonLabels().Any(label => label == "Close"))
                await h.TryClickButton("Close");
            return;
        }
        if (h.Ui.RerollRecoverVisible && rng.Next(3) == 0)
        {
            await h.TryClickButton("Lantern-Spark Reroll");
            return;
        }
        if (h.Ui.ConversationPanelVisible)
        {
            var choices = h.VisibleButtons().Where(button => !button.Disabled).ToList();
            if (choices.Count == 0) return;
            var picked = choices[rng.Next(choices.Count)];
            await h.TryClickControl(picked, picked.Text);
            return;
        }
        if (h.Ui.StationPanelVisible)
        {
            if (rng.Next(3) == 0) await h.TryClickButton("Close");
            else await FuzzOverlayStep(h, rng);
            return;
        }
        if (h.Ui.ActionPopupVisible)
        {
            var choices = h.VisibleButtons().Where(button => !button.Disabled && button.Text != "Journal").ToList();
            if (choices.Count == 0) return;
            var pick = choices[rng.Next(choices.Count)];
            await h.TryClickControl(pick, pick.Text);
            return;
        }

        var roll = rng.Next(10);
        if (roll <= 5 && h.Ui.ExploreVisible)
        {
            var spots = h.Ui.Explore.View.Interactables.ToList();
            var actors = h.Ui.Explore.View.Actors.Where(actor => actor.Kind == "npc").ToList();
            if (actors.Count > 0 && rng.Next(2) == 0)
            {
                var actor = actors[rng.Next(actors.Count)];
                await h.TryClickExploreActor(actor.Id);
                return;
            }
            if (spots.Count > 0)
            {
                var spot = spots[rng.Next(spots.Count)];
                if (!string.IsNullOrEmpty(spot.Id) && h.Ui.Explore.View.Interactables.Count(item => item.Id == spot.Id) == 1)
                    await h.TryClickExploreInteraction(spot.Id, h.Ui.Explore.View.RoomId);
                else
                    await h.TryClickExploreTile(spot.X, spot.Y, h.Ui.Explore.View.RoomId);
                return;
            }
        }
        if (roll == 6)
        {
            await h.TryClickButton("Save Game");
            return;
        }
        if (roll == 7)
        {
            await h.OpenMenuAction(h.Screen == ShellScreen.Hub ? "Leave the Safe House" : "Safe House");
            return;
        }
        await FuzzOverlayStep(h, rng);
    }

    static async Task FuzzCombatStep(Game2DRealInputHarness h, Random rng)
    {
        await h.ConfirmBattleIntro();
        if (h.Shell.Encounter is not { Status: "active" })
        {
            if (h.ButtonLabels().Any(label => label.Contains("Return")))
                await h.TryClickButton("Return");
            return;
        }
        if (h.Shell.Battle().PendingReaction)
        {
            await React(h);
            return;
        }
        if (!h.Shell.Battle().PlayerTurn)
        {
            await h.Frames(2);
            return;
        }
        if (h.Shell.Battle().HalfActionsLeft <= 0)
        {
            await h.TryClickButton("End Turn");
            return;
        }
        var actions = h.VisibleButtons().Where(button => !button.Disabled && button.Text != "Quit").ToList();
        var pick = rng.Next(4);
        if (pick == 0)
        {
            var reachable = h.Shell.ReachableMoveTiles()
                .Where(tile => h.Shell.Encounter!.Board.UnitAt(tile.X, tile.Y) is null)
                .ToList();
            if (reachable.Count > 0)
            {
                var dest = reachable[rng.Next(reachable.Count)];
                await h.TryClickBoardTile(dest.X, dest.Y);
                return;
            }
        }
        if (pick == 1)
        {
            var attackable = h.Shell.AttackableEnemyIds();
            if (attackable.Count > 0)
            {
                var foe = h.Shell.Encounter!.Combatants[attackable[rng.Next(attackable.Count)]];
                await h.TryClickBoardTile(foe.X, foe.Y);
                return;
            }
        }
        var usable = actions.Where(button =>
            button.Text.Contains("End Turn")
            || button.Text.Contains("Reload")
            || button.Text.Contains("Attack")
            || button.Text.Contains("Aim")
            || button.Text.Contains("E1")
            || button.Text.Contains("E2")
            || button.Text.Contains("E3")).ToList();
        if (usable.Count > 0)
        {
            var button = usable[rng.Next(usable.Count)];
            await h.TryClickControl(button, button.Text);
            return;
        }
        if (h.ButtonLabels().Any(label => label.Contains("End Turn")))
            await h.TryClickButton("End Turn");
    }

    static async Task FuzzOverlayStep(Game2DRealInputHarness h, Random rng)
    {
        var buttons = h.VisibleButtons().Where(button => !button.Disabled && button.Text != "Quit").ToList();
        if (buttons.Count == 0)
        {
            await h.PressKey(Key.Escape);
            return;
        }
        var button = buttons[rng.Next(buttons.Count)];
        await h.TryClickControl(button, button.Text);
    }

    async Task Milestone(Game2DRealInputHarness h, PlaytestReport report, bool capture, string fileName, string milestone, int width, int height)
    {
        var layout = await h.CheckOcclusion(milestone);
        report.LayoutChecks.Add(layout);
        h.Assert(layout.Passed, milestone + " layout failed: " + string.Join(" | ", layout.Issues));
        if (!capture) return;
        var shotDir = Path.Combine(report.ScreenshotDir ?? "", $"{width}x{height}");
        var path = await h.CaptureScreenshot(shotDir, fileName);
        if (path is not null)
            report.Screenshots.Add(path);
        else if (!report.ScreenshotNotes.Contains("screenshots skipped: viewport texture unavailable"))
            report.ScreenshotNotes.Add(h.Headless
                ? "screenshots skipped: headless mode has no viewport texture"
                : "screenshots skipped: viewport texture unavailable");
    }

    // Exit-label checks, ported from the local vc89 LabelsDriver. The
    // non-pixel guard runs headless: every drawn exit label's rendered
    // lines must fit inside its plate, the text must not be truncated,
    // bracketed, or ellipsised, the plate must sit inside the viewport,
    // and plates must be painted by the board's topmost label layer. The
    // pixel check needs a viewport texture, so it runs only when
    // screenshots are available (the --visual playtest) and skips
    // cleanly in headless runs, which cannot read pixels.
    async Task CheckExitLabels(Game2DRealInputHarness h, string label)
    {
        await h.DismissOutcome();
        await h.Frames(4);
        var board = h.Ui.Explore;
        var view = board.View;
        var children = board.GetChildren();
        h.Assert(children.Count > 0 && children[^1] is ExplorationLabelLayer layer && layer.Visible,
            $"EXIT LABELS {label}: topmost board child is not a visible ExplorationLabelLayer: {(children.Count == 0 ? "<none>" : children[^1].GetType().Name)}");
        var drawn = board.DrawnExitLabels;
        var exitTiles = view.Tiles
            .Where(t => t.InteractableKind == "exit" && !string.IsNullOrEmpty(t.InteractableLabel))
            .ToList();
        var impassable = exitTiles.Where(t => t.Impassable).ToList();
        h.Assert(impassable.Count == 0,
            $"EXIT LABELS {label}: {impassable.Count} exit tile(s) on impassable ground in {view.RoomId}: {string.Join(", ", impassable.Select(t => $"{t.X},{t.Y}"))}");
        if (exitTiles.Count == 0)
        {
            GD.Print($"  EXIT LABELS {label}: no exit tiles in {view.RoomId}");
            return;
        }
        var exits = exitTiles;
        h.Assert(drawn.Count == exits.Count,
            $"EXIT LABELS {label}: drawn {drawn.Count} labels for {exits.Count} exit tiles in {view.RoomId}");
        var pixels = await CaptureViewportImage(h);
        var vp = h.ViewportSize();
        foreach (var tile in exits)
        {
            var entry = drawn.FirstOrDefault(d => d.X == tile.X && d.Y == tile.Y);
            var expected = Concise(tile.InteractableLabel!);
            h.Assert(entry.Text.Length > 0,
                $"EXIT LABEL {label} [{view.RoomId}] {tile.X},{tile.Y}: no drawn label for exit tile, expected='{expected}'");
            var inside = entry.ViewportRect.Position.X >= -0.5f && entry.ViewportRect.Position.Y >= -0.5f
                && entry.ViewportRect.End.X <= vp.X + 0.5f && entry.ViewportRect.End.Y <= vp.Y + 0.5f;
            // Assert on what was actually drawn (the lines passed to the
            // draw call), not just the rejoined Text: every line must be
            // present in full, bracket-free, and ellipsis-free, and the
            // lines must rejoin to the full expected label.
            var linesOk = entry.Lines.Count >= 1 && entry.Lines.Count <= 3
                && entry.Lines.All(line => line.Length > 0)
                && entry.Lines.All(line => !line.Contains(']') && !line.Contains('[')
                    && !line.Contains("...") && !line.Contains('…'))
                && string.Join(" ", entry.Lines) == expected
                && entry.Text == expected
                && !entry.Text.Contains(']') && !entry.Text.Contains('[')
                && !entry.Text.Contains("...") && !entry.Text.Contains('…');
            // Each rendered line must fit inside its backing plate, and the
            // plate must be wide enough for the longest line (6px padding
            // each side). Widths are world units, so compare against the
            // world rect, not the zoom-scaled viewport rect.
            var fitsPlate = entry.Lines.Count > 0 && entry.Lines.Count == entry.LineWidths.Count
                && entry.LineWidths.All(width => width <= entry.WorldRect.Size.X - 12f + 0.5f)
                && entry.LineWidths.Max() >= entry.WorldRect.Size.X - 12f - 0.5f;
            h.Assert(linesOk && fitsPlate && inside,
                $"EXIT LABEL {label} [{view.RoomId}] {tile.X},{tile.Y}: drawn='{entry.Text}' lines=[{string.Join(" | ", entry.Lines)}] widths=[{string.Join(",", entry.LineWidths.Select(w => w.ToString("0.#")))}] expected='{expected}' world={entry.WorldRect} viewport={entry.ViewportRect} inside={inside} linesOk={linesOk} fitsPlate={fitsPlate}");
            // Recorded-rect checks cannot see a plate painted over by a
            // Y-sorted wall prism: the parent _Draw runs before its
            // children, so the rect was right while the screen was wrong.
            // Verify the actual viewport pixels instead: all four plate
            // borders present, and light ink across the full width of
            // every rendered line (interior colours are not trusted: the
            // plate fill is semi-transparent).
            if (pixels is not null)
            {
                // The captured image is in window pixels; with content stretch
                // it is larger than the viewport, so map viewport rects through
                // the viewport's final transform before sampling.
                var toImage = pixels.GetWidth() == (int)MathF.Round(vp.X) && pixels.GetHeight() == (int)MathF.Round(vp.Y)
                    ? Transform2D.Identity
                    : h.Ui.GetViewport().GetFinalTransform();
                var (pixelOk, detail) = CheckExitLabelPixels(label, entry, pixels, toImage);
                h.Assert(pixelOk, $"EXIT LABEL PIXELS {label} [{view.RoomId}] {tile.X},{tile.Y}: {detail}");
            }
        }
        GD.Print($"  EXIT LABELS {label} [{view.RoomId}]: {exits.Count} exit label(s) checked, pixels={pixels is not null}");
    }

    // Same exit-label readability checks, but with the outcome drawer left
    // open. No exit plate may intersect the drawer, at either resolution.
    async Task CheckExitLabelsDrawerOpen(Game2DRealInputHarness h, string label)
    {
        h.Assert(h.Ui.OutcomeDrawerVisible, $"EXIT LABELS {label}: outcome drawer is not open");
        await h.Frames(4);
        var board = h.Ui.Explore;
        var view = board.View;
        var drawn = board.DrawnExitLabels;
        var exitTiles = view.Tiles
            .Where(t => t.InteractableKind == "exit" && !string.IsNullOrEmpty(t.InteractableLabel))
            .ToList();
        h.Assert(drawn.Count == exitTiles.Count,
            $"EXIT LABELS {label} drawer open: drawn {drawn.Count} labels for {exitTiles.Count} exit tiles in {view.RoomId}");
        var drawer = h.Ui.OutcomeDrawerRect;
        var pixels = await CaptureViewportImage(h);
        var vp = h.ViewportSize();
        foreach (var tile in exitTiles)
        {
            var entry = drawn.FirstOrDefault(d => d.X == tile.X && d.Y == tile.Y);
            var expected = Concise(tile.InteractableLabel!);
            h.Assert(entry.Text.Length > 0,
                $"EXIT LABEL {label} drawer open [{view.RoomId}] {tile.X},{tile.Y}: no drawn label, expected='{expected}'");
            h.Assert(!entry.ViewportRect.Intersects(drawer),
                $"EXIT LABEL {label} drawer open [{view.RoomId}] {tile.X},{tile.Y}: plate {entry.ViewportRect} intersects drawer {drawer}");
            foreach (var token in board.TokenViewportRects())
                h.Assert(!entry.ViewportRect.Intersects(token),
                    $"EXIT LABEL {label} drawer open [{view.RoomId}] {tile.X},{tile.Y}: plate {entry.ViewportRect} intersects token {token}");
            var inside = entry.ViewportRect.Position.X >= -0.5f && entry.ViewportRect.Position.Y >= -0.5f
                && entry.ViewportRect.End.X <= vp.X + 0.5f && entry.ViewportRect.End.Y <= vp.Y + 0.5f;
            h.Assert(inside,
                $"EXIT LABEL {label} drawer open [{view.RoomId}] {tile.X},{tile.Y}: plate {entry.ViewportRect} is outside the viewport");
            if (pixels is not null)
            {
                var toImage = pixels.GetWidth() == (int)MathF.Round(vp.X) && pixels.GetHeight() == (int)MathF.Round(vp.Y)
                    ? Transform2D.Identity
                    : h.Ui.GetViewport().GetFinalTransform();
                var (pixelOk, detail) = CheckExitLabelPixels(label + " drawer open", entry, pixels, toImage);
                h.Assert(pixelOk, $"EXIT LABEL PIXELS {label} drawer open [{view.RoomId}] {tile.X},{tile.Y}: {detail}");
            }
        }
        GD.Print($"  EXIT LABELS {label} drawer open [{view.RoomId}]: {exitTiles.Count} exit label(s) checked, pixels={pixels is not null}");
    }

    // Hover-plate check, headless (no screenshots): a hovered exit must
    // draw only its exit plate, while a hovered NPC and a hovered
    // non-exit hotspot must still draw exactly one extra hover plate.
    async Task CheckHoverPlates(Game2DRealInputHarness h, string label)
    {
        await h.DismissOutcome();
        await h.Frames(4);
        var board = h.Ui.Explore;
        var view = board.View;
        var exit = view.Interactables.FirstOrDefault(item => item.Kind == "exit");
        h.Assert(exit is not null, $"HOVER PLATES {label}: no exit interactable in {view.RoomId}");
        var npc = view.Actors.FirstOrDefault(actor => actor.Kind == "npc");
        h.Assert(npc is not null, $"HOVER PLATES {label}: no NPC actor in {view.RoomId}");
        var hotspot = view.Interactables.FirstOrDefault(item => item.Kind is "hotspot" or "service");
        h.Assert(hotspot is not null, $"HOVER PLATES {label}: no non-exit hotspot in {view.RoomId}");

        void AssertNoOverlap(IReadOnlyList<LabelPlateSpec> plates, string what)
        {
            for (var i = 0; i < plates.Count; i++)
            for (var j = i + 1; j < plates.Count; j++)
                h.Assert(!plates[i].WorldRect.Intersects(plates[j].WorldRect),
                    $"HOVER PLATES {label} {what}: plates {i} and {j} overlap: {plates[i].WorldRect} vs {plates[j].WorldRect}");
        }

        foreach (var hoveredExit in view.Interactables.Where(item => item.Kind == "exit").ToList())
        {
            var exitCentre = IsoMath.TileToScreen(hoveredExit.X, hoveredExit.Y);
            await h.HoverWorld(board, new Vector2(exitCentre.X, exitCentre.Y));
            h.Assert(board.HoverPick is { } exitPick && exitPick.X == hoveredExit.X && exitPick.Y == hoveredExit.Y,
                $"HOVER PLATES {label}: hovering exit {hoveredExit.X},{hoveredExit.Y} picked {board.HoverPick?.X},{board.HoverPick?.Y} instead");
            h.Assert(!string.IsNullOrWhiteSpace(board.HoverText),
                $"HOVER PLATES {label}: hovering exit {hoveredExit.X},{hoveredExit.Y} produced no HoverText");
            h.Assert(board.DrawnExitLabels.Any(drawn => drawn.X == hoveredExit.X && drawn.Y == hoveredExit.Y),
                $"HOVER PLATES {label}: exit {hoveredExit.X},{hoveredExit.Y} has no drawn exit label");
            h.Assert(board.DrawnLabelPlates.Count == board.DrawnExitLabels.Count,
                $"HOVER PLATES {label}: hovering exit {hoveredExit.X},{hoveredExit.Y} drew {board.DrawnLabelPlates.Count} plates for {board.DrawnExitLabels.Count} exit labels (duplicate hover plate?)");
            AssertNoOverlap(board.DrawnLabelPlates, $"exit {hoveredExit.X},{hoveredExit.Y}");
        }
        foreach (var drawn in board.DrawnExitLabels)
            h.Assert(board.DrawnLabelPlates.Any(plate => plate.WorldRect == drawn.WorldRect),
                $"HOVER PLATES {label}: exit plate for {drawn.X},{drawn.Y} missing from drawn plates");

        await h.HoverExploreActor(npc!.Name);
        h.Assert(board.HoverText.Contains(npc.Name, StringComparison.OrdinalIgnoreCase),
            $"HOVER PLATES {label}: hovering NPC {npc.Name} produced HoverText '{board.HoverText}'");
        h.Assert(board.DrawnLabelPlates.Count == board.DrawnExitLabels.Count + 1,
            $"HOVER PLATES {label}: hovering NPC {npc.Name} drew {board.DrawnLabelPlates.Count} plates, expected {board.DrawnExitLabels.Count + 1} (exit plates plus one hover plate)");
        h.Assert(board.DrawnLabelPlates.Count(plate => !board.DrawnExitLabels.Any(drawn => drawn.WorldRect == plate.WorldRect)) == 1,
            $"HOVER PLATES {label}: hovering NPC {npc.Name} did not draw exactly one non-exit plate");
        AssertNoOverlap(board.DrawnLabelPlates, $"NPC {npc.Name}");

        var hotspotCentre = IsoMath.TileToScreen(hotspot!.X, hotspot.Y);
        await h.HoverWorld(board, new Vector2(hotspotCentre.X, hotspotCentre.Y));
        h.Assert(board.HoverPick is { } pick && pick.X == hotspot.X && pick.Y == hotspot.Y,
            $"HOVER PLATES {label}: hovering hotspot {hotspot.X},{hotspot.Y} picked {board.HoverPick?.X},{board.HoverPick?.Y} instead");
        h.Assert(!string.IsNullOrWhiteSpace(board.HoverText),
            $"HOVER PLATES {label}: hovering hotspot {hotspot.X},{hotspot.Y} produced no HoverText");
        h.Assert(board.DrawnLabelPlates.Count == board.DrawnExitLabels.Count + 1,
            $"HOVER PLATES {label}: hovering hotspot {hotspot.X},{hotspot.Y} drew {board.DrawnLabelPlates.Count} plates, expected {board.DrawnExitLabels.Count + 1} (exit plates plus one hover plate)");
        h.Assert(board.DrawnLabelPlates.Count(plate => !board.DrawnExitLabels.Any(drawn => drawn.WorldRect == plate.WorldRect)) == 1,
            $"HOVER PLATES {label}: hovering hotspot {hotspot.X},{hotspot.Y} did not draw exactly one non-exit plate");
        AssertNoOverlap(board.DrawnLabelPlates, $"hotspot {hotspot.X},{hotspot.Y}");
        GD.Print($"  HOVER PLATES {label} [{view.RoomId}]: exit, NPC, and hotspot hover plates checked");
    }

    /// <summary>Grab the just-drawn viewport as an image, or null when no
    /// viewport texture is available (headless runs skip the pixel
    /// check, as they skip screenshots).</summary>
    async Task<Image?> CaptureViewportImage(Game2DRealInputHarness h)
    {
        if (!h.ScreenshotsAvailable)
        {
            GD.Print("  EXIT LABEL PIXELS: viewport texture unavailable, pixel check skipped");
            return null;
        }
        await GetTree().ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        var image = h.Ui.GetViewport().GetTexture()?.GetImage();
        if (image is null || image.IsEmpty()) return null;
        // Convert is a no-op when the texture is already RGB8.
        image.Convert(Image.Format.Rgb8);
        return image;
    }

    static bool IsGold(Color c) => c.R > 0.45f && c.G > 0.30f && c.B < 0.35f && c.R > c.G && c.G > c.B;
    static bool IsLightInk(Color c) => c.R > 0.70f && c.G > 0.65f && c.B > 0.50f;

    /// <summary>Pixel-level exit-label check against the drawn viewport.
    /// The plate fill "1a1612ee" is semi-transparent, so floor and wall
    /// colours blend through the interior and interior colours cannot be
    /// trusted. Gate instead on what translucency cannot fake: every edge
    /// of the backing plate must show its gold border (sampled in a 3px
    /// band so half-pixel rasterisation does not matter), and every
    /// rendered line must show light ink across its full measured width.
    /// A plate hidden behind a wall prism fails here even when its
    /// recorded rectangle is perfect.</summary>
    static (bool Ok, string Detail) CheckExitLabelPixels(string label, DrawnExitLabel entry, Image image, Transform2D toImage)
    {
        var r = toImage * entry.ViewportRect;
        // With stretch aspect keep, a window that is not 16:9 letterboxes.
        // The viewport texture is the content only, while canvas rects are
        // in window pixels, so drop the letterbox offset before sampling.
        var window = DisplayServer.WindowGetSize();
        var letterbox = new Vector2(
            Math.Max(0f, (window.X - image.GetWidth()) / 2f),
            Math.Max(0f, (window.Y - image.GetHeight()) / 2f));
        r = new Rect2(r.Position - letterbox, r.Size);
        var pixelScale = Math.Max(1f, toImage.X.Length());
        var band = (int)MathF.Ceiling(pixelScale);
        var x0 = Math.Max(0, (int)MathF.Floor(r.Position.X));
        var y0 = Math.Max(0, (int)MathF.Floor(r.Position.Y));
        var x1 = Math.Min(image.GetWidth() - 1, (int)MathF.Ceiling(r.End.X) - 1);
        var y1 = Math.Min(image.GetHeight() - 1, (int)MathF.Ceiling(r.End.Y) - 1);
        if (x1 - x0 < 4 || y1 - y0 < 4)
            return (false, $"plate viewport rect {r} does not fit in {image.GetWidth()}x{image.GetHeight()}");
        bool GoldAt(int x, int y)
        {
            for (var dy = -band; dy <= band; dy++)
            {
                var yy = y + dy;
                if (yy >= 0 && yy < image.GetHeight() && IsGold(image.GetPixel(x, yy))) return true;
            }
            return false;
        }
        bool GoldAtH(int x, int y)
        {
            for (var dx = -band; dx <= band; dx++)
            {
                var xx = x + dx;
                if (xx >= 0 && xx < image.GetWidth() && IsGold(image.GetPixel(xx, y))) return true;
            }
            return false;
        }
        float Fraction(IEnumerable<bool> samples) =>
            samples.Count() == 0 ? 0f : (float)samples.Count(s => s) / samples.Count();
        var top = Fraction(Enumerable.Range(x0 + 1, x1 - x0 - 1).Select(x => GoldAt(x, y0)));
        var bottom = Fraction(Enumerable.Range(x0 + 1, x1 - x0 - 1).Select(x => GoldAt(x, y1)));
        var left = Fraction(Enumerable.Range(y0 + 1, y1 - y0 - 1).Select(y => GoldAtH(x0, y)));
        var right = Fraction(Enumerable.Range(y0 + 1, y1 - y0 - 1).Select(y => GoldAtH(x1, y)));
        var bordersOk = top >= 0.9f && bottom >= 0.9f && left >= 0.9f && right >= 0.9f;
        // Lines are drawn centred in the plate (see ExplorationLabelLayer),
        // so each line's expected ink interval in viewport pixels follows
        // from its measured world width and the rect's scale. Require light
        // ink in every segment of that interval: a line covered on one
        // side by a wall prism fails even if ink survives on the other.
        var scale = entry.WorldRect.Size.X > 0f ? r.Size.X / entry.WorldRect.Size.X : 1f;
        var lineInk = new List<int>();
        var lineSegs = new List<string>();
        var inkOk = entry.Lines.Count >= 1 && entry.Lines.Count == entry.LineWidths.Count;
        for (var i = 0; i < entry.Lines.Count && inkOk; i++)
        {
            var bandTop = (int)MathF.Floor(r.Position.Y) + (int)MathF.Ceiling(2 * pixelScale) + (int)MathF.Round(i * (int)ExplorationBoard2D.LabelLineHeight * pixelScale);
            var bandBottom = Math.Min(y1 - (int)MathF.Ceiling(2 * pixelScale), bandTop + (int)MathF.Round(13 * pixelScale));
            var inkWidth = entry.LineWidths[i] * scale;
            var inkX0 = r.Position.X + (r.Size.X - inkWidth) * 0.5f;
            var inkX1 = r.Position.X + (r.Size.X + inkWidth) * 0.5f;
            // Glyph side bearings keep ink a couple of pixels inside the
            // measured string width; inset before segmenting.
            var span0 = Math.Max(x0 + (int)MathF.Ceiling(3 * pixelScale), (int)MathF.Ceiling(inkX0 + 3f * pixelScale));
            var span1 = Math.Min(x1 - (int)MathF.Ceiling(3 * pixelScale), (int)MathF.Floor(inkX1 - 3f * pixelScale));
            var segments = span1 > span0 ? Math.Clamp((int)((span1 - span0) / (24f * pixelScale)), 1, 4) : 0;
            var count = 0;
            var covered = 0;
            if (segments > 0)
            {
                for (var s = 0; s < segments; s++)
                {
                    var segX0 = span0 + (int)((long)(span1 - span0 + 1) * s / segments);
                    var segX1 = span0 + (int)((long)(span1 - span0 + 1) * (s + 1) / segments) - 1;
                    var segCount = 0;
                    for (var y = bandTop; y <= bandBottom; y++)
                        for (var x = segX0; x <= segX1; x++)
                            if (IsLightInk(image.GetPixel(x, y))) segCount++;
                    count += segCount;
                    if (segCount > 0) covered++;
                }
            }
            lineInk.Add(count);
            lineSegs.Add($"{covered}/{segments}");
            if (segments == 0 || covered != segments || count < 6) inkOk = false;
        }
        var ok = bordersOk && inkOk;
        return (ok, $"borders top={top:0.00} bottom={bottom:0.00} left={left:0.00} right={right:0.00} lineInk=[{string.Join(",", lineInk)}] lineSegs=[{string.Join(",", lineSegs)}] lines={entry.Lines.Count} viewport={r}");
    }

    // Mirror of ExplorationBoard2D.Concise: drop the whole leading
    // "[Travel → Destination]" segment (keeping the human label, or the
    // destination when there is no human label), then drop any remaining
    // "[...]" segments. The old version only TrimEnd(']')ed, so the
    // mid-string ']' after the destination survived on screen while this
    // check's expectation carried the same bug and the check passed.
    static string Concise(string label)
    {
        var clean = label.Trim();
        if (clean.StartsWith('['))
        {
            var close = clean.IndexOf(']');
            if (close > 0)
            {
                var inner = clean[1..close].Trim();
                var rest = clean[(close + 1)..].Trim();
                if (rest.Length > 0)
                    clean = rest;
                else
                {
                    var arrow = inner.IndexOf('→');
                    clean = arrow >= 0 ? inner[(arrow + 1)..].Trim() : "";
                }
            }
        }
        var result = new System.Text.StringBuilder(clean.Length);
        for (var i = 0; i < clean.Length; i++)
        {
            if (clean[i] == '[')
            {
                while (i < clean.Length && clean[i] != ']') i++;
                continue;
            }
            result.Append(clean[i]);
        }
        return string.Join(" ", result.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries));
    }
}

sealed class PlaytestOptions
{
    public string Mode { get; set; } = "all";
    public int Seed { get; set; } = 42;
    public int Width { get; set; } = 1280;
    public int Height { get; set; } = 720;
    public int FuzzSeeds { get; set; } = 2;
    public int FuzzSteps { get; set; } = 36;
    public string ArtifactDir { get; set; } = "";
    public string ScreenshotDir { get; set; } = "";
    public string ReportPath { get; set; } = "";
    public List<(int Width, int Height)> Resolutions { get; set; } = [];
    public bool Valid { get; set; } = true;
    public string Error { get; set; } = "";

    public static PlaytestOptions Parse()
    {
        var options = new PlaytestOptions();
        options.Width = VesperEnvironment.GetInt("PLAYTEST_WIDTH", options.Width, OS.GetEnvironment);
        options.Height = VesperEnvironment.GetInt("PLAYTEST_HEIGHT", options.Height, OS.GetEnvironment);
        options.Seed = VesperEnvironment.GetInt("PLAYTEST_SEED", options.Seed, OS.GetEnvironment);
        options.FuzzSeeds = VesperEnvironment.GetInt("FUZZ_SEEDS", options.FuzzSeeds, OS.GetEnvironment);
        options.FuzzSteps = VesperEnvironment.GetInt("FUZZ_STEPS", options.FuzzSteps, OS.GetEnvironment);
        options.ScreenshotDir = VesperEnvironment.Get("SCREENSHOT_DIR", OS.GetEnvironment) ?? "";
        options.ReportPath = VesperEnvironment.Get("REPORT", OS.GetEnvironment) ?? "";
        var resolution = VesperEnvironment.Get("PLAYTEST_RESOLUTION", OS.GetEnvironment);
        ApplyResolution(options, resolution);
        var both = false;
        var deep = false;
        var screenshotExplicit = !string.IsNullOrWhiteSpace(options.ScreenshotDir);
        var reportExplicit = !string.IsNullOrWhiteSpace(options.ReportPath);
        foreach (var arg in OS.GetCmdlineUserArgs())
        {
            if (arg.StartsWith("--mode=")) options.Mode = arg["--mode=".Length..];
            else if (arg.StartsWith("--seed=") && int.TryParse(arg["--seed=".Length..], out var seed)) options.Seed = seed;
            else if (arg.StartsWith("--width=") && int.TryParse(arg["--width=".Length..], out var width)) options.Width = width;
            else if (arg.StartsWith("--height=") && int.TryParse(arg["--height=".Length..], out var height)) options.Height = height;
            else if (arg.StartsWith("--resolution=")) ApplyResolution(options, arg["--resolution=".Length..]);
            else if (arg.StartsWith("--fuzz-seeds=") && int.TryParse(arg["--fuzz-seeds=".Length..], out var fuzzSeeds)) options.FuzzSeeds = fuzzSeeds;
            else if (arg.StartsWith("--fuzz-steps=") && int.TryParse(arg["--fuzz-steps=".Length..], out var fuzzSteps)) options.FuzzSteps = fuzzSteps;
            else if (arg.StartsWith("--screenshot-dir="))
            {
                options.ScreenshotDir = arg["--screenshot-dir=".Length..];
                screenshotExplicit = true;
            }
            else if (arg.StartsWith("--report="))
            {
                options.ReportPath = arg["--report=".Length..];
                reportExplicit = true;
            }
            else if (arg.StartsWith("--artifact-dir=")) options.ArtifactDir = arg["--artifact-dir=".Length..];
            else if (arg is "--both-resolutions") both = true;
            else if (arg is "--deep") deep = true;
        }
        if (options.Mode is not ("walk" or "fuzz" or "all"))
        {
            options.Valid = false;
            options.Error = "invalid --mode '" + options.Mode + "'; expected walk, fuzz, or all";
        }
        if (options.Mode == "fuzz" && options.FuzzSeeds <= 0)
        {
            options.Valid = false;
            options.Error = "--fuzz-seeds must be at least 1 in fuzz mode";
        }
        if (deep)
        {
            options.FuzzSeeds = Math.Max(options.FuzzSeeds, 8);
            options.FuzzSteps = Math.Max(options.FuzzSteps, 160);
        }
        if (string.IsNullOrWhiteSpace(options.ArtifactDir))
            options.ArtifactDir = Path.GetFullPath(Path.Combine(ProjectSettings.GlobalizePath("res://"), "..", "playtest-artifacts"));
        if (!screenshotExplicit || string.IsNullOrWhiteSpace(options.ScreenshotDir))
            options.ScreenshotDir = Path.Combine(options.ArtifactDir, "screenshots");
        if (!reportExplicit || string.IsNullOrWhiteSpace(options.ReportPath))
            options.ReportPath = Path.Combine(options.ArtifactDir, "report.json");
        options.Resolutions.Add((options.Width, options.Height));
        if (both)
        {
            if (options.Width != 1920 || options.Height != 1080)
                options.Resolutions.Add((1920, 1080));
            if (options.Width != 1280 || options.Height != 720)
                options.Resolutions.Add((1280, 720));
        }
        return options;
    }

    static void ApplyResolution(PlaytestOptions options, string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return;
        var parts = value.Split('x', 'X');
        if (parts.Length == 2 && int.TryParse(parts[0], out var width) && int.TryParse(parts[1], out var height))
        {
            options.Width = width;
            options.Height = height;
        }
    }

}

sealed class PlaytestReport
{
    public string Status { get; set; } = "fail";
    public string Mode { get; set; } = "";
    public int Seed { get; set; }
    public int ViewportWidth { get; set; }
    public int ViewportHeight { get; set; }
    public bool Headless { get; set; }
    public bool ScreenshotsAvailable { get; set; }
    public string? ScreenshotDir { get; set; }
    public List<string> Screenshots { get; set; } = [];
    public List<string> ScreenshotNotes { get; set; } = [];
    public List<ScenarioResult> Scenarios { get; set; } = [];
    public List<LayoutCheckResult> LayoutChecks { get; set; } = [];
    public List<FuzzSeedResult> Fuzz { get; set; } = [];
    public List<string> Probes { get; set; } = [];
    public ErrorCounts Errors { get; set; } = new();
}

sealed class ScenarioResult
{
    public string Name { get; set; } = "";
    public string Status { get; set; } = "fail";
    public int Seed { get; set; }
    public int ViewportWidth { get; set; }
    public int ViewportHeight { get; set; }
    public string? Error { get; set; }
    public string? ErrorCategory { get; set; }
    public List<string> UiErrors { get; set; } = [];
}

sealed class FuzzSeedResult
{
    public int Seed { get; set; }
    public string Status { get; set; } = "fail";
    public int Steps { get; set; }
    public int MaxSteps { get; set; }
    public string? FinalScreen { get; set; }
    public string? Error { get; set; }
    public int Exploration { get; set; }
    public int Dialogue { get; set; }
    public int Stations { get; set; }
    public int Combat { get; set; }
    public int SkipCount { get; set; }
    public List<string> SkipDetails { get; set; } = [];
    public int HarnessErrorCount { get; set; }
    public int GameErrorCount { get; set; }
    public List<string> HarnessErrors { get; set; } = [];
    public List<string> GameErrors { get; set; } = [];
    public List<string> StuckReports { get; set; } = [];
    public List<string> UiProbeDetails { get; set; } = [];
}

sealed class FuzzStepReportedException : Exception
{
    public FuzzStepReportedException(string message, Exception inner) : base(message, inner) { }
}

sealed class FuzzCoverage
{
    public int Exploration { get; set; }
    public int Dialogue { get; set; }
    public int Stations { get; set; }
    public int Combat { get; set; }
}

sealed class ErrorCounts
{
    public int Unhandled { get; set; }
    public int Godot { get; set; }
    public int Ui { get; set; }
    public List<string> Messages { get; set; } = [];
}

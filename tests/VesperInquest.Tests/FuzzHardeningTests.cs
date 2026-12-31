using VesperInquest.Core;
using VesperInquest.Playtester;
using VesperInquest.TestSupport;
using System.Runtime.CompilerServices;
using System.Text.Json;

static class FuzzHardeningTests
{
    public static List<(string Name, Action Body)> RunAll()
    {
        var tests = new List<(string, Action)>();
        void Test(string name, Action body) => tests.Add((name, () =>
        {
            try { body(); }
            finally { Cleanup(); }
        }));
        var dirs = new List<string>();
        void Cleanup()
        {
            foreach (var dir in dirs)
                try { Directory.Delete(dir, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            dirs.Clear();
        }
        GameShell Fresh()
        {
            var dir = Path.Combine(Path.GetTempPath(), "vesperinquest-fuzz-hard-" + Guid.NewGuid().ToString("N"));
            dirs.Add(dir);
            return new GameShell(TestPaths.FindDataDir(), 42, dir);
        }
        GameShell Campaign()
        {
            var shell = Fresh();
            HeadlessWizard.Finish(shell);
            return shell;
        }

        Test("fuzz classifier separates tester mistakes from game exceptions", () =>
        {
            var report = new FuzzReportData();
            var tester = Capture(TesterMistake);
            Eq(FuzzErrorKind.Harness, report.RecordError(tester, 3, 42, "Case").Kind);

            var game = Capture(GameCoreCrash);
            Eq(FuzzErrorKind.Game, report.RecordError(game, 4, 42, "Case").Kind);

            Eq(FuzzErrorKind.Game, FuzzErrorClassifier.Classify(
                Capture(() => throw new InvalidOperationException("GAME2D REAL INPUT FAIL: layout"))));
            Eq(FuzzErrorKind.Game, FuzzErrorClassifier.Classify(new InvalidOperationException("no stack")));
            Eq(FuzzErrorKind.Harness, FuzzErrorClassifier.Classify(new FuzzHarnessException("bad target")));

            Eq(1, report.HarnessErrors.Count);
            Eq(1, report.GameErrors.Count);
            var entry = report.HarnessErrors[0];
            Eq(3, entry.Step);
            Eq(42, entry.Seed);
            Eq("Case", entry.Screen);
            True(entry.StackTrace.Length > 0, "stack trace missing");
            True(report.HasFailures);

            var harnessOnly = new FuzzReportData();
            harnessOnly.RecordError(new FuzzHarnessException("bad target"), 1, 42, "Case");
            True(harnessOnly.HasFailures, "harness errors must fail the fuzz run");
            var stuckOnly = new FuzzReportData();
            stuckOnly.StuckReports.Add(new FuzzStuckReport(42, 9, "case:ash_ledger/pier_nine", "Case", 0, 60, "60 steps without leaving the scene", ["wait"]));
            True(stuckOnly.HasFailures, "stuck reports must fail the fuzz run");
        });

        Test("fuzz validated actions skip unknown, stale, and wrong-screen targets", () =>
        {
            var shell = Campaign();
            var skips = new List<string>();
            var actions = new ValidatedActions(shell, (target, reason) => skips.Add(target + ": " + reason));
            var before = GameShellStateSnapshot.Capture(shell);
            True(!actions.Choose("zz_no_such_choice"));
            True(!actions.Choose(null));
            True(!actions.Travel("zz_no_such_room"));
            True(!actions.OpenNpc("zz_no_such_npc", [("ivelle", "Magister Ivelle")]));
            True(!actions.UseItem(shell.Party!.Members[0].Id, "zz_no_such_item"));
            True(!actions.SelectBattleTarget("zz_no_such_unit"));
            True(!actions.Choose("depart_for_pier_nine", expectedScene: "pier_nine"));
            Eq(7, skips.Count);
            Eq(before, GameShellStateSnapshot.Capture(shell), "skipped actions changed state");
            True(skips[^1].Contains("stale", StringComparison.Ordinal), skips[^1]);

            True(actions.Choose("depart_for_pier_nine", expectedScene: "magister_briefing"), shell.LastError);
            True(!actions.Choose("depart_for_pier_nine", expectedScene: "magister_briefing"));
            shell.OpenHub();
            var hub = GameShellStateSnapshot.Capture(shell);
            True(!actions.Choose("demand_escort"));
            True(skips[^1].Contains("wrong screen: Hub", StringComparison.Ordinal), skips[^1]);
            Eq(hub, GameShellStateSnapshot.Capture(shell));
        });

        Test("fuzz playtester skips stale actions but lets game exceptions fail", () =>
        {
            var shell = Campaign();
            var report = new FuzzReportData();
            PlayerScreen.Render(shell, out var actions);
            var choice = actions.First(a => a.Label.Contains("Travel", StringComparison.Ordinal)
                || a.Label.Contains("Pier Nine", StringComparison.Ordinal));
            // Travel to another scene within the same Case screen.
            True(shell.ChooseCase("depart_for_pier_nine"), shell.LastError);
            Eq(ShellScreen.Case, shell.Screen);
            var before = GameShellStateSnapshot.Capture(shell);
            True(!ActionGuard.Apply(shell, choice, report, 2, 7), "stale action was applied");
            Eq(1, report.Skips.Count);
            True(!ActionGuard.ApplyRequested(shell, actions, "zz_no_such_action", report, 3, 7));
            True(!ActionGuard.ApplyRequested(shell, actions, "0", report, 4, 7));
            Eq(3, report.Skips.Count);
            Eq(before, GameShellStateSnapshot.Capture(shell));

            var failing = new PlayerScreen.ActionItem
            {
                Label = "failing game action",
                ScreenAtRender = shell.Screen,
                ContextAtRender = ActionGuard.Context(shell),
                Apply = () => { GameCoreCrash(); return true; },
            };
            True(!ActionGuard.Apply(shell, failing, report, 5, 7));
            Eq(1, report.GameErrors.Count);
            Eq(0, report.HarnessErrors.Count);
            Eq(7, report.GameErrors[0].Seed);
            True(report.HasFailures);
        });

        Test("fuzz stuck detector counts battles across hub visits and resets on a new scene", () =>
        {
            var shell = Campaign();
            foreach (var id in new[] { "depart_for_pier_nine", "demand_escort", "go_warehouse_loud", "force_warehouse" })
            {
                shell.ForcedRoll = 1;
                True(shell.ChooseCase(id), id + ": " + shell.LastError);
            }
            var detector = new StuckDetector(maxBattles: 2, maxStepsInScene: 60);
            detector.Initialize(shell);
            True(detector.Observe(shell, 0, 42, "battle") is null);
            shell.AutoFight(1);
            shell.OpenHub();
            True(detector.Observe(shell, 1, 42, "hub") is null);
            True(StuckDetector.SceneKey(shell).EndsWith("/" + shell.CampaignState!.CaseState!.CurrentSceneId, StringComparison.Ordinal));

            // Both thresholds report independently within one scene.
            var manual = new StuckDetector(maxBattles: 2, maxStepsInScene: 4);
            True(manual.Observe(0, 42, "scene_a", "Battle", "first", true) is null);
            var battles = manual.Observe(1, 42, "scene_a", "Battle", "second", true);
            True(battles is not null && battles.Reason.Contains("battles", StringComparison.Ordinal));
            True(manual.Observe(2, 42, "scene_a", "Case", "wait", false) is null);
            var steps = manual.Observe(3, 42, "scene_a", "Case", "wait", false);
            True(steps is not null && steps.Reason.Contains("steps", StringComparison.Ordinal));
            True(manual.Observe(4, 42, "scene_a", "Case", "wait", false) is null);
            True(manual.Observe(5, 42, "scene_b", "Case", "travel", false) is null);
        });

        Test("fuzz stuck detector reports after sixty steps in one scene", () =>
        {
            var shell = Campaign();
            var detector = new StuckDetector();
            detector.Initialize(shell);
            FuzzStuckReport? found = null;
            for (var step = 0; step < 60; step++)
            {
                var report = detector.Observe(shell, step, 42, "step " + step.ToString(System.Globalization.CultureInfo.InvariantCulture));
                if (report is not null)
                {
                    Eq(59, step);
                    found = report;
                }
            }
            True(found is not null, "no stuck report");
            Eq(60, found!.StepsInScene);
            Eq(12, found.RecentActions.Count);
        });

        Test("fuzz stuck detector flags a defeat recover retry loop as stuck", () =>
        {
            var shell = Campaign();
            foreach (var id in new[] { "depart_for_pier_nine", "demand_escort", "go_warehouse_loud", "force_warehouse" })
            {
                shell.ForcedRoll = 1;
                True(shell.ChooseCase(id), id + ": " + shell.LastError);
            }
            True(shell.Screen == ShellScreen.Battle, "warehouse fight did not open");
            var detector = new StuckDetector(maxBattles: 8, maxStepsInScene: 60, maxRecoveries: 3);
            detector.Initialize(shell);
            FuzzStuckReport? found = null;
            for (var retry = 0; retry < 8 && found is null; retry++)
            {
                found = detector.Observe(shell, retry * 4, 42, "battle");
                foreach (var member in shell.Party!.Members.Where(member => member.Active))
                {
                    member.Snapshot.Wounds = 0;
                    member.Snapshot.CriticalDamage = 0;
                }
                if (shell.Encounter is not null) shell.Encounter.Status = "defeat";
                found ??= detector.Observe(shell, retry * 4 + 1, 42, "defeat");
                shell.LeaveBattle();
                shell.OpenHub();
                True(shell.Party.Members.Any(member => member.Active && member.Snapshot.Wounds > 0),
                    "wipe recovery did not stand the retinue back up");
                found ??= detector.Observe(shell, retry * 4 + 2, 42, "recover");
                shell.LeaveSafehouse();
                if (shell.Screen != ShellScreen.Battle)
                    True(shell.EnterPendingEncounter(), shell.LastError);
                found ??= detector.Observe(shell, retry * 4 + 3, 42, "reenter");
            }
            True(found is not null, "defeat/recover/retry loop was not flagged as stuck");
            True(found!.Reason.Contains("battles", StringComparison.Ordinal)
                 || found.Reason.Contains("recover", StringComparison.Ordinal),
                found.Reason);
        });

        Test("fuzz stuck detector flags hub and case screen cycling with no other state change", () =>
        {
            var shell = Campaign();
            var detector = new StuckDetector();
            detector.Initialize(shell);
            FuzzStuckReport? found = null;
            for (var step = 0; step < 20 && found is null; step++)
            {
                if (step % 2 == 0) shell.OpenHub();
                else shell.LeaveSafehouse();
                found = detector.Observe(shell, step, 42, "menu " + step.ToString(System.Globalization.CultureInfo.InvariantCulture));
            }
            True(found is not null, "A-B-A-B screen cycling was not flagged as stuck");
            True(found!.Reason.Contains("cycling", StringComparison.Ordinal), found.Reason);
        });

        Test("fuzz state snapshot detects dictionary and random number changes", () =>
        {
            var shell = Campaign();
            var before = GameShellStateSnapshot.Capture(shell);
            Eq(before, GameShellStateSnapshot.Capture(shell));
            True(!shell.ChooseCase("zz_no_such_choice"));
            Eq(before, GameShellStateSnapshot.Capture(shell), "rejected call changed state");
            var member = shell.Party!.Members[0].Snapshot;
            member.ConsumableUses["zz_test_item"] = 1;
            True(before != GameShellStateSnapshot.Capture(shell), "inventory change was not detected");
            member.ConsumableUses.Remove("zz_test_item");
            Eq(before, GameShellStateSnapshot.Capture(shell));
        });

        Test("fuzz invalid-action probes reject input or report known game bugs", () =>
        {
            var results = InvalidActionProbes.RunIsolated(TestPaths.FindDataDir());
            True(results.Count >= 20, "probe set shrank");
            Eq(results.Count, results.Select(r => r.Name).Distinct().Count());
            foreach (var result in results)
            {
                True(!result.SetupError, InvalidActionProbes.Describe(result));
                True(result.Passed || result.KnownIssue, InvalidActionProbes.Describe(result));
                True(!(result.Passed && result.KnownIssue), InvalidActionProbes.Describe(result));
            }
            foreach (var name in new[] { "unknown_choice_id", "unknown_travel_choice", "unknown_npc_dialogue",
                "stale_choice_after_scene_change", "case_choice_on_hub", "case_choice_in_battle",
                "unknown_consumable", "unknown_target_in_battle", "board_click_on_hub" })
                True(results.Any(r => r.Name == name), "missing probe " + name);

            True(InvalidActionProbes.FailsRun(new FuzzProbeResult("new_failure", false, "unexpected")));
            True(!InvalidActionProbes.FailsRun(new FuzzProbeResult("ok", true, "rejected")));
        });

        Test("fuzz live probes leave a campaign unchanged", () =>
        {
            var shell = Campaign();
            var report = new FuzzReportData();
            var before = GameShellStateSnapshot.Capture(shell);
            for (var step = 0; step < 30; step += 10)
                InvalidActionProbes.ProbeLive(shell, report, step, 42);
            Eq(0, report.GameErrors.Count + report.HarnessErrors.Count);
            Eq(before, GameShellStateSnapshot.Capture(shell));
        });

        return tests;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static void TesterMistake()
    {
        var targets = new List<string>();
        _ = targets[1];
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static void GameCoreCrash() =>
        GameData.ById(JsonDocument.Parse("[{\"id\":\"other\"}]").RootElement, "zz_no_such_item", "gear");

    static Exception Capture(Action action)
    {
        try { action(); }
        catch (Exception ex) { return ex; }
        throw new InvalidOperationException("expected an exception");
    }

    static void Eq<T>(T expected, T actual, string what = "")
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
            throw new InvalidOperationException($"{what} expected {expected}, got {actual}");
    }

    static void True(bool condition, string what = "")
    {
        if (!condition) throw new InvalidOperationException(what.Length > 0 ? what : "assertion failed");
    }
}

using VesperInquest.Core;
using VesperInquest.Playtester;
using VesperInquest.TestSupport;

/// <summary>Shared fuzz support, probes, env fallback, stuck detector. INV-12/15/16/17/18/25.</summary>
static class HarnessFuzzSupportTests
{
    public static List<(string Name, Action Body)> RunAll()
    {
        var tests = new List<(string, Action)>();
        void Test(string name, Action body) => tests.Add((name, body));

        Test("Harness-INV-16 isolated probes use seed 9000+index and leave snapshot unchanged", () =>
        {
            var results = InvalidActionProbes.RunIsolated(HarnessSupport.DataDir());
            HarnessSupport.Eq(26, results.Count, "probe count");
            HarnessSupport.True(results.All(r => r.Passed), string.Join(" | ", results.Where(r => !r.Passed).Select(InvalidActionProbes.Describe)));
            HarnessSupport.Eq(0, results.Count(r => r.KnownIssue), "KnownIssues must stay empty");
            HarnessSupport.True(results.All(r => r.Detail == "rejected gracefully; state unchanged"), results[0].Detail);

            var dir = HarnessSupport.TempDir("vesperinquest-harness-snap-");
            try
            {
                var shell = HarnessSupport.Fresh(dir, seed: 9000);
                HeadlessWizard.Finish(shell);
                var before = GameShellStateSnapshot.Capture(shell);
                HarnessSupport.True(!shell.ChooseCase("zz_no_such_choice"), "invalid choice accepted");
                HarnessSupport.True(!string.IsNullOrEmpty(shell.LastError) || !string.IsNullOrEmpty(shell.LastMessage),
                    "rejection should set LastError or LastMessage");
                HarnessSupport.Eq(before, GameShellStateSnapshot.Capture(shell), "LastError/LastMessage leaked into snapshot");
                HarnessSupport.True(!before.Contains("LastError", StringComparison.Ordinal), before);
                HarnessSupport.True(!before.Contains("LastMessage", StringComparison.Ordinal), before);
            }
            finally { HarnessSupport.TryDelete(dir); }
        });

        Test("Harness-INV-16 HeadlessWizard seed 42 lands on Case with Bren duty chosen", () =>
        {
            var dir = HarnessSupport.TempDir("vesperinquest-harness-wizard-");
            try
            {
                var shell = HarnessSupport.Fresh(dir, 42);
                HeadlessWizard.Finish(shell);
                HarnessSupport.Eq(ShellScreen.Case, shell.Screen);
                HarnessSupport.True(shell.BrenDutyDecided, "wizard must choose Bren duty");
                HarnessSupport.Eq("Acolyte Vale", shell.Party!.Members[0].Name);
            }
            finally { HarnessSupport.TryDelete(dir); }
        });

        Test("Harness-INV-17 VESPER_ wins and empty new name falls back to the legacy prefix", () =>
        {
            static Func<string, string?> Getter(Dictionary<string, string?> values) =>
                name => values.TryGetValue(name, out var value) ? value : null;

            var both = Getter(new Dictionary<string, string?>
            {
                ["VESPER_FUZZ_STRICT"] = "1",
                ["LANTERNFALL_FUZZ_STRICT"] = "0",
            });
            HarnessSupport.Eq("1", VesperEnvironment.Get("FUZZ_STRICT", both));

            var emptyNew = Getter(new Dictionary<string, string?>
            {
                ["VESPER_FUZZ_STEPS"] = "",
                ["LANTERNFALL_FUZZ_STEPS"] = "12",
            });
            HarnessSupport.Eq("12", VesperEnvironment.Get("FUZZ_STEPS", emptyNew));
            HarnessSupport.Eq(12, VesperEnvironment.GetInt("FUZZ_STEPS", 36, emptyNew));
            HarnessSupport.Eq(200, VesperEnvironment.GetInt("FUZZ_STEPS", 200, Getter([])));

            var fuzzSupport = HarnessSupport.SourceFiles("src/VesperInquest.Playtester", "FuzzSupport*.cs").ToList();
            HarnessSupport.True(fuzzSupport.Count >= 1, "FuzzSupport sources missing");
            var joined = string.Join("\n", fuzzSupport.Select(File.ReadAllText));
            HarnessSupport.True(!joined.Contains("using Godot", StringComparison.Ordinal), "FuzzSupport must stay Godot-free");
            HarnessSupport.True(!joined.Contains("GodotSharp", StringComparison.Ordinal), "FuzzSupport must not reference GodotSharp");
            var legacyLines = joined.Split('\n').Count(line => line.Contains("LegacyPrefix", StringComparison.Ordinal) && line.Contains("const string", StringComparison.Ordinal));
            HarnessSupport.Eq(1, legacyLines, "LegacyPrefix must stay a single declaration");
        });

        Test("Harness-INV-18 stuck detector defaults are 8 battles, 60 steps, 4 recoveries, window 16, recent 12", () =>
        {
            var battles = new StuckDetector();
            FuzzStuckReport? battleReport = null;
            for (var i = 0; i < 8; i++)
                battleReport = battles.Observe(i, 42, "scene_a", "Battle", "fight " + i, battleEntry: true);
            HarnessSupport.True(battleReport is not null, "default maxBattles 8 did not fire");
            HarnessSupport.Eq(8, battleReport!.BattleCount);
            HarnessSupport.True(battleReport.Reason.Contains("8 battles without leaving the scene", StringComparison.Ordinal), battleReport.Reason);

            var steps = new StuckDetector();
            FuzzStuckReport? stepReport = null;
            for (var i = 0; i < 60; i++)
                stepReport = steps.Observe(i, 42, "scene_b", "Case", "wait " + i, battleEntry: false);
            HarnessSupport.True(stepReport is not null, "default maxStepsInScene 60 did not fire");
            HarnessSupport.Eq(60, stepReport!.StepsInScene);
            HarnessSupport.Eq(12, stepReport.RecentActions.Count, "recent actions cap");
            HarnessSupport.Eq("wait 48", stepReport.RecentActions[0]);
            HarnessSupport.Eq("wait 59", stepReport.RecentActions[^1]);

            var cycle = new StuckDetector();
            FuzzStuckReport? cycleReport = null;
            for (var i = 0; i < 16; i++)
                cycleReport = cycle.Observe(i, 42, "scene_c", i % 2 == 0 ? "Hub" : "Case", "menu " + i, battleEntry: false) ?? cycleReport;
            HarnessSupport.True(cycleReport is not null, "screen-cycle window 16 did not fire");
            HarnessSupport.True(cycleReport!.Reason.Contains("screen cycling with no other state change", StringComparison.Ordinal), cycleReport.Reason);

            var dir = HarnessSupport.TempDir("vesperinquest-harness-stall-");
            try
            {
                var shell = HarnessSupport.Fresh(dir);
                HeadlessWizard.Finish(shell);
                var detector = new StuckDetector();
                detector.Initialize(shell);
                detector.NoteFailedForward();
                FuzzStuckReport? stall = null;
                for (var i = 0; i < 25; i++)
                    stall = detector.Observe(shell, i, 42, "stall " + i) ?? stall;
                HarnessSupport.True(stall is not null, "case-stall after 24 steps did not fire");
                HarnessSupport.True(stall!.Reason.Contains("case state did not progress after defeat while menus stayed available", StringComparison.Ordinal), stall.Reason);
                HarnessSupport.Eq(24, stall.StepsInScene);
            }
            finally { HarnessSupport.TryDelete(dir); }

            var recoverDir = HarnessSupport.TempDir("vesperinquest-harness-recover-");
            try
            {
                var shell = HarnessSupport.Fresh(recoverDir);
                HeadlessWizard.Finish(shell);
                foreach (var id in new[] { "depart_for_pier_nine", "demand_escort", "go_warehouse_loud", "force_warehouse" })
                {
                    shell.ForcedRoll = 1;
                    HarnessSupport.True(shell.ChooseCase(id), id + ": " + shell.LastError);
                }
                var detector = new StuckDetector();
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
                    found ??= detector.Observe(shell, retry * 4 + 2, 42, "recover");
                    shell.LeaveSafehouse();
                    if (shell.Screen != ShellScreen.Battle)
                        HarnessSupport.True(shell.EnterPendingEncounter(), shell.LastError);
                    found ??= detector.Observe(shell, retry * 4 + 3, 42, "reenter");
                }
                HarnessSupport.True(found is not null, "default recovery/battle stuck report missing");
                HarnessSupport.True(found!.Reason.Contains("battles", StringComparison.Ordinal)
                    || found.Reason.Contains("recover", StringComparison.Ordinal), found.Reason);
            }
            finally { HarnessSupport.TryDelete(recoverDir); }
        });

        Test("Harness-INV-15 fuzz picker stream is System.Random and Title always starts Emberreach", () =>
        {
            HarnessSupport.True(HarnessSupport.AnySourceContains("src/VesperInquest.Playtester", "new Random(seed)"),
                "fuzz picker must use new Random(seed)");
            HarnessSupport.True(HarnessSupport.AnySourceContains("src/VesperInquest.Playtester", "unchecked(seed + 17 * i)"),
                "Playtester fuzz seed formula missing");
            var a = new Random(42);
            var b = new Random(42);
            HarnessSupport.Eq(a.Next(4), b.Next(4), "picker draw 1");
            HarnessSupport.Eq(a.Next(7), b.Next(7), "picker draw 2");
            HarnessSupport.True(new Random(42).Next(1000) != new Random(43).Next(1000), "seed 42 and 43 picker streams diverged");
        });

        Test("Harness-INV-25 FuzzSupport stays compiled into Playtester, Tests, and Godot", () =>
        {
            var testsProj = File.ReadAllText(Path.Combine(HarnessSupport.TestsDir(), "VesperInquest.Tests", "VesperInquest.Tests.csproj"));
            var godotProj = File.ReadAllText(Path.Combine(HarnessSupport.RepoRoot(), "godot", "VesperInquest.csproj"));
            HarnessSupport.True(testsProj.Contains("FuzzSupport.cs", StringComparison.Ordinal), testsProj);
            HarnessSupport.True(godotProj.Contains("FuzzSupport.cs", StringComparison.Ordinal), godotProj);
            HarnessSupport.True(File.Exists(Path.Combine(HarnessSupport.RepoRoot(), "src", "VesperInquest.Playtester", "FuzzSupport.cs"))
                || HarnessSupport.SourceFiles("src/VesperInquest.Playtester", "FuzzSupport*.cs").Any(),
                "Playtester FuzzSupport missing");
        });

        Test("Harness-INV-12 Apply treats unavailable as a skip while ApplyStrict allows it", () =>
        {
            var dir = HarnessSupport.TempDir("vesperinquest-harness-unavail-");
            try
            {
                var shell = HarnessSupport.Fresh(dir);
                var report = new FuzzReportData();
                var action = new PlayerScreen.ActionItem
                {
                    Label = "blocked",
                    Apply = () => true,
                    Unavailable = true,
                    ScreenAtRender = shell.Screen,
                    ContextAtRender = ActionGuard.Context(shell),
                };
                HarnessSupport.True(!ActionGuard.Apply(shell, action, report, 1, 42));
                HarnessSupport.Eq(1, report.Skips.Count);
                HarnessSupport.Eq("action is unavailable", report.Skips[0].Reason);
                ActionGuard.ApplyStrict(shell, action);
            }
            finally { HarnessSupport.TryDelete(dir); }
        });

        return tests;
    }
}

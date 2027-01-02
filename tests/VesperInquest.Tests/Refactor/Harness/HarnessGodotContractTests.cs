using System.Text.Json;

/// <summary>Godot suite seeds, strategy lists, real-input CI, report updater. INV-19/20/27/28.</summary>
static class HarnessGodotContractTests
{
    public static List<(string Name, Action Body)> RunAll()
    {
        var tests = new List<(string, Action)>();
        void Test(string name, Action body) => tests.Add((name, body));

        Test("Harness-INV-20 Godot playthroughs pin seed 42 and keep suite print prefixes", () =>
        {
            HarnessSupport.True(HarnessSupport.AnySourceContains("godot", "Shell.ForcedSeed = 42"), "Emberreach seed pin");
            HarnessSupport.True(HarnessSupport.AnySourceContains("godot", "ui.SeedOverride = 42")
                || HarnessSupport.AnySourceContains("godot", "SeedOverride = 42"), "Game2D seed pin");
            HarnessSupport.True(HarnessSupport.AnySourceContains("godot", "EMBERREACH SUITE ALL PASSED"));
            HarnessSupport.True(HarnessSupport.AnySourceContains("godot", "GAME2D SUITE ALL PASSED"));
            HarnessSupport.True(HarnessSupport.AnySourceContains("godot", "GAME2D REAL INPUT ALL PASSED"));
            string[] emberreach =
            [
                "chargen kit and retinue",
                "magister dialogue submenu",
                "safe house return to study",
                "loadout from case, hub, and grid",
                "travel labels and resolved choices",
                "tactical grid combat",
                "cleared warehouse cannot retrigger",
            ];
            foreach (var name in emberreach)
                HarnessSupport.True(HarnessSupport.AnySourceContains("godot", "\"" + name + "\""), "missing Emberreach strategy " + name);
            string[] game2d =
            [
                "cold start title screen",
                "chargen overlay and case choices",
                "magister dialogue submenu",
                "skill test reroll and resolved choices",
                "save load v2 round trip",
                "safe house hub save load v2 round trip",
                "safe house and loadout overlays",
                "pier nine warehouse isometric combat",
                "disengage hotbar action",
                "map layer exploration reachability",
                "lantern-spark reroll survives drawer dismiss",
                "safe house station close button",
                "outcome drawer continue buttons stay unique",
                "arrival banner survives drawer, tile, refresh, and save",
                "dismissed arrival stays dismissed after fresh load",
                "visible arrival survives fresh load",
            ];
            foreach (var name in game2d)
                HarnessSupport.True(HarnessSupport.AnySourceContains("godot", "\"" + name + "\""), "missing Game2D strategy " + name);
        });

        Test("Harness-INV-19 real-input CI stays mode all, 2 fuzz seeds, 36 steps, seed formula i+1", () =>
        {
            var ci = File.ReadAllText(Path.Combine(HarnessSupport.RepoRoot(), ".github", "workflows", "ci.yml"));
            HarnessSupport.True(ci.Contains("--mode=all --fuzz-seeds=2 --fuzz-steps=36", StringComparison.Ordinal), ci);
            HarnessSupport.True(HarnessSupport.AnySourceContains("godot", "options.Seed + 17 * (i + 1)"),
                "real-input fuzz seed formula missing");
            HarnessSupport.Eq(59, 42 + 17 * (0 + 1));
            HarnessSupport.Eq(76, 42 + 17 * (1 + 1));
            HarnessSupport.True(42 + 17 * (0 + 1) != unchecked(42 + 17 * 0), "real-input formula must differ from Playtester");
            var sh = File.ReadAllText(Path.Combine(HarnessSupport.RepoRoot(), "godot", "run_real_input_playtest.sh"));
            var ps1 = File.ReadAllText(Path.Combine(HarnessSupport.RepoRoot(), "godot", "run_real_input_playtest.ps1"));
            HarnessSupport.True(sh.Contains("VESPER_", StringComparison.Ordinal) && sh.Contains("LANTERNFALL_", StringComparison.Ordinal), "sh env fallback");
            HarnessSupport.True(ps1.Contains("VESPER_", StringComparison.Ordinal) && ps1.Contains("LANTERNFALL_", StringComparison.Ordinal), "ps1 env fallback");
        });

        Test("Harness-INV-27 headless real-input skips PNG writes when the viewport has no texture", () =>
        {
            HarnessSupport.True(HarnessSupport.AnySourceContains("godot", "screenshot skipped (no viewport texture)"),
                "headless screenshot skip message missing");
            HarnessSupport.True(HarnessSupport.AnySourceContains("godot", "if (Headless) return false;"),
                "headless ScreenshotsAvailable guard missing");
        });

        Test("Harness-INV-28 report updater exits 0 only when status pass, process 0, and Godot errors 0", () =>
        {
            var dir = HarnessSupport.TempDir("vesperinquest-harness-report-");
            try
            {
                var script = Path.Combine(HarnessSupport.RepoRoot(), "godot", "update_real_input_report.cs");
                HarnessSupport.True(File.Exists(script), script);

                void WriteReport(string status)
                {
                    File.WriteAllText(Path.Combine(dir, "report.json"),
                        "{\n  \"status\": \"" + status + "\",\n  \"errors\": { \"godot\": 0, \"messages\": [] }\n}\n");
                }

                WriteReport("pass");
                var ok = HarnessSupport.Run("dotnet", ["run", script, "--", Path.Combine(dir, "report.json"), "0", "0"], HarnessSupport.RepoRoot(), timeoutMs: 60000);
                HarnessSupport.Eq(0, ok.ExitCode, ok.StdOut + ok.StdErr);

                WriteReport("pass");
                var godotErr = HarnessSupport.Run("dotnet", ["run", script, "--", Path.Combine(dir, "report.json"), "1", "0"], HarnessSupport.RepoRoot(), timeoutMs: 60000);
                HarnessSupport.Eq(1, godotErr.ExitCode, godotErr.StdOut + godotErr.StdErr);

                WriteReport("pass");
                var procErr = HarnessSupport.Run("dotnet", ["run", script, "--", Path.Combine(dir, "report.json"), "0", "1"], HarnessSupport.RepoRoot(), timeoutMs: 60000);
                HarnessSupport.Eq(1, procErr.ExitCode, procErr.StdOut + procErr.StdErr);

                WriteReport("fail");
                var failStatus = HarnessSupport.Run("dotnet", ["run", script, "--", Path.Combine(dir, "report.json"), "0", "0"], HarnessSupport.RepoRoot(), timeoutMs: 60000);
                HarnessSupport.Eq(1, failStatus.ExitCode, failStatus.StdOut + failStatus.StdErr);

                var usage = HarnessSupport.Run("dotnet", ["run", script, "--", Path.Combine(dir, "report.json")], HarnessSupport.RepoRoot(), timeoutMs: 60000);
                HarnessSupport.Eq(1, usage.ExitCode);
                HarnessSupport.True(usage.StdErr.Contains("usage: dotnet run godot/update_real_input_report.cs -- REPORT ERROR_COUNT STATUS", StringComparison.Ordinal), usage.StdErr);

                WriteReport("pass");
                var rewritten = HarnessSupport.Run("dotnet", ["run", script, "--", Path.Combine(dir, "report.json"), "0", "0"], HarnessSupport.RepoRoot(), timeoutMs: 60000);
                HarnessSupport.Eq(0, rewritten.ExitCode);
                using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(dir, "report.json")));
                HarnessSupport.Eq("pass", doc.RootElement.GetProperty("status").GetString());
                HarnessSupport.Eq(0, doc.RootElement.GetProperty("errors").GetProperty("godot").GetInt32());
            }
            finally { HarnessSupport.TryDelete(dir); }
        });

        Test("Harness-INV-17 real-input scripts keep VESPER_ then legacy fallback", () =>
        {
            var sh = File.ReadAllText(Path.Combine(HarnessSupport.RepoRoot(), "godot", "run_real_input_playtest.sh"));
            HarnessSupport.True(sh.Contains("VESPER_${suffix}", StringComparison.Ordinal), sh);
            HarnessSupport.True(sh.Contains("LANTERNFALL_${suffix}", StringComparison.Ordinal), sh);
        });

        return tests;
    }
}

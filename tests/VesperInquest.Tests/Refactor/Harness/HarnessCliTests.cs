/// <summary>Playtester and console-runner CLI contracts. Harness-INV-06/07/08/13.</summary>
static class HarnessCliTests
{
    public static List<(string Name, Action Body)> RunAll()
    {
        var tests = new List<(string, Action)>();
        void Test(string name, Action body) => tests.Add((name, body));

        Test("Harness-INV-06 --list prints every registered name and exits 0 without running bodies", () =>
        {
            var result = HarnessSupport.RunTests("--list");
            HarnessSupport.Eq(0, result.ExitCode, result.StdErr);
            HarnessSupport.True(!result.StdOut.Contains("PASS ", StringComparison.Ordinal), "--list ran test bodies");
            HarnessSupport.True(!result.StdOut.Contains("FAIL ", StringComparison.Ordinal), "--list ran test bodies");
            var names = HarnessSupport.Lf(result.StdOut).Split('\n', StringSplitOptions.RemoveEmptyEntries);
            var baseline = File.ReadAllLines(Path.Combine(HarnessSupport.TestsDir(), "VesperInquest.Tests", "Refactor", "Harness", "baseline-test-names.txt"));
            HarnessSupport.Eq(609, baseline.Length, "baseline name count");
            HarnessSupport.True(names.Length >= 609, "list shrank below 609");
            for (var i = 0; i < 609; i++)
                HarnessSupport.Eq(baseline[i], names[i], "registration order at " + i);
            HarnessSupport.Eq(names.Length, names.Distinct(StringComparer.Ordinal).Count(), "duplicate test names");
            HarnessSupport.True(names.Any(n => n.Contains("Harness-INV-06", StringComparison.Ordinal)), "Harness tests missing from --list");
        });

        Test("Harness-INV-07 --filter missing empty or unmatched exits 1; match is case-insensitive", () =>
        {
            var missing = HarnessSupport.RunTests("--filter");
            HarnessSupport.Eq(1, missing.ExitCode);
            HarnessSupport.True(missing.StdErr.Contains("error: --filter requires a substring value", StringComparison.Ordinal), missing.StdErr);

            var empty = HarnessSupport.RunTests("--filter=");
            HarnessSupport.Eq(1, empty.ExitCode);
            HarnessSupport.True(empty.StdErr.Contains("error: --filter requires a substring value", StringComparison.Ordinal), empty.StdErr);

            var zero = HarnessSupport.RunTests("--filter", "zz_no_such_harness_test_xyz");
            HarnessSupport.Eq(1, zero.ExitCode);
            HarnessSupport.True(zero.StdOut.Contains("FILTER \"zz_no_such_harness_test_xyz\": 0 matched, 0 passed, 0 failed", StringComparison.Ordinal), zero.StdOut);
            HarnessSupport.True(zero.StdErr.Contains("error: no tests matched filter 'zz_no_such_harness_test_xyz'", StringComparison.Ordinal), zero.StdErr);

            var match = HarnessSupport.RunTests("--filter", "bonus tens digit");
            HarnessSupport.Eq(0, match.ExitCode, match.StdOut + match.StdErr);
            HarnessSupport.True(match.StdOut.Contains("PASS bonus tens digit", StringComparison.Ordinal), match.StdOut);
            HarnessSupport.True(match.StdOut.Contains("FILTER \"bonus tens digit\": 1 matched, 1 passed, 0 failed", StringComparison.Ordinal), match.StdOut);

            var folded = HarnessSupport.RunTests("--filter=BONUS TENS");
            HarnessSupport.Eq(0, folded.ExitCode, folded.StdOut + folded.StdErr);
            HarnessSupport.True(folded.StdOut.Contains("FILTER \"BONUS TENS\": 1 matched, 1 passed, 0 failed", StringComparison.Ordinal), folded.StdOut);
        });

        Test("Harness-INV-08 filtered success does not print ALL; runner source keeps ALL n TESTS PASSED", () =>
        {
            var match = HarnessSupport.RunTests("--filter", "bonus tens digit");
            HarnessSupport.Eq(0, match.ExitCode);
            HarnessSupport.True(!match.StdOut.Contains("ALL ", StringComparison.Ordinal), match.StdOut);
            HarnessSupport.True(HarnessSupport.AnySourceContains("tests/VesperInquest.Tests", "ALL {selected.Count} TESTS PASSED")
                || HarnessSupport.SourceFiles("tests/VesperInquest.Tests", "*.cs")
                    .Any(path => File.ReadAllText(path).Contains("TESTS PASSED", StringComparison.Ordinal)
                                 && File.ReadAllText(path).Contains("ALL {", StringComparison.Ordinal)),
                "unfiltered success line ALL {n} TESTS PASSED missing");
        });

        Test("Harness-INV-13 interactive mode prints player-facing title actions and no odds", () =>
        {
            var result = HarnessSupport.RunPlaytesterStdin("q\n");
            HarnessSupport.Eq(0, result.ExitCode, result.StdErr);
            var text = HarnessSupport.Lf(result.StdOut);
            HarnessSupport.True(text.Contains("Start New Emberreach Campaign", StringComparison.Ordinal), text);
            HarnessSupport.True(text.Contains("Load Saved Game", StringComparison.Ordinal), text);
            HarnessSupport.True(text.Contains("Quick Tactical Skirmish", StringComparison.Ordinal), text);
            HarnessSupport.True(text.Contains("Choose a number (or q to quit):", StringComparison.Ordinal), text);
            HarnessSupport.True(text.Contains("retinue", StringComparison.Ordinal), "title briefing must say retinue");
            HarnessSupport.True(!System.Text.RegularExpressions.Regex.IsMatch(text, @"target\s+\d|\b\d+\s*%|\bodds\b|difficulty\s*[+\-−]?\d", System.Text.RegularExpressions.RegexOptions.IgnoreCase),
                "interactive title leaked odds: " + text);
        });

        Test("Harness Playtester --help exits 0 and keeps the en-dash cases clamp line", () =>
        {
            var help = HarnessSupport.RunPlaytester("--help");
            HarnessSupport.Eq(0, help.ExitCode, help.StdErr);
            var text = HarnessSupport.Lf(help.StdOut);
            HarnessSupport.True(text.StartsWith("Vesper Inquest blind playtester\n", StringComparison.Ordinal), text);
            HarnessSupport.True(text.Contains("--fuzz --seed 42 --fuzz-seeds 8 --steps 200", StringComparison.Ordinal), text);
            HarnessSupport.True(text.Contains("clamped to 1–3", StringComparison.Ordinal), text);
            var shortHelp = HarnessSupport.RunPlaytester("-h");
            HarnessSupport.Eq(0, shortHelp.ExitCode);
            HarnessSupport.Eq(text, HarnessSupport.Lf(shortHelp.StdOut), "-h help text");
        });

        Test("Harness Playtester CLI rejects bad fuzz and cases arguments with exit 1", () =>
        {
            var mix = HarnessSupport.RunPlaytester("--fuzz", "--auto-transcript");
            HarnessSupport.Eq(1, mix.ExitCode);
            HarnessSupport.True(mix.StdErr.Contains("error: --fuzz cannot be combined with transcript modes", StringComparison.Ordinal), mix.StdErr);

            var seeds = HarnessSupport.RunPlaytester("--fuzz", "--fuzz-seeds", "0");
            HarnessSupport.Eq(1, seeds.ExitCode);
            HarnessSupport.True(seeds.StdErr.Contains("error: --fuzz-seeds requires a positive integer", StringComparison.Ordinal), seeds.StdErr);

            var steps = HarnessSupport.RunPlaytester("--fuzz", "--steps", "0");
            HarnessSupport.Eq(1, steps.ExitCode);
            HarnessSupport.True(steps.StdErr.Contains("error: --steps requires a positive integer", StringComparison.Ordinal), steps.StdErr);

            var cases = HarnessSupport.RunPlaytester("--cases");
            HarnessSupport.Eq(1, cases.ExitCode);
            HarnessSupport.True(cases.StdErr.Contains("error: --cases requires an integer from 1 to 3", StringComparison.Ordinal), cases.StdErr);
        });

        Test("Harness Playtester --seed with unparsable value is ignored and stays 42", () =>
        {
            var result = HarnessSupport.RunPlaytester("--seed", "abc", "--auto-transcript", "--cases", "1");
            HarnessSupport.Eq(0, result.ExitCode, result.StdErr);
            var text = HarnessSupport.Lf(result.StdOut);
            HarnessSupport.True(text.Contains("\nSeed: 42\n", StringComparison.Ordinal), text[..Math.Min(80, text.Length)]);
            HarnessSupport.True(text.Contains("\nCases: 1\n", StringComparison.Ordinal), "cases");
        });

        Test("Harness Playtester --cases clamps parsed values into 1..3", () =>
        {
            var low = HarnessSupport.RunPlaytester("--auto-transcript", "--seed", "42", "--cases", "0");
            HarnessSupport.Eq(0, low.ExitCode, low.StdErr);
            HarnessSupport.True(HarnessSupport.Lf(low.StdOut).Contains("\nCases: 1\n", StringComparison.Ordinal), "clamp low");

            var high = HarnessSupport.RunPlaytester("--auto-transcript", "--seed", "42", "--cases", "9");
            HarnessSupport.Eq(0, high.ExitCode, high.StdErr);
            HarnessSupport.True(HarnessSupport.Lf(high.StdOut).Contains("\nCases: 3\n", StringComparison.Ordinal), "clamp high");
        });

        Test("Harness-INV-30 --differential-dump stays stable JSON", () =>
        {
            var first = HarnessSupport.RunTests("--differential-dump");
            var second = HarnessSupport.RunTests("--differential-dump");
            HarnessSupport.Eq(0, first.ExitCode, first.StdErr);
            HarnessSupport.Eq(0, second.ExitCode, second.StdErr);
            HarnessSupport.Eq(HarnessSupport.Lf(first.StdOut).Trim(), HarnessSupport.Lf(second.StdOut).Trim(), "dump drifted");
            const string expected = """{"fate_heal":{"sparks_current":1,"heal_roll":3,"healed":3,"ok":true,"rng_used":1,"wounds":7},"incapacitation":{"incapacitated":true,"wounds":0},"save_load":{"checksum":"500447fcce1073ba75225ddb46605a104f802b18e2e7070e6b12ba203113a319","leader_id":"lead","ok":true,"wounds":9,"xp_total":40},"tactical_hit_location":{"cover_ap":2,"damage_dealt":11,"defender_wounds":29,"hit":true,"hit_location":"right_arm","location_ap":1,"mapping":{"1":"head","10":"left_leg","2":"right_arm","3":"left_arm","4":"body","5":"body","6":"body","7":"right_leg","8":"right_leg","9":"left_leg"},"roll":93,"soak":1},"xp":{"career_rank":1,"xp":40,"xp_total":40}}""";
            using var expectedDoc = System.Text.Json.JsonDocument.Parse(expected);
            using var actualDoc = System.Text.Json.JsonDocument.Parse(first.StdOut);
            HarnessSupport.True(JsonEqual(expectedDoc.RootElement, actualDoc.RootElement), "differential dump mismatch\n" + first.StdOut);
            HarnessSupport.Eq(DifferentialDump.Run().Trim(), first.StdOut.Trim(), "CLI dump vs DifferentialDump.Run");
        });

        return tests;
    }

    static bool JsonEqual(System.Text.Json.JsonElement expected, System.Text.Json.JsonElement actual)
    {
        if (expected.ValueKind != actual.ValueKind) return false;
        switch (expected.ValueKind)
        {
            case System.Text.Json.JsonValueKind.Object:
                var expectedProps = expected.EnumerateObject().ToDictionary(p => p.Name, p => p.Value, StringComparer.Ordinal);
                var actualProps = actual.EnumerateObject().ToDictionary(p => p.Name, p => p.Value, StringComparer.Ordinal);
                if (expectedProps.Count != actualProps.Count) return false;
                foreach (var pair in expectedProps)
                {
                    if (!actualProps.TryGetValue(pair.Key, out var value) || !JsonEqual(pair.Value, value))
                        return false;
                }
                return true;
            case System.Text.Json.JsonValueKind.Array:
                var left = expected.EnumerateArray().ToList();
                var right = actual.EnumerateArray().ToList();
                if (left.Count != right.Count) return false;
                for (var i = 0; i < left.Count; i++)
                    if (!JsonEqual(left[i], right[i])) return false;
                return true;
            default:
                return expected.ToString() == actual.ToString();
        }
    }
}

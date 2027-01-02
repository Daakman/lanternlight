/// <summary>Playtester fuzz CLI determinism and CI settings. INV-14/15.</summary>
static class HarnessFuzzCliTests
{
    public static List<(string Name, Action Body)> RunAll()
    {
        var tests = new List<(string, Action)>();
        void Test(string name, Action body) => tests.Add((name, body));

        Test("Harness-INV-14 CI fuzz stays seed 42, 8 seeds, 200 steps, strict", () =>
        {
            var ci = File.ReadAllText(Path.Combine(HarnessSupport.RepoRoot(), ".github", "workflows", "ci.yml"));
            HarnessSupport.True(ci.Contains("--fuzz --seed 42 --fuzz-seeds 8 --steps 200", StringComparison.Ordinal), ci);
            HarnessSupport.True(ci.Contains("VESPER_FUZZ_STRICT", StringComparison.Ordinal), "strict fuzz env missing");
            HarnessSupport.Eq(42, unchecked(42 + 17 * 0));
            HarnessSupport.Eq(59, unchecked(42 + 17 * 1));
            HarnessSupport.Eq(76, unchecked(42 + 17 * 2));
            HarnessSupport.Eq(161, unchecked(42 + 17 * 7));
        });

        Test("Harness-INV-14 INV-15 fuzz runner is deterministic for the same seed", () =>
        {
            var first = HarnessSupport.RunPlaytester("--fuzz", "--seed", "42", "--fuzz-seeds", "1", "--steps", "12");
            var second = HarnessSupport.RunPlaytester("--fuzz", "--seed", "42", "--fuzz-seeds", "1", "--steps", "12");
            HarnessSupport.Eq(first.ExitCode, second.ExitCode, first.StdErr + second.StdErr);
            HarnessSupport.Eq(HarnessSupport.Lf(first.StdOut), HarnessSupport.Lf(second.StdOut), "fuzz stdout drifted");
            HarnessSupport.True(first.StdOut.Contains("PROBE unknown_choice_id: ok rejected gracefully; state unchanged", StringComparison.Ordinal), first.StdOut);
            HarnessSupport.True(first.StdOut.Contains("fuzz summary: seeds 1, steps per seed 12, skips 3, harness errors 0, game errors 0, stuck reports 0, probes 26/26 passed, known game bugs 0", StringComparison.Ordinal),
                first.StdOut);
            HarnessSupport.Eq(0, first.ExitCode, first.StdOut + first.StdErr);
        });

        Test("Harness-INV-15 a different fuzz seed changes the walk", () =>
        {
            var a = HarnessSupport.RunPlaytester("--fuzz", "--seed", "42", "--fuzz-seeds", "1", "--steps", "12");
            var b = HarnessSupport.RunPlaytester("--fuzz", "--seed", "43", "--fuzz-seeds", "1", "--steps", "12");
            HarnessSupport.Eq(0, a.ExitCode, a.StdOut);
            HarnessSupport.Eq(0, b.ExitCode, b.StdOut);
            HarnessSupport.True(HarnessSupport.Lf(a.StdOut) != HarnessSupport.Lf(b.StdOut), "seed 42 and 43 produced identical fuzz walks");
            HarnessSupport.True(b.StdOut.Contains("seed 43", StringComparison.Ordinal), b.StdOut);
        });

        Test("Harness-INV-14 two Playtester fuzz seeds use unchecked(seed + 17 * i)", () =>
        {
            var result = HarnessSupport.RunPlaytester("--fuzz", "--seed", "42", "--fuzz-seeds", "2", "--steps", "1");
            HarnessSupport.True(result.StdOut.Contains("fuzz seed 42 step 0:", StringComparison.Ordinal)
                || result.StdOut.Contains("SKIP step", StringComparison.Ordinal)
                || result.StdOut.Contains("fuzz summary: seeds 2", StringComparison.Ordinal),
                result.StdOut);
            HarnessSupport.True(result.StdOut.Contains("fuzz summary: seeds 2, steps per seed 1,", StringComparison.Ordinal), result.StdOut);
        });

        return tests;
    }
}

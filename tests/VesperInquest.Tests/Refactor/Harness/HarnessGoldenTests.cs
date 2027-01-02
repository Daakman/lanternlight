using System.Text;

/// <summary>Golden transcript bytes, --check-golden, and auto-transcript stdout. INV-03/04/05/23.</summary>
static class HarnessGoldenTests
{
    const int GoldenBytes = 396727;
    const string GoldenSha256 = "f454ce42e45190a4b4011049964560a90defce98f2781fc1053180401b03a9ef";

    public static List<(string Name, Action Body)> RunAll()
    {
        var tests = new List<(string, Action)>();
        void Test(string name, Action body) => tests.Add((name, body));

        Test("Harness-INV-03 golden transcript is 396727 LF UTF-8 bytes with the pinned header", () =>
        {
            var bytes = GoldenBytesOnDisk();
            HarnessSupport.Eq(GoldenBytes, bytes.Length, "golden size");
            HarnessSupport.Eq(GoldenSha256, HarnessSupport.Sha256Hex(bytes), "golden sha256");
            HarnessSupport.True(!bytes.Contains((byte)'\r'), "CR in golden");
            HarnessSupport.True(!(bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF), "BOM");
            HarnessSupport.True(bytes[^1] == (byte)'\n', "trailing newline");
            var text = Encoding.UTF8.GetString(bytes);
            HarnessSupport.True(text.StartsWith("# Vesper Inquest blind playtest transcript\n", StringComparison.Ordinal), "header");
            HarnessSupport.True(text.Contains("\nSeed: 42\n", StringComparison.Ordinal), "seed");
            HarnessSupport.True(text.Contains("\nCases: 3\n", StringComparison.Ordinal), "cases");
            HarnessSupport.True(text.Contains("## Final screen\n", StringComparison.Ordinal), "final screen");
        });

        Test("Harness-INV-23 golden file checks stay independent of --check-golden", () =>
        {
            var text = Encoding.UTF8.GetString(GoldenBytesOnDisk());
            string[] banned = ["vesperinquest-playtester-", "/tmp/", "\\Temp\\", "AppData", "saved_at_utc"];
            foreach (var token in banned)
                HarnessSupport.True(!text.Contains(token, StringComparison.OrdinalIgnoreCase), "machine token " + token);
            HarnessSupport.True(!text.Contains('\uFFFD'), "invalid UTF-8 replacement");
        });

        Test("Harness-INV-04 --check-golden prints golden transcript ok and ignores --seed", () =>
        {
            var before = GoldenBytesOnDisk();
            var first = HarnessSupport.RunPlaytester("--check-golden");
            HarnessSupport.Eq(0, first.ExitCode, first.StdErr);
            HarnessSupport.Eq("golden transcript ok", HarnessSupport.Lf(first.StdOut).Trim(), first.StdOut);
            var second = HarnessSupport.RunPlaytester("--check-golden", "--seed", "99");
            HarnessSupport.Eq(0, second.ExitCode, second.StdErr);
            HarnessSupport.Eq("golden transcript ok", HarnessSupport.Lf(second.StdOut).Trim(), second.StdOut);
            var after = GoldenBytesOnDisk();
            HarnessSupport.True(before.SequenceEqual(after), "--check-golden mutated the golden file");
        });

        Test("Harness-INV-04 --check-golden is deterministic across two runs", () =>
        {
            var first = HarnessSupport.RunPlaytester("--check-golden");
            var second = HarnessSupport.RunPlaytester("--check-golden");
            HarnessSupport.Eq(0, first.ExitCode, first.StdErr);
            HarnessSupport.Eq(first.ExitCode, second.ExitCode);
            HarnessSupport.Eq(HarnessSupport.Lf(first.StdOut), HarnessSupport.Lf(second.StdOut));
            HarnessSupport.Eq(HarnessSupport.Lf(first.StdErr), HarnessSupport.Lf(second.StdErr));
        });

        Test("Harness-INV-05 auto-transcript seed 42 cases 3 matches golden bytes and is LF UTF-8", () =>
        {
            var result = HarnessSupport.RunPlaytester("--auto-transcript", "--seed", "42", "--cases", "3");
            HarnessSupport.Eq(0, result.ExitCode, result.StdErr);
            var actual = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false).GetBytes(HarnessSupport.Lf(result.StdOut));
            // Process stdout may decode then we re-encode; compare text equality to golden after LF normalize.
            var golden = Encoding.UTF8.GetString(GoldenBytesOnDisk());
            HarnessSupport.Eq(golden, HarnessSupport.Lf(result.StdOut), "auto-transcript diverged from golden");
            HarnessSupport.True(!result.StdOut.Contains('\r'), "auto-transcript CR");
            HarnessSupport.Eq(GoldenBytes, actual.Length, "auto-transcript byte length");
        });

        Test("Harness-INV-05 auto-transcript is deterministic for seed 42 cases 3", () =>
        {
            var first = HarnessSupport.RunPlaytester("--auto-transcript", "--seed", "42", "--cases", "3");
            var second = HarnessSupport.RunPlaytester("--auto-transcript", "--seed", "42", "--cases", "3");
            HarnessSupport.Eq(0, first.ExitCode, first.StdErr);
            HarnessSupport.Eq(HarnessSupport.Lf(first.StdOut), HarnessSupport.Lf(second.StdOut), "auto-transcript drifted");
        });

        return tests;
    }

    static byte[] GoldenBytesOnDisk()
    {
        var path = Path.Combine(HarnessSupport.TestsDir(), "golden", "emberreach_seed42_cases3.txt");
        HarnessSupport.True(File.Exists(path), "missing golden transcript");
        return File.ReadAllBytes(path);
    }
}

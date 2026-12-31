using System.Text;

/// <summary>
/// Fast invariants for the committed GameShell golden transcript.
/// The full Playtester diff lives in CI and in the Playtester's
/// <c>--check-golden</c> mode.
/// </summary>
static class GoldenTranscriptTests
{
    public static List<(string Name, Action Body)> RunAll()
    {
        var tests = new List<(string, Action)>();
        void Test(string name, Action body) => tests.Add((name, body));

        Test("golden transcript exists and is LF-only UTF-8", GoldenFileIsLfUtf8);
        Test("golden transcript records seed 42 and three cases", GoldenFileRecordsSeedAndCases);
        Test("golden transcript has no timestamps or machine paths", GoldenFileHasNoMachineSpecificText);

        return tests;
    }

    static string GoldenPath() =>
        Path.Combine(TestPaths.FindTestsDir(), "golden", "emberreach_seed42_cases3.txt");

    static byte[] GoldenBytes()
    {
        var path = GoldenPath();
        if (!File.Exists(path))
            throw new InvalidOperationException("missing golden transcript at " + path);
        return File.ReadAllBytes(path);
    }

    static void GoldenFileIsLfUtf8()
    {
        var bytes = GoldenBytes();
        if (bytes.Length == 0)
            throw new InvalidOperationException("golden transcript is empty");
        if (bytes.Contains((byte)'\r'))
            throw new InvalidOperationException("golden transcript contains CR bytes");
        if (bytes[0] == 0xEF && bytes.Length >= 3 && bytes[1] == 0xBB && bytes[2] == 0xBF)
            throw new InvalidOperationException("golden transcript has a UTF-8 BOM");
        var text = Encoding.UTF8.GetString(bytes);
        if (!text.EndsWith('\n'))
            throw new InvalidOperationException("golden transcript must end with a newline");
        if (text.Contains('\uFFFD'))
            throw new InvalidOperationException("golden transcript is not valid UTF-8");
    }

    static void GoldenFileRecordsSeedAndCases()
    {
        var text = Encoding.UTF8.GetString(GoldenBytes());
        if (!text.StartsWith("# Vesper Inquest blind playtest transcript\n", StringComparison.Ordinal))
            throw new InvalidOperationException("golden transcript header mismatch");
        if (!text.Contains("\nSeed: 42\n", StringComparison.Ordinal))
            throw new InvalidOperationException("golden transcript must record Seed: 42");
        if (!text.Contains("\nCases: 3\n", StringComparison.Ordinal))
            throw new InvalidOperationException("golden transcript must record Cases: 3");
        if (!text.Contains("## Final screen\n", StringComparison.Ordinal))
            throw new InvalidOperationException("golden transcript must include the final screen");
    }

    static void GoldenFileHasNoMachineSpecificText()
    {
        var text = Encoding.UTF8.GetString(GoldenBytes());
        string[] banned =
        [
            "vesperinquest-playtester-",
            "/tmp/",
            "\\Temp\\",
            "AppData",
            "saved_at_utc",
        ];
        foreach (var token in banned)
        {
            if (text.Contains(token, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("golden transcript contains machine-specific text: " + token);
        }
        if (text.Contains("T00:", StringComparison.Ordinal) && text.Contains("Z\n", StringComparison.Ordinal)
            && text.Contains("saved_at", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("golden transcript contains a wall-clock save timestamp");
    }
}

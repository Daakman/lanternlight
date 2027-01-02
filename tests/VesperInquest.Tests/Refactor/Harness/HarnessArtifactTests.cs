using System.Text.RegularExpressions;

/// <summary>Frozen fixtures, CI scripts, compile links, wording. INV-09/26/29/31/32.</summary>
static class HarnessArtifactTests
{
    static readonly (string Name, int Bytes, string Sha256)[] Fixtures =
    [
        ("bestiary_parity_fixtures.json", 9712, "6eda99f50e98428b4f63262acab67d86ba64cc98bcbea6e1aa613b4fc5409d6a"),
        ("campaign_parity_fixtures.json", 41255, "4cb9a5df04aa796974d4210fa7dc7abce893f6020e23d381f1e649ef1276f288"),
        ("case_engine_parity_fixtures.json", 13169, "a6ef86f884f44835fe383be5577dbdddb2e399f1e0682b592a09663cf50ea17a"),
        ("chargen_parity_fixtures.json", 31087, "dabd0d815314f36339f1093625fcf850c7503d678e95cc789612d728f4e93889"),
        ("corruption_fracture_parity_fixtures.json", 8690, "4ada3f92f447b51035f4f9dc3b886117c7f6a6c5c94944f1beed9cf2c472e89e"),
        ("downtime_parity_fixtures.json", 8800, "53b415b8e020314090471b97f59889a7b8b9355e080cf0a25b1ce185e46a3152"),
        ("investigation_parity_fixtures.json", 10653, "aebb8c46566260357a0492713d2350f976e31046b7679a1d332daf935115d4e8"),
        ("parity_fixtures.json", 6515, "7ee734d960b6a8b319e35cd43fd08c63c857ee1e997a73baa34080253ddcf747"),
        ("party_save_parity_fixtures.json", 31994, "a06a8c6162d32be295ad1b11fad192353254363e2a110d981ddc3b846cf2f320"),
        ("powers_parity_fixtures.json", 7608, "d5f86c4fecf7351b64491bb4855d1628cc71362d0333888800f5f4edd8142384"),
        ("progression_parity_fixtures.json", 11052, "6fffa2a86878b960ec48f220190648a2d7665f292874cc513df9e614bc2e9f59"),
        ("sparks_gear_parity_fixtures.json", 7466, "f78d21d9d7b743f3ae5ee1d6d70fb63793594ce7b2167a3fb1ee703532008164"),
        ("tactical_grid_parity_fixtures.json", 36446, "a27a13e84f5cfde209a33f4e24b0a3a49ea8dc0d3e02ce5e5a66a9c98336e0dc"),
        ("tactical_loop_parity_fixtures.json", 47437, "f15d3b34faa86987884d6194531562cca7a9228e0b63d7e22959961b3371907a"),
    ];

    public static List<(string Name, Action Body)> RunAll()
    {
        var tests = new List<(string, Action)>();
        void Test(string name, Action body) => tests.Add((name, body));

        Test("Harness-INV-09 parity fixtures and prior v1 save stay byte-identical", () =>
        {
            var testsDir = HarnessSupport.TestsDir();
            foreach (var fixture in Fixtures)
            {
                var path = Path.Combine(testsDir, fixture.Name);
                HarnessSupport.True(File.Exists(path), "missing " + fixture.Name);
                // Windows checkouts may rewrite JSON LF to CRLF. Pin the committed LF bytes.
                var bytes = LfBytes(File.ReadAllBytes(path));
                HarnessSupport.Eq(fixture.Bytes, bytes.Length, fixture.Name + " size");
                HarnessSupport.Eq(fixture.Sha256, HarnessSupport.Sha256Hex(bytes), fixture.Name + " sha256");
            }
            var prior = File.ReadAllBytes(Path.Combine(testsDir, "prior_v1_gameshell_save.json"));
            HarnessSupport.Eq(8085, prior.Length, "prior v1 size");
            HarnessSupport.Eq("04ad5688b450767ee86711151592bd589c52a51a0cede6ce638b52a277af1668", HarnessSupport.Sha256Hex(prior));
            HarnessSupport.True(prior[^1] != (byte)'\n' && prior[^1] != (byte)'\r', "prior v1 fixture must have no trailing newline");
        });

        Test("Harness-INV-26 Tests link FuzzSupport PlayerScreen and ActionGuard", () =>
        {
            var csproj = File.ReadAllText(Path.Combine(HarnessSupport.TestsDir(), "VesperInquest.Tests", "VesperInquest.Tests.csproj"));
            HarnessSupport.True(csproj.Contains("FuzzSupport.cs", StringComparison.Ordinal), csproj);
            HarnessSupport.True(csproj.Contains("PlayerScreen.cs", StringComparison.Ordinal), csproj);
            HarnessSupport.True(csproj.Contains("ActionGuard.cs", StringComparison.Ordinal), csproj);
            var playtester = File.ReadAllText(Path.Combine(HarnessSupport.RepoRoot(), "src", "VesperInquest.Playtester", "VesperInquest.Playtester.csproj"));
            HarnessSupport.True(playtester.Contains("VesperInquest.Core", StringComparison.Ordinal), playtester);
        });

        Test("Harness-INV-29 Run All Checks keeps C# tests, Godot playthrough, real-input, and --check-golden", () =>
        {
            var bat = File.ReadAllText(Path.Combine(HarnessSupport.RepoRoot(), "Run All Checks.bat"));
            HarnessSupport.True(bat.Contains("dotnet run --project tests/VesperInquest.Tests", StringComparison.Ordinal)
                || bat.Contains("dotnet run --project tests\\VesperInquest.Tests", StringComparison.Ordinal), bat);
            HarnessSupport.True(bat.Contains("Run Playthrough Test.bat", StringComparison.Ordinal), bat);
            HarnessSupport.True(bat.Contains("Run Real Input Playtest.bat", StringComparison.Ordinal), bat);
            HarnessSupport.True(bat.Contains("--check-golden", StringComparison.Ordinal), bat);
            var ci = File.ReadAllText(Path.Combine(HarnessSupport.RepoRoot(), ".github", "workflows", "ci.yml"));
            HarnessSupport.True(ci.Contains("dotnet run --project tests/VesperInquest.Tests", StringComparison.Ordinal), ci);
            HarnessSupport.True(ci.Contains("--auto-transcript --seed 42 --cases 3", StringComparison.Ordinal), ci);
            HarnessSupport.True(ci.Contains("--fuzz --seed 42 --fuzz-seeds 8 --steps 200", StringComparison.Ordinal), ci);
        });

        Test("Harness-INV-31 forbidden-term scan still excludes tests and player-facing text uses retinue", () =>
        {
            var forbidden = File.ReadAllText(Path.Combine(HarnessSupport.TestsDir(), "VesperInquest.Tests", "ForbiddenTermsTests.cs"));
            HarnessSupport.True(forbidden.Contains("tests/ is deliberately NOT scanned", StringComparison.Ordinal), "scan exclusion comment missing");
            HarnessSupport.True(forbidden.Contains("StartsWith(\"tests/\"", StringComparison.Ordinal), "tests exclusion missing");
            var title = File.ReadAllText(Path.Combine(HarnessSupport.DataDir(), "shell_content.json"));
            HarnessSupport.True(title.Contains("retinue", StringComparison.Ordinal), "shell_content must say retinue");
            var design = File.ReadAllText(Path.Combine(HarnessSupport.RepoRoot(), "design", "01-design-doc.md"));
            HarnessSupport.True(design.Contains("retinue", StringComparison.Ordinal), "design docs must say retinue");
        });

        Test("Harness-INV-32 Harness Stage 4 files introduce no licensed names, secrets, or telemetry", () =>
        {
            var dir = Path.Combine(HarnessSupport.TestsDir(), "VesperInquest.Tests", "Refactor", "Harness");
            var partySense = new Regex(@"\b" + "ce" + "ll" + @"\b", RegexOptions.IgnoreCase);
            foreach (var file in Directory.GetFiles(dir, "*.cs", SearchOption.AllDirectories))
            {
                var text = File.ReadAllText(file);
                HarnessSupport.True(!partySense.IsMatch(text.Replace("cellar", "", StringComparison.OrdinalIgnoreCase)),
                    file + " uses party-sense wording");
                HarnessSupport.True(!text.Contains("Co-authored" + "-by", StringComparison.OrdinalIgnoreCase), file);
                HarnessSupport.True(!text.Contains("BEGIN " + "PRIVATE KEY", StringComparison.Ordinal), file);
            }
            foreach (var file in HarnessSupport.SourceFiles("tests/VesperInquest.Tests/Refactor/Harness", "*.cs"))
            {
                var lines = File.ReadAllLines(file).Length;
                HarnessSupport.True(lines <= 400, file + " has " + lines + " lines");
            }
        });

        Test("Harness TestPaths finds the repo from the test assembly directory", () =>
        {
            var root = HarnessSupport.RepoRoot();
            HarnessSupport.True(File.Exists(Path.Combine(root, "data", "characteristics.json")), root);
            HarnessSupport.Eq(Path.Combine(root, "data"), HarnessSupport.DataDir());
            HarnessSupport.Eq(Path.Combine(root, "tests"), HarnessSupport.TestsDir());
        });

        return tests;
    }

    static byte[] LfBytes(byte[] bytes)
    {
        if (!bytes.Contains((byte)'\r')) return bytes;
        var lf = new List<byte>(bytes.Length);
        for (var i = 0; i < bytes.Length; i++)
        {
            if (bytes[i] == (byte)'\r' && i + 1 < bytes.Length && bytes[i + 1] == (byte)'\n')
                continue;
            lf.Add(bytes[i]);
        }
        return lf.ToArray();
    }
}

/// <summary>Stage 4 Harness suite aggregator. Registered from Program.cs with one line.</summary>
static class HarnessRefactorTests
{
    public static List<(string Name, Action Body)> RunAll()
    {
        var tests = new List<(string Name, Action Body)>();
        tests.AddRange(HarnessCliTests.RunAll());
        tests.AddRange(HarnessGoldenTests.RunAll());
        tests.AddRange(HarnessScreenTests.RunAll());
        tests.AddRange(HarnessFuzzSupportTests.RunAll());
        tests.AddRange(HarnessFuzzCliTests.RunAll());
        tests.AddRange(HarnessArchitectureTests.RunAll());
        tests.AddRange(HarnessPreservedBugTests.RunAll());
        tests.AddRange(HarnessArtifactTests.RunAll());
        tests.AddRange(HarnessGodotContractTests.RunAll());
        return tests;
    }
}

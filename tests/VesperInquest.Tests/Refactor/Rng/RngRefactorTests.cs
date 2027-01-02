/// <summary>Stage 4 Rng characterization suite. Registers every Rng-INV test.</summary>
static class RngRefactorTests
{
    public static List<(string Name, Action Body)> RunAll()
    {
        var tests = new List<(string, Action)>();
        tests.AddRange(RngLcgContractTests.RunAll());
        tests.AddRange(RngTurnOrderStreamTests.RunAll());
        tests.AddRange(RngDowntimeInjectedTests.RunAll());
        tests.AddRange(RngShellStreamTests.RunAll());
        tests.AddRange(RngSeedMixFacadeTests.RunAll());
        tests.AddRange(RngIsolationBugTests.RunAll());
        return tests;
    }
}

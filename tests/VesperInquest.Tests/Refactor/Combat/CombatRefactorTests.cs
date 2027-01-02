/// <summary>Stage 4 Combat characterization suite. Each test names the Combat-INV ids it proves.</summary>
static class CombatRefactorTests
{
    public static List<(string Name, Action Body)> RunAll()
    {
        var tests = new List<(string, Action)>();
        tests.AddRange(CombatStartInitiativeTests.RunAll());
        tests.AddRange(CombatRngWritebackTests.RunAll());
        tests.AddRange(CombatTurnMachineTests.RunAll());
        tests.AddRange(CombatPowerReactionAiTests.RunAll());
        tests.AddRange(CombatBattleSessionTests.RunAll());
        tests.AddRange(CombatSerializeCatalogTests.RunAll());
        tests.AddRange(CombatFuzzerTests.RunAll());
        return tests;
    }
}

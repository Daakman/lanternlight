namespace VesperInquest.Tests.Refactor.Entities;

/// <summary>Collects every Entities Stage 4 characterization test.</summary>
static class EntitiesRefactorSuite
{
    public static List<(string Name, Action Body)> RunAll()
    {
        var tests = new List<(string, Action)>();
        tests.AddRange(EntitiesSnapshotTests.RunAll());
        tests.AddRange(EntitiesRosterTests.RunAll());
        tests.AddRange(EntitiesEquipmentTests.RunAll());
        tests.AddRange(EntitiesCharGenTests.RunAll());
        tests.AddRange(EntitiesProgressionTests.RunAll());
        tests.AddRange(EntitiesBestiaryTests.RunAll());
        tests.AddRange(EntitiesShellTests.RunAll());
        return tests;
    }
}

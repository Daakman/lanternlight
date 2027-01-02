static class PersistenceRefactorTests
{
    public static List<(string Name, Action Body)> RunAll()
    {
        var tests = new List<(string, Action)>();
        tests.AddRange(PersistenceEnvelopeTests.RunAll());
        tests.AddRange(PersistenceSlotTests.RunAll());
        tests.AddRange(PersistenceMigrationTests.RunAll());
        tests.AddRange(PersistenceRenameTests.RunAll());
        tests.AddRange(PersistenceValidateTests.RunAll());
        tests.AddRange(PersistenceRoundTripTests.RunAll());
        tests.AddRange(PersistenceRestoreTests.RunAll());
        tests.AddRange(PersistenceScreenRemapTests.RunAll());
        tests.AddRange(PersistenceClipMenuTests.RunAll());
        tests.AddRange(PersistenceLegacyDirTests.RunAll());
        return tests;
    }
}

/// <summary>
/// Stage 4 Catalog characterization suite. Public facades only.
/// CatalogLoader / CatalogSet / CatalogPaths / CatalogStaticCache are deferred.
/// </summary>
static class CatalogRefactorTests
{
    public static List<(string Name, Action Body)> RunAll()
    {
        var tests = new List<(string, Action)>();
        tests.AddRange(CatalogRefactorArchitectureTests.Collect());
        tests.AddRange(CatalogRefactorGameDataLoadTests.Collect());
        tests.AddRange(CatalogRefactorGameDataValidateTests.Collect());
        tests.AddRange(CatalogRefactorLookupTests.Collect());
        tests.AddRange(CatalogRefactorShellTests.Collect());
        tests.AddRange(CatalogRefactorTurnOrderTests.Collect());
        tests.AddRange(CatalogRefactorFacadeTests.Collect());
        tests.AddRange(CatalogRefactorValidatorTests.Collect());
        tests.AddRange(CatalogRefactorContractTests.Collect());
        tests.AddRange(CatalogRefactorBugTests.Collect());
        tests.AddRange(CatalogRefactorCoverageTests.Collect());
        return tests;
    }
}

/// <summary>Locks the Catalog-INV coverage map so a dropped invariant fails the suite.</summary>
static class CatalogRefactorCoverageTests
{
    public static readonly string[] Covered =
    [
        "Catalog-INV-01", "Catalog-INV-02", "Catalog-INV-03", "Catalog-INV-04", "Catalog-INV-05",
        "Catalog-INV-06", "Catalog-INV-07", "Catalog-INV-08", "Catalog-INV-09", "Catalog-INV-10",
        "Catalog-INV-11", "Catalog-INV-12", "Catalog-INV-13", "Catalog-INV-14", "Catalog-INV-15",
        "Catalog-INV-16", "Catalog-INV-17", "Catalog-INV-18", "Catalog-INV-19", "Catalog-INV-20",
        "Catalog-INV-21", "Catalog-INV-22", "Catalog-INV-23", "Catalog-INV-24", "Catalog-INV-25",
        "Catalog-INV-26", "Catalog-INV-27", "Catalog-INV-28", "Catalog-INV-29", "Catalog-INV-30",
        "Catalog-INV-31", "Catalog-INV-32", "Catalog-INV-33", "Catalog-INV-34", "Catalog-INV-35",
        "Catalog-INV-36", "Catalog-INV-37", "Catalog-INV-38", "Catalog-INV-39", "Catalog-INV-40",
        "Catalog-INV-41", "Catalog-INV-42", "Catalog-INV-43", "Catalog-INV-44", "Catalog-INV-45",
        "Catalog-INV-46", "Catalog-INV-47", "Catalog-INV-48", "Catalog-INV-49", "Catalog-INV-50",
        "Catalog-INV-51", "Catalog-INV-52", "Catalog-INV-54", "Catalog-INV-55",
    ];

    public static readonly string[] Deferred = ["Catalog-INV-53"];

    public static List<(string Name, Action Body)> Collect()
    {
        var tests = new List<(string, Action)>();
        tests.Add(("Catalog coverage map lists 54 runnable invariants and defers INV-53", () =>
        {
            CatalogRefactorAssert.Eq(54, Covered.Length);
            CatalogRefactorAssert.Eq(1, Deferred.Length);
            CatalogRefactorAssert.Eq("Catalog-INV-53", Deferred[0]);
            var names = CatalogRefactorArchitectureTests.Collect()
                .Concat(CatalogRefactorGameDataLoadTests.Collect())
                .Concat(CatalogRefactorGameDataValidateTests.Collect())
                .Concat(CatalogRefactorLookupTests.Collect())
                .Concat(CatalogRefactorShellTests.Collect())
                .Concat(CatalogRefactorTurnOrderTests.Collect())
                .Concat(CatalogRefactorFacadeTests.Collect())
                .Concat(CatalogRefactorValidatorTests.Collect())
                .Concat(CatalogRefactorContractTests.Collect())
                .Concat(CatalogRefactorBugTests.Collect())
                .Select(t => t.Name)
                .ToArray();
            foreach (var id in Covered)
                CatalogRefactorAssert.True(names.Any(name => name.Contains(id, StringComparison.Ordinal)), "uncovered " + id);
            CatalogRefactorAssert.True(names.Any(name => name.Contains("preserved bug B01", StringComparison.Ordinal)));
            CatalogRefactorAssert.True(names.Any(name => name.Contains("preserved bug B40", StringComparison.Ordinal)));
            CatalogRefactorAssert.Eq(Covered.Length, Covered.Distinct(StringComparer.Ordinal).Count());
        }));
        return tests;
    }
}

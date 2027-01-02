/// <summary>Stage 4 Grid characterization suite. Filter with
/// <c>--filter "Grid Stage4"</c>. Each test name cites the Grid-INV ids it pins.</summary>
static class GridStage4Tests
{
    public static List<(string Name, Action Body)> RunAll()
    {
        var tests = new List<(string Name, Action Body)>();
        tests.AddRange(GridContractTests.RunAll());
        tests.AddRange(GridIsoMathTests.RunAll());
        tests.AddRange(GridTacticalBoardTests.RunAll());
        tests.AddRange(GridTacticalPathTests.RunAll());
        tests.AddRange(GridTacticalLosCoverTests.RunAll());
        tests.AddRange(GridTacticalMeleeTests.RunAll());
        tests.AddRange(GridCatalogTests.RunAll());
        tests.AddRange(GridExploreMoveTests.RunAll());
        tests.AddRange(GridExplorePickTests.RunAll());
        tests.AddRange(GridRoomViewTests.RunAll());
        tests.AddRange(GridPickDecisionTests.RunAll());
        return tests;
    }
}

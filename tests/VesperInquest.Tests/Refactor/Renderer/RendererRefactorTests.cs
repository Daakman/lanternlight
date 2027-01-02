/// <summary>Stage 4 Renderer characterization suite. Headless tests live
/// here; the Godot-headless scene suite is
/// <c>godot/Tests/Refactor/Renderer/RendererRefactorSuite.tscn</c>.</summary>
static class RendererRefactorTests
{
    public static List<(string Name, Action Body)> RunAll()
    {
        var tests = new List<(string, Action)>();
        tests.AddRange(RendererArchitectureTests.RunAll());
        tests.AddRange(RendererGeometryContractTests.RunAll());
        tests.AddRange(RendererSourceBugTests.RunAll());
        tests.AddRange(RendererCaseContractTests.RunAll());
        return tests;
    }
}

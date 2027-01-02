/// <summary>
/// Stage 4 Input characterization suite. Each test name cites the
/// Input-INV ids it proves. Godot-only invariants run from
/// godot/Tests/Refactor/Input/InputRefactorSuite.tscn.
/// </summary>
static class RefactorInputTests
{
    public static List<(string Name, Action Body)> RunAll()
    {
        var tests = new List<(string, Action)>();
        tests.AddRange(InputArchitectureTests.RunAll());
        tests.AddRange(InputPickContractTests.RunAll());
        tests.AddRange(InputClampRngTests.RunAll());
        return tests;
    }
}

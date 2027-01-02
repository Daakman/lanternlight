static class HudStage4Suite
{
    public static List<(string Name, Action Body)> RunAll()
    {
        var tests = new List<(string Name, Action Body)>();
        tests.AddRange(HudArchitectureTests.RunAll());
        tests.AddRange(HudLabelGeometryTests.RunAll());
        tests.AddRange(HudExitPlateTests.RunAll());
        tests.AddRange(HudWrapAmmoTests.RunAll());
        tests.AddRange(HudBoardViewTests.RunAll());
        tests.AddRange(HudClipModelTests.RunAll());
        return tests;
    }
}

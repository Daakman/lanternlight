using VesperInquest.Core;

static class HudStage4Assert
{
    public static void Eq<T>(T expected, T actual, string what)
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
            throw new InvalidOperationException($"{what} expected {expected}, got {actual}");
    }

    public static void True(bool condition, string what)
    {
        if (!condition) throw new InvalidOperationException(what);
    }

    public static void Near(float expected, float actual, string what)
    {
        if (Math.Abs(expected - actual) > 0.001f)
            throw new InvalidOperationException($"{what} expected {expected}, got {actual}");
    }

    public static void Rect(IsoScreenRect expected, IsoScreenRect actual, string what)
    {
        Near(expected.X, actual.X, what + " x");
        Near(expected.Y, actual.Y, what + " y");
        Near(expected.Width, actual.Width, what + " width");
        Near(expected.Height, actual.Height, what + " height");
    }

    public static void ThrowsNre(Action body, string what)
    {
        try { body(); }
        catch (NullReferenceException) { return; }
        throw new InvalidOperationException(what + " expected NullReferenceException");
    }

    public static BattleView EmptyBattle(int width = 4, int height = 3)
    {
        var tiles = new List<ShellTile>();
        for (var y = 0; y < height; y++)
        for (var x = 0; x < width; x++)
            tiles.Add(new ShellTile { X = x, Y = y, Terrain = "open", CoverKind = "Open" });
        return new BattleView
        {
            MapId = "probe_map",
            MapName = "Probe Map",
            Width = width,
            Height = height,
            Status = "active",
            CurrentUnitId = "u1",
            PlayerTurn = true,
            Tiles = tiles,
            LeaveLabel = "Return to Case",
        };
    }
}

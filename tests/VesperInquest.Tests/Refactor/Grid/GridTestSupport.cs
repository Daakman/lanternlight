using System.Text.Json;
using VesperInquest.Core;

/// <summary>Shared fixtures and exact assertions for the Stage 4 Grid suite.
/// Tests call surviving public Grid APIs only.</summary>
static class GridTestSupport
{
    public static JsonElement Maps() =>
        TacticalGrid.LoadTacticalMaps(Path.Combine(TestPaths.FindDataDir(), "tactical_maps.json"));

    public static JsonElement Rooms() => IsoRoomCatalog.Load(TestPaths.FindDataDir());

    public static TacticalBoard OpenBoard(int width, int height, string fill = "open")
    {
        var tiles = new List<List<string>>(height);
        for (var y = 0; y < height; y++)
        {
            var row = new List<string>(width);
            for (var x = 0; x < width; x++)
                row.Add(fill);
            tiles.Add(row);
        }
        return new TacticalBoard { MapId = "grid_fixture", Width = width, Height = height, Tiles = tiles };
    }

    public static GridUnit Unit(string id, string faction, int x, int y, int mp = 4, string facing = "n") =>
        new() { Id = id, Faction = faction, X = x, Y = y, MovementPoints = mp, Facing = facing };

    public static IsoRoomView OpenRoom(int width = 6, int height = 6)
    {
        var view = new IsoRoomView { RoomId = "grid_room", Name = "Grid Room", Width = width, Height = height };
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                var wall = x == 0 || y == 0 || x == width - 1 || y == height - 1;
                view.Tiles.Add(new IsoRoomTile
                {
                    X = x,
                    Y = y,
                    Terrain = wall ? "impassable" : "open",
                    Impassable = wall,
                });
            }
        }
        return view;
    }

    public static IsoRoomActor Actor(string id, string name, string kind, int x, int y) =>
        new() { Id = id, Name = name, Kind = kind, X = x, Y = y, Label = name };

    public static uint Fnv1a32(string text)
    {
        uint hash = 2166136261;
        foreach (var ch in text)
        {
            hash ^= ch;
            hash *= 16777619;
        }
        return hash;
    }

    public static void Eq<T>(T expected, T actual, string what = "")
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
            throw new InvalidOperationException($"{what} expected {expected}, got {actual}");
    }

    public static void True(bool condition, string what = "")
    {
        if (!condition)
            throw new InvalidOperationException(what.Length > 0 ? what : "expected true");
    }

    public static void Near(float expected, float actual, string what)
    {
        if (Math.Abs(expected - actual) > 0.0002f)
            throw new InvalidOperationException($"{what} expected {expected}, got {actual}");
    }

    public static void Seq(IEnumerable<(int X, int Y)> expected, IEnumerable<(int X, int Y)> actual, string what)
    {
        var left = expected.ToList();
        var right = actual.ToList();
        if (left.Count != right.Count || !left.SequenceEqual(right))
            throw new InvalidOperationException($"{what} expected [{Fmt(left)}], got [{Fmt(right)}]");
    }

    public static void ThrowsCode(Action body, string code, string message)
    {
        try { body(); }
        catch (TacticalGridException ex) when (ex.Code == code && ex.Message == message) { return; }
        catch (TacticalGridException ex)
        {
            throw new InvalidOperationException($"expected {code} '{message}', got {ex.Code} '{ex.Message}'");
        }
        throw new InvalidOperationException($"expected TacticalGridException {code}");
    }

    public static void ThrowsInvalid(Action body, string message)
    {
        try { body(); }
        catch (InvalidDataException ex) when (ex.Message == message) { return; }
        catch (InvalidDataException ex)
        {
            throw new InvalidOperationException($"expected '{message}', got '{ex.Message}'");
        }
        throw new InvalidOperationException("expected InvalidDataException");
    }

    static string Fmt(List<(int X, int Y)> tiles) =>
        string.Join(" ", tiles.Select(t => $"{t.X},{t.Y}"));
}

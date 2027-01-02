using System.Text.Json;
using VesperInquest.Core;

/// <summary>Shared assertions and catalog loaders for the Stage 4 Rng suite.</summary>
static class RngRefactorAssert
{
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

    public static void Sequence(IReadOnlyList<int> expected, IReadOnlyList<int> actual, string what)
    {
        Eq(expected.Count, actual.Count, what + " length");
        for (var i = 0; i < expected.Count; i++)
            Eq(expected[i], actual[i], $"{what}[{i}]");
    }

    public static void Throws<TException>(Action body, string what = "") where TException : Exception
    {
        try { body(); }
        catch (TException) { return; }
        throw new InvalidOperationException($"{what} expected {typeof(TException).Name}");
    }

    public static TException ThrowsExact<TException>(Action body) where TException : Exception
    {
        try { body(); }
        catch (TException ex) { return ex; }
        throw new InvalidOperationException($"expected {typeof(TException).Name}");
    }

    public static TurnOrderCatalog TurnOrder() => TacticalLoop.LoadTurnOrder();

    public static DowntimeCatalog DowntimeCatalogLive() => Downtime.LoadDowntime();

    public static CharGenCatalog Chargen() => CharGen.LoadChargenData();

    public static BestiaryCatalog BestiaryLive() => Bestiary.LoadBestiary();

    public static JsonElement ParseFile(string relativeDataFile)
    {
        var path = Path.Combine(TestPaths.FindDataDir(), relativeDataFile);
        return JsonDocument.Parse(File.ReadAllText(path)).RootElement.Clone();
    }
}

sealed class RecordingRng : IRng
{
    readonly IRng _inner;
    public int Calls { get; private set; }
    public List<(int Min, int Max, int Value)> Draws { get; } = [];

    public RecordingRng(IRng inner) => _inner = inner;

    public int RandInt(int minInclusive, int maxInclusive)
    {
        var value = _inner.RandInt(minInclusive, maxInclusive);
        Calls++;
        Draws.Add((minInclusive, maxInclusive, value));
        return value;
    }
}

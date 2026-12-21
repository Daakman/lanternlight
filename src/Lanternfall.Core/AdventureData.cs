using System.Text.Json;

namespace Lanternfall.Core;

/// <summary>One adventure file (data/adventures/*.json), kept as a cloned
/// JsonDocument root so scenes/choices stay data-driven. Mirrors
/// prototype.adventure.load_adventure.</summary>
public sealed class AdventureData
{
    private AdventureData(JsonElement root) => Root = root;

    public JsonElement Root { get; }
    public string Id => Root.GetProperty("id").GetString()!;
    public string Title => Root.GetProperty("title").GetString()!;
    public double TimeBudgetHours => Root.TryGetProperty("time_budget_hours", out var v) ? v.GetDouble() : 8.0;
    public int StartHour => Root.TryGetProperty("start_hour", out var v) ? v.GetInt32() : 16;
    public JsonElement Scenes => Root.GetProperty("scenes");
    public JsonElement Clues => Root.GetProperty("clues");
    public JsonElement Confrontation => Root.GetProperty("confrontation");
    public JsonElement Party => Root.TryGetProperty("party", out var p) ? p : default;

    public static AdventureData LoadFromDirectory(string dataDir, string adventureId = "first_case")
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(dataDir, "adventures", adventureId + ".json")));
        return new AdventureData(doc.RootElement.Clone());
    }
}

/// <summary>JsonElement accessors for the shapes used in adventure data.</summary>
public static class AdventureJson
{
    public static string? GetString(this JsonElement el, string property)
        => el.TryGetProperty(property, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    public static string StringOr(this JsonElement el, string property, string fallback = "")
        => GetString(el, property) ?? fallback;

    public static bool Has(this JsonElement el, string property) => el.TryGetProperty(property, out _);

    public static bool BoolOr(this JsonElement el, string property, bool fallback = false)
        => el.TryGetProperty(property, out var v) && v.ValueKind is JsonValueKind.True or JsonValueKind.False ? v.GetBoolean() : fallback;

    public static int IntOr(this JsonElement el, string property, int fallback = 0)
        => el.TryGetProperty(property, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetInt32() : fallback;

    public static double DoubleOr(this JsonElement el, string property, double fallback = 0)
        => el.TryGetProperty(property, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : fallback;

    public static List<string> StringList(this JsonElement el, string property)
    {
        var result = new List<string>();
        if (el.TryGetProperty(property, out var arr) && arr.ValueKind == JsonValueKind.Array)
            foreach (var item in arr.EnumerateArray())
                if (item.ValueKind == JsonValueKind.String) result.Add(item.GetString()!);
        return result;
    }

    public static List<string>? StringListOrNull(this JsonElement el, string property)
        => el.TryGetProperty(property, out var arr) && arr.ValueKind == JsonValueKind.Array
            ? StringList(el, property) : null;

    public static JsonElement ArrayOrEmpty(this JsonElement el, string property)
        => el.TryGetProperty(property, out var arr) && arr.ValueKind == JsonValueKind.Array ? arr : default;
}

using System.Text.Json;

namespace Lanternfall.Core;

/// <summary>Loads and queries data/*.json. Code must read stats from here,
/// never hard-code them (mirrors prototype/data_loader.py).
/// Elements are cloned so they outlive the JsonDocument they were parsed from.</summary>
public sealed class GameData
{
    private readonly Dictionary<string, JsonElement> _files;

    private GameData(Dictionary<string, JsonElement> files) => _files = files;

    public JsonElement this[string key] => _files[key];

    public static GameData LoadFromDirectory(string dataDir)
    {
        var files = new Dictionary<string, JsonElement>(StringComparer.OrdinalIgnoreCase);
        foreach (var key in new[] { "characteristics", "skills", "homeworlds", "careers", "weapons", "enemies", "combat" })
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(dataDir, key + ".json")));
            files[key] = doc.RootElement.Clone();
        }
        return new GameData(files);
    }

    /// <summary>Finds an entry by "id" in a JSON array of entries.</summary>
    public static JsonElement ById(JsonElement collection, string entryId, string kind = "entry")
    {
        foreach (var item in collection.EnumerateArray())
            if (item.GetProperty("id").GetString() == entryId)
                return item;
        throw new KeyNotFoundException($"unknown {kind}: '{entryId}'");
    }

    public int DifficultyPenalty(string difficulty)
    {
        if (_files["characteristics"].GetProperty("difficulty").TryGetProperty(difficulty.ToLowerInvariant(), out var entry))
            return entry.GetProperty("penalty").GetInt32();
        throw new ArgumentException($"unknown difficulty: '{difficulty}'", nameof(difficulty));
    }
}

/// <summary>Small JsonElement helpers for the shape of data/*.json.</summary>
public static class JsonHelpers
{
    public static Dictionary<string, int> IntMap(JsonElement entry, string property)
    {
        var result = new Dictionary<string, int>();
        if (entry.TryGetProperty(property, out var map) && map.ValueKind == JsonValueKind.Object)
            foreach (var prop in map.EnumerateObject())
                result[prop.Name] = prop.Value.GetInt32();
        return result;
    }

    public static List<string> StringList(JsonElement entry, string property)
    {
        var result = new List<string>();
        if (entry.TryGetProperty(property, out var arr) && arr.ValueKind == JsonValueKind.Array)
            foreach (var item in arr.EnumerateArray())
                result.Add(item.GetString()!);
        return result;
    }

    public static int IntOr(JsonElement entry, string property, int fallback)
        => entry.TryGetProperty(property, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetInt32() : fallback;

    public static bool BoolOr(JsonElement entry, string property, bool fallback)
        => entry.TryGetProperty(property, out var v) ? v.GetBoolean() : fallback;
}

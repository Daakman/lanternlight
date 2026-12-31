using System.Text.Json;

namespace VesperInquest.Core;

/// <summary>Hollow-Taint stage snapshot. Ported from prototype/corruption.py.</summary>
public sealed record CorruptionStage(
    string Id,
    string Label,
    int Min,
    int Max,
    int? Threshold,
    string? BlightSeverity,
    bool WillpowerTest,
    bool LostToHollow,
    int Corruption);

public sealed record CorruptionThresholdTest(
    int Threshold,
    string StageId,
    string BlightSeverity,
    int Target,
    int Roll,
    bool Success,
    string? BlightId,
    int? BlightRoll,
    bool DuplicateResolved);

public sealed record CorruptionResult(
    int Old,
    int New,
    int Gained,
    IReadOnlyList<int> ThresholdsCrossed,
    IReadOnlyList<CorruptionThresholdTest> Tests,
    IReadOnlyList<string> BlightsGained,
    IReadOnlyList<string> Blights,
    bool LostToHollow,
    CorruptionStage Stage);

/// <summary>Hollow-Taint (corruption) stages, Blights, and purification.
/// Ported from prototype/corruption.py.</summary>
public static class Corruption
{
    private static readonly Dictionary<int, string> SeverityByThreshold = new()
    {
        [30] = "minor", [60] = "major", [90] = "severe",
    };

    public static string Norm(string value) =>
        new string(value.ToLowerInvariant().Where(char.IsLetterOrDigit).ToArray());

    public static void EnsureAfflictionState(MemberSnapshot character)
    {
        character.Corruption = Math.Clamp(character.Corruption, 0, 100);
        character.Fracture = Math.Clamp(character.Fracture, 0, 100);
        character.LostToHollow = character.LostToHollow || character.Corruption >= 100;
        character.MindShattered = character.MindShattered || character.Fracture >= 100;
        for (var i = 0; i < character.Disorders.Count; i++)
        {
            var entry = character.Disorders[i];
            var severity = Convert.ToString(entry.GetValueOrDefault("severity")) ?? "";
            if (string.IsNullOrEmpty(severity))
                entry["severity"] = "minor";
        }
    }

    public static JsonElement LookupBand(JsonElement entries, int roll)
    {
        JsonElement last = default;
        foreach (var entry in entries.EnumerateArray())
        {
            last = entry;
            if (entry.GetProperty("min").GetInt32() <= roll && roll <= entry.GetProperty("max").GetInt32())
                return entry;
        }
        return last;
    }

    public static bool OwnedTalent(MemberSnapshot character, string talentId, string talentName)
    {
        if (character.TalentCounts.GetValueOrDefault(talentId) > 0)
            return true;
        var names = new HashSet<string>(character.Talents.Select(Norm));
        return names.Contains(Norm(talentId)) || names.Contains(Norm(talentName));
    }

    public static int TalentEffectBonus(MemberSnapshot character, GameData data, string effectKey)
    {
        var total = 0;
        foreach (var talent in data["talents"].GetProperty("talents").EnumerateArray())
        {
            if (!OwnedTalent(character, talent.GetProperty("id").GetString()!, talent.GetProperty("name").GetString()!))
                continue;
            total += JsonHelpers.IntOr(talent.GetProperty("effects"), effectKey, 0);
        }
        return total;
    }

    public static CorruptionStage GetCorruptionStage(int corruption, GameData data)
    {
        if (corruption is < 0 or > 100)
            throw new ArgumentOutOfRangeException(nameof(corruption), "corruption must be 0..100");
        foreach (var stage in data["corruption"].GetProperty("stages").EnumerateArray())
        {
            var min = stage.GetProperty("min").GetInt32();
            var max = stage.GetProperty("max").GetInt32();
            if (min <= corruption && corruption <= max)
            {
                int? threshold = stage.TryGetProperty("threshold", out var t) && t.ValueKind == JsonValueKind.Number
                    ? t.GetInt32() : null;
                var severity = stage.TryGetProperty("blight_severity", out var sev) && sev.ValueKind == JsonValueKind.String
                    ? sev.GetString() : null;
                return new CorruptionStage(
                    stage.GetProperty("id").GetString()!,
                    stage.GetProperty("label").GetString()!,
                    min, max, threshold, severity,
                    JsonHelpers.BoolOr(stage, "willpower_test", false),
                    JsonHelpers.BoolOr(stage, "lost_to_hollow", false),
                    corruption);
            }
        }
        throw new InvalidOperationException($"no corruption stage for {corruption}");
    }

    private static int WillpowerTarget(MemberSnapshot character, GameData data, int testModifier, bool faithBonus = true)
    {
        var target = character.Characteristics["wp"] + testModifier;
        if (faithBonus)
            target += TalentEffectBonus(character, data, "corruption_resist_bonus");
        return target;
    }

    private static (int Roll, JsonElement Entry, bool Duplicate) RollUnownedBlight(IRng rng, MemberSnapshot character, JsonElement payload)
    {
        var owned = new HashSet<string>(character.Blights);
        var attempts = JsonHelpers.IntOr(payload, "max_blight_rerolls", 12);
        int lastRoll = 0;
        JsonElement last = default;
        for (var i = 0; i < attempts; i++)
        {
            lastRoll = Dice.RollD100(rng);
            last = LookupBand(payload.GetProperty("blights"), lastRoll);
            if (!owned.Contains(last.GetProperty("id").GetString()!))
                return (lastRoll, last, false);
        }
        foreach (var blight in payload.GetProperty("blights").EnumerateArray())
            if (!owned.Contains(blight.GetProperty("id").GetString()!))
                return (lastRoll, blight, true);
        return (lastRoll, last, true);
    }

    /// <summary>Add Hollow-Taint, resolve newly crossed thresholds, and flag a lost soul.</summary>
    public static CorruptionResult GainCorruption(IRng rng, MemberSnapshot character, int points, GameData data, int testModifier = 0)
    {
        if (points < 0)
            throw new ArgumentOutOfRangeException(nameof(points), "corruption gain must be >= 0");
        EnsureAfflictionState(character);
        var payload = data["corruption"];
        var old = character.Corruption;
        var neu = Math.Min(JsonHelpers.IntOr(payload, "max", 100), old + points);
        character.Corruption = neu;
        var crossed = payload.GetProperty("thresholds").EnumerateArray()
            .Select(v => v.GetInt32()).Where(t => old < t && t <= neu).ToList();
        var tests = new List<CorruptionThresholdTest>();
        var gained = new List<string>();
        foreach (var threshold in crossed)
        {
            var stage = GetCorruptionStage(threshold, data);
            var result = Dice.RollTest(rng, WillpowerTarget(character, data, testModifier));
            string? blightId = null;
            int? blightRoll = null;
            var duplicate = false;
            if (!result.Success)
            {
                var rolled = RollUnownedBlight(rng, character, payload);
                blightRoll = rolled.Roll;
                blightId = rolled.Entry.GetProperty("id").GetString();
                duplicate = rolled.Duplicate;
                if (blightId is not null && !character.Blights.Contains(blightId))
                {
                    character.Blights.Add(blightId);
                    gained.Add(blightId);
                }
            }
            tests.Add(new CorruptionThresholdTest(
                threshold, stage.Id, stage.BlightSeverity ?? SeverityByThreshold[threshold],
                result.Target, result.Roll, result.Success, blightId, blightRoll, duplicate));
        }
        if (neu >= JsonHelpers.IntOr(payload, "lost_at", 100))
            character.LostToHollow = true;
        return new CorruptionResult(
            old, neu, neu - old, crossed, tests, gained, character.Blights.ToList(),
            character.LostToHollow, GetCorruptionStage(neu, data));
    }

    /// <summary>Lower Hollow-Taint. Blights persist. Lost souls cannot recover.</summary>
    public static Dictionary<string, object?> ReduceCorruption(MemberSnapshot character, int points)
    {
        if (points < 0)
            throw new ArgumentOutOfRangeException(nameof(points), "corruption reduction must be >= 0");
        EnsureAfflictionState(character);
        var old = character.Corruption;
        if (character.LostToHollow)
        {
            return new Dictionary<string, object?>
            {
                ["ok"] = false, ["reason"] = "lost to the Hollow",
                ["old"] = old, ["new"] = old, ["removed"] = 0,
                ["blights"] = character.Blights.ToList(), ["lost_to_hollow"] = true,
            };
        }
        character.Corruption = Math.Max(0, old - points);
        return new Dictionary<string, object?>
        {
            ["ok"] = true, ["reason"] = "",
            ["old"] = old, ["new"] = character.Corruption, ["removed"] = old - character.Corruption,
            ["blights"] = character.Blights.ToList(), ["lost_to_hollow"] = character.LostToHollow,
        };
    }

    public static Dictionary<string, object?> PurifyCorruption(IRng rng, MemberSnapshot character, GameData data,
        string method = "lanternate_rite", int points = 1, int testModifier = 0)
    {
        EnsureAfflictionState(character);
        var rules = data["corruption"].GetProperty("purification");
        if (character.LostToHollow && JsonHelpers.BoolOr(rules, "cannot_restore_lost", true))
        {
            return new Dictionary<string, object?>
            {
                ["ok"] = false, ["reason"] = "lost to the Hollow", ["method"] = method,
                ["old"] = character.Corruption, ["new"] = character.Corruption, ["removed"] = 0,
                ["blights"] = character.Blights.ToList(),
            };
        }
        var old = character.Corruption;
        Dictionary<string, object?>? test = null;
        var removed = 0;
        var xpSpent = 0;
        if (method == "lanternate_rite")
        {
            var cfg = rules.GetProperty("lanternate_rite");
            var result = Dice.RollTest(rng, WillpowerTarget(character, data, testModifier));
            test = new Dictionary<string, object?>
            {
                ["roll"] = result.Roll, ["target"] = result.Target, ["success"] = result.Success,
            };
            removed = result.Success
                ? cfg.GetProperty("corruption_removed_on_success").GetInt32()
                : cfg.GetProperty("corruption_removed_on_failure").GetInt32();
        }
        else if (method == "penance_xp")
        {
            var cfg = rules.GetProperty("penance_xp");
            var want = Math.Max(0, Math.Min(points, Math.Min(cfg.GetProperty("max_points_per_rite").GetInt32(), old)));
            Progression.EnsureProgressionState(character, data);
            var cost = want * cfg.GetProperty("xp_cost_per_point").GetInt32();
            if (character.XpAvailable < cost)
            {
                return new Dictionary<string, object?>
                {
                    ["ok"] = false, ["reason"] = "insufficient XP", ["method"] = method,
                    ["old"] = old, ["new"] = old, ["removed"] = 0, ["xp_spent"] = 0,
                    ["blights"] = character.Blights.ToList(),
                };
            }
            character.XpSpent += cost;
            character.Xp = character.XpTotal - character.XpSpent;
            xpSpent = cost;
            removed = want;
        }
        else
            throw new ArgumentException($"unknown purification method: '{method}'", nameof(method));

        character.Corruption = Math.Max(0, old - removed);
        return new Dictionary<string, object?>
        {
            ["ok"] = true, ["reason"] = "", ["method"] = method,
            ["old"] = old, ["new"] = character.Corruption, ["removed"] = old - character.Corruption,
            ["test"] = test, ["xp_spent"] = xpSpent, ["blights"] = character.Blights.ToList(),
        };
    }

    public static Dictionary<string, object?> CleanseBlight(IRng rng, MemberSnapshot character, string blightId, GameData data, int testModifier = 0)
    {
        EnsureAfflictionState(character);
        var cfg = data["corruption"].GetProperty("purification").GetProperty("cleanse_blight");
        if (!character.Blights.Contains(blightId))
            return new Dictionary<string, object?> { ["ok"] = false, ["reason"] = $"blight not present: {blightId}", ["blights"] = character.Blights.ToList() };
        Progression.EnsureProgressionState(character, data);
        var cost = cfg.GetProperty("xp_cost").GetInt32();
        if (character.XpAvailable < cost)
            return new Dictionary<string, object?> { ["ok"] = false, ["reason"] = "insufficient XP", ["blights"] = character.Blights.ToList() };
        character.XpSpent += cost;
        character.Xp = character.XpTotal - character.XpSpent;
        var result = Dice.RollTest(rng, WillpowerTarget(character, data, testModifier));
        var removed = false;
        if (result.Success)
        {
            character.Blights.RemoveAll(id => id == blightId);
            removed = true;
        }
        return new Dictionary<string, object?>
        {
            ["ok"] = removed, ["reason"] = removed ? "" : "willpower test failed",
            ["roll"] = result.Roll, ["target"] = result.Target, ["success"] = result.Success,
            ["xp_spent"] = cost, ["blight_id"] = blightId, ["blights"] = character.Blights.ToList(),
        };
    }
}

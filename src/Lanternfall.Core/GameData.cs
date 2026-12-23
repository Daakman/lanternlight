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
        foreach (var key in new[] { "characteristics", "skills", "homeworlds", "careers", "weapons", "enemies", "combat", "talents", "progression", "corruption", "insanity", "powers", "perils", "fate", "conditions", "armour", "gear" })
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(dataDir, key + ".json")));
            files[key] = doc.RootElement.Clone();
        }
        var data = new GameData(files);
        data.ValidateProgressionData();
        data.ValidateAfflictionData();
        data.ValidatePowersData();
        data.ValidateFateGearData();
        return data;
    }

    /// <summary>Strict checks for Lantern-Sparks, conditions, armour, and gear.</summary>
    public void ValidateFateGearData()
    {
        var uses = _files["fate"].GetProperty("uses").EnumerateArray().Select(u => u.GetProperty("id").GetString()!).ToHashSet();
        var expectedUses = new HashSet<string> { "reroll_failed_test", "add_bonus_dos", "heal_d5_wounds", "shrug_stun_and_fatigue", "auto_win_initiative" };
        if (!uses.SetEquals(expectedUses))
            throw new InvalidDataException("fate.json: uses must list the five Lantern-Spark spend options");
        if (_files["fate"].GetProperty("burn").GetProperty("id").GetString() != "burn_fate")
            throw new InvalidDataException("fate.json: burn.id must be burn_fate");
        if (_files["fate"].GetProperty("starting_fate_max").GetInt32() != 2)
            throw new InvalidDataException("fate.json: starting_fate_max must be 2");
        var conditionIds = _files["conditions"].GetProperty("conditions").EnumerateArray()
            .Select(c => c.GetProperty("id").GetString()!).ToHashSet();
        var expectedConditions = new HashSet<string> { "stunned", "bleeding", "blinded", "prone", "deafened", "burning", "fatigued", "unconscious" };
        if (!conditionIds.SetEquals(expectedConditions))
            throw new InvalidDataException("conditions.json: must list the eight standard conditions");
        var armour = _files["armour"].GetProperty("armour");
        if (armour.GetArrayLength() is < 10 or > 12)
            throw new InvalidDataException($"armour.json: expected 10-12 pieces, found {armour.GetArrayLength()}");
        var gear = _files["gear"].GetProperty("gear");
        if (gear.GetArrayLength() is < 12 or > 15)
            throw new InvalidDataException($"gear.json: expected 12-15 items, found {gear.GetArrayLength()}");
        if (!_files["gear"].TryGetProperty("encumbrance", out _))
            throw new InvalidDataException("gear.json: missing encumbrance rules");
    }

    /// <summary>Strict checks for channeling powers, Hollow Ripples, and Perils of the Fall.</summary>
    public void ValidatePowersData()
    {
        var disciplines = _files["powers"].GetProperty("disciplines");
        var disciplineIds = disciplines.EnumerateArray().Select(d => d.GetProperty("id").GetString()!).ToHashSet();
        var expected = new HashSet<string> { "luminance", "resonance", "mending", "veilcraft", "foresight" };
        if (!disciplineIds.SetEquals(expected))
            throw new InvalidDataException("powers.json: disciplines must be luminance, resonance, mending, veilcraft, foresight");
        var powers = _files["powers"].GetProperty("powers");
        if (powers.GetArrayLength() is < 15 or > 20)
            throw new InvalidDataException($"powers.json: expected 15-20 powers, found {powers.GetArrayLength()}");
        var charIds = new HashSet<string>(_files["characteristics"].GetProperty("characteristics").EnumerateArray()
            .Select(c => c.GetProperty("id").GetString()!));
        var seen = new HashSet<string>();
        var actions = new HashSet<string> { "half", "full", "reaction" };
        foreach (var power in powers.EnumerateArray())
        {
            foreach (var key in new[] { "id", "name", "discipline", "xp_cost", "min_channel_rating", "action_cost", "range_meters_per_pr", "focus_modifier", "sustained", "damage_scales_with_pr", "effects", "description" })
                if (!power.TryGetProperty(key, out _))
                    throw new InvalidDataException($"powers.json: missing '{key}'");
            var id = power.GetProperty("id").GetString()!;
            if (!seen.Add(id))
                throw new InvalidDataException($"powers.json: duplicate id '{id}'");
            if (!expected.Contains(power.GetProperty("discipline").GetString()!))
                throw new InvalidDataException($"powers.json: '{id}' has unknown discipline");
            if (!actions.Contains(power.GetProperty("action_cost").GetString()!))
                throw new InvalidDataException($"powers.json: '{id}' has unknown action_cost");
            var minRating = power.GetProperty("min_channel_rating").GetInt32();
            if (minRating is < 1 or > 6)
                throw new InvalidDataException($"powers.json: '{id}' min_channel_rating must be 1-6");
            if (power.GetProperty("xp_cost").GetInt32() <= 0)
                throw new InvalidDataException($"powers.json: '{id}' needs a positive xp_cost");
            if (power.TryGetProperty("opposed_characteristic", out var opposed)
                && opposed.ValueKind == JsonValueKind.String
                && !charIds.Contains(opposed.GetString()!))
                throw new InvalidDataException($"powers.json: '{id}' uses unknown opposed characteristic");
        }

        var perils = _files["perils"];
        var modes = perils.GetProperty("casting_modes");
        foreach (var mode in new[] { "fettered", "unfettered", "overdriven" })
            if (!modes.TryGetProperty(mode, out _))
                throw new InvalidDataException("perils.json: casting_modes must define fettered, unfettered, and overdriven");
        if (JsonHelpers.BoolOr(modes.GetProperty("fettered"), "triggers_ripples_on_doubles", true))
            throw new InvalidDataException("perils.json: fettered must not trigger Hollow Ripples on doubles");
        if (!JsonHelpers.BoolOr(modes.GetProperty("unfettered"), "triggers_ripples_on_doubles", false))
            throw new InvalidDataException("perils.json: unfettered must trigger Hollow Ripples on doubles");
        if (!JsonHelpers.BoolOr(modes.GetProperty("overdriven"), "always_triggers_ripples", false))
            throw new InvalidDataException("perils.json: overdriven must always trigger Hollow Ripples");
        if (JsonHelpers.IntOr(modes.GetProperty("overdriven"), "overdriven_perils_at", 0) != 75)
            throw new InvalidDataException("perils.json: overdriven must escalate to Perils at 75");
        var rippleCount = perils.GetProperty("hollow_ripples").GetArrayLength();
        if (rippleCount is < 10 or > 12)
            throw new InvalidDataException("perils.json: hollow_ripples must list 10-12 entries");
        var perilCount = perils.GetProperty("perils_of_the_fall").GetArrayLength();
        if (perilCount is < 10 or > 12)
            throw new InvalidDataException("perils.json: perils_of_the_fall must list 10-12 entries");
    }

    /// <summary>Strict checks for Hollow-Taint and Mental Fracture tables.</summary>
    public void ValidateAfflictionData()
    {
        var corruption = _files["corruption"];
        if (!corruption.GetProperty("thresholds").EnumerateArray().Select(v => v.GetInt32()).SequenceEqual(new[] { 30, 60, 90 })
            || corruption.GetProperty("lost_at").GetInt32() != 100)
            throw new InvalidDataException("corruption.json: thresholds must be [30, 60, 90] and lost_at 100");
        var blightCount = corruption.GetProperty("blights").GetArrayLength();
        if (blightCount is < 10 or > 12)
            throw new InvalidDataException("corruption.json: blights must list 10-12 entries");
        if (!corruption.TryGetProperty("purification", out _))
            throw new InvalidDataException("corruption.json: missing purification rules");

        var insanity = _files["insanity"];
        if (!insanity.GetProperty("thresholds").EnumerateArray().Select(v => v.GetInt32()).SequenceEqual(new[] { 10, 40, 60, 80 })
            || insanity.GetProperty("shattered_at").GetInt32() != 100)
            throw new InvalidDataException("insanity.json: thresholds must be [10, 40, 60, 80] and shattered_at 100");
        var disorderCount = insanity.GetProperty("disorders").GetArrayLength();
        if (disorderCount is < 10 or > 12)
            throw new InvalidDataException("insanity.json: disorders must list 10-12 entries");
        var ratings = insanity.GetProperty("fear_ratings").EnumerateArray().ToList();
        if (ratings.Count != 4
            || !ratings.Select(r => r.GetProperty("rating").GetInt32()).SequenceEqual(new[] { 1, 2, 3, 4 })
            || !ratings.Select(r => r.GetProperty("modifier").GetInt32()).SequenceEqual(new[] { 0, -10, -20, -30 }))
            throw new InvalidDataException("insanity.json: fear ratings must be 1-4 with modifiers 0/-10/-20/-30");
    }

    /// <summary>Strict checks for the talent catalog and career-rank tables.</summary>
    public void ValidateProgressionData()
    {
        var talents = _files["talents"].GetProperty("talents");
        if (talents.GetArrayLength() is < 18 or > 24)
            throw new InvalidDataException($"talents.json: expected 18-24 talents, found {talents.GetArrayLength()}");
        var talentIds = new HashSet<string>();
        var charIds = new HashSet<string>(_files["characteristics"].GetProperty("characteristics").EnumerateArray()
            .Select(c => c.GetProperty("id").GetString()!));
        var skillIds = new HashSet<string>(_files["skills"].GetProperty("skills").EnumerateArray()
            .Select(s => s.GetProperty("id").GetString()!));
        var categories = new HashSet<string> { "Combat", "Social", "Lore", "Stealth", "Resilience" };
        foreach (var talent in talents.EnumerateArray())
        {
            foreach (var key in new[] { "id", "name", "category", "tier", "xp_cost", "prerequisites", "repeatable", "effects", "description" })
                if (!talent.TryGetProperty(key, out _))
                    throw new InvalidDataException($"talents.json: missing '{key}'");
            var id = talent.GetProperty("id").GetString()!;
            if (!talentIds.Add(id))
                throw new InvalidDataException($"talents.json: duplicate id '{id}'");
            if (!categories.Contains(talent.GetProperty("category").GetString()!))
                throw new InvalidDataException($"talents.json: '{id}' has unknown category");
            var tier = talent.GetProperty("tier").GetInt32();
            if (tier is < 1 or > 3)
                throw new InvalidDataException($"talents.json: '{id}' tier must be 1-3");
            if (talent.GetProperty("xp_cost").GetInt32() <= 0)
                throw new InvalidDataException($"talents.json: '{id}' needs a positive xp_cost");
            if (talent.GetProperty("prerequisites").ValueKind != JsonValueKind.Object)
                throw new InvalidDataException($"talents.json: '{id}' prerequisites must be an object");
            if (talent.GetProperty("effects").ValueKind != JsonValueKind.Object)
                throw new InvalidDataException($"talents.json: '{id}' effects must be an object");
        }
        foreach (var talent in talents.EnumerateArray())
        {
            var id = talent.GetProperty("id").GetString()!;
            var prereq = talent.GetProperty("prerequisites");
            foreach (var cid in JsonHelpers.IntMap(prereq, "characteristics").Keys)
                if (!charIds.Contains(cid))
                    throw new InvalidDataException($"talents.json: '{id}' requires unknown characteristic '{cid}'");
            foreach (var skillId in JsonHelpers.StringList(prereq, "skills"))
                if (!skillIds.Contains(skillId))
                    throw new InvalidDataException($"talents.json: '{id}' requires unknown skill '{skillId}'");
            foreach (var req in JsonHelpers.StringList(prereq, "talents"))
                if (!talentIds.Contains(req))
                    throw new InvalidDataException($"talents.json: '{id}' requires unknown talent '{req}'");
        }

        var prog = _files["progression"];
        var ranks = prog.GetProperty("career_ranks");
        if (ranks.GetArrayLength() != 8)
            throw new InvalidDataException("progression.json: career_ranks must list ranks 1-8");
        var charAdv = prog.GetProperty("characteristic_advance");
        if (charAdv.GetProperty("max_advances").GetInt32() != 4 || charAdv.GetProperty("bonus_per_advance").GetInt32() != 5)
            throw new InvalidDataException("progression.json: characteristic_advance must allow 4 advances of +5");
        foreach (var aptitude in new[] { "primary", "secondary", "unaligned" })
            if (charAdv.GetProperty("costs").GetProperty(aptitude).GetArrayLength() != 4)
                throw new InvalidDataException($"progression.json: characteristic costs for {aptitude} must have 4 entries");
        if (prog.GetProperty("skill_training").GetProperty("max_tier").GetInt32() != 3)
            throw new InvalidDataException("progression.json: skill_training.max_tier must be 3");
        foreach (var kind in new[] { "career", "non_career" })
            if (prog.GetProperty("skill_training").GetProperty("costs").GetProperty(kind).GetArrayLength() != 3)
                throw new InvalidDataException($"progression.json: skill costs for {kind} must have 3 entries");

        var careerIds = _files["careers"].GetProperty("careers").EnumerateArray()
            .Select(c => c.GetProperty("id").GetString()!).ToList();
        var titles = prog.GetProperty("rank_titles");
        var schemes = prog.GetProperty("career_schemes");
        foreach (var careerId in careerIds)
        {
            if (!titles.TryGetProperty(careerId, out var titleList) || titleList.GetArrayLength() != 8)
                throw new InvalidDataException($"progression.json: '{careerId}' needs 8 rank titles");
            if (!schemes.TryGetProperty(careerId, out var scheme))
                throw new InvalidDataException($"progression.json: missing career scheme for '{careerId}'");
            foreach (var cid in JsonHelpers.StringList(scheme, "primary_characteristics")
                         .Concat(JsonHelpers.StringList(scheme, "secondary_characteristics")))
                if (!charIds.Contains(cid))
                    throw new InvalidDataException($"progression.json: '{careerId}' lists unknown characteristic '{cid}'");
            var rankMap = scheme.GetProperty("ranks");
            for (var rank = 1; rank <= 8; rank++)
            {
                if (!rankMap.TryGetProperty(rank.ToString(), out var entry))
                    throw new InvalidDataException($"progression.json: '{careerId}' missing rank {rank} scheme");
                foreach (var cid in JsonHelpers.StringList(entry, "characteristics"))
                    if (!charIds.Contains(cid))
                        throw new InvalidDataException($"progression.json: '{careerId}' rank {rank} unknown characteristic '{cid}'");
                foreach (var skillId in JsonHelpers.StringList(entry, "skills"))
                    if (!skillIds.Contains(skillId))
                        throw new InvalidDataException($"progression.json: '{careerId}' rank {rank} unknown skill '{skillId}'");
                foreach (var talentId in JsonHelpers.StringList(entry, "talents"))
                    if (!talentIds.Contains(talentId))
                        throw new InvalidDataException($"progression.json: '{careerId}' rank {rank} unknown talent '{talentId}'");
            }
        }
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

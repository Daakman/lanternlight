using System.Text.Json;

namespace Lanternfall.Core;

public sealed class CharGenException : InvalidOperationException
{
    public string Code { get; }
    public CharGenException(string code, string message) : base(message) => Code = code;
}

public sealed class CharGenCatalog
{
    public JsonElement Root { get; }
    public CharGenCatalog(JsonElement root) => Root = root;
}

public sealed class CharGenResult
{
    public MemberSnapshot Member { get; set; } = new();
    public Dictionary<string, object?> Summary { get; set; } = [];
}

/// <summary>Character creation wizard. Ported from prototype/chargen.py.
/// Loads data/chargen.json on its own so it does not depend on GameData.cs.</summary>
public static class CharGen
{
    static readonly string[] CharacterIds = ["ws", "bs", "str", "tgh", "agil", "int", "per", "wp", "fel"];
    static readonly HashSet<string> StatModes = ["rolled", "point_buy"];

    public static string DefaultDataDir()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            var candidate = Path.Combine(dir.FullName, "data", "chargen.json");
            if (File.Exists(candidate))
                return Path.Combine(dir.FullName, "data");
            dir = dir.Parent;
        }
        throw new FileNotFoundException("could not locate data/chargen.json from " + AppContext.BaseDirectory);
    }

    static void Require(bool condition, string code, string message)
    {
        if (!condition) throw new CharGenException(code, message);
    }

    static int AsInt(JsonElement value, string code, string message)
    {
        Require(value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out _), code, message);
        return value.GetInt32();
    }

    static string AsStr(JsonElement value, string code, string message)
    {
        Require(value.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(value.GetString()), code, message);
        return value.GetString()!;
    }

    static List<string> AsStrList(JsonElement value, string code, string message)
    {
        Require(value.ValueKind == JsonValueKind.Array, code, message);
        var list = new List<string>();
        foreach (var item in value.EnumerateArray())
            list.Add(AsStr(item, code, message));
        return list;
    }

    static Dictionary<string, int> SkillMap(JsonElement value, HashSet<string> skillIds, string code, string message)
    {
        Require(value.ValueKind == JsonValueKind.Object, code, message);
        var map = new Dictionary<string, int>();
        foreach (var prop in value.EnumerateObject())
        {
            Require(skillIds.Contains(prop.Name), "invalid_skill", $"unknown skill '{prop.Name}'");
            var amount = AsInt(prop.Value, code, message);
            Require(amount >= 0, "invalid_starting_value", $"{prop.Name} bonus must be >= 0");
            map[prop.Name] = amount;
        }
        return map;
    }

    static Dictionary<string, int> ModMap(JsonElement value, HashSet<string> charIds, string code, string message, HashSet<int>? allowed = null)
    {
        Require(value.ValueKind == JsonValueKind.Object, code, message);
        var map = new Dictionary<string, int>();
        foreach (var prop in value.EnumerateObject())
        {
            Require(charIds.Contains(prop.Name), "invalid_characteristic", $"unknown characteristic '{prop.Name}'");
            var delta = AsInt(prop.Value, code, message);
            if (allowed is not null)
                Require(allowed.Contains(delta), code, $"{prop.Name} modifier must be +5 or -5");
            map[prop.Name] = delta;
        }
        return map;
    }

    public static CharGenCatalog LoadChargenData(string? path = null)
    {
        var target = path ?? Path.Combine(DefaultDataDir(), "chargen.json");
        using var doc = JsonDocument.Parse(File.ReadAllText(target));
        var root = doc.RootElement.Clone();
        ValidateChargenData(root);
        return new CharGenCatalog(root);
    }

    public static void ValidateChargenData(JsonElement payload)
    {
        Require(payload.ValueKind == JsonValueKind.Object, "invalid_payload", "chargen.json must be an object");
        Require(payload.TryGetProperty("characteristic_ids", out var charEl) && charEl.ValueKind == JsonValueKind.Array,
            "invalid_characteristics", "characteristic_ids must list the nine d100 stats");
        var charIds = charEl.EnumerateArray().Select(v => v.GetString()!).ToList();
        Require(charIds.SequenceEqual(CharacterIds), "invalid_characteristics",
            "characteristic_ids must list the nine d100 stats");
        var charSet = charIds.ToHashSet();

        Require(payload.TryGetProperty("skill_ids", out var skillEl) && skillEl.ValueKind == JsonValueKind.Array && skillEl.GetArrayLength() > 0,
            "invalid_skills", "skill_ids must be a list");
        Require(payload.TryGetProperty("talent_ids", out var talentEl) && talentEl.ValueKind == JsonValueKind.Array && talentEl.GetArrayLength() > 0,
            "invalid_talents", "talent_ids must be a list");
        Require(payload.TryGetProperty("gear_ids", out var gearEl) && gearEl.ValueKind == JsonValueKind.Array && gearEl.GetArrayLength() > 0,
            "invalid_gear", "gear_ids must be a list");
        var skillIds = AsStrList(skillEl, "invalid_skills", "skill_ids must be a list");
        var talentIds = AsStrList(talentEl, "invalid_talents", "talent_ids must be a list");
        var gearIds = AsStrList(gearEl, "invalid_gear", "gear_ids must be a list");
        Require(skillIds.Count == skillIds.Distinct().Count(), "duplicate_id", "skill ids must be unique");
        Require(talentIds.Count == talentIds.Distinct().Count(), "duplicate_id", "talent ids must be unique");
        Require(gearIds.Count == gearIds.Distinct().Count(), "duplicate_id", "gear ids must be unique");
        var skillSet = skillIds.ToHashSet();
        var talentSet = talentIds.ToHashSet();
        var gearSet = gearIds.ToHashSet();

        Require(payload.TryGetProperty("lcg", out var lcg) && lcg.ValueKind == JsonValueKind.Object, "invalid_lcg", "lcg constants are required");
        foreach (var key in new[] { "multiplier", "increment", "modulus_mask", "fnv_offset", "fnv_prime" })
            Require(lcg.TryGetProperty(key, out var n) && n.ValueKind == JsonValueKind.Number, "invalid_lcg", $"lcg.{key} must be an integer");

        Require(payload.TryGetProperty("rules", out var rules) && rules.ValueKind == JsonValueKind.Object, "invalid_rules", "rules object is required");
        foreach (var key in new[]
        {
            "rolled_base", "rolled_dice_count", "rolled_die_sides", "point_buy_base",
            "point_buy_free_points", "point_buy_max_per_stat", "wounds_die_sides",
            "sparks_die_sides", "omen_die_sides", "skill_choice_bonus", "starting_xp",
            "starting_rank", "starting_influence", "characteristic_min", "characteristic_max",
            "wounds_min",
        })
        {
            Require(rules.TryGetProperty(key, out var value), "invalid_rules", $"rules.{key} must be an integer");
            var number = AsInt(value, "invalid_rules", $"rules.{key} must be an integer");
            Require(number >= 0, "invalid_starting_value", $"rules.{key} must be >= 0");
        }

        Require(payload.TryGetProperty("homeworlds", out var homeworlds) && homeworlds.ValueKind == JsonValueKind.Array && homeworlds.GetArrayLength() == 6,
            "invalid_homeworlds", "chargen.json needs exactly 6 homeworlds");
        var seen = new HashSet<string>();
        foreach (var entry in homeworlds.EnumerateArray())
        {
            Require(entry.ValueKind == JsonValueKind.Object, "invalid_homeworlds", "homeworld entries must be objects");
            var entryId = AsStr(entry.GetProperty("id"), "missing_id", "homeworld id is required");
            Require(seen.Add(entryId), "duplicate_id", $"duplicate homeworld id '{entryId}'");
            AsStr(entry.GetProperty("name"), "missing_name", $"{entryId}: name is required");
            AsStr(entry.GetProperty("description"), "missing_description", $"{entryId}: description is required");
            var mods = ModMap(entry.GetProperty("characteristic_modifiers"), charSet, "invalid_characteristic",
                $"{entryId}: characteristic_modifiers must be an object", [-5, 5]);
            Require(mods.Values.OrderBy(v => v).SequenceEqual(new[] { -5, 5 }), "invalid_characteristic",
                $"{entryId}: homeworld must grant exactly one +5 and one -5");
            foreach (var key in new[] { "wounds_base", "sparks_base", "sparks_threshold" })
            {
                var value = AsInt(entry.GetProperty(key), "invalid_starting_value", $"{entryId}: {key} must be an integer");
                Require(value >= 0, "invalid_starting_value", $"{entryId}: {key} must be >= 0");
            }
            var threshold = entry.GetProperty("sparks_threshold").GetInt32();
            Require(threshold is >= 1 and <= 10, "invalid_starting_value", $"{entryId}: sparks_threshold must be 1-10");
            SkillMap(entry.GetProperty("starting_skills"), skillSet, "invalid_skills", $"{entryId}: starting_skills must be an object");
            AsStrList(entry.GetProperty("traits"), "invalid_traits", $"{entryId}: traits must be a list");
            var gear = entry.TryGetProperty("starting_gear", out var hwGear) ? AsStrList(hwGear, "invalid_gear", $"{entryId}: starting_gear must be a list") : [];
            foreach (var item in gear)
                Require(gearSet.Contains(item), "invalid_gear", $"{entryId}: unknown gear '{item}'");
        }

        Require(payload.TryGetProperty("backgrounds", out var backgrounds) && backgrounds.ValueKind == JsonValueKind.Array && backgrounds.GetArrayLength() == 6,
            "invalid_backgrounds", "chargen.json needs exactly 6 backgrounds");
        seen.Clear();
        foreach (var entry in backgrounds.EnumerateArray())
        {
            Require(entry.ValueKind == JsonValueKind.Object, "invalid_backgrounds", "background entries must be objects");
            var entryId = AsStr(entry.GetProperty("id"), "missing_id", "background id is required");
            Require(seen.Add(entryId), "duplicate_id", $"duplicate background id '{entryId}'");
            AsStr(entry.GetProperty("name"), "missing_name", $"{entryId}: name is required");
            AsStr(entry.GetProperty("description"), "missing_description", $"{entryId}: description is required");
            SkillMap(entry.GetProperty("starting_skills"), skillSet, "invalid_skills", $"{entryId}: starting_skills must be an object");
            var skillOptions = AsStrList(entry.GetProperty("skill_options"), "invalid_skills", $"{entryId}: skill_options must be a list");
            Require(skillOptions.Count >= 2, "invalid_skills", $"{entryId}: skill_options needs at least two choices");
            foreach (var skillId in skillOptions)
                Require(skillSet.Contains(skillId), "invalid_skill", $"{entryId}: unknown skill option '{skillId}'");
            var talentOptions = AsStrList(entry.GetProperty("talent_options"), "invalid_talents", $"{entryId}: talent_options must be a list");
            Require(talentOptions.Count >= 2, "invalid_talents", $"{entryId}: talent_options needs at least two choices");
            foreach (var talentId in talentOptions)
                Require(talentSet.Contains(talentId), "invalid_talent", $"{entryId}: unknown talent option '{talentId}'");
            var gear = AsStrList(entry.GetProperty("starting_gear"), "invalid_gear", $"{entryId}: starting_gear must be a list");
            foreach (var item in gear)
                Require(gearSet.Contains(item), "invalid_gear", $"{entryId}: unknown gear '{item}'");
            var seals = AsInt(entry.GetProperty("starting_seals"), "invalid_starting_value", $"{entryId}: starting_seals must be an integer");
            Require(seals >= 0, "invalid_starting_value", $"{entryId}: starting_seals must be >= 0");
        }

        Require(payload.TryGetProperty("careers", out var careers) && careers.ValueKind == JsonValueKind.Array && careers.GetArrayLength() == 6,
            "invalid_careers", "chargen.json needs exactly 6 careers");
        seen.Clear();
        foreach (var entry in careers.EnumerateArray())
        {
            Require(entry.ValueKind == JsonValueKind.Object, "invalid_careers", "career entries must be objects");
            var entryId = AsStr(entry.GetProperty("id"), "missing_id", "career id is required");
            Require(seen.Add(entryId), "duplicate_id", $"duplicate career id '{entryId}'");
            AsStr(entry.GetProperty("name"), "missing_name", $"{entryId}: name is required");
            AsStr(entry.GetProperty("description"), "missing_description", $"{entryId}: description is required");
            Require(entry.TryGetProperty("psychic", out var psychic) && psychic.ValueKind is JsonValueKind.True or JsonValueKind.False,
                "invalid_careers", $"{entryId}: psychic must be a bool");
            var rating = AsInt(entry.GetProperty("channel_rating"), "invalid_starting_value", $"{entryId}: channel_rating must be an integer");
            Require(rating >= 0, "invalid_starting_value", $"{entryId}: channel_rating must be >= 0");
            var aptitudes = AsStrList(entry.GetProperty("aptitudes"), "invalid_characteristic", $"{entryId}: aptitudes must be a list");
            Require(aptitudes.Count == 3, "invalid_characteristic", $"{entryId}: aptitudes must list three stats");
            foreach (var cid in aptitudes)
                Require(charSet.Contains(cid), "invalid_characteristic", $"{entryId}: unknown aptitude '{cid}'");
            var xp = AsInt(entry.GetProperty("starting_xp"), "invalid_starting_value", $"{entryId}: starting_xp must be an integer");
            Require(xp >= 0, "invalid_starting_value", $"{entryId}: starting_xp must be >= 0");
            SkillMap(entry.GetProperty("starting_skills"), skillSet, "invalid_skills", $"{entryId}: starting_skills must be an object");
            var talents = AsStrList(entry.GetProperty("starting_talents"), "invalid_talents", $"{entryId}: starting_talents must be a list");
            foreach (var talentId in talents)
                Require(talentSet.Contains(talentId), "invalid_talent", $"{entryId}: unknown talent '{talentId}'");
            AsStr(entry.GetProperty("rank_1_title"), "missing_name", $"{entryId}: rank_1_title is required");
            var gear = entry.TryGetProperty("starting_gear", out var carGear) ? AsStrList(carGear, "invalid_gear", $"{entryId}: starting_gear must be a list") : [];
            foreach (var item in gear)
                Require(gearSet.Contains(item), "invalid_gear", $"{entryId}: unknown gear '{item}'");
        }

        Require(payload.TryGetProperty("omens", out var omens) && omens.ValueKind == JsonValueKind.Array && omens.GetArrayLength() == 10,
            "invalid_omens", "chargen.json needs exactly 10 omen bands");
        seen.Clear();
        var covered = new List<(int Low, int High, string Id)>();
        foreach (var entry in omens.EnumerateArray())
        {
            Require(entry.ValueKind == JsonValueKind.Object, "invalid_omens", "omen entries must be objects");
            var entryId = AsStr(entry.GetProperty("id"), "missing_id", "omen id is required");
            Require(seen.Add(entryId), "duplicate_id", $"duplicate omen id '{entryId}'");
            AsStr(entry.GetProperty("name"), "missing_name", $"{entryId}: name is required");
            AsStr(entry.GetProperty("description"), "missing_description", $"{entryId}: description is required");
            var low = AsInt(entry.GetProperty("min"), "invalid_omen_ranges", $"{entryId}: min must be an integer");
            var high = AsInt(entry.GetProperty("max"), "invalid_omen_ranges", $"{entryId}: max must be an integer");
            Require(low >= 1 && high <= 100 && low <= high, "invalid_omen_ranges", $"{entryId}: omen range must sit in 1-100");
            covered.Add((low, high, entryId));
            if (entry.TryGetProperty("characteristic_modifiers", out var omenMods))
                ModMap(omenMods, charSet, "invalid_characteristic", $"{entryId}: characteristic_modifiers must be an object");
            foreach (var key in new[] { "wounds_delta", "sparks_delta", "corruption", "insanity" })
            {
                if (entry.TryGetProperty(key, out var delta))
                    AsInt(delta, "invalid_starting_value", $"{entryId}: {key} must be an integer");
            }
            var corruption = entry.TryGetProperty("corruption", out var corr) ? corr.GetInt32() : 0;
            var insanity = entry.TryGetProperty("insanity", out var ins) ? ins.GetInt32() : 0;
            Require(corruption >= 0 && insanity >= 0, "invalid_starting_value", $"{entryId}: corruption and insanity must be >= 0");
            if (entry.TryGetProperty("traits", out var traits))
                AsStrList(traits, "invalid_traits", $"{entryId}: traits must be a list");
        }
        covered.Sort((a, b) => a.Low.CompareTo(b.Low));
        Require(covered[0].Low == 1 && covered[^1].High == 100, "invalid_omen_ranges", "omen bands must cover 1-100");
        var cursor = 1;
        foreach (var (low, high, entryId) in covered)
        {
            Require(low == cursor, "invalid_omen_ranges", $"{entryId}: omen bands must be contiguous");
            cursor = high + 1;
        }
        Require(cursor == 101, "invalid_omen_ranges", "omen bands must cover 1-100");
    }

    static CharGenCatalog Catalog(CharGenCatalog? data) => data ?? LoadChargenData();

    static JsonElement Rules(CharGenCatalog data) => data.Root.GetProperty("rules");

    static JsonElement ById(JsonElement list, string entryId, string kind)
    {
        foreach (var entry in list.EnumerateArray())
            if (entry.GetProperty("id").GetString() == entryId)
                return entry;
        throw new CharGenException($"unknown_{kind}", $"unknown {kind}: '{entryId}'");
    }

    public static uint Fnv1a32(string text, CharGenCatalog? data = null)
    {
        var catalog = Catalog(data);
        var lcg = catalog.Root.GetProperty("lcg");
        var mask = (uint)lcg.GetProperty("modulus_mask").GetInt64();
        var value = (uint)lcg.GetProperty("fnv_offset").GetInt64() & mask;
        var prime = (uint)lcg.GetProperty("fnv_prime").GetInt64();
        foreach (var ch in text)
        {
            value ^= ch;
            value = (value * prime) & mask;
        }
        return value;
    }

    public static uint LcgNext(uint state, CharGenCatalog? data = null)
    {
        var catalog = Catalog(data);
        var lcg = catalog.Root.GetProperty("lcg");
        var mask = (uint)lcg.GetProperty("modulus_mask").GetInt64();
        var multiplier = (uint)lcg.GetProperty("multiplier").GetInt64();
        var increment = (uint)lcg.GetProperty("increment").GetInt64();
        return (multiplier * (state & mask) + increment) & mask;
    }

    static uint SeedState(int seed, string name, CharGenCatalog data)
    {
        var mask = (uint)data.Root.GetProperty("lcg").GetProperty("modulus_mask").GetInt64();
        return ((uint)seed & mask) ^ Fnv1a32(name, data);
    }

    static (uint State, int Face) D10(uint state, CharGenCatalog data)
    {
        state = LcgNext(state, data);
        var sides = Rules(data).GetProperty("rolled_die_sides").GetInt32();
        return (state, (int)(state % (uint)sides) + 1);
    }

    static (uint State, int Face) Die(uint state, int sides, CharGenCatalog data)
    {
        state = LcgNext(state, data);
        return (state, (int)(state % (uint)sides) + 1);
    }

    static int ClampChar(int value, JsonElement rules) =>
        Math.Max(rules.GetProperty("characteristic_min").GetInt32(),
            Math.Min(rules.GetProperty("characteristic_max").GetInt32(), value));

    static Dictionary<string, int> ApplyHomeworld(Dictionary<string, int> chars, JsonElement homeworld, JsonElement rules)
    {
        var output = new Dictionary<string, int>(chars);
        foreach (var prop in homeworld.GetProperty("characteristic_modifiers").EnumerateObject())
            output[prop.Name] = ClampChar(output[prop.Name] + prop.Value.GetInt32(), rules);
        return output;
    }

    static List<JsonElement> SortedById(JsonElement list) =>
        list.EnumerateArray().OrderBy(entry => entry.GetProperty("id").GetString(), StringComparer.Ordinal).ToList();

    static Dictionary<string, int> IntMap(JsonElement obj)
    {
        var map = new Dictionary<string, int>();
        if (obj.ValueKind != JsonValueKind.Object) return map;
        foreach (var prop in obj.EnumerateObject())
            map[prop.Name] = prop.Value.GetInt32();
        return map;
    }

    static List<string> StrListOrEmpty(JsonElement parent, string name)
    {
        if (!parent.TryGetProperty(name, out var value) || value.ValueKind != JsonValueKind.Array)
            return [];
        return value.EnumerateArray().Select(v => v.GetString()!).ToList();
    }

    static List<string> Unique(IEnumerable<string> items)
    {
        var seen = new List<string>();
        foreach (var item in items)
            if (!seen.Contains(item))
                seen.Add(item);
        return seen;
    }

    static Dictionary<string, int> MergeSkills(params Dictionary<string, int>[] maps)
    {
        var skills = new Dictionary<string, int>();
        foreach (var mapping in maps)
            foreach (var (skillId, bonus) in mapping)
                skills[skillId] = skills.GetValueOrDefault(skillId) + bonus;
        return skills;
    }

    public static JsonElement LookupOmen(int omenRoll, CharGenCatalog? data = null)
    {
        var catalog = Catalog(data);
        Require(omenRoll is >= 1 and <= 100, "invalid_roll", "omen_roll must be 1-100");
        foreach (var entry in catalog.Root.GetProperty("omens").EnumerateArray())
        {
            var low = entry.GetProperty("min").GetInt32();
            var high = entry.GetProperty("max").GetInt32();
            if (omenRoll >= low && omenRoll <= high)
                return entry;
        }
        throw new CharGenException("invalid_omen_ranges", $"no omen band covers {omenRoll}");
    }

    public static Dictionary<string, object?> RollCharacteristics(
        CharGenCatalog data, string homeworldId, int? seed = null, IReadOnlyList<int>? dice = null,
        bool rerollLowest = false, IReadOnlyList<int>? rerollDice = null)
    {
        var catalog = Catalog(data);
        var rules = Rules(catalog);
        var homeworld = ById(catalog.Root.GetProperty("homeworlds"), homeworldId, "homeworld");
        var charIds = catalog.Root.GetProperty("characteristic_ids").EnumerateArray().Select(v => v.GetString()!).ToList();
        var needed = rules.GetProperty("rolled_dice_count").GetInt32() * charIds.Count;
        var faces = new List<int>();
        if (dice is not null)
        {
            Require(dice.Count == needed, "invalid_dice", $"rolled stats need {needed} d10 faces");
            foreach (var face in dice)
            {
                Require(face is >= 1 and <= 10, "invalid_dice", "d10 faces must be 1-10");
                faces.Add(face);
            }
        }
        else
        {
            Require(seed is not null, "invalid_seed", "roll_characteristics needs seed or dice");
            var mask = (uint)catalog.Root.GetProperty("lcg").GetProperty("modulus_mask").GetInt64();
            uint state = (uint)seed!.Value & mask;
            for (var i = 0; i < needed; i++)
            {
                int face;
                (state, face) = D10(state, catalog);
                faces.Add(face);
            }
        }

        var baseRolls = new Dictionary<string, int>();
        var cursor = 0;
        foreach (var cid in charIds)
        {
            var total = 0;
            for (var i = 0; i < rules.GetProperty("rolled_dice_count").GetInt32(); i++)
                total += faces[cursor++];
            baseRolls[cid] = total;
        }

        string? rerolled = null;
        int? rerollTotal = null;
        var usedRerollDice = new List<int>();
        if (rerollLowest)
        {
            var lowest = charIds.Min(cid => baseRolls[cid]);
            rerolled = charIds.First(cid => baseRolls[cid] == lowest);
            if (rerollDice is not null)
            {
                Require(rerollDice.Count == rules.GetProperty("rolled_dice_count").GetInt32(),
                    "invalid_dice", "reroll_dice must be two d10 faces");
                foreach (var face in rerollDice)
                {
                    Require(face is >= 1 and <= 10, "invalid_dice", "d10 faces must be 1-10");
                    usedRerollDice.Add(face);
                }
            }
            else if (dice is null && seed is not null)
            {
                var mask = (uint)catalog.Root.GetProperty("lcg").GetProperty("modulus_mask").GetInt64();
                uint state = (uint)seed.Value & mask;
                for (var i = 0; i < needed; i++)
                    (state, _) = D10(state, catalog);
                for (var i = 0; i < rules.GetProperty("rolled_dice_count").GetInt32(); i++)
                {
                    int face;
                    (state, face) = D10(state, catalog);
                    usedRerollDice.Add(face);
                }
            }
            else throw new CharGenException("invalid_dice", "reroll_lowest needs reroll_dice or a seed");
            rerollTotal = usedRerollDice.Sum();
            baseRolls[rerolled] = rerollTotal.Value;
        }

        var characteristics = charIds.ToDictionary(cid => cid, cid => ClampChar(rules.GetProperty("rolled_base").GetInt32() + baseRolls[cid], rules));
        characteristics = ApplyHomeworld(characteristics, homeworld, rules);
        return new Dictionary<string, object?>
        {
            ["homeworld_id"] = homeworldId,
            ["dice"] = faces,
            ["reroll_dice"] = usedRerollDice,
            ["base_rolls"] = baseRolls,
            ["reroll_lowest"] = rerollLowest,
            ["rerolled_characteristic"] = rerolled,
            ["reroll_total"] = rerollTotal,
            ["characteristics"] = characteristics,
        };
    }

    public static Dictionary<string, object?> AllocatePointBuy(
        CharGenCatalog data, IReadOnlyDictionary<string, int> allocations, string? homeworldId = null)
    {
        var catalog = Catalog(data);
        var rules = Rules(catalog);
        var charIds = catalog.Root.GetProperty("characteristic_ids").EnumerateArray().Select(v => v.GetString()!).ToList();
        var extra = allocations.Keys.Except(charIds).OrderBy(k => k, StringComparer.Ordinal).ToList();
        Require(extra.Count == 0, "invalid_characteristic", $"unknown characteristic keys: {string.Join(", ", extra)}");
        var missing = charIds.Where(cid => !allocations.ContainsKey(cid)).ToList();
        Require(missing.Count == 0, "invalid_allocation", $"missing characteristic keys: {string.Join(", ", missing)}");
        var spent = 0;
        var cleaned = new Dictionary<string, int>();
        foreach (var cid in charIds)
        {
            var points = allocations[cid];
            Require(points >= 0, "invalid_allocation", $"{cid} points must be >= 0");
            Require(points <= rules.GetProperty("point_buy_max_per_stat").GetInt32(), "invalid_allocation",
                $"{cid} points must be <= {rules.GetProperty("point_buy_max_per_stat").GetInt32()}");
            cleaned[cid] = points;
            spent += points;
        }
        Require(spent == rules.GetProperty("point_buy_free_points").GetInt32(), "invalid_points",
            $"point-buy must spend exactly {rules.GetProperty("point_buy_free_points").GetInt32()} points");
        var characteristics = charIds.ToDictionary(cid => cid, cid => ClampChar(rules.GetProperty("point_buy_base").GetInt32() + cleaned[cid], rules));
        if (homeworldId is not null)
        {
            var homeworld = ById(catalog.Root.GetProperty("homeworlds"), homeworldId, "homeworld");
            characteristics = ApplyHomeworld(characteristics, homeworld, rules);
        }
        return new Dictionary<string, object?>
        {
            ["homeworld_id"] = homeworldId,
            ["allocations"] = cleaned,
            ["points_spent"] = spent,
            ["characteristics"] = characteristics,
        };
    }

    public static CharGenResult BuildCharacter(
        CharGenCatalog data, string name, string homeworldId, string backgroundId, string careerId, string statMode,
        IReadOnlyDictionary<string, int>? allocations = null, IReadOnlyList<int>? dice = null, int? seed = null,
        bool rerollLowest = false, IReadOnlyList<int>? rerollDice = null, string? talentChoice = null,
        string? skillChoice = null, int? woundsRoll = null, int? sparksRoll = null, int? omenRoll = null,
        string? loadoutId = null)
    {
        var catalog = Catalog(data);
        var rules = Rules(catalog);
        Require(!string.IsNullOrWhiteSpace(name), "invalid_name", "name is required");
        var homeworld = ById(catalog.Root.GetProperty("homeworlds"), homeworldId, "homeworld");
        var background = ById(catalog.Root.GetProperty("backgrounds"), backgroundId, "background");
        var career = ById(catalog.Root.GetProperty("careers"), careerId, "career");
        Require(StatModes.Contains(statMode), "invalid_stat_mode", "stat_mode must be rolled or point_buy");
        Require(!string.IsNullOrWhiteSpace(talentChoice), "invalid_talent_choice", "talent_choice is required");
        Require(!string.IsNullOrWhiteSpace(skillChoice), "invalid_skill_choice", "skill_choice is required");
        var talentOptions = StrListOrEmpty(background, "talent_options");
        var skillOptions = StrListOrEmpty(background, "skill_options");
        Require(talentOptions.Contains(talentChoice!), "invalid_talent_choice",
            $"talent_choice must be one of {string.Join(", ", talentOptions)}");
        Require(skillOptions.Contains(skillChoice!), "invalid_skill_choice",
            $"skill_choice must be one of {string.Join(", ", skillOptions)}");
        Require(woundsRoll is not null, "invalid_roll", "wounds_roll must be an integer");
        Require(sparksRoll is not null, "invalid_roll", "sparks_roll must be an integer");
        Require(omenRoll is not null, "invalid_roll", "omen_roll must be an integer");
        Require(woundsRoll is >= 1 and <= 5, "invalid_roll", "wounds_roll must be 1-5");
        Require(sparksRoll is >= 1 and <= 10, "invalid_roll", "sparks_roll must be 1-10");
        Require(omenRoll is >= 1 and <= 100, "invalid_roll", "omen_roll must be 1-100");

        Dictionary<string, object?>? rolled = null;
        Dictionary<string, object?>? bought = null;
        Dictionary<string, int> characteristics;
        if (statMode == "rolled")
        {
            rolled = RollCharacteristics(catalog, homeworldId, seed, dice, rerollLowest, rerollDice);
            characteristics = new Dictionary<string, int>((Dictionary<string, int>)rolled["characteristics"]!);
        }
        else
        {
            Require(allocations is not null, "invalid_allocation", "point_buy needs allocations");
            bought = AllocatePointBuy(catalog, allocations!, homeworldId);
            characteristics = new Dictionary<string, int>((Dictionary<string, int>)bought["characteristics"]!);
        }

        var omen = LookupOmen(omenRoll!.Value, catalog);
        if (omen.TryGetProperty("characteristic_modifiers", out var omenMods))
            foreach (var prop in omenMods.EnumerateObject())
                characteristics[prop.Name] = ClampChar(characteristics[prop.Name] + prop.Value.GetInt32(), rules);

        var skills = MergeSkills(
            IntMap(homeworld.GetProperty("starting_skills")),
            IntMap(background.GetProperty("starting_skills")),
            IntMap(career.GetProperty("starting_skills")),
            new Dictionary<string, int> { [skillChoice!] = rules.GetProperty("skill_choice_bonus").GetInt32() });
        var talents = Unique(StrListOrEmpty(career, "starting_talents").Concat([talentChoice!]));
        var traits = Unique(StrListOrEmpty(homeworld, "traits")
            .Concat([background.GetProperty("name").GetString()!])
            .Concat(StrListOrEmpty(omen, "traits")));
        var gear = Unique(StrListOrEmpty(homeworld, "starting_gear")
            .Concat(StrListOrEmpty(background, "starting_gear"))
            .Concat(StrListOrEmpty(career, "starting_gear")));
        var issue = catalog.Root.TryGetProperty("field_issue", out var issueEl) && issueEl.ValueKind == JsonValueKind.Object
            ? issueEl : default;
        if (!string.IsNullOrWhiteSpace(loadoutId))
        {
            Require(catalog.Root.TryGetProperty("starting_loadouts", out var loadouts) && loadouts.ValueKind == JsonValueKind.Array,
                "invalid_loadout", "starting_loadouts are required");
            JsonElement? found = null;
            foreach (var entry in loadouts.EnumerateArray())
                if (entry.GetProperty("id").GetString() == loadoutId) found = entry;
            Require(found is not null, "invalid_loadout", $"unknown starting loadout '{loadoutId}'");
            issue = found!.Value;
        }
        if (issue.ValueKind == JsonValueKind.Object)
        {
            foreach (var item in StrListOrEmpty(issue, "weapons").Concat(StrListOrEmpty(issue, "armour")).Concat(StrListOrEmpty(issue, "gear")))
                if (!gear.Contains(item)) gear.Add(item);
        }
        var equippedWeapon = issue.ValueKind == JsonValueKind.Object && issue.TryGetProperty("equipped_weapon", out var weaponEl)
            ? weaponEl.GetString() ?? "" : "";
        var equippedArmour = issue.ValueKind == JsonValueKind.Object
            ? (issue.TryGetProperty("equipped_armour", out _) ? StrListOrEmpty(issue, "equipped_armour") : StrListOrEmpty(issue, "armour"))
            : [];
        var armourBody = issue.ValueKind == JsonValueKind.Object && issue.TryGetProperty("armour_body", out var loadoutArmour)
            ? loadoutArmour.GetInt32()
            : rules.TryGetProperty("starting_armour_body", out var armourEl) ? armourEl.GetInt32() : 0;
        var consumableUses = new Dictionary<string, int>(StringComparer.Ordinal);
        if (gear.Contains("field_apothecary_kit")) consumableUses["field_apothecary_kit"] = 3;
        if (gear.Contains("field_dressing")) consumableUses["field_dressing"] = 1;

        var wounds = homeworld.GetProperty("wounds_base").GetInt32() + woundsRoll!.Value
            + (omen.TryGetProperty("wounds_delta", out var wd) ? wd.GetInt32() : 0);
        wounds = Math.Max(rules.GetProperty("wounds_min").GetInt32(), wounds);
        var sparks = homeworld.GetProperty("sparks_base").GetInt32()
            + (sparksRoll!.Value >= homeworld.GetProperty("sparks_threshold").GetInt32() ? 1 : 0)
            + (omen.TryGetProperty("sparks_delta", out var sd) ? sd.GetInt32() : 0);
        sparks = Math.Max(0, sparks);

        var snapshot = new MemberSnapshot
        {
            Name = name,
            HomeworldId = homeworldId,
            CareerId = careerId,
            Characteristics = characteristics,
            Skills = skills,
            Talents = talents,
            Traits = traits,
            Gear = gear,
            MaxWounds = wounds,
            Wounds = wounds,
            Corruption = omen.TryGetProperty("corruption", out var corr) ? corr.GetInt32() : 0,
            Insanity = omen.TryGetProperty("insanity", out var ins) ? ins.GetInt32() : 0,
            FatePoints = sparks,
            Xp = career.GetProperty("starting_xp").GetInt32(),
            Psychic = career.GetProperty("psychic").GetBoolean(),
            XpTotal = career.GetProperty("starting_xp").GetInt32(),
            XpSpent = 0,
            CareerRank = rules.GetProperty("starting_rank").GetInt32(),
            CareerRankTitle = career.GetProperty("rank_1_title").GetString()!,
            ChannelRating = career.GetProperty("channel_rating").GetInt32(),
            FateMax = sparks,
            FateCurrent = sparks,
            Inventory = [.. gear],
            EquippedGear = [.. gear],
            EquippedArmour = [.. equippedArmour],
            EquippedWeapon = equippedWeapon,
            ConsumableUses = consumableUses,
            ArmourRating = armourBody,
            ArmourByLocation = armourBody > 0 ? new Dictionary<string, int> { ["body"] = armourBody } : [],
            Influence = rules.GetProperty("starting_influence").GetInt32(),
        };

        var summary = new Dictionary<string, object?>
        {
            ["name"] = name,
            ["homeworld_id"] = homeworldId,
            ["background_id"] = backgroundId,
            ["career_id"] = careerId,
            ["stat_mode"] = statMode,
            ["talent_choice"] = talentChoice,
            ["skill_choice"] = skillChoice,
            ["wounds_roll"] = woundsRoll.Value,
            ["sparks_roll"] = sparksRoll.Value,
            ["omen_roll"] = omenRoll.Value,
            ["omen_id"] = omen.GetProperty("id").GetString(),
            ["omen_name"] = omen.GetProperty("name").GetString(),
            ["starting_seals"] = background.GetProperty("starting_seals").GetInt32(),
            ["starting_xp"] = career.GetProperty("starting_xp").GetInt32(),
            ["rank_1_title"] = career.GetProperty("rank_1_title").GetString(),
            ["reroll_lowest"] = statMode == "rolled" && rerollLowest,
            ["rerolled_characteristic"] = rolled is null ? null : rolled["rerolled_characteristic"],
            ["base_rolls"] = rolled is null ? new Dictionary<string, int>() : rolled["base_rolls"],
            ["point_buy_allocations"] = bought is null ? new Dictionary<string, int>() : bought["allocations"],
            ["characteristics"] = characteristics,
            ["seed"] = seed,
        };
        return new CharGenResult { Member = snapshot, Summary = summary };
    }

    public static CharGenResult GenerateRandomAcolyte(CharGenCatalog data, string name, int seed)
    {
        var catalog = Catalog(data);
        Require(!string.IsNullOrWhiteSpace(name), "invalid_name", "name is required");
        var rules = Rules(catalog);
        var state = SeedState(seed, name, catalog);
        var homeworlds = SortedById(catalog.Root.GetProperty("homeworlds"));
        var backgrounds = SortedById(catalog.Root.GetProperty("backgrounds"));
        var careers = SortedById(catalog.Root.GetProperty("careers"));
        state = LcgNext(state, catalog);
        var homeworld = homeworlds[(int)(state % (uint)homeworlds.Count)];
        state = LcgNext(state, catalog);
        var background = backgrounds[(int)(state % (uint)backgrounds.Count)];
        state = LcgNext(state, catalog);
        var career = careers[(int)(state % (uint)careers.Count)];

        var dice = new List<int>();
        var needed = rules.GetProperty("rolled_dice_count").GetInt32()
            * catalog.Root.GetProperty("characteristic_ids").GetArrayLength();
        for (var i = 0; i < needed; i++)
        {
            int face;
            (state, face) = D10(state, catalog);
            dice.Add(face);
        }

        var talentOptions = StrListOrEmpty(background, "talent_options");
        var skillOptions = StrListOrEmpty(background, "skill_options");
        state = LcgNext(state, catalog);
        var talentChoice = talentOptions[(int)(state % (uint)talentOptions.Count)];
        state = LcgNext(state, catalog);
        var skillChoice = skillOptions[(int)(state % (uint)skillOptions.Count)];
        int woundsRoll, sparksRoll, omenRoll;
        (state, woundsRoll) = Die(state, rules.GetProperty("wounds_die_sides").GetInt32(), catalog);
        (state, sparksRoll) = Die(state, rules.GetProperty("sparks_die_sides").GetInt32(), catalog);
        (state, omenRoll) = Die(state, rules.GetProperty("omen_die_sides").GetInt32(), catalog);

        var result = BuildCharacter(
            catalog, name, homeworld.GetProperty("id").GetString()!, background.GetProperty("id").GetString()!,
            career.GetProperty("id").GetString()!, "rolled", dice: dice, talentChoice: talentChoice,
            skillChoice: skillChoice, woundsRoll: woundsRoll, sparksRoll: sparksRoll, omenRoll: omenRoll);
        result.Summary["seed"] = seed;
        result.Summary["dice"] = dice;
        return result;
    }
}

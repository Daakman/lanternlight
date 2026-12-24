using System.Text.Json;

namespace Lanternfall.Core;

/// <summary>Result of one hit (Phase 1.1): damage past remaining wounds spills
/// into the separate critical-damage pool instead of killing outright.</summary>
public sealed record DamageOutcome(
    int WoundsLost,
    int CriticalGained,
    int CriticalDamage, // new total in the critical pool
    bool Incapacitated,
    bool Dead);

/// <summary>One Mental Fracture disorder and its current severity.</summary>
public sealed class DisorderState
{
    public required string Id { get; set; }
    public string Severity { get; set; } = "minor";
}

/// <summary>Character generation and state. Data-driven: everything comes from
/// data/*.json. Ported from prototype/character.py.</summary>
public sealed class Character
{
    public required string Name { get; init; }
    public required string HomeworldId { get; init; }
    public required string CareerId { get; init; }
    public required Dictionary<string, int> Characteristics { get; init; } // id -> percentage
    public required Dictionary<string, int> Skills { get; init; }          // id -> bonus (multiple of 10)
    public List<string> Talents { get; init; } = [];
    public List<string> Traits { get; init; } = [];
    public List<string> Gear { get; init; } = [];
    public int MaxWounds { get; set; } = 1;
    public int Wounds { get; set; } = 1;
    public int CriticalDamage { get; set; } // Phase 1.1 pool; >= MaxCriticalDamage = dead
    public int MaxCriticalDamage { get; set; } = 10;
    public int Corruption { get; set; }
    public int Insanity { get; set; }
    public int Xp { get; set; }
    public int ArmourRating { get; set; }
    // Optional per-location armour (location -> rating); a location absent
    // here falls back to ArmourRating when a hit lands on it.
    public Dictionary<string, int> ArmourByLocation { get; init; } = [];
    public bool Psychic { get; set; }
    public Dictionary<string, int> CharacteristicAdvances { get; init; } = [];
    public Dictionary<string, int> SkillAdvances { get; init; } = [];
    public Dictionary<string, string> CharacteristicIdByName { get; init; } = [];
    public int XpTotal { get; set; }
    public int XpSpent { get; set; }
    public int CareerRank { get; set; } = 1;
    public string CareerRankTitle { get; set; } = "";
    public Dictionary<string, int> SkillTiers { get; init; } = [];
    public Dictionary<string, int> TalentCounts { get; init; } = [];
    public List<string> Blights { get; init; } = [];
    public List<DisorderState> Disorders { get; init; } = [];
    public bool LostToHollow { get; set; }
    public bool MindShattered { get; set; }
    public int ChannelRating { get; set; }
    public List<string> KnownPowers { get; init; } = [];
    public List<string> SustainedPowers { get; init; } = [];
    public int FateMax { get; set; } = 2;
    public int FateCurrent { get; set; } = 2;
    public int Fatigue { get; set; }
    public Dictionary<string, int> Conditions { get; set; } = [];
    public List<string> Inventory { get; set; } = [];
    public List<string> EquippedArmour { get; set; } = [];
    public List<string> EquippedGear { get; set; } = [];
    public int Crowns { get; set; }
    public Dictionary<string, int> ConsumableUses { get; set; } = [];
    public int Influence { get; set; } = 25;

    public int XpAvailable => Math.Max(0, XpTotal - XpSpent);

    public bool Dead => CriticalDamage >= MaxCriticalDamage;
    public bool Incapacitated => Wounds <= 0 || Dead;

    /// <summary>Phase 1.1 simple effects (full crit tables are Phase 4).</summary>
    public string Condition => Dead ? "dead"
        : Wounds <= 0 ? "down"
        : CriticalDamage >= 5 ? "severely wounded"
        : CriticalDamage > 0 || Wounds < MaxWounds ? "wounded"
        : "unhurt";

    public int Bonus(string characteristicId) => Dice.CharacteristicBonus(Characteristics[characteristicId]);

    public TestResult SkillTest(GameData data, IRng rng, string skillId, string difficulty = "normal", int modifiers = 0, bool assisted = false)
    {
        var skill = GameData.ById(data["skills"].GetProperty("skills"), skillId, "skill");
        var target = Characteristics[skill.GetProperty("characteristic").GetString()!]
                   + Skills.GetValueOrDefault(skillId)
                   - data.DifficultyPenalty(difficulty)
                   + modifiers
                   + (assisted ? 10 : 0);
        return Dice.RollTest(rng, target);
    }

    /// <summary>Applies post-armour damage. Damage up to remaining wounds reduces
    /// wounds; any excess fills the critical-damage pool (capped).</summary>
    public DamageOutcome TakeDamage(int amount)
    {
        if (amount <= 0)
            return new DamageOutcome(0, 0, CriticalDamage, Incapacitated, Dead);
        var woundsLost = Math.Min(amount, Math.Max(Wounds, 0));
        var excess = amount - woundsLost;
        Wounds = Math.Max(0, Wounds - woundsLost);
        var gained = Math.Min(excess, Math.Max(MaxCriticalDamage - CriticalDamage, 0));
        CriticalDamage += gained;
        return new DamageOutcome(woundsLost, gained, CriticalDamage, Incapacitated, Dead);
    }

    public override string ToString()
    {
        var stats = string.Join(" ", Characteristics.Select(kv => $"{kv.Key.ToUpperInvariant()} {kv.Value}"));
        return $"{Name} \u2014 {CareerId} ({HomeworldId}) | {stats} | " +
               $"Wounds {Math.Max(Wounds, 0)}/{MaxWounds} | Crit {CriticalDamage}/{MaxCriticalDamage} ({Condition}) | " +
               $"Fate {FateCurrent}/{FateMax} | Corruption {Corruption} | Insanity {Insanity}";
    }

    /// <summary>Phase 1.1 wounds-buffer: base + toughness bonus + dice + modifier.
    /// Roughly 8-16 at creation instead of a d5-only 1-7 model.</summary>
    public static int StartingWounds(GameData data, IRng rng, int toughnessValue, int modifier = 0)
    {
        var cfg = data["combat"].GetProperty("starting_wounds");
        var total = cfg.GetProperty("base").GetInt32()
                  + cfg.GetProperty("per_toughness_bonus").GetInt32() * Dice.CharacteristicBonus(toughnessValue);
        for (var i = 0; i < JsonHelpers.IntOr(cfg, "die_count", 1); i++)
            total += Dice.RollDie(rng, cfg.GetProperty("die_sides").GetInt32());
        return Math.Max(JsonHelpers.IntOr(cfg, "modifier_floor", 1), total + modifier);
    }

    /// <summary>Six +5s: two each to the two most-modified characteristics, one
    /// each to the next two. Deterministic and sensible for demos/tests.</summary>
    public static List<string> DefaultAllocation(GameData data, JsonElement homeworld, JsonElement career)
    {
        var totals = new Dictionary<string, int>();
        foreach (var src in new[] { homeworld, career })
            foreach (var (cid, mod) in JsonHelpers.IntMap(src, "characteristic_modifiers"))
                totals[cid] = totals.GetValueOrDefault(cid) + mod;

        var valid = new HashSet<string>(data["characteristics"].GetProperty("characteristics").EnumerateArray()
            .Select(c => c.GetProperty("id").GetString()!));
        // OrderByDescending is stable, preserving JSON order for ties.
        var ranked = totals.Where(kv => valid.Contains(kv.Key))
                           .OrderByDescending(kv => kv.Value)
                           .Select(kv => kv.Key).ToList();
        foreach (var cid in new[] { "ws", "bs", "agil", "per", "wp", "fel", "str", "tgh", "int" })
            if (!ranked.Contains(cid))
                ranked.Add(cid);

        var allocation = new List<string>();
        foreach (var cid in ranked.Take(2)) { allocation.Add(cid); allocation.Add(cid); }
        allocation.AddRange(ranked.Skip(2).Take(2));
        return allocation.Take(6).ToList();
    }

    public static Character GenerateCharacter(GameData data, IRng rng, string name, string homeworldId, string careerId,
        IReadOnlyList<string>? allocations = null)
    {
        var homeworld = GameData.ById(data["homeworlds"].GetProperty("homeworlds"), homeworldId, "homeworld");
        var career = GameData.ById(data["careers"].GetProperty("careers"), careerId, "career");
        var charsData = data["characteristics"];
        allocations ??= DefaultAllocation(data, homeworld, career);
        if (allocations.Count != charsData.GetProperty("allocation_points").GetInt32())
            throw new ArgumentException($"need exactly {charsData.GetProperty("allocation_points").GetInt32()} allocations");
        foreach (var group in allocations.GroupBy(cid => cid))
            if (group.Count() * charsData.GetProperty("allocation_step").GetInt32()
                > charsData.GetProperty("max_allocation_per_characteristic").GetInt32())
                throw new ArgumentException($"too many allocations to {group.Key} (max +{charsData.GetProperty("max_allocation_per_characteristic").GetInt32()})");

        var chars = charsData.GetProperty("characteristics").EnumerateArray()
            .ToDictionary(c => c.GetProperty("id").GetString()!, _ => charsData.GetProperty("base_value").GetInt32());
        foreach (var src in new[] { homeworld, career })
            foreach (var (cid, mod) in JsonHelpers.IntMap(src, "characteristic_modifiers"))
                chars[cid] += mod;
        foreach (var cid in allocations)
            chars[cid] += charsData.GetProperty("allocation_step").GetInt32();

        var skills = JsonHelpers.IntMap(homeworld, "starting_skills");
        foreach (var (skillId, bonus) in JsonHelpers.IntMap(career, "starting_skills"))
            skills[skillId] = Math.Max(skills.GetValueOrDefault(skillId), bonus);

        var maxWounds = StartingWounds(data, rng, chars["tgh"], JsonHelpers.IntOr(homeworld, "wounds_modifier", 0));
        var armourRatings = data["weapons"].GetProperty("armour_ratings");
        var armour = JsonHelpers.StringList(career, "starting_gear")
            .Select(item => armourRatings.TryGetProperty(item, out var r) ? r.GetProperty("rating").GetInt32() : 0)
            .DefaultIfEmpty(0).Max();

        var character = new Character
        {
            Name = name, HomeworldId = homeworldId, CareerId = careerId,
            Characteristics = chars, Skills = skills,
            Talents = JsonHelpers.StringList(career, "starting_talents").Distinct().ToList(),
            Traits = JsonHelpers.StringList(homeworld, "traits"),
            Gear = JsonHelpers.StringList(career, "starting_gear"),
            MaxWounds = maxWounds, Wounds = maxWounds,
            MaxCriticalDamage = data["combat"].GetProperty("critical_damage").GetProperty("max").GetInt32(),
            FateMax = JsonHelpers.IntOr(data["fate"], "starting_fate_max", 2),
            FateCurrent = JsonHelpers.IntOr(data["fate"], "starting_fate_max", 2),
            ArmourRating = armour, Psychic = JsonHelpers.BoolOr(career, "psychic", false),
            CharacteristicIdByName = charsData.GetProperty("characteristics").EnumerateArray()
                .ToDictionary(c => c.GetProperty("abbr").GetString()!, c => c.GetProperty("id").GetString()!),
        };
        Progression.EnsureProgressionState(character, data);
        Lanternfall.Core.Corruption.EnsureAfflictionState(character);
        Powers.EnsurePowersState(character);
        Fate.EnsureFateState(character, data);
        Lanternfall.Core.Conditions.EnsureConditionState(character);
        Equipment.EnsureEquipmentState(character);
        Investigation.EnsureInvestigationState(character, data);
        return character;
    }

    /// <summary>JSON-serialisable snapshot for save/load (Phase 2 port).</summary>
    public Dictionary<string, object> ToDictionary() => new()
    {
        ["name"] = Name, ["homeworld_id"] = HomeworldId, ["career_id"] = CareerId,
        ["characteristics"] = new Dictionary<string, int>(Characteristics),
        ["skills"] = new Dictionary<string, int>(Skills),
        ["talents"] = Talents.ToList(), ["traits"] = Traits.ToList(), ["gear"] = Gear.ToList(),
        ["max_wounds"] = MaxWounds, ["wounds"] = Wounds,
        ["critical_damage"] = CriticalDamage, ["max_critical_damage"] = MaxCriticalDamage,
        ["corruption"] = Corruption, ["insanity"] = Insanity,
        ["xp"] = Xp,
        ["armour_rating"] = ArmourRating,
        ["armour_by_location"] = new Dictionary<string, int>(ArmourByLocation), ["psychic"] = Psychic,
        ["characteristic_advances"] = new Dictionary<string, int>(CharacteristicAdvances),
        ["skill_advances"] = new Dictionary<string, int>(SkillAdvances),
        ["xp_total"] = XpTotal, ["xp_spent"] = XpSpent,
        ["career_rank"] = CareerRank, ["career_rank_title"] = CareerRankTitle,
        ["skill_tiers"] = new Dictionary<string, int>(SkillTiers),
        ["talent_counts"] = new Dictionary<string, int>(TalentCounts),
        ["blights"] = Blights.ToList(),
        ["disorders"] = Disorders.Select(d => new Dictionary<string, string> { ["id"] = d.Id, ["severity"] = d.Severity }).ToList(),
        ["lost_to_hollow"] = LostToHollow,
        ["mind_shattered"] = MindShattered,
        ["channel_rating"] = ChannelRating,
        ["known_powers"] = KnownPowers.ToList(),
        ["sustained_powers"] = SustainedPowers.ToList(),
        ["fate_max"] = FateMax,
        ["fate_current"] = FateCurrent,
        ["fatigue"] = Fatigue,
        ["conditions"] = new Dictionary<string, int>(Conditions),
        ["inventory"] = Inventory.ToList(),
        ["equipped_armour"] = EquippedArmour.ToList(),
        ["equipped_gear"] = EquippedGear.ToList(),
        ["crowns"] = Crowns,
        ["consumable_uses"] = new Dictionary<string, int>(ConsumableUses),
        ["influence"] = Influence,
    };

    /// <summary>Save-file counterpart of <see cref="ToDictionary"/>, reading
    /// the JSON shape written by <c>AdventureEngine.Save</c>.</summary>
    public static Character FromJsonElement(GameData data, JsonElement payload)
    {
        var character = new Character
        {
            Name = payload.GetProperty("name").GetString()!,
            HomeworldId = payload.GetProperty("homeworld_id").GetString()!,
            CareerId = payload.GetProperty("career_id").GetString()!,
            Characteristics = IntMap(payload.GetProperty("characteristics")),
            Skills = IntMap(payload.GetProperty("skills")),
            Talents = StringList(payload.GetProperty("talents")),
            Traits = StringList(payload.GetProperty("traits")),
            Gear = StringList(payload.GetProperty("gear")),
            MaxWounds = payload.GetProperty("max_wounds").GetInt32(),
            Wounds = payload.GetProperty("wounds").GetInt32(),
            CriticalDamage = payload.GetProperty("critical_damage").GetInt32(),
            MaxCriticalDamage = payload.GetProperty("max_critical_damage").GetInt32(),
            Corruption = payload.GetProperty("corruption").GetInt32(),
            Insanity = payload.GetProperty("insanity").GetInt32(),
            Xp = payload.GetProperty("xp").GetInt32(),
            ArmourRating = payload.GetProperty("armour_rating").GetInt32(),
            ArmourByLocation = payload.TryGetProperty("armour_by_location", out var byLocation)
                && byLocation.ValueKind == JsonValueKind.Object ? IntMap(byLocation) : [],
            Psychic = payload.GetProperty("psychic").GetBoolean(),
            CharacteristicAdvances = IntMap(payload.GetProperty("characteristic_advances")),
            SkillAdvances = IntMap(payload.GetProperty("skill_advances")),
            CharacteristicIdByName = data["characteristics"].GetProperty("characteristics").EnumerateArray()
                .ToDictionary(c => c.GetProperty("abbr").GetString()!, c => c.GetProperty("id").GetString()!),
            XpTotal = JsonHelpers.IntOr(payload, "xp_total", 0),
            XpSpent = JsonHelpers.IntOr(payload, "xp_spent", 0),
            CareerRank = JsonHelpers.IntOr(payload, "career_rank", 1),
            CareerRankTitle = payload.TryGetProperty("career_rank_title", out var title) ? title.GetString() ?? "" : "",
            SkillTiers = payload.TryGetProperty("skill_tiers", out var tiers) ? IntMap(tiers) : [],
            TalentCounts = payload.TryGetProperty("talent_counts", out var counts) ? IntMap(counts) : [],
            Blights = payload.TryGetProperty("blights", out var blights) ? StringList(blights) : [],
            Disorders = payload.TryGetProperty("disorders", out var disorders) ? ReadDisorders(disorders) : [],
            LostToHollow = JsonHelpers.BoolOr(payload, "lost_to_hollow", false),
            MindShattered = JsonHelpers.BoolOr(payload, "mind_shattered", false),
            ChannelRating = JsonHelpers.IntOr(payload, "channel_rating", 0),
            KnownPowers = payload.TryGetProperty("known_powers", out var knownPowers) ? StringList(knownPowers) : [],
            SustainedPowers = payload.TryGetProperty("sustained_powers", out var sustainedPowers) ? StringList(sustainedPowers) : [],
            FateMax = ReadFate(payload).FateMax,
            FateCurrent = ReadFate(payload).FateCurrent,
            Fatigue = JsonHelpers.IntOr(payload, "fatigue", 0),
            Conditions = payload.TryGetProperty("conditions", out var conditions) ? IntMap(conditions) : [],
            Inventory = payload.TryGetProperty("inventory", out var inventory) ? StringList(inventory) : [],
            EquippedArmour = payload.TryGetProperty("equipped_armour", out var equippedArmour) ? StringList(equippedArmour) : [],
            EquippedGear = payload.TryGetProperty("equipped_gear", out var equippedGear) ? StringList(equippedGear) : [],
            Crowns = JsonHelpers.IntOr(payload, "crowns", 0),
            ConsumableUses = payload.TryGetProperty("consumable_uses", out var consumableUses) ? IntMap(consumableUses) : [],
            Influence = JsonHelpers.IntOr(payload, "influence", 25),
        };
        Progression.EnsureProgressionState(character, data);
        Lanternfall.Core.Corruption.EnsureAfflictionState(character);
        Powers.EnsurePowersState(character);
        Fate.EnsureFateState(character, data);
        Lanternfall.Core.Conditions.EnsureConditionState(character);
        Equipment.EnsureEquipmentState(character);
        Investigation.EnsureInvestigationState(character, data);
        return character;
    }

    private static List<DisorderState> ReadDisorders(JsonElement array)
    {
        var result = new List<DisorderState>();
        foreach (var item in array.EnumerateArray())
        {
            if (item.ValueKind == JsonValueKind.String)
                result.Add(new DisorderState { Id = item.GetString()!, Severity = "minor" });
            else
                result.Add(new DisorderState
                {
                    Id = item.GetProperty("id").GetString()!,
                    Severity = item.TryGetProperty("severity", out var sev) ? sev.GetString() ?? "minor" : "minor",
                });
        }
        return result;
    }

    private static Dictionary<string, int> IntMap(JsonElement map) =>
        map.EnumerateObject().ToDictionary(p => p.Name, p => p.Value.GetInt32());

    private static List<string> StringList(JsonElement array) =>
        array.EnumerateArray().Select(v => v.GetString()!).ToList();

    public static Character FromDictionary(GameData data, Dictionary<string, object> payload)
    {
        static Dictionary<string, int> IntMap(object value) =>
            ((IEnumerable<KeyValuePair<string, int>>)value).ToDictionary(kv => kv.Key, kv => kv.Value);
        static List<string> StrList(object value) => ((IEnumerable<string>)value).ToList();
        int IntOr(string key, int fallback) => payload.TryGetValue(key, out var value) ? Convert.ToInt32(value) : fallback;
        string StrOr(string key, string fallback) => payload.TryGetValue(key, out var value) ? (string)value : fallback;
        Dictionary<string, int> MapOr(string key) =>
            payload.TryGetValue(key, out var value) ? IntMap(value) : [];
        var character = new Character
        {
            Name = (string)payload["name"], HomeworldId = (string)payload["homeworld_id"], CareerId = (string)payload["career_id"],
            Characteristics = IntMap(payload["characteristics"]), Skills = IntMap(payload["skills"]),
            Talents = StrList(payload["talents"]), Traits = StrList(payload["traits"]), Gear = StrList(payload["gear"]),
            MaxWounds = (int)payload["max_wounds"], Wounds = (int)payload["wounds"],
            CriticalDamage = (int)payload["critical_damage"], MaxCriticalDamage = (int)payload["max_critical_damage"],
            Corruption = (int)payload["corruption"], Insanity = (int)payload["insanity"],
            Xp = (int)payload["xp"],
            ArmourRating = (int)payload["armour_rating"],
            ArmourByLocation = payload.TryGetValue("armour_by_location", out var byLocationValue)
                ? IntMap((IEnumerable<KeyValuePair<string, int>>)byLocationValue) : [],
            Psychic = (bool)payload["psychic"],
            CharacteristicAdvances = IntMap(payload["characteristic_advances"]),
            SkillAdvances = IntMap(payload["skill_advances"]),
            CharacteristicIdByName = data["characteristics"].GetProperty("characteristics").EnumerateArray()
                .ToDictionary(c => c.GetProperty("abbr").GetString()!, c => c.GetProperty("id").GetString()!),
            XpTotal = IntOr("xp_total", 0), XpSpent = IntOr("xp_spent", 0),
            CareerRank = IntOr("career_rank", 1), CareerRankTitle = StrOr("career_rank_title", ""),
            SkillTiers = MapOr("skill_tiers"), TalentCounts = MapOr("talent_counts"),
            Blights = payload.TryGetValue("blights", out var blightVal) ? StrList(blightVal) : [],
            Disorders = payload.TryGetValue("disorders", out var disorderVal) ? DictDisorders(disorderVal) : [],
            LostToHollow = payload.TryGetValue("lost_to_hollow", out var lost) && Convert.ToBoolean(lost),
            MindShattered = payload.TryGetValue("mind_shattered", out var shattered) && Convert.ToBoolean(shattered),
            ChannelRating = IntOr("channel_rating", 0),
            KnownPowers = payload.TryGetValue("known_powers", out var knownPowers) ? StrList(knownPowers) : [],
            SustainedPowers = payload.TryGetValue("sustained_powers", out var sustainedPowers) ? StrList(sustainedPowers) : [],
            FateMax = ReadFate(payload).FateMax,
            FateCurrent = ReadFate(payload).FateCurrent,
            Fatigue = IntOr("fatigue", 0),
            Conditions = MapOr("conditions"),
            Inventory = payload.TryGetValue("inventory", out var inventory) ? StrList(inventory) : [],
            EquippedArmour = payload.TryGetValue("equipped_armour", out var equippedArmour) ? StrList(equippedArmour) : [],
            EquippedGear = payload.TryGetValue("equipped_gear", out var equippedGear) ? StrList(equippedGear) : [],
            Crowns = IntOr("crowns", 0),
            ConsumableUses = MapOr("consumable_uses"),
            Influence = IntOr("influence", 25),
        };
        Progression.EnsureProgressionState(character, data);
        Lanternfall.Core.Corruption.EnsureAfflictionState(character);
        Powers.EnsurePowersState(character);
        Fate.EnsureFateState(character, data);
        Lanternfall.Core.Conditions.EnsureConditionState(character);
        Equipment.EnsureEquipmentState(character);
        Investigation.EnsureInvestigationState(character, data);
        return character;
    }

    /// <summary>Reads Lantern-Sparks from a serialized character. Older payloads
    /// that only have <c>fate_points</c> hydrate both current and max from that
    /// legacy pool. New payloads use <c>fate_current</c> / <c>fate_max</c>.</summary>
    public static (int FateMax, int FateCurrent) ReadFate(JsonElement payload, int defaultMax = 2)
    {
        var hasMax = payload.TryGetProperty("fate_max", out var maxEl) && maxEl.ValueKind == JsonValueKind.Number;
        var hasCurrent = payload.TryGetProperty("fate_current", out var curEl) && curEl.ValueKind == JsonValueKind.Number;
        var hasLegacy = payload.TryGetProperty("fate_points", out var legEl) && legEl.ValueKind == JsonValueKind.Number;
        return ResolveFate(hasMax, hasMax ? maxEl.GetInt32() : 0, hasCurrent, hasCurrent ? curEl.GetInt32() : 0,
            hasLegacy, hasLegacy ? legEl.GetInt32() : 0, defaultMax);
    }

    public static (int FateMax, int FateCurrent) ReadFate(IDictionary<string, object?> payload, int defaultMax = 2)
    {
        var hasMax = payload.TryGetValue("fate_max", out var maxVal) && maxVal is not null;
        var hasCurrent = payload.TryGetValue("fate_current", out var curVal) && curVal is not null;
        var hasLegacy = payload.TryGetValue("fate_points", out var legVal) && legVal is not null;
        return ResolveFate(hasMax, hasMax ? SaveLoad.Int(payload, "fate_max", 0) : 0,
            hasCurrent, hasCurrent ? SaveLoad.Int(payload, "fate_current", 0) : 0,
            hasLegacy, hasLegacy ? SaveLoad.Int(payload, "fate_points", 0) : 0, defaultMax);
    }

    public static (int FateMax, int FateCurrent) ReadFate(Dictionary<string, object> payload, int defaultMax = 2)
    {
        IDictionary<string, object?> mapped = payload.ToDictionary(p => p.Key, p => (object?)p.Value);
        return ReadFate(mapped, defaultMax);
    }

    static (int FateMax, int FateCurrent) ResolveFate(bool hasMax, int fateMax, bool hasCurrent, int fateCurrent,
        bool hasLegacy, int fatePoints, int defaultMax)
    {
        if (!hasMax)
            fateMax = !hasCurrent && hasLegacy ? fatePoints : defaultMax;
        if (!hasCurrent)
            fateCurrent = hasMax ? fateMax : hasLegacy ? fatePoints : defaultMax;
        return (Math.Max(0, fateMax), Math.Max(0, fateCurrent));
    }

    private static List<DisorderState> DictDisorders(object value)
    {
        var result = new List<DisorderState>();
        if (value is IEnumerable<DisorderState> states)
            return states.Select(s => new DisorderState { Id = s.Id, Severity = s.Severity }).ToList();
        if (value is IEnumerable<Dictionary<string, string>> maps)
        {
            foreach (var map in maps)
                result.Add(new DisorderState { Id = map["id"], Severity = map.GetValueOrDefault("severity", "minor") });
            return result;
        }
        foreach (var item in (IEnumerable<object>)value)
        {
            if (item is DisorderState state)
                result.Add(state);
            else if (item is Dictionary<string, string> map)
                result.Add(new DisorderState { Id = map["id"], Severity = map.GetValueOrDefault("severity", "minor") });
            else if (item is string id)
                result.Add(new DisorderState { Id = id, Severity = "minor" });
        }
        return result;
    }
}

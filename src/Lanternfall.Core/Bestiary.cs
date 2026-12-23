using System.Text.Json;
using System.Text.RegularExpressions;

namespace Lanternfall.Core;

public sealed class BestiaryException : InvalidOperationException
{
    public string Code { get; }
    public BestiaryException(string code, string message) : base(message) => Code = code;
}

public sealed class AdversaryWeapon
{
    public string Name { get; set; } = "";
    public string Damage { get; set; } = "";
    public int Penetration { get; set; }
    public string DamageType { get; set; } = "";
    public string RangeBand { get; set; } = "";
    public List<string> Traits { get; set; } = [];
}

public sealed class AdversaryTemplate
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Faction { get; set; } = "";
    public string ThreatTier { get; set; } = "";
    public int ThreatRating { get; set; }
    public Dictionary<string, int> Characteristics { get; set; } = [];
    public int Wounds { get; set; }
    public Dictionary<string, int> ArmourByLocation { get; set; } = [];
    public List<AdversaryWeapon> Weapons { get; set; } = [];
    public int FearRating { get; set; }
    public int? SwarmMagnitude { get; set; }
    public List<string> Traits { get; set; } = [];
    public string AiRole { get; set; } = "";
    public List<string> LootTags { get; set; } = [];
    public string Description { get; set; } = "";
}

public sealed class AdversaryInstance
{
    public string InstanceId { get; set; } = "";
    public string TemplateId { get; set; } = "";
    public string Name { get; set; } = "";
    public string Faction { get; set; } = "";
    public string ThreatTier { get; set; } = "";
    public int ThreatRating { get; set; }
    public Dictionary<string, int> Characteristics { get; set; } = [];
    public int MaxWounds { get; set; }
    public int CurrentWounds { get; set; }
    public Dictionary<string, int> ArmourByLocation { get; set; } = [];
    public List<AdversaryWeapon> Weapons { get; set; } = [];
    public int FearRating { get; set; }
    public int? StartingMagnitude { get; set; }
    public int? CurrentMagnitude { get; set; }
    public int Fatigue { get; set; }
    public bool Broken { get; set; }
    public string AiRole { get; set; } = "";
    public List<string> Traits { get; set; } = [];
    public List<string> LootTags { get; set; } = [];
}

public sealed record EncounterEvaluation(
    int TotalThreat,
    double BudgetRatio,
    int BudgetRatioMilli,
    string DifficultyBand,
    int MaxFearRating,
    IReadOnlyDictionary<string, int> RoleCounts,
    bool HasSwarm,
    int StandardBudget);

public sealed record BuiltEncounter(
    string Faction,
    int Budget,
    int Seed,
    IReadOnlyList<string> AdversaryIds,
    int TotalThreat,
    int RemainingBudget);

public sealed record SwarmDamageResult(
    int Magnitude,
    int MagnitudeLost,
    string SizeTier,
    int BonusDamage,
    int HealthPercent,
    bool Broken,
    bool Dispersed);

/// <summary>Grimdark bestiary, encounter threat budgets, swarms, and tactical AI intent.
/// Ported from prototype/bestiary.py. Loads data/bestiary.json on its own.</summary>
public sealed class BestiaryCatalog
{
    public JsonElement Root { get; }
    public IReadOnlyList<AdversaryTemplate> Adversaries { get; }
    public IReadOnlyList<string> FactionIds { get; }
    public IReadOnlyList<string> ThreatTiers { get; }
    public IReadOnlyList<string> AiRoles { get; }
    public IReadOnlyList<string> CharacteristicIds { get; }
    public IReadOnlyList<string> ArmourLocations { get; }
    public IReadOnlyList<string> DamageTypes { get; }
    public IReadOnlyList<string> RangeBands { get; }
    public IReadOnlyList<string> DistanceBands { get; }

    public BestiaryCatalog(JsonElement root, IReadOnlyList<AdversaryTemplate> adversaries)
    {
        Root = root;
        Adversaries = adversaries;
        FactionIds = root.GetProperty("factions").EnumerateArray().Select(f => f.GetProperty("id").GetString()!).ToList();
        ThreatTiers = StringList(root, "threat_tiers");
        AiRoles = StringList(root, "ai_roles");
        CharacteristicIds = StringList(root, "characteristic_ids");
        ArmourLocations = StringList(root, "armour_locations");
        DamageTypes = StringList(root, "damage_types");
        RangeBands = StringList(root, "range_bands");
        DistanceBands = StringList(root, "distance_bands");
    }

    private static List<string> StringList(JsonElement root, string key) =>
        root.GetProperty(key).EnumerateArray().Select(v => v.GetString()!).ToList();
}

public static class Bestiary
{
    private static readonly Regex DamageRe = new(@"^(\d+)d(\d+)([+-]\d+)?$", RegexOptions.Compiled);

    public static string DefaultDataDir()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            var candidate = Path.Combine(dir.FullName, "data", "bestiary.json");
            if (File.Exists(candidate))
                return Path.Combine(dir.FullName, "data");
            dir = dir.Parent;
        }
        throw new FileNotFoundException("could not locate data/bestiary.json from " + AppContext.BaseDirectory);
    }

    public static BestiaryCatalog LoadBestiary(string? path = null)
    {
        var target = path ?? Path.Combine(DefaultDataDir(), "bestiary.json");
        using var doc = JsonDocument.Parse(File.ReadAllText(target));
        var root = doc.RootElement.Clone();
        return ValidateBestiary(root);
    }

    public static BestiaryCatalog ValidateBestiary(JsonElement payload)
    {
        Require(payload.ValueKind == JsonValueKind.Object, "invalid_payload", "bestiary.json must be an object");
        Require(payload.TryGetProperty("factions", out var factions) && factions.ValueKind == JsonValueKind.Array && factions.GetArrayLength() > 0,
            "invalid_factions", "bestiary.json needs factions");
        var factionIds = new List<string>();
        foreach (var faction in factions.EnumerateArray())
        {
            Require(faction.ValueKind == JsonValueKind.Object && faction.TryGetProperty("id", out var idEl) && idEl.ValueKind == JsonValueKind.String,
                "invalid_factions", "each faction needs an id");
            factionIds.Add(faction.GetProperty("id").GetString()!);
        }
        Require(factionIds.Count == factionIds.Distinct().Count(), "duplicate_faction", "faction ids must be unique");

        var tiers = RequireStringList(payload, "threat_tiers", "invalid_tiers", "threat_tiers must be a list");
        var roles = RequireStringList(payload, "ai_roles", "invalid_roles", "ai_roles must be a list");
        var charIds = RequireStringList(payload, "characteristic_ids", "invalid_characteristics", "characteristic_ids must list the nine d100 stats");
        Require(charIds.SequenceEqual(new[] { "ws", "bs", "str", "tgh", "agil", "int", "per", "wp", "fel" }),
            "invalid_characteristics", "characteristic_ids must list the nine d100 stats");
        var locations = RequireStringList(payload, "armour_locations", "invalid_locations", "armour_locations must list all six hit locations");
        Require(locations.SequenceEqual(new[] { "head", "body", "left_arm", "right_arm", "left_leg", "right_leg" }),
            "invalid_locations", "armour_locations must list all six hit locations");
        var damageTypes = RequireStringList(payload, "damage_types", "invalid_damage_types", "damage_types required");
        var rangeBands = RequireStringList(payload, "range_bands", "invalid_range_bands", "range_bands required");

        Require(payload.TryGetProperty("adversaries", out var adversariesEl) && adversariesEl.ValueKind == JsonValueKind.Array && adversariesEl.GetArrayLength() > 0,
            "invalid_adversaries", "adversaries must be a list");

        var seen = new HashSet<string>();
        var factionCounts = factionIds.ToDictionary(id => id, _ => 0);
        var templates = new List<AdversaryTemplate>();
        foreach (var entry in adversariesEl.EnumerateArray())
        {
            Require(entry.ValueKind == JsonValueKind.Object, "invalid_entry", "adversary entries must be objects");
            var entryId = entry.TryGetProperty("id", out var idProp) ? idProp.GetString() : null;
            Require(!string.IsNullOrEmpty(entryId), "missing_id", "adversary id is required");
            Require(seen.Add(entryId!), "duplicate_id", $"duplicate adversary id '{entryId}'");
            Require(entry.TryGetProperty("name", out var nameEl) && nameEl.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(nameEl.GetString()),
                "missing_name", $"{entryId}: name is required");
            var faction = entry.TryGetProperty("faction", out var factionEl) ? factionEl.GetString() : null;
            Require(faction is not null && factionIds.Contains(faction), "invalid_faction", $"{entryId}: unknown faction '{faction}'");
            factionCounts[faction!]++;
            var tier = entry.TryGetProperty("threat_tier", out var tierEl) ? tierEl.GetString() : null;
            Require(tier is not null && tiers.Contains(tier), "invalid_tier", $"{entryId}: unknown threat_tier '{tier}'");
            var rating = RequireInt(entry, "threat_rating", "invalid_threat", $"{entryId}: threat_rating must be an integer");
            Require(rating > 0, "invalid_threat", $"{entryId}: threat_rating must be positive");
            var wounds = RequireInt(entry, "wounds", "invalid_wounds", $"{entryId}: wounds must be an integer");
            Require(wounds > 0, "invalid_wounds", $"{entryId}: wounds must be positive");
            Require(entry.TryGetProperty("characteristics", out var chars) && chars.ValueKind == JsonValueKind.Object,
                "invalid_characteristics", $"{entryId}: characteristics must include all nine stats");
            var charMap = chars.EnumerateObject().ToDictionary(p => p.Name, p => p.Value);
            Require(charMap.Keys.ToHashSet().SetEquals(charIds), "invalid_characteristics", $"{entryId}: characteristics must include all nine stats");
            var characteristics = new Dictionary<string, int>();
            foreach (var cid in charIds)
            {
                Require(charMap[cid].ValueKind == JsonValueKind.Number && charMap[cid].TryGetInt32(out var value) && value > 0,
                    "invalid_characteristics", $"{entryId}: {cid} must be a positive integer");
                characteristics[cid] = charMap[cid].GetInt32();
            }
            Require(entry.TryGetProperty("armour_by_location", out var armour) && armour.ValueKind == JsonValueKind.Object,
                "invalid_armour", $"{entryId}: armour_by_location must include all six locations");
            var armourMap = armour.EnumerateObject().ToDictionary(p => p.Name, p => p.Value);
            Require(armourMap.Keys.ToHashSet().SetEquals(locations), "invalid_armour", $"{entryId}: armour_by_location must include all six locations");
            var armourByLocation = new Dictionary<string, int>();
            foreach (var loc in locations)
            {
                Require(armourMap[loc].ValueKind == JsonValueKind.Number && armourMap[loc].TryGetInt32(out var ap) && ap >= 0,
                    "invalid_armour", $"{entryId}: armour {loc} must be an integer >= 0");
                armourByLocation[loc] = armourMap[loc].GetInt32();
            }
            Require(entry.TryGetProperty("weapons", out var weaponsEl) && weaponsEl.ValueKind == JsonValueKind.Array && weaponsEl.GetArrayLength() > 0,
                "invalid_weapons", $"{entryId}: weapons must be a non-empty list");
            var weapons = new List<AdversaryWeapon>();
            foreach (var weapon in weaponsEl.EnumerateArray())
            {
                Require(weapon.ValueKind == JsonValueKind.Object, "invalid_weapons", $"{entryId}: weapon must be an object");
                foreach (var key in new[] { "name", "damage", "penetration", "damage_type", "range_band", "traits" })
                    Require(weapon.TryGetProperty(key, out _), "invalid_weapons", $"{entryId}: weapon missing {key}");
                var weaponName = weapon.GetProperty("name").GetString();
                Require(!string.IsNullOrWhiteSpace(weaponName), "invalid_weapons", $"{entryId}: weapon name required");
                var damage = weapon.GetProperty("damage").GetString() ?? "";
                Require(DamageRe.IsMatch(damage), "invalid_weapons", $"{entryId}: bad damage expression '{damage}'");
                var pen = RequireInt(weapon, "penetration", "invalid_weapons", $"{entryId}: penetration must be an integer");
                Require(pen >= 0, "invalid_weapons", $"{entryId}: penetration must be >= 0");
                var damageType = weapon.GetProperty("damage_type").GetString();
                Require(damageType is not null && damageTypes.Contains(damageType), "invalid_weapons", $"{entryId}: unknown damage_type '{damageType}'");
                var rangeBand = weapon.GetProperty("range_band").GetString();
                Require(rangeBand is not null && rangeBands.Contains(rangeBand), "invalid_weapons", $"{entryId}: unknown range_band '{rangeBand}'");
                Require(weapon.GetProperty("traits").ValueKind == JsonValueKind.Array, "invalid_weapons", $"{entryId}: weapon traits must be a list");
                weapons.Add(new AdversaryWeapon
                {
                    Name = weaponName!,
                    Damage = damage,
                    Penetration = pen,
                    DamageType = damageType!,
                    RangeBand = rangeBand!,
                    Traits = weapon.GetProperty("traits").EnumerateArray().Select(v => v.GetString()!).ToList(),
                });
            }
            var fear = RequireInt(entry, "fear_rating", "invalid_fear", $"{entryId}: fear_rating must be an integer");
            Require(fear is >= 0 and <= 4, "invalid_fear", $"{entryId}: fear_rating must be 0-4");
            int? swarm = null;
            if (entry.TryGetProperty("swarm_magnitude", out var swarmEl) && swarmEl.ValueKind != JsonValueKind.Null)
            {
                Require(swarmEl.ValueKind == JsonValueKind.Number && swarmEl.TryGetInt32(out var mag) && mag > 0,
                    "invalid_swarm", $"{entryId}: swarm_magnitude must be an integer or null");
                swarm = swarmEl.GetInt32();
            }
            Require(entry.TryGetProperty("traits", out var traitsEl) && traitsEl.ValueKind == JsonValueKind.Array,
                "invalid_traits", $"{entryId}: traits must be a list");
            var role = entry.TryGetProperty("ai_role", out var roleEl) ? roleEl.GetString() : null;
            Require(role is not null && roles.Contains(role), "invalid_role", $"{entryId}: unknown ai_role '{role}'");
            Require(entry.TryGetProperty("loot_tags", out var lootEl) && lootEl.ValueKind == JsonValueKind.Array,
                "invalid_loot", $"{entryId}: loot_tags must be a list");
            Require(entry.TryGetProperty("description", out var descEl) && descEl.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(descEl.GetString()),
                "missing_description", $"{entryId}: description is required");
            templates.Add(new AdversaryTemplate
            {
                Id = entryId!,
                Name = nameEl.GetString()!,
                Faction = faction!,
                ThreatTier = tier!,
                ThreatRating = rating,
                Characteristics = characteristics,
                Wounds = wounds,
                ArmourByLocation = armourByLocation,
                Weapons = weapons,
                FearRating = fear,
                SwarmMagnitude = swarm,
                Traits = traitsEl.EnumerateArray().Select(v => v.GetString()!).ToList(),
                AiRole = role!,
                LootTags = lootEl.EnumerateArray().Select(v => v.GetString()!).ToList(),
                Description = descEl.GetString()!,
            });
        }

        Require(templates.Count == 20, "invalid_count", $"expected 20 adversaries, found {templates.Count}");
        foreach (var (fid, count) in factionCounts)
            Require(count == 5, "invalid_faction_count", $"{fid} must have 5 adversaries, found {count}");
        Require(payload.TryGetProperty("encounter_budget", out var budget) && budget.ValueKind == JsonValueKind.Object,
            "invalid_budget", "encounter_budget is required");
        Require(payload.TryGetProperty("lcg", out var lcg) && lcg.ValueKind == JsonValueKind.Object,
            "invalid_lcg", "lcg constants are required");
        Require(payload.TryGetProperty("swarm", out var swarmRules) && swarmRules.ValueKind == JsonValueKind.Object,
            "invalid_swarm_rules", "swarm rules are required");
        Require(payload.TryGetProperty("ai_intent", out var ai) && ai.ValueKind == JsonValueKind.Object && ai.TryGetProperty("roles", out _),
            "invalid_ai", "ai_intent.roles is required");
        return new BestiaryCatalog(payload, templates);
    }

    public static AdversaryTemplate GetAdversary(string adversaryId, BestiaryCatalog? bestiary = null)
    {
        var catalog = bestiary ?? LoadBestiary();
        foreach (var entry in catalog.Adversaries)
            if (entry.Id == adversaryId)
                return entry;
        throw new BestiaryException("unknown_adversary", $"unknown adversary: '{adversaryId}'");
    }

    public static List<AdversaryTemplate> FilterAdversaries(
        BestiaryCatalog? bestiary = null, string? faction = null, string? tier = null, string? aiRole = null, int? maxThreat = null)
    {
        var catalog = bestiary ?? LoadBestiary();
        var results = new List<AdversaryTemplate>();
        foreach (var entry in catalog.Adversaries)
        {
            if (faction is not null && entry.Faction != faction) continue;
            if (tier is not null && entry.ThreatTier != tier) continue;
            if (aiRole is not null && entry.AiRole != aiRole) continue;
            if (maxThreat is not null && entry.ThreatRating > maxThreat) continue;
            results.Add(entry);
        }
        return results;
    }

    public static int CalculateEncounterBudget(int partySize, int averageRank, string difficulty, BestiaryCatalog? bestiary = null)
    {
        var catalog = bestiary ?? LoadBestiary();
        var rules = catalog.Root.GetProperty("encounter_budget");
        Require(rules.GetProperty("min_party_size").GetInt32() <= partySize && partySize <= rules.GetProperty("max_party_size").GetInt32(),
            "invalid_party_size", "party_size out of range");
        Require(rules.GetProperty("min_rank").GetInt32() <= averageRank && averageRank <= rules.GetProperty("max_rank").GetInt32(),
            "invalid_rank", "average_rank out of range");
        var multipliers = rules.GetProperty("difficulty_multipliers_hundredths");
        Require(multipliers.TryGetProperty(difficulty, out var multiplier), "invalid_difficulty", $"unknown difficulty '{difficulty}'");
        var bas = partySize * (rules.GetProperty("base_per_member").GetInt32() + rules.GetProperty("rank_step").GetInt32() * averageRank);
        return (bas * multiplier.GetInt32()) / 100;
    }

    public static EncounterEvaluation EvaluateEncounter(BestiaryCatalog bestiary, IReadOnlyList<string> adversaryIds, int partySize, int averageRank)
    {
        var catalog = bestiary ?? LoadBestiary();
        var total = 0;
        var maxFear = 0;
        var hasSwarm = false;
        var roleCounts = catalog.AiRoles.ToDictionary(role => role, _ => 0);
        foreach (var adversaryId in adversaryIds)
        {
            var entry = GetAdversary(adversaryId, catalog);
            total += entry.ThreatRating;
            maxFear = Math.Max(maxFear, entry.FearRating);
            hasSwarm = hasSwarm || entry.SwarmMagnitude is not null;
            roleCounts[entry.AiRole] = roleCounts.GetValueOrDefault(entry.AiRole) + 1;
        }
        var rules = catalog.Root.GetProperty("encounter_budget");
        var standard = CalculateEncounterBudget(partySize, averageRank, rules.GetProperty("evaluation_difficulty").GetString()!, catalog);
        var scale = rules.GetProperty("ratio_scale").GetInt32();
        var ratioMilli = standard <= 0 ? 0 : (total * scale) / standard;
        return new EncounterEvaluation(
            total,
            ratioMilli / (double)scale,
            ratioMilli,
            DifficultyBand(ratioMilli, rules),
            maxFear,
            roleCounts,
            hasSwarm,
            standard);
    }

    public static uint Fnv1a32(string text, BestiaryCatalog? bestiary = null)
    {
        var catalog = bestiary ?? LoadBestiary();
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

    public static uint LcgNext(uint state, BestiaryCatalog? bestiary = null)
    {
        var catalog = bestiary ?? LoadBestiary();
        var lcg = catalog.Root.GetProperty("lcg");
        var mask = (uint)lcg.GetProperty("modulus_mask").GetInt64();
        var multiplier = (uint)lcg.GetProperty("multiplier").GetInt64();
        var increment = (uint)lcg.GetProperty("increment").GetInt64();
        return (multiplier * (state & mask) + increment) & mask;
    }

    public static BuiltEncounter BuildEncounter(BestiaryCatalog bestiary, string faction, int budget, int seed)
    {
        var catalog = bestiary ?? LoadBestiary();
        Require(catalog.FactionIds.Contains(faction), "invalid_faction", $"unknown faction '{faction}'");
        Require(budget >= 0, "invalid_budget", "budget must be >= 0");
        var pool = FilterAdversaries(catalog, faction: faction).OrderBy(entry => entry.Id, StringComparer.Ordinal).ToList();
        var remaining = budget;
        var roster = new List<string>();
        var state = EncounterSeed(faction, budget, seed, catalog);
        var guard = 0;
        while (pool.Count > 0 && remaining > 0 && guard < 64)
        {
            var eligible = pool.Where(entry => entry.ThreatRating <= remaining).ToList();
            if (eligible.Count == 0) break;
            state = LcgNext(state, catalog);
            var pick = eligible[(int)(state % (uint)eligible.Count)];
            roster.Add(pick.Id);
            remaining -= pick.ThreatRating;
            guard++;
        }
        return new BuiltEncounter(faction, budget, seed, roster, budget - remaining, remaining);
    }

    public static AdversaryInstance SpawnAdversary(AdversaryTemplate template, string instanceId)
    {
        Require(template is not null && !string.IsNullOrEmpty(template.Id), "invalid_template", "template is required");
        Require(!string.IsNullOrEmpty(instanceId), "invalid_instance", "instance_id is required");
        return new AdversaryInstance
        {
            InstanceId = instanceId,
            TemplateId = template!.Id,
            Name = template.Name,
            Faction = template.Faction,
            ThreatTier = template.ThreatTier,
            ThreatRating = template.ThreatRating,
            Characteristics = new Dictionary<string, int>(template.Characteristics),
            MaxWounds = template.Wounds,
            CurrentWounds = template.Wounds,
            ArmourByLocation = new Dictionary<string, int>(template.ArmourByLocation),
            Weapons = template.Weapons.Select(CloneWeapon).ToList(),
            FearRating = template.FearRating,
            StartingMagnitude = template.SwarmMagnitude,
            CurrentMagnitude = template.SwarmMagnitude,
            Fatigue = 0,
            Broken = false,
            AiRole = template.AiRole,
            Traits = [.. template.Traits],
            LootTags = [.. template.LootTags],
        };
    }

    public static SwarmDamageResult ApplySwarmDamage(AdversaryInstance instance, int rawDamage, bool isBlastOrFlame = false, BestiaryCatalog? bestiary = null)
    {
        var catalog = bestiary ?? LoadBestiary();
        var rules = catalog.Root.GetProperty("swarm");
        Require(instance is not null, "invalid_instance", "instance must be an AdversaryInstance");
        Require(instance!.StartingMagnitude is not null && instance.CurrentMagnitude is not null,
            "not_swarm", "apply_swarm_damage requires a swarm instance");
        Require(rawDamage >= 0, "invalid_damage", "raw_damage must be >= 0");
        var loss = rawDamage;
        if (isBlastOrFlame && rules.GetProperty("blast_extra_half").GetBoolean())
        {
            loss = rawDamage + (rawDamage / 2);
            if (rawDamage > 0 && loss == rawDamage)
                loss = rawDamage + 1;
        }
        var before = instance.CurrentMagnitude!.Value;
        instance.CurrentMagnitude = Math.Max(0, before - loss);
        var (sizeTier, bonus, percent) = SwarmSize(instance.CurrentMagnitude.Value, instance.StartingMagnitude!.Value, rules);
        var threshold = (instance.StartingMagnitude.Value * rules.GetProperty("broken_percent").GetInt32()) / 100;
        instance.Broken = instance.CurrentMagnitude.Value <= threshold;
        var dispersed = instance.CurrentMagnitude.Value <= 0;
        if (dispersed)
        {
            instance.Broken = true;
            instance.CurrentWounds = 0;
        }
        return new SwarmDamageResult(
            instance.CurrentMagnitude.Value,
            before - instance.CurrentMagnitude.Value,
            sizeTier,
            bonus,
            percent,
            instance.Broken,
            dispersed);
    }

    public static string ChooseTacticalIntent(AdversaryInstance instance, string distanceBand, int alliesAlive, BestiaryCatalog? bestiary = null)
    {
        var catalog = bestiary ?? LoadBestiary();
        var rules = catalog.Root.GetProperty("ai_intent");
        Require(instance is not null, "invalid_instance", "instance must be an AdversaryInstance");
        Require(catalog.DistanceBands.Contains(distanceBand), "invalid_distance", $"unknown distance_band '{distanceBand}'");
        Require(alliesAlive >= 0, "invalid_allies", "allies_alive must be >= 0");
        var fallback = rules.GetProperty("fallback_intent").GetString()!;
        if (instance!.CurrentWounds <= 0 || (instance.StartingMagnitude is not null && (instance.CurrentMagnitude ?? 0) <= 0))
            return fallback;
        if (instance.Broken || HealthPercent(instance) <= rules.GetProperty("low_health_percent").GetInt32())
            return fallback;
        Require(rules.GetProperty("roles").TryGetProperty(instance.AiRole, out var roleTable),
            "invalid_role", $"unknown ai_role '{instance.AiRole}'");
        var intent = roleTable.GetProperty(distanceBand).GetString()!;
        if (instance.AiRole == "controller" && alliesAlive <= 0)
            return rules.GetProperty("controller_no_allies").GetString()!;
        return intent;
    }

    private static uint EncounterSeed(string faction, int budget, int seed, BestiaryCatalog catalog)
    {
        var lcg = catalog.Root.GetProperty("lcg");
        var mask = (uint)lcg.GetProperty("modulus_mask").GetInt64();
        var mix = (uint)lcg.GetProperty("budget_mix").GetInt64();
        var mixed = ((uint)seed & mask) ^ Fnv1a32(faction, catalog);
        mixed ^= (((uint)budget & mask) * mix) & mask;
        return mixed & mask;
    }

    private static string DifficultyBand(int ratioMilli, JsonElement rules)
    {
        foreach (var band in rules.GetProperty("difficulty_bands").EnumerateArray())
            if (ratioMilli <= band.GetProperty("max_ratio_milli").GetInt32())
                return band.GetProperty("id").GetString()!;
        var bands = rules.GetProperty("difficulty_bands");
        return bands[bands.GetArrayLength() - 1].GetProperty("id").GetString()!;
    }

    private static (string SizeTier, int Bonus, int Percent) SwarmSize(int magnitude, int starting, JsonElement rules)
    {
        if (starting <= 0) return ("dispersed", 0, 0);
        var percent = magnitude <= 0 ? 0 : (magnitude * 100) / starting;
        foreach (var band in rules.GetProperty("size_tiers").EnumerateArray())
        {
            if (band.GetProperty("min_percent").GetInt32() <= percent && percent <= band.GetProperty("max_percent").GetInt32())
                return (band.GetProperty("id").GetString()!, band.GetProperty("bonus_damage").GetInt32(), percent);
        }
        var tiers = rules.GetProperty("size_tiers");
        var last = tiers[tiers.GetArrayLength() - 1];
        return (last.GetProperty("id").GetString()!, last.GetProperty("bonus_damage").GetInt32(), percent);
    }

    private static int HealthPercent(AdversaryInstance instance)
    {
        if (instance.StartingMagnitude is > 0)
        {
            var current = instance.CurrentMagnitude ?? 0;
            return (current * 100) / instance.StartingMagnitude.Value;
        }
        if (instance.MaxWounds <= 0) return 0;
        return (Math.Max(0, instance.CurrentWounds) * 100) / instance.MaxWounds;
    }

    private static AdversaryWeapon CloneWeapon(AdversaryWeapon weapon) => new()
    {
        Name = weapon.Name,
        Damage = weapon.Damage,
        Penetration = weapon.Penetration,
        DamageType = weapon.DamageType,
        RangeBand = weapon.RangeBand,
        Traits = [.. weapon.Traits],
    };

    private static List<string> RequireStringList(JsonElement payload, string key, string code, string message)
    {
        Require(payload.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.Array && value.GetArrayLength() > 0, code, message);
        return value.EnumerateArray().Select(v => v.GetString()!).ToList();
    }

    private static int RequireInt(JsonElement obj, string key, string code, string message)
    {
        Require(obj.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out _), code, message);
        return obj.GetProperty(key).GetInt32();
    }

    private static void Require(bool condition, string code, string message)
    {
        if (!condition) throw new BestiaryException(code, message);
    }
}

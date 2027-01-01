using System.Text.Json;
using System.Text.RegularExpressions;

namespace VesperInquest.Core;

/// <summary>Loads and queries data/*.json. Code must read stats from here,
/// never hard-code them (mirrors prototype/data_loader.py).
/// Elements are cloned so they outlive the JsonDocument they were parsed from.</summary>
public sealed class GameData
{
    static readonly Regex DamageExpr = new(@"^(\d+)d(\d+)([+-]\d+)?$", RegexOptions.CultureInvariant);
    static readonly HashSet<string> WeaponTypes = new(StringComparer.Ordinal) { "melee", "ranged" };
    static readonly HashSet<string> DamageTypes = new(StringComparer.Ordinal) { "impact", "rending", "energy", "explosive" };
    static readonly HashSet<string> HitLocations = new(StringComparer.Ordinal) { "head", "right_arm", "left_arm", "body", "right_leg", "left_leg" };
    static readonly HashSet<string> TalentCategories = new(StringComparer.Ordinal) { "Combat", "Social", "Lore", "Stealth", "Resilience" };
    static readonly HashSet<string> ActionCosts = new(StringComparer.Ordinal) { "half", "full", "reaction" };
    static readonly HashSet<string> CastingModes = new(StringComparer.Ordinal) { "restrained", "unrestrained", "overdriven" };
    static readonly HashSet<string> ClueCategories = new(StringComparer.Ordinal) { "physical", "testimony", "ledger", "hollow_trace" };
    static readonly HashSet<string> LeadStatuses = new(StringComparer.Ordinal) { "uninvestigated", "active", "resolved", "dead_end" };

    private readonly Dictionary<string, JsonElement> _files;

    private GameData(Dictionary<string, JsonElement> files) => _files = files;

    public JsonElement this[string key] => _files[key];

    public static GameData LoadFromDirectory(string dataDir)
    {
        var files = new Dictionary<string, JsonElement>(StringComparer.OrdinalIgnoreCase);
        foreach (var key in new[] { "characteristics", "skills", "homeworlds", "careers", "weapons", "combat", "talents", "progression", "corruption", "fracture", "powers", "perils", "sparks", "conditions", "armour", "gear", "investigation", "criticals", "shell_content", "iso_rooms" })
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(dataDir, key + ".json")));
            files[key] = doc.RootElement.Clone();
        }
        var data = new GameData(files);
        data.ValidateCatalogData();
        data.ValidateProgressionData();
        data.ValidateAfflictionData();
        data.ValidatePowersData();
        data.ValidateSparksGearData();
        data.ValidateInvestigationData();
        data.ValidateShellContentData(dataDir);
        data.ValidateIsoRoomsData(dataDir);
        return data;
    }

    /// <summary>Shape, unique ids, and cross-references for the core catalogs.</summary>
    public void ValidateCatalogData()
    {
        var chars = RequireEntries(_files["characteristics"], "characteristics", "characteristics.json");
        var charIds = UniqueIds(chars, "characteristics.json", "characteristics");
        if (!_files["characteristics"].TryGetProperty("difficulty", out var difficulty)
            || difficulty.ValueKind != JsonValueKind.Object
            || !difficulty.EnumerateObject().Any())
            throw new InvalidDataException("characteristics.json: missing or empty 'difficulty'");
        foreach (var characteristic in chars.EnumerateArray())
        {
            var id = RequireString(characteristic, "id", "characteristics.json");
            if (!characteristic.TryGetProperty("abbr", out var abbr) || abbr.ValueKind != JsonValueKind.String || string.IsNullOrEmpty(abbr.GetString()))
                throw new InvalidDataException($"characteristics.json: '{id}' has no 'abbr'");
        }

        var skills = RequireEntries(_files["skills"], "skills", "skills.json");
        var skillIds = UniqueIds(skills, "skills.json", "skills");
        foreach (var skill in skills.EnumerateArray())
        {
            var id = RequireString(skill, "id", "skills.json");
            var characteristic = skill.TryGetProperty("characteristic", out var cid) && cid.ValueKind == JsonValueKind.String
                ? cid.GetString() : null;
            if (characteristic is null || !charIds.Contains(characteristic))
                throw new InvalidDataException($"skills.json: '{id}' uses unknown characteristic '{characteristic}'");
        }

        foreach (var homeworld in RequireEntries(_files["homeworlds"], "homeworlds", "homeworlds.json").EnumerateArray())
        {
            var id = RequireString(homeworld, "id", "homeworlds.json");
            foreach (var modifier in JsonHelpers.IntMap(homeworld, "characteristic_modifiers").Keys)
                if (!charIds.Contains(modifier))
                    throw new InvalidDataException($"homeworlds.json: '{id}' modifies unknown characteristic '{modifier}'");
        }
        UniqueIds(_files["homeworlds"].GetProperty("homeworlds"), "homeworlds.json", "homeworlds");

        foreach (var career in RequireEntries(_files["careers"], "careers", "careers.json").EnumerateArray())
        {
            var id = RequireString(career, "id", "careers.json");
            if (career.TryGetProperty("starting_skills", out var starting) && starting.ValueKind == JsonValueKind.Object)
            {
                foreach (var skill in starting.EnumerateObject())
                    if (!skillIds.Contains(skill.Name))
                        throw new InvalidDataException($"careers.json: '{id}' grants unknown skill '{skill.Name}'");
            }
            foreach (var modifier in JsonHelpers.IntMap(career, "characteristic_modifiers").Keys)
                if (!charIds.Contains(modifier))
                    throw new InvalidDataException($"careers.json: '{id}' modifies unknown characteristic '{modifier}'");
        }
        UniqueIds(_files["careers"].GetProperty("careers"), "careers.json", "careers");

        foreach (var weapon in RequireEntries(_files["weapons"], "weapons", "weapons.json").EnumerateArray())
        {
            var id = RequireString(weapon, "id", "weapons.json");
            var type = weapon.TryGetProperty("type", out var typeEl) && typeEl.ValueKind == JsonValueKind.String ? typeEl.GetString() : null;
            if (type is null || !WeaponTypes.Contains(type))
                throw new InvalidDataException($"weapons.json: '{id}' has unknown type '{type}'");
            var damage = weapon.TryGetProperty("damage", out var damageEl) ? damageEl.ToString() : "";
            if (!DamageExpr.IsMatch(damage))
                throw new InvalidDataException($"weapons.json: '{id}' has bad damage expression '{damage}'");
            if (!weapon.TryGetProperty("penetration", out var pen) || pen.ValueKind != JsonValueKind.Number || !pen.TryGetInt32(out _))
                throw new InvalidDataException($"weapons.json: '{id}' needs an integer 'penetration'");
            var damageType = weapon.TryGetProperty("damage_type", out var dt) && dt.ValueKind == JsonValueKind.String ? dt.GetString() : null;
            if (damageType is null || !DamageTypes.Contains(damageType))
                throw new InvalidDataException($"weapons.json: '{id}' has unknown damage_type '{damageType}'");
        }
        UniqueIds(_files["weapons"].GetProperty("weapons"), "weapons.json", "weapons");

        ValidateCriticals();

        var combat = _files["combat"];
        if (combat.ValueKind != JsonValueKind.Object
            || !combat.TryGetProperty("starting_wounds", out var wounds) || wounds.ValueKind != JsonValueKind.Object
            || !combat.TryGetProperty("critical_damage", out var critical) || critical.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException("combat.json: needs 'starting_wounds' and 'critical_damage' objects");
        if (!critical.TryGetProperty("max", out var critMax) || critMax.ValueKind != JsonValueKind.Number || !critMax.TryGetInt32(out _))
            throw new InvalidDataException("combat.json: critical_damage.max must be an integer");
        ValidateHitLocations(combat);
    }

    /// <summary>hit_locations is a separate d10 chart: contiguous bands
    /// covering 1..10 exactly, each naming one of the six hit locations.</summary>
    void ValidateHitLocations(JsonElement combat)
    {
        if (!combat.TryGetProperty("hit_locations", out var bands) || bands.ValueKind != JsonValueKind.Array || bands.GetArrayLength() == 0)
            throw new InvalidDataException("combat.json: hit_locations must be a non-empty list");
        var expectedMin = 1;
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var band in bands.EnumerateArray())
        {
            if (band.ValueKind != JsonValueKind.Object
                || !band.TryGetProperty("min", out var minEl) || minEl.ValueKind != JsonValueKind.Number || !minEl.TryGetInt32(out var min)
                || !band.TryGetProperty("max", out var maxEl) || maxEl.ValueKind != JsonValueKind.Number || !maxEl.TryGetInt32(out var max)
                || !band.TryGetProperty("location", out var locEl) || locEl.ValueKind != JsonValueKind.String)
                throw new InvalidDataException("combat.json: hit_locations entry needs integer min/max and a string location");
            var location = locEl.GetString();
            if (location is null || !HitLocations.Contains(location))
                throw new InvalidDataException($"combat.json: hit_locations has unknown location '{location}'");
            if (min != expectedMin || max < min || max > 10)
                throw new InvalidDataException("combat.json: hit_locations must cover 1..10 contiguously without gaps or overlaps");
            seen.Add(location);
            expectedMin = max + 1;
        }
        if (expectedMin != 11 || !seen.SetEquals(HitLocations))
            throw new InvalidDataException("combat.json: hit_locations must cover 1..10 with all six locations");
    }

    void ValidateCriticals()
    {
        var criticals = _files["criticals"];
        if (criticals.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException("criticals.json: root must be an object");
        if (!criticals.TryGetProperty("wound_severity_bands", out var bandsEl) || bandsEl.ValueKind != JsonValueKind.Array || bandsEl.GetArrayLength() == 0)
            throw new InvalidDataException("criticals.json: wound_severity_bands must be a non-empty list");
        var bandIds = new List<string>();
        var expectedMin = 1;
        foreach (var band in bandsEl.EnumerateArray())
        {
            if (band.ValueKind != JsonValueKind.Object
                || !band.TryGetProperty("id", out var idEl) || idEl.ValueKind != JsonValueKind.String || string.IsNullOrEmpty(idEl.GetString())
                || !band.TryGetProperty("label", out var labelEl) || labelEl.ValueKind != JsonValueKind.String || string.IsNullOrEmpty(labelEl.GetString())
                || !band.TryGetProperty("min", out var minEl) || minEl.ValueKind != JsonValueKind.Number || !minEl.TryGetInt32(out var min)
                || !band.TryGetProperty("instant_death", out var deathEl) || deathEl.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
                throw new InvalidDataException("criticals.json: malformed wound_severity_bands entry");
            int? max = null;
            if (band.TryGetProperty("max", out var maxEl))
            {
                if (maxEl.ValueKind == JsonValueKind.Null) max = null;
                else if (maxEl.ValueKind == JsonValueKind.Number && maxEl.TryGetInt32(out var parsedMax)) max = parsedMax;
                else throw new InvalidDataException("criticals.json: wound_severity_bands max must be an integer or null");
            }
            if (min != expectedMin || (max is not null && max < min))
                throw new InvalidDataException("criticals.json: wound_severity_bands must be contiguous starting at 1");
            if (bandIds.Contains(idEl.GetString()!))
                throw new InvalidDataException($"criticals.json: duplicate wound severity band '{idEl.GetString()}'");
            bandIds.Add(idEl.GetString()!);
            expectedMin = max is null ? int.MaxValue : max.Value + 1;
        }
        if (bandIds.Count < 2 || bandsEl.GetArrayLength() == 0)
            throw new InvalidDataException("criticals.json: wound_severity_bands needs at least two bands");
        var lastBand = bandsEl.EnumerateArray().Last();
        if (lastBand.GetProperty("instant_death").ValueKind != JsonValueKind.True)
            throw new InvalidDataException("criticals.json: the top wound severity band must be instant_death");
        foreach (var band in bandsEl.EnumerateArray().SkipLast(1))
            if (band.GetProperty("instant_death").ValueKind != JsonValueKind.False)
                throw new InvalidDataException("criticals.json: only the top wound severity band may be instant_death");
        if (!criticals.TryGetProperty("location_effects", out var locationsEl) || locationsEl.ValueKind != JsonValueKind.Array)
            throw new InvalidDataException("criticals.json: location_effects must be a list");
        var seenLocations = new HashSet<string>(StringComparer.Ordinal);
        foreach (var entry in locationsEl.EnumerateArray())
        {
            if (entry.ValueKind != JsonValueKind.Object
                || !entry.TryGetProperty("location", out var locEl) || locEl.ValueKind != JsonValueKind.String || !HitLocations.Contains(locEl.GetString() ?? "")
                || !entry.TryGetProperty("bands", out var bandMap) || bandMap.ValueKind != JsonValueKind.Object)
                throw new InvalidDataException("criticals.json: malformed location_effects entry");
            if (!seenLocations.Add(locEl.GetString()!))
                throw new InvalidDataException($"criticals.json: duplicate location_effects entry '{locEl.GetString()}'");
            foreach (var bandId in bandIds)
            {
                if (!bandMap.TryGetProperty(bandId, out var effectObj) || effectObj.ValueKind != JsonValueKind.Object)
                    throw new InvalidDataException($"criticals.json: location_effects '{locEl.GetString()}' is missing band '{bandId}'");
                foreach (var prop in effectObj.EnumerateObject())
                {
                    if (prop.Value.ValueKind is not (JsonValueKind.True or JsonValueKind.False or JsonValueKind.Number))
                        throw new InvalidDataException($"criticals.json: location_effects '{locEl.GetString()}' band '{bandId}' effect '{prop.Name}' must be a bool or integer");
                }
            }
        }
        if (!seenLocations.SetEquals(HitLocations))
            throw new InvalidDataException("criticals.json: location_effects must cover all six hit locations");
        if (!criticals.TryGetProperty("damage_type_riders", out var ridersEl) || ridersEl.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException("criticals.json: damage_type_riders must be an object");
        var riderKeys = ridersEl.EnumerateObject().Select(p => p.Name).ToHashSet(StringComparer.Ordinal);
        if (!riderKeys.SetEquals(DamageTypes))
            throw new InvalidDataException("criticals.json: damage_type_riders must name every damage type exactly once");
        var conditionIds = new HashSet<string>(StringComparer.Ordinal);
        if (_files.TryGetValue("conditions", out var conditionsFile)
            && conditionsFile.TryGetProperty("conditions", out var conditionsEl) && conditionsEl.ValueKind == JsonValueKind.Array)
            foreach (var condition in conditionsEl.EnumerateArray())
                if (condition.TryGetProperty("id", out var cid) && cid.ValueKind == JsonValueKind.String)
                    conditionIds.Add(cid.GetString()!);
        foreach (var prop in ridersEl.EnumerateObject())
        {
            if (prop.Value.ValueKind == JsonValueKind.Null) continue;
            if (prop.Value.ValueKind != JsonValueKind.String || string.IsNullOrEmpty(prop.Value.GetString()))
                throw new InvalidDataException($"criticals.json: damage_type_riders '{prop.Name}' must be a condition id or null");
            if (conditionIds.Count > 0 && !conditionIds.Contains(prop.Value.GetString()!))
                throw new InvalidDataException($"criticals.json: damage_type_riders '{prop.Name}' names unknown condition '{prop.Value.GetString()}'");
        }
    }

    /// <summary>Strict checks for GameShell maps, dialogue, skirmishes, and companions.</summary>
    public void ValidateShellContentData(string dataDir)
    {
        var payload = _files["shell_content"];
        if (payload.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException("shell_content.json: root must be an object");
        RequireShellString(payload, "default_lead_name", "shell_content.json");
        if (!payload.TryGetProperty("maps", out var maps) || maps.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException("shell_content.json: missing maps");
        if (!payload.TryGetProperty("dialogue", out var dialogue) || dialogue.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException("shell_content.json: missing dialogue");
        if (!payload.TryGetProperty("skirmishes", out var skirmishes) || skirmishes.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException("shell_content.json: missing skirmishes");
        if (!payload.TryGetProperty("companions", out var companions) || companions.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException("shell_content.json: missing companions");

        var mapIds = LoadCatalogIds(Path.Combine(dataDir, "tactical_maps.json"), "maps", "tactical_maps.json");
        var enemyIds = LoadCatalogIds(Path.Combine(dataDir, "bestiary.json"), "adversaries", "bestiary.json");
        var itemIds = CatalogIds(_files["weapons"], "weapons")
            .Concat(CatalogIds(_files["gear"], "gear"))
            .Concat(CatalogIds(_files["armour"], "armour"))
            .ToHashSet(StringComparer.Ordinal);

        var defaultMap = RequireShellString(maps, "default_case_map", "shell_content.json maps");
        RequireKnownId(mapIds, defaultMap, "shell_content.json maps.default_case_map");
        RequireObjectMap(maps, "case_maps", mapIds, "shell_content.json maps.case_maps");
        RequireObjectMap(maps, "conflict_maps", mapIds, "shell_content.json maps.conflict_maps");

        var defaultGreeting = RequireShellString(dialogue, "default_greeting", "shell_content.json dialogue");
        if (!defaultGreeting.Contains("{npc}", StringComparison.Ordinal))
            throw new InvalidDataException("shell_content.json dialogue.default_greeting must include {npc}");
        if (!dialogue.TryGetProperty("greetings", out var greetings) || greetings.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException("shell_content.json: dialogue.greetings must be an object");
        foreach (var greeting in greetings.EnumerateObject())
        {
            if (greeting.Value.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(greeting.Value.GetString()))
                throw new InvalidDataException($"shell_content.json: greeting for '{greeting.Name}' must be a non-empty string");
        }

        foreach (var requiredSkirmish in new[] { "title", "hub" })
        {
            if (!skirmishes.TryGetProperty(requiredSkirmish, out var skirmish) || skirmish.ValueKind != JsonValueKind.Object)
                throw new InvalidDataException($"shell_content.json: missing skirmish '{requiredSkirmish}'");
            ValidateSkirmish(requiredSkirmish, skirmish, mapIds, enemyIds, itemIds);
        }
        foreach (var extra in skirmishes.EnumerateObject())
        {
            if (extra.Name is "title" or "hub") continue;
            if (extra.Value.ValueKind != JsonValueKind.Object)
                throw new InvalidDataException($"shell_content.json: skirmish '{extra.Name}' must be an object");
            ValidateSkirmish(extra.Name, extra.Value, mapIds, enemyIds, itemIds);
        }

        var assignedId = RequireShellString(companions, "assigned_id", "shell_content.json companions");
        if (!companions.TryGetProperty("roster", out var roster) || roster.ValueKind != JsonValueKind.Array || roster.GetArrayLength() == 0)
            throw new InvalidDataException("shell_content.json: companions.roster must be a non-empty list");
        var seenCompanions = new HashSet<string>(StringComparer.Ordinal);
        foreach (var companion in roster.EnumerateArray())
        {
            if (companion.ValueKind != JsonValueKind.Object)
                throw new InvalidDataException("shell_content.json: companion roster entries must be objects");
            var id = RequireShellString(companion, "id", "shell_content.json companion");
            RequireShellString(companion, "name", $"shell_content.json companion '{id}'");
            if (!companion.TryGetProperty("seed_offset", out var seed) || seed.ValueKind != JsonValueKind.Number || !seed.TryGetInt32(out _))
                throw new InvalidDataException($"shell_content.json: companion '{id}' needs an integer seed_offset");
            if (!seenCompanions.Add(id))
                throw new InvalidDataException($"shell_content.json: duplicate companion id '{id}'");
            ValidateItemIds(companion, itemIds, $"shell_content.json companion '{id}'");
        }
        if (!seenCompanions.Contains(assignedId))
            throw new InvalidDataException($"shell_content.json: assigned_id '{assignedId}' is not on the companion roster");
    }

    static void ValidateSkirmish(string id, JsonElement skirmish, HashSet<string> mapIds, HashSet<string> enemyIds, HashSet<string> itemIds)
    {
        var declaredId = RequireShellString(skirmish, "id", $"shell_content.json skirmish '{id}'");
        if (!string.Equals(declaredId, id, StringComparison.Ordinal))
            throw new InvalidDataException($"shell_content.json: skirmish key '{id}' must match id '{declaredId}'");
        RequireShellString(skirmish, "title", $"shell_content.json skirmish '{id}'");
        var mapId = RequireShellString(skirmish, "map_id", $"shell_content.json skirmish '{id}'");
        RequireKnownId(mapIds, mapId, $"shell_content.json skirmish '{id}' map_id");
        RequireShellString(skirmish, "briefing", $"shell_content.json skirmish '{id}'");
        if (!skirmish.TryGetProperty("enemy_ids", out var enemies) || enemies.ValueKind != JsonValueKind.Array || enemies.GetArrayLength() == 0)
            throw new InvalidDataException($"shell_content.json: skirmish '{id}' needs a non-empty enemy_ids list");
        foreach (var enemy in enemies.EnumerateArray())
        {
            if (enemy.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(enemy.GetString()))
                throw new InvalidDataException($"shell_content.json: skirmish '{id}' enemy_ids must be strings");
            RequireKnownId(enemyIds, enemy.GetString()!, $"shell_content.json skirmish '{id}' enemy_ids");
        }
        ValidateItemIds(skirmish, itemIds, $"shell_content.json skirmish '{id}'");
        if (skirmish.TryGetProperty("defaults", out var defaults))
        {
            if (defaults.ValueKind != JsonValueKind.Object)
                throw new InvalidDataException($"shell_content.json: skirmish '{id}' defaults must be an object");
            ValidateItemIds(defaults, itemIds, $"shell_content.json skirmish '{id}' defaults");
            if (defaults.TryGetProperty("recruits", out var recruits))
            {
                if (recruits.ValueKind != JsonValueKind.Array)
                    throw new InvalidDataException($"shell_content.json: skirmish '{id}' defaults.recruits must be a list");
                foreach (var recruit in recruits.EnumerateArray())
                {
                    if (recruit.ValueKind != JsonValueKind.Object)
                        throw new InvalidDataException($"shell_content.json: skirmish '{id}' recruit must be an object");
                    RequireShellString(recruit, "name", $"shell_content.json skirmish '{id}' recruit");
                    if (!recruit.TryGetProperty("seed_offset", out var seed) || seed.ValueKind != JsonValueKind.Number || !seed.TryGetInt32(out _))
                        throw new InvalidDataException($"shell_content.json: skirmish '{id}' recruit needs an integer seed_offset");
                }
            }
        }
    }

    /// <summary>Structural checks for Emberreach isometric exploration rooms.</summary>
    public void ValidateIsoRoomsData(string dataDir) => IsoRoomCatalog.Validate(_files["iso_rooms"], dataDir);

    static void ValidateItemIds(JsonElement obj, HashSet<string> itemIds, string where)
    {
        foreach (var key in new[] { "item_ids", "weapon_ids", "armour_ids", "gear_ids" })
        {
            if (!obj.TryGetProperty(key, out var list)) continue;
            if (list.ValueKind != JsonValueKind.Array)
                throw new InvalidDataException($"{where}: {key} must be a list");
            foreach (var item in list.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(item.GetString()))
                    throw new InvalidDataException($"{where}: {key} entries must be strings");
                RequireKnownId(itemIds, item.GetString()!, $"{where} {key}");
            }
        }
    }

    static void RequireObjectMap(JsonElement parent, string key, HashSet<string> knownIds, string where)
    {
        if (!parent.TryGetProperty(key, out var map) || map.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException($"{where} must be an object");
        foreach (var entry in map.EnumerateObject())
        {
            if (entry.Value.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(entry.Value.GetString()))
                throw new InvalidDataException($"{where} '{entry.Name}' must be a map id");
            RequireKnownId(knownIds, entry.Value.GetString()!, $"{where} '{entry.Name}'");
        }
    }

    static HashSet<string> LoadCatalogIds(string path, string key, string filename)
    {
        if (!File.Exists(path))
            throw new InvalidDataException($"shell_content.json: missing {filename} for cross-reference checks");
        using var doc = JsonDocument.Parse(File.ReadAllText(path));
        return CatalogIds(doc.RootElement, key, filename);
    }

    static HashSet<string> CatalogIds(JsonElement payload, string key, string filename = "")
    {
        if (!payload.TryGetProperty(key, out var list) || list.ValueKind != JsonValueKind.Array)
            throw new InvalidDataException($"{(filename.Length > 0 ? filename : key)}: expected a list under '{key}'");
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var entry in list.EnumerateArray())
        {
            if (entry.ValueKind != JsonValueKind.Object || !entry.TryGetProperty("id", out var idEl) || idEl.ValueKind != JsonValueKind.String)
                throw new InvalidDataException($"{(filename.Length > 0 ? filename : key)}: entry under '{key}' has no id");
            ids.Add(idEl.GetString()!);
        }
        return ids;
    }

    static string RequireShellString(JsonElement obj, string key, string where)
    {
        if (!obj.TryGetProperty(key, out var value) || value.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(value.GetString()))
            throw new InvalidDataException($"{where}: missing '{key}'");
        return value.GetString()!;
    }

    static void RequireKnownId(HashSet<string> known, string id, string where)
    {
        if (!known.Contains(id))
            throw new InvalidDataException($"{where} references unknown id '{id}'");
    }

    /// <summary>Strict checks for Discretion, Sway requisition, and case boards.</summary>
    public void ValidateInvestigationData()
    {
        var payload = _files["investigation"];
        if (payload.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException("investigation.json: root must be an object");
        var discretion = RequireObject(payload, "discretion", "investigation.json");
        var min = RequireInt(discretion, "min", "investigation.json: discretion.min must be an integer");
        var max = RequireInt(discretion, "max", "investigation.json: discretion.max must be an integer");
        var starting = RequireInt(discretion, "default", "investigation.json: discretion.default must be an integer");
        if (min > max)
            throw new InvalidDataException("investigation.json: discretion.min must be <= discretion.max");
        if (starting < min || starting > max)
            throw new InvalidDataException("investigation.json: discretion.default must sit inside min-max");
        var bands = RequireArray(discretion, "bands", "investigation.json: discretion.bands must be a non-empty list");
        if (bands.GetArrayLength() == 0)
            throw new InvalidDataException("investigation.json: discretion.bands must be a non-empty list");
        var covered = new HashSet<int>();
        var seenBands = new HashSet<string>(StringComparer.Ordinal);
        foreach (var band in bands.EnumerateArray())
        {
            if (band.ValueKind != JsonValueKind.Object)
                throw new InvalidDataException("investigation.json: discretion bands must be objects");
            var id = RequireString(band, "id", "investigation.json");
            if (!seenBands.Add(id))
                throw new InvalidDataException($"investigation.json: duplicate discretion band '{id}'");
            var bandMin = RequireInt(band, "min", $"investigation.json: band '{id}' has a bad range");
            var bandMax = RequireInt(band, "max", $"investigation.json: band '{id}' has a bad range");
            if (bandMin > bandMax)
                throw new InvalidDataException($"investigation.json: band '{id}' has a bad range");
            RequireInt(band, "covert_modifier", $"investigation.json: band '{id}' needs an integer covert_modifier");
            for (var n = bandMin; n <= bandMax; n++)
                if (!covered.Add(n))
                    throw new InvalidDataException($"investigation.json: discretion bands overlap at {n}");
        }
        if (!covered.SetEquals(Enumerable.Range(min, max - min + 1)))
            throw new InvalidDataException("investigation.json: discretion bands must cover min-max");
        foreach (var ev in RequireEntries(discretion, "events", "investigation.json").EnumerateArray())
        {
            var id = RequireString(ev, "id", "investigation.json");
            RequireInt(ev, "delta", $"investigation.json: event '{id}' needs an integer delta");
        }
        UniqueIds(discretion.GetProperty("events"), "investigation.json", "events");

        var mods = RequireObject(payload, "availability_modifiers", "investigation.json");
        if (!mods.EnumerateObject().Any())
            throw new InvalidDataException("investigation.json: availability_modifiers must be a non-empty object");
        var rarities = new HashSet<string>(StringComparer.Ordinal);
        foreach (var rarity in mods.EnumerateObject())
        {
            if (string.IsNullOrEmpty(rarity.Name) || rarity.Value.ValueKind != JsonValueKind.Number || !rarity.Value.TryGetInt32(out _))
                throw new InvalidDataException("investigation.json: availability_modifiers must map rarity ids to integers");
            rarities.Add(rarity.Name);
        }
        var requisition = RequireObject(payload, "requisition", "investigation.json");
        var trade = RequireObject(requisition, "seal_trade", "investigation.json: missing requisition.seal_trade");
        RequireInt(trade, "discretion_delta", "investigation.json: seal_trade needs integer discretion_delta and sway_bonus");
        RequireInt(trade, "sway_bonus", "investigation.json: seal_trade needs integer discretion_delta and sway_bonus");
        if (requisition.TryGetProperty("default_availability", out var defaultAvail) && defaultAvail.ValueKind == JsonValueKind.String)
        {
            var rarity = defaultAvail.GetString() ?? "";
            if (!rarities.Contains(rarity))
                throw new InvalidDataException($"investigation.json: default_availability '{rarity}' is unknown");
        }
        var inv = RequireObject(payload, "investigation", "investigation.json: missing investigation object");
        if (!StringSet(inv, "clue_categories").SetEquals(ClueCategories))
            throw new InvalidDataException("investigation.json: clue categories must be physical, testimony, ledger, hollow_trace");
        if (!StringSet(inv, "lead_statuses").SetEquals(LeadStatuses))
            throw new InvalidDataException("investigation.json: lead statuses are incomplete");
        var sample = RequireObject(payload, "sample_case", "investigation.json: missing sample_case");
        foreach (var clue in RequireEntries(sample, "clues", "investigation.json").EnumerateArray())
        {
            var id = RequireString(clue, "id", "investigation.json");
            var category = clue.TryGetProperty("category", out var cat) && cat.ValueKind == JsonValueKind.String ? cat.GetString() : null;
            if (category is null || !ClueCategories.Contains(category))
                throw new InvalidDataException($"investigation.json: clue '{id}' has unknown category");
        }
        UniqueIds(sample.GetProperty("clues"), "investigation.json", "clues");
        foreach (var lead in RequireEntries(sample, "leads", "investigation.json").EnumerateArray())
        {
            var id = RequireString(lead, "id", "investigation.json");
            var status = lead.TryGetProperty("status", out var st) && st.ValueKind == JsonValueKind.String ? st.GetString() : null;
            if (status is null || !LeadStatuses.Contains(status))
                throw new InvalidDataException($"investigation.json: lead '{id}' has unknown status");
        }
        UniqueIds(sample.GetProperty("leads"), "investigation.json", "leads");
        var sway = RequireObject(payload, "sway", "investigation.json: missing sway object");
        var infDefault = RequireInt(sway, "default", "investigation.json: sway.default must be an integer");
        var infMin = sway.TryGetProperty("min", out var infMinEl) ? RequireIntValue(infMinEl, "investigation.json: sway min/max must be integers with min <= max") : 0;
        var infMax = sway.TryGetProperty("max", out var infMaxEl) ? RequireIntValue(infMaxEl, "investigation.json: sway min/max must be integers with min <= max") : 100;
        if (infMin > infMax)
            throw new InvalidDataException("investigation.json: sway min/max must be integers with min <= max");
        if (infDefault < infMin || infDefault > infMax)
            throw new InvalidDataException("investigation.json: sway.default must sit inside min-max");

        foreach (var (catalog, key) in new[] { ("armour", "armour"), ("gear", "gear") })
        {
            foreach (var entry in _files[catalog].GetProperty(key).EnumerateArray())
            {
                if (!entry.TryGetProperty("availability", out var rarityEl) || rarityEl.ValueKind != JsonValueKind.String)
                    continue;
                var rarity = rarityEl.GetString() ?? "";
                if (!rarities.Contains(rarity))
                    throw new InvalidDataException($"{catalog}.json: '{RequireString(entry, "id", catalog + ".json")}' uses unknown availability '{rarity}'");
            }
        }
    }

    /// <summary>Strict checks for Lantern-Sparks, conditions, armour, and gear.</summary>
    public void ValidateSparksGearData()
    {
        var uses = RequireEntries(_files["sparks"], "uses", "sparks.json");
        if (uses.GetArrayLength() == 0)
            throw new InvalidDataException("sparks.json: uses must be a non-empty list");
        UniqueIds(uses, "sparks.json", "uses");
        if (!_files["sparks"].TryGetProperty("burn", out var burn) || burn.ValueKind != JsonValueKind.Object
            || !burn.TryGetProperty("id", out var burnId) || burnId.ValueKind != JsonValueKind.String || string.IsNullOrEmpty(burnId.GetString()))
            throw new InvalidDataException("sparks.json: burn needs a non-empty id");
        var startingSparks = RequireInt(_files["sparks"], "starting_sparks_max", "sparks.json: starting_sparks_max must be an integer >= 0");
        if (startingSparks < 0)
            throw new InvalidDataException("sparks.json: starting_sparks_max must be an integer >= 0");

        var conditions = RequireEntries(_files["conditions"], "conditions", "conditions.json");
        if (conditions.GetArrayLength() == 0)
            throw new InvalidDataException("conditions.json: conditions must be a non-empty list");
        UniqueIds(conditions, "conditions.json", "conditions");
        if (!_files["conditions"].TryGetProperty("fatigue", out var fatigue) || fatigue.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException("conditions.json: missing fatigue rules");

        var armour = RequireEntries(_files["armour"], "armour", "armour.json");
        UniqueIds(armour, "armour.json", "armour");
        if (!StringSet(_files["armour"], "locations").SetEquals(HitLocations))
            throw new InvalidDataException("armour.json: locations must be the six hit locations");
        foreach (var piece in armour.EnumerateArray())
        {
            var id = RequireString(piece, "id", "armour.json");
            foreach (var key in new[] { "name", "tier", "locations", "ap", "weight_kg", "availability", "cost_crowns" })
                if (!piece.TryGetProperty(key, out _))
                    throw new InvalidDataException($"armour.json: '{id}' missing '{key}'");
            if (piece.GetProperty("locations").ValueKind != JsonValueKind.Array || piece.GetProperty("locations").GetArrayLength() == 0)
                throw new InvalidDataException($"armour.json: '{id}' needs a non-empty locations list");
            foreach (var location in piece.GetProperty("locations").EnumerateArray())
            {
                var loc = location.ValueKind == JsonValueKind.String ? location.GetString() : null;
                if (loc is null || !HitLocations.Contains(loc))
                    throw new InvalidDataException($"armour.json: '{id}' has unknown location '{loc}'");
            }
            RequireInt(piece, "ap", $"armour.json: '{id}' needs an integer ap");
            if (!piece.TryGetProperty("cost_crowns", out var cost) || cost.ValueKind != JsonValueKind.Number || cost.GetDouble() < 0)
                throw new InvalidDataException($"armour.json: '{id}' needs a non-negative cost_crowns");
        }

        var gear = RequireEntries(_files["gear"], "gear", "gear.json");
        UniqueIds(gear, "gear.json", "gear");
        if (!_files["gear"].TryGetProperty("encumbrance", out var encumbrance) || encumbrance.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException("gear.json: missing encumbrance rules");
        foreach (var item in gear.EnumerateArray())
        {
            var id = RequireString(item, "id", "gear.json");
            foreach (var key in new[] { "name", "weight_kg", "slot", "skill_bonuses", "cost_crowns" })
                if (!item.TryGetProperty(key, out _))
                    throw new InvalidDataException($"gear.json: '{id}' missing '{key}'");
            if (item.GetProperty("skill_bonuses").ValueKind != JsonValueKind.Object)
                throw new InvalidDataException($"gear.json: '{id}' skill_bonuses must be an object");
        }
    }

    /// <summary>Strict checks for channeling powers, Hollow Ripples, and Hollow Backlash.</summary>
    public void ValidatePowersData()
    {
        var disciplines = RequireEntries(_files["powers"], "disciplines", "powers.json");
        var disciplineIds = UniqueIds(disciplines, "powers.json", "disciplines");
        if (disciplineIds.Count == 0)
            throw new InvalidDataException("powers.json: disciplines must be a non-empty list");
        var powers = RequireEntries(_files["powers"], "powers", "powers.json");
        UniqueIds(powers, "powers.json", "powers");
        var charIds = UniqueIds(_files["characteristics"].GetProperty("characteristics"), "characteristics.json", "characteristics");
        foreach (var power in powers.EnumerateArray())
        {
            foreach (var key in new[] { "id", "name", "discipline", "xp_cost", "min_channel_rating", "action_cost", "range_meters_per_pr", "focus_modifier", "sustained", "damage_scales_with_pr", "effects", "description" })
                if (!power.TryGetProperty(key, out _))
                    throw new InvalidDataException($"powers.json: missing '{key}'");
            var id = RequireString(power, "id", "powers.json");
            var discipline = RequireString(power, "discipline", "powers.json");
            if (!disciplineIds.Contains(discipline))
                throw new InvalidDataException($"powers.json: '{id}' has unknown discipline '{discipline}'");
            var action = RequireString(power, "action_cost", "powers.json");
            if (!ActionCosts.Contains(action))
                throw new InvalidDataException($"powers.json: '{id}' has unknown action_cost '{action}'");
            var minRating = RequireInt(power, "min_channel_rating", $"powers.json: '{id}' min_channel_rating must be 1-6");
            if (minRating is < 1 or > 6)
                throw new InvalidDataException($"powers.json: '{id}' min_channel_rating must be 1-6");
            if (RequireInt(power, "xp_cost", $"powers.json: '{id}' needs a positive xp_cost") <= 0)
                throw new InvalidDataException($"powers.json: '{id}' needs a positive xp_cost");
            if (RequireInt(power, "range_meters_per_pr", $"powers.json: '{id}' range_meters_per_pr must be an integer >= 0") < 0)
                throw new InvalidDataException($"powers.json: '{id}' range_meters_per_pr must be an integer >= 0");
            RequireInt(power, "focus_modifier", $"powers.json: '{id}' focus_modifier must be an integer");
            RequireBool(power, "sustained", $"powers.json: '{id}' sustained and damage_scales_with_pr must be bools");
            RequireBool(power, "damage_scales_with_pr", $"powers.json: '{id}' sustained and damage_scales_with_pr must be bools");
            if (power.GetProperty("effects").ValueKind != JsonValueKind.Object)
                throw new InvalidDataException($"powers.json: '{id}' effects must be an object");
            if (power.GetProperty("description").ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(power.GetProperty("description").GetString()))
                throw new InvalidDataException($"powers.json: '{id}' needs a description");
            if (power.TryGetProperty("opposed_characteristic", out var opposed)
                && opposed.ValueKind == JsonValueKind.String
                && !charIds.Contains(opposed.GetString()!))
                throw new InvalidDataException($"powers.json: '{id}' uses unknown opposed characteristic");
            if (power.TryGetProperty("damage_expr", out var damage) && damage.ValueKind == JsonValueKind.String
                && !DamageExpr.IsMatch(damage.GetString() ?? ""))
                throw new InvalidDataException($"powers.json: '{id}' has bad damage expression '{damage.GetString()}'");
            if (power.GetProperty("effects").TryGetProperty("heal_expr", out var heal) && heal.ValueKind == JsonValueKind.String
                && !DamageExpr.IsMatch(heal.GetString() ?? ""))
                throw new InvalidDataException($"powers.json: '{id}' has bad heal expression '{heal.GetString()}'");
        }

        var perils = _files["perils"];
        var modes = RequireObject(perils, "casting_modes", "perils.json");
        var modeIds = modes.EnumerateObject().Select(mode => mode.Name).ToHashSet(StringComparer.Ordinal);
        if (!modeIds.SetEquals(CastingModes))
            throw new InvalidDataException("perils.json: casting_modes must define restrained, unrestrained, and overdriven");
        foreach (var mode in modes.EnumerateObject())
        {
            if (mode.Value.ValueKind != JsonValueKind.Object)
                throw new InvalidDataException($"perils.json: casting mode '{mode.Name}' must be an object");
            foreach (var flag in new[] { "triggers_ripples_on_doubles", "always_triggers_ripples" })
            {
                if (mode.Value.TryGetProperty(flag, out var value) && value.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
                    throw new InvalidDataException($"perils.json: {mode.Name}.{flag} must be a bool");
            }
            if (mode.Value.TryGetProperty("overdriven_perils_at", out var escalate)
                && escalate.ValueKind is not JsonValueKind.Null
                && (escalate.ValueKind != JsonValueKind.Number || !escalate.TryGetInt32(out _)))
                throw new InvalidDataException($"perils.json: {mode.Name}.overdriven_perils_at must be an integer or null");
        }
        var doubles = RequireArray(perils, "doubles", "perils.json: doubles must be a non-empty list of integers");
        if (doubles.GetArrayLength() == 0)
            throw new InvalidDataException("perils.json: doubles must be a non-empty list of integers");
        foreach (var value in doubles.EnumerateArray())
            if (value.ValueKind != JsonValueKind.Number || !value.TryGetInt32(out _))
                throw new InvalidDataException("perils.json: doubles must be a non-empty list of integers");
        ValidateD100Table(RequireArray(perils, "hollow_ripples", "perils.json: hollow_ripples must be a non-empty list"), "perils.json", "hollow_ripples", allowOver100: true);
        ValidateD100Table(RequireArray(perils, "hollow_backlash", "perils.json: hollow_backlash must be a non-empty list"), "perils.json", "hollow_backlash", allowOver100: true);
        if (!perils.GetProperty("hollow_ripples").EnumerateArray().Any(entry => JsonHelpers.BoolOr(entry, "escalate_to_perils", false)))
            throw new InvalidDataException("perils.json: hollow_ripples needs at least one escalating band");
    }

    /// <summary>Strict checks for Hollow-Taint and Mental Fracture tables.</summary>
    public void ValidateAfflictionData()
    {
        var corruption = _files["corruption"];
        if (corruption.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException("corruption.json: root must be an object");
        ValidateThresholds(corruption, "corruption.json", "lost_at");
        ValidateStages(corruption, "corruption.json");
        ValidateD100Table(RequireArray(corruption, "blights", "corruption.json: blights must be a non-empty list"), "corruption.json", "blights");
        if (!corruption.TryGetProperty("purification", out var purification) || purification.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException("corruption.json: missing purification rules");

        var fracture = _files["fracture"];
        if (fracture.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException("fracture.json: root must be an object");
        ValidateThresholds(fracture, "fracture.json", "shattered_at");
        ValidateStages(fracture, "fracture.json");
        var disorders = RequireArray(fracture, "disorders", "fracture.json: disorders must be a non-empty list");
        ValidateD100Table(disorders, "fracture.json", "disorders");
        ValidateD100Table(RequireArray(fracture, "trauma", "fracture.json: trauma must be a non-empty list"), "fracture.json", "trauma");
        ValidateD100Table(RequireArray(fracture, "shock", "fracture.json: shock must be a non-empty list"), "fracture.json", "shock", allowOver100: true);
        var ratings = RequireArray(fracture, "fear_ratings", "fracture.json: fear_ratings must be a non-empty list");
        if (ratings.GetArrayLength() == 0)
            throw new InvalidDataException("fracture.json: fear_ratings must be a non-empty list");
        var seenRatings = new HashSet<int>();
        foreach (var rating in ratings.EnumerateArray())
        {
            if (rating.ValueKind != JsonValueKind.Object)
                throw new InvalidDataException("fracture.json: fear_ratings entries need integer rating and modifier");
            var value = RequireInt(rating, "rating", "fracture.json: fear_ratings entries need integer rating and modifier");
            RequireInt(rating, "modifier", "fracture.json: fear_ratings entries need integer rating and modifier");
            if (!seenRatings.Add(value))
                throw new InvalidDataException($"fracture.json: duplicate fear rating {value}");
        }
        foreach (var disorder in disorders.EnumerateArray())
        {
            var id = RequireString(disorder, "id", "fracture.json");
            if (!disorder.TryGetProperty("modifiers", out var mods) || mods.ValueKind != JsonValueKind.Object
                || !mods.TryGetProperty("minor", out _) || !mods.TryGetProperty("severe", out _) || !mods.TryGetProperty("acute", out _)
                || mods.EnumerateObject().Count() != 3)
                throw new InvalidDataException($"fracture.json: '{id}' needs minor/severe/acute modifiers");
        }
    }

    /// <summary>Strict checks for the talent catalog and career-rank tables.</summary>
    public void ValidateProgressionData()
    {
        var talents = RequireEntries(_files["talents"], "talents", "talents.json");
        var talentIds = UniqueIds(talents, "talents.json", "talents");
        var charIds = UniqueIds(_files["characteristics"].GetProperty("characteristics"), "characteristics.json", "characteristics");
        var skillIds = UniqueIds(_files["skills"].GetProperty("skills"), "skills.json", "skills");
        foreach (var talent in talents.EnumerateArray())
        {
            foreach (var key in new[] { "id", "name", "category", "tier", "xp_cost", "prerequisites", "repeatable", "effects", "description" })
                if (!talent.TryGetProperty(key, out _))
                    throw new InvalidDataException($"talents.json: missing '{key}'");
            var id = RequireString(talent, "id", "talents.json");
            var category = RequireString(talent, "category", "talents.json");
            if (!TalentCategories.Contains(category))
                throw new InvalidDataException($"talents.json: '{id}' has unknown category");
            var tier = RequireInt(talent, "tier", $"talents.json: '{id}' tier must be 1-3");
            if (tier is < 1 or > 3)
                throw new InvalidDataException($"talents.json: '{id}' tier must be 1-3");
            if (RequireInt(talent, "xp_cost", $"talents.json: '{id}' needs a positive xp_cost") <= 0)
                throw new InvalidDataException($"talents.json: '{id}' needs a positive xp_cost");
            RequireBool(talent, "repeatable", $"talents.json: '{id}' repeatable must be a bool");
            if (talent.GetProperty("prerequisites").ValueKind != JsonValueKind.Object)
                throw new InvalidDataException($"talents.json: '{id}' prerequisites must be an object");
            if (talent.GetProperty("effects").ValueKind != JsonValueKind.Object)
                throw new InvalidDataException($"talents.json: '{id}' effects must be an object");
            if (talent.GetProperty("description").ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(talent.GetProperty("description").GetString()))
                throw new InvalidDataException($"talents.json: '{id}' needs a description");
        }
        foreach (var talent in talents.EnumerateArray())
        {
            var id = RequireString(talent, "id", "talents.json");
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
            if (prereq.TryGetProperty("min_rank", out var minRank)
                && (minRank.ValueKind != JsonValueKind.Number || !minRank.TryGetInt32(out var rankValue) || rankValue < 1))
                throw new InvalidDataException($"talents.json: '{id}' min_rank must be a positive integer");
        }

        var prog = _files["progression"];
        var ranks = RequireArray(prog, "career_ranks", "progression.json: career_ranks must be a non-empty list");
        if (ranks.GetArrayLength() == 0)
            throw new InvalidDataException("progression.json: career_ranks must be a non-empty list");
        int? previousMax = null;
        var rankCount = ranks.GetArrayLength();
        for (var i = 1; i <= rankCount; i++)
        {
            var band = ranks[i - 1];
            if (band.ValueKind != JsonValueKind.Object
                || RequireInt(band, "rank", $"progression.json: career_ranks[{i}] is malformed") != i)
                throw new InvalidDataException($"progression.json: career_ranks[{i}] is malformed");
            var xpMin = RequireInt(band, "xp_min", $"progression.json: career_ranks[{i}] is malformed");
            if (previousMax is not null && xpMin != previousMax + 1)
                throw new InvalidDataException($"progression.json: rank {i} xp_min must follow the previous rank");
            if (i < rankCount)
            {
                var xpMax = RequireInt(band, "xp_max", $"progression.json: rank {i} needs integer xp_max >= xp_min");
                if (xpMax < xpMin)
                    throw new InvalidDataException($"progression.json: rank {i} needs integer xp_max >= xp_min");
                previousMax = xpMax;
            }
            else if (!band.TryGetProperty("xp_max", out var lastMax) || lastMax.ValueKind != JsonValueKind.Null)
                throw new InvalidDataException("progression.json: the last career rank must leave xp_max open");
        }

        var charAdv = RequireObject(prog, "characteristic_advance", "progression.json: missing characteristic_advance");
        var maxAdvances = RequireInt(charAdv, "max_advances", "progression.json: max_advances must be an integer");
        if (maxAdvances <= 0)
            throw new InvalidDataException("progression.json: max_advances must be positive");
        RequireInt(charAdv, "bonus_per_advance", "progression.json: bonus_per_advance must be an integer");
        var costs = RequireObject(charAdv, "costs", "progression.json: characteristic_advance.costs must be an object");
        foreach (var aptitude in new[] { "primary", "secondary", "unaligned" })
        {
            var entries = RequireArray(costs, aptitude, $"progression.json: characteristic costs for {aptitude} must have {maxAdvances} entries");
            if (entries.GetArrayLength() != maxAdvances)
                throw new InvalidDataException($"progression.json: characteristic costs for {aptitude} must have {maxAdvances} entries");
            foreach (var cost in entries.EnumerateArray())
                if (cost.ValueKind != JsonValueKind.Number || !cost.TryGetInt32(out var value) || value <= 0)
                    throw new InvalidDataException($"progression.json: characteristic costs for {aptitude} must be positive integers");
        }
        var skillTrain = RequireObject(prog, "skill_training", "progression.json: missing skill_training");
        var maxTier = RequireInt(skillTrain, "max_tier", "progression.json: skill_training.max_tier must be an integer");
        if (maxTier <= 0)
            throw new InvalidDataException("progression.json: skill_training.max_tier must be positive");
        var skillCosts = RequireObject(skillTrain, "costs", "progression.json: skill_training.costs must be an object");
        foreach (var kind in new[] { "career", "non_career" })
        {
            var entries = RequireArray(skillCosts, kind, $"progression.json: skill costs for {kind} must have {maxTier} entries");
            if (entries.GetArrayLength() != maxTier)
                throw new InvalidDataException($"progression.json: skill costs for {kind} must have {maxTier} entries");
            foreach (var cost in entries.EnumerateArray())
                if (cost.ValueKind != JsonValueKind.Number || !cost.TryGetInt32(out var value) || value <= 0)
                    throw new InvalidDataException($"progression.json: skill costs for {kind} must be positive integers");
        }

        var careerIds = UniqueIds(_files["careers"].GetProperty("careers"), "careers.json", "careers");
        var titles = RequireObject(prog, "rank_titles", "progression.json: needs rank_titles and career_schemes objects");
        var schemes = RequireObject(prog, "career_schemes", "progression.json: needs rank_titles and career_schemes objects");
        foreach (var careerId in careerIds)
        {
            if (!titles.TryGetProperty(careerId, out var titleList) || titleList.ValueKind != JsonValueKind.Array || titleList.GetArrayLength() != rankCount)
                throw new InvalidDataException($"progression.json: '{careerId}' needs {rankCount} rank titles");
            foreach (var title in titleList.EnumerateArray())
                if (title.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(title.GetString()))
                    throw new InvalidDataException($"progression.json: '{careerId}' rank titles must be non-empty strings");
            if (!schemes.TryGetProperty(careerId, out var scheme) || scheme.ValueKind != JsonValueKind.Object)
                throw new InvalidDataException($"progression.json: missing career scheme for '{careerId}'");
            foreach (var cid in JsonHelpers.StringList(scheme, "primary_characteristics")
                         .Concat(JsonHelpers.StringList(scheme, "secondary_characteristics")))
                if (!charIds.Contains(cid))
                    throw new InvalidDataException($"progression.json: '{careerId}' lists unknown characteristic '{cid}'");
            var rankMap = RequireObject(scheme, "ranks", $"progression.json: '{careerId}' needs a ranks object");
            for (var rank = 1; rank <= rankCount; rank++)
            {
                if (!rankMap.TryGetProperty(rank.ToString(), out var entry) || entry.ValueKind != JsonValueKind.Object)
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
        foreach (var talent in talents.EnumerateArray())
        {
            var id = RequireString(talent, "id", "talents.json");
            if (talent.GetProperty("prerequisites").TryGetProperty("min_rank", out var minRank)
                && minRank.TryGetInt32(out var rankValue)
                && (rankValue < 1 || rankValue > rankCount))
                throw new InvalidDataException($"talents.json: '{id}' min_rank must be 1-{rankCount}");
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

    static JsonElement RequireEntries(JsonElement payload, string key, string filename)
    {
        if (payload.ValueKind != JsonValueKind.Object || !payload.TryGetProperty(key, out var list) || list.ValueKind != JsonValueKind.Array)
            throw new InvalidDataException($"{filename}: expected a top-level list under key '{key}'");
        return list;
    }

    static HashSet<string> UniqueIds(JsonElement list, string filename, string key)
    {
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var entry in list.EnumerateArray())
        {
            if (entry.ValueKind != JsonValueKind.Object || !entry.TryGetProperty("id", out var idEl) || idEl.ValueKind != JsonValueKind.String || string.IsNullOrEmpty(idEl.GetString()))
                throw new InvalidDataException($"{filename}: entry under '{key}' has no id");
            var id = idEl.GetString()!;
            if (!ids.Add(id))
                throw new InvalidDataException($"{filename}: duplicate id '{id}' under '{key}'");
        }
        return ids;
    }

    static JsonElement RequireObject(JsonElement parent, string key, string message)
    {
        if (!parent.TryGetProperty(key, out var value) || value.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException(message.Contains(':') ? message : $"{message}: missing {key}");
        return value;
    }

    static JsonElement RequireArray(JsonElement parent, string key, string message)
    {
        if (!parent.TryGetProperty(key, out var value) || value.ValueKind != JsonValueKind.Array)
            throw new InvalidDataException(message);
        return value;
    }

    static string RequireString(JsonElement obj, string key, string filename)
    {
        if (!obj.TryGetProperty(key, out var value) || value.ValueKind != JsonValueKind.String || string.IsNullOrEmpty(value.GetString()))
            throw new InvalidDataException($"{filename}: missing '{key}'");
        return value.GetString()!;
    }

    static int RequireInt(JsonElement obj, string key, string message)
    {
        if (!obj.TryGetProperty(key, out var value))
            throw new InvalidDataException(message);
        return RequireIntValue(value, message);
    }

    static int RequireIntValue(JsonElement value, string message)
    {
        if (value.ValueKind != JsonValueKind.Number || !value.TryGetInt32(out var number))
            throw new InvalidDataException(message);
        return number;
    }

    static void RequireBool(JsonElement obj, string key, string message)
    {
        if (!obj.TryGetProperty(key, out var value) || value.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
            throw new InvalidDataException(message);
    }

    static HashSet<string> StringSet(JsonElement parent, string key)
    {
        var result = new HashSet<string>(StringComparer.Ordinal);
        if (!parent.TryGetProperty(key, out var list) || list.ValueKind != JsonValueKind.Array)
            return result;
        foreach (var item in list.EnumerateArray())
            if (item.ValueKind == JsonValueKind.String && item.GetString() is { Length: > 0 } value)
                result.Add(value);
        return result;
    }

    static void ValidateThresholds(JsonElement payload, string filename, string terminalKey)
    {
        var thresholds = RequireArray(payload, "thresholds", $"{filename}: thresholds must be a non-empty list");
        if (thresholds.GetArrayLength() == 0)
            throw new InvalidDataException($"{filename}: thresholds must be a non-empty list");
        var meterMin = payload.TryGetProperty("min", out var minEl) ? RequireIntValue(minEl, $"{filename}: meter min/max must be integers with min <= max") : 0;
        var meterMax = payload.TryGetProperty("max", out var maxEl) ? RequireIntValue(maxEl, $"{filename}: meter min/max must be integers with min <= max") : 100;
        int? previous = null;
        foreach (var entry in thresholds.EnumerateArray())
        {
            var value = RequireIntValue(entry, $"{filename}: thresholds must be integers");
            if (previous is not null && value <= previous)
                throw new InvalidDataException($"{filename}: thresholds must be strictly increasing");
            if (value < meterMin || value > meterMax)
                throw new InvalidDataException($"{filename}: threshold {value} is outside the meter range");
            previous = value;
        }
        var terminal = RequireInt(payload, terminalKey, $"{filename}: {terminalKey} must be an integer inside the meter range");
        if (terminal < meterMin || terminal > meterMax)
            throw new InvalidDataException($"{filename}: {terminalKey} must be an integer inside the meter range");
    }

    static void ValidateStages(JsonElement payload, string filename)
    {
        var stages = RequireArray(payload, "stages", $"{filename}: stages must be a non-empty list");
        if (stages.GetArrayLength() == 0)
            throw new InvalidDataException($"{filename}: stages must be a non-empty list");
        var covered = new HashSet<int>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var stage in stages.EnumerateArray())
        {
            if (stage.ValueKind != JsonValueKind.Object)
                throw new InvalidDataException($"{filename}: stage entries must be objects");
            var id = RequireString(stage, "id", filename);
            if (!seen.Add(id))
                throw new InvalidDataException($"{filename}: duplicate stage id '{id}'");
            var min = RequireInt(stage, "min", $"{filename}: stage '{id}' has a bad range");
            var max = RequireInt(stage, "max", $"{filename}: stage '{id}' has a bad range");
            if (min > max)
                throw new InvalidDataException($"{filename}: stage '{id}' has a bad range");
            for (var n = min; n <= max; n++)
                if (!covered.Add(n))
                    throw new InvalidDataException($"{filename}: stage ranges overlap at {n}");
            if (!stage.TryGetProperty("label", out var label) || label.ValueKind != JsonValueKind.String || string.IsNullOrEmpty(label.GetString()))
                throw new InvalidDataException($"{filename}: stage '{id}' needs a label");
        }
        var meterMin = payload.TryGetProperty("min", out var minEl) ? RequireIntValue(minEl, $"{filename}: meter min/max must be integers with min <= max") : 0;
        var meterMax = payload.TryGetProperty("max", out var maxEl) ? RequireIntValue(maxEl, $"{filename}: meter min/max must be integers with min <= max") : 100;
        if (meterMin > meterMax)
            throw new InvalidDataException($"{filename}: meter min/max must be integers with min <= max");
        if (!covered.SetEquals(Enumerable.Range(meterMin, meterMax - meterMin + 1)))
            throw new InvalidDataException($"{filename}: stages must cover {meterMin}-{meterMax}");
    }

    static void ValidateD100Table(JsonElement entries, string filename, string key, bool allowOver100 = false)
    {
        if (entries.ValueKind != JsonValueKind.Array || entries.GetArrayLength() == 0)
            throw new InvalidDataException($"{filename}: '{key}' must be a non-empty list");
        var covered = new HashSet<int>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var ceiling = allowOver100 ? 999 : 100;
        foreach (var entry in entries.EnumerateArray())
        {
            if (entry.ValueKind != JsonValueKind.Object || !entry.TryGetProperty("id", out var idEl) || idEl.ValueKind != JsonValueKind.String)
                throw new InvalidDataException($"{filename}: '{key}' entry missing id");
            var id = idEl.GetString()!;
            if (!seen.Add(id))
                throw new InvalidDataException($"{filename}: duplicate {key} id '{id}'");
            var min = RequireInt(entry, "min", $"{filename}: {key} '{id}' has a bad min/max band");
            var max = RequireInt(entry, "max", $"{filename}: {key} '{id}' has a bad min/max band");
            if (min < 1 || max < min || max > ceiling)
                throw new InvalidDataException($"{filename}: {key} '{id}' has a bad min/max band");
            for (var n = min; n <= max; n++)
            {
                if (n <= 100 && !covered.Add(n))
                    throw new InvalidDataException($"{filename}: {key} bands overlap at {n}");
                if (n > 100)
                    covered.Add(n);
            }
        }
        if (!allowOver100)
        {
            for (var n = 1; n <= 100; n++)
                if (!covered.Contains(n))
                    throw new InvalidDataException($"{filename}: {key} does not cover d100 roll {n}");
        }
        else if (!covered.Contains(1) || !covered.Contains(100))
            throw new InvalidDataException($"{filename}: {key} must cover 1-100 and may extend above 100");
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

    public static string StringOr(JsonElement entry, string property, string fallback)
        => entry.TryGetProperty(property, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? fallback : fallback;

    public static bool BoolOr(JsonElement entry, string property, bool fallback)
        => entry.TryGetProperty(property, out var v) ? v.GetBoolean() : fallback;
}

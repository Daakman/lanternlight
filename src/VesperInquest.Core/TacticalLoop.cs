using System.Text.Json;
using System.Text.RegularExpressions;

namespace VesperInquest.Core;

/// <summary>Tactical turn-order, action economy, and encounter loop.
/// Ported from prototype/tactical_loop.py. Loads data/turn_order.json on its own.</summary>
public static partial class TacticalLoop
{
    public static readonly string[] RequiredActions =
    [
        "half_move", "full_move", "aim_half", "aim_full", "standard_attack",
        "semi_burst", "full_burst", "charge",
        "defensive_stance", "reload", "clear_jam", "use_power", "disengage", "delay", "end_turn",
    ];
    public static readonly string[] RequiredReactions = ["dodge", "parry", "opportunity_attack"];
    public static readonly string[] RequiredAiRoles = ["skirmisher", "bruiser", "marksman", "acolyte_caster"];
    public static readonly string[] Statuses = ["active", "victory", "defeat", "retreated"];
    public static readonly string[] RequiredConditions = ["burning", "bleeding", "stunned", "pinned"];
    public static readonly string[] HitLocations = ["head", "right_arm", "left_arm", "body", "right_leg", "left_leg"];
    public static readonly string[] DamageTypes = ["impact", "rending", "energy", "explosive"];
    public const string DefaultDamageType = "impact";
    private static readonly (int Min, int Max, string Location)[] DefaultHitLocations =
    [
        (1, 1, "head"), (2, 2, "right_arm"), (3, 3, "left_arm"),
        (4, 6, "body"), (7, 8, "right_leg"), (9, 10, "left_leg"),
    ];
    private static readonly Dictionary<string, Dictionary<string, int>> DefaultFiringModes = new(StringComparer.Ordinal)
    {
        ["single"] = new() { ["modifier"] = 0, ["margin_per_extra_hit"] = 0, ["jam_threshold"] = 96 },
        ["semi"] = new() { ["modifier"] = 5, ["margin_per_extra_hit"] = 20, ["jam_threshold"] = 94 },
        ["full"] = new() { ["modifier"] = 0, ["margin_per_extra_hit"] = 15, ["jam_threshold"] = 94 },
    };
    private static readonly Dictionary<string, string[]> DefaultBurstProgression = new(StringComparer.Ordinal)
    {
        ["head"] = ["head", "body", "arm", "body", "leg", "body"],
        ["right_arm"] = ["arm", "body", "head", "body", "arm", "leg"],
        ["left_arm"] = ["arm", "body", "head", "body", "arm", "leg"],
        ["body"] = ["body", "arm", "body", "leg", "head", "body"],
        ["right_leg"] = ["leg", "body", "arm", "body", "head", "leg"],
        ["left_leg"] = ["leg", "body", "arm", "body", "head", "leg"],
    };
    private static readonly Regex DamageRe = new(@"^(\d+)d(\d+)([+-]\d+)?$", RegexOptions.Compiled);
    private static TurnOrderCatalog? _cached;
    private static TacticalCombatCatalog? _combatCatalog;
    private static string? _combatCatalogDir;
    private static string? _boundDataDir;

    public static void Require(bool condition, string code, string message)
    {
        if (!condition) throw new TacticalLoopException(code, message);
    }

    internal static void ValidateInt32Tree(object? value, string path)
    {
        switch (value)
        {
            case null:
            case string:
            case bool:
            case int:
                return;
            case long l:
                Require(l >= int.MinValue && l <= int.MaxValue, "invalid_state", $"{path} is out of range");
                return;
            case uint u:
                Require(u <= int.MaxValue, "invalid_state", $"{path} is out of range");
                return;
            case Dictionary<string, object?> dict:
                foreach (var pair in dict)
                    ValidateInt32Tree(pair.Value, path + "." + pair.Key);
                return;
            case List<object?> list:
                for (var i = 0; i < list.Count; i++)
                    ValidateInt32Tree(list[i], path);
                return;
            default:
                return;
        }
    }

    public static int AsInt(JsonElement obj, string name, string code, string message)
    {
        Require(obj.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out _),
            code, message);
        return obj.GetProperty(name).GetInt32();
    }

    public static int AsIntOr(JsonElement obj, string name, int fallback) =>
        obj.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var n)
            ? n : fallback;

    /// <summary>Reads an integer under its current key, falling back to a
    /// pre-rename key so saved tactical state from before the characteristic
    /// rename still loads. Throws the same error as <see cref="AsInt"/> when
    /// neither key is present.</summary>
    public static int AsIntLegacy(JsonElement obj, string current, string legacy, string code, string message) =>
        obj.TryGetProperty(current, out _) ? AsInt(obj, current, code, message) : AsInt(obj, legacy, code, message);

    public static bool AsBoolOr(JsonElement obj, string name, bool fallback)
    {
        if (!obj.TryGetProperty(name, out var value) || value.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
            return fallback;
        return value.GetBoolean();
    }

    public static int CharacteristicBonus(int value)
    {
        Require(value >= 1, "invalid_characteristic", "characteristic must be an integer >= 1");
        return (value - 1) / 10;
    }

    public static string DefaultDataDir()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            var candidate = Path.Combine(dir.FullName, "data", "turn_order.json");
            if (File.Exists(candidate))
                return Path.Combine(dir.FullName, "data");
            dir = dir.Parent;
        }
        throw new FileNotFoundException("could not locate data/turn_order.json from " + AppContext.BaseDirectory);
    }

    public static TurnOrderCatalog LoadTurnOrder(string? path = null)
    {
        var target = path ?? Path.Combine(DefaultDataDir(), "turn_order.json");
        using var doc = JsonDocument.Parse(File.ReadAllText(target));
        var validated = ValidateTurnOrder(doc.RootElement.Clone());
        if (path is null) _cached = validated;
        return validated;
    }

    public static TurnOrderCatalog Catalog(TurnOrderCatalog? catalog) => catalog ?? _cached ?? LoadTurnOrder();

    public static void BindDataDirectory(string? dataDir)
    {
        _boundDataDir = string.IsNullOrWhiteSpace(dataDir) ? null : dataDir;
        _combatCatalog = null;
        _combatCatalogDir = null;
    }

    static string ResolveCombatDataDir(string? dataDir)
    {
        if (!string.IsNullOrWhiteSpace(dataDir)) return dataDir;
        if (!string.IsNullOrWhiteSpace(_boundDataDir) && File.Exists(Path.Combine(_boundDataDir, "combat.json")))
            return _boundDataDir;
        return DefaultDataDir();
    }

    public static JsonElement BoundMaps() =>
        TacticalGrid.LoadTacticalMaps(Path.Combine(ResolveCombatDataDir(null), "tactical_maps.json"));

    public static TacticalCombatCatalog CombatCatalog(string? dataDir = null)
    {
        var root = Path.GetFullPath(ResolveCombatDataDir(dataDir));
        if (_combatCatalog is { } cached && string.Equals(_combatCatalogDir, root, StringComparison.Ordinal))
            return cached;
        _combatCatalog = TacticalCombatCatalog.Load(root);
        _combatCatalogDir = root;
        return _combatCatalog;
    }

    public static string NormalizeDamageType(string? damageType)
    {
        var value = string.IsNullOrWhiteSpace(damageType) ? DefaultDamageType : damageType.Trim().ToLowerInvariant();
        return DamageTypes.Contains(value) ? value : DefaultDamageType;
    }

    public static int MaxCriticalDamage()
    {
        try { return CombatCatalog().MaxCriticalDamage; }
        catch (IOException) { return 10; }
    }

    public static int ClampCriticalSeverity(int severity) => Math.Clamp(severity, 1, MaxCriticalDamage());

    /// <summary>Wound Severity lookup: the cumulative critical total selects a
    /// band from `data/criticals.json` wound_severity_bands; the struck
    /// location alone selects the effect for that band; the damage type may
    /// add at most one rider condition. Severity is clamped to 1..max.</summary>
    public static CriticalInjuryResult? LookupCriticalInjury(string damageType, string location, int severity)
    {
        damageType = NormalizeDamageType(damageType);
        location = string.IsNullOrWhiteSpace(location) ? "body" : location;
        severity = ClampCriticalSeverity(severity);
        TacticalCombatCatalog catalog;
        try { catalog = CombatCatalog(); }
        catch (IOException) { return null; }
        var band = catalog.WoundSeverityBands.FirstOrDefault(b =>
            severity >= b.Min && (b.Max is null || severity <= b.Max));
        if (band is null) return null;
        IReadOnlyDictionary<string, object?> effects = new Dictionary<string, object?>(StringComparer.Ordinal);
        if (catalog.LocationEffects.TryGetValue(location, out var byBand)
            && byBand.TryGetValue(band.Id, out var locationEffects))
            effects = locationEffects;
        var description = catalog.LocationDescriptions.TryGetValue(location, out var locDesc) && locDesc.Length > 0
            ? locDesc
            : band.Description;
        string? rider = catalog.DamageTypeRiders.TryGetValue(damageType, out var mapped) ? mapped : null;
        return new CriticalInjuryResult
        {
            Severity = severity,
            Band = band.Id,
            BandLabel = band.Label,
            Location = location,
            DamageType = damageType,
            Rider = rider,
            Description = description,
            Effects = CriticalInjuryEffects.FromDictionary(effects.ToDictionary(kv => kv.Key, kv => kv.Value)),
            InstantDeath = band.InstantDeath,
            Fatal = band.InstantDeath,
        };
    }

    public static uint LcgMask(TurnOrderCatalog catalog) =>
        (uint)catalog.Rules.Lcg.ModulusMask;

    public static uint LcgNext(uint state, TurnOrderCatalog? catalog = null)
    {
        Catalog(catalog);
        return Lcg.LcgNext(state);
    }

    public static uint LcgNext(long state, TurnOrderCatalog? catalog = null) =>
        LcgNext((uint)state, catalog);

    public static uint Fnv1a32(string text, TurnOrderCatalog? catalog = null)
    {
        Catalog(catalog);
        return Lcg.Fnv1a32(text);
    }

    public static TurnOrderCatalog ValidateTurnOrder(JsonElement payload)
    {
        Require(payload.ValueKind == JsonValueKind.Object, "invalid_payload", "turn_order.json must be an object");
        Require(payload.TryGetProperty("schema_version", out var schema) && schema.GetInt32() == 1, "invalid_schema", "schema_version must be 1");
        Require(payload.TryGetProperty("lcg", out var lcg) && lcg.ValueKind == JsonValueKind.Object, "invalid_lcg", "lcg constants are required");
        foreach (var key in new[] { "multiplier", "increment", "modulus_mask", "fnv_offset", "fnv_prime" })
            Require(lcg.TryGetProperty(key, out var n) && n.ValueKind == JsonValueKind.Number, "invalid_lcg", $"lcg.{key} must be an integer");
        Require(lcg.GetProperty("multiplier").GetInt32() == 1664525, "invalid_lcg", "lcg.multiplier must match the shared 32-bit LCG");
        Require(lcg.GetProperty("increment").GetInt32() == 1013904223, "invalid_lcg", "lcg.increment must match the shared 32-bit LCG");
        Require(lcg.GetProperty("modulus_mask").GetInt64() == 4294967295, "invalid_lcg", "lcg.modulus_mask must be 2^32-1");

        Require(payload.TryGetProperty("player_factions", out var factions) && factions.ValueKind == JsonValueKind.Array && factions.GetArrayLength() > 0,
            "invalid_factions", "player_factions must be a non-empty list");
        Require(payload.GetProperty("statuses").EnumerateArray().Select(v => v.GetString()).SequenceEqual(Statuses),
            "invalid_statuses", "statuses must be active, victory, defeat, retreated");

        var initiative = payload.GetProperty("initiative");
        Require(initiative.GetProperty("die_sides").GetInt32() == 10, "invalid_initiative", "initiative die_sides must be 10");
        Require(initiative.GetProperty("use_agility_bonus").GetBoolean(), "invalid_initiative", "use_agility_bonus must be true");
        Require(initiative.GetProperty("surprise_modifier").ValueKind == JsonValueKind.Number, "invalid_initiative", "surprise_modifier must be an integer");
        Require(initiative.GetProperty("talent_modifiers").ValueKind == JsonValueKind.Object, "invalid_initiative", "talent_modifiers must be an object");
        Require(initiative.GetProperty("tie_break").EnumerateArray().Select(v => v.GetString())
            .SequenceEqual(new[] { "initiative", "agility", "player_faction_first", "unit_id" }),
            "invalid_initiative", "tie_break order is locked");

        var economy = payload.GetProperty("action_economy");
        Require(economy.GetProperty("half_actions_per_turn").GetInt32() == 2, "invalid_economy", "half_actions_per_turn must be 2");
        Require(economy.GetProperty("full_action_half_cost").GetInt32() == 2, "invalid_economy", "full_action_half_cost must be 2");
        Require(economy.GetProperty("reactions_per_round").GetInt32() == 1, "invalid_economy", "reactions_per_round must be 1");

        var movement = payload.GetProperty("movement");
        Require(movement.GetProperty("minimum_points").GetInt32() >= 1, "invalid_movement", "minimum_points must be >= 1");
        Require(movement.GetProperty("half_move_uses_agility_bonus").GetBoolean(), "invalid_movement", "half_move_uses_agility_bonus must be true");
        Require(movement.GetProperty("full_move_multiplier").GetInt32() == 2, "invalid_movement", "full_move_multiplier must be 2");
        Require(movement.GetProperty("charge_multiplier").GetInt32() == 2, "invalid_movement", "charge_multiplier must be 2");
        Require(movement.GetProperty("disengage_uses_half_move").GetBoolean(), "invalid_movement", "disengage_uses_half_move must be true");

        var actions = payload.GetProperty("actions");
        foreach (var actionId in RequiredActions)
        {
            Require(actions.TryGetProperty(actionId, out var entry) && entry.ValueKind == JsonValueKind.Object, "invalid_actions", $"missing action {actionId}");
            Require(entry.GetProperty("id").GetString() == actionId, "invalid_actions", $"action {actionId} id mismatch");
            var cost = entry.GetProperty("cost").GetString();
            Require(cost is "half" or "full" or "free", "invalid_actions", $"{actionId} cost is invalid");
            var expected = cost == "half" ? 1 : cost == "full" ? 2 : 0;
            Require(entry.GetProperty("half_actions").GetInt32() == expected, "invalid_actions", $"{actionId} half_actions must match its cost");
        }

        var reactions = payload.GetProperty("reactions");
        foreach (var reactionId in RequiredReactions)
        {
            Require(reactions.TryGetProperty(reactionId, out var entry) && entry.ValueKind == JsonValueKind.Object, "invalid_reactions", $"missing reaction {reactionId}");
            Require(entry.GetProperty("id").GetString() == reactionId, "invalid_reactions", $"reaction {reactionId} id mismatch");
            Require(entry.GetProperty("characteristic").ValueKind == JsonValueKind.String, "invalid_reactions", $"{reactionId} characteristic is required");
            Require(entry.GetProperty("modifier").ValueKind == JsonValueKind.Number, "invalid_reactions", $"{reactionId} modifier must be an integer");
        }

        var combat = payload.GetProperty("combat");
        Require(combat.GetProperty("melee_range").GetInt32() == 1, "invalid_combat", "melee_range must be 1");
        Require(combat.GetProperty("cover_adds_armour").ValueKind is JsonValueKind.True or JsonValueKind.False, "invalid_combat", "cover_adds_armour must be a boolean");
        Require(combat.GetProperty("minimum_damage").ValueKind == JsonValueKind.Number, "invalid_combat", "minimum_damage must be an integer");
        Require(combat.GetProperty("ai_auto_react").ValueKind is JsonValueKind.True or JsonValueKind.False, "invalid_combat", "ai_auto_react must be a boolean");

        var conditions = payload.GetProperty("conditions");
        foreach (var conditionId in RequiredConditions)
        {
            Require(conditions.TryGetProperty(conditionId, out var entry) && entry.ValueKind == JsonValueKind.Object, "invalid_conditions", $"missing condition {conditionId}");
            Require(entry.GetProperty("id").GetString() == conditionId, "invalid_conditions", $"condition {conditionId} id mismatch");
            var tick = entry.GetProperty("tick").GetString();
            Require(tick is "none" or "damage" or "damage_die" or "decrement", "invalid_conditions", $"{conditionId} tick is invalid");
            foreach (var flag in new[] { "can_act", "can_move", "skip_turn" })
                Require(entry.GetProperty(flag).ValueKind is JsonValueKind.True or JsonValueKind.False, "invalid_conditions", $"{conditionId} {flag} must be a boolean");
        }

        var hazards = payload.GetProperty("hazards");
        foreach (var flag in new[] { "apply_on_turn_start", "apply_condition", "soak_with_toughness" })
            Require(hazards.GetProperty(flag).ValueKind is JsonValueKind.True or JsonValueKind.False, "invalid_hazards", $"{flag} must be a boolean");

        var ai = payload.GetProperty("ai");
        Require(ai.GetProperty("roles").EnumerateArray().Select(v => v.GetString()).SequenceEqual(RequiredAiRoles),
            "invalid_ai", "ai.roles must be skirmisher, bruiser, marksman, acolyte_caster");
        foreach (var mapped in ai.GetProperty("bestiary_role_map").EnumerateObject())
            Require(RequiredAiRoles.Contains(mapped.Value.GetString()), "invalid_ai", $"bestiary role {mapped.Name} maps to unknown {mapped.Value.GetString()}");
        foreach (var bandId in new[] { "engaged", "short", "medium", "long" })
        {
            var band = ai.GetProperty("distance_bands").GetProperty(bandId);
            var lo = band.GetProperty("min").GetInt32();
            var hi = band.GetProperty("max").GetInt32();
            Require(lo >= 1 && lo <= hi, "invalid_ai", $"{bandId} has an invalid span");
        }
        foreach (var role in RequiredAiRoles)
            foreach (var bandId in new[] { "engaged", "short", "medium", "long" })
                Require(!string.IsNullOrEmpty(ai.GetProperty("intents").GetProperty(role).GetProperty(bandId).GetString()),
                    "invalid_ai", $"{role}.{bandId} intent is required");
        Require(!string.IsNullOrEmpty(ai.GetProperty("fallback_intent").GetString()), "invalid_ai", "fallback_intent is required");
        Require(ai.GetProperty("low_health_percent").ValueKind == JsonValueKind.Number, "invalid_ai", "low_health_percent must be an integer");
        return new TurnOrderCatalog(payload, TurnOrderRules.Parse(payload));
    }

    public static bool IsPlayerFaction(string faction, TurnOrderCatalog? catalog = null) =>
        Catalog(catalog).Rules.IsPlayerFaction(faction);

    private static uint MixSeed(int seed, string mapId, TurnOrderCatalog catalog)
    {
        var mask = LcgMask(catalog);
        return (((uint)seed & mask) ^ Fnv1a32(mapId, catalog)) & mask;
    }

    private static (int Count, int Sides, int Bonus) ParseDamage(string expression)
    {
        var match = DamageRe.Match(expression);
        Require(match.Success, "invalid_damage", $"bad damage expression {expression}");
        return (int.Parse(match.Groups[1].Value), int.Parse(match.Groups[2].Value),
            match.Groups[3].Success ? int.Parse(match.Groups[3].Value) : 0);
    }

    private static int RollExpression(TurnOrderRng rng, string expression)
    {
        var (count, sides, bonus) = ParseDamage(expression);
        var total = bonus;
        for (var i = 0; i < count; i++) total += rng.Die(sides);
        return total;
    }

    private static void Log(TacticalEncounterState state, Dictionary<string, object?> entry) => state.CombatLog.Add(entry);

    private static void SyncPositions(TacticalEncounterState state)
    {
        foreach (var (unitId, combatant) in state.Combatants)
        {
            if (!state.Board.Units.TryGetValue(unitId, out var unit)) continue;
            combatant.X = unit.X;
            combatant.Y = unit.Y;
            combatant.Facing = unit.Facing;
            combatant.Dead = combatant.Dead || combatant.CriticalDamage >= combatant.MaxCriticalDamage;
            combatant.Alive = combatant.Alive && !combatant.Dead && combatant.Wounds > 0;
            unit.Alive = !combatant.Dead;
            unit.Fighting = combatant.Alive;
        }
    }

    private static int InitiativeScore(LoopCombatant combatant, int roll, TurnOrderCatalog catalog)
    {
        var score = roll;
        if (catalog.Rules.Initiative.UseAgilityBonus)
            score += CharacteristicBonus(combatant.Agility);
        foreach (var talentId in combatant.Talents)
        {
            if (catalog.Rules.Initiative.TalentModifiers.TryGetValue(talentId, out var bonus))
                score += bonus;
            else
            {
                var norm = TalentRules.Norm(talentId);
                foreach (var pair in catalog.Rules.Initiative.TalentModifiers)
                {
                    if (TalentRules.Norm(pair.Key) == norm)
                    {
                        score += pair.Value;
                        break;
                    }
                }
            }
        }
        if (combatant.Surprised)
            score += catalog.Rules.Initiative.SurpriseModifier;
        return score;
    }

    private static List<string> SortInitiative(List<LoopCombatant> combatants, TurnOrderCatalog catalog)
    {
        return combatants
            .OrderByDescending(c => c.Initiative)
            .ThenByDescending(c => c.Agility)
            .ThenBy(c => IsPlayerFaction(c.Faction, catalog) ? 0 : 1)
            .ThenBy(c => c.Id, StringComparer.Ordinal)
            .Select(c => c.Id)
            .ToList();
    }

    public static TacticalEncounterState StartTacticalEncounter(
        string mapId, IEnumerable<JsonElement> combatants, int seed,
        TurnOrderCatalog? catalog = null, JsonElement? gridCatalog = null)
    {
        var data = Catalog(catalog);
        var grid = gridCatalog ?? BoundMaps();
        var parsed = combatants.Select(LoopCombatant.FromJson).ToList();
        return StartTacticalEncounter(mapId, parsed, seed, data, grid);
    }

    public static TacticalEncounterState StartTacticalEncounter(
        string mapId, IReadOnlyList<LoopCombatant> combatants, int seed,
        TurnOrderCatalog? catalog = null, JsonElement? gridCatalog = null)
    {
        var data = Catalog(catalog);
        var grid = gridCatalog ?? BoundMaps();
        Require(combatants.Count > 0, "invalid_roster", "combatants must be a non-empty list");
        var board = TacticalBoard.FromMap(mapId, grid);
        var parsed = new List<LoopCombatant>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var source in combatants)
        {
            var combatant = source;
            Require(seen.Add(combatant.Id), "duplicate_id", $"duplicate combatant {combatant.Id}");
            if (combatant.MaxCriticalDamage <= 0) combatant.MaxCriticalDamage = MaxCriticalDamage();
            combatant.WeaponDamageType = NormalizeDamageType(combatant.WeaponDamageType);
            combatant.Dead = combatant.Dead || combatant.CriticalDamage >= combatant.MaxCriticalDamage;
            combatant.Alive = combatant.Wounds > 0 && !combatant.Dead;
            if (combatant.Wounds <= 0 && !combatant.Conditions.Contains("downed"))
                combatant.Conditions.Add("downed");
            combatant.CarriedDamageConditions = combatant.Conditions
                .Where(id => data.Rules.TryCondition(id, out var rules) && rules.Tick is "damage" or "damage_die")
                .Distinct(StringComparer.Ordinal)
                .ToList();
            ReadyWeapon(combatant);
            parsed.Add(combatant);
            board.PlaceUnit(new GridUnit
            {
                Id = combatant.Id,
                Faction = combatant.Faction,
                X = combatant.X,
                Y = combatant.Y,
                MovementPoints = HalfMovePoints(combatant, data),
                Facing = combatant.Facing,
                Alive = !combatant.Dead,
                Fighting = combatant.Alive,
            }, grid);
        }
        var rng = new TurnOrderRng(MixSeed(seed, mapId, data), data);
        foreach (var combatant in parsed.OrderBy(c => c.Id, StringComparer.Ordinal))
        {
            var roll = rng.Die(data.Rules.Initiative.DieSides);
            if (TalentRules.CombatEffectFlag(combatant.Talents, "reroll_initiative"))
            {
                var side = new TurnOrderRng(MixSeed(seed, mapId + ":" + combatant.Id + ":read_the_room", data), data);
                side.Die(data.Rules.Initiative.DieSides);
                side.Die(data.Rules.Initiative.DieSides);
                var second = side.Die(data.Rules.Initiative.DieSides);
                combatant.InitiativeReroll = second;
                if (second > roll) roll = second;
            }
            combatant.InitiativeRoll = roll;
            combatant.Initiative = InitiativeScore(combatant, roll, data);
        }
        var order = SortInitiative(parsed, data);
        var state = new TacticalEncounterState
        {
            RoundNumber = 1,
            TurnIndex = 0,
            InitiativeOrder = order,
            Board = board,
            Combatants = parsed.ToDictionary(c => c.Id, StringComparer.Ordinal),
            CombatLog = [],
            Status = "active",
            RngState = rng.State,
            TurnBegun = false,
            MapId = mapId,
            Seed = seed,
        };
        SyncPositions(state);
        Log(state, new Dictionary<string, object?> { ["type"] = "encounter_start", ["map_id"] = mapId, ["seed"] = seed, ["order"] = order.ToList() });
        RefreshStatus(state, data);
        if (state.Status == "active")
            BeginTurn(state, data, grid);
        return state;
    }

    public static string SerializeEncounter(TacticalEncounterState state) =>
        JsonSerializer.Serialize(state.ToDictionary());

    public static TacticalEncounterState DeserializeEncounter(string blob, TurnOrderCatalog? catalog = null, JsonElement? gridCatalog = null, string? dataDir = null)
    {
        using var doc = JsonDocument.Parse(blob);
        return TacticalEncounterState.FromJson(doc.RootElement.Clone(), catalog, gridCatalog, dataDir);
    }

    public static RetreatResult RetreatEncounter(TacticalEncounterState state)
    {
        state.Status = "retreated";
        state.TurnBegun = false;
        Log(state, new Dictionary<string, object?> { ["type"] = "retreated" });
        return new RetreatResult { Ok = true, Status = state.Status };
    }
}

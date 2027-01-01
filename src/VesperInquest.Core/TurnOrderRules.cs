using System.Text.Json;

namespace VesperInquest.Core;

/// <summary>Immutable typed catalog parsed once from <c>data/turn_order.json</c>.</summary>
public sealed class TurnOrderRules
{
    public int SchemaVersion { get; }
    public TurnOrderLcgRules Lcg { get; }
    public IReadOnlyList<string> PlayerFactions { get; }
    public IReadOnlyList<string> Statuses { get; }
    public TurnOrderInitiativeRules Initiative { get; }
    public TurnOrderActionEconomyRules ActionEconomy { get; }
    public TurnOrderMovementRules Movement { get; }
    public IReadOnlyDictionary<string, TurnOrderActionRules> Actions { get; }
    public IReadOnlyDictionary<string, TurnOrderReactionRules> Reactions { get; }
    public TurnOrderCombatRules Combat { get; }
    public IReadOnlyDictionary<string, TurnOrderConditionRules> Conditions { get; }
    public TurnOrderHazardRules Hazards { get; }
    public TurnOrderAiRules Ai { get; }

    TurnOrderRules(
        int schemaVersion,
        TurnOrderLcgRules lcg,
        IReadOnlyList<string> playerFactions,
        IReadOnlyList<string> statuses,
        TurnOrderInitiativeRules initiative,
        TurnOrderActionEconomyRules actionEconomy,
        TurnOrderMovementRules movement,
        IReadOnlyDictionary<string, TurnOrderActionRules> actions,
        IReadOnlyDictionary<string, TurnOrderReactionRules> reactions,
        TurnOrderCombatRules combat,
        IReadOnlyDictionary<string, TurnOrderConditionRules> conditions,
        TurnOrderHazardRules hazards,
        TurnOrderAiRules ai)
    {
        SchemaVersion = schemaVersion;
        Lcg = lcg;
        PlayerFactions = playerFactions;
        Statuses = statuses;
        Initiative = initiative;
        ActionEconomy = actionEconomy;
        Movement = movement;
        Actions = actions;
        Reactions = reactions;
        Combat = combat;
        Conditions = conditions;
        Hazards = hazards;
        Ai = ai;
    }

    public TurnOrderActionRules Action(string actionId)
    {
        if (Actions.TryGetValue(actionId, out var action)) return action;
        throw new TacticalLoopException("unknown_action", $"unknown action {actionId}");
    }

    public bool TryAction(string actionId, out TurnOrderActionRules action) =>
        Actions.TryGetValue(actionId, out action!);

    public TurnOrderReactionRules Reaction(string reactionId)
    {
        if (Reactions.TryGetValue(reactionId, out var reaction)) return reaction;
        throw new TacticalLoopException("unknown_reaction", $"unknown reaction {reactionId}");
    }

    public bool TryReaction(string reactionId, out TurnOrderReactionRules reaction) =>
        Reactions.TryGetValue(reactionId, out reaction!);

    public bool TryCondition(string conditionId, out TurnOrderConditionRules rules) =>
        Conditions.TryGetValue(conditionId, out rules!);

    public bool IsPlayerFaction(string faction) =>
        PlayerFactions.Contains(faction, StringComparer.Ordinal);

    public static TurnOrderRules Parse(JsonElement payload)
    {
        TacticalLoop.Require(payload.ValueKind == JsonValueKind.Object, "invalid_payload", "turn_order.json must be an object");
        var lcgEl = RequireObject(payload, "lcg", "invalid_lcg", "lcg constants are required");
        var lcg = new TurnOrderLcgRules(
            RequireInt(lcgEl, "multiplier", "invalid_lcg", "lcg.multiplier must be an integer"),
            RequireInt(lcgEl, "increment", "invalid_lcg", "lcg.increment must be an integer"),
            RequireInt64(lcgEl, "modulus_mask", "invalid_lcg", "lcg.modulus_mask must be an integer"),
            RequireInt64(lcgEl, "fnv_offset", "invalid_lcg", "lcg.fnv_offset must be an integer"),
            RequireInt(lcgEl, "fnv_prime", "invalid_lcg", "lcg.fnv_prime must be an integer"));

        var initiativeEl = RequireObject(payload, "initiative", "invalid_initiative", "initiative rules are required");
        var talentModifiers = new Dictionary<string, int>(StringComparer.Ordinal);
        if (initiativeEl.TryGetProperty("talent_modifiers", out var talents) && talents.ValueKind == JsonValueKind.Object)
        {
            foreach (var prop in talents.EnumerateObject())
            {
                TacticalLoop.Require(prop.Value.ValueKind == JsonValueKind.Number && prop.Value.TryGetInt32(out _),
                    "invalid_initiative", $"talent modifier {prop.Name} must be an integer");
                talentModifiers[prop.Name] = prop.Value.GetInt32();
            }
        }
        var initiative = new TurnOrderInitiativeRules(
            RequireInt(initiativeEl, "die_sides", "invalid_initiative", "initiative die_sides must be an integer"),
            RequireBool(initiativeEl, "use_agility_bonus", "invalid_initiative", "use_agility_bonus must be a boolean"),
            RequireInt(initiativeEl, "surprise_modifier", "invalid_initiative", "surprise_modifier must be an integer"),
            talentModifiers,
            StringList(initiativeEl, "tie_break"));

        var economyEl = RequireObject(payload, "action_economy", "invalid_economy", "action_economy is required");
        var economy = new TurnOrderActionEconomyRules(
            RequireInt(economyEl, "half_actions_per_turn", "invalid_economy", "half_actions_per_turn must be an integer"),
            RequireInt(economyEl, "full_action_half_cost", "invalid_economy", "full_action_half_cost must be an integer"),
            RequireInt(economyEl, "reactions_per_round", "invalid_economy", "reactions_per_round must be an integer"));

        var movementEl = RequireObject(payload, "movement", "invalid_movement", "movement rules are required");
        var movement = new TurnOrderMovementRules(
            RequireInt(movementEl, "minimum_points", "invalid_movement", "minimum_points must be an integer"),
            RequireBool(movementEl, "half_move_uses_agility_bonus", "invalid_movement", "half_move_uses_agility_bonus must be a boolean"),
            RequireInt(movementEl, "full_move_multiplier", "invalid_movement", "full_move_multiplier must be an integer"),
            RequireInt(movementEl, "charge_multiplier", "invalid_movement", "charge_multiplier must be an integer"),
            RequireBool(movementEl, "disengage_uses_half_move", "invalid_movement", "disengage_uses_half_move must be a boolean"));

        var actionsEl = RequireObject(payload, "actions", "invalid_actions", "actions are required");
        var actions = new Dictionary<string, TurnOrderActionRules>(StringComparer.Ordinal);
        foreach (var prop in actionsEl.EnumerateObject())
        {
            TacticalLoop.Require(prop.Value.ValueKind == JsonValueKind.Object, "invalid_actions", $"action {prop.Name} must be an object");
            actions[prop.Name] = ParseAction(prop.Name, prop.Value);
        }

        var reactionsEl = RequireObject(payload, "reactions", "invalid_reactions", "reactions are required");
        var reactions = new Dictionary<string, TurnOrderReactionRules>(StringComparer.Ordinal);
        foreach (var prop in reactionsEl.EnumerateObject())
        {
            TacticalLoop.Require(prop.Value.ValueKind == JsonValueKind.Object, "invalid_reactions", $"reaction {prop.Name} must be an object");
            reactions[prop.Name] = new TurnOrderReactionRules(
                StringOr(prop.Value, "id", prop.Name),
                RequireString(prop.Value, "characteristic", "invalid_reactions", $"{prop.Name} characteristic is required"),
                RequireInt(prop.Value, "modifier", "invalid_reactions", $"{prop.Name} modifier must be an integer"),
                StringOr(prop.Value, "vs", "any"));
        }

        var combatEl = RequireObject(payload, "combat", "invalid_combat", "combat rules are required");
        var combat = new TurnOrderCombatRules(
            RequireInt(combatEl, "melee_range", "invalid_combat", "melee_range must be an integer"),
            RequireBool(combatEl, "cover_adds_armour", "invalid_combat", "cover_adds_armour must be a boolean"),
            RequireInt(combatEl, "minimum_damage", "invalid_combat", "minimum_damage must be an integer"),
            RequireBool(combatEl, "ai_auto_react", "invalid_combat", "ai_auto_react must be a boolean"));

        var conditionsEl = RequireObject(payload, "conditions", "invalid_conditions", "conditions are required");
        var conditions = new Dictionary<string, TurnOrderConditionRules>(StringComparer.Ordinal);
        foreach (var prop in conditionsEl.EnumerateObject())
        {
            TacticalLoop.Require(prop.Value.ValueKind == JsonValueKind.Object, "invalid_conditions", $"condition {prop.Name} must be an object");
            conditions[prop.Name] = ParseCondition(prop.Name, prop.Value);
        }

        var hazardsEl = RequireObject(payload, "hazards", "invalid_hazards", "hazard rules are required");
        var hazards = new TurnOrderHazardRules(
            RequireBool(hazardsEl, "apply_on_turn_start", "invalid_hazards", "apply_on_turn_start must be a boolean"),
            RequireBool(hazardsEl, "apply_condition", "invalid_hazards", "apply_condition must be a boolean"),
            RequireBool(hazardsEl, "soak_with_toughness", "invalid_hazards", "soak_with_toughness must be a boolean"));

        var aiEl = RequireObject(payload, "ai", "invalid_ai", "ai rules are required");
        var roleMap = new Dictionary<string, string>(StringComparer.Ordinal);
        if (aiEl.TryGetProperty("bestiary_role_map", out var mapEl) && mapEl.ValueKind == JsonValueKind.Object)
        {
            foreach (var prop in mapEl.EnumerateObject())
                roleMap[prop.Name] = prop.Value.GetString() ?? "";
        }
        var bands = new Dictionary<string, TurnOrderDistanceBand>(StringComparer.Ordinal);
        var bandsEl = RequireObject(aiEl, "distance_bands", "invalid_ai", "distance_bands are required");
        foreach (var prop in bandsEl.EnumerateObject())
        {
            TacticalLoop.Require(prop.Value.ValueKind == JsonValueKind.Object, "invalid_ai", $"{prop.Name} band must be an object");
            bands[prop.Name] = new TurnOrderDistanceBand(
                RequireInt(prop.Value, "min", "invalid_ai", $"{prop.Name} min must be an integer"),
                RequireInt(prop.Value, "max", "invalid_ai", $"{prop.Name} max must be an integer"));
        }
        var intents = new Dictionary<string, IReadOnlyDictionary<string, string>>(StringComparer.Ordinal);
        var intentsEl = RequireObject(aiEl, "intents", "invalid_ai", "intents are required");
        foreach (var role in intentsEl.EnumerateObject())
        {
            TacticalLoop.Require(role.Value.ValueKind == JsonValueKind.Object, "invalid_ai", $"{role.Name} intents must be an object");
            var byBand = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var band in role.Value.EnumerateObject())
                byBand[band.Name] = band.Value.GetString() ?? "";
            intents[role.Name] = byBand;
        }
        var ai = new TurnOrderAiRules(
            StringList(aiEl, "roles"),
            roleMap,
            bands,
            StringList(aiEl, "prefer_cover_terrain"),
            intents,
            StringOr(aiEl, "fallback_intent", ""),
            RequireInt(aiEl, "low_health_percent", "invalid_ai", "low_health_percent must be an integer"));

        return new TurnOrderRules(
            payload.TryGetProperty("schema_version", out var schema) && schema.TryGetInt32(out var version) ? version : 0,
            lcg,
            StringList(payload, "player_factions"),
            StringList(payload, "statuses"),
            initiative,
            economy,
            movement,
            actions,
            reactions,
            combat,
            conditions,
            hazards,
            ai);
    }

    static TurnOrderActionRules ParseAction(string fallbackId, JsonElement entry) => new(
        StringOr(entry, "id", fallbackId),
        StringOr(entry, "cost", ""),
        IntOr(entry, "half_actions", 0),
        BoolOr(entry, "requires_destination", false),
        BoolOr(entry, "requires_target", false),
        BoolOr(entry, "triggers_opportunity", false),
        BoolOr(entry, "avoids_opportunity", false),
        BoolOr(entry, "consumes_aim", false),
        IntOrNull(entry, "aim_bonus"),
        StringOrNull(entry, "fire_mode"),
        IntOrNull(entry, "mel_bonus"),
        IntOrNull(entry, "incoming_modifier"),
        StringOrNull(entry, "characteristic"),
        IntOrNull(entry, "damage_sides"),
        IntOrNull(entry, "damage_bonus"));

    static TurnOrderConditionRules ParseCondition(string fallbackId, JsonElement entry) => new(
        StringOr(entry, "id", fallbackId),
        StringOr(entry, "tick", "none"),
        BoolOr(entry, "persistent", false),
        BoolOr(entry, "can_act", true),
        BoolOr(entry, "can_move", true),
        BoolOr(entry, "skip_turn", false),
        IntOrNull(entry, "damage"),
        IntOrNull(entry, "damage_sides"),
        IntOrNull(entry, "damage_bonus"),
        IntOrNull(entry, "default_rounds"),
        IntOrNull(entry, "attack_modifier"));

    static JsonElement RequireObject(JsonElement parent, string name, string code, string message)
    {
        TacticalLoop.Require(parent.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Object, code, message);
        return parent.GetProperty(name);
    }

    static int RequireInt(JsonElement obj, string name, string code, string message)
    {
        TacticalLoop.Require(obj.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out _),
            code, message);
        return obj.GetProperty(name).GetInt32();
    }

    static long RequireInt64(JsonElement obj, string name, string code, string message)
    {
        TacticalLoop.Require(obj.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out _),
            code, message);
        return obj.GetProperty(name).GetInt64();
    }

    static bool RequireBool(JsonElement obj, string name, string code, string message)
    {
        TacticalLoop.Require(obj.TryGetProperty(name, out var value) && value.ValueKind is JsonValueKind.True or JsonValueKind.False,
            code, message);
        return obj.GetProperty(name).GetBoolean();
    }

    static string RequireString(JsonElement obj, string name, string code, string message)
    {
        TacticalLoop.Require(obj.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String && !string.IsNullOrEmpty(value.GetString()),
            code, message);
        return obj.GetProperty(name).GetString()!;
    }

    static int IntOr(JsonElement obj, string name, int fallback) =>
        obj.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var n) ? n : fallback;

    static int? IntOrNull(JsonElement obj, string name) =>
        obj.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var n) ? n : null;

    static bool BoolOr(JsonElement obj, string name, bool fallback) =>
        obj.TryGetProperty(name, out var value) && value.ValueKind is JsonValueKind.True or JsonValueKind.False
            ? value.GetBoolean() : fallback;

    static string StringOr(JsonElement obj, string name, string fallback) =>
        obj.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() ?? fallback : fallback;

    static string? StringOrNull(JsonElement obj, string name) =>
        obj.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    static IReadOnlyList<string> StringList(JsonElement obj, string name)
    {
        if (!obj.TryGetProperty(name, out var arr) || arr.ValueKind != JsonValueKind.Array) return [];
        return arr.EnumerateArray().Select(v => v.GetString() ?? "").ToList();
    }
}

public sealed record TurnOrderLcgRules(int Multiplier, int Increment, long ModulusMask, long FnvOffset, int FnvPrime);

public sealed record TurnOrderInitiativeRules(
    int DieSides,
    bool UseAgilityBonus,
    int SurpriseModifier,
    IReadOnlyDictionary<string, int> TalentModifiers,
    IReadOnlyList<string> TieBreak);

public sealed record TurnOrderActionEconomyRules(int HalfActionsPerTurn, int FullActionHalfCost, int ReactionsPerRound);

public sealed record TurnOrderMovementRules(
    int MinimumPoints,
    bool HalfMoveUsesAgilityBonus,
    int FullMoveMultiplier,
    int ChargeMultiplier,
    bool DisengageUsesHalfMove);

public sealed record TurnOrderActionRules(
    string Id,
    string Cost,
    int HalfActions,
    bool RequiresDestination,
    bool RequiresTarget,
    bool TriggersOpportunity,
    bool AvoidsOpportunity,
    bool ConsumesAim,
    int? AimBonus,
    string? FireMode,
    int? MeleeBonus,
    int? IncomingModifier,
    string? Characteristic,
    int? DamageSides,
    int? DamageBonus);

public sealed record TurnOrderReactionRules(string Id, string Characteristic, int Modifier, string Vs);

public sealed record TurnOrderCombatRules(int MeleeRange, bool CoverAddsArmour, int MinimumDamage, bool AiAutoReact);

public sealed record TurnOrderConditionRules(
    string Id,
    string Tick,
    bool Persistent,
    bool CanAct,
    bool CanMove,
    bool SkipTurn,
    int? Damage,
    int? DamageSides,
    int? DamageBonus,
    int? DefaultRounds,
    int? AttackModifier);

public sealed record TurnOrderHazardRules(bool ApplyOnTurnStart, bool ApplyCondition, bool SoakWithToughness);

public sealed record TurnOrderDistanceBand(int Min, int Max);

public sealed record TurnOrderAiRules(
    IReadOnlyList<string> Roles,
    IReadOnlyDictionary<string, string> BestiaryRoleMap,
    IReadOnlyDictionary<string, TurnOrderDistanceBand> DistanceBands,
    IReadOnlyList<string> PreferCoverTerrain,
    IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>> Intents,
    string FallbackIntent,
    int LowHealthPercent);

/// <summary>Typed combat.json / criticals.json / conditions.json fields used by the tactical loop.</summary>
public sealed class TacticalCombatCatalog
{
    public int MaxCriticalDamage { get; }
    public IReadOnlyList<HitLocationBand> HitLocations { get; }
    public IReadOnlyDictionary<string, FiringModeRules> FiringModes { get; }
    public IReadOnlyDictionary<string, WeaponQualityRules> WeaponQualities { get; }
    public IReadOnlyDictionary<string, IReadOnlyList<string>> BurstLocationProgression { get; }
    public IReadOnlyList<WoundSeverityBand> WoundSeverityBands { get; }
    public IReadOnlyDictionary<string, IReadOnlyDictionary<string, IReadOnlyDictionary<string, object?>>> LocationEffects { get; }
    public IReadOnlyDictionary<string, string> LocationDescriptions { get; }
    public IReadOnlyDictionary<string, string?> DamageTypeRiders { get; }
    public FatigueRules Fatigue { get; }

    public TacticalCombatCatalog(
        int maxCriticalDamage,
        IReadOnlyList<HitLocationBand> hitLocations,
        IReadOnlyDictionary<string, FiringModeRules> firingModes,
        IReadOnlyDictionary<string, WeaponQualityRules> weaponQualities,
        IReadOnlyDictionary<string, IReadOnlyList<string>> burstLocationProgression,
        IReadOnlyList<WoundSeverityBand> woundSeverityBands,
        IReadOnlyDictionary<string, IReadOnlyDictionary<string, IReadOnlyDictionary<string, object?>>> locationEffects,
        IReadOnlyDictionary<string, string> locationDescriptions,
        IReadOnlyDictionary<string, string?> damageTypeRiders,
        FatigueRules fatigue)
    {
        MaxCriticalDamage = maxCriticalDamage;
        HitLocations = hitLocations;
        FiringModes = firingModes;
        WeaponQualities = weaponQualities;
        BurstLocationProgression = burstLocationProgression;
        WoundSeverityBands = woundSeverityBands;
        LocationEffects = locationEffects;
        LocationDescriptions = locationDescriptions;
        DamageTypeRiders = damageTypeRiders;
        Fatigue = fatigue;
    }

    public static TacticalCombatCatalog Load(string dataDir)
    {
        JsonElement combat = default;
        JsonElement criticals = default;
        JsonElement conditions = default;
        var hasCombat = TryLoad(Path.Combine(dataDir, "combat.json"), out combat);
        var hasCriticals = TryLoad(Path.Combine(dataDir, "criticals.json"), out criticals);
        var hasConditions = TryLoad(Path.Combine(dataDir, "conditions.json"), out conditions);
        return Parse(hasCombat ? combat : default, hasCriticals ? criticals : default, hasConditions ? conditions : default);
    }

    public static TacticalCombatCatalog Parse(JsonElement combat, JsonElement criticals, JsonElement conditions)
    {
        var maxCritical = 10;
        if (combat.ValueKind == JsonValueKind.Object
            && combat.TryGetProperty("critical_damage", out var critSection) && critSection.ValueKind == JsonValueKind.Object
            && critSection.TryGetProperty("max", out var maxEl) && maxEl.TryGetInt32(out var max) && max >= 1)
            maxCritical = max;

        var bands = new List<HitLocationBand>();
        if (combat.ValueKind == JsonValueKind.Object
            && combat.TryGetProperty("hit_locations", out var hitEl) && hitEl.ValueKind == JsonValueKind.Array)
        {
            foreach (var band in hitEl.EnumerateArray())
            {
                bands.Add(new HitLocationBand(
                    JsonHelpers.IntOr(band, "min", 1),
                    JsonHelpers.IntOr(band, "max", 10),
                    band.TryGetProperty("location", out var location) ? location.GetString() ?? "body" : "body"));
            }
        }

        var firing = new Dictionary<string, FiringModeRules>(StringComparer.Ordinal);
        if (combat.ValueKind == JsonValueKind.Object
            && combat.TryGetProperty("firing_modes", out var modes) && modes.ValueKind == JsonValueKind.Object)
        {
            foreach (var prop in modes.EnumerateObject())
            {
                if (prop.Value.ValueKind != JsonValueKind.Object) continue;
                firing[prop.Name] = new FiringModeRules(
                    JsonHelpers.IntOr(prop.Value, "modifier", 0),
                    JsonHelpers.IntOr(prop.Value, "margin_per_extra_hit", 0),
                    JsonHelpers.IntOr(prop.Value, "jam_threshold", 96));
            }
        }

        var qualities = new Dictionary<string, WeaponQualityRules>(StringComparer.Ordinal);
        if (combat.ValueKind == JsonValueKind.Object
            && combat.TryGetProperty("weapon_qualities", out var qualityEl) && qualityEl.ValueKind == JsonValueKind.Object)
        {
            foreach (var prop in qualityEl.EnumerateObject())
            {
                if (prop.Value.ValueKind != JsonValueKind.Object) continue;
                int? set = prop.Value.TryGetProperty("jam_threshold", out var setEl) && setEl.ValueKind == JsonValueKind.Number
                    ? setEl.GetInt32() : null;
                int? modifier = prop.Value.TryGetProperty("jam_threshold_modifier", out var modEl) && modEl.ValueKind == JsonValueKind.Number
                    ? modEl.GetInt32() : null;
                qualities[prop.Name] = new WeaponQualityRules(set, modifier);
            }
        }

        var burst = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal);
        if (combat.ValueKind == JsonValueKind.Object
            && combat.TryGetProperty("burst_location_progression", out var burstEl) && burstEl.ValueKind == JsonValueKind.Object)
        {
            foreach (var prop in burstEl.EnumerateObject())
            {
                if (prop.Value.ValueKind != JsonValueKind.Array) continue;
                burst[prop.Name] = prop.Value.EnumerateArray().Select(v => v.GetString() ?? prop.Name).ToList();
            }
        }

        static Dictionary<string, object?> ParseEffects(JsonElement effectObj)
        {
            var effects = new Dictionary<string, object?>(StringComparer.Ordinal);
            if (effectObj.ValueKind != JsonValueKind.Object) return effects;
            foreach (var prop in effectObj.EnumerateObject())
            {
                effects[prop.Name] = prop.Value.ValueKind switch
                {
                    JsonValueKind.True => true,
                    JsonValueKind.False => false,
                    JsonValueKind.Number => prop.Value.GetInt32(),
                    _ => prop.Value.GetString() ?? "",
                };
            }
            return effects;
        }

        var woundSeverityBands = new List<WoundSeverityBand>();
        if (criticals.ValueKind == JsonValueKind.Object
            && criticals.TryGetProperty("wound_severity_bands", out var bandEl) && bandEl.ValueKind == JsonValueKind.Array)
        {
            foreach (var entry in bandEl.EnumerateArray())
            {
                if (entry.ValueKind != JsonValueKind.Object) continue;
                int? bandMax = null;
                if (entry.TryGetProperty("max", out var bandMaxEl))
                    bandMax = bandMaxEl.ValueKind == JsonValueKind.Number ? bandMaxEl.GetInt32() : null;
                woundSeverityBands.Add(new WoundSeverityBand(
                    entry.TryGetProperty("id", out var id) ? id.GetString() ?? "" : "",
                    entry.TryGetProperty("label", out var label) ? label.GetString() ?? "" : "",
                    JsonHelpers.IntOr(entry, "min", 1),
                    bandMax,
                    entry.TryGetProperty("description", out var desc) ? desc.GetString() ?? "" : "",
                    JsonHelpers.BoolOr(entry, "instant_death", false)));
            }
        }

        var locationEffects = new Dictionary<string, IReadOnlyDictionary<string, IReadOnlyDictionary<string, object?>>>(StringComparer.Ordinal);
        var locationDescriptions = new Dictionary<string, string>(StringComparer.Ordinal);
        if (criticals.ValueKind == JsonValueKind.Object
            && criticals.TryGetProperty("location_effects", out var locationEl) && locationEl.ValueKind == JsonValueKind.Array)
        {
            foreach (var entry in locationEl.EnumerateArray())
            {
                if (entry.ValueKind != JsonValueKind.Object) continue;
                var location = entry.TryGetProperty("location", out var loc) ? loc.GetString() ?? "" : "";
                if (string.IsNullOrEmpty(location)) continue;
                if (entry.TryGetProperty("description", out var desc) && desc.ValueKind == JsonValueKind.String)
                    locationDescriptions[location] = desc.GetString() ?? "";
                var byBand = new Dictionary<string, IReadOnlyDictionary<string, object?>>(StringComparer.Ordinal);
                if (entry.TryGetProperty("bands", out var bandMap) && bandMap.ValueKind == JsonValueKind.Object)
                    foreach (var prop in bandMap.EnumerateObject())
                        byBand[prop.Name] = ParseEffects(prop.Value);
                locationEffects[location] = byBand;
            }
        }

        var riders = new Dictionary<string, string?>(StringComparer.Ordinal);
        if (criticals.ValueKind == JsonValueKind.Object
            && criticals.TryGetProperty("damage_type_riders", out var riderEl) && riderEl.ValueKind == JsonValueKind.Object)
        {
            foreach (var prop in riderEl.EnumerateObject())
                riders[prop.Name] = prop.Value.ValueKind == JsonValueKind.String ? prop.Value.GetString() : null;
        }

        var fatigue = FatigueRules.Default;
        if (conditions.ValueKind == JsonValueKind.Object
            && conditions.TryGetProperty("fatigue", out var fatigueEl) && fatigueEl.ValueKind == JsonValueKind.Object)
        {
            fatigue = new FatigueRules(
                JsonHelpers.IntOr(fatigueEl, "test_modifier", -10),
                JsonHelpers.IntOr(fatigueEl, "threshold_minimum", 1),
                fatigueEl.TryGetProperty("fatigued_condition", out var f) ? f.GetString() ?? "fatigued" : "fatigued",
                fatigueEl.TryGetProperty("unconscious_condition", out var u) ? u.GetString() ?? "unconscious" : "unconscious");
        }

        return new TacticalCombatCatalog(maxCritical, bands, firing, qualities, burst, woundSeverityBands, locationEffects, locationDescriptions, riders, fatigue);
    }

    static bool TryLoad(string path, out JsonElement root)
    {
        root = default;
        try
        {
            if (!File.Exists(path)) return false;
            using var doc = JsonDocument.Parse(File.ReadAllText(path));
            root = doc.RootElement.Clone();
            return true;
        }
        catch (IOException)
        {
            return false;
        }
    }
}

public sealed record HitLocationBand(int Min, int Max, string Location);

public sealed record FiringModeRules(int Modifier, int MarginPerExtraHit, int JamThreshold);

public sealed record WeaponQualityRules(int? JamThreshold, int? JamThresholdModifier);

/// <summary>One cumulative-critical band of the Wound Severity track.
/// A null Max is open-ended (the Slain band, 10+).</summary>
public sealed record WoundSeverityBand(
    string Id,
    string Label,
    int Min,
    int? Max,
    string Description,
    bool InstantDeath);

public sealed record FatigueRules(int TestModifier, int ThresholdMinimum, string FatiguedCondition, string UnconsciousCondition)
{
    public static FatigueRules Default { get; } = new(-10, 1, "fatigued", "unconscious");
}

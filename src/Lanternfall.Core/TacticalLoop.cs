using System.Text.Json;
using System.Text.RegularExpressions;

namespace Lanternfall.Core;

public sealed class TacticalLoopException : InvalidOperationException
{
    public string Code { get; }
    public TacticalLoopException(string code, string message) : base(message) => Code = code;
}

public sealed class TurnOrderCatalog
{
    public JsonElement Root { get; }
    public TurnOrderRules Rules { get; }
    public TurnOrderCatalog(JsonElement root, TurnOrderRules rules)
    {
        Root = root;
        Rules = rules;
    }
}

public sealed class TurnOrderRng
{
    private readonly TurnOrderCatalog _catalog;
    public uint State { get; set; }

    public TurnOrderRng(uint state, TurnOrderCatalog catalog)
    {
        _catalog = catalog;
        State = state & TacticalLoop.LcgMask(catalog);
    }

    public int RandInt(int minInclusive, int maxInclusive)
    {
        TacticalLoop.Require(maxInclusive >= minInclusive, "invalid_rng", "randint bounds are inverted");
        State = TacticalLoop.LcgNext(State, _catalog);
        return Lcg.RangeInclusive(State, minInclusive, maxInclusive);
    }

    public int D100() => RandInt(0, 9) * 10 + RandInt(1, 10);

    public int Die(int sides)
    {
        TacticalLoop.Require(sides >= 2, "invalid_rng", "die must have at least 2 sides");
        return RandInt(1, sides);
    }
}

public sealed class LoopCombatant
{
    public string Id { get; set; } = "";
    public string Faction { get; set; } = "";
    public int Agility { get; set; }
    public int Ws { get; set; }
    public int Bs { get; set; }
    public int Tgh { get; set; }
    public int Wounds { get; set; }
    public int WoundsMax { get; set; }
    public int Armour { get; set; }
    public int WeaponDamageSides { get; set; }
    public int WeaponBonus { get; set; }
    public int WeaponPen { get; set; }
    public int WeaponRange { get; set; }
    public int HalfActionsLeft { get; set; } = 2;
    public bool ReactionAvailable { get; set; } = true;
    public int AimBonus { get; set; }
    public bool DefensiveStance { get; set; }
    public List<string> Conditions { get; set; } = [];
    public bool Alive { get; set; } = true;
    public string AiRole { get; set; } = "";
    public int Wp { get; set; } = 30;
    public List<string> Talents { get; set; } = [];
    public bool Surprised { get; set; }
    public string TemplateId { get; set; } = "";
    public int Initiative { get; set; }
    public int InitiativeRoll { get; set; }
    public bool Delayed { get; set; }
    public bool WeaponSpent { get; set; }
    public int WeaponClip { get; set; }
    public int Ammo { get; set; }
    public int ReloadActions { get; set; } = 2;
    public int WeaponRofSingle { get; set; }
    public int WeaponRofSemi { get; set; }
    public int WeaponRofFull { get; set; }
    public List<string> WeaponTraits { get; set; } = [];
    public bool Jammed { get; set; }
    public Dictionary<string, int> ArmourByLocation { get; set; } = new(StringComparer.Ordinal);
    public Dictionary<string, int> ConditionRounds { get; set; } = new(StringComparer.Ordinal);
    public string WeaponDamageType { get; set; } = TacticalLoop.DefaultDamageType;
    public int CriticalDamage { get; set; }
    public int MaxCriticalDamage { get; set; } = 10;
    public int Fatigue { get; set; }
    public List<Dictionary<string, object?>> CriticalInjuries { get; set; } = [];
    public List<string> DisabledLimbs { get; set; } = [];
    public bool Dead { get; set; }
    public int X { get; set; }
    public int Y { get; set; }
    public string Facing { get; set; } = "n";

    public Dictionary<string, object?> ToDictionary()
    {
        var payload = new Dictionary<string, object?>
    {
        ["id"] = Id,
        ["faction"] = Faction,
        ["agility"] = Agility,
        ["ws"] = Ws,
        ["bs"] = Bs,
        ["tgh"] = Tgh,
        ["wounds"] = Wounds,
        ["wounds_max"] = WoundsMax,
        ["armour"] = Armour,
        ["weapon_damage_sides"] = WeaponDamageSides,
        ["weapon_bonus"] = WeaponBonus,
        ["weapon_pen"] = WeaponPen,
        ["weapon_range"] = WeaponRange,
        ["half_actions_left"] = HalfActionsLeft,
        ["reaction_available"] = ReactionAvailable,
        ["aim_bonus"] = AimBonus,
        ["defensive_stance"] = DefensiveStance,
        ["conditions"] = Conditions.ToList(),
        ["alive"] = Alive,
        ["ai_role"] = AiRole,
        ["wp"] = Wp,
        ["talents"] = Talents.ToList(),
        ["surprised"] = Surprised,
        ["template_id"] = TemplateId,
        ["initiative"] = Initiative,
        ["initiative_roll"] = InitiativeRoll,
        ["delayed"] = Delayed,
        ["weapon_spent"] = WeaponSpent,
        ["weapon_clip"] = WeaponClip,
        ["ammo"] = Ammo,
        ["reload_actions"] = ReloadActions,
        ["weapon_rof_single"] = WeaponRofSingle,
        ["weapon_rof_semi"] = WeaponRofSemi,
        ["weapon_rof_full"] = WeaponRofFull,
        ["weapon_traits"] = WeaponTraits.ToList(),
        ["jammed"] = Jammed,
        ["condition_rounds"] = ConditionRounds.ToDictionary(kv => kv.Key, kv => (object?)kv.Value),
        ["weapon_damage_type"] = string.IsNullOrEmpty(WeaponDamageType) ? TacticalLoop.DefaultDamageType : WeaponDamageType,
        ["critical_damage"] = CriticalDamage,
        ["max_critical_damage"] = MaxCriticalDamage <= 0 ? TacticalLoop.MaxCriticalDamage() : MaxCriticalDamage,
        ["fatigue"] = Fatigue,
        ["critical_injuries"] = CriticalInjuries.Select(item => item.ToDictionary(kv => kv.Key, kv => kv.Value)).ToList(),
        ["disabled_limbs"] = DisabledLimbs.ToList(),
        ["dead"] = Dead,
        ["x"] = X,
        ["y"] = Y,
        ["facing"] = Facing,
        };
        if (ArmourByLocation.Count > 0)
            payload["armour_by_location"] = ArmourByLocation.ToDictionary(kv => kv.Key, kv => (object?)kv.Value);
        return payload;
    }

    public static LoopCombatant FromJson(JsonElement payload)
    {
        TacticalLoop.Require(payload.ValueKind == JsonValueKind.Object, "invalid_combatant", "combatant payload must be an object");
        var id = payload.TryGetProperty("id", out var idEl) ? idEl.GetString() : null;
        var faction = payload.TryGetProperty("faction", out var facEl) ? facEl.GetString() : null;
        TacticalLoop.Require(!string.IsNullOrEmpty(id), "invalid_combatant", "combatant id is required");
        TacticalLoop.Require(!string.IsNullOrEmpty(faction), "invalid_combatant", "combatant faction is required");
        var wounds = TacticalLoop.AsInt(payload, "wounds", "invalid_combatant", "wounds must be an integer");
        var alive = true;
        if (payload.TryGetProperty("alive", out var aliveEl))
        {
            TacticalLoop.Require(aliveEl.ValueKind is JsonValueKind.True or JsonValueKind.False, "invalid_combatant", "alive must be a boolean");
            alive = aliveEl.GetBoolean();
        }
        var combatant = new LoopCombatant
        {
            Id = id!,
            Faction = faction!,
            Agility = TacticalLoop.AsInt(payload, "agility", "invalid_combatant", "agility must be an integer"),
            Ws = TacticalLoop.AsInt(payload, "ws", "invalid_combatant", "ws must be an integer"),
            Bs = TacticalLoop.AsInt(payload, "bs", "invalid_combatant", "bs must be an integer"),
            Tgh = TacticalLoop.AsInt(payload, "tgh", "invalid_combatant", "tgh must be an integer"),
            Wounds = wounds,
            WoundsMax = TacticalLoop.AsInt(payload, "wounds_max", "invalid_combatant", "wounds_max must be an integer"),
            Armour = TacticalLoop.AsInt(payload, "armour", "invalid_combatant", "armour must be an integer"),
            WeaponDamageSides = TacticalLoop.AsInt(payload, "weapon_damage_sides", "invalid_combatant", "weapon_damage_sides must be an integer"),
            WeaponBonus = TacticalLoop.AsInt(payload, "weapon_bonus", "invalid_combatant", "weapon_bonus must be an integer"),
            WeaponPen = TacticalLoop.AsInt(payload, "weapon_pen", "invalid_combatant", "weapon_pen must be an integer"),
            WeaponRange = TacticalLoop.AsInt(payload, "weapon_range", "invalid_combatant", "weapon_range must be an integer"),
            HalfActionsLeft = TacticalLoop.AsIntOr(payload, "half_actions_left", 2),
            ReactionAvailable = TacticalLoop.AsBoolOr(payload, "reaction_available", true),
            AimBonus = TacticalLoop.AsIntOr(payload, "aim_bonus", 0),
            DefensiveStance = TacticalLoop.AsBoolOr(payload, "defensive_stance", false),
            WeaponDamageType = TacticalLoop.NormalizeDamageType(payload.TryGetProperty("weapon_damage_type", out var dtype) ? dtype.GetString() : null),
            CriticalDamage = Math.Max(0, TacticalLoop.AsIntOr(payload, "critical_damage", 0)),
            MaxCriticalDamage = Math.Max(1, TacticalLoop.AsIntOr(payload, "max_critical_damage", TacticalLoop.MaxCriticalDamage())),
            Fatigue = Math.Max(0, TacticalLoop.AsIntOr(payload, "fatigue", 0)),
            Dead = TacticalLoop.AsBoolOr(payload, "dead", false),
            Alive = alive && wounds > 0,
            AiRole = payload.TryGetProperty("ai_role", out var role) ? role.GetString() ?? "" : "",
            Wp = TacticalLoop.AsIntOr(payload, "wp", 30),
            Surprised = TacticalLoop.AsBoolOr(payload, "surprised", false),
            TemplateId = payload.TryGetProperty("template_id", out var template) ? template.GetString() ?? "" : "",
            Initiative = TacticalLoop.AsIntOr(payload, "initiative", 0),
            InitiativeRoll = TacticalLoop.AsIntOr(payload, "initiative_roll", 0),
            Delayed = TacticalLoop.AsBoolOr(payload, "delayed", false),
            WeaponSpent = TacticalLoop.AsBoolOr(payload, "weapon_spent", false),
            WeaponClip = TacticalLoop.AsIntOr(payload, "weapon_clip", TacticalLoop.AsInt(payload, "weapon_range", "invalid_combatant", "weapon_range must be an integer") > 1 ? 1 : 0),
            ReloadActions = TacticalLoop.AsIntOr(payload, "reload_actions", 2),
            WeaponRofSingle = TacticalLoop.AsIntOr(payload, "weapon_rof_single", 0),
            WeaponRofSemi = TacticalLoop.AsIntOr(payload, "weapon_rof_semi", 0),
            WeaponRofFull = TacticalLoop.AsIntOr(payload, "weapon_rof_full", 0),
            Jammed = TacticalLoop.AsBoolOr(payload, "jammed", false),
            ArmourByLocation = payload.TryGetProperty("armour_by_location", out var byLoc) && byLoc.ValueKind == JsonValueKind.Object
                ? byLoc.EnumerateObject().ToDictionary(p => p.Name, p => p.Value.GetInt32(), StringComparer.Ordinal)
                : new Dictionary<string, int>(StringComparer.Ordinal),
            X = TacticalLoop.AsIntOr(payload, "x", 0),
            Y = TacticalLoop.AsIntOr(payload, "y", 0),
            Facing = payload.TryGetProperty("facing", out var facing) ? facing.GetString() ?? "n" : "n",
        };
        combatant.Dead = combatant.Dead || combatant.CriticalDamage >= combatant.MaxCriticalDamage;
        combatant.CriticalDamage = Math.Min(combatant.CriticalDamage, combatant.MaxCriticalDamage);
        combatant.Alive = combatant.Alive && !combatant.Dead;
        combatant.Ammo = payload.TryGetProperty("ammo", out var ammoEl) && ammoEl.ValueKind == JsonValueKind.Number
            ? ammoEl.GetInt32()
            : combatant.WeaponSpent ? 0 : combatant.WeaponClip;
        if (payload.TryGetProperty("conditions", out var conditions) && conditions.ValueKind == JsonValueKind.Array)
            combatant.Conditions = conditions.EnumerateArray().Select(v => v.GetString() ?? "").ToList();
        if (payload.TryGetProperty("talents", out var talents) && talents.ValueKind == JsonValueKind.Array)
            combatant.Talents = talents.EnumerateArray().Select(v => v.GetString() ?? "").ToList();
        if (payload.TryGetProperty("weapon_traits", out var traits) && traits.ValueKind == JsonValueKind.Array)
            combatant.WeaponTraits = traits.EnumerateArray().Select(v => v.GetString() ?? "").ToList();
        if (payload.TryGetProperty("condition_rounds", out var rounds) && rounds.ValueKind == JsonValueKind.Object)
            foreach (var prop in rounds.EnumerateObject())
                combatant.ConditionRounds[prop.Name] = prop.Value.GetInt32();
        if (payload.TryGetProperty("disabled_limbs", out var limbs) && limbs.ValueKind == JsonValueKind.Array)
            combatant.DisabledLimbs = limbs.EnumerateArray().Select(v => v.GetString() ?? "").Where(v => v.Length > 0).ToList();
        if (payload.TryGetProperty("critical_injuries", out var injuries) && injuries.ValueKind == JsonValueKind.Array)
        {
            foreach (var entry in injuries.EnumerateArray())
            {
                if (entry.ValueKind != JsonValueKind.Object) continue;
                var injury = SaveLoad.FromJsonElement(entry) as Dictionary<string, object?> ?? [];
                TacticalLoop.ValidateInt32Tree(injury, "critical_injuries");
                combatant.CriticalInjuries.Add(injury);
            }
        }
        return combatant;
    }
}

public sealed class TacticalEncounterState
{
    public int RoundNumber { get; set; }
    public int TurnIndex { get; set; }
    public List<string> InitiativeOrder { get; set; } = [];
    public TacticalBoard Board { get; set; } = new();
    public Dictionary<string, LoopCombatant> Combatants { get; set; } = new(StringComparer.Ordinal);
    public List<Dictionary<string, object?>> CombatLog { get; set; } = [];
    public string Status { get; set; } = "active";
    public uint RngState { get; set; }
    public bool TurnBegun { get; set; }
    public string MapId { get; set; } = "";
    public int Seed { get; set; }
    public bool InteractivePlayerReactions { get; set; }
    public PendingReactionState? PendingReaction { get; set; }

    public Dictionary<string, object?> ToDictionary()
    {
        var payload = new Dictionary<string, object?>
        {
            ["round_number"] = RoundNumber,
            ["turn_index"] = TurnIndex,
            ["initiative_order"] = InitiativeOrder.ToList(),
            ["board"] = Board.ToDictionary(),
            ["combatants"] = Combatants.Keys.OrderBy(id => id, StringComparer.Ordinal).Select(id => Combatants[id].ToDictionary()).ToList(),
            ["combat_log"] = CombatLog.Select(entry => entry.ToDictionary(kv => kv.Key, kv => kv.Value)).ToList(),
            ["status"] = Status,
            ["rng_state"] = RngState,
            ["turn_begun"] = TurnBegun,
            ["map_id"] = MapId,
            ["seed"] = Seed,
        };
        if (InteractivePlayerReactions)
            payload["interactive_player_reactions"] = true;
        if (PendingReaction is not null)
            payload["pending_reaction"] = PendingReaction.ToDictionary();
        return payload;
    }

    public static TacticalEncounterState FromJson(JsonElement payload, TurnOrderCatalog? catalog = null, JsonElement? gridCatalog = null, string? dataDir = null)
    {
        var data = TacticalLoop.Catalog(catalog);
        var grid = gridCatalog ?? (string.IsNullOrEmpty(dataDir)
            ? TacticalLoop.BoundMaps()
            : TacticalGrid.LoadTacticalMaps(Path.Combine(dataDir, "tactical_maps.json")));
        TacticalLoop.Require(payload.ValueKind == JsonValueKind.Object, "invalid_state", "encounter payload must be an object");
        var board = TacticalBoard.FromJson(payload.GetProperty("board"), grid);
        var combatants = new Dictionary<string, LoopCombatant>(StringComparer.Ordinal);
        foreach (var entry in payload.GetProperty("combatants").EnumerateArray())
        {
            var combatant = LoopCombatant.FromJson(entry);
            TacticalLoop.Require(!combatants.ContainsKey(combatant.Id), "duplicate_id", $"duplicate combatant {combatant.Id}");
            TacticalLoop.Require(board.Units.ContainsKey(combatant.Id), "unknown_unit", $"combatant {combatant.Id} is not on the board");
            combatants[combatant.Id] = combatant;
        }
        var order = payload.GetProperty("initiative_order").EnumerateArray().Select(v => v.GetString() ?? "").ToList();
        foreach (var unitId in order)
            TacticalLoop.Require(combatants.ContainsKey(unitId), "unknown_unit", $"initiative unit {unitId} is missing");
        var status = payload.GetProperty("status").GetString() ?? "";
        TacticalLoop.Require(TacticalLoop.Statuses.Contains(status), "invalid_status", $"unknown status {status}");
        var log = new List<Dictionary<string, object?>>();
        if (payload.TryGetProperty("combat_log", out var logEl) && logEl.ValueKind == JsonValueKind.Array)
        {
            foreach (var entry in logEl.EnumerateArray())
            {
                var normalized = SaveLoad.FromJsonElement(entry) as Dictionary<string, object?> ?? [];
                TacticalLoop.ValidateInt32Tree(normalized, "combat_log");
                log.Add(normalized);
            }
        }
        TacticalLoop.Require(payload.TryGetProperty("rng_state", out var rngEl) && rngEl.ValueKind == JsonValueKind.Number && rngEl.TryGetUInt32(out _),
            "invalid_state", "rng_state must be an integer in 0..4294967295");
        var rngState = payload.GetProperty("rng_state").GetUInt32();
        return new TacticalEncounterState
        {
            RoundNumber = payload.GetProperty("round_number").GetInt32(),
            TurnIndex = payload.GetProperty("turn_index").GetInt32(),
            InitiativeOrder = order,
            Board = board,
            Combatants = combatants,
            CombatLog = log,
            Status = status,
            RngState = rngState,
            TurnBegun = payload.TryGetProperty("turn_begun", out var begun) && begun.GetBoolean(),
            MapId = payload.TryGetProperty("map_id", out var mapId) ? mapId.GetString() ?? board.MapId : board.MapId,
            Seed = payload.TryGetProperty("seed", out var seed) ? seed.GetInt32() : 0,
            InteractivePlayerReactions = payload.TryGetProperty("interactive_player_reactions", out var interactive) && interactive.ValueKind == JsonValueKind.True,
            PendingReaction = payload.TryGetProperty("pending_reaction", out var pending) && pending.ValueKind == JsonValueKind.Object
                ? PendingReactionState.FromJson(pending)
                : null,
        };
    }
}

/// <summary>Tactical turn-order, action economy, and encounter loop.
/// Ported from prototype/tactical_loop.py. Loads data/turn_order.json on its own.</summary>
public static class TacticalLoop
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
        (1, 6, "head"), (7, 18, "right_arm"), (19, 30, "left_arm"),
        (31, 64, "body"), (65, 82, "right_leg"), (83, 100, "left_leg"),
    ];
    private static readonly Dictionary<string, Dictionary<string, int>> DefaultFiringModes = new(StringComparer.Ordinal)
    {
        ["single"] = new() { ["modifier"] = 0, ["dos_per_extra_hit"] = 0, ["jam_threshold"] = 96 },
        ["semi"] = new() { ["modifier"] = 10, ["dos_per_extra_hit"] = 2, ["jam_threshold"] = 94 },
        ["full"] = new() { ["modifier"] = 20, ["dos_per_extra_hit"] = 1, ["jam_threshold"] = 94 },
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

    internal static JsonElement BoundMaps() =>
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

    public static CriticalInjuryResult? LookupCriticalInjury(string damageType, string location, int severity)
    {
        damageType = NormalizeDamageType(damageType);
        location = string.IsNullOrWhiteSpace(location) ? "body" : location;
        severity = ClampCriticalSeverity(severity);
        TacticalCombatCatalog catalog;
        try { catalog = CombatCatalog(); }
        catch (IOException) { return null; }
        foreach (var entry in catalog.CriticalInjuries)
        {
            if (entry.DamageType == damageType && entry.Location == location && entry.Severity == severity)
            {
                return new CriticalInjuryResult
                {
                    Severity = severity,
                    Location = location,
                    DamageType = damageType,
                    Description = entry.Description,
                    Effects = CriticalInjuryEffects.FromDictionary(entry.Effects.ToDictionary(kv => kv.Key, kv => kv.Value)),
                    InstantDeath = entry.InstantDeath,
                    Fatal = entry.InstantDeath,
                };
            }
        }
        return null;
    }

    /// <summary>Reverse the two digits of a d100 attack roll. 01 → 10, 27 → 72,
    /// 100 counts as 00 → 100. Consumes no dice.</summary>
    public static int ReverseD100Digits(int roll)
    {
        Require(roll is >= 1 and <= 100, "invalid_roll", "roll must be 1..100");
        var twoDigits = roll == 100 ? "00" : roll.ToString("D2");
        var reversed = $"{twoDigits[1]}{twoDigits[0]}";
        return reversed == "00" ? 100 : int.Parse(reversed);
    }

    /// <summary>Hit location for a d100 attack roll, from data/combat.json bands.</summary>
    public static string HitLocation(int roll)
    {
        var value = ReverseD100Digits(roll);
        try
        {
            foreach (var band in CombatCatalog().HitLocations)
            {
                if (band.Min <= value && value <= band.Max)
                    return string.IsNullOrEmpty(band.Location) ? "body" : band.Location;
            }
        }
        catch (IOException)
        {
        }
        foreach (var (min, max, location) in DefaultHitLocations)
            if (min <= value && value <= max)
                return location;
        return "body";
    }

    public static Dictionary<string, int> UniformLocationArmour(int rating) =>
        HitLocations.ToDictionary(location => location, _ => rating, StringComparer.Ordinal);

    public static FiringModeRules FiringModeConfig(string mode)
    {
        var key = string.IsNullOrWhiteSpace(mode) ? "single" : mode.ToLowerInvariant();
        var fallback = DefaultFiringModes.GetValueOrDefault(key) ?? DefaultFiringModes["single"];
        var merged = new FiringModeRules(fallback["modifier"], fallback["dos_per_extra_hit"], fallback["jam_threshold"]);
        try
        {
            if (CombatCatalog().FiringModes.TryGetValue(key, out var entry))
                return entry;
        }
        catch (IOException)
        {
        }
        return merged;
    }

    static string ResolveBurstToken(string token, string startingLocation) => token switch
    {
        "arm" => startingLocation is "right_arm" or "left_arm" ? startingLocation : "right_arm",
        "leg" => startingLocation is "right_leg" or "left_leg" ? startingLocation : "right_leg",
        _ => token,
    };

    public static List<string> BurstHitLocations(string startingLocation, int hitCount)
    {
        if (hitCount <= 0) return [];
        string[]? progression = null;
        try
        {
            if (CombatCatalog().BurstLocationProgression.TryGetValue(startingLocation, out var list) && list.Count > 0)
                progression = list.ToArray();
        }
        catch (IOException)
        {
        }
        if (progression is null || progression.Length == 0)
            progression = DefaultBurstProgression.GetValueOrDefault(startingLocation) ?? [startingLocation];
        var resolved = progression.Select(token => ResolveBurstToken(token, startingLocation)).ToList();
        if (hitCount <= resolved.Count)
            return resolved.Take(hitCount).ToList();
        return resolved.Concat(Enumerable.Repeat(resolved[^1], hitCount - resolved.Count)).ToList();
    }

    public static int JamThresholdFor(LoopCombatant combatant, string mode)
    {
        var threshold = FiringModeConfig(mode).JamThreshold;
        var traits = combatant.WeaponTraits.Select(item => item.ToLowerInvariant()).ToHashSet(StringComparer.Ordinal);
        IReadOnlyDictionary<string, WeaponQualityRules>? qualities = null;
        try { qualities = CombatCatalog().WeaponQualities; }
        catch (IOException) { }
        void Apply(string trait, int fallbackThreshold, int fallbackModifier, bool hasFallbackThreshold)
        {
            if (!traits.Contains(trait)) return;
            if (qualities is not null && qualities.TryGetValue(trait, out var entry))
            {
                if (entry.JamThreshold is int set) threshold = set;
                if (entry.JamThresholdModifier is int mod) threshold += mod;
                return;
            }
            if (hasFallbackThreshold) threshold = fallbackThreshold;
            threshold += fallbackModifier;
        }
        Apply("reliable", 100, 0, true);
        Apply("unreliable", 0, -5, false);
        return threshold;
    }

    public static int WeaponRof(LoopCombatant combatant, string mode) => mode switch
    {
        "semi" => combatant.WeaponRofSemi,
        "full" => combatant.WeaponRofFull,
        _ => combatant.WeaponRofSingle,
    };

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
            combatant.Dead = combatant.CriticalDamage >= combatant.MaxCriticalDamage;
            combatant.Alive = combatant.Alive && !combatant.Dead && combatant.Wounds > 0;
            unit.Alive = !combatant.Dead;
        }
    }

    public static LoopCombatant? CurrentCombatant(TacticalEncounterState state)
    {
        if (state.InitiativeOrder.Count == 0) return null;
        if (state.TurnIndex < 0 || state.TurnIndex >= state.InitiativeOrder.Count) return null;
        return state.Combatants[state.InitiativeOrder[state.TurnIndex]];
    }

    private static List<LoopCombatant> Living(TacticalEncounterState state, bool player, TurnOrderCatalog catalog)
    {
        return state.Combatants.Values
            .Where(c => c.Alive && c.Wounds > 0 && IsPlayerFaction(c.Faction, catalog) == player)
            .OrderBy(c => c.Id, StringComparer.Ordinal)
            .ToList();
    }

    public static string RefreshStatus(TacticalEncounterState state, TurnOrderCatalog? catalog = null)
    {
        var data = Catalog(catalog);
        if (state.Status == "retreated") return state.Status;
        var players = Living(state, true, data);
        var enemies = Living(state, false, data);
        if (enemies.Count == 0 && players.Count > 0) state.Status = "victory";
        else if (players.Count == 0) state.Status = "defeat";
        else state.Status = "active";
        return state.Status;
    }

    private static int HalfMovePoints(LoopCombatant combatant, TurnOrderCatalog catalog)
    {
        var bonus = CharacteristicBonus(combatant.Agility);
        return Math.Max(catalog.Rules.Movement.MinimumPoints, bonus);
    }

    private static bool CanAct(LoopCombatant combatant, TurnOrderCatalog catalog)
    {
        if (!combatant.Alive || combatant.Wounds <= 0) return false;
        foreach (var conditionId in combatant.Conditions)
        {
            if (!catalog.Rules.TryCondition(conditionId, out var rules)) continue;
            if (rules.SkipTurn || !rules.CanAct)
                return false;
        }
        return true;
    }

    private static bool CanMove(LoopCombatant combatant, TurnOrderCatalog catalog)
    {
        if (!CanAct(combatant, catalog)) return false;
        foreach (var conditionId in combatant.Conditions)
        {
            if (catalog.Rules.TryCondition(conditionId, out var rules) && !rules.CanMove)
                return false;
        }
        return true;
    }

    private static void RefreshLife(TacticalEncounterState state, LoopCombatant combatant)
    {
        combatant.Dead = combatant.CriticalDamage >= combatant.MaxCriticalDamage;
        if (combatant.Wounds <= 0 && !combatant.Conditions.Contains("downed"))
        {
            combatant.Conditions.Add("downed");
            combatant.Conditions.Sort(StringComparer.Ordinal);
        }
        combatant.Alive = !combatant.Dead && combatant.Wounds > 0;
        if (state.Board.Units.TryGetValue(combatant.Id, out var unit))
            unit.Alive = !combatant.Dead;
    }

    private sealed record DamageApplyOutcome(int Dealt, int WoundsLost, int CriticalGained, int CriticalDamage, bool Incapacitated, bool Dead);

    private static DamageApplyOutcome ApplyWounds(TacticalEncounterState state, LoopCombatant combatant, int amount, TurnOrderCatalog catalog)
    {
        var dealt = Math.Max(0, amount);
        if (combatant.Dead || dealt <= 0)
            return new DamageApplyOutcome(combatant.Dead ? 0 : dealt, 0, 0, combatant.CriticalDamage, combatant.Wounds <= 0 || combatant.Dead, combatant.Dead);
        var woundsLost = Math.Min(dealt, Math.Max(combatant.Wounds, 0));
        var excess = dealt - woundsLost;
        combatant.Wounds = Math.Max(0, combatant.Wounds - woundsLost);
        var gained = Math.Min(excess, Math.Max(combatant.MaxCriticalDamage - combatant.CriticalDamage, 0));
        combatant.CriticalDamage += gained;
        RefreshLife(state, combatant);
        RefreshStatus(state, catalog);
        return new DamageApplyOutcome(dealt, woundsLost, gained, combatant.CriticalDamage, combatant.Wounds <= 0 || combatant.Dead, combatant.Dead);
    }

    private static void AddCondition(LoopCombatant combatant, string conditionId, TurnOrderCatalog catalog, int? rounds = null)
    {
        if (!combatant.Conditions.Contains(conditionId))
        {
            combatant.Conditions.Add(conditionId);
            combatant.Conditions.Sort(StringComparer.Ordinal);
        }
        if (catalog.Rules.TryCondition(conditionId, out var rules) && rules.Tick == "decrement")
        {
            var wanted = rounds ?? rules.DefaultRounds ?? 1;
            var current = combatant.ConditionRounds.GetValueOrDefault(conditionId);
            combatant.ConditionRounds[conditionId] = Math.Max(current, wanted);
        }
    }

    private static int FatigueThreshold(LoopCombatant combatant)
    {
        var minimum = 1;
        try { minimum = CombatCatalog().Fatigue.ThresholdMinimum; }
        catch (IOException) { }
        var bonus = combatant.Tgh >= 1 ? CharacteristicBonus(combatant.Tgh) : 0;
        return Math.Max(minimum, bonus);
    }

    private static void SyncFatigue(LoopCombatant combatant, TurnOrderCatalog catalog)
    {
        var fatiguedId = "fatigued";
        var unconsciousId = "unconscious";
        try
        {
            var fatigue = CombatCatalog().Fatigue;
            fatiguedId = fatigue.FatiguedCondition;
            unconsciousId = fatigue.UnconsciousCondition;
        }
        catch (IOException) { }
        if (combatant.Fatigue > 0) AddCondition(combatant, fatiguedId, catalog);
        else combatant.Conditions.Remove(fatiguedId);
        var threshold = FatigueThreshold(combatant);
        if (combatant.Fatigue > threshold) AddCondition(combatant, unconsciousId, catalog);
        else if (combatant.Fatigue <= threshold) combatant.Conditions.Remove(unconsciousId);
    }

    private static CriticalInjuryResult? ApplyCriticalInjury(
        TacticalEncounterState state, LoopCombatant combatant, CriticalInjuryResult? injury, TurnOrderCatalog catalog)
    {
        if (injury is null) return null;
        var recorded = injury.Clone();
        combatant.CriticalInjuries.Add(recorded.ToDictionary());
        var effects = recorded.Effects;
        if (effects.StunnedRounds > 0) AddCondition(combatant, "stunned", catalog, effects.StunnedRounds);
        if (effects.Bleeding) AddCondition(combatant, "bleeding", catalog);
        if (effects.Fatigue > 0)
        {
            combatant.Fatigue += effects.Fatigue;
            SyncFatigue(combatant, catalog);
        }
        if (effects.LimbDisabled)
        {
            var location = recorded.Location;
            if (!string.IsNullOrEmpty(location) && !combatant.DisabledLimbs.Contains(location))
            {
                combatant.DisabledLimbs.Add(location);
                combatant.DisabledLimbs.Sort(StringComparer.Ordinal);
            }
            if (location.EndsWith("_leg", StringComparison.Ordinal))
                AddCondition(combatant, "prone", catalog);
        }
        if (recorded.InstantDeath || recorded.Fatal)
        {
            combatant.Wounds = 0;
            combatant.CriticalDamage = combatant.MaxCriticalDamage;
            RefreshLife(state, combatant);
            RefreshStatus(state, catalog);
        }
        return recorded;
    }

    private static CriticalInjuryResult? ResolveCriticalHit(
        TacticalEncounterState state, LoopCombatant attacker, LoopCombatant defender,
        string location, DamageApplyOutcome outcome, TurnOrderCatalog catalog, string? damageType = null)
    {
        if (outcome.CriticalGained <= 0) return null;
        var injury = LookupCriticalInjury(damageType ?? attacker.WeaponDamageType, location, outcome.CriticalDamage);
        return ApplyCriticalInjury(state, defender, injury, catalog);
    }

    private static int InitiativeScore(LoopCombatant combatant, int roll, TurnOrderCatalog catalog)
    {
        var score = roll;
        if (catalog.Rules.Initiative.UseAgilityBonus)
            score += CharacteristicBonus(combatant.Agility);
        foreach (var talentId in combatant.Talents)
            if (catalog.Rules.Initiative.TalentModifiers.TryGetValue(talentId, out var bonus))
                score += bonus;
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
            combatant.Dead = combatant.CriticalDamage >= combatant.MaxCriticalDamage;
            combatant.Alive = combatant.Wounds > 0 && !combatant.Dead;
            if (combatant.Wounds <= 0 && !combatant.Conditions.Contains("downed"))
                combatant.Conditions.Add("downed");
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
            }, grid);
        }
        var rng = new TurnOrderRng(MixSeed(seed, mapId, data), data);
        foreach (var combatant in parsed.OrderBy(c => c.Id, StringComparer.Ordinal))
        {
            var roll = rng.Die(data.Rules.Initiative.DieSides);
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

    private static void TickHazards(TacticalEncounterState state, LoopCombatant combatant, TurnOrderRng rng,
        TurnOrderCatalog catalog, JsonElement grid)
    {
        if (!catalog.Rules.Hazards.ApplyOnTurnStart) return;
        var unit = state.Board.GetUnit(combatant.Id);
        var terrain = TacticalGrid.TerrainDef(grid, state.Board.Tiles[unit.Y][unit.X]);
        if (!terrain.GetProperty("hazard").GetBoolean()) return;
        var profile = state.Board.HazardProfile;
        var damage = 0;
        if (profile.TryGetValue("damage", out var expression) && !string.IsNullOrEmpty(expression))
        {
            damage = RollExpression(rng, expression);
            if (catalog.Rules.Hazards.SoakWithToughness)
                damage = Math.Max(0, damage - CharacteristicBonus(combatant.Tgh));
            var outcome = ApplyWounds(state, combatant, damage, catalog);
            var hazardType = profile.GetValueOrDefault("damage_type") ?? DefaultDamageType;
            ResolveCriticalHit(state, combatant, combatant, "body", outcome, catalog, hazardType);
        }
        if (catalog.Rules.Hazards.ApplyCondition
            && profile.TryGetValue("condition", out var conditionId) && !string.IsNullOrEmpty(conditionId))
            AddCondition(combatant, conditionId, catalog);
        Log(state, new Dictionary<string, object?>
        {
            ["type"] = "hazard_tick",
            ["unit_id"] = combatant.Id,
            ["tag"] = profile.GetValueOrDefault("tag"),
            ["damage"] = damage,
            ["condition"] = profile.GetValueOrDefault("condition"),
            ["wounds"] = combatant.Wounds,
        });
    }

    private static void TickConditions(TacticalEncounterState state, LoopCombatant combatant, TurnOrderRng rng, TurnOrderCatalog catalog)
    {
        var remaining = new List<string>();
        foreach (var conditionId in combatant.Conditions.ToList())
        {
            if (!catalog.Rules.TryCondition(conditionId, out var rules))
            {
                remaining.Add(conditionId);
                continue;
            }
            var tick = rules.Tick;
            if (tick == "damage")
            {
                var amount = rules.Damage ?? 0;
                var outcome = ApplyWounds(state, combatant, amount, catalog);
                ResolveCriticalHit(state, combatant, combatant, "body", outcome, catalog, conditionId == "bleeding" ? "rending" : DefaultDamageType);
                Log(state, new Dictionary<string, object?> { ["type"] = "condition_tick", ["unit_id"] = combatant.Id, ["condition"] = conditionId, ["damage"] = amount, ["wounds"] = combatant.Wounds });
            }
            else if (tick == "damage_die")
            {
                var sides = rules.DamageSides ?? 10;
                var bonus = rules.DamageBonus ?? 0;
                var amount = rng.Die(sides) + bonus;
                var outcome = ApplyWounds(state, combatant, amount, catalog);
                ResolveCriticalHit(state, combatant, combatant, "body", outcome, catalog, conditionId == "burning" ? "energy" : DefaultDamageType);
                Log(state, new Dictionary<string, object?> { ["type"] = "condition_tick", ["unit_id"] = combatant.Id, ["condition"] = conditionId, ["damage"] = amount, ["wounds"] = combatant.Wounds });
            }
            else if (tick == "decrement")
            {
                var current = combatant.ConditionRounds.GetValueOrDefault(conditionId, rules.DefaultRounds ?? 1);
                var left = current - 1;
                combatant.ConditionRounds[conditionId] = Math.Max(0, left);
                Log(state, new Dictionary<string, object?> { ["type"] = "condition_tick", ["unit_id"] = combatant.Id, ["condition"] = conditionId, ["rounds_left"] = combatant.ConditionRounds[conditionId] });
                if (left > 0) remaining.Add(conditionId);
                else combatant.ConditionRounds.Remove(conditionId);
                continue;
            }
            if (!remaining.Contains(conditionId)) remaining.Add(conditionId);
        }
        combatant.Conditions = remaining;
        if (combatant.Wounds <= 0 && !combatant.Conditions.Contains("downed"))
            combatant.Conditions.Add("downed");
    }

    public static BeginTurnOutcome BeginTurn(TacticalEncounterState state, TurnOrderCatalog? catalog = null, JsonElement? gridCatalog = null)
    {
        var data = Catalog(catalog);
        var grid = gridCatalog ?? BoundMaps();
        Require(state.Status == "active", "encounter_over", $"encounter status is {state.Status}");
        var combatant = CurrentCombatant(state);
        Require(combatant is not null, "no_actor", "no current combatant");
        if (state.TurnBegun)
        {
            if (!combatant!.Alive || combatant.Wounds <= 0)
            {
                state.TurnBegun = false;
                return new BeginTurnOutcome { Advance = AdvanceTurn(state, data, grid, combatant.Id) };
            }
            return new BeginTurnOutcome { Begin = new BeginTurnResult { Ok = true, UnitId = combatant.Id, Skipped = false, AlreadyBegun = true } };
        }

        combatant!.HalfActionsLeft = data.Rules.ActionEconomy.HalfActionsPerTurn;
        combatant.ReactionAvailable = data.Rules.ActionEconomy.ReactionsPerRound > 0;
        combatant.DefensiveStance = false;
        combatant.Delayed = false;
        var unit = state.Board.GetUnit(combatant.Id);
        unit.MovementPoints = HalfMovePoints(combatant, data);

        var rng = new TurnOrderRng(state.RngState, data);
        if (combatant.Alive && combatant.Wounds > 0)
            TickHazards(state, combatant, rng, data, grid);
        var skipped = !CanAct(combatant, data);
        if (combatant.Alive && combatant.Wounds > 0)
            TickConditions(state, combatant, rng, data);
        state.RngState = rng.State;
        state.TurnBegun = true;
        SyncPositions(state);
        Log(state, new Dictionary<string, object?>
        {
            ["type"] = "begin_turn",
            ["unit_id"] = combatant.Id,
            ["round"] = state.RoundNumber,
            ["skipped"] = skipped,
            ["half_actions_left"] = combatant.HalfActionsLeft,
        });
        if (skipped)
        {
            state.TurnBegun = false;
            return new BeginTurnOutcome { Advance = AdvanceTurn(state, data, grid, combatant.Id) };
        }
        return new BeginTurnOutcome { Begin = new BeginTurnResult { Ok = true, UnitId = combatant.Id, Skipped = false, AlreadyBegun = false } };
    }

    static void ReadyWeapon(LoopCombatant combatant)
    {
        if (combatant.WeaponRange <= 1)
        {
            combatant.WeaponClip = 0;
            combatant.Ammo = 0;
            combatant.WeaponSpent = false;
            combatant.WeaponRofSingle = 0;
            combatant.WeaponRofSemi = 0;
            combatant.WeaponRofFull = 0;
            combatant.Jammed = false;
            return;
        }
        if (combatant.WeaponClip <= 0 && combatant.Ammo <= 0 && !combatant.WeaponSpent)
            combatant.WeaponClip = 1;
        if (combatant.WeaponClip > 0 && combatant.Ammo <= 0 && !combatant.WeaponSpent)
            combatant.Ammo = combatant.WeaponClip;
        if (combatant.ReloadActions <= 0)
            combatant.ReloadActions = 2;
        if (combatant.WeaponRofSingle <= 0 && combatant.WeaponRofSemi <= 0 && combatant.WeaponRofFull <= 0)
            combatant.WeaponRofSingle = 1;
        combatant.WeaponSpent = combatant.WeaponClip > 0 && combatant.Ammo <= 0;
    }

    public static int ReloadCost(LoopCombatant combatant) => combatant.ReloadActions <= 1 ? 1 : 2;

    static int SpendAmmo(LoopCombatant attacker, int rounds = 1)
    {
        if (attacker.WeaponClip <= 0) return Math.Max(0, rounds);
        var spent = Math.Min(Math.Max(0, rounds), Math.Max(0, attacker.Ammo));
        attacker.Ammo = Math.Max(0, attacker.Ammo - spent);
        attacker.WeaponSpent = attacker.Ammo <= 0;
        return spent;
    }

    private static void SpendActions(LoopCombatant combatant, TurnOrderActionRules action)
    {
        var cost = action.HalfActions;
        if (action.Id == "reload")
            cost = ReloadCost(combatant);
        Require(combatant.HalfActionsLeft >= cost, "insufficient_actions",
            $"{combatant.Id} needs {cost} half actions and has {combatant.HalfActionsLeft}");
        combatant.HalfActionsLeft -= cost;
    }

    private static int AttackModifierFromConditions(LoopCombatant combatant, TurnOrderCatalog catalog)
    {
        var total = 0;
        foreach (var conditionId in combatant.Conditions)
        {
            if (catalog.Rules.TryCondition(conditionId, out var rules) && rules.AttackModifier is int mod)
                total += mod;
        }
        if (combatant.Fatigue > 0)
        {
            var modifier = -10;
            try { modifier = CombatCatalog().Fatigue.TestModifier; }
            catch (IOException) { }
            total += modifier;
        }
        return total;
    }

    private static bool ResolveTest(int roll, int target) => Dice.ResolveTest(roll, target).Success;

    public static int ArmourFor(LoopCombatant defender, string location)
        => defender.ArmourByLocation.TryGetValue(location, out var rating) ? rating : defender.Armour;

    private static ReactionResult? MaybeReact(
        TacticalEncounterState state, LoopCombatant defender, string attackKind, string? requested,
        TurnOrderRng rng, TurnOrderCatalog catalog)
    {
        if (!defender.ReactionAvailable || !defender.Alive) return null;
        var reactionId = requested;
        if (reactionId is null && catalog.Rules.Combat.AiAutoReact
            && !IsPlayerFaction(defender.Faction, catalog))
            reactionId = attackKind == "melee" ? "parry" : "dodge";
        if (string.IsNullOrEmpty(reactionId)) return null;
        Require(catalog.Rules.TryReaction(reactionId, out var rules), "unknown_reaction", $"unknown reaction {reactionId}");
        if (rules.Vs == "melee" && attackKind != "melee") return null;
        if (reactionId == "opportunity_attack") return null;
        var characteristic = rules.Characteristic switch
        {
            "agil" => defender.Agility,
            "ws" => defender.Ws,
            _ => defender.Bs,
        };
        var target = characteristic + rules.Modifier;
        var roll = rng.D100();
        var success = ResolveTest(roll, target);
        defender.ReactionAvailable = false;
        var result = new ReactionResult
        {
            Reaction = reactionId,
            UnitId = defender.Id,
            Roll = roll,
            Target = target,
            Success = success,
        };
        Log(state, new Dictionary<string, object?>
        {
            ["type"] = "reaction",
            ["reaction"] = reactionId,
            ["unit_id"] = defender.Id,
            ["roll"] = roll,
            ["target"] = target,
            ["success"] = success,
        });
        return result;
    }

    public static AttackResult ResolveAttack(
        TacticalEncounterState state, string attackerId, string defenderId, TurnOrderRng rng,
        TurnOrderCatalog catalog, JsonElement grid, bool? melee = null, int wsBonus = 0,
        string? reaction = null, bool opportunity = false, string fireMode = "single")
    {
        var attacker = state.Combatants[attackerId];
        var defender = state.Combatants[defenderId];
        Require(attacker.Alive && !defender.Dead, "unit_dead", "attacker and defender must be alive");
        var attackerUnit = state.Board.GetUnit(attackerId);
        var defenderUnit = state.Board.GetUnit(defenderId);
        var distance = TacticalGrid.ChebyshevDistance(attackerUnit.X, attackerUnit.Y, defenderUnit.X, defenderUnit.Y);
        var meleeRange = catalog.Rules.Combat.MeleeRange;
        var useMelee = melee ?? distance <= meleeRange;
        var mode = useMelee ? "single" : (string.IsNullOrWhiteSpace(fireMode) ? "single" : fireMode.ToLowerInvariant());
        Require(mode is "single" or "semi" or "full", "invalid_fire_mode", $"unknown firing mode {fireMode}");
        var ammoSpent = 0;
        var hits = 1;
        var degrees = 0;
        if (!useMelee)
        {
            ReadyWeapon(attacker);
            Require(!attacker.Jammed, "weapon_jammed", $"{attackerId} must clear a jam before firing again");
            Require(!attacker.WeaponSpent, "weapon_spent", $"{attackerId} must reload before firing again");
            if (mode != "single")
                Require(distance > meleeRange, "burst_requires_ranged", $"{attackerId} cannot burst while engaged in melee");
            var rof = WeaponRof(attacker, mode);
            Require(rof > 0, "fire_mode_unavailable", $"{attackerId} cannot use firing mode {mode}");
            if (attacker.WeaponClip > 0)
                Require(attacker.Ammo > 0, "weapon_spent", $"{attackerId} must reload before firing again");
        }
        var coverAp = 0;
        var gangBonus = 0;
        string? rangeBand = null;
        var totalBs = 0;
        int target;
        string attackKind;
        if (useMelee)
        {
            var context = TacticalGrid.EvaluateMeleeEngagement(state.Board, attackerId, defenderId, grid);
            Require(context.Ok, context.Reason ?? "not_adjacent", $"{attackerId} cannot melee {defenderId}");
            gangBonus = context.GangBonus;
            target = attacker.Ws + gangBonus + wsBonus + attacker.AimBonus;
            attackKind = "melee";
        }
        else
        {
            Require(distance <= attacker.WeaponRange, "out_of_range", $"{defenderId} is beyond {attackerId} weapon range");
            var context = TacticalGrid.EvaluateRangedShot(state.Board, attackerId, defenderId, grid);
            Require(context.Ok, context.Reason ?? "no_los", $"{attackerId} cannot shoot {defenderId}");
            target = attacker.Bs + context.TotalBsModifier + attacker.AimBonus + FiringModeConfig(mode).Modifier;
            coverAp = catalog.Rules.Combat.CoverAddsArmour ? context.CoverAp : 0;
            rangeBand = context.RangeBand;
            totalBs = context.TotalBsModifier;
            attackKind = "ranged";
        }
        target += AttackModifierFromConditions(attacker, catalog);
        if (defender.DefensiveStance)
            target += catalog.Rules.Action("defensive_stance").IncomingModifier ?? 0;
        if (attackKind == "ranged")
        {
            var wanted = mode == "single" ? 1 : WeaponRof(attacker, mode);
            ammoSpent = SpendAmmo(attacker, wanted);
        }
        var roll = rng.D100();
        var test = Dice.ResolveTest(roll, target);
        var hit = test.Success;
        degrees = test.DegreesOfSuccess;
        var jammedNow = false;
        if (attackKind == "ranged" && roll >= JamThresholdFor(attacker, mode))
        {
            attacker.Jammed = true;
            jammedNow = true;
            hit = false;
        }
        else if (hit && attackKind == "ranged" && mode != "single")
        {
            var per = FiringModeConfig(mode).DosPerExtraHit;
            var rof = WeaponRof(attacker, mode);
            hits = per <= 0 ? 1 : Math.Min(rof, Math.Min(ammoSpent, 1 + degrees / per));
        }
        var aimUsed = attacker.AimBonus;
        if (catalog.Rules.Action("standard_attack").ConsumesAim)
            attacker.AimBonus = 0;
        if (hit && !opportunity && ShouldPausePlayerReaction(state, attacker, defender, reaction, catalog))
        {
            state.PendingReaction = new PendingReactionState
            {
                AttackerId = attackerId,
                DefenderId = defenderId,
                Kind = attackKind,
                Melee = useMelee,
                WsBonus = wsBonus,
                Opportunity = opportunity,
                Roll = roll,
                Target = target,
                CoverAp = coverAp,
                RangeBand = rangeBand,
                TotalBsModifier = totalBs,
                GangBonus = gangBonus,
                Distance = distance,
                FireMode = mode,
                Hits = hits,
                AmmoSpent = ammoSpent,
                DegreesOfSuccess = degrees,
            };
            Log(state, new Dictionary<string, object?>
            {
                ["type"] = "incoming_attack",
                ["attacker_id"] = attackerId,
                ["defender_id"] = defenderId,
                ["kind"] = attackKind,
                ["hit"] = true,
                ["cover_ap"] = coverAp,
            });
            return new AttackResult
            {
                Ok = true,
                PendingReaction = true,
                AttackerId = attackerId,
                DefenderId = defenderId,
                Kind = attackKind,
                Opportunity = opportunity,
                Hit = true,
                Roll = roll,
                Target = target,
                DamageRoll = 0,
                DamageDealt = 0,
                DefenderWounds = defender.Wounds,
                DefenderAlive = defender.Alive,
                CoverAp = coverAp,
                RangeBand = rangeBand,
                TotalBsModifier = totalBs,
                GangBonus = gangBonus,
                Reaction = null,
                Distance = distance,
                FireMode = mode,
                Hits = hits,
                AmmoSpent = ammoSpent,
                Jammed = false,
            };
        }
        return FinishAttack(state, attacker, defender, rng, catalog, attackKind, opportunity, hit, roll, target,
            coverAp, rangeBand, totalBs, gangBonus, distance, reaction, aimUsed, mode, hit ? hits : 0, ammoSpent, jammedNow, degrees);
    }

    static bool ShouldPausePlayerReaction(TacticalEncounterState state, LoopCombatant attacker, LoopCombatant defender,
        string? requested, TurnOrderCatalog catalog) =>
        state.InteractivePlayerReactions
        && requested is null
        && defender.ReactionAvailable
        && defender.Alive
        && IsPlayerFaction(defender.Faction, catalog)
        && !IsPlayerFaction(attacker.Faction, catalog);

    static AttackResult FinishAttack(
        TacticalEncounterState state, LoopCombatant attacker, LoopCombatant defender, TurnOrderRng rng,
        TurnOrderCatalog catalog, string attackKind, bool opportunity, bool hit, int roll, int target,
        int coverAp, string? rangeBand, int totalBs, int gangBonus, int distance, string? reaction, int aimUsed = 0,
        string fireMode = "single", int hits = 1, int ammoSpent = 0, bool jammed = false, int degreesOfSuccess = 0)
    {
        ReactionResult? reactionResult = null;
        if (hit)
        {
            reactionResult = MaybeReact(state, defender, attackKind, reaction, rng, catalog);
            if (reactionResult is not null && reactionResult.Success) hit = false;
        }
        var damageRoll = 0;
        var damageDealt = 0;
        var soak = 0;
        var hitLocation = "";
        var locationAp = 0;
        var hitLocations = new List<string>();
        var hitDetails = new List<HitDetail>();
        var resolvedHits = 0;
        var injuries = new List<CriticalInjuryResult>();
        var criticalGained = 0;
        if (hit)
        {
            hitLocation = HitLocation(roll);
            var count = Math.Max(1, hits);
            var planned = attackKind == "ranged" ? BurstHitLocations(hitLocation, count) : Enumerable.Repeat(hitLocation, count).ToList();
            foreach (var location in planned)
            {
                locationAp = ArmourFor(defender, location);
                var oneRoll = rng.Die(attacker.WeaponDamageSides) + attacker.WeaponBonus;
                var oneSoak = CharacteristicBonus(defender.Tgh) + Math.Max(0, locationAp + coverAp - attacker.WeaponPen);
                var oneDamage = Math.Max(catalog.Rules.Combat.MinimumDamage, oneRoll - oneSoak);
                var outcome = ApplyWounds(state, defender, oneDamage, catalog);
                var injury = ResolveCriticalHit(state, attacker, defender, location, outcome, catalog);
                damageRoll += oneRoll;
                soak += oneSoak;
                damageDealt += oneDamage;
                resolvedHits++;
                criticalGained += outcome.CriticalGained;
                hitLocations.Add(location);
                if (injury is not null) injuries.Add(injury);
                hitDetails.Add(new HitDetail
                {
                    Location = location,
                    LocationAp = locationAp,
                    DamageRoll = oneRoll,
                    Soak = oneSoak,
                    DamageDealt = oneDamage,
                    CriticalGained = outcome.CriticalGained,
                    CriticalDamage = defender.CriticalDamage,
                    CriticalInjury = injury,
                });
                if (defender.Wounds <= 0 || defender.Dead) break;
            }
            locationAp = hitDetails[0].LocationAp;
            if (hitDetails.Count == 1)
                soak = hitDetails[0].Soak;
        }
        var result = new AttackResult
        {
            Ok = true,
            AttackerId = attacker.Id,
            DefenderId = defender.Id,
            Kind = attackKind,
            Opportunity = opportunity,
            Hit = hit,
            Roll = roll,
            Target = target,
            DamageRoll = damageRoll,
            DamageDealt = damageDealt,
            DefenderWounds = defender.Wounds,
            DefenderAlive = defender.Alive,
            DefenderDead = defender.Dead,
            DefenderCriticalDamage = defender.CriticalDamage,
            CriticalGained = criticalGained,
            CriticalDamage = defender.CriticalDamage,
            CriticalInjuries = injuries,
            CoverAp = coverAp,
            Soak = soak,
            Armour = hit ? locationAp : ArmourFor(defender, "body"),
            HitLocation = hitLocation,
            LocationAp = hit ? locationAp : 0,
            ToughnessBonus = CharacteristicBonus(defender.Tgh),
            RangeBand = rangeBand,
            TotalBsModifier = totalBs,
            GangBonus = gangBonus,
            Reaction = reactionResult,
            Distance = distance,
            FireMode = fireMode,
            Hits = resolvedHits,
            HitLocations = hitLocations,
            HitDetails = hitDetails,
            AmmoSpent = ammoSpent,
            Jammed = jammed || attacker.Jammed,
            DegreesOfSuccess = degreesOfSuccess,
            Ammo = attacker.Ammo,
            WeaponClip = attacker.WeaponClip,
        };
        Log(state, new Dictionary<string, object?>
        {
            ["type"] = opportunity ? "opportunity_attack" : "attack",
            ["attacker_id"] = attacker.Id,
            ["defender_id"] = defender.Id,
            ["kind"] = attackKind,
            ["hit"] = hit,
            ["roll"] = roll,
            ["target"] = target,
            ["damage_dealt"] = damageDealt,
            ["defender_wounds"] = defender.Wounds,
            ["range_band"] = rangeBand,
            ["cover_ap"] = coverAp,
            ["soak"] = soak,
            ["armour"] = hit ? locationAp : ArmourFor(defender, "body"),
            ["hit_location"] = hitLocation,
            ["location_ap"] = hit ? locationAp : 0,
            ["toughness_bonus"] = CharacteristicBonus(defender.Tgh),
            ["aim_bonus"] = aimUsed,
            ["ammo"] = attacker.Ammo,
            ["weapon_clip"] = attacker.WeaponClip,
            ["fire_mode"] = fireMode,
            ["hits"] = resolvedHits,
            ["hit_locations"] = hitLocations,
            ["hit_details"] = hitDetails.Select(item => item.ToDictionary()).ToList(),
            ["ammo_spent"] = ammoSpent,
            ["jammed"] = jammed || attacker.Jammed,
            ["critical_gained"] = criticalGained,
            ["critical_damage"] = defender.CriticalDamage,
            ["critical_injuries"] = injuries.Select(item => item.ToDictionary()).ToList(),
            ["defender_dead"] = defender.Dead,
            ["dodged"] = reactionResult is not null && reactionResult.Success && reactionResult.Reaction == "dodge",
            ["parried"] = reactionResult is not null && reactionResult.Success && reactionResult.Reaction == "parry",
        });
        return result;
    }

    public static AttackResult ResolvePendingReaction(
        TacticalEncounterState state, string choice, TurnOrderCatalog? catalog = null)
    {
        var data = Catalog(catalog);
        Require(state.PendingReaction is not null, "no_pending_reaction", "no reaction is waiting");
        Require(choice is "dodge" or "parry" or "take_hit", "invalid_reaction", "choice must be dodge, parry, or take_hit");
        var pending = state.PendingReaction!;
        var attacker = state.Combatants[pending.AttackerId];
        var defender = state.Combatants[pending.DefenderId];
        if (choice == "parry")
            Require(pending.Kind == "melee", "invalid_reaction", "parry is only available against melee attacks");
        var rng = new TurnOrderRng(state.RngState, data);
        var reaction = choice == "take_hit" ? null : choice;
        var result = FinishAttack(
            state, attacker, defender, rng, data,
            string.IsNullOrEmpty(pending.Kind) ? "melee" : pending.Kind,
            pending.Opportunity,
            true,
            pending.Roll,
            pending.Target,
            pending.CoverAp,
            pending.RangeBand,
            pending.TotalBsModifier,
            pending.GangBonus,
            pending.Distance,
            reaction,
            0,
            string.IsNullOrEmpty(pending.FireMode) ? "single" : pending.FireMode,
            pending.Hits > 0 ? pending.Hits : 1,
            pending.AmmoSpent,
            false,
            pending.DegreesOfSuccess);
        state.RngState = rng.State;
        state.PendingReaction = null;
        result.Choice = choice;
        var advanced = AdvanceIfCurrentDown(state, data);
        if (advanced is not null) result.Advance = advanced;
        return result;
    }

    public static AdvanceTurnResult? AdvanceIfCurrentDown(
        TacticalEncounterState state, TurnOrderCatalog? catalog = null, JsonElement? gridCatalog = null)
    {
        var data = Catalog(catalog);
        var grid = gridCatalog ?? BoundMaps();
        if (state.Status != "active" || state.PendingReaction is not null) return null;
        var current = CurrentCombatant(state);
        if (current is null || (current.Alive && current.Wounds > 0)) return null;
        state.TurnBegun = false;
        return AdvanceTurn(state, data, grid, current.Id);
    }

    static bool ShotBlocked(LoopCombatant combatant) =>
        combatant.WeaponRange > 1 && (combatant.Jammed || combatant.WeaponSpent);

    static void PrepareAiShot(LoopCombatant combatant, Func<string, int?, int?, string?, ActionResult?> act)
    {
        if (combatant.WeaponRange <= 1 || combatant.HalfActionsLeft < 1) return;
        if (combatant.Jammed) act("clear_jam", null, null, null);
        if (combatant.WeaponSpent && combatant.HalfActionsLeft >= 1) act("reload", null, null, null);
    }

    private static List<AttackResult> ResolveOpportunityAttacks(
        TacticalEncounterState state, string moverId, int destX, int destY,
        TurnOrderRng rng, TurnOrderCatalog catalog, JsonElement grid)
    {
        var trigger = TacticalGrid.DisengageTriggersOpportunityAttack(state.Board, moverId, destX, destY, grid);
        var results = new List<AttackResult>();
        if (!trigger.Triggers) return results;
        foreach (var enemyId in trigger.ThreateningEnemyIds)
        {
            var enemy = state.Combatants[enemyId];
            var mover = state.Combatants[moverId];
            if (!enemy.Alive || !mover.Alive || !enemy.ReactionAvailable) continue;
            if (!CanAct(enemy, catalog)) continue;
            enemy.ReactionAvailable = false;
            var attack = ResolveAttack(state, enemyId, moverId, rng, catalog, grid, melee: true, opportunity: true);
            results.Add(attack);
            if (!mover.Alive) break;
        }
        return results;
    }

    private static MoveActionResult DoMove(
        TacticalEncounterState state, LoopCombatant combatant, int destX, int destY, int mp,
        TurnOrderCatalog catalog, JsonElement grid, TurnOrderRng rng, TurnOrderActionRules action)
    {
        Require(CanMove(combatant, catalog), "cannot_move", $"{combatant.Id} cannot move");
        var unit = state.Board.GetUnit(combatant.Id);
        unit.MovementPoints = mp;
        var opportunity = new List<AttackResult>();
        if (action.TriggersOpportunity && !action.AvoidsOpportunity)
        {
            opportunity = ResolveOpportunityAttacks(state, combatant.Id, destX, destY, rng, catalog, grid);
            if (!combatant.Alive)
            {
                return new MoveActionResult
                {
                    Ok = false,
                    Reason = "downed_by_opportunity",
                    OpportunityAttacks = opportunity,
                    Moved = false,
                };
            }
        }
        MoveResult moved;
        try { moved = TacticalGrid.MoveUnit(state.Board, combatant.Id, destX, destY, grid); }
        catch (TacticalGridException ex) { throw new TacticalLoopException(ex.Code, ex.Message); }
        SyncPositions(state);
        return new MoveActionResult
        {
            Ok = true,
            Moved = true,
            Path = moved.Path.Select(p => new PathPoint(p.X, p.Y)).ToList(),
            Cost = moved.Cost,
            X = combatant.X,
            Y = combatant.Y,
            Hazards = moved.Hazards.ToList(),
            OpportunityAttacks = opportunity,
        };
    }

    public static ActionResult ExecuteAction(
        TacticalEncounterState state, string actionId, TurnOrderCatalog? catalog = null, JsonElement? gridCatalog = null,
        int? destX = null, int? destY = null, string? targetId = null, string? reaction = null)
    {
        var data = Catalog(catalog);
        var grid = gridCatalog ?? BoundMaps();
        Require(state.Status == "active", "encounter_over", $"encounter status is {state.Status}");
        Require(state.PendingReaction is null, "pending_reaction", "resolve the waiting reaction first");
        if (!state.TurnBegun)
        {
            BeginTurn(state, data, grid);
            if (state.Status != "active")
                return new ActionResult { Ok = false, Reason = state.Status, EncounterStopped = true };
        }
        var combatant = CurrentCombatant(state);
        Require(combatant is not null, "no_actor", "no current combatant");
        Require(CanAct(combatant!, data), "cannot_act", $"{combatant!.Id} cannot act");
        Require(data.Rules.TryAction(actionId, out var action), "unknown_action", $"unknown action {actionId}");
        if (actionId is "standard_attack" or "semi_burst" or "full_burst" && !string.IsNullOrEmpty(targetId) && state.Combatants.ContainsKey(targetId))
        {
            var origin = state.Board.GetUnit(combatant.Id);
            var dest = state.Board.GetUnit(targetId);
            var distance = TacticalGrid.ChebyshevDistance(origin.X, origin.Y, dest.X, dest.Y);
            var rangedShot = actionId != "standard_attack" || distance > data.Rules.Combat.MeleeRange;
            if (rangedShot)
            {
                ReadyWeapon(combatant);
                Require(!combatant.Jammed, "weapon_jammed", $"{combatant.Id} must clear a jam before firing again");
            }
        }
        SpendActions(combatant, action);
        if (actionId is not "delay" and not "end_turn")
            Log(state, new Dictionary<string, object?> { ["type"] = "action", ["unit_id"] = combatant.Id, ["action_id"] = actionId, ["ok"] = true });
        var rng = new TurnOrderRng(state.RngState, data);
        var result = new ActionResult { Ok = true, ActionId = actionId, UnitId = combatant.Id };

        void ApplyMove(MoveActionResult moved)
        {
            result.Ok = moved.Ok;
            result.Reason = moved.Reason;
            result.Moved = moved.Moved;
            result.OpportunityAttacks = moved.OpportunityAttacks;
            if (moved.Ok)
            {
                result.Path = moved.Path;
                result.Cost = moved.Cost;
                result.X = moved.X;
                result.Y = moved.Y;
                result.Hazards = moved.Hazards;
            }
        }

        if (actionId is "half_move" or "full_move" or "disengage")
        {
            Require(destX is not null && destY is not null, "missing_destination", $"{actionId} needs dest_x and dest_y");
            if (actionId == "disengage")
            {
                var engaged = false;
                var unit = state.Board.GetUnit(combatant.Id);
                foreach (var other in state.Combatants.Values)
                {
                    if (!other.Alive || other.Faction == combatant.Faction) continue;
                    var otherUnit = state.Board.GetUnit(other.Id);
                    if (TacticalGrid.ChebyshevDistance(unit.X, unit.Y, otherUnit.X, otherUnit.Y)
                        <= data.Rules.Combat.MeleeRange)
                    {
                        engaged = true;
                        break;
                    }
                }
                Require(engaged, "not_engaged", $"{combatant.Id} is not engaged");
            }
            var multiplier = actionId == "full_move" ? data.Rules.Movement.FullMoveMultiplier : 1;
            var mp = HalfMovePoints(combatant, data) * multiplier;
            ApplyMove(DoMove(state, combatant, destX!.Value, destY!.Value, mp, data, grid, rng, action));
        }
        else if (actionId is "aim_half" or "aim_full")
        {
            combatant.AimBonus = action.AimBonus ?? 0;
            result.AimBonus = combatant.AimBonus;
        }
        else if (actionId is "standard_attack" or "semi_burst" or "full_burst")
        {
            Require(!string.IsNullOrEmpty(targetId), "missing_target", $"{actionId} needs target_id");
            Require(state.Combatants.ContainsKey(targetId!), "unknown_unit", $"unknown target {targetId}");
            var fireMode = actionId == "standard_attack"
                ? "single"
                : action.FireMode ?? (actionId == "semi_burst" ? "semi" : "full");
            result.Shot = ResolveAttack(state, combatant.Id, targetId!, rng, data, grid, reaction: reaction, fireMode: fireMode);
            result.Ok = result.Shot.Ok;
        }
        else if (actionId == "charge")
        {
            Require(!string.IsNullOrEmpty(targetId), "missing_target", "charge needs target_id");
            Require(destX is not null && destY is not null, "missing_destination", "charge needs dest_x and dest_y");
            Require(state.Combatants.TryGetValue(targetId!, out var target) && target.Alive, "unknown_unit", $"unknown target {targetId}");
            var targetUnit = state.Board.GetUnit(targetId!);
            Require(TacticalGrid.ChebyshevDistance(destX!.Value, destY!.Value, targetUnit.X, targetUnit.Y)
                == data.Rules.Combat.MeleeRange,
                "invalid_charge", "charge destination must be adjacent to the target");
            var mp = HalfMovePoints(combatant, data) * data.Rules.Movement.ChargeMultiplier;
            ApplyMove(DoMove(state, combatant, destX.Value, destY.Value, mp, data, grid, rng, action));
            if (combatant.Alive && target!.Alive)
                result.Attack = ResolveAttack(state, combatant.Id, targetId!, rng, data, grid, melee: true, wsBonus: action.WsBonus ?? 0, reaction: reaction);
        }
        else if (actionId == "defensive_stance")
        {
            combatant.DefensiveStance = true;
            result.DefensiveStance = true;
        }
        else if (actionId == "reload")
        {
            ReadyWeapon(combatant);
            Require(combatant.WeaponRange > 1, "cannot_reload", $"{combatant.Id} has no magazine to reload");
            combatant.Ammo = combatant.WeaponClip > 0 ? combatant.WeaponClip : combatant.Ammo;
            combatant.WeaponSpent = false;
            result.WeaponSpent = false;
            result.Ammo = combatant.Ammo;
            result.WeaponClip = combatant.WeaponClip;
            result.Jammed = combatant.Jammed;
        }
        else if (actionId == "clear_jam")
        {
            ReadyWeapon(combatant);
            Require(combatant.WeaponRange > 1, "cannot_clear_jam", $"{combatant.Id} has no ranged weapon to clear");
            Require(combatant.Jammed, "not_jammed", $"{combatant.Id} weapon is not jammed");
            combatant.Jammed = false;
            result.Jammed = false;
            Log(state, new Dictionary<string, object?> { ["type"] = "clear_jam", ["unit_id"] = combatant.Id, ["jammed"] = false });
        }
        else if (actionId == "use_power")
        {
            Require(!string.IsNullOrEmpty(targetId), "missing_target", "use_power needs target_id");
            Require(state.Combatants.TryGetValue(targetId!, out var target) && !target.Dead, "unknown_unit", $"unknown target {targetId}");
            var powerTarget = combatant.Wp;
            var roll = rng.D100();
            var success = ResolveTest(roll, powerTarget);
            var damage = 0;
            if (success)
            {
                damage = rng.Die(action.DamageSides ?? 10) + (action.DamageBonus ?? 0);
                var outcome = ApplyWounds(state, target!, damage, data);
                ResolveCriticalHit(state, combatant, target!, "body", outcome, data, "energy");
            }
            result.Hit = success;
            result.Roll = roll;
            result.Target = powerTarget;
            result.DamageDealt = damage;
            result.DefenderWounds = target!.Wounds;
            result.TargetId = targetId;
            Log(state, new Dictionary<string, object?> { ["type"] = "power", ["unit_id"] = combatant.Id, ["target_id"] = targetId, ["hit"] = success, ["damage_dealt"] = damage });
        }
        else if (actionId == "delay")
        {
            combatant.Delayed = true;
            combatant.HalfActionsLeft = 0;
            result.Delayed = true;
            state.RngState = rng.State;
            result.Advance = AdvanceTurn(state, data, grid);
            return result;
        }
        else if (actionId == "end_turn")
        {
            combatant.HalfActionsLeft = 0;
            state.RngState = rng.State;
            result.Advance = AdvanceTurn(state, data, grid);
            return result;
        }
        else
        {
            throw new TacticalLoopException("unknown_action", $"unhandled action {actionId}");
        }

        state.RngState = rng.State;
        SyncPositions(state);
        result.HalfActionsLeft = combatant.HalfActionsLeft;
        result.Status = state.Status;
        var advanced = AdvanceIfCurrentDown(state, data, grid);
        if (advanced is not null) result.Advance = advanced;
        return result;
    }

    private static string DistanceBand(int distance, TurnOrderCatalog catalog)
    {
        foreach (var bandId in new[] { "engaged", "short", "medium", "long" })
        {
            if (!catalog.Rules.Ai.DistanceBands.TryGetValue(bandId, out var band)) continue;
            if (band.Min <= distance && distance <= band.Max)
                return bandId;
        }
        return "long";
    }

    private static string MapAiRole(string role, TurnOrderCatalog catalog)
    {
        if (!string.IsNullOrEmpty(role) && catalog.Rules.Ai.BestiaryRoleMap.TryGetValue(role, out var mapped))
            return string.IsNullOrEmpty(mapped) ? "bruiser" : mapped;
        if (RequiredAiRoles.Contains(role)) return role;
        return "bruiser";
    }

    private static LoopCombatant? NearestEnemy(TacticalEncounterState state, LoopCombatant combatant)
    {
        var unit = state.Board.GetUnit(combatant.Id);
        LoopCombatant? best = null;
        var bestDist = int.MaxValue;
        foreach (var other in state.Combatants.Values.OrderBy(c => c.Id, StringComparer.Ordinal))
        {
            if (!other.Alive || other.Faction == combatant.Faction) continue;
            var otherUnit = state.Board.GetUnit(other.Id);
            var dist = TacticalGrid.ChebyshevDistance(unit.X, unit.Y, otherUnit.X, otherUnit.Y);
            if (best is null || dist < bestDist || (dist == bestDist && string.CompareOrdinal(other.Id, best.Id) < 0))
            {
                best = other;
                bestDist = dist;
            }
        }
        return best;
    }

    private static string ChooseIntent(TacticalEncounterState state, LoopCombatant combatant, LoopCombatant? enemy, TurnOrderCatalog catalog, BestiaryCatalog? bestiary = null)
    {
        if (enemy is null) return catalog.Rules.Ai.FallbackIntent;
        var unit = state.Board.GetUnit(combatant.Id);
        var enemyUnit = state.Board.GetUnit(enemy.Id);
        var distance = TacticalGrid.ChebyshevDistance(unit.X, unit.Y, enemyUnit.X, enemyUnit.Y);
        var band = DistanceBand(distance, catalog);
        var alliesAlive = state.Combatants.Values.Count(other => other.Alive && other.Faction == combatant.Faction && other.Id != combatant.Id);
        if (!string.IsNullOrEmpty(combatant.TemplateId))
        {
            try
            {
                bestiary ??= Bestiary.LoadBestiary(Path.Combine(ResolveCombatDataDir(null), "bestiary.json"));
                var template = Bestiary.GetAdversary(combatant.TemplateId, bestiary);
                var instance = Bestiary.SpawnAdversary(template, combatant.Id);
                instance.CurrentWounds = combatant.Wounds;
                instance.MaxWounds = combatant.WoundsMax;
                return Bestiary.ChooseTacticalIntent(instance, band, alliesAlive, bestiary);
            }
            catch (BestiaryException)
            {
            }
        }
        var health = combatant.WoundsMax <= 0 ? 0 : (combatant.Wounds * 100) / combatant.WoundsMax;
        if (health <= catalog.Rules.Ai.LowHealthPercent)
            return catalog.Rules.Ai.FallbackIntent;
        var role = MapAiRole(combatant.AiRole, catalog);
        return catalog.Rules.Ai.Intents[role][band];
    }

    private static (int X, int Y)? BestStepToward(TacticalEncounterState state, LoopCombatant combatant, int targetX, int targetY, JsonElement grid, bool maximize = false)
    {
        if (!combatant.Alive || combatant.Wounds <= 0) return null;
        var tiles = TacticalGrid.ReachableTiles(state.Board, combatant.Id, grid);
        var unit = state.Board.GetUnit(combatant.Id);
        (int X, int Y)? best = null;
        (int Dist, int Y, int X)? bestKey = null;
        foreach (var tile in tiles)
        {
            if (tile.X == unit.X && tile.Y == unit.Y) continue;
            var dist = TacticalGrid.ChebyshevDistance(tile.X, tile.Y, targetX, targetY);
            var key = (maximize ? -dist : dist, tile.Y, tile.X);
            if (bestKey is null || key.CompareTo(bestKey.Value) < 0)
            {
                bestKey = key;
                best = (tile.X, tile.Y);
            }
        }
        return best;
    }

    private static (int X, int Y)? BestCoverTile(TacticalEncounterState state, LoopCombatant combatant, JsonElement grid, TurnOrderCatalog catalog)
    {
        if (!combatant.Alive || combatant.Wounds <= 0) return null;
        var tiles = TacticalGrid.ReachableTiles(state.Board, combatant.Id, grid);
        var preferred = catalog.Rules.Ai.PreferCoverTerrain.ToHashSet(StringComparer.Ordinal);
        var unit = state.Board.GetUnit(combatant.Id);
        var candidates = new List<(int Y, int X, ReachableTile Tile)>();
        foreach (var tile in tiles)
        {
            var terrain = state.Board.Tiles[tile.Y][tile.X];
            if (preferred.Contains(terrain)) candidates.Add((tile.Y, tile.X, tile));
        }
        if (candidates.Count == 0) return null;
        candidates.Sort();
        var pick = candidates[0].Tile;
        if (pick.X == unit.X && pick.Y == unit.Y) return null;
        return (pick.X, pick.Y);
    }

    private static (int X, int Y)? AdjacentDestination(TacticalEncounterState state, LoopCombatant combatant, LoopCombatant enemy, JsonElement grid)
    {
        if (!combatant.Alive || combatant.Wounds <= 0) return null;
        var enemyUnit = state.Board.GetUnit(enemy.Id);
        var tiles = TacticalGrid.ReachableTiles(state.Board, combatant.Id, grid);
        var options = new List<(int Y, int X)>();
        foreach (var tile in tiles)
        {
            if (TacticalGrid.ChebyshevDistance(tile.X, tile.Y, enemyUnit.X, enemyUnit.Y) != 1) continue;
            var occupant = state.Board.UnitAt(tile.X, tile.Y);
            if (occupant is null || occupant.Id == combatant.Id)
                options.Add((tile.Y, tile.X));
        }
        if (options.Count == 0) return null;
        options.Sort();
        return (options[0].X, options[0].Y);
    }

    public static AiTurnResult RunAiTurn(TacticalEncounterState state, TurnOrderCatalog? catalog = null, JsonElement? gridCatalog = null, BestiaryCatalog? bestiary = null)
    {
        var data = Catalog(catalog);
        var grid = gridCatalog ?? BoundMaps();
        Require(state.Status == "active", "encounter_over", $"encounter status is {state.Status}");
        AdvanceIfCurrentDown(state, data, grid);
        if (state.Status != "active")
            return new AiTurnResult { Ok = true, Skipped = true, Status = state.Status };
        if (!state.TurnBegun)
        {
            var begun = BeginTurn(state, data, grid);
            if (begun.Begin?.Skipped is true || state.Status != "active")
                return new AiTurnResult { Ok = true, Skipped = true, Status = state.Status };
        }
        var combatant = CurrentCombatant(state);
        Require(combatant is not null, "no_actor", "no current combatant");
        if (!combatant!.Alive || combatant.Wounds <= 0)
        {
            AdvanceIfCurrentDown(state, data, grid);
            return new AiTurnResult { Ok = true, Skipped = true, Status = state.Status };
        }
        Require(!IsPlayerFaction(combatant.Faction, data), "not_ai", $"{combatant.Id} is player-controlled");
        var actions = new List<AiActionRecord>();
        var enemy = NearestEnemy(state, combatant);
        var intent = ChooseIntent(state, combatant, enemy, data, bestiary);
        var role = MapAiRole(combatant.AiRole, data);

        ActionResult? Act(string actionId, int? destX = null, int? destY = null, string? targetId = null)
        {
            if (state.Status != "active" || state.PendingReaction is not null) return null;
            var current = CurrentCombatant(state);
            if (current is null || current.Id != combatant.Id) return null;
            if (combatant.HalfActionsLeft <= 0 && actionId != "end_turn") return null;
            try
            {
                var outcome = ExecuteAction(state, actionId, data, grid, destX, destY, targetId);
                var detail = new Dictionary<string, object?>();
                if (outcome.Shot is not null)
                {
                    detail["hit"] = outcome.Shot.Hit;
                    detail["damage_dealt"] = outcome.Shot.DamageDealt;
                }
                else if (outcome.Hit is not null)
                {
                    detail["hit"] = outcome.Hit;
                    if (outcome.DamageDealt is not null) detail["damage_dealt"] = outcome.DamageDealt;
                }
                if (outcome.X is not null) detail["x"] = outcome.X;
                if (outcome.Y is not null) detail["y"] = outcome.Y;
                if (outcome.Moved is not null) detail["moved"] = outcome.Moved;
                if (outcome.AimBonus is not null) detail["aim_bonus"] = outcome.AimBonus;
                if (outcome.TargetId is not null) detail["target_id"] = outcome.TargetId;
                actions.Add(new AiActionRecord { ActionId = actionId, Ok = outcome.Ok, Detail = detail });
                return outcome;
            }
            catch (TacticalLoopException ex)
            {
                actions.Add(new AiActionRecord { ActionId = actionId, Ok = false, Reason = ex.Code });
                return null;
            }
        }

        if (intent == "fallback_and_regroup" && enemy is not null)
        {
            var cover = BestCoverTile(state, combatant, grid, data);
            if (cover is not null && CanMove(combatant, data))
            {
                state.Board.GetUnit(combatant.Id).MovementPoints = HalfMovePoints(combatant, data);
                Act("half_move", cover.Value.X, cover.Value.Y);
            }
            else if (CanMove(combatant, data))
            {
                var enemyUnit = state.Board.GetUnit(enemy.Id);
                var step = BestStepToward(state, combatant, enemyUnit.X, enemyUnit.Y, grid, maximize: true);
                if (step is not null) Act("half_move", step.Value.X, step.Value.Y);
            }
            if (combatant.HalfActionsLeft >= 2) Act("defensive_stance");
        }
        else if (intent == "channel_unlight" && enemy is not null)
        {
            Act("use_power", targetId: enemy.Id);
            if (combatant.HalfActionsLeft >= 1 && enemy.Alive) Act("use_power", targetId: enemy.Id);
        }
        else if (intent == "hold_and_suppress" && enemy is not null)
        {
            var cover = BestCoverTile(state, combatant, grid, data);
            var unit = state.Board.GetUnit(combatant.Id);
            var preferred = data.Rules.Ai.PreferCoverTerrain.ToHashSet(StringComparer.Ordinal);
            var onCover = preferred.Contains(state.Board.Tiles[unit.Y][unit.X]);
            if (cover is not null && !onCover && CanMove(combatant, data))
            {
                unit.MovementPoints = HalfMovePoints(combatant, data);
                Act("half_move", cover.Value.X, cover.Value.Y);
            }
            else if (combatant.HalfActionsLeft >= 1)
            {
                Act("aim_half");
            }
            if (enemy.Alive && combatant.HalfActionsLeft >= 1)
            {
                var distance = TacticalGrid.ChebyshevDistance(
                    state.Board.GetUnit(combatant.Id).X, state.Board.GetUnit(combatant.Id).Y,
                    state.Board.GetUnit(enemy.Id).X, state.Board.GetUnit(enemy.Id).Y);
                if (distance <= Math.Max(combatant.WeaponRange, 1))
                {
                    PrepareAiShot(combatant, Act);
                    if (combatant.HalfActionsLeft >= 1 && !ShotBlocked(combatant))
                        Act("standard_attack", targetId: enemy.Id);
                }
            }
        }
        else if (intent == "flank_or_skirmish" && enemy is not null)
        {
            var unit = state.Board.GetUnit(combatant.Id);
            var enemyUnit = state.Board.GetUnit(enemy.Id);
            var distance = TacticalGrid.ChebyshevDistance(unit.X, unit.Y, enemyUnit.X, enemyUnit.Y);
            if (distance > 1 && CanMove(combatant, data))
            {
                var dest = AdjacentDestination(state, combatant, enemy, grid)
                    ?? BestStepToward(state, combatant, enemyUnit.X, enemyUnit.Y, grid);
                if (dest is not null)
                {
                    unit.MovementPoints = HalfMovePoints(combatant, data);
                    Act("half_move", dest.Value.X, dest.Value.Y);
                }
            }
            if (enemy.Alive && combatant.HalfActionsLeft >= 1)
            {
                PrepareAiShot(combatant, Act);
                if (combatant.HalfActionsLeft >= 1 && !ShotBlocked(combatant))
                    Act("standard_attack", targetId: enemy.Id);
            }
        }
        else if (enemy is not null)
        {
            var unit = state.Board.GetUnit(combatant.Id);
            var enemyUnit = state.Board.GetUnit(enemy.Id);
            var distance = TacticalGrid.ChebyshevDistance(unit.X, unit.Y, enemyUnit.X, enemyUnit.Y);
            if (distance > 1 && CanMove(combatant, data))
            {
                var dest = AdjacentDestination(state, combatant, enemy, grid)
                    ?? BestStepToward(state, combatant, enemyUnit.X, enemyUnit.Y, grid);
                if (dest is not null)
                {
                    if (combatant.HalfActionsLeft >= 2 && role == "bruiser")
                    {
                        unit.MovementPoints = HalfMovePoints(combatant, data) * data.Rules.Movement.FullMoveMultiplier;
                        Act("full_move", dest.Value.X, dest.Value.Y);
                    }
                    else
                    {
                        unit.MovementPoints = HalfMovePoints(combatant, data);
                        Act("half_move", dest.Value.X, dest.Value.Y);
                    }
                }
            }
            if (enemy.Alive && combatant.HalfActionsLeft >= 1)
            {
                PrepareAiShot(combatant, Act);
                if (combatant.HalfActionsLeft >= 1 && !ShotBlocked(combatant))
                    Act("standard_attack", targetId: enemy.Id);
            }
        }

        if (state.PendingReaction is not null)
        {
            return new AiTurnResult
            {
                Ok = true,
                UnitId = combatant.Id,
                Intent = intent,
                Role = role,
                Actions = actions,
                Status = state.Status,
                PendingReaction = true,
            };
        }
        if (state.Status == "active" && CurrentCombatant(state) is { } still && still.Id == combatant.Id)
            Act("end_turn");
        return new AiTurnResult
        {
            Ok = true,
            UnitId = combatant.Id,
            Intent = intent,
            Role = role,
            Actions = actions,
            Status = state.Status,
        };
    }

    private static int? NextLivingIndex(TacticalEncounterState state, int start)
    {
        var count = state.InitiativeOrder.Count;
        if (count == 0) return null;
        for (var offset = 0; offset < count; offset++)
        {
            var index = (start + offset) % count;
            var combatant = state.Combatants[state.InitiativeOrder[index]];
            if (combatant.Alive && combatant.Wounds > 0) return index;
        }
        return null;
    }

    public static AdvanceTurnResult AdvanceTurn(
        TacticalEncounterState state, TurnOrderCatalog? catalog = null, JsonElement? gridCatalog = null, string? skippedFrom = null)
    {
        var data = Catalog(catalog);
        var grid = gridCatalog ?? BoundMaps();
        RefreshStatus(state, data);
        if (state.Status != "active")
        {
            state.TurnBegun = false;
            Log(state, new Dictionary<string, object?> { ["type"] = "encounter_end", ["status"] = state.Status });
            return new AdvanceTurnResult { Ok = true, Status = state.Status, RoundNumber = state.RoundNumber, TurnIndex = state.TurnIndex, EncounterEnded = true };
        }

        var current = CurrentCombatant(state);
        var wrapped = false;
        int nextIndex;
        if (current is not null && current.Delayed)
        {
            var unitId = current.Id;
            var wasLast = state.TurnIndex >= state.InitiativeOrder.Count - 1;
            state.InitiativeOrder = state.InitiativeOrder.Where(item => item != unitId).Append(unitId).ToList();
            current.Delayed = false;
            if (wasLast)
            {
                nextIndex = 0;
                wrapped = true;
                state.RoundNumber += 1;
            }
            else nextIndex = state.TurnIndex;
        }
        else
        {
            nextIndex = state.TurnIndex + 1;
            if (nextIndex >= state.InitiativeOrder.Count)
            {
                nextIndex = 0;
                wrapped = true;
                state.RoundNumber += 1;
                foreach (var combatant in state.Combatants.Values) combatant.Delayed = false;
            }
        }

        var livingIndex = NextLivingIndex(state, nextIndex);
        if (livingIndex is null)
        {
            RefreshStatus(state, data);
            state.TurnBegun = false;
            return new AdvanceTurnResult { Ok = true, Status = state.Status, RoundNumber = state.RoundNumber, TurnIndex = state.TurnIndex, EncounterEnded = true };
        }
        if (livingIndex < nextIndex)
        {
            state.RoundNumber += 1;
            wrapped = true;
        }
        state.TurnIndex = livingIndex.Value;
        state.TurnBegun = false;
        Log(state, new Dictionary<string, object?>
        {
            ["type"] = "advance_turn",
            ["turn_index"] = state.TurnIndex,
            ["round"] = state.RoundNumber,
            ["unit_id"] = state.InitiativeOrder[state.TurnIndex],
            ["skipped_from"] = skippedFrom,
            ["wrapped"] = wrapped,
        });
        var begun = BeginTurn(state, data, grid);
        return new AdvanceTurnResult
        {
            Ok = true,
            Status = state.Status,
            RoundNumber = state.RoundNumber,
            TurnIndex = state.TurnIndex,
            UnitId = state.InitiativeOrder.Count > 0 ? state.InitiativeOrder[state.TurnIndex] : null,
            Begin = begun,
            SkippedFrom = skippedFrom,
        };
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

using System.Text.Json;
using System.Text.RegularExpressions;

namespace VesperInquest.Core;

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

    public int D10() => Die(10);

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
    public int Melee { get; set; }
    public int Marksmanship { get; set; }
    public int Tgh { get; set; }
    public int Wounds { get; set; }
    public int WoundsMax { get; set; }
    public int Armour { get; set; }
    public int WeaponDamageCount { get; set; } = 1;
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
    public bool OpeningTurnDone { get; set; }
    public List<string> CarriedDamageConditions { get; set; } = [];
    public bool MovedThisRound { get; set; }
    public bool ExtraDodgeUsed { get; set; }
    public bool WarrantRefused { get; set; }
    public int SustainedDefenceBonus { get; set; }
    public int InitiativeReroll { get; set; }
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
        ["mel"] = Melee,
        ["mrk"] = Marksmanship,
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
        ["opening_turn_done"] = OpeningTurnDone,
        ["carried_damage_conditions"] = CarriedDamageConditions.ToList(),
        ["moved_this_round"] = MovedThisRound,
        ["extra_dodge_used"] = ExtraDodgeUsed,
        ["warrant_refused"] = WarrantRefused,
        ["sustained_defence_bonus"] = SustainedDefenceBonus,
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
        if (WeaponDamageCount > 1)
            payload["weapon_damage_count"] = WeaponDamageCount;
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
            Melee = TacticalLoop.AsIntLegacy(payload, "mel", "ws", "invalid_combatant", "mel must be an integer"),
            Marksmanship = TacticalLoop.AsIntLegacy(payload, "mrk", "bs", "invalid_combatant", "mrk must be an integer"),
            Tgh = TacticalLoop.AsInt(payload, "tgh", "invalid_combatant", "tgh must be an integer"),
            Wounds = wounds,
            WoundsMax = TacticalLoop.AsInt(payload, "wounds_max", "invalid_combatant", "wounds_max must be an integer"),
            Armour = TacticalLoop.AsInt(payload, "armour", "invalid_combatant", "armour must be an integer"),
            WeaponDamageCount = Math.Max(1, TacticalLoop.AsIntOr(payload, "weapon_damage_count", 1)),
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
        combatant.OpeningTurnDone = TacticalLoop.AsBoolOr(payload, "opening_turn_done", false);
        if (payload.TryGetProperty("carried_damage_conditions", out var carried) && carried.ValueKind == JsonValueKind.Array)
            combatant.CarriedDamageConditions = carried.EnumerateArray().Select(v => v.GetString() ?? "").Where(v => v.Length > 0).ToList();
        combatant.MovedThisRound = TacticalLoop.AsBoolOr(payload, "moved_this_round", false);
        combatant.ExtraDodgeUsed = TacticalLoop.AsBoolOr(payload, "extra_dodge_used", false);
        combatant.WarrantRefused = TacticalLoop.AsBoolOr(payload, "warrant_refused", false);
        combatant.SustainedDefenceBonus = TacticalLoop.AsIntOr(payload, "sustained_defence_bonus", 0);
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
                // Migrate legacy crit-table entries (severity only, no band or
                // rider) onto the Wound Severity track by re-deriving the band,
                // label, and rider from the current data. Entries that already
                // carry band fields are kept as-is.
                if (!injury.ContainsKey("band") || !injury.ContainsKey("band_label") || !injury.ContainsKey("rider"))
                {
                    try
                    {
                        var severity = injury.TryGetValue("severity", out var sevVal) && sevVal is int sev ? sev : 0;
                        var location = injury.TryGetValue("location", out var locVal) ? Convert.ToString(locVal) ?? "" : "";
                        var damageType = injury.TryGetValue("damage_type", out var dtVal) ? Convert.ToString(dtVal) ?? "" : "";
                        if (severity > 0 && TacticalLoop.LookupCriticalInjury(damageType, location, severity) is { } migrated)
                        {
                            injury["band"] = migrated.Band;
                            injury["band_label"] = migrated.BandLabel;
                            injury["rider"] = migrated.Rider;
                        }
                    }
                    catch (IOException) { }
                }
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
            if (board.Units.TryGetValue(combatant.Id, out var unit))
                unit.Fighting = combatant.Alive && combatant.Wounds > 0 && !combatant.Dead;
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

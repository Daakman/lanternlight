using System.Text.Json;

namespace VesperInquest.Core;

public sealed record PathPoint(int X, int Y)
{
    public Dictionary<string, object?> ToDictionary() => new()
    {
        ["x"] = X,
        ["y"] = Y,
    };
}

public sealed class CriticalInjuryEffects
{
    public IReadOnlyDictionary<string, object?> Values { get; }

    public CriticalInjuryEffects(IReadOnlyDictionary<string, object?> values) =>
        Values = values;

    public int StunnedRounds => Convert.ToInt32(Get("stunned_rounds") ?? 0);
    public bool Bleeding => Get("bleeding") is true;
    public int Fatigue => Convert.ToInt32(Get("fatigue") ?? 0);
    public bool LimbDisabled => Get("limb_disabled") is true;
    public bool Prone => Get("prone") is true;

    public object? Get(string key) => Values.TryGetValue(key, out var value) ? value : null;

    public Dictionary<string, object?> ToDictionary() =>
        Values.ToDictionary(kv => kv.Key, kv => kv.Value, StringComparer.Ordinal);

    public static CriticalInjuryEffects FromDictionary(IReadOnlyDictionary<string, object?>? values) =>
        new(values is null
            ? new Dictionary<string, object?>(StringComparer.Ordinal)
            : new Dictionary<string, object?>(values, StringComparer.Ordinal));

    public static CriticalInjuryEffects FromObject(object? value)
    {
        if (value is CriticalInjuryEffects typed) return typed;
        if (value is Dictionary<string, object?> dict) return FromDictionary(dict);
        if (value is JsonElement el && el.ValueKind == JsonValueKind.Object)
        {
            var parsed = new Dictionary<string, object?>(StringComparer.Ordinal);
            foreach (var prop in el.EnumerateObject())
            {
                parsed[prop.Name] = prop.Value.ValueKind switch
                {
                    JsonValueKind.True => true,
                    JsonValueKind.False => false,
                    JsonValueKind.Number => prop.Value.GetInt32(),
                    JsonValueKind.String => prop.Value.GetString() ?? "",
                    _ => prop.Value.GetRawText(),
                };
            }
            return FromDictionary(parsed);
        }
        return FromDictionary(null);
    }
}

public sealed class CriticalInjuryResult
{
    public int Severity { get; init; }
    public string Band { get; init; } = "";
    public string BandLabel { get; init; } = "";
    public string Location { get; init; } = "";
    public string DamageType { get; init; } = "";
    public string? Rider { get; init; }
    public string Description { get; init; } = "";
    public CriticalInjuryEffects Effects { get; init; } = CriticalInjuryEffects.FromDictionary(null);
    public bool InstantDeath { get; init; }
    public bool Fatal { get; init; }

    public Dictionary<string, object?> ToDictionary() => new()
    {
        ["severity"] = Severity,
        ["band"] = Band,
        ["band_label"] = BandLabel,
        ["location"] = Location,
        ["damage_type"] = DamageType,
        ["rider"] = Rider,
        ["description"] = Description,
        ["effects"] = Effects.ToDictionary(),
        ["instant_death"] = InstantDeath,
        ["fatal"] = Fatal,
    };

    public CriticalInjuryResult Clone() => new()
    {
        Severity = Severity,
        Band = Band,
        BandLabel = BandLabel,
        Location = Location,
        DamageType = DamageType,
        Rider = Rider,
        Description = Description,
        Effects = CriticalInjuryEffects.FromDictionary(Effects.ToDictionary()),
        InstantDeath = InstantDeath,
        Fatal = Fatal,
    };

    public static CriticalInjuryResult? FromDictionary(Dictionary<string, object?>? payload)
    {
        if (payload is null) return null;
        return new CriticalInjuryResult
        {
            Severity = LoopResultConvert.Int(payload, "severity"),
            Band = LoopResultConvert.String(payload, "band"),
            BandLabel = LoopResultConvert.String(payload, "band_label"),
            Location = LoopResultConvert.String(payload, "location"),
            DamageType = LoopResultConvert.String(payload, "damage_type"),
            Rider = LoopResultConvert.StringOrNull(payload, "rider"),
            Description = LoopResultConvert.String(payload, "description"),
            Effects = CriticalInjuryEffects.FromObject(payload.GetValueOrDefault("effects")),
            InstantDeath = LoopResultConvert.Bool(payload, "instant_death"),
            Fatal = LoopResultConvert.Bool(payload, "fatal"),
        };
    }
}

public sealed class ReactionResult
{
    public string Reaction { get; init; } = "";
    public string UnitId { get; init; } = "";
    public int Roll { get; init; }
    public int Target { get; init; }
    public bool Success { get; init; }

    public Dictionary<string, object?> ToDictionary() => new()
    {
        ["reaction"] = Reaction,
        ["unit_id"] = UnitId,
        ["roll"] = Roll,
        ["target"] = Target,
        ["success"] = Success,
    };
}

public sealed class HitDetail
{
    public string TargetId { get; init; } = "";
    public string Location { get; init; } = "";
    public int LocationAp { get; init; }
    public int DamageRoll { get; init; }
    public int Soak { get; init; }
    public int DamageDealt { get; init; }
    public int CriticalGained { get; init; }
    public int CriticalDamage { get; init; }
    public CriticalInjuryResult? CriticalInjury { get; init; }

    public Dictionary<string, object?> ToDictionary() => new()
    {
        ["target_id"] = TargetId,
        ["location"] = Location,
        ["location_ap"] = LocationAp,
        ["damage_roll"] = DamageRoll,
        ["soak"] = Soak,
        ["damage_dealt"] = DamageDealt,
        ["critical_gained"] = CriticalGained,
        ["critical_damage"] = CriticalDamage,
        ["critical_injury"] = CriticalInjury?.ToDictionary(),
    };
}

public sealed class PendingReactionState
{
    public string AttackerId { get; init; } = "";
    public string DefenderId { get; init; } = "";
    public string Kind { get; init; } = "melee";
    public bool Melee { get; init; }
    public int MeleeBonus { get; init; }
    public bool Opportunity { get; init; }
    public int Roll { get; init; }
    public int Target { get; init; }
    public int CoverAp { get; init; }
    public string? RangeBand { get; init; }
    public int TotalMarksmanshipModifier { get; init; }
    public int GangBonus { get; init; }
    public int Distance { get; init; }
    public string FireMode { get; init; } = "single";
    public int Hits { get; init; }
    public int AmmoSpent { get; init; }
    public int DegreesOfSuccess { get; init; }
    public int AimBonus { get; init; }
    public string? AimedLocation { get; init; }

    public Dictionary<string, object?> ToDictionary()
    {
        var payload = new Dictionary<string, object?>
        {
            ["attacker_id"] = AttackerId,
            ["defender_id"] = DefenderId,
            ["kind"] = Kind,
            ["melee"] = Melee,
            ["mel_bonus"] = MeleeBonus,
            ["opportunity"] = Opportunity,
            ["roll"] = Roll,
            ["target"] = Target,
            ["cover_ap"] = CoverAp,
            ["range_band"] = RangeBand,
            ["total_mrk_modifier"] = TotalMarksmanshipModifier,
            ["gang_bonus"] = GangBonus,
            ["distance"] = Distance,
            ["fire_mode"] = FireMode,
            ["hits"] = Hits,
            ["ammo_spent"] = AmmoSpent,
            ["degrees_of_success"] = DegreesOfSuccess,
            ["aim_bonus"] = AimBonus,
        };
        if (AimedLocation is not null) payload["aimed_location"] = AimedLocation;
        return payload;
    }

    public static PendingReactionState FromJson(JsonElement payload) => new()
    {
        AttackerId = payload.TryGetProperty("attacker_id", out var attacker) ? attacker.GetString() ?? "" : "",
        DefenderId = payload.TryGetProperty("defender_id", out var defender) ? defender.GetString() ?? "" : "",
        Kind = payload.TryGetProperty("kind", out var kind) ? kind.GetString() ?? "melee" : "melee",
        Melee = payload.TryGetProperty("melee", out var melee) && melee.ValueKind == JsonValueKind.True,
        MeleeBonus = (payload.TryGetProperty("mel_bonus", out var mel) || payload.TryGetProperty("ws_bonus", out mel)) && mel.ValueKind == JsonValueKind.Number ? mel.GetInt32() : 0,
        Opportunity = payload.TryGetProperty("opportunity", out var opportunity) && opportunity.ValueKind == JsonValueKind.True,
        Roll = payload.TryGetProperty("roll", out var roll) && roll.ValueKind == JsonValueKind.Number ? roll.GetInt32() : 0,
        Target = payload.TryGetProperty("target", out var target) && target.ValueKind == JsonValueKind.Number ? target.GetInt32() : 0,
        CoverAp = payload.TryGetProperty("cover_ap", out var cover) && cover.ValueKind == JsonValueKind.Number ? cover.GetInt32() : 0,
        RangeBand = payload.TryGetProperty("range_band", out var band) && band.ValueKind == JsonValueKind.String ? band.GetString() : null,
        TotalMarksmanshipModifier = (payload.TryGetProperty("total_mrk_modifier", out var mrk) || payload.TryGetProperty("total_bs_modifier", out mrk)) && mrk.ValueKind == JsonValueKind.Number ? mrk.GetInt32() : 0,
        GangBonus = payload.TryGetProperty("gang_bonus", out var gang) && gang.ValueKind == JsonValueKind.Number ? gang.GetInt32() : 0,
        Distance = payload.TryGetProperty("distance", out var distance) && distance.ValueKind == JsonValueKind.Number ? distance.GetInt32() : 0,
        FireMode = payload.TryGetProperty("fire_mode", out var mode) && mode.ValueKind == JsonValueKind.String ? mode.GetString() ?? "single" : "single",
        Hits = payload.TryGetProperty("hits", out var hits) && hits.ValueKind == JsonValueKind.Number ? hits.GetInt32() : 0,
        AmmoSpent = payload.TryGetProperty("ammo_spent", out var ammo) && ammo.ValueKind == JsonValueKind.Number ? ammo.GetInt32() : 0,
        DegreesOfSuccess = payload.TryGetProperty("degrees_of_success", out var dos) && dos.ValueKind == JsonValueKind.Number ? dos.GetInt32() : 0,
        AimBonus = payload.TryGetProperty("aim_bonus", out var aim) && aim.ValueKind == JsonValueKind.Number ? aim.GetInt32() : 0,
        AimedLocation = payload.TryGetProperty("aimed_location", out var aimed) && aimed.ValueKind == JsonValueKind.String ? aimed.GetString() : null,
    };

    public static PendingReactionState FromDictionary(Dictionary<string, object?> payload) => new()
    {
        AttackerId = LoopResultConvert.String(payload, "attacker_id"),
        DefenderId = LoopResultConvert.String(payload, "defender_id"),
        Kind = LoopResultConvert.String(payload, "kind", "melee"),
        Melee = LoopResultConvert.Bool(payload, "melee"),
        MeleeBonus = LoopResultConvert.IntLegacy(payload, "mel_bonus", "ws_bonus"),
        Opportunity = LoopResultConvert.Bool(payload, "opportunity"),
        Roll = LoopResultConvert.Int(payload, "roll"),
        Target = LoopResultConvert.Int(payload, "target"),
        CoverAp = LoopResultConvert.Int(payload, "cover_ap"),
        RangeBand = LoopResultConvert.StringOrNull(payload, "range_band"),
        TotalMarksmanshipModifier = LoopResultConvert.IntLegacy(payload, "total_mrk_modifier", "total_bs_modifier"),
        GangBonus = LoopResultConvert.Int(payload, "gang_bonus"),
        Distance = LoopResultConvert.Int(payload, "distance"),
        FireMode = LoopResultConvert.String(payload, "fire_mode", "single"),
        Hits = LoopResultConvert.Int(payload, "hits"),
        AmmoSpent = LoopResultConvert.Int(payload, "ammo_spent"),
        DegreesOfSuccess = LoopResultConvert.Int(payload, "degrees_of_success"),
        AimBonus = LoopResultConvert.Int(payload, "aim_bonus"),
        AimedLocation = LoopResultConvert.StringOrNull(payload, "aimed_location"),
    };
}

public sealed class AttackResult
{
    public bool Ok { get; init; } = true;
    public bool PendingReaction { get; init; }
    public string AttackerId { get; init; } = "";
    public string DefenderId { get; init; } = "";
    public string Kind { get; init; } = "";
    public bool Opportunity { get; init; }
    public bool Hit { get; init; }
    public int Roll { get; init; }
    public int Target { get; init; }
    public int DamageRoll { get; init; }
    public int DamageDealt { get; init; }
    public int DefenderWounds { get; init; }
    public bool DefenderAlive { get; init; }
    public bool DefenderDead { get; init; }
    public int DefenderCriticalDamage { get; init; }
    public int CriticalGained { get; init; }
    public int CriticalDamage { get; init; }
    public List<CriticalInjuryResult> CriticalInjuries { get; init; } = [];
    public int CoverAp { get; init; }
    public int Soak { get; init; }
    public int Armour { get; init; }
    public string HitLocation { get; init; } = "";
    public int LocationAp { get; init; }
    public int ToughnessBonus { get; init; }
    public string? RangeBand { get; init; }
    public int TotalMarksmanshipModifier { get; init; }
    public int GangBonus { get; init; }
    public ReactionResult? Reaction { get; init; }
    public int Distance { get; init; }
    public string FireMode { get; init; } = "single";
    public int Hits { get; init; }
    public List<string> HitLocations { get; init; } = [];
    public List<string> HitTargetIds { get; init; } = [];
    public List<HitDetail> HitDetails { get; init; } = [];
    public int AmmoSpent { get; init; }
    public bool Jammed { get; init; }
    public int DegreesOfSuccess { get; init; }
    public int Margin { get; init; }
    public int Ammo { get; init; }
    public int WeaponClip { get; init; }
    public string? Choice { get; set; }
    public AdvanceTurnResult? Advance { get; set; }

    public Dictionary<string, object?> ToDictionary()
    {
        if (PendingReaction)
        {
            return new Dictionary<string, object?>
            {
                ["ok"] = Ok,
                ["pending_reaction"] = true,
                ["attacker_id"] = AttackerId,
                ["defender_id"] = DefenderId,
                ["kind"] = Kind,
                ["opportunity"] = Opportunity,
                ["hit"] = Hit,
                ["roll"] = Roll,
                ["target"] = Target,
                ["damage_roll"] = DamageRoll,
                ["damage_dealt"] = DamageDealt,
                ["defender_wounds"] = DefenderWounds,
                ["defender_alive"] = DefenderAlive,
                ["cover_ap"] = CoverAp,
                ["range_band"] = RangeBand,
                ["total_mrk_modifier"] = TotalMarksmanshipModifier,
                ["gang_bonus"] = GangBonus,
                ["reaction"] = null,
                ["distance"] = Distance,
                ["fire_mode"] = FireMode,
                ["hits"] = Hits,
                ["ammo_spent"] = AmmoSpent,
                ["jammed"] = Jammed,
            };
        }

        var payload = new Dictionary<string, object?>
        {
            ["ok"] = Ok,
            ["attacker_id"] = AttackerId,
            ["defender_id"] = DefenderId,
            ["kind"] = Kind,
            ["opportunity"] = Opportunity,
            ["hit"] = Hit,
            ["roll"] = Roll,
            ["target"] = Target,
            ["damage_roll"] = DamageRoll,
            ["damage_dealt"] = DamageDealt,
            ["defender_wounds"] = DefenderWounds,
            ["defender_alive"] = DefenderAlive,
            ["defender_dead"] = DefenderDead,
            ["defender_critical_damage"] = DefenderCriticalDamage,
            ["critical_gained"] = CriticalGained,
            ["critical_damage"] = CriticalDamage,
            ["critical_injuries"] = CriticalInjuries.Select(item => item.ToDictionary()).ToList(),
            ["cover_ap"] = CoverAp,
            ["soak"] = Soak,
            ["armour"] = Armour,
            ["hit_location"] = HitLocation,
            ["location_ap"] = LocationAp,
            ["toughness_bonus"] = ToughnessBonus,
            ["range_band"] = RangeBand,
            ["total_mrk_modifier"] = TotalMarksmanshipModifier,
            ["gang_bonus"] = GangBonus,
            ["reaction"] = Reaction?.ToDictionary(),
            ["distance"] = Distance,
            ["fire_mode"] = FireMode,
            ["hits"] = Hits,
            ["hit_locations"] = HitLocations.ToList(),
            ["hit_target_ids"] = HitTargetIds.ToList(),
            ["hit_details"] = HitDetails.Select(item => item.ToDictionary()).ToList(),
            ["ammo_spent"] = AmmoSpent,
            ["jammed"] = Jammed,
            ["degrees_of_success"] = DegreesOfSuccess,
            ["margin"] = Margin,
            ["ammo"] = Ammo,
            ["weapon_clip"] = WeaponClip,
        };
        if (Choice is not null) payload["choice"] = Choice;
        if (Advance is not null) payload["advance"] = Advance.ToDictionary();
        return payload;
    }
}

public sealed class MoveActionResult
{
    public bool Ok { get; init; }
    public string? Reason { get; init; }
    public bool Moved { get; init; }
    public List<PathPoint> Path { get; init; } = [];
    public int Cost { get; init; }
    public int X { get; init; }
    public int Y { get; init; }
    public List<HazardTick> Hazards { get; init; } = [];
    public List<AttackResult> OpportunityAttacks { get; init; } = [];

    public Dictionary<string, object?> ToDictionary()
    {
        if (!Ok)
        {
            return new Dictionary<string, object?>
            {
                ["ok"] = false,
                ["reason"] = Reason,
                ["opportunity_attacks"] = OpportunityAttacks.Select(item => item.ToDictionary()).ToList(),
                ["moved"] = false,
            };
        }
        return new Dictionary<string, object?>
        {
            ["ok"] = true,
            ["moved"] = true,
            ["path"] = Path.Select(p => p.ToDictionary()).ToList(),
            ["cost"] = Cost,
            ["x"] = X,
            ["y"] = Y,
            ["hazards"] = Hazards.ToList(),
            ["opportunity_attacks"] = OpportunityAttacks.Select(item => item.ToDictionary()).ToList(),
        };
    }
}

public sealed class BeginTurnResult
{
    public bool Ok { get; init; } = true;
    public string UnitId { get; init; } = "";
    public bool Skipped { get; init; }
    public bool AlreadyBegun { get; init; }

    public Dictionary<string, object?> ToDictionary() => new()
    {
        ["ok"] = Ok,
        ["unit_id"] = UnitId,
        ["skipped"] = Skipped,
        ["already_begun"] = AlreadyBegun,
    };
}

public sealed class BeginTurnOutcome
{
    public BeginTurnResult? Begin { get; init; }
    public AdvanceTurnResult? Advance { get; init; }
    public bool Skipped => Advance is not null;

    public Dictionary<string, object?> ToDictionary() =>
        Advance is not null ? Advance.ToDictionary() : Begin!.ToDictionary();
}

public sealed class AdvanceTurnResult
{
    public bool Ok { get; init; } = true;
    public string Status { get; init; } = "";
    public int RoundNumber { get; init; }
    public int TurnIndex { get; init; }
    public string? UnitId { get; init; }
    public BeginTurnOutcome? Begin { get; init; }
    public string? SkippedFrom { get; init; }
    public bool EncounterEnded { get; init; }

    public Dictionary<string, object?> ToDictionary()
    {
        if (EncounterEnded || Begin is null)
        {
            return new Dictionary<string, object?>
            {
                ["ok"] = Ok,
                ["status"] = Status,
                ["round_number"] = RoundNumber,
                ["turn_index"] = TurnIndex,
            };
        }
        return new Dictionary<string, object?>
        {
            ["ok"] = Ok,
            ["status"] = Status,
            ["round_number"] = RoundNumber,
            ["turn_index"] = TurnIndex,
            ["unit_id"] = UnitId,
            ["begin"] = Begin.ToDictionary(),
            ["skipped_from"] = SkippedFrom,
        };
    }
}

public sealed class ActionResult
{
    public bool Ok { get; set; } = true;
    public string? Reason { get; set; }
    public string? ActionId { get; set; }
    public string? UnitId { get; set; }
    public bool? Moved { get; set; }
    public List<PathPoint>? Path { get; set; }
    public int? Cost { get; set; }
    public int? X { get; set; }
    public int? Y { get; set; }
    public List<HazardTick>? Hazards { get; set; }
    public List<AttackResult>? OpportunityAttacks { get; set; }
    public int? AimBonus { get; set; }
    public AttackResult? Shot { get; set; }
    public AttackResult? Attack { get; set; }
    public bool? DefensiveStance { get; set; }
    public bool? WeaponSpent { get; set; }
    public int? Ammo { get; set; }
    public int? WeaponClip { get; set; }
    public bool? Jammed { get; set; }
    public bool? Hit { get; set; }
    public int? Roll { get; set; }
    public int? Target { get; set; }
    public int? DamageDealt { get; set; }
    public int? DefenderWounds { get; set; }
    public string? TargetId { get; set; }
    public bool? Delayed { get; set; }
    public AdvanceTurnResult? Advance { get; set; }
    public int? HalfActionsLeft { get; set; }
    public string? Status { get; set; }
    public string? Kind => Shot?.Kind;
    public string? RangeBand => Shot?.RangeBand;
    public int? CoverAp => Shot?.CoverAp;
    public int? Distance => Shot?.Distance;
    public bool? DefenderAlive => Shot?.DefenderAlive;
    public int? TotalMarksmanshipModifier => Shot?.TotalMarksmanshipModifier;
    public bool EncounterStopped { get; set; }

    public Dictionary<string, object?> ToDictionary()
    {
        if (EncounterStopped)
            return new Dictionary<string, object?> { ["ok"] = false, ["reason"] = Reason };

        var payload = new Dictionary<string, object?>
        {
            ["ok"] = Ok,
            ["action_id"] = ActionId,
            ["unit_id"] = UnitId,
        };
        if (Moved is not null) payload["moved"] = Moved;
        if (Path is not null) payload["path"] = Path.Select(p => p.ToDictionary()).ToList();
        if (Cost is not null) payload["cost"] = Cost;
        if (X is not null) payload["x"] = X;
        if (Y is not null) payload["y"] = Y;
        if (Hazards is not null) payload["hazards"] = Hazards.ToList();
        if (OpportunityAttacks is not null)
            payload["opportunity_attacks"] = OpportunityAttacks.Select(item => item.ToDictionary()).ToList();
        if (Reason is not null && Ok is false) payload["reason"] = Reason;
        if (AimBonus is not null) payload["aim_bonus"] = AimBonus;
        if (Shot is not null)
        {
            foreach (var kv in Shot.ToDictionary())
                payload[kv.Key] = kv.Value;
        }
        if (Attack is not null) payload["attack"] = Attack.ToDictionary();
        if (DefensiveStance is not null) payload["defensive_stance"] = DefensiveStance;
        if (WeaponSpent is not null) payload["weapon_spent"] = WeaponSpent;
        if (Ammo is not null && Shot is null) payload["ammo"] = Ammo;
        if (WeaponClip is not null && Shot is null) payload["weapon_clip"] = WeaponClip;
        if (Jammed is not null && Shot is null) payload["jammed"] = Jammed;
        if (Hit is not null && Shot is null) payload["hit"] = Hit;
        if (Roll is not null && Shot is null) payload["roll"] = Roll;
        if (Target is not null && Shot is null) payload["target"] = Target;
        if (DamageDealt is not null && Shot is null) payload["damage_dealt"] = DamageDealt;
        if (DefenderWounds is not null && Shot is null) payload["defender_wounds"] = DefenderWounds;
        if (TargetId is not null) payload["target_id"] = TargetId;
        if (Delayed is not null) payload["delayed"] = Delayed;
        if (Advance is not null && Delayed is true) payload["advance"] = Advance.ToDictionary();
        if (HalfActionsLeft is not null) payload["half_actions_left"] = HalfActionsLeft;
        if (Status is not null) payload["status"] = Status;
        if (Advance is not null && Delayed is not true) payload["advance"] = Advance.ToDictionary();
        return payload;
    }
}

public sealed class AiActionRecord
{
    public string ActionId { get; init; } = "";
    public bool Ok { get; init; }
    public string? Reason { get; init; }
    public Dictionary<string, object?>? Detail { get; init; }

    public Dictionary<string, object?> ToDictionary()
    {
        if (!Ok && Reason is not null)
            return new Dictionary<string, object?> { ["action_id"] = ActionId, ["ok"] = false, ["reason"] = Reason };
        return new Dictionary<string, object?>
        {
            ["action_id"] = ActionId,
            ["ok"] = Ok,
            ["detail"] = Detail ?? new Dictionary<string, object?>(),
        };
    }
}

public sealed class AiTurnResult
{
    public bool Ok { get; init; } = true;
    public bool Skipped { get; init; }
    public string? UnitId { get; init; }
    public string? Intent { get; init; }
    public string? Role { get; init; }
    public List<AiActionRecord> Actions { get; init; } = [];
    public string Status { get; init; } = "";
    public bool PendingReaction { get; init; }

    public Dictionary<string, object?> ToDictionary()
    {
        if (Skipped)
        {
            return new Dictionary<string, object?>
            {
                ["ok"] = true,
                ["skipped"] = true,
                ["status"] = Status,
                ["actions"] = new List<Dictionary<string, object?>>(),
            };
        }
        var payload = new Dictionary<string, object?>
        {
            ["ok"] = Ok,
            ["unit_id"] = UnitId,
            ["intent"] = Intent,
            ["role"] = Role,
            ["actions"] = Actions.Select(item => item.ToDictionary()).ToList(),
            ["status"] = Status,
        };
        if (PendingReaction) payload["pending_reaction"] = true;
        return payload;
    }
}

public sealed class RetreatResult
{
    public bool Ok { get; init; } = true;
    public string Status { get; init; } = "retreated";

    public Dictionary<string, object?> ToDictionary() => new()
    {
        ["ok"] = Ok,
        ["status"] = Status,
    };
}

static class LoopResultConvert
{
    public static string String(Dictionary<string, object?> payload, string key, string fallback = "")
    {
        if (!payload.TryGetValue(key, out var value) || value is null) return fallback;
        if (value is JsonElement el) return el.ValueKind == JsonValueKind.String ? el.GetString() ?? fallback : fallback;
        return Convert.ToString(value) ?? fallback;
    }

    public static string? StringOrNull(Dictionary<string, object?> payload, string key)
    {
        if (!payload.TryGetValue(key, out var value) || value is null) return null;
        if (value is JsonElement el) return el.ValueKind == JsonValueKind.String ? el.GetString() : null;
        return Convert.ToString(value);
    }

    public static int Int(Dictionary<string, object?> payload, string key)
    {
        if (!payload.TryGetValue(key, out var value) || value is null) return 0;
        if (value is JsonElement el) return el.ValueKind == JsonValueKind.Number ? el.GetInt32() : 0;
        return Convert.ToInt32(value);
    }

    /// <summary>Reads an integer under its current key, falling back to a
    /// pre-rename key (e.g. `ws_bonus` for `mel_bonus`).</summary>
    public static int IntLegacy(Dictionary<string, object?> payload, string current, string legacy) =>
        payload.ContainsKey(current) ? Int(payload, current) : Int(payload, legacy);

    public static bool Bool(Dictionary<string, object?> payload, string key)
    {
        if (!payload.TryGetValue(key, out var value) || value is null) return false;
        if (value is JsonElement el) return el.ValueKind == JsonValueKind.True;
        return value is true;
    }
}

using System.Text.Json;
using System.Text.RegularExpressions;

namespace Lanternfall.Core;

/// <summary>Per-combatant tactical state: aim, defensive flags, pinning, and
/// per-weapon ammo/jam tracking. A fresh state has full clips and no flags;
/// <see cref="AmmoInClip"/> reports capacity until a weapon is first fired
/// or reloaded. Mirrors prototype/combat.py CombatState.</summary>
public sealed class CombatState
{
    public int AimBonus { get; set; }
    public int AllOutBonus { get; set; }
    public bool CannotDefend { get; set; }
    public bool DefensiveStance { get; set; }
    public bool Pinned { get; set; }
    public Dictionary<string, int> AmmoByWeapon { get; } = new();
    public HashSet<string> JammedWeapons { get; } = new();

    public int AmmoInClip(string weaponId, int clipCapacity = 0)
        => AmmoByWeapon.TryGetValue(weaponId, out var ammo) ? ammo : clipCapacity;

    public bool IsJammed(string weaponId) => JammedWeapons.Contains(weaponId);

    /// <summary>Clears 'until next turn' flags at the start of a combatant's
    /// turn. Pinned and jammed state persist until rally / ClearJam.</summary>
    public void StartTurn()
    {
        CannotDefend = false;
        DefensiveStance = false;
        AllOutBonus = 0;
    }

    public void ClearTurnFlags() => StartTurn();
}

/// <summary>Turn-based tactical combat resolution (Phase 1: single-target,
/// no grid yet). Flow: initiative -&gt; hit test (WS/BS) -&gt; optional dodge
/// (Agility, Hard) -&gt; damage roll -&gt; Toughness bonus -&gt; armour vs
/// penetration -&gt; wounds. Grid, movement, range bands and cover become
/// modifiers passed in as <c>modifiers</c>; the resolution does not change.
///
/// Weapon/tactical upgrade: <see cref="Attack"/> stays the single-shot,
/// no-ammo path for existing callers and now also applies Lantern's Wrath
/// on maximum damage dice and honours optional combat-state flags.
/// <see cref="RangedAttack"/> handles firing modes, ammo and jams.
/// Burst hits: dodge is attempted once, against the whole burst; if it
/// succeeds no hit lands, otherwise every hit lands (extra hits are not
/// individually dodged). Ported from prototype/combat.py.</summary>
public static partial class Combat
{
    private static readonly Regex DamagePattern = new("^(\\d+)d(\\d+)([+-]\\d+)?$", RegexOptions.Compiled);

    private static readonly Dictionary<string, Dictionary<string, int>> DefaultFiringModes = new()
    {
        ["single"] = new() { ["modifier"] = 0, ["dos_per_extra_hit"] = 0, ["jam_threshold"] = 96 },
        ["semi"] = new() { ["modifier"] = 10, ["dos_per_extra_hit"] = 2, ["jam_threshold"] = 94 },
        ["full"] = new() { ["modifier"] = 20, ["dos_per_extra_hit"] = 1, ["jam_threshold"] = 94 },
    };

    private static readonly Dictionary<string, Dictionary<string, int>> DefaultTactical = new()
    {
        ["half_aim"] = new() { ["bonus"] = 10 },
        ["full_aim"] = new() { ["bonus"] = 20 },
        ["all_out_attack"] = new() { ["bonus"] = 20 },
        ["defensive_stance"] = new() { ["modifier"] = -20 },
        ["suppressive_fire"] = new() { ["bs_modifier"] = -20, ["wp_modifier"] = -20 },
        ["rally"] = new() { ["modifier"] = 0 },
    };

    // Hit-location bands over the reversed d100 roll, and burst progression
    // tokens ("arm"/"leg" resolve to the starting side, else the right side).
    // Mirrors data/combat.json; used only when that data is missing.
    private static readonly (int Min, int Max, string Location)[] DefaultHitLocations =
    [
        (1, 6, "head"), (7, 18, "right_arm"), (19, 30, "left_arm"),
        (31, 64, "body"), (65, 82, "right_leg"), (83, 100, "left_leg"),
    ];

    private static readonly Dictionary<string, string[]> DefaultBurstProgression = new()
    {
        ["head"] = ["head", "body", "arm", "body", "leg", "body"],
        ["right_arm"] = ["arm", "body", "head", "body", "arm", "leg"],
        ["left_arm"] = ["arm", "body", "head", "body", "arm", "leg"],
        ["body"] = ["body", "arm", "body", "leg", "head", "body"],
        ["right_leg"] = ["leg", "body", "arm", "body", "head", "leg"],
        ["left_leg"] = ["leg", "body", "arm", "body", "head", "leg"],
    };

    public static int RollDamage(IRng rng, string expression)
    {
        var m = DamagePattern.Match(expression.Trim());
        if (!m.Success)
            throw new FormatException($"bad damage expression: '{expression}'");
        var count = int.Parse(m.Groups[1].Value);
        var sides = int.Parse(m.Groups[2].Value);
        var modifier = m.Groups[3].Success ? int.Parse(m.Groups[3].Value) : 0;
        return Enumerable.Range(0, count).Sum(_ => Dice.RollDie(rng, sides)) + modifier;
    }

    private static (int Count, int Sides, int Modifier) ParseDamage(string expression)
    {
        var m = DamagePattern.Match(expression.Trim());
        if (!m.Success)
            throw new FormatException($"bad damage expression: '{expression}'");
        return (int.Parse(m.Groups[1].Value), int.Parse(m.Groups[2].Value),
                m.Groups[3].Success ? int.Parse(m.Groups[3].Value) : 0);
    }

    /// <summary>(enabled, max_extra_dice) from data; a missing section means
    /// disabled, so behaviour matches the pre-Wrath engine.</summary>
    public static (bool Enabled, int MaxExtraDice) LanternsWrathConfig(GameData data)
    {
        if (!data["combat"].TryGetProperty("lanterns_wrath", out var section) || section.ValueKind != JsonValueKind.Object)
            return (false, 5);
        return (JsonHelpers.BoolOr(section, "enabled", true), JsonHelpers.IntOr(section, "max_extra_dice", 5));
    }

    /// <summary>Rolls damage, exploding maximum dice as Lantern's Wrath:
    /// each maximum die prompts a d100 confirmation against <paramref name="target"/>;
    /// on success one extra die of the same size is added (before
    /// Toughness/armour) and the chain repeats while dice keep coming up
    /// maximum, up to <paramref name="maxExtraDice"/> extra dice for the
    /// whole roll. With <paramref name="enabled"/> false no confirmation
    /// rolls are consumed. Returns (total including modifier, extra dice).</summary>
    public static (int Total, int ExtraDice) RollDamageWithWrath(IRng rng, string expression, int target,
        bool enabled = true, int maxExtraDice = 5)
    {
        var (count, sides, modifier) = ParseDamage(expression);
        var total = modifier;
        var extra = 0;
        for (var i = 0; i < count; i++)
        {
            var die = Dice.RollDie(rng, sides);
            total += die;
            if (!enabled) continue;
            while (die == sides && extra < maxExtraDice)
            {
                if (!Dice.ResolveTest(Dice.RollD100(rng), target).Success)
                    break;
                die = Dice.RollDie(rng, sides);
                total += die;
                extra++;
            }
        }
        return (total, extra);
    }

    public static int Initiative(IRng rng, Character character)
        => Dice.CharacteristicBonus(character.Characteristics["agil"]) * 10 + Dice.RollDie(rng, 10);

    public static List<Character> ResolveInitiative(IRng rng, IEnumerable<Character> combatants)
        => combatants.OrderByDescending(c => Initiative(rng, c)).ToList(); // stable: ties keep input order

    public static Dictionary<string, int> FiringModeConfig(GameData data, string mode)
    {
        var merged = new Dictionary<string, int>(DefaultFiringModes.GetValueOrDefault(mode) ?? DefaultFiringModes["single"]);
        if (data["combat"].TryGetProperty("firing_modes", out var section) && section.ValueKind == JsonValueKind.Object
            && section.TryGetProperty(mode, out var entry) && entry.ValueKind == JsonValueKind.Object)
            foreach (var prop in entry.EnumerateObject())
                merged[prop.Name] = prop.Value.GetInt32();
        return merged;
    }

    public static Dictionary<string, int> TacticalConfig(GameData data, string action)
    {
        var merged = new Dictionary<string, int>(DefaultTactical.GetValueOrDefault(action) ?? new());
        if (data["combat"].TryGetProperty("tactical_actions", out var section) && section.ValueKind == JsonValueKind.Object
            && section.TryGetProperty(action, out var entry) && entry.ValueKind == JsonValueKind.Object)
            foreach (var prop in entry.EnumerateObject())
                merged[prop.Name] = prop.Value.GetInt32();
        return merged;
    }

    public static int WeaponRof(JsonElement weapon, string mode)
    {
        if (weapon.TryGetProperty("rof", out var rof) && rof.ValueKind == JsonValueKind.Object)
            return rof.TryGetProperty(mode, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetInt32() : 0;
        return mode == "single" ? 1 : 0;
    }

    public static int WeaponClip(JsonElement weapon) => JsonHelpers.IntOr(weapon, "clip", 0);

    public static int WeaponReloadActions(JsonElement weapon)
        => weapon.TryGetProperty("reload_actions", out var v) && v.ValueKind == JsonValueKind.Number ? v.GetInt32() : 1;

    private static int ConsumeAim(CombatState? state)
    {
        if (state is null) return 0;
        var bonus = state.AimBonus;
        state.AimBonus = 0;
        return bonus;
    }

    private static int ConsumeAllOutBonus(CombatState? state)
    {
        if (state is null) return 0;
        var bonus = state.AllOutBonus;
        state.AllOutBonus = 0;
        return bonus;
    }

    /// <summary>Dodge uses the same 01/100 crit rules as every other d100 test.</summary>
    private static bool DodgeSucceeds(IRng rng, int dodgeTarget)
        => Dice.ResolveTest(Dice.RollD100(rng), dodgeTarget).Success;

    private static int DefensiveModifier(GameData data, CombatState? defenderState)
        => defenderState?.DefensiveStance == true ? TacticalConfig(data, "defensive_stance").GetValueOrDefault("modifier", -20) : 0;

    /// <summary>Location hit by a d100 attack roll: reverse the two digits
    /// of the roll (1 -&gt; "01" -&gt; 10, 27 -&gt; 72, 100 -&gt; "00" -&gt; 00,
    /// counted as 100) and look the reversed value up in the data bands.
    /// Identical in both engines; consumes no dice.</summary>
    public static string HitLocation(GameData data, int roll)
    {
        if (roll is < 1 or > 100)
            throw new ArgumentOutOfRangeException(nameof(roll), "roll must be 1..100");
        var twoDigits = roll == 100 ? "00" : roll.ToString("D2"); // 100 counts as 00
        var reversed = twoDigits[1].ToString() + twoDigits[0];
        var value = reversed == "00" ? 100 : int.Parse(reversed);
        if (data["combat"].TryGetProperty("hit_locations", out var bands) && bands.ValueKind == JsonValueKind.Array)
            foreach (var band in bands.EnumerateArray())
                if (JsonHelpers.IntOr(band, "min", 1) <= value && value <= JsonHelpers.IntOr(band, "max", 100)
                    && band.TryGetProperty("location", out var location))
                    return location.GetString()!;
        foreach (var (min, max, location) in DefaultHitLocations)
            if (min <= value && value <= max)
                return location;
        return "body";
    }

    private static string ResolveBurstToken(string token, string startingLocation) => token switch
    {
        "arm" => startingLocation is "right_arm" or "left_arm" ? startingLocation : "right_arm",
        "leg" => startingLocation is "right_leg" or "left_leg" ? startingLocation : "right_leg",
        _ => token,
    };

    /// <summary>Ordered locations for hits 1..hitCount of a burst starting
    /// at <paramref name="startingLocation"/>, from data/combat.json
    /// progression. Past the end of the list the burst stays on the last
    /// listed location. An empty progression list is treated as missing
    /// data and uses the default progression for the starting location.</summary>
    public static List<string> BurstHitLocations(GameData data, string startingLocation, int hitCount)
    {
        if (hitCount <= 0)
            return [];
        string[]? progression = null;
        if (data["combat"].TryGetProperty("burst_location_progression", out var section)
            && section.ValueKind == JsonValueKind.Object
            && section.TryGetProperty(startingLocation, out var list) && list.ValueKind == JsonValueKind.Array)
            progression = list.EnumerateArray().Select(v => v.GetString()!).ToArray();
        // An empty list is treated as missing data: both engines fall back
        // to the default progression for the starting location.
        if (progression is null || progression.Length == 0)
            progression = DefaultBurstProgression.GetValueOrDefault(startingLocation) ?? [startingLocation];
        var resolved = progression.Select(token => ResolveBurstToken(token, startingLocation)).ToList();
        if (hitCount <= resolved.Count)
            return resolved.Take(hitCount).ToList();
        return resolved.Concat(Enumerable.Repeat(resolved[^1], hitCount - resolved.Count)).ToList();
    }

    /// <summary>Table entry for (damageType, location, severity clamped to
    /// 1..10) in data/criticals.json, or null when there is no such entry.</summary>
    public static CriticalInjury? LookupCriticalInjury(GameData data, string damageType, string location, int severity)
    {
        JsonElement criticals;
        try { criticals = data["criticals"]; }
        catch (KeyNotFoundException) { return null; }
        if (criticals.ValueKind != JsonValueKind.Object
            || !criticals.TryGetProperty("critical_injuries", out var list)
            || list.ValueKind != JsonValueKind.Array)
            return null;
        severity = Math.Clamp(severity, 1, 10);
        foreach (var entry in list.EnumerateArray())
        {
            if (entry.TryGetProperty("damage_type", out var dt) && dt.GetString() == damageType
                && entry.TryGetProperty("location", out var loc) && loc.GetString() == location
                && JsonHelpers.IntOr(entry, "severity", -1) == severity)
            {
                var effects = new Dictionary<string, object>();
                if (entry.TryGetProperty("effects", out var effectObj) && effectObj.ValueKind == JsonValueKind.Object)
                    foreach (var prop in effectObj.EnumerateObject())
                        effects[prop.Name] = prop.Value.ValueKind switch
                        {
                            JsonValueKind.True => true,
                            JsonValueKind.False => false,
                            JsonValueKind.Number => prop.Value.GetInt32(),
                            _ => prop.Value.GetString() ?? string.Empty,
                        };
                return new CriticalInjury(severity, location, damageType,
                    entry.TryGetProperty("description", out var desc) ? desc.GetString() ?? string.Empty : string.Empty,
                    effects, JsonHelpers.BoolOr(entry, "instant_death", false));
            }
        }
        return null;
    }

    private static int ArmourFor(Character defender, string location)
        => defender.ArmourByLocation.TryGetValue(location, out var rating) ? rating : defender.ArmourRating;

    private static string DamageTypeOf(JsonElement weapon)
        => weapon.TryGetProperty("damage_type", out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()! : "impact";

    private static (int Raw, int Damage, DamageOutcome Outcome, int ExtraDice, CriticalInjury? Injury) ApplySingleHit(
        GameData data, IRng rng, Character attacker, Character defender, JsonElement weapon, int target,
        bool defenderBraced, string location = "body")
    {
        var (enabled, cap) = LanternsWrathConfig(data);
        var (rolled, extra) = RollDamageWithWrath(rng, weapon.GetProperty("damage").GetString()!, target, enabled, cap);
        var raw = rolled;
        if (weapon.GetProperty("type").GetString() == "melee")
            raw += Dice.CharacteristicBonus(attacker.Characteristics["str"]);
        raw -= Dice.CharacteristicBonus(defender.Characteristics["tgh"]);
        var armourRating = ArmourFor(defender, location);
        var penetration = weapon.GetProperty("penetration").GetInt32();
        if (penetration < armourRating)
            raw -= armourRating - penetration;
        var damage = Math.Max(0, raw);
        if (defenderBraced && damage > 0)
            damage = Math.Max(0, damage / 2); // braced: absorb half, rounded down
        var outcome = defender.TakeDamage(damage);
        var injury = outcome.CriticalGained > 0
            ? LookupCriticalInjury(data, DamageTypeOf(weapon), location, outcome.CriticalDamage)
            : null;
        if (injury is { Fatal: true })
            outcome = ApplyInstantDeath(defender, outcome);
        return (raw, damage, outcome, extra, injury);
    }

    static DamageOutcome ApplyInstantDeath(Character defender, DamageOutcome outcome)
    {
        defender.Wounds = 0;
        defender.CriticalDamage = defender.MaxCriticalDamage;
        return outcome with { CriticalDamage = defender.CriticalDamage, Incapacitated = true, Dead = true };
    }

    public static AttackResult Attack(GameData data, IRng rng, Character attacker, Character defender,
        string weaponId, int modifiers = 0, bool defenderDodges = false, int defenderModifier = 0, bool defenderBraced = false,
        CombatState? attackerState = null, CombatState? defenderState = null, bool allOut = false)
    {
        var weapon = GameData.ById(data["weapons"].GetProperty("weapons"), weaponId, "weapon");
        var charId = weapon.GetProperty("type").GetString() == "melee" ? "ws" : "bs";
        var aim = ConsumeAim(attackerState);
        var storedAllOut = ConsumeAllOutBonus(attackerState);
        var allOutBonus = 0;
        if (allOut || storedAllOut != 0)
        {
            if (weapon.GetProperty("type").GetString() != "melee")
                throw new InvalidOperationException("all-out attack is melee only");
            allOutBonus = storedAllOut != 0 ? storedAllOut : TacticalConfig(data, "all_out_attack").GetValueOrDefault("bonus", 20);
            if (attackerState is not null)
                attackerState.CannotDefend = true;
        }
        var target = attacker.Characteristics[charId] - data.DifficultyPenalty("normal")
                     + modifiers + defenderModifier + aim + allOutBonus + DefensiveModifier(data, defenderState);
        var result = Dice.ResolveTest(Dice.RollD100(rng), target);
        if (!result.Success)
            return new AttackResult(Hit: false, TestRoll: result.Roll, TestTarget: target);

        if (defenderDodges && defenderState?.CannotDefend != true)
        {
            var dodgeTarget = defender.Characteristics["agil"] - data.DifficultyPenalty("hard");
            if (DodgeSucceeds(rng, dodgeTarget))
                return new AttackResult(Hit: false, Dodged: true, TestRoll: result.Roll, TestTarget: target);
        }

        var location = HitLocation(data, result.Roll);
        var (raw, damage, outcome, extra, injury) = ApplySingleHit(
            data, rng, attacker, defender, weapon, target, defenderBraced, location);
        return new AttackResult(Hit: true, DamageRoll: raw, DamageDealt: damage,
            WoundsLost: outcome.WoundsLost, CriticalGained: outcome.CriticalGained,
            TestRoll: result.Roll, TestTarget: target, LanternsWrathExtraDice: extra, Hits: 1)
            with { HitLocation = location, HitLocations = [location],
                   CriticalInjuries = injury is null ? [] : [injury] };
    }

    public static AttackResult MeleeAttack(GameData data, IRng rng, Character attacker, Character defender, string weaponId,
        CombatState? attackerState = null, CombatState? defenderState = null,
        int modifiers = 0, bool defenderDodges = false, bool defenderBraced = false, bool allOut = false)
    {
        var weapon = GameData.ById(data["weapons"].GetProperty("weapons"), weaponId, "weapon");
        if (weapon.GetProperty("type").GetString() != "melee")
            throw new InvalidOperationException($"melee_attack needs a melee weapon, not '{weaponId}'");
        return Attack(data, rng, attacker, defender, weaponId, modifiers: modifiers,
            defenderDodges: defenderDodges, defenderBraced: defenderBraced,
            attackerState: attackerState, defenderState: defenderState, allOut: allOut);
    }

    /// <summary>Ranged attack with firing modes, ammo and jams. Single: 1 hit,
    /// 1 round. Semi/full: extra hits from degrees of success (see
    /// data/combat.json), capped at the weapon's RoF, costing the RoF in
    /// rounds (or whatever remains). Burst hits are capped at min(RoF, ammo
    /// spent). A natural roll at or above the mode's
    /// jam threshold jams the weapon (ammo still spent, no hits). Dodge is
    /// attempted once per burst; extra hits are not dodged individually.
    /// Aim is consumed when an attack roll is made.</summary>
    public static AttackResult RangedAttack(GameData data, IRng rng, Character attacker, Character defender, string weaponId,
        CombatState? attackerState = null, CombatState? defenderState = null,
        string fireMode = "single", int modifiers = 0, bool defenderDodges = false, bool defenderBraced = false)
    {
        var weapon = GameData.ById(data["weapons"].GetProperty("weapons"), weaponId, "weapon");
        if (weapon.GetProperty("type").GetString() != "ranged")
            throw new InvalidOperationException($"ranged_attack needs a ranged weapon, not '{weaponId}'");
        var mode = fireMode.ToLowerInvariant();
        var rof = WeaponRof(weapon, mode);
        if (rof <= 0)
            throw new InvalidOperationException($"weapon '{weaponId}' does not support firing mode '{fireMode}'");
        attackerState ??= new CombatState();
        var capacity = WeaponClip(weapon);
        var unlimited = capacity <= 0; // legacy/unlimited ranged weapon: no ammo tracking
        // Clip 0 never runs dry, but a jam still blocks fire until cleared.
        if (attackerState.IsJammed(weaponId))
            return new AttackResult(Hit: false, Jammed: true);
        var ammo = unlimited ? capacity : attackerState.AmmoInClip(weaponId, capacity);
        if (!unlimited && ammo <= 0)
            return new AttackResult(Hit: false, EmptyClip: true);
        var cfg = FiringModeConfig(data, mode);
        var wanted = mode == "single" ? 1 : rof;
        var spent = unlimited ? wanted : Math.Min(wanted, ammo);
        if (!unlimited)
            attackerState.AmmoByWeapon[weaponId] = ammo - spent;
        var aim = ConsumeAim(attackerState);
        var target = attacker.Characteristics["bs"] - data.DifficultyPenalty("normal")
                     + cfg.GetValueOrDefault("modifier", 0) + modifiers + aim + DefensiveModifier(data, defenderState);
        var result = Dice.ResolveTest(Dice.RollD100(rng), target);
        if (result.Roll >= cfg.GetValueOrDefault("jam_threshold", 96))
        {
            attackerState.JammedWeapons.Add(weaponId);
            return new AttackResult(Hit: false, Jammed: true, AmmoSpent: spent, TestRoll: result.Roll, TestTarget: target);
        }
        if (!result.Success)
            return new AttackResult(Hit: false, AmmoSpent: spent, TestRoll: result.Roll, TestTarget: target);
        var per = cfg.GetValueOrDefault("dos_per_extra_hit", 0);
        var hits = mode == "single" || per <= 0 ? 1 : Math.Min(rof, Math.Min(spent, 1 + result.DegreesOfSuccess / per));
        if (defenderDodges && defenderState?.CannotDefend != true)
        {
            var dodgeTarget = defender.Characteristics["agil"] - data.DifficultyPenalty("hard");
            if (DodgeSucceeds(rng, dodgeTarget))
                return new AttackResult(Hit: false, Dodged: true, AmmoSpent: spent, TestRoll: result.Roll, TestTarget: target);
        }
        var startingLocation = HitLocation(data, result.Roll);
        var locations = BurstHitLocations(data, startingLocation, hits);
        var totalRaw = 0; var totalDamage = 0; var totalWounds = 0; var totalCrit = 0; var totalExtra = 0;
        var injuries = new List<CriticalInjury>();
        foreach (var location in locations)
        {
            var (raw, damage, outcome, extra, injury) = ApplySingleHit(
                data, rng, attacker, defender, weapon, target, defenderBraced, location);
            totalRaw += raw; totalDamage += damage;
            totalWounds += outcome.WoundsLost; totalCrit += outcome.CriticalGained; totalExtra += extra;
            if (injury is not null)
                injuries.Add(injury);
        }
        return new AttackResult(Hit: true, DamageRoll: totalRaw, DamageDealt: totalDamage,
            WoundsLost: totalWounds, CriticalGained: totalCrit,
            TestRoll: result.Roll, TestTarget: target, LanternsWrathExtraDice: totalExtra, Hits: hits, AmmoSpent: spent)
            with { HitLocation = startingLocation, HitLocations = locations, CriticalInjuries = injuries };
    }

    /// <summary>Refills a weapon's clip to capacity. Returns the action cost
    /// in reload_actions (recorded by the caller). Melee / unlimited
    /// weapons cost nothing. Does not clear a jam.</summary>
    public static int Reload(GameData data, CombatState? state, string weaponId)
    {
        var weapon = GameData.ById(data["weapons"].GetProperty("weapons"), weaponId, "weapon");
        var capacity = WeaponClip(weapon);
        if (capacity <= 0 || state is null) return 0;
        state.AmmoByWeapon[weaponId] = capacity;
        return WeaponReloadActions(weapon);
    }

    /// <summary>Clears a weapon jam. Returns true if the weapon was jammed.</summary>
    public static bool ClearJam(CombatState? state, string weaponId)
    {
        if (state is null) return false;
        return state.JammedWeapons.Remove(weaponId);
    }

    public static int HalfAim(GameData data, CombatState state)
    {
        var bonus = TacticalConfig(data, "half_aim").GetValueOrDefault("bonus", 10);
        state.AimBonus = bonus;
        return bonus;
    }

    public static int FullAim(GameData data, CombatState state)
    {
        var bonus = TacticalConfig(data, "full_aim").GetValueOrDefault("bonus", 20);
        state.AimBonus = bonus;
        return bonus;
    }

    /// <summary>Melee only: +bonus on the attack and the attacker cannot
    /// dodge or parry until their next turn (CombatState.CannotDefend).</summary>
    public static int AllOutAttack(GameData data, CombatState state)
    {
        var bonus = TacticalConfig(data, "all_out_attack").GetValueOrDefault("bonus", 20);
        state.CannotDefend = true;
        state.AllOutBonus = bonus;
        return bonus;
    }

    /// <summary>Incoming attacks against this combatant suffer the stance
    /// modifier until their next turn. Returns the modifier.</summary>
    public static int DefensiveStance(GameData data, CombatState state)
    {
        var modifier = TacticalConfig(data, "defensive_stance").GetValueOrDefault("modifier", -20);
        state.DefensiveStance = true;
        return modifier;
    }

    public static void StartTurn(CombatState state) => state.StartTurn();

    /// <summary>Rally action: a Willpower test. Success clears the pinned flag.</summary>
    public static TestResult Rally(GameData data, IRng rng, Character character, CombatState? state = null)
    {
        var modifier = TacticalConfig(data, "rally").GetValueOrDefault("modifier", 0);
        var result = Dice.RollTest(rng, character.Characteristics["wp"] + modifier);
        if (result.Success && state is not null)
            state.Pinned = false;
        return result;
    }

    /// <summary>Suppressive fire with a full-auto-capable weapon: consumes
    /// the full-auto RoF (or remaining clip), BS test at the configured
    /// penalty; each target then makes a Willpower test at the configured
    /// penalty or becomes pinned. Jams apply exactly as for a burst.</summary>
    public static SuppressiveFireResult SuppressiveFire(GameData data, IRng rng, Character attacker, string weaponId,
        CombatState? attackerState = null, IReadOnlyList<Character>? targets = null,
        IReadOnlyList<CombatState?>? targetStates = null, int modifiers = 0)
    {
        var weapon = GameData.ById(data["weapons"].GetProperty("weapons"), weaponId, "weapon");
        if (weapon.GetProperty("type").GetString() != "ranged")
            throw new InvalidOperationException($"suppressive_fire needs a ranged weapon, not '{weaponId}'");
        if (WeaponRof(weapon, "full") <= 0)
            throw new InvalidOperationException($"weapon '{weaponId}' does not support suppressive fire (no full-auto RoF)");
        attackerState ??= new CombatState();
        var targetList = targets?.ToList() ?? new List<Character>();
        List<CombatState?> stateList;
        if (targetStates is null)
            stateList = Enumerable.Repeat<CombatState?>(null, targetList.Count).ToList();
        else
        {
            stateList = targetStates.ToList();
            if (stateList.Count != targetList.Count)
                throw new InvalidOperationException("suppressive_fire targets and target_states length mismatch");
        }
        var capacity = WeaponClip(weapon);
        var unlimited = capacity <= 0;
        if (attackerState.IsJammed(weaponId))
            return new SuppressiveFireResult(Jammed: true);
        var ammo = unlimited ? capacity : attackerState.AmmoInClip(weaponId, capacity);
        if (!unlimited && ammo <= 0)
            return new SuppressiveFireResult(EmptyClip: true);
        var fullRof = WeaponRof(weapon, "full");
        var spent = unlimited ? fullRof : Math.Min(fullRof, ammo);
        if (!unlimited)
            attackerState.AmmoByWeapon[weaponId] = ammo - spent;
        var cfg = FiringModeConfig(data, "full");
        var sup = TacticalConfig(data, "suppressive_fire");
        var targetNumber = attacker.Characteristics["bs"] + sup.GetValueOrDefault("bs_modifier", -20) + modifiers;
        var result = Dice.ResolveTest(Dice.RollD100(rng), targetNumber);
        if (result.Roll >= cfg.GetValueOrDefault("jam_threshold", 94))
        {
            attackerState.JammedWeapons.Add(weaponId);
            return new SuppressiveFireResult(Jammed: true, AmmoSpent: spent, TestRoll: result.Roll, TestTarget: targetNumber);
        }
        if (!result.Success)
            return new SuppressiveFireResult(Success: false, AmmoSpent: spent, TestRoll: result.Roll, TestTarget: targetNumber);
        var pinned = new List<string>();
        for (var i = 0; i < targetList.Count; i++)
        {
            var wpTarget = targetList[i].Characteristics["wp"] + sup.GetValueOrDefault("wp_modifier", -20);
            if (!Dice.ResolveTest(Dice.RollD100(rng), wpTarget).Success && stateList[i] is not null)
            {
                stateList[i]!.Pinned = true;
                pinned.Add(targetList[i].Name);
            }
        }
        return new SuppressiveFireResult(Success: true, AmmoSpent: spent, TestRoll: result.Roll,
            TestTarget: targetNumber, PinnedTargets: pinned);
    }

    public static Character MakeEnemy(GameData data, IRng rng, string name, string templateId)
    {
        var template = GameData.ById(data["enemies"].GetProperty("enemies"), templateId, "enemy template");
        var chars = JsonHelpers.IntMap(template, "characteristics");
        var maxWounds = Character.StartingWounds(data, rng, chars["tgh"], JsonHelpers.IntOr(template, "wounds_modifier", 0));
        var rating = JsonHelpers.IntOr(template, "armour_rating", 0);
        var byLocation = LocationArmourFromTemplate(data, template, rating);
        return new Character
        {
            Name = name, HomeworldId = "n/a", CareerId = templateId,
            Characteristics = chars, Skills = [],
            Gear = JsonHelpers.StringList(template, "gear"),
            MaxWounds = maxWounds, Wounds = maxWounds,
            MaxCriticalDamage = data["combat"].GetProperty("critical_damage").GetProperty("max").GetInt32(),
            FateMax = 0, FateCurrent = 0, ArmourRating = rating, ArmourByLocation = byLocation,
        };
    }

    static Dictionary<string, int> LocationArmourFromTemplate(GameData data, JsonElement template, int rating)
    {
        var locations = new List<string>();
        if (data["combat"].TryGetProperty("hit_locations", out var bands) && bands.ValueKind == JsonValueKind.Array)
        {
            foreach (var band in bands.EnumerateArray())
            {
                var location = band.TryGetProperty("location", out var loc) ? loc.GetString() : null;
                if (!string.IsNullOrEmpty(location) && !locations.Contains(location))
                    locations.Add(location);
            }
        }
        if (locations.Count == 0)
            locations.AddRange(["head", "right_arm", "left_arm", "body", "right_leg", "left_leg"]);
        var totals = locations.ToDictionary(location => location, _ => rating);
        if (template.TryGetProperty("armour_by_location", out var raw) && raw.ValueKind == JsonValueKind.Object)
        {
            foreach (var location in locations)
                totals[location] = raw.TryGetProperty(location, out var ap) && ap.ValueKind == JsonValueKind.Number
                    ? ap.GetInt32() : rating;
        }
        return totals;
    }
}

public sealed record AttackResult(
    bool Hit,
    bool Dodged = false,
    int DamageRoll = 0,   // raw roll before Toughness/armour/braced adjustments
    int DamageDealt = 0,
    int WoundsLost = 0,
    int CriticalGained = 0, // Phase 1.1: overkill spilled into crit pool
    int TestRoll = 0,
    int TestTarget = 0,
    int LanternsWrathExtraDice = 0,
    int Hits = 0,
    int AmmoSpent = 0,
    bool Jammed = false,
    bool EmptyClip = false)
{
    /// <summary>First hit's location; "" on a miss/dodge.</summary>
    public string HitLocation { get; init; } = "";
    /// <summary>One location per hit, in order.</summary>
    public List<string> HitLocations { get; init; } = [];
    /// <summary>Critical-injury table entries triggered by this attack.</summary>
    public List<CriticalInjury> CriticalInjuries { get; init; } = [];
}

/// <summary>One critical-injury table entry triggered by a hit (see
/// data/criticals.json). <see cref="Fatal"/> reports the entry's
/// instant_death flag. Combat applies that flag by killing the defender
/// immediately. Effects values are ints or bools, as in the JSON.</summary>
public sealed record CriticalInjury(
    int Severity,
    string Location,
    string DamageType,
    string Description,
    Dictionary<string, object> Effects,
    bool Fatal = false)
{
    public bool InstantDeath => Fatal;
}

public sealed record SuppressiveFireResult(
    bool Success = false,
    bool Jammed = false,
    bool EmptyClip = false,
    int AmmoSpent = 0,
    int TestRoll = 0,
    int TestTarget = 0,
    List<string>? PinnedTargets = null);

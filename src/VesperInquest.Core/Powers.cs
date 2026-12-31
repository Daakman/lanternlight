using System.Text.Json;
using System.Text.RegularExpressions;

namespace VesperInquest.Core;

/// <summary>Learn-power eligibility check. Ported from prototype/powers.py.</summary>
public sealed record LearnPowerCheck(
    bool Ok,
    string Reason,
    string? PowerId = null,
    int? Cost = null,
    IReadOnlyList<string>? KnownPowers = null,
    int? XpSpent = null,
    int? XpAvailable = null);

public sealed record TableRoll(
    int Roll,
    int Bonus,
    int Total,
    string Id,
    string Name,
    bool EscalateToPerils,
    IReadOnlyDictionary<string, object?> Effects,
    string Description);

public sealed record FocusTestSnapshot(
    int Roll,
    int Target,
    bool Success,
    int DegreesOfSuccess,
    int DegreesOfFailure,
    bool CriticalSuccess,
    bool CriticalFailure,
    bool DramaticSuccess,
    bool DramaticFailure);

public sealed record OpposedSnapshot(
    string Characteristic,
    FocusTestSnapshot Test,
    bool Resisted);

public sealed record BacklashOutcome(
    int Damage,
    int WoundsLost,
    int CriticalGained,
    int StunRounds,
    int Fatigue,
    int CorruptionGained,
    int FractureGained,
    CorruptionResult? CorruptionResult,
    InsanityResult? InsanityResult,
    FearResult? FearResult);

/// <summary>Structured Focus Power outcome. Ported from prototype/powers.py.</summary>
public sealed record FocusPowerResult(
    bool Ok,
    string Reason,
    string PowerId,
    string Mode,
    int OverdriveBonus,
    int EffectiveRating,
    FocusTestSnapshot? Test,
    bool Success,
    int DegreesOfSuccess,
    int Damage,
    int Healing,
    OpposedSnapshot? Opposed,
    bool Doubles,
    TableRoll? Ripple,
    TableRoll? Peril,
    bool RippleTriggered,
    bool PerilTriggered,
    int CorruptionGained,
    int FractureGained,
    int FatigueGained,
    int StunRounds,
    BacklashOutcome? Backlash,
    bool Sustained,
    int FocusTarget);

/// <summary>Lanternlight channeling: powers, Focus tests, Hollow Ripples, Hollow Backlash.
/// Ported from prototype/powers.py.</summary>
public static class Powers
{
    private static readonly Regex DamageExpr = new(@"^(\d+)d(\d+)([+-]\d+)?$", RegexOptions.Compiled);
    private static readonly HashSet<string> Modes = ["restrained", "unrestrained", "overdriven"];

    public static void EnsurePowersState(MemberSnapshot character)
    {
        character.ChannelRating = Math.Max(0, character.ChannelRating);
        character.KnownPowers.RemoveAll(string.IsNullOrWhiteSpace);
        character.SustainedPowers.RemoveAll(string.IsNullOrWhiteSpace);
    }

    public static int AvailableChannelRating(MemberSnapshot character, GameData data)
    {
        EnsurePowersState(character);
        var penalty = JsonHelpers.IntOr(data["perils"], "sustained_penalty_per_power", 1);
        return Math.Max(0, character.ChannelRating - penalty * character.SustainedPowers.Count);
    }

    /// <summary>Effective rating for restrained / unrestrained / overdriven, after the sustained penalty.</summary>
    public static int EffectiveChannelRating(MemberSnapshot character, string mode, GameData data, int overdriveBonus = 0)
    {
        EnsurePowersState(character);
        var cfg = ModeCfg(data, mode);
        var available = AvailableChannelRating(character, data);
        if (character.ChannelRating <= 0)
            return 0;
        if (mode == "restrained")
        {
            var min = JsonHelpers.IntOr(cfg, "min_effective_rating", 1);
            if (available <= 0)
                return min;
            return Math.Max(min, (int)Math.Ceiling(available / 2.0));
        }
        if (mode == "unrestrained")
            return available;
        if (mode == "overdriven")
        {
            var lo = JsonHelpers.IntOr(cfg, "overdrive_bonus_min", 1);
            var hi = JsonHelpers.IntOr(cfg, "overdrive_bonus_max", 3);
            if (overdriveBonus < lo || overdriveBonus > hi)
                throw new ArgumentOutOfRangeException(nameof(overdriveBonus), $"overdriven overdrive_bonus must be {lo}-{hi}, got {overdriveBonus}");
            return available + overdriveBonus;
        }
        throw new ArgumentException($"unknown casting mode: '{mode}'", nameof(mode));
    }

    public static LearnPowerCheck CanLearnPower(MemberSnapshot character, string powerId, GameData data)
    {
        EnsurePowersState(character);
        Progression.EnsureProgressionState(character, data);
        if (!TryPower(data, powerId, out var power))
            return new LearnPowerCheck(false, $"unknown power: {powerId}");
        var cost = power.GetProperty("xp_cost").GetInt32();
        var id = power.GetProperty("id").GetString()!;
        if (character.ChannelRating <= 0)
            return new LearnPowerCheck(false, "not a channeler", id, cost);
        if (character.KnownPowers.Contains(powerId))
            return new LearnPowerCheck(false, $"{powerId} is already known", id, cost);
        if (character.ChannelRating < power.GetProperty("min_channel_rating").GetInt32())
            return new LearnPowerCheck(false, $"requires channel rating {power.GetProperty("min_channel_rating").GetInt32()}", id, cost);
        if (character.XpAvailable < cost)
            return new LearnPowerCheck(false, "insufficient XP", id, cost);
        return new LearnPowerCheck(true, "", id, cost);
    }

    public static LearnPowerCheck LearnPower(MemberSnapshot character, string powerId, GameData data)
    {
        var check = CanLearnPower(character, powerId, data);
        if (!check.Ok)
            return check;
        var power = GameData.ById(data["powers"].GetProperty("powers"), powerId, "power");
        character.XpSpent += power.GetProperty("xp_cost").GetInt32();
        character.Xp = character.XpTotal - character.XpSpent;
        character.KnownPowers.Add(power.GetProperty("id").GetString()!);
        return new LearnPowerCheck(
            true, "", power.GetProperty("id").GetString(), power.GetProperty("xp_cost").GetInt32(),
            character.KnownPowers.ToList(), character.XpSpent, character.XpAvailable);
    }

    public static int RollExpression(IRng rng, string expression)
    {
        var match = DamageExpr.Match(expression.Trim());
        if (!match.Success)
            throw new ArgumentException($"bad dice expression: '{expression}'", nameof(expression));
        var count = int.Parse(match.Groups[1].Value);
        var sides = int.Parse(match.Groups[2].Value);
        var mod = match.Groups[3].Success ? int.Parse(match.Groups[3].Value) : 0;
        var total = 0;
        for (var i = 0; i < count; i++)
            total += Dice.RollDie(rng, sides);
        return total + mod;
    }

    public static TableRoll RollHollowRipples(IRng rng, GameData data, int bonus = 0)
        => RollTable(rng, data["perils"].GetProperty("hollow_ripples"), bonus, escalate: true);

    public static TableRoll RollHollowBacklash(IRng rng, GameData data, int bonus = 0)
        => RollTable(rng, data["perils"].GetProperty("hollow_backlash"), bonus, escalate: false);

    /// <summary>Focus a known power with a Willpower test and resolve Hollow backlash.</summary>
    public static FocusPowerResult FocusPower(IRng rng, MemberSnapshot character, string powerId, GameData data,
        string mode = "unrestrained", int overdriveBonus = 0, int modifier = 0, MemberSnapshot? target = null)
    {
        EnsurePowersState(character);
        Corruption.EnsureAfflictionState(character);
        FocusPowerResult Fail(string reason, int rating = 0) => new(
            false, reason, powerId, mode, overdriveBonus, rating, null, false, 0, 0, 0, null, false,
            null, null, false, false, 0, 0, 0, 0, null, false, 0);

        if (character.ChannelRating <= 0)
            return Fail("not a channeler");
        if (!TryPower(data, powerId, out var power))
            return Fail($"unknown power: {powerId}");
        if (!character.KnownPowers.Contains(powerId))
            return Fail($"{powerId} is not known");
        if (!Modes.Contains(mode))
            return Fail($"unknown casting mode: {mode}");
        int rating;
        try { rating = EffectiveChannelRating(character, mode, data, overdriveBonus); }
        catch (Exception ex) when (ex is ArgumentException or ArgumentOutOfRangeException)
        {
            return Fail(ex.Message);
        }
        if (rating <= 0)
            return Fail("effective channel rating is 0", rating);

        var cfg = ModeCfg(data, mode);
        var bonusPer = JsonHelpers.IntOr(data["perils"], "focus_bonus_per_rating", 5);
        var focusTarget = character.Characteristics["wp"]
                        + bonusPer * rating
                        + JsonHelpers.IntOr(power, "focus_modifier", 0)
                        + modifier;
        var test = Dice.RollTest(rng, focusTarget);
        var doubles = IsDoubles(test.Roll, data);
        var snapshot = Snapshot(test);
        var damage = 0;
        var healing = 0;
        OpposedSnapshot? opposed = null;
        var sustained = false;

        if (test.Success)
        {
            if (power.TryGetProperty("damage_expr", out var dmg) && dmg.ValueKind == JsonValueKind.String)
            {
                damage = RollExpression(rng, dmg.GetString()!);
                if (JsonHelpers.BoolOr(power, "damage_scales_with_pr", false))
                    damage += rating;
            }
            var effects = power.TryGetProperty("effects", out var fx) ? fx : default;
            var healTarget = target ?? character;
            if (effects.ValueKind == JsonValueKind.Object)
            {
                if (effects.TryGetProperty("heal_expr", out var healExpr) && healExpr.ValueKind == JsonValueKind.String)
                {
                    healing = RollExpression(rng, healExpr.GetString()!);
                    if (JsonHelpers.BoolOr(effects, "heal_scales_with_pr", false))
                        healing += rating;
                }
                else if (effects.TryGetProperty("heal_flat", out var healFlat) && healFlat.ValueKind == JsonValueKind.Number)
                    healing = healFlat.GetInt32();
            }
            if (healing > 0)
                healing = ApplyHeal(healTarget, healing);
            if (power.TryGetProperty("opposed_characteristic", out var opposedChar)
                && opposedChar.ValueKind == JsonValueKind.String
                && target is not null)
            {
                var characteristic = opposedChar.GetString()!;
                var opposedTest = Dice.RollTest(rng, target.Characteristics[characteristic]);
                opposed = new OpposedSnapshot(characteristic, Snapshot(opposedTest), opposedTest.Success);
            }
            if (JsonHelpers.BoolOr(power, "sustained", false) && !character.SustainedPowers.Contains(powerId))
            {
                character.SustainedPowers.Add(powerId);
                sustained = true;
            }
        }

        var rippleBonus = 0;
        var triggerRipples = false;
        if (JsonHelpers.BoolOr(cfg, "always_triggers_ripples", false))
        {
            triggerRipples = true;
            rippleBonus = JsonHelpers.IntOr(cfg, "ripple_bonus_per_overdrive", 0) * overdriveBonus;
        }
        else if (JsonHelpers.BoolOr(cfg, "triggers_ripples_on_doubles", false) && doubles)
            triggerRipples = true;

        TableRoll? ripple = null;
        TableRoll? peril = null;
        BacklashOutcome? backlash = null;
        var corruptionGained = 0;
        var insanityGained = 0;
        var fatigueGained = 0;
        var stunRounds = 0;
        if (triggerRipples)
        {
            ripple = RollHollowRipples(rng, data, rippleBonus);
            var escalate = ripple.EscalateToPerils;
            if (cfg.TryGetProperty("overdriven_perils_at", out var escalateAt) && escalateAt.ValueKind == JsonValueKind.Number
                && ripple.Total >= escalateAt.GetInt32())
                escalate = true;
            if (escalate)
            {
                peril = RollHollowBacklash(rng, data);
                backlash = ApplyPerilEffects(rng, character, data, peril);
                corruptionGained = backlash.CorruptionGained;
                insanityGained = backlash.FractureGained;
                fatigueGained = backlash.Fatigue;
                stunRounds = backlash.StunRounds;
            }
        }

        return new FocusPowerResult(
            true, "", powerId, mode, overdriveBonus, rating, snapshot, test.Success, test.DegreesOfSuccess,
            damage, healing, opposed, doubles, ripple, peril, ripple is not null, peril is not null,
            corruptionGained, insanityGained, fatigueGained, stunRounds, backlash, sustained, focusTarget);
    }

    private static JsonElement ModeCfg(GameData data, string mode)
    {
        if (!data["perils"].GetProperty("casting_modes").TryGetProperty(mode, out var cfg))
            throw new ArgumentException($"unknown casting mode: '{mode}'", nameof(mode));
        return cfg;
    }

    private static bool TryPower(GameData data, string powerId, out JsonElement power)
    {
        foreach (var item in data["powers"].GetProperty("powers").EnumerateArray())
        {
            if (item.GetProperty("id").GetString() == powerId)
            {
                power = item;
                return true;
            }
        }
        power = default;
        return false;
    }

    private static bool IsDoubles(int roll, GameData data)
    {
        foreach (var value in data["perils"].GetProperty("doubles").EnumerateArray())
            if (value.GetInt32() == roll)
                return true;
        return false;
    }

    private static JsonElement LookupTable(JsonElement entries, int roll)
    {
        if (roll < 1) roll = 1;
        JsonElement last = default;
        foreach (var entry in entries.EnumerateArray())
        {
            last = entry;
            if (entry.GetProperty("min").GetInt32() <= roll && roll <= entry.GetProperty("max").GetInt32())
                return entry;
        }
        return last;
    }

    private static TableRoll RollTable(IRng rng, JsonElement entries, int bonus, bool escalate)
    {
        var roll = Dice.RollD100(rng);
        var total = roll + bonus;
        var entry = LookupTable(entries, total);
        return new TableRoll(
            roll, bonus, total,
            entry.GetProperty("id").GetString()!,
            entry.GetProperty("name").GetString()!,
            escalate && JsonHelpers.BoolOr(entry, "escalate_to_perils", false),
            ReadEffects(entry),
            entry.TryGetProperty("description", out var desc) ? desc.GetString() ?? "" : "");
    }

    private static Dictionary<string, object?> ReadEffects(JsonElement entry)
    {
        var result = new Dictionary<string, object?>();
        if (!entry.TryGetProperty("effects", out var effects) || effects.ValueKind != JsonValueKind.Object)
            return result;
        foreach (var prop in effects.EnumerateObject())
        {
            result[prop.Name] = prop.Value.ValueKind switch
            {
                JsonValueKind.Number => prop.Value.TryGetInt32(out var n) ? n
                    : prop.Value.TryGetInt64(out var l) ? l
                    : prop.Value.GetDouble(),
                JsonValueKind.String => prop.Value.GetString(),
                JsonValueKind.True => true,
                JsonValueKind.False => false,
                _ => prop.Value.GetRawText(),
            };
        }
        return result;
    }

    private static FocusTestSnapshot Snapshot(TestResult result) => new(
        result.Roll, result.Target, result.Success, result.DegreesOfSuccess, result.DegreesOfFailure,
        result.CriticalSuccess, result.CriticalFailure, result.DramaticSuccess, result.DramaticFailure);

    private static int ApplyHeal(MemberSnapshot target, int amount)
    {
        if (amount <= 0) return 0;
        var before = target.Wounds;
        target.Wounds = Math.Min(target.MaxWounds, target.Wounds + amount);
        return target.Wounds - before;
    }

    private static BacklashOutcome ApplyPerilEffects(IRng rng, MemberSnapshot character, GameData data, TableRoll peril)
    {
        Corruption.EnsureAfflictionState(character);
        var effects = peril.Effects;
        var damage = 0;
        var woundsLost = 0;
        var criticalGained = 0;
        if (effects.TryGetValue("damage_expr", out var expr) && expr is string damageExpr)
        {
            damage = RollExpression(rng, damageExpr);
            var taken = character.TakeDamage(damage);
            woundsLost = taken.WoundsLost;
            criticalGained = taken.CriticalGained;
        }
        var stun = EffectInt(effects, "stun_rounds");
        var fatigue = EffectInt(effects, "fatigue");
        if (stun > 0)
            Conditions.ApplyCondition(character, "stunned", data, stun);
        if (fatigue > 0)
            Conditions.AddFatigue(character, fatigue, data);
        CorruptionResult? corruptionResult = null;
        var corruptionGained = 0;
        var corr = EffectInt(effects, "corruption");
        if (corr > 0)
        {
            var before = character.Corruption;
            corruptionResult = Corruption.GainCorruption(rng, character, corr, data);
            corruptionGained = character.Corruption - before;
        }
        InsanityResult? insanityResult = null;
        var insanityGained = 0;
        var ins = EffectInt(effects, "fracture");
        if (ins > 0)
        {
            var before = character.Fracture;
            insanityResult = Insanity.GainInsanity(rng, character, ins, data);
            insanityGained = character.Fracture - before;
        }
        FearResult? fearResult = null;
        var fear = EffectInt(effects, "fear_rating");
        if (fear > 0)
        {
            fearResult = Insanity.ResolveFearTest(rng, character, fear, data);
            insanityGained += fearResult.FractureAwarded;
        }
        return new BacklashOutcome(
            damage, woundsLost, criticalGained, stun, fatigue,
            corruptionGained, insanityGained, corruptionResult, insanityResult, fearResult);
    }

    private static int EffectInt(IReadOnlyDictionary<string, object?> effects, string key)
    {
        if (!effects.TryGetValue(key, out var value) || value is null)
            return 0;
        return value switch
        {
            int n => n,
            long n => (int)n,
            double n => (int)n,
            float n => (int)n,
            decimal n => (int)n,
            string s when int.TryParse(s, out var n) => n,
            _ => 0,
        };
    }
}

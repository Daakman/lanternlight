using System.Text.Json;
using System.Text.RegularExpressions;

namespace VesperInquest.Core;

public sealed record ConditionTickEvent(
    string Id,
    string Tick,
    int Damage,
    int? DamageRoll,
    int Rounds,
    bool Expired);

public sealed record ConditionTickResult(
    IReadOnlyList<ConditionTickEvent> Events,
    IReadOnlyList<string> Expired,
    int Damage,
    int Wounds,
    int CriticalDamage,
    IReadOnlyDictionary<string, int> Conditions,
    bool Dead);

public sealed record FatigueResult(
    int Fatigue,
    int Threshold,
    bool Unconscious,
    IReadOnlyDictionary<string, int> Conditions,
    int TestModifier);

/// <summary>Tactical conditions and Fatigue. Ported from prototype/conditions.py.</summary>
public static class Conditions
{
    private static readonly Regex DamageRe = new(@"^(\d+)d(\d+)([+-]\d+)?$", RegexOptions.Compiled);

    public static MemberSnapshot EnsureConditionState(MemberSnapshot character)
    {
        character.Fatigue = Math.Max(0, character.Fatigue);
        character.Conditions ??= [];
        return character;
    }

    public static int FatigueThreshold(MemberSnapshot character, GameData data)
    {
        EnsureConditionState(character);
        var minimum = JsonHelpers.IntOr(data["conditions"].GetProperty("fatigue"), "threshold_minimum", 1);
        return Math.Max(minimum, character.Bonus("tgh"));
    }

    public static Dictionary<string, object> ApplyCondition(MemberSnapshot character, string conditionId, GameData data, int? rounds = null)
    {
        EnsureConditionState(character);
        var spec = GameData.ById(data["conditions"].GetProperty("conditions"), conditionId, "condition");
        var value = rounds ?? JsonHelpers.IntOr(spec, "default_rounds", 0);
        character.Conditions[conditionId] = value;
        return new Dictionary<string, object>
        {
            ["id"] = conditionId,
            ["rounds"] = character.Conditions[conditionId],
            ["conditions"] = new Dictionary<string, int>(character.Conditions),
        };
    }

    public static Dictionary<string, object> RemoveCondition(MemberSnapshot character, string conditionId)
    {
        EnsureConditionState(character);
        var existed = character.Conditions.Remove(conditionId);
        return new Dictionary<string, object>
        {
            ["id"] = conditionId,
            ["removed"] = existed,
            ["conditions"] = new Dictionary<string, int>(character.Conditions),
        };
    }

    public static FatigueResult AddFatigue(MemberSnapshot character, int amount, GameData data)
    {
        if (amount < 0) throw new ArgumentOutOfRangeException(nameof(amount), "fatigue gain must be >= 0");
        EnsureConditionState(character);
        character.Fatigue += amount;
        var threshold = SyncFatigueConditions(character, data);
        return new FatigueResult(character.Fatigue, threshold, character.Conditions.ContainsKey("unconscious"),
            new Dictionary<string, int>(character.Conditions), GetConditionTestModifier(character, data));
    }

    public static FatigueResult RestFatigue(MemberSnapshot character, GameData data, int? amount = null)
    {
        EnsureConditionState(character);
        if (amount is null) character.Fatigue = 0;
        else
        {
            if (amount < 0) throw new ArgumentOutOfRangeException(nameof(amount), "fatigue rest must be >= 0");
            character.Fatigue = Math.Max(0, character.Fatigue - amount.Value);
        }
        var threshold = SyncFatigueConditions(character, data);
        return new FatigueResult(character.Fatigue, threshold, character.Conditions.ContainsKey("unconscious"),
            new Dictionary<string, int>(character.Conditions), GetConditionTestModifier(character, data));
    }

    public static int GetConditionTestModifier(MemberSnapshot character, GameData data)
    {
        EnsureConditionState(character);
        var catalog = data["conditions"].GetProperty("conditions").EnumerateArray()
            .ToDictionary(e => e.GetProperty("id").GetString()!, e => e);
        var total = 0;
        foreach (var conditionId in character.Conditions.Keys)
            if (catalog.TryGetValue(conditionId, out var spec))
                total += JsonHelpers.IntOr(spec, "test_modifier", 0);
        if (character.Fatigue > 0)
            total += JsonHelpers.IntOr(data["conditions"].GetProperty("fatigue"), "test_modifier", -10);
        return total;
    }

    public static ConditionTickResult TickConditions(IRng rng, MemberSnapshot character, GameData data)
    {
        EnsureConditionState(character);
        var catalog = data["conditions"].GetProperty("conditions").EnumerateArray()
            .ToDictionary(e => e.GetProperty("id").GetString()!, e => e);
        var events = new List<ConditionTickEvent>();
        var expired = new List<string>();
        var damageTotal = 0;
        foreach (var conditionId in character.Conditions.Keys.ToList())
        {
            if (!catalog.TryGetValue(conditionId, out var spec)) continue;
            var tick = spec.TryGetProperty("tick", out var tickEl) ? tickEl.GetString() ?? "none" : "none";
            var damage = 0;
            int? damageRoll = null;
            var rounds = character.Conditions[conditionId];
            var didExpire = false;
            if (tick == "damage")
            {
                damage = JsonHelpers.IntOr(spec, "damage", 0);
                if (damage != 0) character.TakeDamage(damage);
                damageTotal += damage;
            }
            else if (tick == "damage_die")
            {
                var expression = spec.TryGetProperty("damage", out var dmg) ? dmg.GetString() ?? "1d10" : "1d10";
                damage = RollDamageExpression(rng, expression);
                damageRoll = damage;
                character.TakeDamage(damage);
                damageTotal += damage;
            }
            else if (tick == "decrement")
            {
                var remaining = character.Conditions[conditionId] - 1;
                if (remaining <= 0)
                {
                    RemoveCondition(character, conditionId);
                    expired.Add(conditionId);
                    rounds = 0;
                    didExpire = true;
                }
                else
                {
                    character.Conditions[conditionId] = remaining;
                    rounds = remaining;
                }
            }
            events.Add(new ConditionTickEvent(conditionId, tick, damage, damageRoll, rounds, didExpire));
        }
        return new ConditionTickResult(events, expired, damageTotal, character.Wounds, character.CriticalDamage,
            new Dictionary<string, int>(character.Conditions), character.Dead);
    }

    private static int SyncFatigueConditions(MemberSnapshot character, GameData data)
    {
        var cfg = data["conditions"].GetProperty("fatigue");
        var fatiguedId = cfg.TryGetProperty("fatigued_condition", out var f) ? f.GetString() ?? "fatigued" : "fatigued";
        var unconsciousId = cfg.TryGetProperty("unconscious_condition", out var u) ? u.GetString() ?? "unconscious" : "unconscious";
        var threshold = FatigueThreshold(character, data);
        if (character.Fatigue > 0)
        {
            if (!character.Conditions.ContainsKey(fatiguedId))
                ApplyCondition(character, fatiguedId, data);
        }
        else if (character.Conditions.ContainsKey(fatiguedId))
            RemoveCondition(character, fatiguedId);
        if (character.Fatigue > threshold)
        {
            if (!character.Conditions.ContainsKey(unconsciousId))
                ApplyCondition(character, unconsciousId, data);
        }
        else if (character.Conditions.ContainsKey(unconsciousId) && character.Fatigue <= threshold)
            RemoveCondition(character, unconsciousId);
        return threshold;
    }

    private static int RollDamageExpression(IRng rng, string expression)
    {
        var match = DamageRe.Match(expression);
        if (!match.Success) throw new FormatException($"bad damage expression '{expression}'");
        var count = int.Parse(match.Groups[1].Value);
        var sides = int.Parse(match.Groups[2].Value);
        var total = 0;
        for (var i = 0; i < count; i++) total += Dice.RollDie(rng, sides);
        if (match.Groups[3].Success) total += int.Parse(match.Groups[3].Value);
        return total;
    }
}

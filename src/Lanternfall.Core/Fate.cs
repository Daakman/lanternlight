using System.Text.Json;

namespace Lanternfall.Core;

/// <summary>Result of spending a Lantern-Spark. Ported from prototype/fate.py.</summary>
public sealed record FateSpendResult(
    bool Ok,
    string? Reason,
    string UseId,
    string? Effect,
    int FateCurrent,
    int FateMax,
    int Healed,
    int? HealRoll,
    int Wounds,
    int BonusDos,
    bool Reroll,
    bool AutoWinInitiative,
    IReadOnlyList<string> ClearedConditions,
    int Fatigue);

/// <summary>Result of burning a Lantern-Spark to survive. Ported from prototype/fate.py.</summary>
public sealed record FateBurnResult(
    bool Ok,
    string? Reason,
    int FateMax,
    int FateCurrent,
    int Wounds,
    int CriticalDamage,
    IReadOnlyList<string> ClearedConditions,
    bool Survived,
    bool Dead);

/// <summary>Lantern-Sparks (Fate): spend, burn, and refresh.
/// Ported from prototype/fate.py.</summary>
public static class Fate
{
    /// <summary>Reads Lantern-Sparks from a serialized member. Older payloads
    /// that only have <c>fate_points</c> hydrate both current and max from that
    /// legacy pool. New payloads use <c>fate_current</c> / <c>fate_max</c>.</summary>
    public static (int FateMax, int FateCurrent) ReadFate(IDictionary<string, object?> payload, int defaultMax = 2)
    {
        var hasMax = payload.TryGetValue("fate_max", out var maxVal) && maxVal is not null;
        var hasCurrent = payload.TryGetValue("fate_current", out var curVal) && curVal is not null;
        var hasLegacy = payload.TryGetValue("fate_points", out var legVal) && legVal is not null;
        var fateMax = hasMax ? SaveLoad.Int(payload, "fate_max", 0) : 0;
        var fateCurrent = hasCurrent ? SaveLoad.Int(payload, "fate_current", 0) : 0;
        var fatePoints = hasLegacy ? SaveLoad.Int(payload, "fate_points", 0) : 0;
        if (!hasMax)
            fateMax = !hasCurrent && hasLegacy ? fatePoints : defaultMax;
        if (!hasCurrent)
            fateCurrent = hasMax ? fateMax : hasLegacy ? fatePoints : defaultMax;
        return (Math.Max(0, fateMax), Math.Max(0, fateCurrent));
    }

    public static MemberSnapshot EnsureFateState(MemberSnapshot character, GameData? data = null)
    {
        var defaultMax = 2;
        if (data is not null)
            defaultMax = JsonHelpers.IntOr(data["fate"], "starting_fate_max", 2);
        if (character.FateMax < 0) character.FateMax = defaultMax;
        character.FateMax = Math.Max(0, character.FateMax);
        character.FateCurrent = Math.Max(0, Math.Min(character.FateCurrent, character.FateMax));
        return character;
    }

    public static FateSpendResult SpendFate(IRng rng, MemberSnapshot character, string useId, GameData data)
    {
        EnsureFateState(character, data);
        Conditions.EnsureConditionState(character);
        if (useId == data["fate"].GetProperty("burn").GetProperty("id").GetString())
            throw new ArgumentException("burn_fate is not a spend use; call BurnFateToSurvive");
        var use = GameData.ById(data["fate"].GetProperty("uses"), useId, "fate use");
        var cost = JsonHelpers.IntOr(use, "cost", JsonHelpers.IntOr(data["fate"], "spend_cost", 1));
        if (character.FateCurrent < cost)
        {
            return new FateSpendResult(false, "no_fate", useId, null, character.FateCurrent, character.FateMax,
                0, null, character.Wounds, 0, false, false, [], character.Fatigue);
        }
        character.FateCurrent -= cost;
        var effect = use.GetProperty("effect").GetString()!;
        var healed = 0;
        int? healRoll = null;
        var bonusDos = 0;
        var reroll = false;
        var autoWin = false;
        var cleared = new List<string>();
        switch (effect)
        {
            case "heal":
                var sides = JsonHelpers.IntOr(use, "heal_die_sides", 5);
                var rolled = Dice.RollDie(rng, sides);
                var before = character.Wounds;
                character.Wounds = Math.Min(character.MaxWounds, character.Wounds + rolled);
                healed = character.Wounds - Math.Max(before, 0);
                healRoll = rolled;
                break;
            case "shrug":
                foreach (var conditionId in JsonHelpers.StringList(use, "clears_conditions"))
                {
                    if (character.Conditions.ContainsKey(conditionId))
                    {
                        Conditions.RemoveCondition(character, conditionId);
                        cleared.Add(conditionId);
                    }
                }
                if (JsonHelpers.BoolOr(use, "clears_fatigue", false))
                {
                    character.Fatigue = 0;
                    foreach (var extra in new[] { "unconscious", "fatigued" })
                    {
                        if (character.Conditions.ContainsKey(extra))
                        {
                            Conditions.RemoveCondition(character, extra);
                            if (!cleared.Contains(extra)) cleared.Add(extra);
                        }
                    }
                }
                break;
            case "reroll":
                reroll = true;
                break;
            case "bonus_dos":
                bonusDos = JsonHelpers.IntOr(use, "bonus_dos", 1);
                break;
            case "initiative":
                autoWin = true;
                break;
            default:
                throw new ArgumentException($"unknown fate effect: '{effect}'");
        }
        return new FateSpendResult(true, null, useId, effect, character.FateCurrent, character.FateMax,
            healed, healRoll, character.Wounds, bonusDos, reroll, autoWin, cleared, character.Fatigue);
    }

    public static FateBurnResult BurnFateToSurvive(MemberSnapshot character, GameData? data = null)
    {
        EnsureFateState(character, data);
        Conditions.EnsureConditionState(character);
        JsonElement burn = default;
        var hasBurn = data is not null && data["fate"].TryGetProperty("burn", out burn);
        if (character.FateMax <= 0)
        {
            return new FateBurnResult(false, "no_fate_max", character.FateMax, character.FateCurrent,
                character.Wounds, character.CriticalDamage, [], false, character.Dead);
        }
        character.FateMax -= 1;
        character.FateCurrent = Math.Min(character.FateCurrent, character.FateMax);
        var remaining = hasBurn ? JsonHelpers.IntOr(burn, "wounds_remaining", 1) : 1;
        character.Wounds = remaining;
        var clearFatal = !hasBurn || JsonHelpers.BoolOr(burn, "clears_fatal_critical", true);
        if (clearFatal && character.CriticalDamage >= character.MaxCriticalDamage)
            character.CriticalDamage = Math.Max(0, character.MaxCriticalDamage - 1);
        var cleared = new List<string>();
        var clearIds = hasBurn ? JsonHelpers.StringList(burn, "clears_conditions") : ["bleeding", "stunned"];
        if (clearIds.Count == 0) clearIds = ["bleeding", "stunned"];
        foreach (var conditionId in clearIds)
        {
            if (character.Conditions.ContainsKey(conditionId))
            {
                Conditions.RemoveCondition(character, conditionId);
                cleared.Add(conditionId);
            }
        }
        return new FateBurnResult(true, null, character.FateMax, character.FateCurrent, character.Wounds,
            character.CriticalDamage, cleared, true, character.Dead);
    }

    public static (int FateMax, int FateCurrent) RefreshFate(MemberSnapshot character, GameData? data = null)
    {
        EnsureFateState(character, data);
        character.FateCurrent = character.FateMax;
        return (character.FateMax, character.FateCurrent);
    }
}

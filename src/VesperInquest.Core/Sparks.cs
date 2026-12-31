using System.Text.Json;

namespace VesperInquest.Core;

/// <summary>Result of spending a Lantern-Spark. Ported from prototype/sparks.py.</summary>
public sealed record SparksSpendResult(
    bool Ok,
    string? Reason,
    string UseId,
    string? Effect,
    int SparksCurrent,
    int SparksMax,
    int Healed,
    int? HealRoll,
    int Wounds,
    int BonusDos,
    bool Reroll,
    bool AutoWinInitiative,
    IReadOnlyList<string> ClearedConditions,
    int Fatigue);

/// <summary>Result of burning a Lantern-Spark to survive. Ported from prototype/sparks.py.</summary>
public sealed record SparksBurnResult(
    bool Ok,
    string? Reason,
    int SparksMax,
    int SparksCurrent,
    int Wounds,
    int CriticalDamage,
    IReadOnlyList<string> ClearedConditions,
    bool Survived,
    bool Dead);

/// <summary>Lantern-Sparks (Sparks): spend, burn, and refresh.
/// Ported from prototype/sparks.py.</summary>
public static class Sparks
{
    /// <summary>Reads Lantern-Sparks from a serialized member. New payloads use
    /// <c>sparks_current</c> / <c>sparks_max</c>. Pre-rename saves used
    /// <c>fate_max</c> / <c>fate_current</c> / <c>fate_points</c>, and the
    /// pre-rename pool key <c>fate</c> (a plain integer) and
    /// <c>sparks_points</c>; those hydrate both current and max when the new
    /// keys are absent.</summary>
    public static (int SparksMax, int SparksCurrent) ReadSparks(IDictionary<string, object?> payload, int defaultMax = 2)
    {
        var hasMax = payload.TryGetValue("sparks_max", out var maxVal) && maxVal is not null;
        var hasCurrent = payload.TryGetValue("sparks_current", out var curVal) && curVal is not null;
        var legacyMax = payload.TryGetValue("fate_max", out var legacyMaxVal) && legacyMaxVal is not null;
        var legacyCurrent = payload.TryGetValue("fate_current", out var legacyCurrentVal) && legacyCurrentVal is not null;
        var hasLegacy = payload.TryGetValue("fate_points", out var legVal) && legVal is not null;
        var hasPool = payload.TryGetValue("sparks_points", out var poolVal) && poolVal is not null;
        var hasPlain = payload.TryGetValue("fate", out var plainVal) && plainVal is not null;
        var sparksMax = hasMax ? SaveLoad.Int(payload, "sparks_max", 0)
            : legacyMax ? SaveLoad.Int(payload, "fate_max", 0) : 0;
        var sparksCurrent = hasCurrent ? SaveLoad.Int(payload, "sparks_current", 0)
            : legacyCurrent ? SaveLoad.Int(payload, "fate_current", 0) : 0;
        var poolValue = hasLegacy ? SaveLoad.Int(payload, "fate_points", 0)
            : hasPool ? SaveLoad.Int(payload, "sparks_points", 0)
            : hasPlain ? SaveLoad.Int(payload, "fate", 0) : 0;
        var hasPoolValue = hasLegacy || hasPool || hasPlain;
        if (!hasMax && !legacyMax)
            sparksMax = !hasCurrent && !legacyCurrent && hasPoolValue ? poolValue : defaultMax;
        if (!hasCurrent && !legacyCurrent)
            sparksCurrent = hasMax || legacyMax ? sparksMax : hasPoolValue ? poolValue : defaultMax;
        return (Math.Max(0, sparksMax), Math.Max(0, sparksCurrent));
    }

    public static MemberSnapshot EnsureSparksState(MemberSnapshot character, GameData? data = null)
    {
        var defaultMax = 2;
        if (data is not null)
            defaultMax = JsonHelpers.IntOr(data["sparks"], "starting_sparks_max", 2);
        if (character.SparksMax < 0) character.SparksMax = defaultMax;
        character.SparksMax = Math.Max(0, character.SparksMax);
        character.SparksCurrent = Math.Max(0, Math.Min(character.SparksCurrent, character.SparksMax));
        return character;
    }

    public static SparksSpendResult SpendSparks(IRng rng, MemberSnapshot character, string useId, GameData data)
    {
        EnsureSparksState(character, data);
        Conditions.EnsureConditionState(character);
        if (useId == data["sparks"].GetProperty("burn").GetProperty("id").GetString())
            throw new ArgumentException("burn_spark is not a spend use; call BurnSparksToSurvive");
        var use = GameData.ById(data["sparks"].GetProperty("uses"), useId, "sparks use");
        var cost = JsonHelpers.IntOr(use, "cost", JsonHelpers.IntOr(data["sparks"], "spend_cost", 1));
        if (character.SparksCurrent < cost)
        {
            return new SparksSpendResult(false, "no_sparks", useId, null, character.SparksCurrent, character.SparksMax,
                0, null, character.Wounds, 0, false, false, [], character.Fatigue);
        }
        character.SparksCurrent -= cost;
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
                throw new ArgumentException($"unknown sparks effect: '{effect}'");
        }
        return new SparksSpendResult(true, null, useId, effect, character.SparksCurrent, character.SparksMax,
            healed, healRoll, character.Wounds, bonusDos, reroll, autoWin, cleared, character.Fatigue);
    }

    public static SparksBurnResult BurnSparksToSurvive(MemberSnapshot character, GameData? data = null)
    {
        EnsureSparksState(character, data);
        Conditions.EnsureConditionState(character);
        JsonElement burn = default;
        var hasBurn = data is not null && data["sparks"].TryGetProperty("burn", out burn);
        if (character.SparksMax <= 0)
        {
            return new SparksBurnResult(false, "no_sparks_max", character.SparksMax, character.SparksCurrent,
                character.Wounds, character.CriticalDamage, [], false, character.Dead);
        }
        character.SparksMax -= 1;
        character.SparksCurrent = Math.Min(character.SparksCurrent, character.SparksMax);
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
        return new SparksBurnResult(true, null, character.SparksMax, character.SparksCurrent, character.Wounds,
            character.CriticalDamage, cleared, true, character.Dead);
    }

    public static (int SparksMax, int SparksCurrent) RefreshSparks(MemberSnapshot character, GameData? data = null)
    {
        EnsureSparksState(character, data);
        character.SparksCurrent = character.SparksMax;
        return (character.SparksMax, character.SparksCurrent);
    }
}

using System.Text.Json;
using System.Text.RegularExpressions;

namespace VesperInquest.Core;

public static partial class TacticalLoop
{
    /// <summary>Hit location for a separate d10 location roll, from the
    /// data/combat.json hit_locations chart (1..10, covering all six locations).</summary>
    public static string HitLocation(int roll)
    {
        Require(roll is >= 1 and <= 10, "invalid_roll", "hit location roll must be 1..10");
        try
        {
            foreach (var band in CombatCatalog().HitLocations)
            {
                if (band.Min <= roll && roll <= band.Max)
                    return string.IsNullOrEmpty(band.Location) ? "body" : band.Location;
            }
        }
        catch (IOException)
        {
        }
        foreach (var (min, max, location) in DefaultHitLocations)
            if (min <= roll && roll <= max)
                return location;
        return "body";
    }

    /// <summary>Steps a rolled hit location along the ordered chart
    /// (head, right_arm, left_arm, body, right_leg, left_leg) toward
    /// <paramref name="chosenLocation"/> by up to <paramref name="steps"/> steps.
    /// Never overshoots: a location already at the chosen one stays there.
    /// Unknown locations and non-positive step counts leave the roll unchanged.</summary>
    public static string ShiftHitLocation(string rolledLocation, string chosenLocation, int steps = 1)
    {
        var rolledIndex = Array.IndexOf(HitLocations, rolledLocation);
        var chosenIndex = Array.IndexOf(HitLocations, chosenLocation);
        if (rolledIndex < 0 || chosenIndex < 0 || steps <= 0) return rolledLocation;
        var move = Math.Sign(chosenIndex - rolledIndex) * Math.Min(steps, Math.Abs(chosenIndex - rolledIndex));
        return HitLocations[rolledIndex + move];
    }

    public static Dictionary<string, int> UniformLocationArmour(int rating) =>
        HitLocations.ToDictionary(location => location, _ => rating, StringComparer.Ordinal);

    public static FiringModeRules FiringModeConfig(string mode)
    {
        var key = string.IsNullOrWhiteSpace(mode) ? "single" : mode.ToLowerInvariant();
        var fallback = DefaultFiringModes.GetValueOrDefault(key) ?? DefaultFiringModes["single"];
        var merged = new FiringModeRules(fallback["modifier"], fallback["margin_per_extra_hit"], fallback["jam_threshold"]);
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

    public static LoopCombatant? CurrentCombatant(TacticalEncounterState state)
    {
        if (state.InitiativeOrder.Count == 0) return null;
        if (state.TurnIndex < 0 || state.TurnIndex >= state.InitiativeOrder.Count) return null;
        return state.Combatants[state.InitiativeOrder[state.TurnIndex]];
    }

    private static List<LoopCombatant> Living(TacticalEncounterState state, bool player, TurnOrderCatalog catalog)
    {
        return state.Combatants.Values
            .Where(c => c.Alive && (c.Wounds > 0 || c.Conditions.Contains("last_wick_standing")) && IsPlayerFaction(c.Faction, catalog) == player)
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
        if (!combatant.Alive || (combatant.Wounds <= 0 && !combatant.Conditions.Contains("last_wick_standing"))) return false;
        foreach (var conditionId in combatant.Conditions)
        {
            if (!catalog.Rules.TryCondition(conditionId, out var rules)) continue;
            if (rules.SkipTurn || !rules.CanAct)
                return false;
        }
        return true;
    }

    public static bool CanMove(LoopCombatant combatant, TurnOrderCatalog catalog)
    {
        if (!CanAct(combatant, catalog)) return false;
        foreach (var conditionId in combatant.Conditions)
        {
            if (catalog.Rules.TryCondition(conditionId, out var rules) && !rules.CanMove)
                return false;
        }
        return true;
    }

    static void DropLastWick(TacticalEncounterState state, LoopCombatant combatant)
    {
        if (!combatant.Conditions.Remove("last_wick_standing")) return;
        RefreshLife(state, combatant);
    }

    internal static void RefreshLife(TacticalEncounterState state, LoopCombatant combatant)
    {
        combatant.Dead = combatant.Dead || combatant.CriticalDamage >= combatant.MaxCriticalDamage;
        if (combatant.Wounds <= 0 && !combatant.Conditions.Contains("downed"))
        {
            combatant.Conditions.Add("downed");
            combatant.Conditions.Sort(StringComparer.Ordinal);
        }
        if (combatant.Wounds > 0)
            combatant.Conditions.Remove("downed");
        combatant.Alive = !combatant.Dead && (combatant.Wounds > 0 || combatant.Conditions.Contains("last_wick_standing"));
        if (state.Board.Units.TryGetValue(combatant.Id, out var unit))
        {
            unit.Alive = !combatant.Dead;
            unit.Fighting = combatant.Alive;
        }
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
        if (combatant.Wounds <= 0
            && TalentRules.CombatEffectFlag(combatant.Talents, "survive_on_zero_wounds")
            && !combatant.Conditions.Contains("last_wick_spent"))
        {
            combatant.Wounds = 0;
            combatant.Conditions.Add("last_wick_spent");
            combatant.Conditions.Add("last_wick_standing");
        }
        var gained = Math.Min(excess, Math.Max(combatant.MaxCriticalDamage - combatant.CriticalDamage, 0));
        combatant.CriticalDamage += gained;
        if (combatant.CriticalDamage >= combatant.MaxCriticalDamage
            && !combatant.WarrantRefused
            && TalentRules.CombatEffectFlag(combatant.Talents, "critical_survive"))
        {
            var rng = new TurnOrderRng(state.RngState, catalog);
            var roll = rng.D100();
            state.RngState = rng.State;
            combatant.WarrantRefused = true;
            if (ResolveTest(roll, combatant.Tgh))
                combatant.CriticalDamage = Math.Max(0, combatant.MaxCriticalDamage - 1);
        }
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
        if (effects.StunnedRounds > 0)
        {
            var resist = TalentRules.CombatEffectInt(combatant.Talents, "stun_resist_bonus");
            var rounds = resist >= 10 ? Math.Max(0, effects.StunnedRounds - 1) : effects.StunnedRounds;
            if (rounds > 0) AddCondition(combatant, "stunned", catalog, rounds);
        }
        if (effects.Bleeding) AddCondition(combatant, "bleeding", catalog);
        if (effects.Fatigue > 0)
        {
            combatant.Fatigue += effects.Fatigue;
            SyncFatigue(combatant, catalog);
        }
        if (effects.Prone)
            AddCondition(combatant, "prone", catalog);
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
        if (!string.IsNullOrEmpty(recorded.Rider))
            AddCondition(combatant, recorded.Rider, catalog);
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
}

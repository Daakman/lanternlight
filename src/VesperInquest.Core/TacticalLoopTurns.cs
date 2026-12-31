using System.Text.Json;
using System.Text.RegularExpressions;

namespace VesperInquest.Core;

public static partial class TacticalLoop
{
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

    private static void TickConditions(TacticalEncounterState state, LoopCombatant combatant, TurnOrderRng rng, TurnOrderCatalog catalog, bool skipDamage = false)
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
            if (skipDamage && combatant.CarriedDamageConditions.Contains(conditionId) && tick is "damage" or "damage_die")
            {
                remaining.Add(conditionId);
                continue;
            }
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
            if (!combatant!.Alive)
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
            TickConditions(state, combatant, rng, data, skipDamage: combatant.CarriedDamageConditions.Count > 0);
        combatant.CarriedDamageConditions.Clear();
        combatant.OpeningTurnDone = true;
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
                foreach (var combatant in state.Combatants.Values)
                {
                    combatant.Delayed = false;
                    combatant.MovedThisRound = false;
                    combatant.ExtraDodgeUsed = false;
                    DropLastWick(state, combatant);
                }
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
            foreach (var combatant in state.Combatants.Values)
            {
                combatant.MovedThisRound = false;
                combatant.ExtraDodgeUsed = false;
                DropLastWick(state, combatant);
            }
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
}

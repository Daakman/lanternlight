using System.Text.Json;

namespace VesperInquest.Core;

public static partial class TacticalLoop
{
    static bool ShotBlocked(LoopCombatant combatant) =>
        combatant.WeaponRange > 1 && (combatant.Jammed || combatant.WeaponSpent);

    static void PrepareAiShot(LoopCombatant combatant, Func<string, int?, int?, string?, ActionResult?> act)
    {
        if (combatant.WeaponRange <= 1 || combatant.HalfActionsLeft < 1) return;
        if (combatant.Jammed) act("clear_jam", null, null, null);
        if (combatant.WeaponSpent && combatant.HalfActionsLeft >= 1) act("reload", null, null, null);
    }

    static TacticalLoopException WrapGrid(TacticalGridException ex) => new(ex.Code, ex.Message);

    static PathResult RequireReachableMove(
        TacticalEncounterState state, LoopCombatant combatant, int destX, int destY, int mp,
        TurnOrderCatalog catalog, JsonElement grid)
    {
        Require(CanMove(combatant, catalog), "cannot_move", $"{combatant.Id} cannot move");
        var unit = state.Board.GetUnit(combatant.Id);
        Require(unit.X != destX || unit.Y != destY, "same_tile", $"{combatant.Id} is already on ({destX}, {destY})");
        PathResult path;
        try { path = TacticalGrid.FindPath(state.Board, combatant.Id, destX, destY, grid); }
        catch (TacticalGridException ex) { throw WrapGrid(ex); }
        Require(path.Ok, path.Reason ?? "no_path", $"{combatant.Id} cannot reach ({destX}, {destY})");
        Require(path.Cost <= mp, "insufficient_mp",
            $"{combatant.Id} needs {path.Cost} MP and has {mp}");
        return path;
    }

    static bool IsEngagedWithLivingFoe(TacticalEncounterState state, LoopCombatant combatant, TurnOrderCatalog catalog)
    {
        var unit = state.Board.GetUnit(combatant.Id);
        foreach (var other in state.Combatants.Values)
        {
            if (!other.Alive || other.Wounds <= 0 || other.Faction == combatant.Faction) continue;
            var otherUnit = state.Board.GetUnit(other.Id);
            if (TacticalGrid.ChebyshevDistance(unit.X, unit.Y, otherUnit.X, otherUnit.Y)
                <= catalog.Rules.Combat.MeleeRange)
                return true;
        }
        return false;
    }

    static void ValidateAttackTarget(
        TacticalEncounterState state, LoopCombatant attacker, string? targetId, TurnOrderCatalog catalog,
        JsonElement grid, string actionId, string fireMode)
    {
        Require(!string.IsNullOrEmpty(targetId), "missing_target", $"{actionId} needs target_id");
        Require(state.Combatants.TryGetValue(targetId!, out var defender), "unknown_unit", $"unknown target {targetId}");
        Require(!defender!.Dead, "unknown_unit", $"unknown target {targetId}");
        Require(attacker.Faction != defender.Faction, "friendly_fire", $"{attacker.Id} cannot attack ally {defender.Id}");
        var origin = state.Board.GetUnit(attacker.Id);
        var dest = state.Board.GetUnit(defender.Id);
        var distance = TacticalGrid.ChebyshevDistance(origin.X, origin.Y, dest.X, dest.Y);
        var meleeRange = catalog.Rules.Combat.MeleeRange;
        var useMelee = actionId == "standard_attack" && distance <= meleeRange;
        if (useMelee)
        {
            var context = TacticalGrid.EvaluateMeleeEngagement(state.Board, attacker.Id, defender.Id, grid);
            Require(context.Ok, context.Reason ?? "not_adjacent", $"{attacker.Id} cannot melee {defender.Id}");
            return;
        }
        Require(attacker.WeaponRange > 1, "out_of_range", $"{defender.Id} is beyond {attacker.Id} weapon range");
        Require(!attacker.Jammed, "weapon_jammed", $"{attacker.Id} must clear a jam before firing again");
        Require(!attacker.WeaponSpent, "weapon_spent", $"{attacker.Id} must reload before firing again");
        if (fireMode != "single")
        {
            Require(distance > meleeRange, "burst_requires_ranged", $"{attacker.Id} cannot burst while engaged in melee");
            var rof = WeaponRof(attacker, fireMode);
            Require(rof > 0, "fire_mode_unavailable", $"{attacker.Id} cannot use firing mode {fireMode}");
        }
        if (attacker.WeaponClip > 0)
            Require(attacker.Ammo > 0, "weapon_spent", $"{attacker.Id} must reload before firing again");
        Require(distance <= attacker.WeaponRange, "out_of_range", $"{defender.Id} is beyond {attacker.Id} weapon range");
        var shot = TacticalGrid.EvaluateRangedShot(state.Board, attacker.Id, defender.Id, grid);
        Require(shot.Ok, shot.Reason ?? "no_los", $"{attacker.Id} cannot shoot {defender.Id}");
    }

    static void ValidateActionPreconditions(
        TacticalEncounterState state, LoopCombatant combatant, string actionId, TurnOrderActionRules action,
        TurnOrderCatalog catalog, JsonElement grid, int? destX, int? destY, string? targetId)
    {
        if (actionId is "half_move" or "full_move" or "disengage")
        {
            Require(destX is not null && destY is not null, "missing_destination", $"{actionId} needs dest_x and dest_y");
            if (actionId == "disengage")
                Require(IsEngagedWithLivingFoe(state, combatant, catalog), "not_engaged", $"{combatant.Id} is not engaged");
            var multiplier = actionId == "full_move" ? catalog.Rules.Movement.FullMoveMultiplier : 1;
            var mp = HalfMovePoints(combatant, catalog) * multiplier;
            RequireReachableMove(state, combatant, destX!.Value, destY!.Value, mp, catalog, grid);
            return;
        }
        if (actionId is "standard_attack" or "semi_burst" or "full_burst")
        {
            var fireMode = actionId == "standard_attack"
                ? "single"
                : action.FireMode ?? (actionId == "semi_burst" ? "semi" : "full");
            ValidateAttackTarget(state, combatant, targetId, catalog, grid, actionId, fireMode);
            return;
        }
        if (actionId == "charge")
        {
            Require(!string.IsNullOrEmpty(targetId), "missing_target", "charge needs target_id");
            Require(destX is not null && destY is not null, "missing_destination", "charge needs dest_x and dest_y");
            Require(state.Combatants.TryGetValue(targetId!, out var target) && !target.Dead, "unknown_unit", $"unknown target {targetId}");
            Require(combatant.Faction != target!.Faction, "friendly_fire", $"{combatant.Id} cannot charge ally {target.Id}");
            var targetUnit = state.Board.GetUnit(targetId!);
            Require(TacticalGrid.ChebyshevDistance(destX!.Value, destY!.Value, targetUnit.X, targetUnit.Y)
                == catalog.Rules.Combat.MeleeRange,
                "invalid_charge", "charge destination must be adjacent to the target");
            var mp = HalfMovePoints(combatant, catalog) * catalog.Rules.Movement.ChargeMultiplier;
            RequireReachableMove(state, combatant, destX.Value, destY.Value, mp, catalog, grid);
            return;
        }
        if (actionId == "reload")
        {
            Require(combatant.WeaponRange > 1, "cannot_reload", $"{combatant.Id} has no magazine to reload");
            return;
        }
        if (actionId == "clear_jam")
        {
            Require(combatant.WeaponRange > 1, "cannot_clear_jam", $"{combatant.Id} has no ranged weapon to clear");
            Require(combatant.Jammed, "not_jammed", $"{combatant.Id} weapon is not jammed");
            return;
        }
        if (actionId == "use_power")
        {
            Require(!string.IsNullOrEmpty(targetId), "missing_target", "use_power needs target_id");
            Require(state.Combatants.TryGetValue(targetId!, out var target) && !target.Dead, "unknown_unit", $"unknown target {targetId}");
            Require(combatant.Faction != target!.Faction, "friendly_fire", $"{combatant.Id} cannot target ally {target.Id}");
        }
    }

    private static MoveActionResult DoMove(
        TacticalEncounterState state, LoopCombatant combatant, int destX, int destY, int mp,
        TurnOrderCatalog catalog, JsonElement grid, TurnOrderRng rng, TurnOrderActionRules action)
    {
        Require(CanMove(combatant, catalog), "cannot_move", $"{combatant.Id} cannot move");
        var unit = state.Board.GetUnit(combatant.Id);
        unit.MovementPoints = mp;
        RequireReachableMove(state, combatant, destX, destY, mp, catalog, grid);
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
        combatant.MovedThisRound = true;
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
        ValidateActionPreconditions(state, combatant, actionId, action, data, grid, destX, destY, targetId);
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
            var fireMode = actionId == "standard_attack"
                ? "single"
                : action.FireMode ?? (actionId == "semi_burst" ? "semi" : "full");
            result.Shot = ResolveAttack(state, combatant.Id, targetId!, rng, data, grid, reaction: reaction, fireMode: fireMode);
            result.Ok = result.Shot.Ok;
        }
        else if (actionId == "charge")
        {
            state.Combatants.TryGetValue(targetId!, out var target);
            var mp = HalfMovePoints(combatant, data) * data.Rules.Movement.ChargeMultiplier;
            ApplyMove(DoMove(state, combatant, destX!.Value, destY!.Value, mp, data, grid, rng, action));
            if (combatant.Alive && target is { Dead: false })
                result.Attack = ResolveAttack(state, combatant.Id, targetId!, rng, data, grid, melee: true, meleeBonus: action.MeleeBonus ?? 0, reaction: reaction);
        }
        else if (actionId == "defensive_stance")
        {
            combatant.DefensiveStance = true;
            result.DefensiveStance = true;
        }
        else if (actionId == "reload")
        {
            ReadyWeapon(combatant);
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
            combatant.Jammed = false;
            result.Jammed = false;
            Log(state, new Dictionary<string, object?> { ["type"] = "clear_jam", ["unit_id"] = combatant.Id, ["jammed"] = false });
        }
        else if (actionId == "use_power")
        {
            state.Combatants.TryGetValue(targetId!, out var target);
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
}

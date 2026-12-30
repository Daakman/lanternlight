using System.Text.Json;
using System.Text.RegularExpressions;

namespace Lanternfall.Core;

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

    private static MoveActionResult DoMove(
        TacticalEncounterState state, LoopCombatant combatant, int destX, int destY, int mp,
        TurnOrderCatalog catalog, JsonElement grid, TurnOrderRng rng, TurnOrderActionRules action)
    {
        Require(CanMove(combatant, catalog), "cannot_move", $"{combatant.Id} cannot move");
        var unit = state.Board.GetUnit(combatant.Id);
        unit.MovementPoints = mp;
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
        if (actionId is "standard_attack" or "semi_burst" or "full_burst" && !string.IsNullOrEmpty(targetId) && state.Combatants.ContainsKey(targetId))
        {
            var origin = state.Board.GetUnit(combatant.Id);
            var dest = state.Board.GetUnit(targetId);
            var distance = TacticalGrid.ChebyshevDistance(origin.X, origin.Y, dest.X, dest.Y);
            var rangedShot = actionId != "standard_attack" || distance > data.Rules.Combat.MeleeRange;
            if (rangedShot)
            {
                ReadyWeapon(combatant);
                Require(!combatant.Jammed, "weapon_jammed", $"{combatant.Id} must clear a jam before firing again");
            }
        }
        if (actionId == "reload")
            Require(combatant.WeaponRange > 1, "cannot_reload", $"{combatant.Id} has no magazine to reload");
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
            Require(destX is not null && destY is not null, "missing_destination", $"{actionId} needs dest_x and dest_y");
            if (actionId == "disengage")
            {
                var engaged = false;
                var unit = state.Board.GetUnit(combatant.Id);
                foreach (var other in state.Combatants.Values)
                {
                    if (!other.Alive || other.Faction == combatant.Faction) continue;
                    var otherUnit = state.Board.GetUnit(other.Id);
                    if (TacticalGrid.ChebyshevDistance(unit.X, unit.Y, otherUnit.X, otherUnit.Y)
                        <= data.Rules.Combat.MeleeRange)
                    {
                        engaged = true;
                        break;
                    }
                }
                Require(engaged, "not_engaged", $"{combatant.Id} is not engaged");
            }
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
            Require(!string.IsNullOrEmpty(targetId), "missing_target", $"{actionId} needs target_id");
            Require(state.Combatants.ContainsKey(targetId!), "unknown_unit", $"unknown target {targetId}");
            var fireMode = actionId == "standard_attack"
                ? "single"
                : action.FireMode ?? (actionId == "semi_burst" ? "semi" : "full");
            result.Shot = ResolveAttack(state, combatant.Id, targetId!, rng, data, grid, reaction: reaction, fireMode: fireMode);
            result.Ok = result.Shot.Ok;
        }
        else if (actionId == "charge")
        {
            Require(!string.IsNullOrEmpty(targetId), "missing_target", "charge needs target_id");
            Require(destX is not null && destY is not null, "missing_destination", "charge needs dest_x and dest_y");
            Require(state.Combatants.TryGetValue(targetId!, out var target) && target.Alive, "unknown_unit", $"unknown target {targetId}");
            var targetUnit = state.Board.GetUnit(targetId!);
            Require(TacticalGrid.ChebyshevDistance(destX!.Value, destY!.Value, targetUnit.X, targetUnit.Y)
                == data.Rules.Combat.MeleeRange,
                "invalid_charge", "charge destination must be adjacent to the target");
            var mp = HalfMovePoints(combatant, data) * data.Rules.Movement.ChargeMultiplier;
            ApplyMove(DoMove(state, combatant, destX.Value, destY.Value, mp, data, grid, rng, action));
            if (combatant.Alive && target!.Alive)
                result.Attack = ResolveAttack(state, combatant.Id, targetId!, rng, data, grid, melee: true, wsBonus: action.WsBonus ?? 0, reaction: reaction);
        }
        else if (actionId == "defensive_stance")
        {
            combatant.DefensiveStance = true;
            result.DefensiveStance = true;
        }
        else if (actionId == "reload")
        {
            ReadyWeapon(combatant);
            Require(combatant.WeaponRange > 1, "cannot_reload", $"{combatant.Id} has no magazine to reload");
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
            Require(combatant.WeaponRange > 1, "cannot_clear_jam", $"{combatant.Id} has no ranged weapon to clear");
            Require(combatant.Jammed, "not_jammed", $"{combatant.Id} weapon is not jammed");
            combatant.Jammed = false;
            result.Jammed = false;
            Log(state, new Dictionary<string, object?> { ["type"] = "clear_jam", ["unit_id"] = combatant.Id, ["jammed"] = false });
        }
        else if (actionId == "use_power")
        {
            Require(!string.IsNullOrEmpty(targetId), "missing_target", "use_power needs target_id");
            Require(state.Combatants.TryGetValue(targetId!, out var target) && !target.Dead, "unknown_unit", $"unknown target {targetId}");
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

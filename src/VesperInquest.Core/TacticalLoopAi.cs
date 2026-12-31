using System.Text.Json;
using System.Text.RegularExpressions;

namespace VesperInquest.Core;

public static partial class TacticalLoop
{
    private static string DistanceBand(int distance, TurnOrderCatalog catalog)
    {
        foreach (var bandId in new[] { "engaged", "short", "medium", "long" })
        {
            if (!catalog.Rules.Ai.DistanceBands.TryGetValue(bandId, out var band)) continue;
            if (band.Min <= distance && distance <= band.Max)
                return bandId;
        }
        return "long";
    }

    private static string MapAiRole(string role, TurnOrderCatalog catalog)
    {
        if (!string.IsNullOrEmpty(role) && catalog.Rules.Ai.BestiaryRoleMap.TryGetValue(role, out var mapped))
            return string.IsNullOrEmpty(mapped) ? "bruiser" : mapped;
        if (RequiredAiRoles.Contains(role)) return role;
        return "bruiser";
    }

    private static LoopCombatant? NearestEnemy(TacticalEncounterState state, LoopCombatant combatant)
    {
        var unit = state.Board.GetUnit(combatant.Id);
        LoopCombatant? best = null;
        var bestDist = int.MaxValue;
        foreach (var other in state.Combatants.Values.OrderBy(c => c.Id, StringComparer.Ordinal))
        {
            if (!other.Alive || other.Faction == combatant.Faction) continue;
            var otherUnit = state.Board.GetUnit(other.Id);
            var dist = TacticalGrid.ChebyshevDistance(unit.X, unit.Y, otherUnit.X, otherUnit.Y);
            if (best is null || dist < bestDist || (dist == bestDist && string.CompareOrdinal(other.Id, best.Id) < 0))
            {
                best = other;
                bestDist = dist;
            }
        }
        return best;
    }

    private static LoopCombatant? NearestReachableFoe(
        TacticalEncounterState state, LoopCombatant combatant, JsonElement grid)
    {
        var unit = state.Board.GetUnit(combatant.Id);
        LoopCombatant? best = null;
        var bestDist = int.MaxValue;
        foreach (var other in state.Combatants.Values.OrderBy(c => c.Id, StringComparer.Ordinal))
        {
            if (!other.Alive || other.Wounds <= 0 || other.Faction == combatant.Faction) continue;
            var otherUnit = state.Board.GetUnit(other.Id);
            var dist = TacticalGrid.ChebyshevDistance(unit.X, unit.Y, otherUnit.X, otherUnit.Y);
            if (dist > 1)
            {
                var step = BestStepToward(state, combatant, otherUnit.X, otherUnit.Y, grid);
                if (step is null) continue;
            }
            if (best is null || dist < bestDist || (dist == bestDist && string.CompareOrdinal(other.Id, best.Id) < 0))
            {
                best = other;
                bestDist = dist;
            }
        }
        return best ?? NearestEnemy(state, combatant);
    }

    private static string ChooseIntent(TacticalEncounterState state, LoopCombatant combatant, LoopCombatant? enemy, TurnOrderCatalog catalog, BestiaryCatalog? bestiary = null)
    {
        if (enemy is null) return catalog.Rules.Ai.FallbackIntent;
        var unit = state.Board.GetUnit(combatant.Id);
        var enemyUnit = state.Board.GetUnit(enemy.Id);
        var distance = TacticalGrid.ChebyshevDistance(unit.X, unit.Y, enemyUnit.X, enemyUnit.Y);
        var band = DistanceBand(distance, catalog);
        var alliesAlive = state.Combatants.Values.Count(other => other.Alive && other.Faction == combatant.Faction && other.Id != combatant.Id);
        if (!string.IsNullOrEmpty(combatant.TemplateId))
        {
            try
            {
                bestiary ??= Bestiary.LoadBestiary(Path.Combine(ResolveCombatDataDir(null), "bestiary.json"));
                var template = Bestiary.GetAdversary(combatant.TemplateId, bestiary);
                var instance = Bestiary.SpawnAdversary(template, combatant.Id);
                instance.CurrentWounds = combatant.Wounds;
                instance.MaxWounds = combatant.WoundsMax;
                return Bestiary.ChooseTacticalIntent(instance, band, alliesAlive, bestiary);
            }
            catch (BestiaryException)
            {
            }
        }
        var health = combatant.WoundsMax <= 0 ? 0 : (combatant.Wounds * 100) / combatant.WoundsMax;
        if (health <= catalog.Rules.Ai.LowHealthPercent)
            return catalog.Rules.Ai.FallbackIntent;
        var role = MapAiRole(combatant.AiRole, catalog);
        return catalog.Rules.Ai.Intents[role][band];
    }

    private static (int X, int Y)? BestStepToward(TacticalEncounterState state, LoopCombatant combatant, int targetX, int targetY, JsonElement grid, bool maximize = false)
    {
        if (!combatant.Alive || combatant.Wounds <= 0) return null;
        var tiles = TacticalGrid.ReachableTiles(state.Board, combatant.Id, grid);
        var unit = state.Board.GetUnit(combatant.Id);
        (int X, int Y)? best = null;
        (int Dist, int Y, int X)? bestKey = null;
        foreach (var tile in tiles)
        {
            if (tile.X == unit.X && tile.Y == unit.Y) continue;
            var dist = TacticalGrid.ChebyshevDistance(tile.X, tile.Y, targetX, targetY);
            var key = (maximize ? -dist : dist, tile.Y, tile.X);
            if (bestKey is null || key.CompareTo(bestKey.Value) < 0)
            {
                bestKey = key;
                best = (tile.X, tile.Y);
            }
        }
        return best;
    }

    private static (int X, int Y)? BestCoverTile(TacticalEncounterState state, LoopCombatant combatant, JsonElement grid, TurnOrderCatalog catalog)
    {
        if (!combatant.Alive || combatant.Wounds <= 0) return null;
        var tiles = TacticalGrid.ReachableTiles(state.Board, combatant.Id, grid);
        var preferred = catalog.Rules.Ai.PreferCoverTerrain.ToHashSet(StringComparer.Ordinal);
        var unit = state.Board.GetUnit(combatant.Id);
        var candidates = new List<(int Y, int X, ReachableTile Tile)>();
        foreach (var tile in tiles)
        {
            var terrain = state.Board.Tiles[tile.Y][tile.X];
            if (preferred.Contains(terrain)) candidates.Add((tile.Y, tile.X, tile));
        }
        if (candidates.Count == 0) return null;
        candidates.Sort();
        var pick = candidates[0].Tile;
        if (pick.X == unit.X && pick.Y == unit.Y) return null;
        return (pick.X, pick.Y);
    }

    private static (int X, int Y)? AdjacentDestination(TacticalEncounterState state, LoopCombatant combatant, LoopCombatant enemy, JsonElement grid)
    {
        if (!combatant.Alive || combatant.Wounds <= 0) return null;
        var enemyUnit = state.Board.GetUnit(enemy.Id);
        var tiles = TacticalGrid.ReachableTiles(state.Board, combatant.Id, grid);
        var options = new List<(int Y, int X)>();
        foreach (var tile in tiles)
        {
            if (TacticalGrid.ChebyshevDistance(tile.X, tile.Y, enemyUnit.X, enemyUnit.Y) != 1) continue;
            var occupant = state.Board.UnitAt(tile.X, tile.Y);
            if (occupant is null || occupant.Id == combatant.Id)
                options.Add((tile.Y, tile.X));
        }
        if (options.Count == 0) return null;
        options.Sort();
        return (options[0].X, options[0].Y);
    }

    public static AiTurnResult RunAiTurn(TacticalEncounterState state, TurnOrderCatalog? catalog = null, JsonElement? gridCatalog = null, BestiaryCatalog? bestiary = null)
    {
        var data = Catalog(catalog);
        var grid = gridCatalog ?? BoundMaps();
        Require(state.Status == "active", "encounter_over", $"encounter status is {state.Status}");
        AdvanceIfCurrentDown(state, data, grid);
        if (state.Status != "active")
            return new AiTurnResult { Ok = true, Skipped = true, Status = state.Status };
        if (!state.TurnBegun)
        {
            var begun = BeginTurn(state, data, grid);
            if (begun.Begin?.Skipped is true || state.Status != "active")
                return new AiTurnResult { Ok = true, Skipped = true, Status = state.Status };
        }
        var combatant = CurrentCombatant(state);
        Require(combatant is not null, "no_actor", "no current combatant");
        if (!combatant!.Alive || combatant.Wounds <= 0)
        {
            AdvanceIfCurrentDown(state, data, grid);
            return new AiTurnResult { Ok = true, Skipped = true, Status = state.Status };
        }
        Require(!IsPlayerFaction(combatant.Faction, data), "not_ai", $"{combatant.Id} is player-controlled");
        var actions = new List<AiActionRecord>();
        var enemy = NearestEnemy(state, combatant);
        var intent = ChooseIntent(state, combatant, enemy, data, bestiary);
        var role = MapAiRole(combatant.AiRole, data);

        ActionResult? Act(string actionId, int? destX = null, int? destY = null, string? targetId = null)
        {
            if (state.Status != "active" || state.PendingReaction is not null) return null;
            var current = CurrentCombatant(state);
            if (current is null || current.Id != combatant.Id) return null;
            if (combatant.HalfActionsLeft <= 0 && actionId != "end_turn") return null;
            try
            {
                var outcome = ExecuteAction(state, actionId, data, grid, destX, destY, targetId);
                var detail = new Dictionary<string, object?>();
                if (outcome.Shot is not null)
                {
                    detail["hit"] = outcome.Shot.Hit;
                    detail["damage_dealt"] = outcome.Shot.DamageDealt;
                }
                else if (outcome.Hit is not null)
                {
                    detail["hit"] = outcome.Hit;
                    if (outcome.DamageDealt is not null) detail["damage_dealt"] = outcome.DamageDealt;
                }
                if (outcome.X is not null) detail["x"] = outcome.X;
                if (outcome.Y is not null) detail["y"] = outcome.Y;
                if (outcome.Moved is not null) detail["moved"] = outcome.Moved;
                if (outcome.AimBonus is not null) detail["aim_bonus"] = outcome.AimBonus;
                if (outcome.TargetId is not null) detail["target_id"] = outcome.TargetId;
                actions.Add(new AiActionRecord { ActionId = actionId, Ok = outcome.Ok, Detail = detail });
                return outcome;
            }
            catch (TacticalLoopException ex)
            {
                actions.Add(new AiActionRecord { ActionId = actionId, Ok = false, Reason = ex.Code });
                return null;
            }
        }

        if (combatant.Jammed && combatant.WeaponRange > 1 && combatant.HalfActionsLeft >= 1)
            PrepareAiShot(combatant, Act);

        if (intent == "fallback_and_regroup" && enemy is not null)
        {
            var cover = BestCoverTile(state, combatant, grid, data);
            if (cover is not null && CanMove(combatant, data))
            {
                state.Board.GetUnit(combatant.Id).MovementPoints = HalfMovePoints(combatant, data);
                Act("half_move", cover.Value.X, cover.Value.Y);
            }
            else if (CanMove(combatant, data))
            {
                var enemyUnit = state.Board.GetUnit(enemy.Id);
                var step = BestStepToward(state, combatant, enemyUnit.X, enemyUnit.Y, grid, maximize: true);
                if (step is not null) Act("half_move", step.Value.X, step.Value.Y);
            }
            if (combatant.HalfActionsLeft >= 2) Act("defensive_stance");
        }
        else if (intent == "channel_unlight" && enemy is not null)
        {
            Act("use_power", targetId: enemy.Id);
            if (combatant.HalfActionsLeft >= 1 && enemy.Alive) Act("use_power", targetId: enemy.Id);
        }
        else if (intent == "hold_and_suppress" && enemy is not null)
        {
            if (combatant.WeaponRange <= 1)
            {
                enemy = NearestReachableFoe(state, combatant, grid) ?? enemy;
                var unit = state.Board.GetUnit(combatant.Id);
                var enemyUnit = state.Board.GetUnit(enemy.Id);
                var distance = TacticalGrid.ChebyshevDistance(unit.X, unit.Y, enemyUnit.X, enemyUnit.Y);
                if (distance > 1 && CanMove(combatant, data))
                {
                    var dest = AdjacentDestination(state, combatant, enemy, grid)
                        ?? BestStepToward(state, combatant, enemyUnit.X, enemyUnit.Y, grid);
                    if (dest is not null)
                    {
                        unit.MovementPoints = HalfMovePoints(combatant, data);
                        Act("half_move", dest.Value.X, dest.Value.Y);
                    }
                }
                if (enemy.Alive && combatant.HalfActionsLeft >= 1)
                {
                    var after = TacticalGrid.ChebyshevDistance(
                        state.Board.GetUnit(combatant.Id).X, state.Board.GetUnit(combatant.Id).Y,
                        state.Board.GetUnit(enemy.Id).X, state.Board.GetUnit(enemy.Id).Y);
                    if (after <= 1)
                        Act("standard_attack", targetId: enemy.Id);
                }
            }
            else
            {
                var cover = BestCoverTile(state, combatant, grid, data);
                var unit = state.Board.GetUnit(combatant.Id);
                var preferred = data.Rules.Ai.PreferCoverTerrain.ToHashSet(StringComparer.Ordinal);
                var onCover = preferred.Contains(state.Board.Tiles[unit.Y][unit.X]);
                if (cover is not null && !onCover && CanMove(combatant, data))
                {
                    unit.MovementPoints = HalfMovePoints(combatant, data);
                    Act("half_move", cover.Value.X, cover.Value.Y);
                }
                else if (combatant.HalfActionsLeft >= 1)
                {
                    Act("aim_half");
                }
                if (enemy.Alive && combatant.HalfActionsLeft >= 1)
                {
                    var distance = TacticalGrid.ChebyshevDistance(
                        state.Board.GetUnit(combatant.Id).X, state.Board.GetUnit(combatant.Id).Y,
                        state.Board.GetUnit(enemy.Id).X, state.Board.GetUnit(enemy.Id).Y);
                    if (distance <= Math.Max(combatant.WeaponRange, 1))
                    {
                        PrepareAiShot(combatant, Act);
                        if (combatant.HalfActionsLeft >= 1 && !ShotBlocked(combatant))
                            Act("standard_attack", targetId: enemy.Id);
                    }
                }
            }
        }
        else if (intent == "flank_or_skirmish" && enemy is not null)
        {
            var unit = state.Board.GetUnit(combatant.Id);
            var enemyUnit = state.Board.GetUnit(enemy.Id);
            var distance = TacticalGrid.ChebyshevDistance(unit.X, unit.Y, enemyUnit.X, enemyUnit.Y);
            if (distance > 1 && CanMove(combatant, data))
            {
                var dest = AdjacentDestination(state, combatant, enemy, grid)
                    ?? BestStepToward(state, combatant, enemyUnit.X, enemyUnit.Y, grid);
                if (dest is not null)
                {
                    unit.MovementPoints = HalfMovePoints(combatant, data);
                    Act("half_move", dest.Value.X, dest.Value.Y);
                }
            }
            if (enemy.Alive && combatant.HalfActionsLeft >= 1)
            {
                PrepareAiShot(combatant, Act);
                if (combatant.HalfActionsLeft >= 1 && !ShotBlocked(combatant))
                    Act("standard_attack", targetId: enemy.Id);
            }
        }
        else if (enemy is not null)
        {
            var unit = state.Board.GetUnit(combatant.Id);
            var enemyUnit = state.Board.GetUnit(enemy.Id);
            var distance = TacticalGrid.ChebyshevDistance(unit.X, unit.Y, enemyUnit.X, enemyUnit.Y);
            if (distance > 1 && CanMove(combatant, data))
            {
                var dest = AdjacentDestination(state, combatant, enemy, grid)
                    ?? BestStepToward(state, combatant, enemyUnit.X, enemyUnit.Y, grid);
                if (dest is not null)
                {
                    if (combatant.HalfActionsLeft >= 2 && role == "bruiser")
                    {
                        unit.MovementPoints = HalfMovePoints(combatant, data) * data.Rules.Movement.FullMoveMultiplier;
                        Act("full_move", dest.Value.X, dest.Value.Y);
                    }
                    else
                    {
                        unit.MovementPoints = HalfMovePoints(combatant, data);
                        Act("half_move", dest.Value.X, dest.Value.Y);
                    }
                }
            }
            if (enemy.Alive && combatant.HalfActionsLeft >= 1)
            {
                PrepareAiShot(combatant, Act);
                if (combatant.HalfActionsLeft >= 1 && !ShotBlocked(combatant))
                    Act("standard_attack", targetId: enemy.Id);
            }
        }

        if (state.PendingReaction is not null)
        {
            return new AiTurnResult
            {
                Ok = true,
                UnitId = combatant.Id,
                Intent = intent,
                Role = role,
                Actions = actions,
                Status = state.Status,
                PendingReaction = true,
            };
        }
        if (state.Status == "active" && CurrentCombatant(state) is { } still && still.Id == combatant.Id)
            Act("end_turn");
        return new AiTurnResult
        {
            Ok = true,
            UnitId = combatant.Id,
            Intent = intent,
            Role = role,
            Actions = actions,
            Status = state.Status,
        };
    }
}

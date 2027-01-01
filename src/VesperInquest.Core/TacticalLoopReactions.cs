using System.Text.Json;
using System.Text.RegularExpressions;

namespace VesperInquest.Core;

public static partial class TacticalLoop
{
    private static ReactionResult? MaybeReact(
        TacticalEncounterState state, LoopCombatant defender, string attackKind, string? requested,
        TurnOrderRng rng, TurnOrderCatalog catalog)
    {
        if (!defender.ReactionAvailable || !defender.Alive) return null;
        var reactionId = requested;
        if (reactionId is null && catalog.Rules.Combat.AiAutoReact
            && !IsPlayerFaction(defender.Faction, catalog))
            reactionId = attackKind == "melee" ? "parry" : "dodge";
        if (string.IsNullOrEmpty(reactionId)) return null;
        Require(catalog.Rules.TryReaction(reactionId, out var rules), "unknown_reaction", $"unknown reaction {reactionId}");
        if (rules.Vs == "melee" && attackKind != "melee") return null;
        if (reactionId == "opportunity_attack") return null;
        var characteristic = rules.Characteristic switch
        {
            "agil" => defender.Agility,
            "mel" => defender.Melee,
            _ => defender.Marksmanship,
        };
        var target = characteristic + rules.Modifier;
        var roll = rng.D100();
        var success = ResolveTest(roll, target);
        if (!success
            && reactionId == "dodge"
            && !defender.ExtraDodgeUsed
            && TalentRules.CombatEffectInt(defender.Talents, "extra_dodge") > 0)
        {
            defender.ExtraDodgeUsed = true;
            roll = rng.D100();
            success = ResolveTest(roll, target);
        }
        defender.ReactionAvailable = false;
        var result = new ReactionResult
        {
            Reaction = reactionId,
            UnitId = defender.Id,
            Roll = roll,
            Target = target,
            Success = success,
        };
        Log(state, new Dictionary<string, object?>
        {
            ["type"] = "reaction",
            ["reaction"] = reactionId,
            ["unit_id"] = defender.Id,
            ["roll"] = roll,
            ["target"] = target,
            ["success"] = success,
        });
        return result;
    }

    static bool ShouldPausePlayerReaction(TacticalEncounterState state, LoopCombatant attacker, LoopCombatant defender,
        string? requested, TurnOrderCatalog catalog) =>
        state.InteractivePlayerReactions
        && requested is null
        && defender.ReactionAvailable
        && defender.Alive
        && IsPlayerFaction(defender.Faction, catalog)
        && !IsPlayerFaction(attacker.Faction, catalog);

    public static AttackResult ResolvePendingReaction(
        TacticalEncounterState state, string choice, TurnOrderCatalog? catalog = null)
    {
        var data = Catalog(catalog);
        Require(state.PendingReaction is not null, "no_pending_reaction", "no reaction is waiting");
        Require(choice is "dodge" or "parry" or "take_hit", "invalid_reaction", "choice must be dodge, parry, or take_hit");
        var pending = state.PendingReaction!;
        var attacker = state.Combatants[pending.AttackerId];
        var defender = state.Combatants[pending.DefenderId];
        if (choice == "parry")
            Require(pending.Kind == "melee", "invalid_reaction", "parry is only available against melee attacks");
        var rng = new TurnOrderRng(state.RngState, data);
        var reaction = choice == "take_hit" ? null : choice;
        var result = FinishAttack(
            state, attacker, defender, rng, data,
            string.IsNullOrEmpty(pending.Kind) ? "melee" : pending.Kind,
            pending.Opportunity,
            true,
            pending.Roll,
            pending.Target,
            pending.CoverAp,
            pending.RangeBand,
            pending.TotalMarksmanshipModifier,
            pending.GangBonus,
            pending.Distance,
            reaction,
            pending.AimBonus,
            string.IsNullOrEmpty(pending.FireMode) ? "single" : pending.FireMode,
            pending.Hits > 0 ? pending.Hits : 1,
            pending.AmmoSpent,
            false,
            pending.DegreesOfSuccess,
            pending.AimedLocation);
        state.RngState = rng.State;
        state.PendingReaction = null;
        result.Choice = choice;
        var advanced = AdvanceIfCurrentDown(state, data);
        if (advanced is not null) result.Advance = advanced;
        return result;
    }

    private static List<AttackResult> ResolveOpportunityAttacks(
        TacticalEncounterState state, string moverId, int destX, int destY,
        TurnOrderRng rng, TurnOrderCatalog catalog, JsonElement grid)
    {
        var trigger = TacticalGrid.DisengageTriggersOpportunityAttack(state.Board, moverId, destX, destY, grid);
        var results = new List<AttackResult>();
        if (!trigger.Triggers) return results;
        foreach (var enemyId in trigger.ThreateningEnemyIds)
        {
            var enemy = state.Combatants[enemyId];
            var mover = state.Combatants[moverId];
            if (!enemy.Alive || !mover.Alive || !enemy.ReactionAvailable) continue;
            if (!CanAct(enemy, catalog)) continue;
            enemy.ReactionAvailable = false;
            var attack = ResolveAttack(state, enemyId, moverId, rng, catalog, grid, melee: true, opportunity: true);
            results.Add(attack);
            if (!mover.Alive) break;
        }
        return results;
    }
}

using VesperInquest.Core;
using static CombatRefactorSupport;

/// <summary>Combat-INV-12 through Combat-INV-18, INV-46 through INV-48, preserved bug B11.</summary>
static class CombatTurnMachineTests
{
    public static List<(string Name, Action Body)> RunAll()
    {
        var tests = new List<(string, Action)>();
        void Test(string name, Action body) => tests.Add((name, body));

        Test("Combat-INV-12 SyncPositions copies x/y/facing and sets Alive from Dead and Wounds; board Alive is !Dead", () =>
        {
            var state = Start([Fighter("acolyte_a", "lanternate", 3, 10), Fighter("knife_a", "opposition", 8, 1)], 7);
            AdvanceTo(state, "acolyte_a");
            var moved = TacticalLoop.ExecuteAction(state, "half_move", Catalog(), Maps(), destX: 3, destY: 9);
            AssertTrue(moved.Ok);
            AssertEq(3, state.Combatants["acolyte_a"].X);
            AssertEq(9, state.Combatants["acolyte_a"].Y);
            AssertEq(state.Board.GetUnit("acolyte_a").X, state.Combatants["acolyte_a"].X);
            AssertEq(state.Board.GetUnit("acolyte_a").Facing, state.Combatants["acolyte_a"].Facing);
            AssertTrue(state.Board.GetUnit("acolyte_a").Alive);
            AssertTrue(state.Board.GetUnit("acolyte_a").Fighting);
        });

        Test("Combat-INV-12 preserved bug B11 Last Wick Alive is cleared by SyncPositions while status still counts Last Wick as living", () =>
        {
            var victim = Fighter("acolyte_a", "lanternate", 3, 10, wounds: 1);
            victim.Talents = ["last_wick"];
            var caster = Fighter("knife_a", "opposition", 8, 1, wp: 99);
            var state = Start([victim, caster], 2);
            AdvanceTo(state, "knife_a");
            var power = TacticalLoop.ExecuteAction(state, "use_power", Catalog(), Maps(), targetId: "acolyte_a");
            AssertTrue(power.Hit ?? false);
            AssertEq(9, power.DamageDealt ?? 0);
            var fallen = state.Combatants["acolyte_a"];
            AssertEq(0, fallen.Wounds);
            AssertTrue(fallen.Conditions.Contains("last_wick_standing"));
            AssertTrue(fallen.Conditions.Contains("last_wick_spent"));
            AssertEq(false, fallen.Alive);
            AssertEq(true, state.Board.GetUnit("acolyte_a").Alive);
            AssertEq(false, state.Board.GetUnit("acolyte_a").Fighting);
            AssertEq("active", state.Status);
        });

        Test("Combat-INV-13 AdvanceIfCurrentDown returns null when a reaction is pending and advances a downed current actor", () =>
        {
            var defender = Fighter("acolyte_a", "lanternate", 4, 10, agility: 10);
            var attacker = Fighter("knife_a", "opposition", 4, 9, agility: 80, melee: 90);
            var pending = Start([defender, attacker], 4);
            pending.InteractivePlayerReactions = true;
            AdvanceTo(pending, "knife_a");
            var ai = TacticalLoop.RunAiTurn(pending, Catalog(), Maps());
            AssertTrue(ai.PendingReaction);
            AssertTrue(pending.PendingReaction is not null);
            AssertTrue(TacticalLoop.AdvanceIfCurrentDown(pending, Catalog(), Maps()) is null);

            var down = Start(
            [
                Fighter("acolyte_a", "lanternate", 3, 10, agility: 50),
                Fighter("acolyte_b", "lanternate", 5, 10, agility: 20),
                Fighter("knife_a", "opposition", 8, 1, agility: 10),
            ], 7);
            AdvanceTo(down, "acolyte_a");
            down.Combatants["acolyte_a"].Wounds = 0;
            down.Combatants["acolyte_a"].Alive = false;
            var advanced = TacticalLoop.AdvanceIfCurrentDown(down, Catalog(), Maps());
            AssertTrue(advanced is not null);
            AssertEq("active", down.Status);
            AssertTrue(TacticalLoop.CurrentCombatant(down)!.Id != "acolyte_a");
            AssertTrue(TacticalLoop.CurrentCombatant(down)!.Wounds > 0);
        });

        Test("Combat-INV-14 NextLivingIndex skips units that fail Alive && Wounds > 0", () =>
        {
            var state = Start(
            [
                Fighter("acolyte_a", "lanternate", 3, 10, agility: 50),
                Fighter("acolyte_b", "lanternate", 5, 10, agility: 20),
                Fighter("knife_a", "opposition", 8, 1, agility: 10),
            ], 7);
            var first = TacticalLoop.CurrentCombatant(state)!.Id;
            state.Combatants[first].Wounds = 0;
            state.Combatants[first].Alive = false;
            var advanced = TacticalLoop.AdvanceIfCurrentDown(state, Catalog(), Maps());
            AssertTrue(advanced is not null);
            var next = TacticalLoop.CurrentCombatant(state)!;
            AssertTrue(next.Alive && next.Wounds > 0, next.Id);
            AssertTrue(next.Id != first);
        });

        Test("Combat-INV-15 half-actions per turn are 2; reload cost is 1 when ReloadActions <= 1 else 2", () =>
        {
            AssertEq(2, Catalog().Rules.ActionEconomy.HalfActionsPerTurn);
            AssertEq(2, Catalog().Rules.ActionEconomy.FullActionHalfCost);
            AssertEq(1, Catalog().Rules.ActionEconomy.ReactionsPerRound);
            var reloadOne = Fighter("r", "lanternate", 3, 10, range: 12);
            reloadOne.ReloadActions = 1;
            AssertEq(1, TacticalLoop.ReloadCost(reloadOne));
            reloadOne.ReloadActions = 0;
            AssertEq(1, TacticalLoop.ReloadCost(reloadOne));
            reloadOne.ReloadActions = 2;
            AssertEq(2, TacticalLoop.ReloadCost(reloadOne));
            var state = Start([Fighter("acolyte_a", "lanternate", 3, 10), Fighter("knife_a", "opposition", 8, 1)], 7);
            AdvanceTo(state, "acolyte_a");
            AssertEq(2, state.Combatants["acolyte_a"].HalfActionsLeft);
            TacticalLoop.ExecuteAction(state, "defensive_stance", Catalog(), Maps());
            AssertEq(0, state.Combatants["acolyte_a"].HalfActionsLeft);
            AssertTrue(state.Combatants["acolyte_a"].DefensiveStance);
        });

        Test("Combat-INV-16 precondition failures happen before spend; a later throw still spent only after spend", () =>
        {
            var state = Start([Fighter("acolyte_a", "lanternate", 3, 10), Fighter("knife_a", "opposition", 8, 1)], 7);
            AdvanceTo(state, "acolyte_a");
            AssertThrowsCode(() => TacticalLoop.ExecuteAction(state, "half_move", Catalog(), Maps()), "missing_destination");
            AssertEq(2, state.Combatants["acolyte_a"].HalfActionsLeft);
            TacticalLoop.ExecuteAction(state, "aim_half", Catalog(), Maps());
            TacticalLoop.ExecuteAction(state, "aim_half", Catalog(), Maps());
            AssertThrowsCode(() => TacticalLoop.ExecuteAction(state, "aim_half", Catalog(), Maps()), "insufficient_actions");
            AssertEq(0, state.Combatants["acolyte_a"].HalfActionsLeft);
        });

        Test("Combat-INV-17 delay and end_turn do not append an action log line; aim_half does", () =>
        {
            var delayState = Start([Fighter("acolyte_a", "lanternate", 3, 10), Fighter("knife_a", "opposition", 8, 1)], 7);
            AdvanceTo(delayState, "acolyte_a");
            var before = delayState.CombatLog.Count;
            var delay = TacticalLoop.ExecuteAction(delayState, "delay", Catalog(), Maps());
            AssertTrue(delay.Delayed ?? false);
            var added = delayState.CombatLog.Skip(before).Select(e => Convert.ToString(e["type"])).ToList();
            AssertTrue(!added.Contains("action"));
            AssertTrue(added.Contains("advance_turn"));

            var aimState = Start([Fighter("acolyte_a", "lanternate", 3, 10), Fighter("knife_a", "opposition", 8, 1)], 7);
            AdvanceTo(aimState, "acolyte_a");
            var aimBefore = aimState.CombatLog.Count;
            TacticalLoop.ExecuteAction(aimState, "aim_half", Catalog(), Maps());
            var action = aimState.CombatLog.Skip(aimBefore).First(e => Convert.ToString(e["type"]) == "action");
            AssertEq("aim_half", Convert.ToString(action["action_id"]));
            AssertEq(true, action["ok"]);
        });

        Test("Combat-INV-18 half_move leaving melee draws an opportunity attack; disengage avoids it", () =>
        {
            var mover = Fighter("acolyte_a", "lanternate", 4, 9, agility: 50);
            var threat = Fighter("knife_a", "opposition", 4, 10, agility: 10, melee: 80);
            var state = Start([mover, threat], 9);
            AdvanceTo(state, "acolyte_a");
            var moved = TacticalLoop.ExecuteAction(state, "half_move", Catalog(), Maps(), destX: 4, destY: 8);
            AssertTrue(moved.Ok);
            AssertTrue(moved.Moved ?? false);
            AssertEq(1, moved.OpportunityAttacks?.Count ?? 0);
            AssertTrue(moved.OpportunityAttacks![0].Opportunity);
            AssertEq(false, moved.OpportunityAttacks[0].PendingReaction);
            AssertEq(false, state.Combatants["knife_a"].ReactionAvailable);
            AssertEq(4, state.Combatants["acolyte_a"].X);
            AssertEq(8, state.Combatants["acolyte_a"].Y);

            var mover2 = Fighter("acolyte_a", "lanternate", 4, 9, agility: 50);
            var threat2 = Fighter("knife_a", "opposition", 4, 10, agility: 10);
            var dis = Start([mover2, threat2], 9);
            AdvanceTo(dis, "acolyte_a");
            var left = TacticalLoop.ExecuteAction(dis, "disengage", Catalog(), Maps(), destX: 4, destY: 8);
            AssertTrue(left.Ok);
            AssertEq(0, left.OpportunityAttacks?.Count ?? 0);
            AssertEq(8, dis.Combatants["acolyte_a"].Y);
        });

        Test("Combat-INV-18 opportunity down sets Ok false, Reason downed_by_opportunity, Moved false", () =>
        {
            var mover = Fighter("acolyte_a", "lanternate", 4, 9, agility: 50, wounds: 1);
            mover.WoundsMax = 12;
            var threat = Fighter("knife_a", "opposition", 4, 10, agility: 10, melee: 99);
            threat.WeaponBonus = 20;
            threat.WeaponDamageSides = 10;
            TacticalEncounterState? found = null;
            ActionResult? result = null;
            for (var seed = 1; seed <= 40; seed++)
            {
                var state = Start(
                [
                    Fighter("acolyte_a", "lanternate", 4, 9, agility: 50, wounds: 1),
                    Fighter("knife_a", "opposition", 4, 10, agility: 10, melee: 99),
                ], seed);
                state.Combatants["knife_a"].WeaponBonus = 20;
                AdvanceTo(state, "acolyte_a");
                var moved = TacticalLoop.ExecuteAction(state, "half_move", Catalog(), Maps(), destX: 4, destY: 8);
                if (moved.Reason == "downed_by_opportunity")
                {
                    found = state;
                    result = moved;
                    break;
                }
            }
            AssertTrue(found is not null && result is not null, "need a seed where opportunity drops the mover");
            AssertEq(false, result!.Ok);
            AssertEq("downed_by_opportunity", result.Reason);
            AssertEq(false, result.Moved ?? true);
            AssertEq(4, found!.Combatants["acolyte_a"].X);
            AssertEq(9, found.Combatants["acolyte_a"].Y);
        });

        Test("Combat-INV-46 opening carried burning is skipped once then the list is cleared", () =>
        {
            var actor = Fighter("acolyte_a", "lanternate", 3, 10);
            actor.Conditions = ["burning"];
            var state = Start([actor, Fighter("knife_a", "opposition", 8, 1)], 8);
            if (TacticalLoop.CurrentCombatant(state)!.Id != "acolyte_a")
                AdvanceTo(state, "acolyte_a");
            AssertEq(12, state.Combatants["acolyte_a"].Wounds);
            AssertTrue(state.Combatants["acolyte_a"].Conditions.Contains("burning"));
            AssertTrue(state.Combatants["acolyte_a"].OpeningTurnDone);
            AssertEq(0, state.Combatants["acolyte_a"].CarriedDamageConditions.Count);
            AssertEq(0, state.CombatLog.Count(e => Convert.ToString(e["type"]) == "condition_tick"
                && Convert.ToString(e["unit_id"]) == "acolyte_a"));
        });

        Test("Combat-INV-47 hazard tick runs on turn start for hazard terrain and uses Encounter RNG", () =>
        {
            var state = Start([Fighter("acolyte_a", "lanternate", 9, 9), Fighter("knife_a", "opposition", 8, 1)], 8);
            var hazard = state.CombatLog.Single(e => Convert.ToString(e["type"]) == "hazard_tick");
            AssertEq("ash_burn", Convert.ToString(hazard["tag"]));
            AssertEq("burning", Convert.ToString(hazard["condition"]));
            AssertEq(3, Convert.ToInt32(hazard["damage"]));
        });

        Test("Combat-INV-48 RetreatEncounter sets retreated, clears TurnBegun, logs retreated, and RefreshStatus leaves it", () =>
        {
            var state = Start([Fighter("acolyte_a", "lanternate", 3, 10), Fighter("knife_a", "opposition", 8, 1)], 3);
            var result = TacticalLoop.RetreatEncounter(state);
            AssertTrue(result.Ok);
            AssertEq("retreated", result.Status);
            AssertEq("retreated", state.Status);
            AssertEq(false, state.TurnBegun);
            AssertEq("retreated", Convert.ToString(state.CombatLog[^1]["type"]));
            AssertEq("retreated", TacticalLoop.RefreshStatus(state, Catalog()));
            AssertThrowsCode(() => TacticalLoop.ExecuteAction(state, "end_turn", Catalog(), Maps()), "encounter_over");
        });

        Test("Combat-INV-13 INV-14 stunned skip_turn advances past the stunned actor", () =>
        {
            var stunned = Fighter("acolyte_a", "lanternate", 3, 10);
            stunned.Conditions = ["stunned"];
            stunned.ConditionRounds["stunned"] = 1;
            var state = Start([stunned, Fighter("knife_a", "opposition", 8, 1)], 7);
            AssertEq("knife_a", TacticalLoop.CurrentCombatant(state)!.Id);
            AssertEq(false, state.Combatants["acolyte_a"].Conditions.Contains("stunned"));
        });

        return tests;
    }
}

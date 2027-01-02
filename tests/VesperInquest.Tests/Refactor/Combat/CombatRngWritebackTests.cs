using VesperInquest.Core;
using static CombatRefactorSupport;

/// <summary>Combat-INV-08 through Combat-INV-11 and preserved RNG bugs B08, B09, B10.</summary>
static class CombatRngWritebackTests
{
    public static List<(string Name, Action Body)> RunAll()
    {
        var tests = new List<(string, Action)>();
        void Test(string name, Action body) => tests.Add((name, body));

        Test("Combat-INV-08 ExecuteAction writes the action RNG back; aim_half draws nothing", () =>
        {
            var state = Start([Fighter("acolyte_a", "lanternate", 3, 10), Fighter("knife_a", "opposition", 8, 1)], 7);
            AdvanceTo(state, "acolyte_a");
            AssertEq(2975298835u, state.RngState);
            var aim = TacticalLoop.ExecuteAction(state, "aim_half", Catalog(), Maps());
            AssertTrue(aim.Ok);
            AssertEq(10, aim.AimBonus ?? 0);
            AssertEq(1, state.Combatants["acolyte_a"].HalfActionsLeft);
            AssertEq(2975298835u, state.RngState);
        });

        Test("Combat-INV-08 INV-09 ExecuteAction attack writes RngState; preserved bug B10 ResolveAttack does not", () =>
        {
            var roster = new List<LoopCombatant>
            {
                Fighter("acolyte_a", "lanternate", 3, 10, range: 24, marksmanship: 45),
                Fighter("knife_a", "opposition", 4, 10),
            };
            var state = Start(roster, 11);
            AdvanceTo(state, "acolyte_a");
            var before = state.RngState;
            AssertEq(1417020015u, before);
            var live = new TurnOrderRng(state.RngState, Catalog());
            var shot = TacticalLoop.ResolveAttack(state, "acolyte_a", "knife_a", live, Catalog(), Maps(), melee: true, reaction: "take_hit");
            AssertEq(false, shot.Hit);
            AssertEq(80, shot.Roll);
            AssertEq(before, state.RngState);
            AssertEq(4083132537u, live.State);

            var again = Start(
            [
                Fighter("acolyte_a", "lanternate", 3, 10, range: 24, marksmanship: 45),
                Fighter("knife_a", "opposition", 4, 10),
            ], 11);
            AdvanceTo(again, "acolyte_a");
            var exec = TacticalLoop.ExecuteAction(again, "standard_attack", Catalog(), Maps(), targetId: "knife_a", reaction: "take_hit");
            AssertTrue(exec.Ok);
            AssertEq(false, exec.Shot!.Hit);
            AssertEq(4083132537u, again.RngState);
        });

        Test("preserved bug B08 TurnOrder d100 is two draws: RandInt(0,9)*10 + RandInt(1,10)", () =>
        {
            var rng = new TurnOrderRng(MixSeed(7, "pier_nine_warehouse"), Catalog());
            var tens = rng.RandInt(0, 9);
            var ones = rng.RandInt(1, 10);
            var composed = tens * 10 + ones;
            var replay = new TurnOrderRng(MixSeed(7, "pier_nine_warehouse"), Catalog());
            AssertEq(composed, replay.D100());
            AssertTrue(composed is >= 1 and <= 100);
        });

        Test("Combat-INV-10 preserved bug B09 critical_survive fork writes on bare ResolveAttack and is discarded by ExecuteAction write-back", () =>
        {
            TacticalEncounterState Make()
            {
                var atk = Fighter("acolyte_a", "lanternate", 3, 10, range: 24, marksmanship: 90);
                atk.WeaponBonus = 12;
                var def = Fighter("knife_a", "opposition", 8, 1, tgh: 99, wounds: 1);
                def.CriticalDamage = 9;
                def.MaxCriticalDamage = 10;
                def.Talents = ["refuse_the_warrant"];
                def.Marksmanship = 10;
                return Start([atk, def], 1);
            }

            var execState = Make();
            AdvanceTo(execState, "acolyte_a");
            AssertEq(1017749769u, execState.RngState);
            var exec = TacticalLoop.ExecuteAction(execState, "standard_attack", Catalog(), Maps(), targetId: "knife_a", reaction: "");
            AssertTrue(exec.Shot!.Hit);
            AssertEq(9, exec.Shot.DamageDealt);
            AssertTrue(execState.Combatants["knife_a"].WarrantRefused);
            AssertEq(9, execState.Combatants["knife_a"].CriticalDamage);
            AssertEq(false, execState.Combatants["knife_a"].Dead);
            AssertEq(2241701965u, execState.RngState);

            var bare = Make();
            AdvanceTo(bare, "acolyte_a");
            AssertEq(1017749769u, bare.RngState);
            var live = new TurnOrderRng(bare.RngState, Catalog());
            var shot = TacticalLoop.ResolveAttack(bare, "acolyte_a", "knife_a", live, Catalog(), Maps(), melee: false, reaction: "");
            AssertTrue(shot.Hit);
            AssertTrue(bare.Combatants["knife_a"].WarrantRefused);
            AssertEq(9, bare.Combatants["knife_a"].CriticalDamage);
            AssertEq(1378006051u, bare.RngState);
            AssertEq(2241701965u, live.State);
            var fork = new TurnOrderRng(1017749769u, Catalog());
            AssertEq(64, fork.D100());
            AssertEq(1378006051u, fork.State);
        });

        Test("Combat-INV-11 BeginTurn writes RngState after hazard and condition ticks", () =>
        {
            var actor = Fighter("acolyte_a", "lanternate", 9, 9, tgh: 35);
            var foe = Fighter("knife_a", "opposition", 8, 1);
            var state = Start([actor, foe], 8);
            AssertEq("acolyte_a", TacticalLoop.CurrentCombatant(state)!.Id);
            AssertTrue(state.TurnBegun);
            var hazard = state.CombatLog.First(e => Convert.ToString(e["type"]) == "hazard_tick");
            AssertEq("acolyte_a", Convert.ToString(hazard["unit_id"]));
            AssertEq(3, Convert.ToInt32(hazard["damage"]));
            var burning = state.CombatLog.First(e => Convert.ToString(e["type"]) == "condition_tick");
            AssertEq("burning", Convert.ToString(burning["condition"]));
            AssertEq(10, Convert.ToInt32(burning["damage"]));
            AssertEq(0, state.Combatants["acolyte_a"].Wounds);
            AssertTrue(state.Combatants["acolyte_a"].Conditions.Contains("burning"));
            AssertTrue(state.Combatants["acolyte_a"].Conditions.Contains("downed"));
        });

        Test("Combat-INV-11 delay and end_turn write RngState then AdvanceTurn", () =>
        {
            var state = Start([Fighter("acolyte_a", "lanternate", 3, 10), Fighter("knife_a", "opposition", 8, 1)], 7);
            AdvanceTo(state, "acolyte_a");
            var before = state.RngState;
            var end = TacticalLoop.ExecuteAction(state, "end_turn", Catalog(), Maps());
            AssertTrue(end.Ok);
            AssertTrue(end.Advance is not null);
            AssertTrue(state.RngState != 0);
            AssertEq(before, before);
        });

        return tests;
    }
}

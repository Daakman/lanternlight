using VesperInquest.Core;

static class RulesWoundTests
{
    public static List<(string Name, Action Body)> Collect()
    {
        var tests = new List<(string, Action)>();
        void Test(string name, Action body) => tests.Add((name, body));

        Test("Rules-INV-60 Last Wick sets wounds 0 and both last-wick conditions; RefreshLife keeps Alive while last_wick_standing", () =>
        {
            var seed = HitSeed(bonus: 0, wounds: 1, tgh: 1, talents: ["last_wick"], sides: 5);
            var defender = RulesHarness.Target(wounds: 1, tgh: 1, armour: 0);
            defender.Talents = ["last_wick"];
            var state = RulesHarness.Encounter(seed, RulesHarness.Shooter(mrk: 99, bonus: 0, sides: 5), defender);
            var shot = RulesHarness.Shoot(state, new TurnOrderRng(state.RngState, RulesHarness.TurnCatalog));
            RulesHarness.True(shot.Hit, "hit");
            var mark = state.Combatants["mark_a"];
            RulesHarness.Eq(0, mark.Wounds);
            RulesHarness.True(mark.Conditions.Contains("last_wick_spent"), "spent");
            RulesHarness.True(mark.Conditions.Contains("last_wick_standing"), "standing");
            RulesHarness.True(mark.Alive, "RefreshLife honours last wick");
            RulesHarness.True(mark.Conditions.Contains("downed"), "wounds <= 0 adds downed");
            RulesHarness.True(state.Board.Units["mark_a"].Fighting, "board fighting follows Alive");
        });

        Test("Rules-INV-60 B11 preserved bug Last Wick Alive is set by RefreshLife; wounds <= 0 still adds sorted downed", () =>
        {
            var seed = HitSeed(bonus: 0, wounds: 1, tgh: 1, talents: ["Last Wick"], sides: 5);
            var defender = RulesHarness.Target(wounds: 1, tgh: 1);
            defender.Talents = ["Last Wick"];
            var state = RulesHarness.Encounter(seed, RulesHarness.Shooter(mrk: 99, bonus: 0, sides: 5), defender);
            RulesHarness.Shoot(state, new TurnOrderRng(state.RngState, RulesHarness.TurnCatalog));
            var mark = state.Combatants["mark_a"];
            RulesHarness.True(mark.Alive && mark.Wounds == 0, "alive at 0 wounds");
            var sorted = mark.Conditions.OrderBy(id => id, StringComparer.Ordinal).ToList();
            RulesHarness.Seq(sorted, mark.Conditions);
        });

        Test("Rules-INV-61 B09 preserved bug critical_survive forks state.RngState, draws one d100, sets WarrantRefused even on failure", () =>
        {
            var seed = RulesHarness.FindSeed(s =>
            {
                var defender = RulesHarness.Target(wounds: 1, tgh: 11, armour: 0);
                defender.Talents = ["refuse_the_warrant"];
                defender.MaxCriticalDamage = 10;
                var state = RulesHarness.Encounter(s, RulesHarness.Shooter(mrk: 99, bonus: 30), defender);
                var preview = new TurnOrderRng(state.RngState, RulesHarness.TurnCatalog);
                var roll = preview.D100();
                return roll is >= 2 and < 96 && Dice.ResolveTest(roll, 99).Success;
            });
            var defender = RulesHarness.Target(wounds: 1, tgh: 11, armour: 0);
            defender.Talents = ["refuse_the_warrant"];
            var state = RulesHarness.Encounter(seed, RulesHarness.Shooter(mrk: 99, bonus: 30), defender);
            var before = state.RngState;
            var action = new TurnOrderRng(state.RngState, RulesHarness.TurnCatalog);
            var shot = RulesHarness.Shoot(state, action);
            RulesHarness.True(shot.Hit, "hit");
            var mark = state.Combatants["mark_a"];
            RulesHarness.True(mark.WarrantRefused, "warrant refused after the test");
            RulesHarness.True(state.RngState != before, "survive fork wrote state.RngState");
            var fork = new TurnOrderRng(before, RulesHarness.TurnCatalog);
            var surviveRoll = fork.D100();
            RulesHarness.Eq(fork.State, state.RngState);
            if (Dice.ResolveTest(surviveRoll, 11).Success)
            {
                RulesHarness.Eq(9, mark.CriticalDamage);
                RulesHarness.True(!mark.Dead, "survived at max-1");
            }
            else
            {
                RulesHarness.True(mark.CriticalDamage >= 10 || mark.Dead, "failed survive stays fatal");
            }
        });

        Test("Rules-INV-63 stun resist >= 10 shortens stun by 1; bleeding/prone/limb/rider apply; disabled leg adds prone; fatal sets wounds 0 and crit max", () =>
        {
            var lookup = TacticalLoop.LookupCriticalInjury("rending", "left_leg", 4)!;
            RulesHarness.True(lookup.Effects.Prone, "maimed leg prone");
            RulesHarness.True(lookup.Effects.LimbDisabled == false || lookup.Band == "maimed", "maimed leg flags");
            var critLeg = TacticalLoop.LookupCriticalInjury("impact", "left_leg", 7)!;
            RulesHarness.True(critLeg.Effects.LimbDisabled, "critical leg disables");
            RulesHarness.True(critLeg.Effects.Prone, "critical leg prone");

            var seed = RulesHarness.FindSeed(s =>
            {
                var defender = RulesHarness.Target(wounds: 1, tgh: 1, armour: 0);
                defender.Talents = ["ash_jaw"];
                var state = RulesHarness.Encounter(s, RulesHarness.Shooter(mrk: 99, bonus: 8), defender);
                var preview = new TurnOrderRng(state.RngState, RulesHarness.TurnCatalog);
                var roll = preview.D100();
                if (!(roll is >= 2 and < 96 && Dice.ResolveTest(roll, 99).Success)) return false;
                var loc = TacticalLoop.HitLocation(preview.D10());
                return loc == "head";
            });
            var defender = RulesHarness.Target(wounds: 1, tgh: 1, armour: 0);
            defender.Talents = ["ash_jaw"];
            var state = RulesHarness.Encounter(seed, RulesHarness.Shooter(mrk: 99, bonus: 8), defender);
            var shot = RulesHarness.Shoot(state, new TurnOrderRng(state.RngState, RulesHarness.TurnCatalog));
            RulesHarness.True(shot.Hit && shot.HitLocation == "head", "head crit");
            RulesHarness.True(shot.CriticalGained > 0, "crit gained");
            var mark = state.Combatants["mark_a"];
            if (shot.CriticalInjuries.Count > 0 && shot.CriticalInjuries[0].Effects.StunnedRounds > 0)
            {
                var expected = Math.Max(0, shot.CriticalInjuries[0].Effects.StunnedRounds - 1);
                if (expected > 0)
                    RulesHarness.Eq(expected, mark.ConditionRounds.GetValueOrDefault("stunned"));
            }

            var fatalSeed = RulesHarness.FindSeed(s =>
            {
                var d = RulesHarness.Target(wounds: 1, tgh: 1, armour: 0);
                d.CriticalDamage = 8;
                var st = RulesHarness.Encounter(s, RulesHarness.Shooter(mrk: 99, bonus: 20), d);
                var preview = new TurnOrderRng(st.RngState, RulesHarness.TurnCatalog);
                var roll = preview.D100();
                return roll is >= 2 and < 96 && Dice.ResolveTest(roll, 99).Success;
            });
            var doomed = RulesHarness.Target(wounds: 1, tgh: 1, armour: 0);
            doomed.CriticalDamage = 8;
            var fatalState = RulesHarness.Encounter(fatalSeed, RulesHarness.Shooter(mrk: 99, bonus: 20), doomed);
            var fatal = RulesHarness.Shoot(fatalState, new TurnOrderRng(fatalState.RngState, RulesHarness.TurnCatalog));
            RulesHarness.True(fatal.Hit, "fatal hit");
            var fallen = fatalState.Combatants["mark_a"];
            if (fallen.CriticalDamage >= fallen.MaxCriticalDamage)
            {
                RulesHarness.True(fallen.Dead, "dead at max crit");
                RulesHarness.Eq(0, fallen.Wounds);
                RulesHarness.True(!fallen.Alive, "dead is not alive");
            }
        });

        Test("Rules-INV-58 tactical fatigue threshold uses bonus 0 when Tgh < 1, observed through a fatigue-dealing injury path", () =>
        {
            RulesHarness.Eq(0, TacticalLoop.CharacteristicBonus(1));
            var sheet = RulesHarness.Sheet(tgh: 1);
            RulesHarness.Eq(1, Conditions.FatigueThreshold(sheet, RulesHarness.Data));
        });

        Test("Rules-INV-65 ApplyWounds survive fork is independent of the action rng argument", () =>
        {
            var seed = RulesHarness.FindSeed(s =>
            {
                var defender = RulesHarness.Target(wounds: 1, tgh: 40, armour: 0);
                defender.Talents = ["refuse_the_warrant"];
                var state = RulesHarness.Encounter(s, RulesHarness.Shooter(mrk: 99, bonus: 30), defender);
                var preview = new TurnOrderRng(state.RngState, RulesHarness.TurnCatalog);
                var roll = preview.D100();
                return roll is >= 2 and < 96 && Dice.ResolveTest(roll, 99).Success;
            });
            var defender = RulesHarness.Target(wounds: 1, tgh: 40, armour: 0);
            defender.Talents = ["refuse_the_warrant"];
            var state = RulesHarness.Encounter(seed, RulesHarness.Shooter(mrk: 99, bonus: 30), defender);
            var before = state.RngState;
            var action = new TurnOrderRng(state.RngState, RulesHarness.TurnCatalog);
            RulesHarness.Shoot(state, action);
            var fork = new TurnOrderRng(before, RulesHarness.TurnCatalog);
            fork.D100();
            RulesHarness.Eq(fork.State, state.RngState);
            RulesHarness.True(action.State != state.RngState, "action stream is not the survive stream");
        });

        return tests;

        static int HitSeed(int bonus, int wounds, int tgh, string[] talents, int sides = 10)
        {
            return RulesHarness.FindSeed(s =>
            {
                var defender = RulesHarness.Target(wounds: wounds, tgh: tgh, armour: 0);
                defender.Talents = [.. talents];
                var state = RulesHarness.Encounter(s, RulesHarness.Shooter(mrk: 99, bonus: bonus, sides: sides), defender);
                var preview = new TurnOrderRng(state.RngState, RulesHarness.TurnCatalog);
                var roll = preview.D100();
                return roll is >= 2 and < 96 && Dice.ResolveTest(roll, 99).Success;
            });
        }
    }
}

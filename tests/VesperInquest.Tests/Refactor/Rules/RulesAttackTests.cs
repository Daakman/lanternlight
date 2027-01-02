using VesperInquest.Core;

static class RulesAttackTests
{
    public static List<(string Name, Action Body)> Collect()
    {
        var tests = new List<(string, Action)>();
        void Test(string name, Action body) => tests.Add((name, body));

        Test("Rules-INV-56 jam uses the natural d100 before hit confirmation; jam forces a miss and skips extra hits; melee does not jam", () =>
        {
            var seed = RulesHarness.FindSeed(s =>
            {
                var state = RulesHarness.Encounter(s, RulesHarness.Shooter(mrk: 99), RulesHarness.Target());
                var preview = new TurnOrderRng(state.RngState, RulesHarness.TurnCatalog);
                return preview.D100() >= 96;
            });
            var jammed = RulesHarness.Encounter(seed, RulesHarness.Shooter(mrk: 99, clip: 8, rofSemi: 3), RulesHarness.Target());
            var rng = new TurnOrderRng(jammed.RngState, RulesHarness.TurnCatalog);
            var before = jammed.RngState;
            var shot = RulesHarness.Shoot(jammed, rng, fireMode: "semi");
            RulesHarness.True(shot.Jammed, "jammed");
            RulesHarness.True(!shot.Hit, "jam forces miss");
            RulesHarness.Eq(0, shot.Hits);
            RulesHarness.Eq(0, shot.DamageDealt);
            RulesHarness.Eq(before, jammed.RngState);
            RulesHarness.True(jammed.Combatants["acolyte_a"].Jammed, "weapon jammed");

            var meleeState = RulesHarness.Encounter(3,
                RulesHarness.Knife("acolyte_a", "lanternate", 3, 3, melee: 80),
                RulesHarness.Knife("mark_a", "opposition", 3, 4));
            var meleeRng = new TurnOrderRng(meleeState.RngState, RulesHarness.TurnCatalog);
            var previewMelee = new TurnOrderRng(meleeState.RngState, RulesHarness.TurnCatalog);
            var meleeRoll = previewMelee.D100();
            var melee = RulesHarness.Shoot(meleeState, meleeRng, melee: true);
            RulesHarness.Eq(meleeRoll, melee.Roll);
            RulesHarness.True(!melee.Jammed, "melee does not jam");
        });

        Test("Rules-INV-55 Volley extra hits use raw margin not DoS; per<=0 stays 1; hits cap at min(rof, ammo, 1+margin/per)", () =>
        {
            RulesHarness.Eq(20, TacticalLoop.FiringModeConfig("semi").MarginPerExtraHit);
            RulesHarness.Eq(15, TacticalLoop.FiringModeConfig("full").MarginPerExtraHit);
            var seed = RulesHarness.FindSeed(s =>
            {
                var state = RulesHarness.Encounter(s, RulesHarness.Shooter(mrk: 99, clip: 10, rofSemi: 4), RulesHarness.Target(wounds: 80));
                var preview = new TurnOrderRng(state.RngState, RulesHarness.TurnCatalog);
                var roll = preview.D100();
                return roll is >= 2 and <= 40 && roll < 94;
            });
            var state = RulesHarness.Encounter(seed, RulesHarness.Shooter(mrk: 99, clip: 10, rofSemi: 4), RulesHarness.Target(wounds: 80));
            var rng = new TurnOrderRng(state.RngState, RulesHarness.TurnCatalog);
            var preview = new TurnOrderRng(state.RngState, RulesHarness.TurnCatalog);
            var roll = preview.D100();
            var target = 99 + 5;
            var margin = Math.Max(0, target - roll);
            var expectedHits = Math.Min(4, Math.Min(4, 1 + margin / 20));
            var shot = RulesHarness.Shoot(state, rng, fireMode: "semi");
            RulesHarness.True(shot.Hit, "volley hit");
            RulesHarness.Eq(roll, shot.Roll);
            RulesHarness.Eq(expectedHits, shot.Hits);
            RulesHarness.Eq(margin, shot.Margin);
            RulesHarness.Eq(Dice.ResolveTest(roll, shot.Target).DegreesOfSuccess, shot.DegreesOfSuccess);
        });

        Test("Rules-INV-57 soak order: weapon bonus, aim damage bonus, dice, tgh + max(0, locAp+cover-pen), clamp minimum, then wounds", () =>
        {
            var seed = RulesHarness.FindSeed(s =>
            {
                var state = RulesHarness.Encounter(s, RulesHarness.Shooter(mrk: 99, bonus: 4, pen: 2), RulesHarness.Target(tgh: 31, armour: 4));
                var preview = new TurnOrderRng(state.RngState, RulesHarness.TurnCatalog);
                var roll = preview.D100();
                return roll is >= 2 and < 96 && Dice.ResolveTest(roll, 99).Success;
            });
            var shooter = RulesHarness.Shooter(mrk: 99, bonus: 4, pen: 2);
            var defender = RulesHarness.Target(tgh: 31, armour: 4);
            var state = RulesHarness.Encounter(seed, shooter, defender);
            var rng = new TurnOrderRng(state.RngState, RulesHarness.TurnCatalog);
            var preview = new TurnOrderRng(state.RngState, RulesHarness.TurnCatalog);
            var roll = preview.D100();
            var loc = TacticalLoop.HitLocation(preview.D10());
            var die = preview.Die(10);
            var soak = TacticalLoop.CharacteristicBonus(31) + Math.Max(0, 4 + shotCover(state) - 2);
            var raw = 4 + die;
            var dealt = Math.Max(0, raw - soak);
            var shot = RulesHarness.Shoot(state, rng);
            RulesHarness.True(shot.Hit, "hit");
            RulesHarness.Eq(roll, shot.Roll);
            RulesHarness.Eq(loc, shot.HitLocation);
            RulesHarness.Eq(raw, shot.DamageRoll);
            RulesHarness.Eq(soak, shot.Soak);
            RulesHarness.Eq(dealt, shot.DamageDealt);
            RulesHarness.Eq(3, TacticalLoop.CharacteristicBonus(31));
        });

        Test("Rules-INV-57 aimed primary hit adds ranged_damage_bonus; cover AP applies when CoverAddsArmour is true", () =>
        {
            RulesHarness.True(RulesHarness.TurnCatalog.Rules.Combat.CoverAddsArmour, "cover adds armour");
            var seed = RulesHarness.FindSeed(s =>
            {
                var gun = RulesHarness.Shooter(mrk: 99, bonus: 3);
                gun.AimBonus = 10;
                gun.Talents = ["measured_shot"];
                var state = RulesHarness.Encounter(s, gun, RulesHarness.Target(wounds: 40, tgh: 11, armour: 0));
                var preview = new TurnOrderRng(state.RngState, RulesHarness.TurnCatalog);
                var roll = preview.D100();
                return roll is >= 2 and < 96 && Dice.ResolveTest(roll, 99 + 10 + 10).Success;
            });
            var gun = RulesHarness.Shooter(mrk: 99, bonus: 3);
            gun.AimBonus = 10;
            gun.Talents = ["measured_shot"];
            var state = RulesHarness.Encounter(seed, gun, RulesHarness.Target(wounds: 40, tgh: 11, armour: 0));
            var rng = new TurnOrderRng(state.RngState, RulesHarness.TurnCatalog);
            var preview = new TurnOrderRng(state.RngState, RulesHarness.TurnCatalog);
            preview.D100();
            var rolledLoc = TacticalLoop.HitLocation(preview.D10());
            var die = preview.Die(10);
            var shot = RulesHarness.Shoot(state, rng, aimedLocation: "head");
            RulesHarness.True(shot.Hit, "aimed hit");
            RulesHarness.Eq(TacticalLoop.ShiftHitLocation(rolledLoc, "head", 1), shot.HitLocation);
            RulesHarness.Eq(3 + 2 + die, shot.DamageRoll);
            RulesHarness.Eq(0, state.Combatants["acolyte_a"].AimBonus);
        });

        Test("Rules-INV-64 Sweep extra hits prefer adjacent same-faction living hostiles by id, then the primary; secondary rolls its own d10", () =>
        {
            var seed = RulesHarness.FindSeed(s =>
            {
                var roster = SweepRoster();
                var state = RulesHarness.Encounter(s, roster);
                var preview = new TurnOrderRng(state.RngState, RulesHarness.TurnCatalog);
                var roll = preview.D100();
                var target = 99;
                return roll is >= 2 and < 94 && Dice.ResolveTest(roll, target).Success && Math.Max(0, target - roll) >= 15;
            });
            var state = RulesHarness.Encounter(seed, SweepRoster());
            var rng = new TurnOrderRng(state.RngState, RulesHarness.TurnCatalog);
            var preview = new TurnOrderRng(state.RngState, RulesHarness.TurnCatalog);
            var roll = preview.D100();
            var primaryLoc = TacticalLoop.HitLocation(preview.D10());
            preview.Die(10);
            var secondaryLoc = TacticalLoop.HitLocation(preview.D10());
            var shot = RulesHarness.Shoot(state, rng, fireMode: "full");
            RulesHarness.True(shot.Hit, "sweep hit");
            RulesHarness.Eq(roll, shot.Roll);
            RulesHarness.True(shot.Hits >= 2, $"expected extra sweep hits, got {shot.Hits}");
            RulesHarness.Eq("mark_a", shot.HitTargetIds[0]);
            RulesHarness.Eq(primaryLoc, shot.HitLocations[0]);
            RulesHarness.Eq("mark_b", shot.HitTargetIds[1]);
            RulesHarness.Eq(secondaryLoc, shot.HitLocations[1]);
        });

        Test("Rules-INV-64 Volley extra hits stay on the primary and stop when wounds <= 0", () =>
        {
            var seed = RulesHarness.FindSeed(s =>
            {
                var state = RulesHarness.Encounter(s, RulesHarness.Shooter(mrk: 99, bonus: 20, clip: 8, rofSemi: 4), RulesHarness.Target(wounds: 3, tgh: 1, armour: 0));
                var preview = new TurnOrderRng(state.RngState, RulesHarness.TurnCatalog);
                var roll = preview.D100();
                return roll is >= 2 and < 94 && Dice.ResolveTest(roll, 104).Success && (104 - roll) >= 20;
            });
            var state = RulesHarness.Encounter(seed, RulesHarness.Shooter(mrk: 99, bonus: 20, clip: 8, rofSemi: 4), RulesHarness.Target(wounds: 3, tgh: 1, armour: 0));
            var shot = RulesHarness.Shoot(state, new TurnOrderRng(state.RngState, RulesHarness.TurnCatalog), fireMode: "semi");
            RulesHarness.True(shot.Hit, "hit");
            RulesHarness.True(shot.HitTargetIds.All(id => id == "mark_a"), "volley stays on primary");
            RulesHarness.True(state.Combatants["mark_a"].Wounds <= 0, "primary dropped");
            RulesHarness.True(shot.Hits < 4 || state.Combatants["mark_a"].Wounds <= 0, "stopped after drop");
        });

        Test("Rules-INV-65 B10 preserved bug ResolveAttack does not write state.RngState", () =>
        {
            var state = RulesHarness.Encounter(11, RulesHarness.Shooter(), RulesHarness.Target());
            var before = state.RngState;
            var rng = new TurnOrderRng(state.RngState, RulesHarness.TurnCatalog);
            RulesHarness.Shoot(state, rng);
            RulesHarness.Eq(before, state.RngState);
            RulesHarness.True(rng.State != before, "action rng advanced");
        });

        Test("Rules-INV-66 B01 B02 preserved bug damage dice do not explode; AimBonus 7 is applied as stored, not from unread tactical_actions", () =>
        {
            var seed = RulesHarness.FindSeed(s =>
            {
                var gun = RulesHarness.Shooter(mrk: 99, bonus: 0, sides: 10);
                gun.AimBonus = 7;
                var state = RulesHarness.Encounter(s, gun, RulesHarness.Target(tgh: 1, armour: 0, wounds: 40));
                var preview = new TurnOrderRng(state.RngState, RulesHarness.TurnCatalog);
                var roll = preview.D100();
                if (!(roll is >= 2 and < 96 && Dice.ResolveTest(roll, 99 + 7).Success)) return false;
                preview.D10();
                return preview.Die(10) == 10;
            });
            var gun = RulesHarness.Shooter(mrk: 99, bonus: 0, sides: 10);
            gun.AimBonus = 7;
            var state = RulesHarness.Encounter(seed, gun, RulesHarness.Target(tgh: 1, armour: 0, wounds: 40));
            var shot = RulesHarness.Shoot(state, new TurnOrderRng(state.RngState, RulesHarness.TurnCatalog));
            RulesHarness.True(shot.Hit, "hit");
            RulesHarness.Eq(106, shot.Target);
            RulesHarness.Eq(10, shot.DamageRoll);
            RulesHarness.Eq(1, shot.HitDetails.Count);
        });

        Test("Rules-INV-67 weapon soak path and backlash TakeDamage path stay distinct", () =>
        {
            var seed = RulesHarness.FindSeed(s =>
            {
                var state = RulesHarness.Encounter(s, RulesHarness.Shooter(mrk: 99, bonus: 6), RulesHarness.Target(tgh: 31, armour: 5, wounds: 20));
                var preview = new TurnOrderRng(state.RngState, RulesHarness.TurnCatalog);
                var roll = preview.D100();
                return roll is >= 2 and < 96 && Dice.ResolveTest(roll, 99).Success;
            });
            var state = RulesHarness.Encounter(seed, RulesHarness.Shooter(mrk: 99, bonus: 6), RulesHarness.Target(tgh: 31, armour: 5, wounds: 20));
            var shot = RulesHarness.Shoot(state, new TurnOrderRng(state.RngState, RulesHarness.TurnCatalog));
            RulesHarness.True(shot.Hit, "weapon hit");
            RulesHarness.True(shot.Soak > 0, "weapon soak applied");
            RulesHarness.True(shot.DamageDealt < shot.DamageRoll, "soak reduced damage");

            var sheet = RulesHarness.Sheet(wounds: 12);
            sheet.ArmourRating = 5;
            var taken = sheet.TakeDamage(6);
            RulesHarness.Eq(6, taken.WoundsLost);
            RulesHarness.Eq(6, sheet.Wounds);
        });

        Test("Rules-INV-55 single fire never adds extra hits even with a large margin", () =>
        {
            var seed = RulesHarness.FindSeed(s =>
            {
                var state = RulesHarness.Encounter(s, RulesHarness.Shooter(mrk: 99), RulesHarness.Target(wounds: 40));
                var preview = new TurnOrderRng(state.RngState, RulesHarness.TurnCatalog);
                var roll = preview.D100();
                return roll is >= 2 and <= 20 && roll < 96;
            });
            var state = RulesHarness.Encounter(seed, RulesHarness.Shooter(mrk: 99), RulesHarness.Target(wounds: 40));
            var shot = RulesHarness.Shoot(state, new TurnOrderRng(state.RngState, RulesHarness.TurnCatalog));
            RulesHarness.True(shot.Hit, "single hit");
            RulesHarness.Eq(1, shot.Hits);
        });

        return tests;

        static int shotCover(TacticalEncounterState state)
        {
            var context = TacticalGrid.EvaluateRangedShot(state.Board, "acolyte_a", "mark_a", RulesHarness.Maps);
            return RulesHarness.TurnCatalog.Rules.Combat.CoverAddsArmour ? context.CoverAp : 0;
        }

        static LoopCombatant[] SweepRoster() =>
        [
            RulesHarness.Shooter(mrk: 99, clip: 10, rofFull: 4),
            RulesHarness.Target(id: "mark_a", x: 3, y: 2, wounds: 40),
            RulesHarness.Target(id: "mark_b", x: 4, y: 2, wounds: 40),
        ];
    }
}

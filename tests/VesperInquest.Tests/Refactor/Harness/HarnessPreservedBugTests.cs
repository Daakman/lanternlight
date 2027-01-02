using VesperInquest.Core;

/// <summary>Harness-owned preserved bugs B12, B13, B46. INV-21.</summary>
static class HarnessPreservedBugTests
{
    public static List<(string Name, Action Body)> RunAll()
    {
        var tests = new List<(string, Action)>();
        void Test(string name, Action body) => tests.Add((name, body));

        Test("Harness-INV-21 preserved bug B13, fix later: AdvanceCharacteristic adds 10", () =>
        {
            var data = GameData.LoadFromDirectory(HarnessSupport.DataDir());
            HarnessSupport.Eq(5, data["progression"].GetProperty("characteristic_advance").GetProperty("bonus_per_advance").GetInt32(),
                "play path bonus_per_advance stays 5");
            var hero = HarnessSupport.Hero(data);
            var before = hero.Characteristics["mel"];
            Progression.AwardXp(hero, 100);
            HarnessSupport.True(Progression.AdvanceCharacteristic(data, hero, "mel"));
            HarnessSupport.Eq(0, hero.Xp);
            HarnessSupport.Eq(1, hero.CharacteristicAdvances["mel"]);
            HarnessSupport.Eq(before + 10, hero.Characteristics["mel"], "legacy AdvanceCharacteristic must stay +10");
        });

        Test("Harness-INV-21 preserved bug B12, fix later: Last Wick stays Alive immediately after ResolveAttack", () =>
        {
            var catalog = TacticalLoop.LoadTurnOrder();
            var state = TacticalLoop.StartTacticalEncounter("pier_nine_warehouse",
            [
                new LoopCombatant { Id = "acolyte_a", Faction = "lanternate", Agility = 40, Melee = 40, Marksmanship = 99, Tgh = 40, Wounds = 12, WoundsMax = 12, WeaponDamageSides = 2, WeaponBonus = 4, WeaponRange = 24, WeaponClip = 8, Ammo = 8, X = 3, Y = 5, Facing = "n" },
                new LoopCombatant { Id = "mark_a", Faction = "opposition", Agility = 20, Melee = 20, Marksmanship = 20, Tgh = 1, Wounds = 1, WoundsMax = 8, Armour = 0, WeaponRange = 1, X = 5, Y = 5, Facing = "s", Talents = ["last_wick"] },
                new LoopCombatant { Id = "mark_b", Faction = "opposition", Agility = 20, Melee = 20, Marksmanship = 20, Tgh = 30, Wounds = 8, WoundsMax = 8, Armour = 0, WeaponRange = 1, X = 6, Y = 5, Facing = "s" },
            ], 4, catalog);
            state.Combatants["mark_a"].ArmourByLocation = TacticalLoop.UniformLocationArmour(0);
            var hit = false;
            for (var i = 0; i < 12 && !hit; i++)
            {
                var shot = TacticalLoop.ResolveAttack(state, "acolyte_a", "mark_a", new TurnOrderRng(state.RngState, catalog), catalog, TacticalLoop.BoundMaps(), melee: false, reaction: "");
                state.RngState = new TurnOrderRng(state.RngState, catalog).State;
                hit = shot.Hit;
            }
            HarnessSupport.True(hit, "expected a hit to drop Last Wick to 0 wounds");
            HarnessSupport.Eq(0, state.Combatants["mark_a"].Wounds);
            HarnessSupport.True(state.Combatants["mark_a"].Alive && !state.Combatants["mark_a"].Dead);
            HarnessSupport.True(state.Combatants["mark_a"].Conditions.Contains("last_wick_standing"));
        });

        Test("Harness-INV-21 preserved bug B46, fix later: critical_survive via direct ResolveAttack", () =>
        {
            var catalog = TacticalLoop.LoadTurnOrder();
            var maps = TacticalGrid.LoadTacticalMaps();
            TacticalEncounterState? foundState = null;
            var foundSeed = -1;
            for (var seed = 0; seed < 400; seed++)
            {
                var roster = HarnessSupport.CriticalRoster(wounds: 0, critical: 9, bonus: 8);
                roster[1].Tgh = 99;
                roster[1].Talents = ["refuse_the_warrant"];
                var state = TacticalLoop.StartTacticalEncounter("pier_nine_warehouse", roster, seed, catalog, maps);
                var rng = new TurnOrderRng(state.RngState, catalog);
                var shot = TacticalLoop.ResolveAttack(state, "acolyte_a", "mark_a", rng, catalog, maps, melee: false, reaction: "");
                if (shot.Hit && !shot.Jammed && !state.Combatants["mark_a"].Dead)
                {
                    foundState = state;
                    foundSeed = seed;
                    break;
                }
            }
            HarnessSupport.True(foundState is not null, "expected critical_survive to save a combatant");
            HarnessSupport.True(foundSeed >= 0 && foundSeed < 400, "seed window");
            var defender = foundState!.Combatants["mark_a"];
            HarnessSupport.Eq(TacticalLoop.MaxCriticalDamage() - 1, defender.CriticalDamage);
            HarnessSupport.True(defender.WarrantRefused);
            HarnessSupport.True(!defender.Dead);
        });

        return tests;
    }
}

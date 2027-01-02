using VesperInquest.Core;
using static CombatRefactorSupport;

/// <summary>Combat-INV-01 through Combat-INV-07: status, roster, seed mix, initiative.</summary>
static class CombatStartInitiativeTests
{
    public static List<(string Name, Action Body)> RunAll()
    {
        var tests = new List<(string, Action)>();
        void Test(string name, Action body) => tests.Add((name, body));

        Test("Combat-INV-01 start status is active and locked status list is exact", () =>
        {
            AssertTrue(TacticalLoop.Statuses.SequenceEqual(["active", "victory", "defeat", "retreated"]));
            var state = Start([Fighter("acolyte_a", "lanternate", 3, 10), Fighter("knife_a", "opposition", 8, 1)], 7);
            AssertEq("active", state.Status);
            AssertTrue(TacticalLoop.Statuses.Contains(state.Status));
        });

        Test("Combat-INV-01 RefreshStatus writes victory and defeat; retreated stays retreated", () =>
        {
            var state = Start([Fighter("acolyte_a", "lanternate", 3, 10), Fighter("knife_a", "opposition", 8, 1)], 7);
            state.Combatants["knife_a"].Wounds = 0;
            state.Combatants["knife_a"].Alive = false;
            AssertEq("victory", TacticalLoop.RefreshStatus(state, Catalog()));
            state.Combatants["knife_a"].Wounds = 5;
            state.Combatants["knife_a"].Alive = true;
            state.Combatants["acolyte_a"].Wounds = 0;
            state.Combatants["acolyte_a"].Alive = false;
            AssertEq("defeat", TacticalLoop.RefreshStatus(state, Catalog()));
            var retreated = Start([Fighter("acolyte_a", "lanternate", 3, 10), Fighter("knife_a", "opposition", 8, 1)], 3);
            TacticalLoop.RetreatEncounter(retreated);
            AssertEq("retreated", TacticalLoop.RefreshStatus(retreated, Catalog()));
        });

        Test("Combat-INV-02 every initiative id is a combatant and every combatant is on the board", () =>
        {
            var state = Start([Fighter("acolyte_a", "lanternate", 3, 10), Fighter("knife_a", "opposition", 8, 1)], 7);
            foreach (var id in state.InitiativeOrder)
                AssertTrue(state.Combatants.ContainsKey(id), id);
            foreach (var id in state.Combatants.Keys)
                AssertTrue(state.Board.Units.ContainsKey(id), id);
            AssertEq(2, state.InitiativeOrder.Count);
            AssertEq(2, state.Combatants.Count);
        });

        Test("Combat-INV-03 duplicate combatant ids throw duplicate_id", () =>
        {
            AssertThrowsCode(() => Start(
            [
                Fighter("same", "lanternate", 3, 10),
                Fighter("same", "opposition", 8, 1),
            ], 1), "duplicate_id");
        });

        Test("Combat-INV-04 empty roster throws invalid_roster", () =>
        {
            AssertThrowsCode(() => Start([], 1), "invalid_roster");
        });

        Test("Combat-INV-05 encounter seed mix is masked seed XOR Fnv1a32(mapId); stored Seed is unmixed", () =>
        {
            const int seed = 7;
            const string mapId = "pier_nine_warehouse";
            var mixed = MixSeed(seed, mapId);
            AssertEq(3824648313u, mixed);
            AssertEq(3824648318u, TacticalLoop.Fnv1a32(mapId, Catalog()));
            var rng = new TurnOrderRng(mixed, Catalog());
            AssertEq(10, rng.Die(10));
            AssertEq(7, rng.Die(10));
            var state = Start([Fighter("acolyte_a", "lanternate", 3, 10), Fighter("knife_a", "opposition", 8, 1)], seed, mapId);
            AssertEq(seed, state.Seed);
            AssertEq(2975298835u, state.RngState);
            AssertEq(mapId, state.MapId);
        });

        Test("Combat-INV-06 initiative walks ordinal ids and draws one Die(10) each", () =>
        {
            var state = Start([Fighter("knife_a", "opposition", 8, 1), Fighter("acolyte_a", "lanternate", 3, 10)], 7);
            AssertEq(10, state.Combatants["acolyte_a"].InitiativeRoll);
            AssertEq(7, state.Combatants["knife_a"].InitiativeRoll);
            AssertEq(13, state.Combatants["acolyte_a"].Initiative);
            AssertEq(10, state.Combatants["knife_a"].Initiative);
            AssertEq(0, state.Combatants["acolyte_a"].InitiativeReroll);
        });

        Test("Combat-INV-06 read_the_room side stream draws three dice and keeps the third only when strictly greater", () =>
        {
            var withTalent = Fighter("acolyte_a", "lanternate", 3, 10);
            withTalent.Talents = ["read_the_room"];
            var state = Start([withTalent, Fighter("knife_a", "opposition", 8, 1)], 7);
            AssertEq(10, state.Combatants["acolyte_a"].InitiativeRoll);
            AssertEq(2, state.Combatants["acolyte_a"].InitiativeReroll);
            AssertEq(2975298835u, state.RngState);
            var side = new TurnOrderRng(MixSeed(7, "pier_nine_warehouse:acolyte_a:read_the_room"), Catalog());
            side.Die(10);
            side.Die(10);
            AssertEq(2, side.Die(10));
            var plain = Start([Fighter("acolyte_a", "lanternate", 3, 10), Fighter("knife_a", "opposition", 8, 1)], 7);
            AssertEq(plain.RngState, state.RngState);
        });

        Test("Combat-INV-07 initiative sort is score desc, agility desc, player faction first, unit id ordinal", () =>
        {
            var catalog = Catalog();
            AssertTrue(catalog.Root.GetProperty("initiative").GetProperty("tie_break").EnumerateArray()
                .Select(v => v.GetString()).SequenceEqual(["initiative", "agility", "player_faction_first", "unit_id"]));
            var state = Start([Fighter("acolyte_a", "lanternate", 3, 10), Fighter("knife_a", "opposition", 8, 1)], 7);
            AssertTrue(state.InitiativeOrder.SequenceEqual(["acolyte_a", "knife_a"]));
            AssertEq("acolyte_a", TacticalLoop.CurrentCombatant(state)!.Id);
            AssertEq(1, state.RoundNumber);
            AssertEq(0, state.TurnIndex);
        });

        Test("Combat-INV-07 equal scores prefer higher agility then player faction then ordinal id", () =>
        {
            LoopCombatant? found = null;
            TacticalEncounterState? tied = null;
            for (var seed = 1; seed <= 80; seed++)
            {
                var a = Fighter("acolyte_z", "lanternate", 3, 10, agility: 40);
                var b = Fighter("knife_a", "opposition", 8, 1, agility: 40);
                var state = Start([a, b], seed);
                if (state.Combatants["acolyte_z"].Initiative == state.Combatants["knife_a"].Initiative)
                {
                    tied = state;
                    found = state.Combatants["acolyte_z"];
                    break;
                }
            }
            AssertTrue(tied is not null, "need a seed with equal initiative scores");
            AssertEq("acolyte_z", tied!.InitiativeOrder[0]);
            AssertEq(found!.Agility, tied.Combatants["knife_a"].Agility);
        });

        Test("Combat-INV-01 INV-02 start log records map, unmixed seed, and order", () =>
        {
            var state = Start([Fighter("acolyte_a", "lanternate", 3, 10), Fighter("knife_a", "opposition", 8, 1)], 7);
            var start = state.CombatLog[0];
            AssertEq("encounter_start", Convert.ToString(start["type"]));
            AssertEq("pier_nine_warehouse", Convert.ToString(start["map_id"]));
            AssertEq(7, Convert.ToInt32(start["seed"]));
            var order = ((IEnumerable<object?>)start["order"]!).Select(v => Convert.ToString(v)).ToList();
            AssertTrue(order.SequenceEqual(state.InitiativeOrder));
        });

        return tests;
    }
}

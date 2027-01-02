using VesperInquest.Core;

static class RulesFacadeTests
{
    public static List<(string Name, Action Body)> Collect()
    {
        var tests = new List<(string, Action)>();
        void Test(string name, Action body) => tests.Add((name, body));

        Test("Rules-INV-72 RefreshStatus stays retreated; victory when no living enemies; defeat when no living players; last wick counts as living", () =>
        {
            var state = RulesHarness.Encounter(2, RulesHarness.Shooter(), RulesHarness.Target());
            state.Status = "retreated";
            RulesHarness.Eq("retreated", TacticalLoop.RefreshStatus(state, RulesHarness.TurnCatalog));
            state.Status = "active";
            state.Combatants["mark_a"].Wounds = 0;
            state.Combatants["mark_a"].Alive = false;
            RulesHarness.Eq("victory", TacticalLoop.RefreshStatus(state, RulesHarness.TurnCatalog));
            state.Status = "active";
            state.Combatants["mark_a"].Wounds = 10;
            state.Combatants["mark_a"].Alive = true;
            state.Combatants["acolyte_a"].Wounds = 0;
            state.Combatants["acolyte_a"].Alive = false;
            RulesHarness.Eq("defeat", TacticalLoop.RefreshStatus(state, RulesHarness.TurnCatalog));
            state.Status = "active";
            state.Combatants["acolyte_a"].Conditions.Add("last_wick_standing");
            state.Combatants["acolyte_a"].Alive = true;
            RulesHarness.Eq("active", TacticalLoop.RefreshStatus(state, RulesHarness.TurnCatalog));
        });

        Test("Rules-INV-73 CanMove is false when dead, at 0 wounds without last wick, or when a catalog condition forbids act or move", () =>
        {
            var catalog = RulesHarness.TurnCatalog;
            var unit = RulesHarness.Shooter();
            RulesHarness.True(TacticalLoop.CanMove(unit, catalog), "healthy can move");
            unit.Conditions.Add("stunned");
            RulesHarness.True(!TacticalLoop.CanMove(unit, catalog), "stunned cannot act");
            unit.Conditions.Clear();
            unit.Conditions.Add("prone");
            RulesHarness.True(!TacticalLoop.CanMove(unit, catalog), "prone cannot move");
            unit.Conditions.Clear();
            unit.Wounds = 0;
            RulesHarness.True(!TacticalLoop.CanMove(unit, catalog), "0 wounds without last wick");
            unit.Conditions.Add("last_wick_standing");
            RulesHarness.True(TacticalLoop.CanMove(unit, catalog), "last wick can still move if otherwise able");
            unit.Dead = true;
            unit.Alive = false;
            RulesHarness.True(!TacticalLoop.CanMove(unit, catalog), "dead cannot move");
        });

        Test("Rules-INV-74 HalfMovePoints is observable as board MovementPoints = max(minimum, agility bonus) after encounter start", () =>
        {
            var shooter = RulesHarness.Shooter();
            shooter.Agility = 41;
            var target = RulesHarness.Target();
            target.Agility = 5;
            var state = RulesHarness.Encounter(4, shooter, target);
            var minimum = RulesHarness.TurnCatalog.Rules.Movement.MinimumPoints;
            RulesHarness.Eq(Math.Max(minimum, TacticalLoop.CharacteristicBonus(41)), state.Board.Units["acolyte_a"].MovementPoints);
            RulesHarness.Eq(Math.Max(minimum, TacticalLoop.CharacteristicBonus(5)), state.Board.Units["mark_a"].MovementPoints);
            RulesHarness.Eq("acolyte_a", TacticalLoop.CurrentCombatant(state)!.Id == "acolyte_a" || TacticalLoop.CurrentCombatant(state)!.Id == "mark_a"
                ? TacticalLoop.CurrentCombatant(state)!.Id
                : "");
            RulesHarness.True(TacticalLoop.CurrentCombatant(state) is not null, "current combatant");
        });

        Test("Rules-INV-79 Core Rules assembly has no Godot reference", () =>
        {
            var refs = typeof(Dice).Assembly.GetReferencedAssemblies().Select(a => a.Name ?? "").ToList();
            RulesHarness.True(refs.All(name => !name.Contains("Godot", StringComparison.OrdinalIgnoreCase)), string.Join(",", refs));
            RulesHarness.True(typeof(Dice).Namespace == "VesperInquest.Core", "Dice stays in Core");
            RulesHarness.True(typeof(Powers).Namespace == "VesperInquest.Core", "Powers stays in Core");
        });

        Test("Rules-INV-78 FocusPower and ResolveFearTest ensure affliction state", () =>
        {
            var sheet = RulesHarness.Channeler(2, "wick_spark");
            sheet.Corruption = -4;
            sheet.Fracture = 140;
            Powers.FocusPower(RulesHarness.Stub(RulesHarness.D100(12).Concat([2]).ToArray()), sheet, "wick_spark", RulesHarness.Data);
            RulesHarness.Eq(0, sheet.Corruption);
            RulesHarness.Eq(100, sheet.Fracture);
            RulesHarness.True(sheet.MindShattered, "fracture 100 shatters");
            var fear = RulesHarness.Sheet(wp: 80);
            fear.Fracture = -2;
            Fracture.ResolveFearTest(RulesHarness.StubRolls(10), fear, 1, RulesHarness.Data);
            RulesHarness.Eq(0, fear.Fracture);
        });

        return tests;
    }
}

using System.Reflection;
using VesperInquest.Core;

/// <summary>Stream isolation, preserved bugs, architecture, and draw-count pins.</summary>
static class RngIsolationBugTests
{
    public static List<(string Name, Action Body)> RunAll()
    {
        var tests = new List<(string, Action)>();
        void Test(string name, Action body) => tests.Add((name, body));

        Test("Rng-INV-09 named LCG streams started from 42 do not share mutations", () =>
        {
            var encounter = new TurnOrderRng(42u, RngRefactorAssert.TurnOrder());
            var downtime = new LcgRng(42, RngRefactorAssert.DowntimeCatalogLive());
            var injected = new RandomRng(42);
            RngRefactorAssert.Eq(26, encounter.RandInt(1, 100));
            RngRefactorAssert.Eq(42u, downtime.State);
            RngRefactorAssert.Eq(67, injected.RandInt(1, 100));
            RngRefactorAssert.Eq(26, downtime.RandInt(1, 100));
            RngRefactorAssert.Eq(1083814273u, encounter.State);
            var chargen = CharGen.RollCharacteristics(RngRefactorAssert.Chargen(), "lantern_archive", seed: 42);
            RngRefactorAssert.Eq(3, ((List<int>)chargen["dice"]!)[0]);
            RngRefactorAssert.Eq(1083814273u, encounter.State);
            RngRefactorAssert.Eq(1083814273u, downtime.State);
        });

        Test("Rng-INV-30 preserved bug B08, fix later: two-draw d100 and shell one-draw d100 differ for seed 42", () =>
        {
            var order = new TurnOrderRng(42u, RngRefactorAssert.TurnOrder());
            var downtime = new LcgRng(42, RngRefactorAssert.DowntimeCatalogLive());
            var injected = new RandomRng(42);
            RngRefactorAssert.Eq(21, order.D100());
            RngRefactorAssert.Eq(21, Dice.RollD100(downtime));
            RngRefactorAssert.Eq(62, Dice.RollD100(injected));
            var shellState = Lcg.LcgNext(42u);
            var shellRoll = Lcg.RangeInclusive(shellState, 1, 100);
            RngRefactorAssert.Eq(26, shellRoll);
            RngRefactorAssert.True(shellRoll != 21, "shell one-draw map must stay distinct from TurnOrder D100");
            RngRefactorAssert.True(shellRoll != 62, "shell one-draw map must stay distinct from RandomRng two-draw");
        });

        Test("Rng-INV-30 preserved bug B10, fix later: ResolveAttack advances TurnOrderRng and leaves encounter RngState", () =>
        {
            var catalog = RngRefactorAssert.TurnOrder();
            var maps = TacticalGrid.LoadTacticalMaps();
            var state = TacticalLoop.StartTacticalEncounter("pier_nine_warehouse", TwoUnits(), 1, catalog, maps);
            var before = state.RngState;
            var rng = new TurnOrderRng(state.RngState, catalog);
            var shot = TacticalLoop.ResolveAttack(state, "acolyte_a", "mark_a", rng, catalog, maps, melee: false, reaction: "");
            RngRefactorAssert.Eq(before, state.RngState, "ResolveAttack must not write encounter rng_state");
            RngRefactorAssert.True(rng.State != before, "the passed TurnOrderRng still advances");
            var replay = new TurnOrderRng(before, catalog);
            RngRefactorAssert.Eq(replay.D100(), shot.Roll);
        });

        Test("Rng-INV-30 preserved bug B09, fix later: a TurnOrderRng built from a raw uint is an independent fork", () =>
        {
            var catalog = RngRefactorAssert.TurnOrder();
            var action = new TurnOrderRng(42u, catalog);
            var stale = 42u;
            RngRefactorAssert.Eq(21, action.D100());
            var fork = new TurnOrderRng(stale, catalog);
            RngRefactorAssert.Eq(21, fork.D100(), "fork from the pre-action state repeats the same d100");
            RngRefactorAssert.Eq(378494188u, action.State);
            RngRefactorAssert.Eq(378494188u, fork.State);
            RngRefactorAssert.Eq(53, action.D100());
            RngRefactorAssert.Eq(378494188u, fork.State, "later action draws do not move the unused fork");
        });

        Test("Rng-INV-30 preserved bug B46, fix later: calling ResolveAttack directly never writes state.RngState", () =>
        {
            var catalog = RngRefactorAssert.TurnOrder();
            var maps = TacticalGrid.LoadTacticalMaps();
            var state = TacticalLoop.StartTacticalEncounter("pier_nine_warehouse", TwoUnits(), 7, catalog, maps);
            var snapshot = state.RngState;
            for (var i = 0; i < 3; i++)
            {
                var rng = new TurnOrderRng(state.RngState, catalog);
                TacticalLoop.ResolveAttack(state, "acolyte_a", "mark_a", rng, catalog, maps, melee: false, reaction: "");
                RngRefactorAssert.Eq(snapshot, state.RngState, $"direct ResolveAttack {i} left rng_state stale");
            }
        });

        Test("Rng-INV-07 Dice.RollDie uses one inclusive RandInt and rejects sides below 2", () =>
        {
            var recording = new RecordingRng(new LcgRng(42, RngRefactorAssert.DowntimeCatalogLive()));
            RngRefactorAssert.Eq(3, Dice.RollDie(recording, 10));
            RngRefactorAssert.Eq(1, recording.Calls);
            RngRefactorAssert.Eq(1, recording.Draws[0].Min);
            RngRefactorAssert.Eq(10, recording.Draws[0].Max);
            var ex = RngRefactorAssert.ThrowsExact<ArgumentOutOfRangeException>(() => Dice.RollDie(recording, 1));
            RngRefactorAssert.Eq("sides", ex.ParamName);
            RngRefactorAssert.True(ex.Message.StartsWith("die must have at least 2 sides", StringComparison.Ordinal));
            RngRefactorAssert.Eq(1, recording.Calls, "rejected RollDie must not draw");
        });

        Test("Rng-INV-25 Core assembly that owns Lcg has no Godot reference", () =>
        {
            var core = typeof(Lcg).Assembly;
            RngRefactorAssert.Eq("VesperInquest.Core", core.GetName().Name);
            foreach (var referenced in core.GetReferencedAssemblies())
            {
                RngRefactorAssert.True(
                    referenced.Name is null || !referenced.Name.Contains("Godot", StringComparison.OrdinalIgnoreCase),
                    "unexpected Godot reference " + referenced.Name);
            }
            RngRefactorAssert.Eq("VesperInquest.Core", typeof(IRng).Namespace);
            RngRefactorAssert.Eq("VesperInquest.Core", typeof(RandomRng).Namespace);
            RngRefactorAssert.Eq("VesperInquest.Core", typeof(TurnOrderRng).Namespace);
            RngRefactorAssert.Eq("VesperInquest.Core", typeof(LcgRng).Namespace);
        });

        Test("Rng-INV-26 draw methods return integers and write no console log lines", () =>
        {
            var stdout = Console.Out;
            var stderr = Console.Error;
            var outWriter = new StringWriter();
            var errWriter = new StringWriter();
            Console.SetOut(outWriter);
            Console.SetError(errWriter);
            try
            {
                var order = new TurnOrderRng(42u, RngRefactorAssert.TurnOrder());
                RngRefactorAssert.Eq(26, order.RandInt(1, 100));
                RngRefactorAssert.Eq(6, order.D100());
                var downtime = new LcgRng(42, RngRefactorAssert.DowntimeCatalogLive());
                RngRefactorAssert.Eq(26, downtime.RandInt(1, 100));
                var injected = new RandomRng(42);
                RngRefactorAssert.Eq(67, injected.RandInt(1, 100));
                RngRefactorAssert.Eq(1013904223u, Lcg.LcgNext(0u));
            }
            finally
            {
                Console.SetOut(stdout);
                Console.SetError(stderr);
            }
            RngRefactorAssert.Eq("", outWriter.ToString());
            RngRefactorAssert.Eq("", errWriter.ToString());
        });

        Test("Rng-INV-30 preserved bug B38, fix later: Dice and TacticalLoop keep duplicate CharacteristicBonus methods", () =>
        {
            foreach (var value in new[] { 1, 10, 11, 45, 60, 100 })
            {
                var dice = Dice.CharacteristicBonus(value);
                var loop = TacticalLoop.CharacteristicBonus(value);
                RngRefactorAssert.Eq((value - 1) / 10, dice, $"Dice bonus {value}");
                RngRefactorAssert.Eq(dice, loop, $"duplicate bonus {value}");
            }
            RngRefactorAssert.Throws<ArgumentOutOfRangeException>(() => Dice.CharacteristicBonus(0));
            var loopEx = RngRefactorAssert.ThrowsExact<TacticalLoopException>(() => TacticalLoop.CharacteristicBonus(0));
            RngRefactorAssert.Eq("invalid_characteristic", loopEx.Code);
            var diceMethod = typeof(Dice).GetMethod(nameof(Dice.CharacteristicBonus), BindingFlags.Public | BindingFlags.Static);
            var loopMethod = typeof(TacticalLoop).GetMethod(nameof(TacticalLoop.CharacteristicBonus), BindingFlags.Public | BindingFlags.Static);
            RngRefactorAssert.True(diceMethod is not null && loopMethod is not null, "both CharacteristicBonus methods remain");
            RngRefactorAssert.True(diceMethod != loopMethod);
        });

        Test("Rng-INV-07 downtime two-draw d100 matches Dice.RollD100 on the same LcgRng sequence", () =>
        {
            var a = new LcgRng(7, RngRefactorAssert.DowntimeCatalogLive());
            var b = new LcgRng(7, RngRefactorAssert.DowntimeCatalogLive());
            var recording = new RecordingRng(a);
            var roll = Dice.RollD100(recording);
            RngRefactorAssert.Eq(2, recording.Calls);
            var tens = b.RandInt(0, 9);
            var units = b.RandInt(1, 10);
            RngRefactorAssert.Eq(tens * 10 + units, roll);
            RngRefactorAssert.True(roll is >= 1 and <= 100);
        });

        return tests;
    }

    static List<LoopCombatant> TwoUnits() =>
    [
        new LoopCombatant
        {
            Id = "acolyte_a", Faction = "lanternate", Agility = 40, Melee = 40, Marksmanship = 99, Tgh = 35,
            Wounds = 20, WoundsMax = 20, Armour = 0, WeaponDamageSides = 10, WeaponBonus = 4,
            WeaponPen = 0, WeaponRange = 24, WeaponClip = 10, Ammo = 10, ReloadActions = 1,
            X = 3, Y = 5, Facing = "n",
        },
        new LoopCombatant
        {
            Id = "mark_a", Faction = "opposition", Agility = 20, Melee = 20, Marksmanship = 20, Tgh = 11,
            Wounds = 40, WoundsMax = 40, Armour = 0, WeaponDamageSides = 10, WeaponBonus = 0,
            WeaponPen = 0, WeaponRange = 1, X = 3, Y = 2, Facing = "s",
        },
    ];
}

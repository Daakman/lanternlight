using System.Text.Json;
using System.Text.Json.Nodes;
using VesperInquest.Core;

/// <summary>Encounter TurnOrderRng sequences, restore, guards, and d100 draws.</summary>
static class RngTurnOrderStreamTests
{
    public static List<(string Name, Action Body)> RunAll()
    {
        var tests = new List<(string, Action)>();
        void Test(string name, Action body) => tests.Add((name, body));

        Test("Rng-INV-05 Rng-INV-32 TurnOrderRng advances then maps RandInt(1,100)", () =>
        {
            var catalog = RngRefactorAssert.TurnOrder();
            AssertRandInt(catalog, 0u, [24, 28, 82, 67, 39, 63, 35, 65],
                [1013904223u, 1196435762u, 3519870697u, 2868466484u, 1649599747u, 2670642822u, 1476291629u, 2748932008u]);
            AssertRandInt(catalog, 1u, [24, 37, 51, 71, 6, 37, 78, 56],
                [1015568748u, 1586005467u, 2165703038u, 3027450565u, 217083232u, 1587069247u, 3327581586u, 2388811721u]);
            AssertRandInt(catalog, 42u, [26, 9, 58, 23, 38, 3, 45, 12],
                [1083814273u, 378494188u, 2479403867u, 955863294u, 1613448261u, 110225632u, 1921058495u, 508781842u]);
            AssertRandInt(catalog, 4294967295u, [24, 19, 14, 64, 72, 88, 92, 73],
                [1012239698u, 806866057u, 579071060u, 2709482403u, 3082116262u, 3754216397u, 3919968968u, 3109052295u]);
        });

        Test("Rng-INV-07 TurnOrderRng.D100 is two draws tens 0-9 then units 1-10", () =>
        {
            var catalog = RngRefactorAssert.TurnOrder();
            AssertD100(catalog, 0u, [23, 87, 37, 37, 56, 78], 3167820124u);
            AssertD100(catalog, 1u, [24, 58, 4, 76, 7, 25], 1814098701u);
            AssertD100(catalog, 42u, [21, 53, 31, 42, 90, 85], 2146095206u);

            var rng = new TurnOrderRng(42u, catalog);
            var tens = rng.RandInt(0, 9);
            var units = rng.RandInt(1, 10);
            RngRefactorAssert.Eq(2, tens);
            RngRefactorAssert.Eq(1, units);
            RngRefactorAssert.Eq(21, tens * 10 + units);
            var replay = new TurnOrderRng(42u, catalog);
            RngRefactorAssert.Eq(21, replay.D100());
            RngRefactorAssert.Eq(378494188u, replay.State);
        });

        Test("Rng-INV-07 TurnOrderRng.D100 can produce 1 and 100 at the degree edges", () =>
        {
            var catalog = RngRefactorAssert.TurnOrder();
            var seen = new HashSet<int>();
            for (uint seed = 0; seed < 400; seed++)
            {
                var rng = new TurnOrderRng(seed, catalog);
                for (var i = 0; i < 20; i++)
                {
                    var roll = rng.D100();
                    RngRefactorAssert.True(roll is >= 1 and <= 100, $"d100 out of range {roll}");
                    seen.Add(roll);
                }
            }
            RngRefactorAssert.True(seen.Contains(1), "d100 never produced 1");
            RngRefactorAssert.True(seen.Contains(100), "d100 never produced 100");
            RngRefactorAssert.True(seen.Contains(50), "d100 never produced 50");
        });

        Test("Rng-INV-06 TurnOrderRng.RandInt is inclusive on both ends", () =>
        {
            var catalog = RngRefactorAssert.TurnOrder();
            var rng = new TurnOrderRng(42u, catalog);
            for (var i = 0; i < 64; i++)
            {
                var value = rng.RandInt(3, 3);
                RngRefactorAssert.Eq(3, value);
            }
            rng = new TurnOrderRng(4294967295u, catalog);
            RngRefactorAssert.Eq(3, rng.Die(10), "uint.MaxValue advances then maps d10 to 3");
            rng.State = 4294967295u;
            RngRefactorAssert.Eq(10, Lcg.RangeInclusive(4294967295u, 1, 10), "pre-advance max state maps to 10");
        });

        Test("Rng-INV-10 reconstructing TurnOrderRng from State continues the same sequence", () =>
        {
            var catalog = RngRefactorAssert.TurnOrder();
            var live = new TurnOrderRng(42u, catalog);
            RngRefactorAssert.Eq(26, live.RandInt(1, 100));
            RngRefactorAssert.Eq(9, live.RandInt(1, 100));
            var saved = live.State;
            RngRefactorAssert.Eq(378494188u, saved);
            var restored = new TurnOrderRng(saved, catalog);
            RngRefactorAssert.Eq(58, restored.RandInt(1, 100));
            RngRefactorAssert.Eq(23, restored.RandInt(1, 100));
            RngRefactorAssert.Eq(955863294u, restored.State);
            RngRefactorAssert.Eq(58, live.RandInt(1, 100));
        });

        Test("Rng-INV-10 two TurnOrderRng instances with the same start state are independent copies", () =>
        {
            var catalog = RngRefactorAssert.TurnOrder();
            var a = new TurnOrderRng(42u, catalog);
            var b = new TurnOrderRng(42u, catalog);
            RngRefactorAssert.Eq(26, a.RandInt(1, 100));
            RngRefactorAssert.Eq(1083814273u, a.State);
            RngRefactorAssert.Eq(42u, b.State);
            RngRefactorAssert.Eq(26, b.RandInt(1, 100));
            RngRefactorAssert.Eq(9, a.RandInt(1, 100));
            RngRefactorAssert.Eq(9, b.RandInt(1, 100));
        });

        Test("Rng-INV-17 inverted TurnOrderRng.RandInt throws invalid_rng and leaves State unchanged", () =>
        {
            var catalog = RngRefactorAssert.TurnOrder();
            var rng = new TurnOrderRng(42u, catalog);
            var ex = RngRefactorAssert.ThrowsExact<TacticalLoopException>(() => rng.RandInt(5, 4));
            RngRefactorAssert.Eq("invalid_rng", ex.Code);
            RngRefactorAssert.Eq("randint bounds are inverted", ex.Message);
            RngRefactorAssert.Eq(42u, rng.State);
            RngRefactorAssert.Eq(26, rng.RandInt(1, 100), "next successful draw still uses the original state");
        });

        Test("Rng-INV-19 TurnOrderRng.Die rejects sides below 2 and does not advance State", () =>
        {
            var catalog = RngRefactorAssert.TurnOrder();
            var rng = new TurnOrderRng(42u, catalog);
            foreach (var sides in new[] { 1, 0, -3 })
            {
                var ex = RngRefactorAssert.ThrowsExact<TacticalLoopException>(() => rng.Die(sides));
                RngRefactorAssert.Eq("invalid_rng", ex.Code);
                RngRefactorAssert.Eq("die must have at least 2 sides", ex.Message);
                RngRefactorAssert.Eq(42u, rng.State, $"sides {sides}");
            }
            RngRefactorAssert.Eq(3, rng.D10());
            RngRefactorAssert.Eq(1, rng.Die(10));
            RngRefactorAssert.Eq(6, rng.D10());
            RngRefactorAssert.Eq(3, rng.Die(10));
        });

        Test("Rng-INV-29 TurnOrderRng.State setter replaces state with no mask", () =>
        {
            var catalog = RngRefactorAssert.TurnOrder();
            var rng = new TurnOrderRng(1u, catalog);
            rng.State = 42u;
            RngRefactorAssert.Eq(42u, rng.State);
            RngRefactorAssert.Eq(26, rng.RandInt(1, 100));
            rng.State = 4294967295u;
            RngRefactorAssert.Eq(24, rng.RandInt(1, 100));
        });

        Test("Rng-INV-20 TurnOrderRng reads modulus_mask at construction and ignores catalog LCG constants at draw time", () =>
        {
            var node = JsonNode.Parse(File.ReadAllText(Path.Combine(TestPaths.FindDataDir(), "turn_order.json")))!.AsObject();
            node["lcg"]!["modulus_mask"] = 255;
            node["lcg"]!["multiplier"] = 1;
            node["lcg"]!["increment"] = 1;
            var payload = JsonSerializer.SerializeToElement(node);
            var catalog = new TurnOrderCatalog(payload, TurnOrderRules.Parse(payload));
            var rng = new TurnOrderRng(300u, catalog);
            RngRefactorAssert.Eq(44u, rng.State, "constructor applies mask 255");
            var value = rng.RandInt(1, 100);
            RngRefactorAssert.Eq(1087143323u, rng.State, "draw still uses Lcg.LcgNext, not catalog multiplier 1");
            RngRefactorAssert.Eq(26, value);
        });

        Test("Rng-INV-32 successful RandInt State equals LcgNext of the previous state", () =>
        {
            var catalog = RngRefactorAssert.TurnOrder();
            var rng = new TurnOrderRng(42u, catalog);
            var previous = rng.State;
            var value = rng.RandInt(1, 100);
            RngRefactorAssert.Eq(Lcg.LcgNext(previous), rng.State);
            RngRefactorAssert.Eq(Lcg.RangeInclusive(rng.State, 1, 100), value);
        });

        return tests;
    }

    static void AssertRandInt(TurnOrderCatalog catalog, uint seed, int[] values, uint[] states)
    {
        var rng = new TurnOrderRng(seed, catalog);
        RngRefactorAssert.Eq(seed, rng.State, $"constructor state seed {seed}");
        for (var i = 0; i < values.Length; i++)
        {
            RngRefactorAssert.Eq(values[i], rng.RandInt(1, 100), $"seed {seed} value {i}");
            RngRefactorAssert.Eq(states[i], rng.State, $"seed {seed} state {i}");
        }
    }

    static void AssertD100(TurnOrderCatalog catalog, uint seed, int[] expected, uint finalState)
    {
        var rng = new TurnOrderRng(seed, catalog);
        var got = new int[expected.Length];
        for (var i = 0; i < expected.Length; i++)
            got[i] = rng.D100();
        RngRefactorAssert.Sequence(expected, got, $"D100 seed {seed}");
        RngRefactorAssert.Eq(finalState, rng.State, $"D100 seed {seed} final state");
    }
}

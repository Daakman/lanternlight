using System.Text.Json;
using System.Text.Json.Nodes;
using VesperInquest.Core;

/// <summary>Downtime LcgRng and injected RandomRng contracts.</summary>
static class RngDowntimeInjectedTests
{
    public static List<(string Name, Action Body)> RunAll()
    {
        var tests = new List<(string, Action)>();
        void Test(string name, Action body) => tests.Add((name, body));

        Test("Rng-INV-05 LcgRng advances then maps the same sequence as TurnOrderRng for live mask", () =>
        {
            var catalog = RngRefactorAssert.DowntimeCatalogLive();
            AssertLcgRng(catalog, 0, [24, 28, 82, 67, 39, 63, 35, 65],
                [1013904223u, 1196435762u, 3519870697u, 2868466484u, 1649599747u, 2670642822u, 1476291629u, 2748932008u]);
            AssertLcgRng(catalog, 1, [24, 37, 51, 71, 6, 37, 78, 56],
                [1015568748u, 1586005467u, 2165703038u, 3027450565u, 217083232u, 1587069247u, 3327581586u, 2388811721u]);
            AssertLcgRng(catalog, 42, [26, 9, 58, 23, 38, 3, 45, 12],
                [1083814273u, 378494188u, 2479403867u, 955863294u, 1613448261u, 110225632u, 1921058495u, 508781842u]);
            AssertLcgRng(catalog, -1, [24, 19, 14, 64, 72, 88, 92, 73],
                [1012239698u, 806866057u, 579071060u, 2709482403u, 3082116262u, 3754216397u, 3919968968u, 3109052295u]);
        });

        Test("Rng-INV-07 Dice.RollD100 on LcgRng uses two draws and matches TurnOrderRng.D100", () =>
        {
            var downtime = RngRefactorAssert.DowntimeCatalogLive();
            var turn = RngRefactorAssert.TurnOrder();
            var lcg = new LcgRng(42, downtime);
            var order = new TurnOrderRng(42u, turn);
            var recording = new RecordingRng(lcg);
            RngRefactorAssert.Eq(21, Dice.RollD100(recording));
            RngRefactorAssert.Eq(2, recording.Calls, "two-draw d100");
            RngRefactorAssert.Eq(0, recording.Draws[0].Min);
            RngRefactorAssert.Eq(9, recording.Draws[0].Max);
            RngRefactorAssert.Eq(1, recording.Draws[1].Min);
            RngRefactorAssert.Eq(10, recording.Draws[1].Max);
            RngRefactorAssert.Eq(21, order.D100());
            RngRefactorAssert.Eq(53, Dice.RollD100(lcg));
            RngRefactorAssert.Eq(53, order.D100());
            RngRefactorAssert.Eq(order.State, lcg.State);
        });

        Test("Rng-INV-18 inverted LcgRng.RandInt throws DowntimeException and leaves State unchanged", () =>
        {
            var rng = new LcgRng(42, RngRefactorAssert.DowntimeCatalogLive());
            var ex = RngRefactorAssert.ThrowsExact<DowntimeException>(() => rng.RandInt(9, 8));
            RngRefactorAssert.Eq("invalid_rng", ex.Code);
            RngRefactorAssert.Eq("randint bounds are inverted", ex.Message);
            RngRefactorAssert.Eq(42u, rng.State);
            RngRefactorAssert.Eq(26, rng.RandInt(1, 100));
        });

        Test("Rng-INV-29 LcgRng.State setter restores a later draw", () =>
        {
            var rng = new LcgRng(1, RngRefactorAssert.DowntimeCatalogLive());
            rng.State = 42u;
            RngRefactorAssert.Eq(26, rng.RandInt(1, 100));
            var snapshot = rng.State;
            RngRefactorAssert.Eq(9, rng.RandInt(1, 100));
            rng.State = snapshot;
            RngRefactorAssert.Eq(9, rng.RandInt(1, 100));
        });

        Test("Rng-INV-20 LcgRng masks the int seed and ignores catalog multiplier at draw time", () =>
        {
            var node = JsonNode.Parse(File.ReadAllText(Path.Combine(TestPaths.FindDataDir(), "downtime.json")))!.AsObject();
            node["lcg"]!["modulus_mask"] = 255;
            node["lcg"]!["multiplier"] = 99;
            node["lcg"]!["increment"] = 7;
            var catalog = new DowntimeCatalog(JsonSerializer.SerializeToElement(node));
            var rng = new LcgRng(300, catalog);
            RngRefactorAssert.Eq(44u, rng.State);
            RngRefactorAssert.Eq(26, rng.RandInt(1, 100));
            RngRefactorAssert.Eq(1087143323u, rng.State);
            var wrapped = new LcgRng(-1, catalog);
            RngRefactorAssert.Eq(255u, wrapped.State, "(uint)-1 & 255");
        });

        Test("Rng-INV-16 seeded RandomRng repeats System.Random Next(min, max+1)", () =>
        {
            AssertRandom(0, [73, 82, 77, 56, 21, 56, 91, 45]);
            AssertRandom(1, [25, 12, 47, 78, 66, 44, 36, 95]);
            AssertRandom(42, [67, 15, 13, 53, 17, 27, 73, 52]);
            var a = new RandomRng(42);
            var b = new RandomRng(42);
            for (var i = 0; i < 8; i++)
                RngRefactorAssert.Eq(a.RandInt(1, 100), b.RandInt(1, 100), $"repeat {i}");
            var oracle = new Random(42);
            var rng = new RandomRng(42);
            RngRefactorAssert.Eq(oracle.Next(1, 6), rng.RandInt(1, 5));
            RngRefactorAssert.Eq(oracle.Next(1, 11), rng.RandInt(1, 10));
            RngRefactorAssert.Eq(oracle.Next(1, 101), rng.RandInt(1, 100));
        });

        Test("Rng-INV-16 RandomRng.RandInt inclusive bounds include min and max", () =>
        {
            var rng = new RandomRng(42);
            for (var i = 0; i < 16; i++)
                RngRefactorAssert.Eq(4, rng.RandInt(4, 4));
            rng = new RandomRng(42);
            var seenMin = false;
            var seenMax = false;
            for (var i = 0; i < 200; i++)
            {
                var value = rng.RandInt(1, 2);
                RngRefactorAssert.True(value is 1 or 2, $"inclusive 1..2 got {value}");
                seenMin |= value == 1;
                seenMax |= value == 2;
            }
            RngRefactorAssert.True(seenMin && seenMax, "seeded RandomRng must hit both inclusive ends of 1..2");
        });

        Test("Rng-INV-16 RandomRng rejects inverted bounds and maxInclusive int.MaxValue overflow", () =>
        {
            var rng = new RandomRng(1);
            RngRefactorAssert.Throws<ArgumentOutOfRangeException>(() => rng.RandInt(5, 3));
            rng = new RandomRng(1);
            RngRefactorAssert.Throws<ArgumentOutOfRangeException>(() => rng.RandInt(0, int.MaxValue));
        });

        Test("Rng-INV-15 preserved bug B34, fix later: unseeded RandomRng uses time-based Random", () =>
        {
            var unseeded = new RandomRng();
            var alsoUnseeded = new RandomRng(null);
            for (var i = 0; i < 8; i++)
            {
                var a = unseeded.RandInt(1, 100);
                var b = alsoUnseeded.RandInt(1, 100);
                RngRefactorAssert.True(a is >= 1 and <= 100, $"unseeded value {a}");
                RngRefactorAssert.True(b is >= 1 and <= 100, $"null-seed value {b}");
            }
            var seeded = new RandomRng(42);
            RngRefactorAssert.Eq(67, seeded.RandInt(1, 100), "seeded path stays deterministic beside B34");
        });

        Test("Rng-INV-06 IRng.RandInt inclusive contract holds for LcgRng and RandomRng", () =>
        {
            IRng downtime = new LcgRng(42, RngRefactorAssert.DowntimeCatalogLive());
            IRng injected = new RandomRng(42);
            RngRefactorAssert.Eq(26, downtime.RandInt(1, 100));
            RngRefactorAssert.Eq(67, injected.RandInt(1, 100));
            RngRefactorAssert.Eq(3, downtime.RandInt(3, 3));
            RngRefactorAssert.Eq(4, injected.RandInt(4, 4));
        });

        return tests;
    }

    static void AssertLcgRng(DowntimeCatalog catalog, int seed, int[] values, uint[] states)
    {
        var rng = new LcgRng(seed, catalog);
        RngRefactorAssert.Eq(unchecked((uint)seed), rng.State, $"LcgRng seed {seed} constructor");
        for (var i = 0; i < values.Length; i++)
        {
            RngRefactorAssert.Eq(values[i], rng.RandInt(1, 100), $"LcgRng seed {seed} value {i}");
            RngRefactorAssert.Eq(states[i], rng.State, $"LcgRng seed {seed} state {i}");
        }
    }

    static void AssertRandom(int seed, int[] expected)
    {
        var rng = new RandomRng(seed);
        var got = new int[expected.Length];
        for (var i = 0; i < expected.Length; i++)
            got[i] = rng.RandInt(1, 100);
        RngRefactorAssert.Sequence(expected, got, $"RandomRng({seed})");
    }
}

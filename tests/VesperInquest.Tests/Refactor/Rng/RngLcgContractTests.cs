using VesperInquest.Core;

/// <summary>Pins the shared LCG, FNV-1a, and inclusive range map (Rng-INV-01..04).</summary>
static class RngLcgContractTests
{
    public static List<(string Name, Action Body)> RunAll()
    {
        var tests = new List<(string, Action)>();
        void Test(string name, Action body) => tests.Add((name, body));

        Test("Rng-INV-01 Lcg constants match the locked 32-bit model", () =>
        {
            RngRefactorAssert.Eq(1664525u, Lcg.Multiplier);
            RngRefactorAssert.Eq(1013904223u, Lcg.Increment);
            RngRefactorAssert.Eq(2166136261u, Lcg.FnvOffset);
            RngRefactorAssert.Eq(16777619u, Lcg.FnvPrime);
        });

        Test("Rng-INV-02 LcgNext matches unchecked multiply-add for table states", () =>
        {
            (uint State, uint Expected)[] rows =
            [
                (0u, 1013904223u),
                (1u, 1015568748u),
                (2u, 1017233273u),
                (42u, 1083814273u),
                (1664525u, 1403473928u),
                (1013904223u, 1196435762u),
                (2147483647u, 3159723346u),
                (2147483648u, 3161387871u),
                (4294967295u, 1012239698u),
            ];
            foreach (var (state, expected) in rows)
            {
                RngRefactorAssert.Eq(expected, Lcg.LcgNext(state), $"LcgNext({state})");
                RngRefactorAssert.Eq(unchecked(1664525u * state + 1013904223u), Lcg.LcgNext(state));
            }
        });

        Test("Rng-INV-02 LcgNext first eight states from seeds 0, 1, 42, and uint.MaxValue", () =>
        {
            AssertStates(0u, [1013904223u, 1196435762u, 3519870697u, 2868466484u, 1649599747u, 2670642822u, 1476291629u, 2748932008u]);
            AssertStates(1u, [1015568748u, 1586005467u, 2165703038u, 3027450565u, 217083232u, 1587069247u, 3327581586u, 2388811721u]);
            AssertStates(42u, [1083814273u, 378494188u, 2479403867u, 955863294u, 1613448261u, 110225632u, 1921058495u, 508781842u]);
            AssertStates(4294967295u, [1012239698u, 806866057u, 579071060u, 2709482403u, 3082116262u, 3754216397u, 3919968968u, 3109052295u]);
        });

        Test("Rng-INV-03 Fnv1a32 hashes UTF-16 code units and empty string is the offset basis", () =>
        {
            RngRefactorAssert.Eq(2166136261u, Lcg.Fnv1a32(""));
            RngRefactorAssert.Eq(3826002220u, Lcg.Fnv1a32("a"));
            RngRefactorAssert.Eq(3289118412u, Lcg.Fnv1a32("A"));
            RngRefactorAssert.Eq(3824648318u, Lcg.Fnv1a32("pier_nine_warehouse"));
            RngRefactorAssert.Eq(59493352u, Lcg.Fnv1a32("Acolyte Vale"));
            RngRefactorAssert.Eq(702592551u, Lcg.Fnv1a32("hollow_cult"));
            RngRefactorAssert.Eq(1771169615u, Lcg.Fnv1a32("emberreach"));
            RngRefactorAssert.Eq(3148958486u, Lcg.Fnv1a32("emberreach:0:affliction"));
            RngRefactorAssert.Eq(1812687940u, Lcg.Fnv1a32("\u00e9"));
            RngRefactorAssert.Eq(3409036472u, Lcg.Fnv1a32("\U0001F600"));
            var manual = 2166136261u;
            foreach (var ch in "\U0001F600")
            {
                manual ^= ch;
                manual *= 16777619u;
            }
            RngRefactorAssert.Eq(manual, Lcg.Fnv1a32("\U0001F600"), "surrogate pair uses two UTF-16 chars");
        });

        Test("Rng-INV-03 Fnv1a32 of null throws NullReferenceException", () =>
        {
            RngRefactorAssert.Throws<NullReferenceException>(() => Lcg.Fnv1a32(null!), "null FNV");
        });

        Test("Rng-INV-04 RangeInclusive uses the multiply-high formula at span edges", () =>
        {
            (uint State, int Min, int Max, int Expected)[] rows =
            [
                (0u, 1, 1, 1),
                (0u, 1, 100, 1),
                (0u, 0, 9, 0),
                (0u, 1, 10, 1),
                (0u, 5, 5, 5),
                (0u, -3, 3, -3),
                (1u, 1, 100, 1),
                (42u, 1, 100, 1),
                (42u, 5, 5, 5),
                (1013904223u, 1, 100, 24),
                (1013904223u, 0, 9, 2),
                (1013904223u, 1, 10, 3),
                (1013904223u, -3, 3, -2),
                (4294967295u, 1, 100, 100),
                (4294967295u, 0, 9, 9),
                (4294967295u, 1, 10, 10),
                (4294967295u, -3, 3, 3),
                (4294967295u, 5, 5, 5),
            ];
            foreach (var (state, min, max, expected) in rows)
            {
                RngRefactorAssert.Eq(expected, Lcg.RangeInclusive(state, min, max), $"RangeInclusive({state},{min},{max})");
                var span = (uint)(max - min + 1);
                var formula = min + (int)(((ulong)state * span) >> 32);
                RngRefactorAssert.Eq(formula, Lcg.RangeInclusive(state, min, max));
            }
        });

        Test("Rng-INV-04 RangeInclusive span of 1 always returns the single bound", () =>
        {
            foreach (var state in new uint[] { 0, 1, 42, 1013904223, 4294967295 })
                RngRefactorAssert.Eq(7, Lcg.RangeInclusive(state, 7, 7), $"span1 state {state}");
        });

        Test("Rng-INV-04 RangeInclusive does not clamp inverted bounds", () =>
        {
            RngRefactorAssert.Eq(46, Lcg.RangeInclusive(42u, 5, 3), "inverted bounds follow the current formula");
        });

        return tests;
    }

    static void AssertStates(uint seed, uint[] expected)
    {
        var state = seed;
        for (var i = 0; i < expected.Length; i++)
        {
            state = Lcg.LcgNext(state);
            RngRefactorAssert.Eq(expected[i], state, $"seed {seed} draw {i + 1}");
        }
    }
}

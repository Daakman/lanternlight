using VesperInquest.Core;

static class AmmoDisplayLayoutTests
{
    public static List<(string Name, Action Body)> RunAll()
    {
        var tests = new List<(string, Action)>();
        void Test(string name, Action body) => tests.Add((name, body));

        static void Eq<T>(T expected, T actual, string what = "")
        {
            if (!EqualityComparer<T>.Default.Equals(expected, actual))
                throw new InvalidOperationException($"{what} expected {expected}, got {actual}");
        }
        static void True(bool condition, string what = "")
        {
            if (!condition) throw new InvalidOperationException(what is { Length: > 0 } w ? w : "expected true");
        }
        static void Near(float expected, float actual, string what)
        {
            if (Math.Abs(expected - actual) > 0.001f)
                throw new InvalidOperationException($"{what} expected {expected}, got {actual}");
        }

        Test("ammo pips up to 8 stay on one centred row", () =>
        {
            var display = AmmoDisplayLayout.Layout(5, 8);
            True(!display.UseBarAndCount, "8-round magazine should draw pips");
            Eq(8, display.Pips.Count);
            True(display.Pips.All(pip => pip.Y == AmmoDisplayLayout.TopY), "single row expected");
            Eq(5, display.Pips.Count(pip => pip.Filled));
            True(display.Pips.Take(5).All(pip => pip.Filled), "filled pips should be first");
            True(display.Pips.Skip(5).All(pip => !pip.Filled), "empty pips should trail");
            Near(-15.5f, display.Pips[0].X, "first pip x");
            Near(12.5f, display.Pips[^1].X, "last pip x");
        });

        Test("ammo pips over 8 wrap into a second row", () =>
        {
            var display = AmmoDisplayLayout.Layout(12, 12);
            True(!display.UseBarAndCount, "12-round magazine should draw pips");
            Eq(12, display.Pips.Count);
            Eq(8, display.Pips.Count(pip => pip.Y == AmmoDisplayLayout.TopY));
            Eq(4, display.Pips.Count(pip => pip.Y == AmmoDisplayLayout.TopY + AmmoDisplayLayout.RowPitch));
            Eq(12, display.Pips.Count(pip => pip.Filled));
            // Second row is centred on its own four pips.
            Near(-7.5f, display.Pips[8].X, "second row first pip x");
            Near(4.5f, display.Pips[^1].X, "second row last pip x");
        });

        Test("ammo pips for 16 rounds fill two rows and stay inside the token", () =>
        {
            var display = AmmoDisplayLayout.Layout(16, 16);
            Eq(16, display.Pips.Count);
            True(display.Pips.All(pip => pip.X >= -16f && pip.X + AmmoDisplayLayout.PipWidth <= 16f),
                "pips must stay within the 32 px token footprint");
            True(display.Pips.All(pip => pip.Y >= AmmoDisplayLayout.TopY
                && pip.Y + AmmoDisplayLayout.PipHeight <= AmmoDisplayLayout.TopY + AmmoDisplayLayout.RowPitch + AmmoDisplayLayout.PipHeight),
                "two pip rows only");
        });

        Test("ammo over 16 rounds uses a bar and exact count", () =>
        {
            var display = AmmoDisplayLayout.Layout(12, 30);
            True(display.UseBarAndCount, "30-round magazine should use bar and count");
            Eq(0, display.Pips.Count);
            Eq("12/30", display.CountText);
            Near(0.4f, display.BarFillRatio, "bar fill");
            var empty = AmmoDisplayLayout.Layout(0, 30);
            Eq("0/30", empty.CountText);
            Near(0f, empty.BarFillRatio, "empty bar fill");
        });

        Test("ammo display clamps loaded rounds into the magazine", () =>
        {
            Eq("30/30", AmmoDisplayLayout.Layout(99, 30).CountText);
            Near(1f, AmmoDisplayLayout.Layout(99, 30).BarFillRatio, "overfilled bar");
            True(AmmoDisplayLayout.Layout(-2, 3).Pips.All(pip => !pip.Filled), "negative ammo fills nothing");
            Eq(3, AmmoDisplayLayout.Layout(99, 3).Pips.Count(pip => pip.Filled), "overfilled magazine fills every pip");
        });

        Test("ammo display for an empty magazine draws nothing", () =>
        {
            var display = AmmoDisplayLayout.Layout(0, 0);
            True(!display.UseBarAndCount, "empty magazine draws no pips");
            Eq(0, display.Pips.Count);
            Eq("", display.CountText);
        });

        return tests;
    }
}

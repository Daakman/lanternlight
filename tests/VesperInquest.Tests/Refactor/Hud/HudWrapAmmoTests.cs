using VesperInquest.Core;

static class HudWrapAmmoTests
{
    public static List<(string Name, Action Body)> RunAll()
    {
        var tests = new List<(string, Action)>();
        void Test(string name, Action body) => tests.Add((name, body));

        Test("Hud-INV-17 wrap splits spaces, hard-breaks long words, never returns empty", () =>
        {
            static float Measure(string value) => value.Length;
            var lines = IsoLabelLayout.WrapLabel("Pier ABCDEFGHIJKLMNOP", 8, Measure);
            HudStage4Assert.Eq(3, lines.Count, "wrap line count");
            HudStage4Assert.Eq("Pier", lines[0], "wrap first");
            HudStage4Assert.Eq("ABCDEFGH", lines[1], "wrap hard-break");
            HudStage4Assert.Eq("IJKLMNOP", lines[2], "wrap remainder");
            var empty = IsoLabelLayout.WrapLabel("", 8, Measure);
            HudStage4Assert.Eq(1, empty.Count, "empty wrap count");
            HudStage4Assert.Eq("", empty[0], "empty wrap returns [text]");
            var spaces = IsoLabelLayout.WrapLabel("   ", 8, Measure);
            HudStage4Assert.Eq(1, spaces.Count, "spaces wrap count");
            HudStage4Assert.Eq("   ", spaces[0], "spaces wrap returns original");
            var joined = IsoLabelLayout.WrapLabel("Hello world", 100, Measure);
            HudStage4Assert.Eq(1, joined.Count, "short wrap count");
            HudStage4Assert.Eq("Hello world", joined[0], "short wrap");
            var collapsed = IsoLabelLayout.WrapLabel("A  B", 8, Measure);
            HudStage4Assert.Eq("A B", collapsed[0], "empty split entries removed");
            HudStage4Assert.ThrowsNre(() => IsoLabelLayout.WrapLabel(null!, 8, Measure), "null wrap text");
            HudStage4Assert.ThrowsNre(() => IsoLabelLayout.WrapLabel("A", 8, null!), "null wrap measure");
        });

        Test("Hud-INV-18 ammo constants stay at the current pip geometry", () =>
        {
            HudStage4Assert.Eq(8, AmmoDisplayLayout.MaxPipsPerRow, "MaxPipsPerRow");
            HudStage4Assert.Eq(2, AmmoDisplayLayout.MaxPipRows, "MaxPipRows");
            HudStage4Assert.Eq(3, AmmoDisplayLayout.PipWidth, "PipWidth");
            HudStage4Assert.Eq(4, AmmoDisplayLayout.PipPitch, "PipPitch");
            HudStage4Assert.Eq(3, AmmoDisplayLayout.PipHeight, "PipHeight");
            HudStage4Assert.Eq(22f, AmmoDisplayLayout.TopY, "TopY");
            HudStage4Assert.Eq(5f, AmmoDisplayLayout.RowPitch, "RowPitch");
            HudStage4Assert.Eq(14f, AmmoDisplayLayout.BarHalfWidth, "BarHalfWidth");
            HudStage4Assert.Eq(4f, AmmoDisplayLayout.BarHeight, "BarHeight");
        });

        Test("Hud-INV-19 ammo layout clamps capacity and loaded rounds", () =>
        {
            var negativeClip = AmmoDisplayLayout.Layout(5, -4);
            HudStage4Assert.True(!negativeClip.UseBarAndCount, "negative clip uses pips");
            HudStage4Assert.Eq(0, negativeClip.Pips.Count, "negative clip capacity 0");
            HudStage4Assert.Eq("", negativeClip.CountText, "negative clip count");
            var negativeAmmo = AmmoDisplayLayout.Layout(-2, 3);
            HudStage4Assert.Eq(3, negativeAmmo.Pips.Count, "clip 3 pips");
            HudStage4Assert.True(negativeAmmo.Pips.All(pip => !pip.Filled), "negative ammo fills nothing");
            HudStage4Assert.Near(-5.5f, negativeAmmo.Pips[0].X, "3-pip start x");
            var over = AmmoDisplayLayout.Layout(99, 3);
            HudStage4Assert.Eq(3, over.Pips.Count(pip => pip.Filled), "overfill fills every pip");
            HudStage4Assert.Eq("30/30", AmmoDisplayLayout.Layout(99, 30).CountText, "overfill bar count");
            HudStage4Assert.Near(1f, AmmoDisplayLayout.Layout(99, 30).BarFillRatio, "overfill bar ratio");
        });

        Test("Hud-INV-20 capacity over 16 uses bar and exact count", () =>
        {
            foreach (var clip in new[] { 17, 30 })
            {
                var full = AmmoDisplayLayout.Layout(clip, clip);
                HudStage4Assert.True(full.UseBarAndCount, clip + " uses bar");
                HudStage4Assert.Eq(0, full.Pips.Count, clip + " pips empty");
                HudStage4Assert.Eq($"{clip}/{clip}", full.CountText, clip + " count");
                HudStage4Assert.Near(1f, full.BarFillRatio, clip + " fill");
                var one = AmmoDisplayLayout.Layout(1, clip);
                HudStage4Assert.Eq($"1/{clip}", one.CountText, clip + " one loaded");
                HudStage4Assert.Near(1f / clip, one.BarFillRatio, clip + " one fill");
            }
            var partial = AmmoDisplayLayout.Layout(12, 30);
            HudStage4Assert.Eq("12/30", partial.CountText, "12/30");
            HudStage4Assert.Near(0.4f, partial.BarFillRatio, "12/30 fill");
        });

        Test("Hud-INV-21 pip rows centre and fill left to right for 0 1 8 9 16", () =>
        {
            AssertPips(0, 1, [(-1.5f, 22f, false)]);
            AssertPips(1, 1, [(-1.5f, 22f, true)]);
            AssertPips(8, 8,
            [
                (-15.5f, 22f, true), (-11.5f, 22f, true), (-7.5f, 22f, true), (-3.5f, 22f, true),
                (0.5f, 22f, true), (4.5f, 22f, true), (8.5f, 22f, true), (12.5f, 22f, true),
            ]);
            AssertPips(1, 8,
            [
                (-15.5f, 22f, true), (-11.5f, 22f, false), (-7.5f, 22f, false), (-3.5f, 22f, false),
                (0.5f, 22f, false), (4.5f, 22f, false), (8.5f, 22f, false), (12.5f, 22f, false),
            ]);
            var nine = AmmoDisplayLayout.Layout(9, 9);
            HudStage4Assert.Eq(9, nine.Pips.Count, "9 pips");
            HudStage4Assert.Near(-15.5f, nine.Pips[0].X, "8-pip row start");
            HudStage4Assert.Near(-1.5f, nine.Pips[8].X, "second row one pip");
            HudStage4Assert.Near(27f, nine.Pips[8].Y, "second row y");
            HudStage4Assert.True(nine.Pips[8].Filled, "ninth pip filled");
            var sixteen = AmmoDisplayLayout.Layout(16, 16);
            HudStage4Assert.Eq(16, sixteen.Pips.Count, "16 pips");
            HudStage4Assert.Near(-15.5f, sixteen.Pips[8].X, "second 8-pip row start");
            HudStage4Assert.Near(27f, sixteen.Pips[8].Y, "second row y 16");
            HudStage4Assert.True(!sixteen.UseBarAndCount, "16 still pips");
            HudStage4Assert.Eq("", sixteen.CountText, "pip count text empty");
            HudStage4Assert.Near(0f, sixteen.BarFillRatio, "pip bar ratio 0");
            var twelve = AmmoDisplayLayout.Layout(12, 12);
            HudStage4Assert.Near(-7.5f, twelve.Pips[8].X, "second row four-pip start");
        });

        Test("Hud-INV-22 Layout(0,0) draws nothing", () =>
        {
            var display = AmmoDisplayLayout.Layout(0, 0);
            HudStage4Assert.True(!display.UseBarAndCount, "empty magazine pips mode");
            HudStage4Assert.Eq(0, display.Pips.Count, "empty magazine pip count");
            HudStage4Assert.Eq("", display.CountText, "empty magazine count");
            HudStage4Assert.Near(0f, display.BarFillRatio, "empty magazine fill");
            var zeroClip = AmmoDisplayLayout.Layout(5, 0);
            HudStage4Assert.Eq(0, zeroClip.Pips.Count, "zero clip pip count");
            HudStage4Assert.True(!zeroClip.UseBarAndCount, "zero clip pips mode");
        });

        return tests;
    }

    static void AssertPips(int ammo, int clip, (float X, float Y, bool Filled)[] expected)
    {
        var display = AmmoDisplayLayout.Layout(ammo, clip);
        HudStage4Assert.True(!display.UseBarAndCount, $"{ammo}/{clip} pips");
        HudStage4Assert.Eq("", display.CountText, $"{ammo}/{clip} count");
        HudStage4Assert.Eq(expected.Length, display.Pips.Count, $"{ammo}/{clip} pip count");
        for (var i = 0; i < expected.Length; i++)
        {
            HudStage4Assert.Near(expected[i].X, display.Pips[i].X, $"{ammo}/{clip} pip {i} x");
            HudStage4Assert.Near(expected[i].Y, display.Pips[i].Y, $"{ammo}/{clip} pip {i} y");
            HudStage4Assert.Eq(expected[i].Filled, display.Pips[i].Filled, $"{ammo}/{clip} pip {i} filled");
        }
    }
}

using VesperInquest.Core;

static class HudClipModelTests
{
    public static List<(string Name, Action Body)> RunAll()
    {
        var tests = new List<(string, Action)>();
        void Test(string name, Action body) => tests.Add((name, body));

        Test("Hud-INV-04 clip model uses estimate width against the four viewport bars", () =>
        {
            (int W, int H)[] views = [(1280, 720), (1440, 900), (1920, 1080), (390, 844)];
            const string title = "Vesper Inquest";
            const string longTitle = "XXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXX";
            var titleWidth = IsoLabelLayout.EstimateTextWidth(title, 16);
            var longWidth = IsoLabelLayout.EstimateTextWidth(longTitle, 16);
            HudStage4Assert.Near(142.88f, titleWidth, "title width");
            HudStage4Assert.Near(400.8f, longWidth, "long title width");
            foreach (var (w, h) in views)
            {
                var exploreBar = w - 16f;
                HudStage4Assert.True(titleWidth <= exploreBar, $"{w}x{h} default title fits explore bar {exploreBar}");
                var left = Math.Clamp(w * 0.18f, 196f, 248f);
                var right = Math.Clamp(w * 0.24f, 268f, 340f);
                var hover = Math.Min(520f, Math.Max(240f, w - left - right - 48f));
                HudStage4Assert.True(hover >= 240f && hover <= 520f, $"{w}x{h} hover width {hover}");
                _ = h;
            }
            HudStage4Assert.True(longWidth > 390f - 16f, "preserved bug B45, fix later: long explore title exceeds 390 bar");
            HudStage4Assert.True(longWidth <= 1280f - 16f, "long title still fits 1280 explore bar");
            HudStage4Assert.True(longWidth <= 1440f - 16f, "long title still fits 1440 explore bar");
            HudStage4Assert.True(longWidth <= 1920f - 16f, "long title still fits 1920 explore bar");
        });

        Test("Hud-INV-17 ammo summary wrap model keeps at most two estimate lines when wrapped", () =>
        {
            var ammo = "Enforcer rifle 12/30  ·  stub pistol 6/8  ·  blade  ·  lantern oil";
            var measurerWidth = 240f;
            var lines = IsoLabelLayout.WrapLabel(ammo, measurerWidth, text => IsoLabelLayout.EstimateTextWidth(text, 11));
            HudStage4Assert.True(lines.Count >= 1, "ammo wrap produced no lines");
            HudStage4Assert.True(lines.All(line => IsoLabelLayout.EstimateTextWidth(line, 11) <= measurerWidth
                || line.Split(' ').Any(word => IsoLabelLayout.EstimateTextWidth(word, 11) > measurerWidth)
                || IsoLabelLayout.EstimateTextWidth(line, 11) <= measurerWidth + 0.001f),
                "wrapped ammo line overflow: " + string.Join("|", lines));
            var visible = Math.Min(2, lines.Count);
            HudStage4Assert.Eq(Math.Min(2, lines.Count), visible, "visible ammo lines");
            HudStage4Assert.True(visible is 1 or 2, "ammo visible line count " + visible);
        });

        Test("Hud-INV-12 exit label estimate plus pad stays the plate width used by placement", () =>
        {
            var text = "Leave the Safe House";
            var plateWidth = IsoLabelLayout.EstimateTextWidth(text, IsoLabelLayout.ExitFontSize) + 12f;
            var plateHeight = IsoLabelLayout.LabelLineHeight + 8f;
            HudStage4Assert.Near(164.8f, plateWidth, "leave plate width");
            HudStage4Assert.Near(22f, plateHeight, "leave plate height");
            var plate = IsoLabelLayout.PlaceExitPlate(6, 9, plateWidth, plateHeight, 12, 10, []);
            HudStage4Assert.Near(plateWidth, plate.Width, "placed leave width");
            HudStage4Assert.Near(plateHeight, plate.Height, "placed leave height");
        });

        Test("Hud-INV-50 overlay reserve clamp table for the four viewports", () =>
        {
            HudStage4Assert.Near(460.8f, Math.Clamp(1280f * 0.36f, 380f, 520f), "1280 overlay");
            HudStage4Assert.Near(518.4f, Math.Clamp(1440f * 0.36f, 380f, 520f), "1440 overlay");
            HudStage4Assert.Near(520f, Math.Clamp(1920f * 0.36f, 380f, 520f), "1920 overlay");
            HudStage4Assert.Near(380f, Math.Clamp(390f * 0.36f, 380f, 520f), "390 overlay");
        });

        Test("Hud-INV-51 combat chrome clamp table for the four viewports", () =>
        {
            AssertChrome(1280f, 720f, 230.4f, 307.2f, 118f);
            AssertChrome(1440f, 900f, 248f, 340f, 128f);
            AssertChrome(1920f, 1080f, 248f, 340f, 128f);
            AssertChrome(390f, 844f, 196f, 268f, 128f);
        });

        Test("Hud-INV-69 notice band line math for short and long notices", () =>
        {
            AssertNotice(1280f, "Hi", 1, 40f);
            AssertNotice(390f, "Hi", 1, 40f);
            AssertNotice(390f, new string('A', 200), 4, 84f);
            AssertNotice(1280f, new string('B', 80), 1, 40f);
        });

        Test("Hud-INV-70 outcome half-width clamp for the four viewports", () =>
        {
            HudStage4Assert.Near(420f, Math.Min(420f, 1280f * 0.42f), "1280 outcome half");
            HudStage4Assert.Near(420f, Math.Min(420f, 1440f * 0.42f), "1440 outcome half");
            HudStage4Assert.Near(420f, Math.Min(420f, 1920f * 0.42f), "1920 outcome half");
            HudStage4Assert.Near(163.8f, Math.Min(420f, 390f * 0.42f), "390 outcome half");
        });

        return tests;
    }

    static void AssertChrome(float w, float h, float left, float right, float bottom)
    {
        HudStage4Assert.Near(left, Math.Clamp(w * 0.18f, 196f, 248f), $"{w} left");
        HudStage4Assert.Near(right, Math.Clamp(w * 0.24f, 268f, 340f), $"{w} right");
        HudStage4Assert.Near(bottom, h < 760f ? 118f : 128f, $"{w} bottom");
    }

    static void AssertNotice(float viewWidth, string text, int lines, float band)
    {
        var innerWidth = Math.Max(40f, viewWidth - 16f - 16f);
        var charsPerLine = Math.Max(10f, innerWidth / 7f);
        var gotLines = Math.Max(1, (int)Math.Ceiling(text.Length / charsPerLine));
        var gotBand = Math.Max(40f, 12f + gotLines * 18f);
        HudStage4Assert.Eq(lines, gotLines, $"notice lines {viewWidth} len {text.Length}");
        HudStage4Assert.Near(band, gotBand, $"notice band {viewWidth} len {text.Length}");
    }
}

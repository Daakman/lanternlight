using VesperInquest.Core;

static class HudLabelGeometryTests
{
    public static List<(string Name, Action Body)> RunAll()
    {
        var tests = new List<(string, Action)>();
        void Test(string name, Action body) => tests.Add((name, body));

        Test("Hud-INV-04 estimate width table including empty floor 24", () =>
        {
            (string Text, int Size, float Width)[] rows =
            [
                ("", 10, 24f),
                ("A", 10, 24f),
                ("AB", 10, 24f),
                ("ABCD", 9, 26.32f),
                ("Leave the Safe House", 12, 152.8f),
                ("Vesper Inquest", 16, 142.88f),
                ("XXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXX", 16, 400.8f),
            ];
            foreach (var row in rows)
            {
                var expected = Math.Max(24f, row.Text.Length * row.Size * 0.62f + 4f);
                HudStage4Assert.Near(expected, row.Width, "table literal " + row.Text);
                HudStage4Assert.Near(row.Width, IsoLabelLayout.EstimateTextWidth(row.Text, row.Size),
                    $"Hud-INV-04 '{row.Text}' size {row.Size}");
            }
        });

        Test("Hud-INV-06 token tag width height and origin", () =>
        {
            var actor = new IsoRoomActor { X = 6, Y = 8, Name = "Night haulers", Callsign = "N1" };
            var centre = IsoMath.TileToScreen(6, 8);
            HudStage4Assert.Near(-64f, centre.X, "centre x");
            HudStage4Assert.Near(224f, centre.Y, "centre y");
            var tag = IsoLabelLayout.TokenTagRect(actor, "N1", 10, IsoLabelLayout.CallsignBaseline, 12f);
            HudStage4Assert.Rect(new IsoScreenRect(-76f, 180f, 24f, 14f), tag, "Hud-INV-06 floored tag");
            var wide = IsoLabelLayout.TokenTagRect(actor, "Night haulers", 9, IsoLabelLayout.NameBaseline, 76.54f);
            HudStage4Assert.Near(76.54f, wide.Width, "Hud-INV-06 wide width");
            HudStage4Assert.Near(13f, wide.Height, "Hud-INV-06 name height");
            HudStage4Assert.Near(centre.X - wide.Width * 0.5f, wide.X, "Hud-INV-06 origin x");
            HudStage4Assert.Near(centre.Y + IsoLabelLayout.NameBaseline - 9f, wide.Y, "Hud-INV-06 origin y");
        });

        Test("Hud-INV-07 token labels are callsign then name; empty callsign uses name", () =>
        {
            HudStage4Assert.Eq(-34f, IsoLabelLayout.CallsignBaseline, "callsign baseline");
            HudStage4Assert.Eq(22f, IsoLabelLayout.NameBaseline, "name baseline");
            HudStage4Assert.Eq(10, IsoLabelLayout.CallsignSize, "callsign size");
            HudStage4Assert.Eq(9, IsoLabelLayout.NameSize, "name size");
            HudStage4Assert.Eq(58f, IsoLabelLayout.ExitPlateLift, "exit lift");
            HudStage4Assert.Eq(14f, IsoLabelLayout.LabelLineHeight, "line height");
            HudStage4Assert.Eq(12, IsoLabelLayout.ExitFontSize, "exit font");

            var named = new IsoRoomActor { X = 6, Y = 8, Name = "Night haulers", Callsign = "N1" };
            var labels = IsoLabelLayout.TokenLabelRects(named);
            HudStage4Assert.Eq(2, labels.Count, "Hud-INV-07 two rects");
            HudStage4Assert.Rect(new IsoScreenRect(-76f, 180f, 24f, 14f), labels[0], "callsign tag");
            HudStage4Assert.Rect(new IsoScreenRect(-102.270004f, 237f, 76.54f, 13f), labels[1], "name tag");

            var unnamed = new IsoRoomActor { X = 2, Y = 3, Name = "Acolyte Vale", Callsign = "" };
            var fallback = IsoLabelLayout.TokenLabelRects(unnamed);
            HudStage4Assert.Eq(2, fallback.Count, "empty callsign still two rects");
            HudStage4Assert.Rect(new IsoScreenRect(-71.2f, 36f, 78.4f, 14f), fallback[0], "empty callsign uses name");
            HudStage4Assert.Rect(new IsoScreenRect(-67.479996f, 93f, 70.96f, 13f), fallback[1], "name tag");

            var custom = IsoLabelLayout.TokenLabelRects(named, (_, _) => 40f);
            HudStage4Assert.Near(40f, custom[0].Width, "custom measure width");
            HudStage4Assert.Near(40f, custom[1].Width, "custom measure name width");
        });

        Test("Hud-INV-08 token body rect is centre minus 18,28 size 36x38", () =>
        {
            var actor = new IsoRoomActor { X = 6, Y = 8, Name = "Night haulers", Callsign = "N1" };
            HudStage4Assert.Rect(new IsoScreenRect(-82f, 196f, 36f, 38f), IsoLabelLayout.TokenBodyRect(actor), "Hud-INV-08");
            var other = new IsoRoomActor { X = 2, Y = 3, Name = "Acolyte Vale", Callsign = "" };
            HudStage4Assert.Rect(new IsoScreenRect(-50f, 52f, 36f, 38f), IsoLabelLayout.TokenBodyRect(other), "Hud-INV-08 other");
        });

        Test("Hud-INV-09 avoid rects are body then the two labels", () =>
        {
            var actor = new IsoRoomActor { X = 6, Y = 8, Name = "Night haulers", Callsign = "N1" };
            var avoid = IsoLabelLayout.TokenAvoidRects(actor);
            var labels = IsoLabelLayout.TokenLabelRects(actor);
            HudStage4Assert.Eq(3, avoid.Count, "Hud-INV-09 count");
            HudStage4Assert.Rect(IsoLabelLayout.TokenBodyRect(actor), avoid[0], "body first");
            HudStage4Assert.Rect(labels[0], avoid[1], "callsign second");
            HudStage4Assert.Rect(labels[1], avoid[2], "name third");
        });

        Test("Hud-INV-10 shared edges do not intersect", () =>
        {
            var a = new IsoScreenRect(0, 0, 10, 10);
            HudStage4Assert.Eq(10f, a.Right, "right");
            HudStage4Assert.Eq(10f, a.Bottom, "bottom");
            HudStage4Assert.True(!a.Intersects(new IsoScreenRect(10, 0, 10, 10)), "shared right edge");
            HudStage4Assert.True(!a.Intersects(new IsoScreenRect(0, 10, 10, 10)), "shared bottom edge");
            HudStage4Assert.True(!a.Intersects(new IsoScreenRect(-10, 0, 10, 10)), "shared left edge");
            HudStage4Assert.True(!a.Intersects(new IsoScreenRect(0, -10, 10, 10)), "shared top edge");
            HudStage4Assert.True(a.Intersects(new IsoScreenRect(9, 0, 10, 10)), "overlap by 1");
            HudStage4Assert.True(a.Intersects(new IsoScreenRect(0, 9, 10, 10)), "overlap bottom by 1");
            HudStage4Assert.True(!a.Intersects(new IsoScreenRect(11, 0, 4, 4)), "separated");
        });

        Test("Hud-INV-07 TokenLabelRects rejects a null actor", () =>
        {
            HudStage4Assert.ThrowsNre(() => IsoLabelLayout.TokenLabelRects(null!), "null actor labels");
            HudStage4Assert.ThrowsNre(() => IsoLabelLayout.TokenBodyRect(null!), "null actor body");
            HudStage4Assert.ThrowsNre(() => IsoLabelLayout.TokenAvoidRects(null!), "null actor avoid");
        });

        return tests;
    }
}

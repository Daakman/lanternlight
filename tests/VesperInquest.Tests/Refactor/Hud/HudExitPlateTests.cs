using VesperInquest.Core;

static class HudExitPlateTests
{
    public static List<(string Name, Action Body)> RunAll()
    {
        var tests = new List<(string, Action)>();
        void Test(string name, Action body) => tests.Add((name, body));

        Test("Hud-INV-11 exit plates clamp inside board bounds inset by 2 px", () =>
        {
            AssertInside(IsoLabelLayout.PlaceExitPlate(0, 0, 120f, 22f, 12, 10, []), 12, 10, "corner 0,0");
            AssertInside(IsoLabelLayout.PlaceExitPlate(11, 9, 120f, 22f, 12, 10, []), 12, 10, "corner far");
            AssertInside(IsoLabelLayout.PlaceExitPlate(6, 9, 120f, 22f, 12, 10, []), 12, 10, "interior");
            var corner = IsoLabelLayout.PlaceExitPlate(0, 0, 120f, 22f, 12, 10, []);
            HudStage4Assert.Rect(new IsoScreenRect(-60f, -14f, 120f, 22f), corner, "Hud-INV-11 corner clamp");
            var far = IsoLabelLayout.PlaceExitPlate(11, 9, 120f, 22f, 12, 10, []);
            HudStage4Assert.Rect(new IsoScreenRect(4f, 240f, 120f, 22f), far, "Hud-INV-11 far clamp");
        });

        Test("Hud-INV-12 first clear candidate wins in above below left right order", () =>
        {
            var free = IsoLabelLayout.PlaceExitPlate(6, 9, 120f, 22f, 12, 10, []);
            HudStage4Assert.Rect(new IsoScreenRect(-156f, 160f, 120f, 22f), free, "Hud-INV-12 above candidate");
            var centre = IsoMath.TileToScreen(6, 9);
            HudStage4Assert.Near(centre.Y - IsoLabelLayout.ExitPlateLift - 22f, free.Y, "above top");

            var above = new IsoScreenRect(free.X, free.Y, free.Width, free.Height);
            var below = IsoLabelLayout.PlaceExitPlate(6, 9, 120f, 22f, 12, 10, [above]);
            HudStage4Assert.True(!below.Intersects(above), "below candidate missed the above blocker");
            HudStage4Assert.Near(centre.Y + 18f, below.Y, "Hud-INV-12 below top");

            var leftRight = IsoLabelLayout.PlaceExitPlate(6, 9, 120f, 22f, 12, 10, [above, below]);
            HudStage4Assert.True(!leftRight.Intersects(above) && !leftRight.Intersects(below), "left/right still blocked");
            HudStage4Assert.True(leftRight.X + leftRight.Width <= centre.X - 8f + 0.001f
                || leftRight.X >= centre.X + 8f - 0.001f, "Hud-INV-12 expected a side candidate");
        });

        Test("Hud-INV-13 blocked four candidates lift above a blocker", () =>
        {
            var free = IsoLabelLayout.PlaceExitPlate(6, 9, 180f, 36f, 14, 12, [new IsoScreenRect(0, 0, 0, 0)]);
            var drawer = new IsoScreenRect(free.X - 20f, free.Y - 10f, free.Width + 40f, free.Height + 80f);
            var lifted = IsoLabelLayout.PlaceExitPlate(6, 9, 180f, 36f, 14, 12, [drawer]);
            HudStage4Assert.True(!lifted.Intersects(drawer), "Hud-INV-13 still intersects drawer");
            HudStage4Assert.Rect(new IsoScreenRect(-186f, 258f, 180f, 36f), lifted, "Hud-INV-13 drawer lift");
        });

        Test("Hud-INV-14 sweep finds a ring slot when four candidates and blocker lifts fail", () =>
        {
            var centre = IsoMath.TileToScreen(6, 9);
            IsoScreenRect Blocked(float top, float left) => new(left, top, 120f, 22f);
            var avoid = new List<IsoScreenRect>
            {
                Blocked(centre.Y - IsoLabelLayout.ExitPlateLift - 22f, centre.X - 60f),
                Blocked(centre.Y + 18f, centre.X - 60f),
                Blocked(centre.Y - 11f, centre.X - 128f),
                Blocked(centre.Y - 11f, centre.X + 8f),
            };
            var plate = IsoLabelLayout.PlaceExitPlate(6, 9, 120f, 22f, 12, 10, avoid);
            foreach (var blocker in avoid)
                HudStage4Assert.True(!plate.Intersects(blocker), "Hud-INV-14 intersects blocker " + blocker);
            HudStage4Assert.Rect(new IsoScreenRect(-156f, 132f, 120f, 22f), plate, "Hud-INV-14 sweep slot");
            AssertInside(plate, 12, 10, "sweep plate");
        });

        Test("Hud-INV-15 fully blocked sweep returns the first lifted candidate", () =>
        {
            var bounds = IsoMath.BoardBounds(12, 10);
            var huge = new IsoScreenRect(bounds.MinX - 100f, bounds.MinY - 100f,
                (bounds.MaxX - bounds.MinX) + 200f, (bounds.MaxY - bounds.MinY) + 200f);
            var plate = IsoLabelLayout.PlaceExitPlate(6, 9, 120f, 22f, 12, 10, [huge]);
            var first = IsoLabelLayout.PlaceExitPlate(6, 9, 120f, 22f, 12, 10, []);
            HudStage4Assert.Rect(first, plate, "Hud-INV-15 first candidate");
            HudStage4Assert.True(plate.Intersects(huge), "Hud-INV-15 last resort still intersects");
            HudStage4Assert.Rect(new IsoScreenRect(-156f, 160f, 120f, 22f), plate, "Hud-INV-15 exact");
        });

        Test("Hud-INV-16 zero-size avoid rects do not move a clear plate", () =>
        {
            var empty = IsoLabelLayout.PlaceExitPlate(6, 9, 180f, 36f, 14, 12, []);
            var zero = IsoLabelLayout.PlaceExitPlate(6, 9, 180f, 36f, 14, 12, [new IsoScreenRect(0, 0, 0, 0)]);
            HudStage4Assert.Rect(empty, zero, "Hud-INV-16 zero-size ignored for placement");
            HudStage4Assert.Rect(new IsoScreenRect(-186f, 146f, 180f, 36f), zero, "Hud-INV-16 exact");
            HudStage4Assert.True(!zero.Intersects(new IsoScreenRect(0, 0, 0, 0)), "zero rect never intersects");
        });

        Test("Hud-INV-12 token avoid sends the Night haulers exit plate below the name", () =>
        {
            var actor = new IsoRoomActor { X = 6, Y = 8, Name = "Night haulers", Callsign = "Night haulers" };
            var avoid = IsoLabelLayout.TokenAvoidRects(actor).ToList();
            var plate = IsoLabelLayout.PlaceExitPlate(6, 9, 180f, 36f, 14, 12, avoid);
            foreach (var rect in avoid)
                HudStage4Assert.True(!plate.Intersects(rect), "plate intersects token rect " + rect);
            HudStage4Assert.Rect(new IsoScreenRect(-186f, 258f, 180f, 36f), plate, "token-avoid plate");
        });

        Test("Hud-INV-11 PlaceExitPlate rejects a null avoid list", () =>
        {
            try
            {
                IsoLabelLayout.PlaceExitPlate(0, 0, 10, 10, 4, 4, null!);
                throw new InvalidOperationException("null avoid expected ArgumentNullException");
            }
            catch (ArgumentNullException ex)
            {
                HudStage4Assert.Eq("source", ex.ParamName, "null avoid param");
            }
        });

        return tests;
    }

    static void AssertInside(IsoScreenRect plate, int boardWidth, int boardHeight, string what)
    {
        var bounds = IsoMath.BoardBounds(boardWidth, boardHeight);
        HudStage4Assert.True(plate.X >= bounds.MinX + 2f - 0.001f, what + " left");
        HudStage4Assert.True(plate.Y >= bounds.MinY + 2f - 0.001f, what + " top");
        HudStage4Assert.True(plate.Right <= bounds.MaxX - 2f + 0.001f, what + " right");
        HudStage4Assert.True(plate.Bottom <= bounds.MaxY - 2f + 0.001f, what + " bottom");
    }
}

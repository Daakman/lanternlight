using VesperInquest.Core;

/// <summary>
/// Grid pick contracts that Input converts into after the viewport transform.
/// Pins Input-INV-06, 07, 08, 09 against the surviving IsoMath / PickExplore APIs.
/// </summary>
static class InputPickContractTests
{
    public static List<(string Name, Action Body)> RunAll()
    {
        var tests = new List<(string, Action)>();
        void Test(string name, Action body) => tests.Add((name, body));

        Test("Input-INV-06 combat pick returns the diamond under each tile centre", () =>
        {
            (int X, int Y, float Sx, float Sy)[] centres =
            [
                (0, 0, 0f, 0f),
                (1, 0, 32f, 16f),
                (5, 3, 64f, 128f),
                (8, 6, 64f, 224f),
                (17, 11, 192f, 448f),
            ];
            foreach (var (x, y, sx, sy) in centres)
            {
                var centre = IsoMath.TileToScreen(x, y);
                InputTestKit.Near(sx, centre.X, $"centre x {x},{y}");
                InputTestKit.Near(sy, centre.Y, $"centre y {x},{y}");
                InputTestKit.True(IsoMath.TryScreenToTile(sx, sy, 18, 12, out var px, out var py), $"miss {x},{y}");
                InputTestKit.Eq(x, px, $"pick x {x},{y}");
                InputTestKit.Eq(y, py, $"pick y {x},{y}");
            }
        });

        Test("Input-INV-06 diamond edge 32,0 is contained and nearest centre wins", () =>
        {
            InputTestKit.True(IsoMath.ContainsDiamond(32f, 0f, 0, 0), "east vertex of origin diamond");
            InputTestKit.True(!IsoMath.ContainsDiamond(32.01f, 0f, 0, 0), "just outside origin diamond");
            InputTestKit.True(IsoMath.TryScreenToTile(32f, 0f, 18, 12, out var x, out var y), "edge pick");
            InputTestKit.Eq(1, x, "nearest tile x");
            InputTestKit.Eq(0, y, "nearest tile y");
        });

        Test("Input-INV-06 combat miss far from the board returns false and zeros outs", () =>
        {
            InputTestKit.True(!IsoMath.TryScreenToTile(4000f, 4000f, 18, 12, out var x, out var y), "far point");
            InputTestKit.Eq(0, x, "miss x");
            InputTestKit.Eq(0, y, "miss y");
        });

        Test("Input-INV-07 combat pick fails when board width or height is not positive", () =>
        {
            (int W, int H)[] bad = [(0, 12), (18, 0), (-1, 12), (18, -4), (0, 0)];
            foreach (var (w, h) in bad)
            {
                InputTestKit.True(!IsoMath.TryScreenToTile(0f, 0f, w, h, out var x, out var y), $"size {w}x{h}");
                InputTestKit.Eq(0, x, $"x {w}x{h}");
                InputTestKit.Eq(0, y, $"y {w}x{h}");
            }
        });

        Test("Input-INV-08 explore pick hits retinue floor diamonds and upright bodies", () =>
        {
            var view = InputTestKit.StudyView();
            InputTestKit.Eq(11, view.Width, "study width");
            InputTestKit.Eq(8, view.Height, "study height");
            var vale = view.Actors.Single(a => a.Id == "lead");
            InputTestKit.Eq(5, vale.X, "vale x");
            InputTestKit.Eq(4, vale.Y, "vale y");
            var centre = IsoMath.TileToScreen(vale.X, vale.Y);
            var floor = IsoRoomCatalog.PickExplore(centre.X, centre.Y, view);
            InputTestKit.True(floor is not null, "floor pick");
            InputTestKit.Eq(5, floor!.X, "floor x");
            InputTestKit.Eq(4, floor.Y, "floor y");
            InputTestKit.Eq("lead", floor.ActorId, "floor actor");
            InputTestKit.True(!floor.HitUpright, "floor is not upright");
            var upright = IsoRoomCatalog.PickExplore(centre.X, centre.Y - 20f, view);
            InputTestKit.True(upright is not null, "upright pick");
            InputTestKit.Eq(5, upright!.X, "upright x");
            InputTestKit.Eq(4, upright.Y, "upright y");
            InputTestKit.Eq("lead", upright.ActorId, "upright actor");
            InputTestKit.True(upright.HitUpright, "upright flag");
        });

        Test("Input-INV-08 explore floor behind Bren stays on the empty tile", () =>
        {
            var view = InputTestKit.WardView();
            var bren = view.Actors.Single(a => a.Id == "bren");
            InputTestKit.Eq(5, bren.X, "bren x");
            InputTestKit.Eq(5, bren.Y, "bren y");
            InputTestKit.True(view.Actors.All(a => a.X != 4 || a.Y != 4), "tile 4,4 occupied");
            var centre = IsoMath.TileToScreen(4, 4);
            var pick = IsoRoomCatalog.PickExplore(centre.X, centre.Y, view);
            InputTestKit.True(pick is not null, "behind Bren");
            InputTestKit.Eq(4, pick!.X, "behind x");
            InputTestKit.Eq(4, pick.Y, "behind y");
            InputTestKit.True(pick.ActorId is null, "behind Bren actor");
        });

        Test("Input-INV-08 explore pick returns null when the room has no size", () =>
        {
            var empty = new IsoRoomView { Width = 0, Height = 8 };
            InputTestKit.True(IsoRoomCatalog.PickExplore(0f, 0f, empty) is null, "width 0");
            empty = new IsoRoomView { Width = 8, Height = 0 };
            InputTestKit.True(IsoRoomCatalog.PickExplore(0f, 0f, empty) is null, "height 0");
        });

        Test("Input-INV-09 combat pick at an upright actor point uses the floor diamond only", () =>
        {
            var view = InputTestKit.StudyView();
            var vale = view.Actors.Single(a => a.Id == "lead");
            var centre = IsoMath.TileToScreen(vale.X, vale.Y);
            var uprightX = centre.X;
            var uprightY = centre.Y - 20f;
            var explore = IsoRoomCatalog.PickExplore(uprightX, uprightY, view);
            InputTestKit.Eq("lead", explore!.ActorId, "explore still hits Vale");
            InputTestKit.True(IsoMath.TryScreenToTile(uprightX, uprightY, view.Width, view.Height, out var cx, out var cy),
                "combat pick");
            InputTestKit.Eq(4, cx, "combat x");
            InputTestKit.Eq(3, cy, "combat y");
            InputTestKit.True(cx != explore.X || cy != explore.Y, "combat and explore must differ on the upright sample");
        });

        Test("Input-INV-06 table-driven combat picks at diamond interior offsets", () =>
        {
            (int X, int Y, float Dx, float Dy)[] rows =
            [
                (5, 3, 0f, 0f),
                (5, 3, -8f, 0f),
                (5, 3, 8f, 0f),
                (5, 3, 0f, -6f),
                (5, 3, 0f, 6f),
                (0, 0, 0f, 0f),
                (17, 11, 0f, 0f),
            ];
            foreach (var (x, y, dx, dy) in rows)
            {
                var centre = IsoMath.TileToScreen(x, y);
                InputTestKit.True(
                    IsoMath.TryScreenToTile(centre.X + dx, centre.Y + dy, 18, 12, out var px, out var py),
                    $"miss {x},{y} offset {dx},{dy}");
                InputTestKit.Eq(x, px, $"x {x},{y} offset {dx},{dy}");
                InputTestKit.Eq(y, py, $"y {x},{y} offset {dx},{dy}");
            }
        });

        return tests;
    }
}

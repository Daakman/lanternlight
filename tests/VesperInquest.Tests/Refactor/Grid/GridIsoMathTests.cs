using VesperInquest.Core;

static class GridIsoMathTests
{
    public static List<(string Name, Action Body)> RunAll()
    {
        var tests = new List<(string, Action)>();
        void Test(string name, Action body) => tests.Add((name, body));

        Test("Grid Stage4 Grid-INV-03 default TileToScreen centres and diamond corners", () =>
        {
            GridTestSupport.Eq(64f, IsoMath.DefaultTileWidth);
            GridTestSupport.Eq(32f, IsoMath.DefaultTileHeight);
            AssertPoint(0f, 0f, IsoMath.TileToScreen(0, 0), "origin");
            AssertPoint(32f, 16f, IsoMath.TileToScreen(1, 0), "east");
            AssertPoint(-32f, 16f, IsoMath.TileToScreen(0, 1), "south");
            AssertPoint(32f, 80f, IsoMath.TileToScreen(3, 2), "3,2");
            AssertPoint(96f, 176f, IsoMath.TileToScreen(7, 4), "7,4");
            var corners = IsoMath.DiamondCorners(0, 0);
            GridTestSupport.Eq(4, corners.Length);
            AssertPoint(0f, -16f, corners[0], "top");
            AssertPoint(32f, 0f, corners[1], "right");
            AssertPoint(0f, 16f, corners[2], "bottom");
            AssertPoint(-32f, 0f, corners[3], "left");
            AssertPoint(32f, 16f, IsoRoomCatalog.Project(1, 0), "Project");
        });

        Test("Grid Stage4 Grid-INV-04 INV-05 inverse pick, 3x3 nearest centre, failure outs stay 0", () =>
        {
            GridTestSupport.True(!IsoMath.ContainsDiamond(0f, 0f, 0, 0, 0f, 32f), "halfW 0");
            GridTestSupport.True(!IsoMath.ContainsDiamond(0f, 0f, 0, 0, 64f, 0f), "halfH 0");
            GridTestSupport.True(IsoMath.ContainsDiamond(0f, 16f, 0, 0), "bottom edge inside");
            GridTestSupport.True(IsoMath.ContainsDiamond(0f, 16.0016f, 0, 0), "1.0001 slack");
            GridTestSupport.True(!IsoMath.ContainsDiamond(0f, 16.0017f, 0, 0), "beyond 1.0001");
            GridTestSupport.True(!IsoMath.TryScreenToTile(0f, 0f, 0, 4, out var zx, out var zy), "width 0");
            GridTestSupport.Eq(0, zx); GridTestSupport.Eq(0, zy);
            GridTestSupport.True(!IsoMath.TryScreenToTile(0f, 0f, 4, 0, out zx, out zy), "height 0");
            GridTestSupport.Eq(0, zx); GridTestSupport.Eq(0, zy);
            GridTestSupport.True(!IsoMath.TryScreenToTile(9999f, 9999f, 4, 4, out zx, out zy), "far miss");
            GridTestSupport.Eq(0, zx); GridTestSupport.Eq(0, zy);

            var frac = IsoMath.ScreenToFractionalTile(32f, 16f);
            GridTestSupport.Near(1f, frac.TileX, "frac x");
            GridTestSupport.Near(0f, frac.TileY, "frac y");

            GridTestSupport.True(IsoMath.TryScreenToTile(32f, 0f, 4, 4, out var vx, out var vy), "shared vertex");
            GridTestSupport.Eq(1, vx, "vertex pick x");
            GridTestSupport.Eq(0, vy, "vertex pick y");
            GridTestSupport.True(IsoMath.ContainsDiamond(32f, 0f, 0, 0), "vertex in 0,0");
            GridTestSupport.True(IsoMath.ContainsDiamond(32f, 0f, 1, 0), "vertex in 1,0");

            for (var y = 0; y < 6; y++)
            {
                for (var x = 0; x < 8; x++)
                {
                    var centre = IsoMath.TileToScreen(x, y);
                    GridTestSupport.True(IsoMath.TryScreenToTile(centre.X, centre.Y, 8, 6, out var px, out var py),
                        $"centre miss {x},{y}");
                    GridTestSupport.Eq(x, px, $"round-trip x {x},{y}");
                    GridTestSupport.Eq(y, py, $"round-trip y {x},{y}");
                }
            }
        });

        Test("Grid Stage4 Grid-INV-03 INV-04 zoom and pan round-trips including 1.5x and fractional offsets", () =>
        {
            (int X, int Y, float Zoom, float PanX, float PanY, int W, int H)[] cases =
            [
                (0, 0, 1.0f, 0f, 0f, 8, 6),
                (3, 2, 1.5f, 12.25f, -3.5f, 8, 6),
                (7, 4, 0.55f, -40.5f, 18.75f, 18, 12),
                (1, 0, 1.85f, 0.5f, 0.25f, 4, 4),
                (5, 3, 1.5f, -12.5f, 7.25f, 12, 10),
                (2, 2, 0.75f, 3.125f, -8.0625f, 6, 6),
            ];
            foreach (var c in cases)
            {
                var world = IsoMath.TileToScreen(c.X, c.Y);
                var screenX = world.X * c.Zoom + c.PanX;
                var screenY = world.Y * c.Zoom + c.PanY;
                var backX = (screenX - c.PanX) / c.Zoom;
                var backY = (screenY - c.PanY) / c.Zoom;
                GridTestSupport.Near(world.X, backX, $"world x {c.X},{c.Y} z={c.Zoom}");
                GridTestSupport.Near(world.Y, backY, $"world y {c.X},{c.Y} z={c.Zoom}");
                GridTestSupport.True(IsoMath.TryScreenToTile(backX, backY, c.W, c.H, out var px, out var py),
                    $"pick miss {c.X},{c.Y} z={c.Zoom}");
                GridTestSupport.Eq(c.X, px, $"zoom pick x {c.X},{c.Y}");
                GridTestSupport.Eq(c.Y, py, $"zoom pick y {c.X},{c.Y}");
            }

            var east = IsoMath.TileToScreen(1, 0);
            GridTestSupport.Near(12.25f, east.X * 1.5f + 12.25f - 48f, "1.5x pan screen x of 1,0");
            var screen = (X: 60.25f, Y: 116.5f);
            var worldX = (screen.X - 12.25f) / 1.5f;
            var worldY = (screen.Y - (-3.5f)) / 1.5f;
            GridTestSupport.True(IsoMath.TryScreenToTile(worldX, worldY, 8, 6, out var tx, out var ty), "1.5x inverse");
            GridTestSupport.Eq(3, tx);
            GridTestSupport.Eq(2, ty);
        });

        Test("Grid Stage4 Grid-INV-06 depth, CompareDepth, and DrawOrder", () =>
        {
            GridTestSupport.Eq(0, IsoMath.Depth(0, 0));
            GridTestSupport.Eq(5, IsoMath.Depth(2, 3));
            GridTestSupport.True(IsoMath.CompareDepth(0, 0, 1, 0) < 0, "east draws later");
            GridTestSupport.Eq(1, IsoMath.CompareDepth(1, 0, 0, 1), "same depth then x");
            GridTestSupport.Eq(-1, IsoMath.CompareDepth(0, 1, 1, 0), "same depth then x reverse");
            GridTestSupport.Eq(0, IsoMath.CompareDepth(2, 3, 2, 3), "equal tiles");
            var order = IsoMath.DrawOrder(2, 2).ToList();
            GridTestSupport.Seq([(0, 0), (0, 1), (1, 0), (1, 1)], order, "2x2 draw order");
            var board = IsoMath.DrawOrder(3, 2).ToList();
            GridTestSupport.Eq((0, 0), board[0]);
            GridTestSupport.Eq((2, 1), board[^1]);
            GridTestSupport.True(board.SequenceEqual(board.OrderBy(t => t.X + t.Y).ThenBy(t => t.X).ThenBy(t => t.Y)),
                "draw order drifted");
        });

        Test("Grid Stage4 Grid-INV-07 BoardBounds and ClampCamera including zoom floor and snap", () =>
        {
            var zero = IsoMath.BoardBounds(0, 5);
            GridTestSupport.Eq((0f, 0f, 0f, 0f), zero);
            var bounds = IsoMath.BoardBounds(4, 3);
            GridTestSupport.Near(-96f, bounds.MinX, "minX");
            GridTestSupport.Near(-16f, bounds.MinY, "minY");
            GridTestSupport.Near(128f, bounds.MaxX, "maxX");
            GridTestSupport.Near(96f, bounds.MaxY, "maxY");

            var far = IsoMath.ClampCamera(new IsoMath.Point(9000f, -9000f), 1f, 200f, 100f, 4, 3);
            GridTestSupport.Near(76f, far.X, "far clamp x");
            GridTestSupport.Near(-14f, far.Y, "far clamp y");

            var snap = IsoMath.ClampCamera(new IsoMath.Point(0f, 0f), 1f, 2000f, 2000f, 4, 3);
            GridTestSupport.Near(16f, snap.X, "snap x");
            GridTestSupport.Near(40f, snap.Y, "snap y");

            var zoom0 = IsoMath.ClampCamera(new IsoMath.Point(0f, 0f), 0f, 200f, 100f, 4, 3);
            GridTestSupport.Near(16f, zoom0.X, "zoom 0 treated as 0.01 x");
            GridTestSupport.Near(40f, zoom0.Y, "zoom 0 treated as 0.01 y");
            var zoomTiny = IsoMath.ClampCamera(new IsoMath.Point(0f, 0f), 0.009f, 200f, 100f, 4, 3);
            GridTestSupport.Near(zoom0.X, zoomTiny.X, "zoom below 0.01 matches floor");
            GridTestSupport.Near(zoom0.Y, zoomTiny.Y, "zoom below 0.01 matches floor y");

            var z15 = IsoMath.ClampCamera(new IsoMath.Point(9000f, -9000f), 1.5f, 1280f, 720f, 18, 12);
            GridTestSupport.Near(197.33334f, z15.X, "1.5x clamp x");
            GridTestSupport.Near(176f, z15.Y, "1.5x clamp y");

            var z055 = IsoMath.ClampCamera(new IsoMath.Point(-500f, 500f), 0.55f, 1280f, 720f, 18, 12);
            GridTestSupport.Near(96f, z055.X, "0.55x clamp x");
            GridTestSupport.Near(224f, z055.Y, "0.55x clamp y");

            var interior = IsoMath.ClampCamera(new IsoMath.Point(16f, 40f), 1.2f, 200f, 100f, 4, 3);
            GridTestSupport.Near(16f, interior.X, "interior x");
            GridTestSupport.Near(40f, interior.Y, "interior y");

            var frac = IsoMath.ClampCamera(new IsoMath.Point(12.25f, -3.5f), 1.5f, 640.5f, 360.25f, 8, 6);
            GridTestSupport.Near(12.25f, frac.X, "frac pan x kept");
            GridTestSupport.Near(56.083336f, frac.Y, "frac pan y clamped");
        });

        return tests;
    }

    static void AssertPoint(float x, float y, IsoMath.Point point, string what)
    {
        GridTestSupport.Near(x, point.X, what + " x");
        GridTestSupport.Near(y, point.Y, what + " y");
    }
}

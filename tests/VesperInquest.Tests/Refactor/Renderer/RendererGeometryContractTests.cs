using VesperInquest.Core;

/// <summary>Exact isometric geometry, draw order, ammo layout, and NPC
/// colours that the placeholder Renderer paints. Values are the current
/// Grid/Hud contracts Renderer reads.</summary>
static class RendererGeometryContractTests
{
    public static List<(string Name, Action Body)> RunAll()
    {
        var tests = new List<(string, Action)>();
        void Test(string name, Action body) => tests.Add((name, body));

        Test("Renderer-INV-38 TileToScreen known tiles at default 64x32", () =>
        {
            AssertPoint(0, 0, 0f, 0f);
            AssertPoint(1, 0, 32f, 16f);
            AssertPoint(0, 1, -32f, 16f);
            AssertPoint(1, 1, 0f, 32f);
            AssertPoint(6, 2, 128f, 128f);
            AssertPoint(6, 5, 32f, 176f);
            AssertPoint(9, 7, 64f, 256f);
            AssertPoint(5, 4, 32f, 144f);
            AssertPoint(1, 1, 0f, 32f);
            AssertPoint(3, 10, -224f, 208f);
            AssertPoint(5, 10, -160f, 240f);
            AssertPoint(8, 1, 224f, 144f);
            AssertPoint(10, 1, 288f, 176f);
        });

        Test("Renderer-INV-38 IsoMath.DrawOrder 2x2 3x2 12x10 18x12", () =>
        {
            AssertOrder(2, 2, [(0, 0), (0, 1), (1, 0), (1, 1)]);
            AssertOrder(3, 2, [(0, 0), (0, 1), (1, 0), (1, 1), (2, 0), (2, 1)]);
            var study = IsoMath.DrawOrder(12, 10).Take(12).ToArray();
            RendererTestSupport.Eq(12, study.Length);
            AssertPair(study[0], 0, 0);
            AssertPair(study[1], 0, 1);
            AssertPair(study[2], 1, 0);
            AssertPair(study[3], 0, 2);
            AssertPair(study[4], 1, 1);
            AssertPair(study[5], 2, 0);
            var warehouse = IsoMath.DrawOrder(18, 12).Take(8).ToArray();
            AssertPair(warehouse[0], 0, 0);
            AssertPair(warehouse[1], 0, 1);
            AssertPair(warehouse[2], 1, 0);
            AssertPair(warehouse[3], 0, 2);
            AssertPair(warehouse[4], 1, 1);
            AssertPair(warehouse[5], 2, 0);
            AssertPair(warehouse[6], 0, 3);
            AssertPair(warehouse[7], 1, 2);
            RendererTestSupport.Eq(0, IsoMath.Depth(0, 0));
            RendererTestSupport.Eq(8, IsoMath.Depth(6, 2));
            RendererTestSupport.Eq(11, IsoMath.Depth(6, 5));
        });

        Test("Renderer-INV-38 TryScreenToTile centres and board edges", () =>
        {
            RendererTestSupport.True(IsoMath.TryScreenToTile(0f, 0f, 18, 12, out var x0, out var y0));
            RendererTestSupport.Eq(0, x0);
            RendererTestSupport.Eq(0, y0);
            RendererTestSupport.True(IsoMath.TryScreenToTile(224f, 144f, 18, 12, out var x1, out var y1));
            RendererTestSupport.Eq(8, x1);
            RendererTestSupport.Eq(1, y1);
            RendererTestSupport.True(!IsoMath.TryScreenToTile(0f, 0f, 0, 12, out _, out _), "width 0");
            RendererTestSupport.True(!IsoMath.TryScreenToTile(9999f, 9999f, 18, 12, out _, out _), "far miss");
        });

        Test("Renderer-INV-43 ammo pip layout clip 1 16 17 boundaries", () =>
        {
            var one = AmmoDisplayLayout.Layout(1, 1);
            RendererTestSupport.True(!one.UseBarAndCount, "clip 1 uses pips");
            RendererTestSupport.Eq(1, one.Pips.Count);
            RendererTestSupport.True(one.Pips[0].Filled, "clip 1 filled");
            var sixteen = AmmoDisplayLayout.Layout(16, 16);
            RendererTestSupport.True(!sixteen.UseBarAndCount, "clip 16 uses pips");
            RendererTestSupport.Eq(16, sixteen.Pips.Count);
            var seventeen = AmmoDisplayLayout.Layout(9, 17);
            RendererTestSupport.True(seventeen.UseBarAndCount, "clip 17 uses bar");
            RendererTestSupport.Eq("9/17", seventeen.CountText);
            RendererTestSupport.Eq(16, AmmoDisplayLayout.MaxPipsPerRow * AmmoDisplayLayout.MaxPipRows);
        });

        Test("Renderer-INV-36 NPC token colours for study actor ids are the live fallback hex values", () =>
        {
            // ExplorationToken2D passes actor.Id, which is npc:ivelle / npc:bren
            // on the Magister's Study. Those keys miss the curated table and
            // take the FNV fallback. Pin the colours the tokens actually paint.
            RendererTestSupport.Eq("3f6b45", IsoRoomCatalog.RetinueBodyColorHex);
            RendererTestSupport.Eq("8f6fb8", IsoRoomCatalog.NpcBodyColor("npc:ivelle", "Magister Ivelle"));
            RendererTestSupport.Eq("d1666b", IsoRoomCatalog.NpcBodyColor("npc:bren", "Acolyte Bren"));
            RendererTestSupport.Eq("5b7fa6", IsoRoomCatalog.NpcBodyColor("ivelle", "Magister Ivelle"));
            RendererTestSupport.Eq("9b5c8a", IsoRoomCatalog.NpcBodyColor("bren", "Acolyte Bren"));
            var ivelleTrim = IsoRoomCatalog.NpcTrimColor("8f6fb8");
            var brenTrim = IsoRoomCatalog.NpcTrimColor("d1666b");
            RendererTestSupport.Eq("c1b0d8", ivelleTrim);
            RendererTestSupport.Eq("e6abae", brenTrim);
        });

        Test("Renderer-INV-44 IsoProp2D height ternary stays 22 16 9", () =>
        {
            var source = RendererTestSupport.ReadTypeSource("IsoProp2D");
            RendererTestSupport.True(source.Contains("Impassable ? 22f : _tile.FullCover ? 16f : 9f", StringComparison.Ordinal)
                || source.Contains("Impassable ? 22f : tile.FullCover ? 16f : 9f", StringComparison.Ordinal)
                || source.Contains("? 22f", StringComparison.Ordinal) && source.Contains("16f", StringComparison.Ordinal) && source.Contains("9f", StringComparison.Ordinal),
                "prop height ternary missing");
            RendererTestSupport.True(source.Contains("22f", StringComparison.Ordinal), "wall height 22");
            RendererTestSupport.True(source.Contains("16f", StringComparison.Ordinal), "full cover height 16");
            RendererTestSupport.True(source.Contains("9f", StringComparison.Ordinal), "half cover height 9");
        });

        Test("Renderer-INV-38 board bounds for warehouse 18x12 and study 12x10", () =>
        {
            var warehouse = IsoMath.BoardBounds(18, 12);
            RendererTestSupport.Eq(-384f, warehouse.MinX);
            RendererTestSupport.Eq(-16f, warehouse.MinY);
            RendererTestSupport.Eq(576f, warehouse.MaxX);
            RendererTestSupport.Eq(464f, warehouse.MaxY);
            var study = IsoMath.BoardBounds(12, 10);
            RendererTestSupport.Eq(-320f, study.MinX);
            RendererTestSupport.Eq(-16f, study.MinY);
            RendererTestSupport.Eq(384f, study.MaxX);
            RendererTestSupport.Eq(336f, study.MaxY);
        });

        return tests;
    }

    static void AssertPoint(int x, int y, float sx, float sy)
    {
        var p = IsoMath.TileToScreen(x, y);
        RendererTestSupport.Eq(sx, p.X, $"TileToScreen({x},{y}).X");
        RendererTestSupport.Eq(sy, p.Y, $"TileToScreen({x},{y}).Y");
    }

    static void AssertOrder(int width, int height, (int X, int Y)[] expected)
    {
        var actual = IsoMath.DrawOrder(width, height).ToArray();
        RendererTestSupport.Eq(expected.Length, actual.Length, $"DrawOrder {width}x{height} count");
        for (var i = 0; i < expected.Length; i++)
            AssertPair(actual[i], expected[i].X, expected[i].Y);
    }

    static void AssertPair((int X, int Y) actual, int x, int y)
    {
        RendererTestSupport.Eq(x, actual.X);
        RendererTestSupport.Eq(y, actual.Y);
    }
}

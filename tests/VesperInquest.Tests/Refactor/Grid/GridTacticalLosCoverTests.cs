using VesperInquest.Core;

static class GridTacticalLosCoverTests
{
    public static List<(string Name, Action Body)> RunAll()
    {
        var tests = new List<(string, Action)>();
        void Test(string name, Action body) => tests.Add((name, body));
        var catalog = GridTestSupport.Maps();

        Test("Grid Stage4 Grid-INV-18 Bresenham includes endpoints and diagonal steps", () =>
        {
            GridTestSupport.Seq([(2, 2)], TacticalGrid.BresenhamLine(2, 2, 2, 2), "same");
            GridTestSupport.Seq([(1, 1), (2, 1), (3, 1), (4, 1)], TacticalGrid.BresenhamLine(1, 1, 4, 1), "east");
            GridTestSupport.Seq([(1, 1), (1, 2), (1, 3), (1, 4)], TacticalGrid.BresenhamLine(1, 1, 1, 4), "south");
            GridTestSupport.Seq([(1, 1), (2, 2), (3, 3), (4, 4)], TacticalGrid.BresenhamLine(1, 1, 4, 4), "diag");
            GridTestSupport.Seq([(0, 0), (1, 0), (2, 1), (3, 1)], TacticalGrid.BresenhamLine(0, 0, 3, 1), "shallow");
            GridTestSupport.Seq([(4, 4), (3, 3), (2, 2), (1, 1)], TacticalGrid.BresenhamLine(4, 4, 1, 1), "reverse diag");
        });

        Test("Grid Stage4 Grid-INV-19 LoS endpoints free, units never block, mid blockers fail", () =>
        {
            var board = GridTestSupport.OpenBoard(5, 5);
            board.Tiles[2][2] = "impassable";
            GridTestSupport.True(TacticalGrid.HasLineOfSight(board, 0, 2, 2, 2, catalog), "endpoint impassable allowed");
            GridTestSupport.True(!TacticalGrid.HasLineOfSight(board, 0, 2, 4, 2, catalog), "mid impassable blocks");
            board.Tiles[2][2] = "high_cover";
            GridTestSupport.True(!TacticalGrid.HasLineOfSight(board, 0, 2, 4, 2, catalog), "mid high_cover blocks");
            board.Tiles[2][2] = "low_cover";
            GridTestSupport.True(TacticalGrid.HasLineOfSight(board, 0, 2, 4, 2, catalog), "low_cover does not block");
            board.Tiles[2][2] = "open";
            board.PlaceUnit(GridTestSupport.Unit("block", "opposition", 2, 2), catalog);
            GridTestSupport.True(TacticalGrid.HasLineOfSight(board, 0, 2, 4, 2, catalog), "unit on line does not block");
            GridTestSupport.ThrowsCode(() => TacticalGrid.HasLineOfSight(board, -1, 0, 0, 0, catalog),
                "out_of_bounds", "LoS endpoints must be on the map");

            var warehouse = TacticalBoard.FromMap("pier_nine_warehouse", catalog);
            GridTestSupport.True(TacticalGrid.HasLineOfSight(warehouse, 1, 1, 1, 10, catalog), "warehouse open lane");
            GridTestSupport.True(!TacticalGrid.HasLineOfSight(warehouse, 8, 1, 8, 10, catalog), "warehouse pillar");
            GridTestSupport.Seq(
                [(8, 1), (8, 2), (8, 3), (8, 4), (8, 5), (8, 6), (8, 7), (8, 8), (8, 9), (8, 10)],
                TacticalGrid.BresenhamLine(8, 1, 8, 10), "pillar line");
            GridTestSupport.Eq("impassable", warehouse.Tiles[3][8]);
            GridTestSupport.Eq("impassable", warehouse.Tiles[4][8]);
            GridTestSupport.True(TacticalGrid.HasLineOfSight(warehouse, 3, 5, 3, 2, catalog), "crate lane stays clear");

            var cloister = TacticalBoard.FromMap("st_vael_cloister", catalog);
            GridTestSupport.True(!TacticalGrid.HasLineOfSight(cloister, 7, 1, 7, 12, catalog), "cloister column");
            GridTestSupport.True(TacticalGrid.HasLineOfSight(cloister, 1, 1, 1, 12, catalog), "cloister aisle");
            var vault = TacticalBoard.FromMap("sealed_lantern_vault", catalog);
            GridTestSupport.True(!TacticalGrid.HasLineOfSight(vault, 2, 1, 2, 4, catalog), "vault plinth");
            GridTestSupport.True(TacticalGrid.HasLineOfSight(vault, 6, 4, 6, 10, catalog), "vault choke");
        });

        Test("Grid Stage4 Grid-INV-20 cover occupy, front arc, rank then modifier then ordinal id", () =>
        {
            var board = GridTestSupport.OpenBoard(6, 6);
            var attacker = GridTestSupport.Unit("atk", "lanternate", 2, 0);
            var defender = GridTestSupport.Unit("def", "opposition", 2, 3);
            board.Tiles[3][2] = "low_cover";
            var occupy = TacticalGrid.EvaluateCover(board, attacker, defender, catalog);
            GridTestSupport.Eq("low_cover", occupy.CoverTerrain);
            GridTestSupport.Eq(2, occupy.CoverAp);
            GridTestSupport.Eq(-10, occupy.CoverMarksmanshipModifier);
            GridTestSupport.Eq(1, occupy.CoverRank);
            GridTestSupport.Eq(2, occupy.CoverX);
            GridTestSupport.Eq(3, occupy.CoverY);

            board.Tiles[3][2] = "open";
            board.Tiles[2][2] = "high_cover";
            var front = TacticalGrid.EvaluateCover(board, attacker, defender, catalog);
            GridTestSupport.Eq("high_cover", front.CoverTerrain);
            GridTestSupport.Eq(4, front.CoverAp);
            GridTestSupport.Eq(-20, front.CoverMarksmanshipModifier);
            GridTestSupport.Eq(2, front.CoverRank);
            GridTestSupport.Eq(2, front.CoverX);
            GridTestSupport.Eq(2, front.CoverY);

            board.Tiles[2][2] = "low_cover";
            board.Tiles[2][1] = "high_cover";
            var rank = TacticalGrid.EvaluateCover(board, attacker, defender, catalog);
            GridTestSupport.Eq("high_cover", rank.CoverTerrain);
            GridTestSupport.Eq(2, rank.CoverRank);
            GridTestSupport.Eq(1, rank.CoverX);
            GridTestSupport.Eq(2, rank.CoverY);

            board.Tiles[2][1] = "open";
            board.Tiles[2][2] = "open";
            var none = TacticalGrid.EvaluateCover(board, attacker, defender, catalog);
            GridTestSupport.True(none.CoverTerrain is null, "no cover terrain");
            GridTestSupport.Eq(0, none.CoverAp);
            GridTestSupport.Eq(0, none.CoverMarksmanshipModifier);
            GridTestSupport.Eq(0, none.CoverRank);
            GridTestSupport.True(none.CoverX is null && none.CoverY is null, "no cover tile");

            var tie = GridTestSupport.OpenBoard(5, 5);
            tie.Tiles[2][2] = "low_cover";
            tie.Tiles[1][2] = "low_cover";
            var tied = TacticalGrid.EvaluateCover(tie, attacker, new GridUnit { Id = "def", X = 2, Y = 2 }, catalog);
            GridTestSupport.Eq("low_cover", tied.CoverTerrain);
            GridTestSupport.Eq(2, tied.CoverX);
            GridTestSupport.Eq(2, tied.CoverY, "occupy candidate is first and wins equal rank/mod/id");
        });

        Test("Grid Stage4 Grid-INV-21 ranged reasons and modifier sum", () =>
        {
            var board = TacticalBoard.FromMap("pier_nine_warehouse", catalog);
            board.PlaceUnit(GridTestSupport.Unit("atk", "lanternate", 1, 1), catalog);
            board.PlaceUnit(GridTestSupport.Unit("def", "opposition", 1, 5), catalog);
            var open = TacticalGrid.EvaluateRangedShot(board, "atk", "def", catalog);
            GridTestSupport.True(open.Ok, "open shot");
            GridTestSupport.True(open.Reason is null, "open reason");
            GridTestSupport.Eq(4, open.Distance);
            GridTestSupport.Eq("short", open.RangeBand);
            GridTestSupport.Eq(10, open.RangeMarksmanshipModifier);
            GridTestSupport.True(open.CoverTerrain is null, "open cover");
            GridTestSupport.Eq(10, open.TotalMarksmanshipModifier);
            GridTestSupport.True(open.HasLos, "open los");

            board.Units["def"].X = 1;
            board.Units["def"].Y = 1;
            var same = TacticalGrid.EvaluateRangedShot(board, "atk", "def", catalog);
            GridTestSupport.Eq(false, same.Ok);
            GridTestSupport.Eq("same_tile", same.Reason);
            GridTestSupport.Eq(0, same.Distance);

            board.Units["atk"].X = 8;
            board.Units["atk"].Y = 1;
            board.Units["def"].X = 8;
            board.Units["def"].Y = 10;
            var blocked = TacticalGrid.EvaluateRangedShot(board, "atk", "def", catalog);
            GridTestSupport.Eq(false, blocked.Ok);
            GridTestSupport.Eq("no_los", blocked.Reason);
            GridTestSupport.Eq(false, blocked.HasLos);
            GridTestSupport.Eq(9, blocked.Distance);

            board.Units["atk"].Alive = false;
            var dead = TacticalGrid.EvaluateRangedShot(board, "atk", "def", catalog);
            GridTestSupport.Eq(false, dead.Ok);
            GridTestSupport.Eq("unit_dead", dead.Reason);

            var longBoard = GridTestSupport.OpenBoard(102, 3);
            longBoard.PlaceUnit(GridTestSupport.Unit("atk", "lanternate", 0, 1), catalog);
            longBoard.PlaceUnit(GridTestSupport.Unit("def", "opposition", 100, 1), catalog);
            var far = TacticalGrid.EvaluateRangedShot(longBoard, "atk", "def", catalog);
            GridTestSupport.Eq(false, far.Ok);
            GridTestSupport.Eq("out_of_range", far.Reason);
            GridTestSupport.Eq(true, far.HasLos);
            GridTestSupport.Eq(100, far.Distance);

            var coverBoard = GridTestSupport.OpenBoard(6, 6);
            coverBoard.PlaceUnit(GridTestSupport.Unit("atk", "lanternate", 2, 0), catalog);
            coverBoard.PlaceUnit(GridTestSupport.Unit("def", "opposition", 2, 2), catalog);
            coverBoard.Tiles[2][2] = "low_cover";
            var covered = TacticalGrid.EvaluateRangedShot(coverBoard, "atk", "def", catalog);
            GridTestSupport.True(covered.Ok, "cover shot");
            GridTestSupport.Eq(2, covered.Distance);
            GridTestSupport.Eq("point_blank", covered.RangeBand);
            GridTestSupport.Eq(30, covered.RangeMarksmanshipModifier);
            GridTestSupport.Eq(-10, covered.CoverMarksmanshipModifier);
            GridTestSupport.Eq(20, covered.TotalMarksmanshipModifier);
        });

        Test("Grid Stage4 Grid-INV-22 range bands cover 1 through extreme max with exact edges", () =>
        {
            void Band(int distance, string? id, int mrk)
            {
                var band = TacticalGrid.RangeBandForDistance(distance, catalog);
                if (id is null)
                {
                    GridTestSupport.True(band is null, "null band at " + distance);
                    return;
                }
                GridTestSupport.True(band is not null, "band at " + distance);
                GridTestSupport.Eq(id, band!.Value.GetProperty("id").GetString());
                GridTestSupport.Eq(mrk, band.Value.GetProperty("mrk_modifier").GetInt32());
            }
            Band(0, null, 0);
            Band(1, "point_blank", 30);
            Band(2, "point_blank", 30);
            Band(3, "short", 10);
            Band(6, "short", 10);
            Band(7, "standard", 0);
            Band(12, "standard", 0);
            Band(13, "long", -10);
            Band(24, "long", -10);
            Band(25, "extreme", -30);
            Band(99, "extreme", -30);
            Band(100, null, 0);
        });

        return tests;
    }
}

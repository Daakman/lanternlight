using VesperInquest.Core;

static class GridTacticalPathTests
{
    public static List<(string Name, Action Body)> RunAll()
    {
        var tests = new List<(string, Action)>();
        void Test(string name, Action body) => tests.Add((name, body));
        var catalog = GridTestSupport.Maps();

        Test("Grid Stage4 Grid-INV-13 Dijkstra costs, heap Y then X, no diagonal corner block", () =>
        {
            var board = GridTestSupport.OpenBoard(5, 5);
            board.PlaceUnit(GridTestSupport.Unit("a", "lanternate", 1, 1), catalog);
            var east = TacticalGrid.FindPath(board, "a", 3, 1, catalog);
            GridTestSupport.True(east.Ok, "east ok");
            GridTestSupport.Eq(2, east.Cost);
            GridTestSupport.Seq([(1, 1), (2, 0), (3, 1)], east.Path, "heap prefers lower Y on equal cost");
            var diag = TacticalGrid.FindPath(board, "a", 3, 3, catalog);
            GridTestSupport.Eq(2, diag.Cost);
            GridTestSupport.Seq([(1, 1), (2, 2), (3, 3)], diag.Path, "open diagonal");

            board.Tiles[1][2] = "difficult";
            var via = TacticalGrid.FindPath(board, "a", 3, 1, catalog);
            GridTestSupport.Eq(2, via.Cost, "avoid difficult cost 2");
            GridTestSupport.Seq([(1, 1), (2, 0), (3, 1)], via.Path, "difficult detour");

            var cut = GridTestSupport.OpenBoard(5, 5);
            cut.Tiles[1][2] = "impassable";
            cut.Tiles[2][1] = "impassable";
            cut.PlaceUnit(GridTestSupport.Unit("a", "lanternate", 1, 1), catalog);
            var corner = TacticalGrid.FindPath(cut, "a", 2, 2, catalog);
            GridTestSupport.True(corner.Ok, "tactical diagonal through blocked corner");
            GridTestSupport.Eq(1, corner.Cost);
            GridTestSupport.Seq([(1, 1), (2, 2)], corner.Path, "corner cut path");
        });

        Test("Grid Stage4 Grid-INV-14 FindPath dead, bounds, blocked, same tile, no_path", () =>
        {
            var board = GridTestSupport.OpenBoard(5, 5);
            board.PlaceUnit(GridTestSupport.Unit("a", "lanternate", 0, 2), catalog);
            GridTestSupport.ThrowsCode(() => TacticalGrid.FindPath(board, "a", 9, 9, catalog),
                "out_of_bounds", "destination (9, 9) is off the map");
            board.Tiles[2][2] = "impassable";
            GridTestSupport.ThrowsCode(() => TacticalGrid.FindPath(board, "a", 2, 2, catalog),
                "blocked", "destination (2, 2) is blocked");
            for (var y = 0; y < 5; y++)
                board.Tiles[y][2] = "impassable";
            var none = TacticalGrid.FindPath(board, "a", 4, 2, catalog);
            GridTestSupport.Eq(false, none.Ok);
            GridTestSupport.Eq(0, none.Cost);
            GridTestSupport.Eq(0, none.Path.Count);
            GridTestSupport.Eq("no_path", none.Reason);
            board.Units["a"].Alive = false;
            GridTestSupport.ThrowsCode(() => TacticalGrid.FindPath(board, "a", 0, 2, catalog),
                "unit_dead", "a is not alive");
            GridTestSupport.ThrowsCode(() => TacticalGrid.FindPath(board, "missing", 0, 0, catalog),
                "unknown_unit", "unknown unit missing");
        });

        Test("Grid Stage4 Grid-INV-15 ReachableTiles exclude start, budget edges, sort Y then X", () =>
        {
            var board = GridTestSupport.OpenBoard(5, 5);
            board.PlaceUnit(GridTestSupport.Unit("a", "lanternate", 1, 1, mp: 4), catalog);
            var one = TacticalGrid.ReachableTiles(board, "a", catalog, 1);
            GridTestSupport.True(one.All(t => t.X != 1 || t.Y != 1), "start excluded");
            GridTestSupport.Eq(8, one.Count);
            GridTestSupport.True(one.SequenceEqual(one.OrderBy(t => t.Y).ThenBy(t => t.X)), "Y then X");
            GridTestSupport.Eq(0, one[0].X); GridTestSupport.Eq(0, one[0].Y); GridTestSupport.Eq(1, one[0].Cost);
            var two = TacticalGrid.ReachableTiles(board, "a", catalog, 2);
            GridTestSupport.Eq(15, two.Count);
            GridTestSupport.Seq(
                [(0, 0), (1, 0), (2, 0), (3, 0), (0, 1), (2, 1), (3, 1), (0, 2), (1, 2), (2, 2), (3, 2), (0, 3), (1, 3), (2, 3), (3, 3)],
                two.Select(t => (t.X, t.Y)), "budget 2 tiles");
            GridTestSupport.True(two.Any(t => t.X == 3 && t.Y == 1 && t.Cost == 2), "budget 2 reaches 3,1");
            GridTestSupport.True(two.All(t => t.Cost <= 2), "budget cap");
            GridTestSupport.True(!two.Any(t => t.X == 4 || t.Y == 4), "budget 2 does not reach ring 3");
            var zero = TacticalGrid.ReachableTiles(board, "a", catalog, 0);
            GridTestSupport.Eq(0, zero.Count);
            board.Units["a"].Alive = false;
            GridTestSupport.ThrowsCode(() => TacticalGrid.ReachableTiles(board, "a", catalog),
                "unit_dead", "a is not alive");

            var spawned = TacticalBoard.FromMap("pier_nine_warehouse", catalog, placeSpawns: true);
            var reach = TacticalGrid.ReachableTiles(spawned, "acolyte_1", catalog);
            GridTestSupport.True(reach.SequenceEqual(reach.OrderBy(t => t.Y).ThenBy(t => t.X)), "warehouse sort");
            GridTestSupport.True(reach.All(t => t.X != 3 || t.Y != 10), "warehouse start excluded");
            GridTestSupport.True(reach.Any(t => t.X == 3 && t.Y == 9 && t.Cost == 1), "north open cost 1");
            GridTestSupport.True(reach.Any(t => t.X == 2 && t.Y == 10 && t.Cost == 1), "west open cost 1");
        });

        Test("Grid Stage4 Grid-INV-16 INV-17 MoveUnit MP, facing, hazards listed not applied", () =>
        {
            var tiles = new List<List<string>>();
            for (var y = 0; y < 3; y++)
                tiles.Add(["impassable", "impassable", "impassable"]);
            tiles[1][0] = "open";
            tiles[1][1] = "hazard";
            tiles[1][2] = "open";
            var board = new TacticalBoard
            {
                MapId = "hazard_corridor",
                Width = 3,
                Height = 3,
                Tiles = tiles,
                HazardProfile = new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["tag"] = "ash_burn",
                    ["damage"] = "1d5",
                    ["damage_type"] = "fire",
                    ["condition"] = "burning",
                },
            };
            board.PlaceUnit(GridTestSupport.Unit("a", "lanternate", 0, 1, mp: 6), catalog);
            var moved = TacticalGrid.MoveUnit(board, "a", 2, 1, catalog);
            GridTestSupport.True(moved.Ok, "move ok");
            GridTestSupport.Eq(3, moved.Cost);
            GridTestSupport.Seq([(0, 1), (1, 1), (2, 1)], moved.Path, "corridor");
            GridTestSupport.Eq(3, moved.MovementPoints);
            GridTestSupport.Eq("e", moved.Facing);
            GridTestSupport.Eq(2, board.Units["a"].X);
            GridTestSupport.Eq(1, board.Units["a"].Y);
            GridTestSupport.Eq(1, moved.Hazards.Count);
            GridTestSupport.Eq(1, moved.Hazards[0].X);
            GridTestSupport.Eq(1, moved.Hazards[0].Y);
            GridTestSupport.Eq("ash_burn", moved.Hazards[0].Tag);
            GridTestSupport.Eq("1d5", moved.Hazards[0].Damage);
            GridTestSupport.Eq("fire", moved.Hazards[0].DamageType);
            GridTestSupport.Eq("burning", moved.Hazards[0].Condition);
            GridTestSupport.Eq(true, board.Units["a"].Alive, "hazard does not apply damage");

            var bare = GridTestSupport.OpenBoard(3, 3);
            bare.Tiles[1][1] = "hazard";
            bare.PlaceUnit(GridTestSupport.Unit("a", "lanternate", 0, 1), catalog);
            var missing = TacticalGrid.MoveUnit(bare, "a", 1, 1, catalog);
            GridTestSupport.Eq(1, missing.Hazards.Count);
            GridTestSupport.True(missing.Hazards[0].Tag is null, "missing tag");
            GridTestSupport.True(missing.Hazards[0].Damage is null, "missing damage");
            GridTestSupport.True(missing.Hazards[0].DamageType is null, "missing damage_type");
            GridTestSupport.True(missing.Hazards[0].Condition is null, "missing condition");

            var shortMp = GridTestSupport.OpenBoard(5, 5);
            shortMp.PlaceUnit(GridTestSupport.Unit("a", "lanternate", 0, 0, mp: 1), catalog);
            GridTestSupport.ThrowsCode(() => TacticalGrid.MoveUnit(shortMp, "a", 3, 0, catalog),
                "insufficient_mp", "a needs 3 MP and has 1");
            GridTestSupport.Eq(0, shortMp.Units["a"].X, "failed move leaves x");
            GridTestSupport.Eq(1, shortMp.Units["a"].MovementPoints, "failed move leaves mp");

            var wall = GridTestSupport.OpenBoard(5, 5);
            for (var y = 0; y < 5; y++)
                wall.Tiles[y][2] = "impassable";
            wall.PlaceUnit(GridTestSupport.Unit("a", "lanternate", 0, 2, mp: 8), catalog);
            GridTestSupport.ThrowsCode(() => TacticalGrid.MoveUnit(wall, "a", 4, 2, catalog),
                "no_path", "a cannot reach (4, 2)");
        });

        Test("Grid Stage4 Grid-INV-13 warehouse path cost on fixture tiles", () =>
        {
            var board = TacticalBoard.FromMap("pier_nine_warehouse", catalog, placeSpawns: true);
            var step = TacticalGrid.FindPath(board, "acolyte_1", 3, 9, catalog);
            GridTestSupport.True(step.Ok, "spawn step");
            GridTestSupport.Eq(1, step.Cost);
            GridTestSupport.Seq([(3, 10), (3, 9)], step.Path, "spawn north");
            GridTestSupport.Eq("open", board.Tiles[9][3]);
            GridTestSupport.Eq("hazard", board.Tiles[9][9]);
            GridTestSupport.Eq("impassable", board.Tiles[3][8]);
            GridTestSupport.Eq("low_cover", board.Tiles[2][3]);
        });

        return tests;
    }
}

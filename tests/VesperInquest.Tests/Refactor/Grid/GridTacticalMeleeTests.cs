using VesperInquest.Core;

static class GridTacticalMeleeTests
{
    public static List<(string Name, Action Body)> RunAll()
    {
        var tests = new List<(string, Action)>();
        void Test(string name, Action body) => tests.Add((name, body));
        var catalog = GridTestSupport.Maps();

        Test("Grid Stage4 Grid-INV-23 INV-24 CanFight and IsEngaged ignore downed and dead", () =>
        {
            var live = GridTestSupport.Unit("a", "lanternate", 2, 2);
            GridTestSupport.True(TacticalGrid.CanFight(live), "live fights");
            live.Fighting = false;
            GridTestSupport.True(!TacticalGrid.CanFight(live), "downed cannot fight");
            live.Fighting = true;
            live.Alive = false;
            GridTestSupport.True(!TacticalGrid.CanFight(live), "dead cannot fight");

            var board = GridTestSupport.OpenBoard(6, 6);
            board.PlaceUnit(GridTestSupport.Unit("a1", "lanternate", 2, 2), catalog);
            board.PlaceUnit(GridTestSupport.Unit("e1", "opposition", 2, 3), catalog);
            GridTestSupport.True(TacticalGrid.IsEngaged(board, "a1", catalog), "adjacent enemy engages");
            board.Units["e1"].Fighting = false;
            GridTestSupport.True(!TacticalGrid.IsEngaged(board, "a1", catalog), "downed enemy does not engage");
            board.Units["e1"].Fighting = true;
            board.Units["e1"].Alive = false;
            GridTestSupport.True(!TacticalGrid.IsEngaged(board, "a1", catalog), "dead enemy does not engage");
            board.Units["a1"].Fighting = false;
            GridTestSupport.True(!TacticalGrid.IsEngaged(board, "a1", catalog), "downed self not engaged");
            GridTestSupport.ThrowsCode(() => TacticalGrid.IsEngaged(board, "missing", catalog),
                "unknown_unit", "unknown unit missing");
            board.Units["a1"].Fighting = true;
            board.PlaceUnit(GridTestSupport.Unit("ally", "lanternate", 3, 2), catalog);
            GridTestSupport.True(!TacticalGrid.IsEngaged(board, "a1", catalog), "same faction does not engage");
            board.Units["ally"].X = 4;
            board.PlaceUnit(GridTestSupport.Unit("far", "opposition", 2, 4), catalog);
            GridTestSupport.True(!TacticalGrid.IsEngaged(board, "a1", catalog), "distance 2 is not engaged");
        });

        Test("Grid Stage4 Grid-INV-25 melee gang 1/2/3, downed excluded, reasons", () =>
        {
            var board = GridTestSupport.OpenBoard(6, 6);
            board.PlaceUnit(GridTestSupport.Unit("a1", "lanternate", 2, 2), catalog);
            board.PlaceUnit(GridTestSupport.Unit("e1", "opposition", 2, 3), catalog);
            var one = TacticalGrid.EvaluateMeleeEngagement(board, "a1", "e1", catalog);
            GridTestSupport.True(one.Ok && one.Adjacent, "1v1 adjacent");
            GridTestSupport.Eq(1, one.Distance);
            GridTestSupport.Eq(0, one.GangBonus);
            GridTestSupport.Eq(1, one.AllyCount);
            GridTestSupport.True(one.AlliesEngaging.SequenceEqual(["a1"]), "attacker counted");
            GridTestSupport.True(one.AttackerEngaged && one.DefenderEngaged, "both engaged");
            GridTestSupport.True(one.Reason is null, "success reason");

            board.PlaceUnit(GridTestSupport.Unit("a2", "lanternate", 3, 3), catalog);
            var two = TacticalGrid.EvaluateMeleeEngagement(board, "a1", "e1", catalog);
            GridTestSupport.Eq(10, two.GangBonus);
            GridTestSupport.Eq(2, two.AllyCount);
            GridTestSupport.True(two.AlliesEngaging.SequenceEqual(["a1", "a2"]), "ordinal allies");

            board.PlaceUnit(GridTestSupport.Unit("a3", "lanternate", 1, 3), catalog);
            var three = TacticalGrid.EvaluateMeleeEngagement(board, "a1", "e1", catalog);
            GridTestSupport.Eq(20, three.GangBonus);
            GridTestSupport.True(three.AlliesEngaging.SequenceEqual(["a1", "a2", "a3"]), "three allies");

            board.Units["a3"].Fighting = false;
            var downed = TacticalGrid.EvaluateMeleeEngagement(board, "a1", "e1", catalog);
            GridTestSupport.Eq(10, downed.GangBonus);
            GridTestSupport.True(downed.AlliesEngaging.SequenceEqual(["a1", "a2"]), "downed ally excluded");

            board.Units["a1"].Fighting = false;
            var selfDown = TacticalGrid.EvaluateMeleeEngagement(board, "a1", "e1", catalog);
            GridTestSupport.Eq(false, selfDown.Ok);
            GridTestSupport.Eq("unit_dead", selfDown.Reason);
            GridTestSupport.Eq(0, selfDown.GangBonus);

            board.Units["a1"].Fighting = true;
            board.Units["e1"].X = 5;
            board.Units["e1"].Y = 5;
            var far = TacticalGrid.EvaluateMeleeEngagement(board, "a1", "e1", catalog);
            GridTestSupport.Eq(false, far.Ok);
            GridTestSupport.Eq("not_adjacent", far.Reason);
            GridTestSupport.Eq(3, far.Distance);
            GridTestSupport.Eq(0, far.GangBonus);
            GridTestSupport.Eq(false, far.Adjacent);
        });

        Test("Grid Stage4 Grid-INV-26 opportunity threats sorted ordinal when leaving reach", () =>
        {
            var board = GridTestSupport.OpenBoard(6, 6);
            board.PlaceUnit(GridTestSupport.Unit("m", "lanternate", 2, 2), catalog);
            board.PlaceUnit(GridTestSupport.Unit("e2", "opposition", 2, 3), catalog);
            board.PlaceUnit(GridTestSupport.Unit("e1", "opposition", 3, 2), catalog);
            var leave = TacticalGrid.DisengageTriggersOpportunityAttack(board, "m", 2, 0, catalog);
            GridTestSupport.True(leave.Triggers, "leave triggers");
            GridTestSupport.Eq("m", leave.UnitId);
            GridTestSupport.Eq(2, leave.DestX);
            GridTestSupport.Eq(0, leave.DestY);
            GridTestSupport.True(leave.ThreateningEnemyIds.SequenceEqual(["e1", "e2"]), "ordinal threats");
            var stay = TacticalGrid.DisengageTriggersOpportunityAttack(board, "m", 2, 3, catalog);
            GridTestSupport.True(!stay.Triggers, "step onto enemy tile stays in reach of e2");
            GridTestSupport.Eq(0, stay.ThreateningEnemyIds.Count);
            board.Units["m"].Fighting = false;
            var down = TacticalGrid.DisengageTriggersOpportunityAttack(board, "m", 2, 0, catalog);
            GridTestSupport.True(!down.Triggers, "downed mover");
            GridTestSupport.ThrowsCode(() => TacticalGrid.DisengageTriggersOpportunityAttack(board, "m", 9, 9, catalog),
                "out_of_bounds", "destination (9, 9) is off the map");
        });

        Test("Grid Stage4 Grid-INV-27 BlastTiles radius edges include blocked tiles, y then x", () =>
        {
            var board = TacticalBoard.FromMap("pier_nine_warehouse", catalog);
            var zero = TacticalGrid.BlastTiles(board, 8, 3, 0);
            GridTestSupport.Eq(1, zero.Count);
            GridTestSupport.Eq(8, zero[0].X);
            GridTestSupport.Eq(3, zero[0].Y);
            var one = TacticalGrid.BlastTiles(board, 8, 3, 1);
            GridTestSupport.Seq(
                [(7, 2), (8, 2), (9, 2), (7, 3), (8, 3), (9, 3), (7, 4), (8, 4), (9, 4)],
                one.Select(t => (t.X, t.Y)), "radius 1");
            GridTestSupport.True(one.Any(t => t.X == 8 && t.Y == 3 && board.Tiles[3][8] == "impassable"),
                "blast includes impassable centre");
            GridTestSupport.ThrowsCode(() => TacticalGrid.BlastTiles(board, 1, 1, -1),
                "invalid_radius", "radius must be an integer >= 0");
            GridTestSupport.ThrowsCode(() => TacticalGrid.BlastTiles(board, -1, 1, 1),
                "out_of_bounds", "blast centre (-1, 1) is off the map");
        });

        Test("Grid Stage4 Grid-INV-28 ConeTiles length edges, origin excluded, Y then X", () =>
        {
            var board = TacticalBoard.FromMap("pier_nine_warehouse", catalog);
            var north = TacticalGrid.ConeTiles(board, 5, 5, "n", 1, catalog);
            GridTestSupport.Seq([(4, 4), (5, 4), (6, 4)], north.Select(t => (t.X, t.Y)), "cone n1");
            var ne = TacticalGrid.ConeTiles(board, 5, 5, "ne", 1, catalog);
            GridTestSupport.Seq([(6, 4)], ne.Select(t => (t.X, t.Y)), "cone ne1");
            var east = TacticalGrid.ConeTiles(board, 5, 5, "e", 2, catalog);
            GridTestSupport.Seq(
                [(7, 3), (6, 4), (7, 4), (6, 5), (7, 5), (6, 6), (7, 6), (7, 7)],
                east.Select(t => (t.X, t.Y)), "cone e2");
            GridTestSupport.True(east.All(t => t.X != 5 || t.Y != 5), "origin excluded");
            GridTestSupport.True(east.SequenceEqual(east.OrderBy(t => t.Y).ThenBy(t => t.X).Select(t => t)), "cone sort");
            GridTestSupport.ThrowsCode(() => TacticalGrid.ConeTiles(board, 5, 5, "n", 0, catalog),
                "invalid_length", "length must be an integer >= 1");
            GridTestSupport.ThrowsCode(() => TacticalGrid.ConeTiles(board, -1, 5, "n", 1, catalog),
                "out_of_bounds", "cone origin (-1, 5) is off the map");
            GridTestSupport.ThrowsCode(() => TacticalGrid.ConeTiles(board, 5, 5, "up", 1, catalog),
                "invalid_facing", "unknown facing up");
        });

        Test("Grid Stage4 Grid-INV-29 FacingToward eight signs and zero vector", () =>
        {
            GridTestSupport.Eq("n", TacticalGrid.FacingToward(0, 0, 0, -1));
            GridTestSupport.Eq("ne", TacticalGrid.FacingToward(0, 0, 1, -1));
            GridTestSupport.Eq("e", TacticalGrid.FacingToward(0, 0, 1, 0));
            GridTestSupport.Eq("se", TacticalGrid.FacingToward(0, 0, 1, 1));
            GridTestSupport.Eq("s", TacticalGrid.FacingToward(0, 0, 0, 1));
            GridTestSupport.Eq("sw", TacticalGrid.FacingToward(0, 0, -1, 1));
            GridTestSupport.Eq("w", TacticalGrid.FacingToward(0, 0, -1, 0));
            GridTestSupport.Eq("nw", TacticalGrid.FacingToward(0, 0, -1, -1));
            GridTestSupport.Eq("n", TacticalGrid.FacingToward(0, 0, 0, -5));
            GridTestSupport.Eq("ne", TacticalGrid.FacingToward(0, 0, 3, -1));
            GridTestSupport.ThrowsCode(() => TacticalGrid.FacingToward(1, 1, 1, 1),
                "invalid_facing", "cannot face a zero vector");
        });

        return tests;
    }
}

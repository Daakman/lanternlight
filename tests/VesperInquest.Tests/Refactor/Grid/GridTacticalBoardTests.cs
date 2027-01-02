using System.Text.Json;
using VesperInquest.Core;

static class GridTacticalBoardTests
{
    public static List<(string Name, Action Body)> RunAll()
    {
        var tests = new List<(string, Action)>();
        void Test(string name, Action body) => tests.Add((name, body));
        var catalog = GridTestSupport.Maps();

        Test("Grid Stage4 Grid-INV-08 Chebyshev distance and catalog metric", () =>
        {
            GridTestSupport.Eq(0, TacticalGrid.ChebyshevDistance(0, 0, 0, 0));
            GridTestSupport.Eq(3, TacticalGrid.ChebyshevDistance(0, 0, 3, 1));
            GridTestSupport.Eq(4, TacticalGrid.ChebyshevDistance(2, 5, 5, 1));
            GridTestSupport.Eq(1, TacticalGrid.ChebyshevDistance(4, 4, 5, 5));
            GridTestSupport.Eq(8, catalog.GetProperty("movement").GetProperty("adjacency").GetInt32());
            GridTestSupport.Eq("chebyshev", catalog.GetProperty("movement").GetProperty("distance_metric").GetString());
            var raw = File.ReadAllText(Path.Combine(TestPaths.FindDataDir(), "tactical_maps.json"));
            using var bad = JsonDocument.Parse(raw.Replace("\"adjacency\": 8", "\"adjacency\": 4"));
            GridTestSupport.ThrowsCode(() => TacticalGrid.ValidateTacticalMaps(bad.RootElement.Clone()),
                "invalid_movement", "adjacency must be 8");
            using var metric = JsonDocument.Parse(raw.Replace("\"distance_metric\": \"chebyshev\"", "\"distance_metric\": \"manhattan\""));
            GridTestSupport.ThrowsCode(() => TacticalGrid.ValidateTacticalMaps(metric.RootElement.Clone()),
                "invalid_movement", "distance_metric must be chebyshev");
        });

        Test("Grid Stage4 Grid-INV-09 NeighborOrder and facing vectors", () =>
        {
            GridTestSupport.True(TacticalGrid.NeighborOrder.SequenceEqual(["n", "ne", "e", "se", "s", "sw", "w", "nw"]),
                "neighbour order");
            var vectors = catalog.GetProperty("facing_vectors");
            GridTestSupport.Eq(0, vectors.GetProperty("n")[0].GetInt32());
            GridTestSupport.Eq(-1, vectors.GetProperty("n")[1].GetInt32());
            GridTestSupport.Eq(1, vectors.GetProperty("se")[0].GetInt32());
            GridTestSupport.Eq(1, vectors.GetProperty("se")[1].GetInt32());
            var node = System.Text.Json.Nodes.JsonNode.Parse(
                File.ReadAllText(Path.Combine(TestPaths.FindDataDir(), "tactical_maps.json")))!;
            var facings = node["facings"]!.AsArray();
            var first = facings[0]!.GetValue<string>();
            facings[0] = facings[1]!.GetValue<string>();
            facings[1] = first;
            using var bad = JsonDocument.Parse(node.ToJsonString());
            GridTestSupport.ThrowsCode(() => TacticalGrid.ValidateTacticalMaps(bad.RootElement.Clone()),
                "invalid_facings", "facings must be n through nw in neighbour order");
        });

        Test("Grid Stage4 Grid-INV-10 INV-11 occupancy: dead tiles free, downed tiles occupied", () =>
        {
            var board = GridTestSupport.OpenBoard(4, 4);
            board.PlaceUnit(GridTestSupport.Unit("live", "lanternate", 1, 1), catalog);
            board.PlaceUnit(new GridUnit { Id = "down", Faction = "opposition", X = 2, Y = 1, MovementPoints = 4, Fighting = false }, catalog);
            GridTestSupport.Eq("live", board.UnitAt(1, 1)!.Id);
            GridTestSupport.Eq("down", board.UnitAt(2, 1)!.Id);
            board.Units["live"].Alive = false;
            GridTestSupport.True(board.UnitAt(1, 1) is null, "dead unit invisible to UnitAt");
            GridTestSupport.ThrowsCode(
                () => board.PlaceUnit(GridTestSupport.Unit("x", "lanternate", 2, 1), catalog),
                "occupied", "tile (2, 1) is occupied");
            var placed = board.PlaceUnit(GridTestSupport.Unit("on_dead", "lanternate", 1, 1), catalog);
            GridTestSupport.Eq("on_dead", placed.Id);
            GridTestSupport.Eq("on_dead", board.UnitAt(1, 1)!.Id);
            GridTestSupport.True(board.InBounds(0, 0) && board.InBounds(3, 3), "in bounds");
            GridTestSupport.True(!board.InBounds(-1, 0) && !board.InBounds(4, 0) && !board.InBounds(0, 4), "out of bounds");
        });

        Test("Grid Stage4 Grid-INV-10 PlaceUnit guard codes and messages", () =>
        {
            var board = GridTestSupport.OpenBoard(3, 3);
            board.PlaceUnit(GridTestSupport.Unit("a", "lanternate", 1, 1), catalog);
            GridTestSupport.ThrowsCode(() => board.PlaceUnit(GridTestSupport.Unit("a", "lanternate", 0, 0), catalog),
                "duplicate_id", "duplicate unit id a");
            GridTestSupport.ThrowsCode(() => board.PlaceUnit(GridTestSupport.Unit("oob", "lanternate", 9, 0), catalog),
                "out_of_bounds", "oob is off the map");
            board.Tiles[0][0] = "impassable";
            GridTestSupport.ThrowsCode(() => board.PlaceUnit(GridTestSupport.Unit("wall", "lanternate", 0, 0), catalog),
                "impassable", "wall cannot stand on impassable");
            GridTestSupport.ThrowsCode(
                () => board.PlaceUnit(new GridUnit { Id = "face", Faction = "lanternate", X = 2, Y = 2, MovementPoints = 4, Facing = "up" }, catalog),
                "invalid_facing", "unknown facing up");
            GridTestSupport.ThrowsCode(() => board.GetUnit("missing"), "unknown_unit", "unknown unit missing");
        });

        Test("Grid Stage4 Grid-INV-12 own tile passable, other alive occupants block path", () =>
        {
            var board = GridTestSupport.OpenBoard(5, 5);
            board.PlaceUnit(GridTestSupport.Unit("a", "lanternate", 1, 1), catalog);
            var stay = TacticalGrid.FindPath(board, "a", 1, 1, catalog);
            GridTestSupport.True(stay.Ok, "same tile path");
            GridTestSupport.Eq(0, stay.Cost);
            GridTestSupport.Seq([(1, 1)], stay.Path, "same tile");
            board.PlaceUnit(GridTestSupport.Unit("b", "opposition", 2, 1), catalog);
            GridTestSupport.ThrowsCode(() => TacticalGrid.FindPath(board, "a", 2, 1, catalog),
                "blocked", "destination (2, 1) is blocked");
            board.Units["b"].Alive = false;
            var through = TacticalGrid.FindPath(board, "a", 2, 1, catalog);
            GridTestSupport.True(through.Ok, "dead occupant does not block");
            GridTestSupport.Eq(1, through.Cost);
        });

        Test("Grid Stage4 Grid-INV-30 FromJson fighting defaults to parsed alive", () =>
        {
            var dead = GridUnit.FromJson(JsonDocument.Parse(
                """{"id":"a","faction":"lanternate","x":1,"y":1,"movement_points":4,"alive":false}""").RootElement);
            GridTestSupport.Eq(false, dead.Alive);
            GridTestSupport.Eq(false, dead.Fighting);
            GridTestSupport.Eq("n", dead.Facing);
            var live = GridUnit.FromJson(JsonDocument.Parse(
                """{"id":"a","faction":"lanternate","x":1,"y":1,"movement_points":4}""").RootElement);
            GridTestSupport.Eq(true, live.Alive);
            GridTestSupport.Eq(true, live.Fighting);
            var down = GridUnit.FromJson(JsonDocument.Parse(
                """{"id":"a","faction":"lanternate","x":1,"y":1,"movement_points":4,"alive":true,"fighting":false}""").RootElement);
            GridTestSupport.Eq(true, down.Alive);
            GridTestSupport.Eq(false, down.Fighting);
            GridTestSupport.ThrowsCode(() => GridUnit.FromJson(JsonDocument.Parse("[]").RootElement),
                "invalid_unit", "unit payload must be an object");
            GridTestSupport.ThrowsCode(
                () => GridUnit.FromJson(JsonDocument.Parse(
                    """{"id":"a","faction":"lanternate","x":1,"y":1,"movement_points":4,"facing":"up"}""").RootElement),
                "invalid_facing", "unknown facing up");
        });

        Test("Grid Stage4 Grid-INV-31 ToDictionary unit order is ordinal id sort", () =>
        {
            var board = GridTestSupport.OpenBoard(3, 3);
            board.PlaceUnit(GridTestSupport.Unit("zeta", "lanternate", 0, 0), catalog);
            board.PlaceUnit(GridTestSupport.Unit("alpha", "opposition", 1, 0, 3, "e"), catalog);
            var dict = board.ToDictionary();
            GridTestSupport.True(dict.Keys.SequenceEqual(["map_id", "width", "height", "tiles", "hazard_profile", "units"]),
                "board keys");
            var units = (List<Dictionary<string, object?>>)dict["units"]!;
            GridTestSupport.Eq("alpha", (string)units[0]["id"]!);
            GridTestSupport.Eq("zeta", (string)units[1]["id"]!);
            GridTestSupport.True(units[0].Keys.SequenceEqual(
                ["id", "faction", "x", "y", "movement_points", "facing", "alive", "fighting"]), "unit keys");
            var unitDict = board.Units["alpha"].ToDictionary();
            GridTestSupport.Eq("e", (string)unitDict["facing"]!);
            GridTestSupport.Eq(3, (int)unitDict["movement_points"]!);
        });

        Test("Grid Stage4 Grid-INV-32 FromMap required boards, spawn defaults, hazard copy", () =>
        {
            foreach (var id in new[] { "pier_nine_warehouse", "st_vael_cloister", "sealed_lantern_vault" })
            {
                var map = TacticalGrid.GetMap(id, catalog);
                GridTestSupport.Eq(id, map.GetProperty("id").GetString());
                GridTestSupport.True(map.TryGetProperty("_tiles", out _), id + " _tiles");
            }
            GridTestSupport.ThrowsCode(() => TacticalGrid.GetMap("no_such_map", catalog),
                "unknown_map", "unknown map no_such_map");
            var spawned = TacticalBoard.FromMap("pier_nine_warehouse", catalog, placeSpawns: true);
            GridTestSupport.Eq(18, spawned.Width);
            GridTestSupport.Eq(12, spawned.Height);
            GridTestSupport.Eq(3, spawned.Units["acolyte_1"].X);
            GridTestSupport.Eq(10, spawned.Units["acolyte_1"].Y);
            GridTestSupport.Eq(4, spawned.Units["acolyte_1"].MovementPoints);
            GridTestSupport.Eq("n", spawned.Units["acolyte_1"].Facing);
            GridTestSupport.Eq("lanternate", spawned.Units["acolyte_1"].Faction);
            GridTestSupport.Eq("ash_burn", spawned.HazardProfile["tag"]);
            GridTestSupport.Eq(0, TacticalBoard.FromMap("pier_nine_warehouse", catalog, placeSpawns: false).Units.Count);
            var raw = File.ReadAllText(Path.Combine(TestPaths.FindDataDir(), "tactical_maps.json"));
            using var missing = JsonDocument.Parse(raw.Replace("\"id\": \"sealed_lantern_vault\"", "\"id\": \"sealed_lantern_vault_x\""));
            GridTestSupport.ThrowsCode(() => TacticalGrid.ValidateTacticalMaps(missing.RootElement.Clone()),
                "missing_map", "required map sealed_lantern_vault is missing");
        });

        return tests;
    }
}

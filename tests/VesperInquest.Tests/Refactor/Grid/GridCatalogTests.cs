using System.Text.Json;
using VesperInquest.Core;

static class GridCatalogTests
{
    public static List<(string Name, Action Body)> RunAll()
    {
        var tests = new List<(string, Action)>();
        void Test(string name, Action body) => tests.Add((name, body));

        Test("Grid Stage4 Grid-INV-51 preserved bug B33, fix later: cache bind vs explicit path", () =>
        {
            var dataDir = TestPaths.FindDataDir();
            var explicitPath = Path.Combine(dataDir, "tactical_maps.json");
            var fromPath = TacticalGrid.LoadTacticalMaps(explicitPath);
            GridTestSupport.Eq(1, fromPath.GetProperty("schema_version").GetInt32());
            GridTestSupport.True(fromPath.GetProperty("maps")[0].TryGetProperty("_tiles", out _), "explicit validate rebuilds _tiles");

            var bound = TacticalGrid.LoadTacticalMaps();
            GridTestSupport.Eq("pier_nine_warehouse", bound.GetProperty("maps")[0].GetProperty("id").GetString());
            var cached = TacticalGrid.Catalog(null);
            GridTestSupport.Eq(
                bound.GetProperty("maps").GetArrayLength(),
                cached.GetProperty("maps").GetArrayLength(),
                "Catalog(null) uses bound cache");
            GridTestSupport.Eq(
                bound.GetProperty("maps")[0].GetProperty("id").GetString(),
                cached.GetProperty("maps")[0].GetProperty("id").GetString());

            var again = TacticalGrid.LoadTacticalMaps(explicitPath);
            var afterExplicit = TacticalGrid.Catalog(null);
            GridTestSupport.Eq(
                cached.GetProperty("maps")[0].GetProperty("id").GetString(),
                afterExplicit.GetProperty("maps")[0].GetProperty("id").GetString(),
                "explicit path does not replace Catalog(null)");
            GridTestSupport.Eq(again.GetProperty("schema_version").GetInt32(), 1);

            var injected = TacticalGrid.Catalog(fromPath);
            GridTestSupport.Eq(
                fromPath.GetProperty("maps").GetArrayLength(),
                injected.GetProperty("maps").GetArrayLength(),
                "explicit catalog argument wins");
        });

        Test("Grid Stage4 Grid-INV-32 INV-54 ValidateTacticalMaps schema and payload messages", () =>
        {
            GridTestSupport.ThrowsCode(
                () => TacticalGrid.ValidateTacticalMaps(JsonDocument.Parse("[]").RootElement.Clone()),
                "invalid_payload", "tactical_maps.json must be an object");
            var raw = File.ReadAllText(Path.Combine(TestPaths.FindDataDir(), "tactical_maps.json"));
            using var schema = JsonDocument.Parse(raw.Replace("\"schema_version\": 1", "\"schema_version\": 2"));
            GridTestSupport.ThrowsCode(() => TacticalGrid.ValidateTacticalMaps(schema.RootElement.Clone()),
                "invalid_schema", "schema_version must be 1");
            using var cost = JsonDocument.Parse(raw.Replace("\"move_cost\": 1", "\"move_cost\": 9"));
            GridTestSupport.ThrowsCode(() => TacticalGrid.ValidateTacticalMaps(cost.RootElement.Clone()),
                "invalid_terrain", "open move_cost must be 1");
            var validated = TacticalGrid.ValidateTacticalMaps(JsonDocument.Parse(raw).RootElement.Clone());
            var ids = validated.GetProperty("maps").EnumerateArray().Select(m => m.GetProperty("id").GetString()).ToList();
            GridTestSupport.True(ids.Contains("pier_nine_warehouse") && ids.Contains("st_vael_cloister")
                && ids.Contains("sealed_lantern_vault"), "required maps");
            GridTestSupport.Eq(12, validated.GetProperty("maps")[0].GetProperty("_tiles").GetArrayLength());
        });

        Test("Grid Stage4 Grid-INV-54 DefaultDataDir walk message and AsInt guard", () =>
        {
            var dir = TacticalGrid.DefaultDataDir();
            GridTestSupport.True(File.Exists(Path.Combine(dir, "tactical_maps.json")), "data dir has maps");
            GridTestSupport.Eq(TestPaths.FindDataDir(), dir);
            var payload = JsonDocument.Parse("""{"x":1.5}""").RootElement;
            GridTestSupport.ThrowsCode(() => TacticalGrid.AsInt(payload, "x", "invalid_unit", "unit x must be an integer"),
                "invalid_unit", "unit x must be an integer");
            GridTestSupport.Eq(4, TacticalGrid.AsInt(JsonDocument.Parse("""{"movement_points":4}""").RootElement,
                "movement_points", "invalid_unit", "movement_points must be an integer"));
        });

        Test("Grid Stage4 Grid-INV-54 IsoRoomCatalog Load and Validate facade messages", () =>
        {
            GridTestSupport.Eq("iso_rooms.json", IsoRoomCatalog.FileName);
            GridTestSupport.Eq("emberreach_safehouse", IsoRoomCatalog.SafehouseRoomId);
            var first = IsoRoomCatalog.Load(TestPaths.FindDataDir());
            var second = IsoRoomCatalog.Load(TestPaths.FindDataDir());
            GridTestSupport.Eq(first.GetProperty("rooms").GetArrayLength(), second.GetProperty("rooms").GetArrayLength());
            GridTestSupport.Eq("emberreach_safehouse", first.GetProperty("safehouse_id").GetString());
            GridTestSupport.ThrowsInvalid(() => IsoRoomCatalog.Validate(JsonDocument.Parse("[]").RootElement),
                "iso_rooms.json: root must be an object");
            var node = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(Path.Combine(TestPaths.FindDataDir(), "iso_rooms.json")))!;
            node["rooms"]![0]!["width"] = 5;
            using var small = JsonDocument.Parse(node.ToJsonString());
            GridTestSupport.ThrowsInvalid(() => IsoRoomCatalog.Validate(small.RootElement.Clone()),
                "iso_rooms.json: room 'emberreach_safehouse' width/height must be 6-24");
        });

        Test("Grid Stage4 Grid-INV-32 DecodeMapTiles warehouse glyph row", () =>
        {
            var catalog = GridTestSupport.Maps();
            var map = TacticalGrid.GetMap("pier_nine_warehouse", catalog);
            var tiles = TacticalGrid.DecodeMapTiles(map, catalog);
            GridTestSupport.Eq(12, tiles.Count);
            GridTestSupport.Eq(18, tiles[0].Count);
            GridTestSupport.Eq("impassable", tiles[0][0]);
            GridTestSupport.Eq("open", tiles[1][1]);
            GridTestSupport.Eq("low_cover", tiles[2][3]);
            GridTestSupport.Eq("hazard", tiles[9][9]);
            GridTestSupport.Eq("difficult", tiles[6][1]);
            var open = TacticalGrid.TerrainDef(catalog, "open");
            GridTestSupport.Eq(1, open.GetProperty("move_cost").GetInt32());
            GridTestSupport.Eq(2, TacticalGrid.TerrainDef(catalog, "low_cover").GetProperty("move_cost").GetInt32());
        });

        return tests;
    }
}

using System.Text.Json;
using System.Text.RegularExpressions;
using Lanternfall.Core;

static class TacticalGridTests
{
    public static List<(string Name, Action Body)> RunAll()
    {
        var tests = new List<(string, Action)>();
        void Test(string name, Action body) => tests.Add((name, body));

        JsonElement Catalog() => TacticalGrid.LoadTacticalMaps();
        JsonElement Fixtures()
        {
            var root = Path.GetDirectoryName(FindDataDir())!;
            return JsonDocument.Parse(File.ReadAllText(Path.Combine(root, "tests", "tactical_grid_parity_fixtures.json"))).RootElement.Clone();
        }

        TacticalBoard Board(JsonElement catalog, JsonElement spec)
        {
            var board = TacticalBoard.FromMap(spec.GetProperty("map_id").GetString()!, catalog);
            if (spec.TryGetProperty("units", out var units))
            {
                foreach (var unit in units.EnumerateArray())
                    board.PlaceUnit(GridUnit.FromJson(unit), catalog);
            }
            return board;
        }

        Test("tactical maps load three Emberreach boards and terrain", () =>
        {
            var catalog = Catalog();
            var ids = catalog.GetProperty("maps").EnumerateArray().Select(m => m.GetProperty("id").GetString()).ToList();
            True(ids.SequenceEqual(new[] { "pier_nine_warehouse", "shrine_under_pier", "st_vael_cloister", "sealed_lantern_vault" }));
            Eq(1, catalog.GetProperty("terrain").GetProperty("open").GetProperty("move_cost").GetInt32());
            Eq(2, catalog.GetProperty("terrain").GetProperty("difficult").GetProperty("move_cost").GetInt32());
            Eq(2, catalog.GetProperty("terrain").GetProperty("low_cover").GetProperty("cover_ap").GetInt32());
            True(catalog.GetProperty("terrain").GetProperty("high_cover").GetProperty("blocks_los").GetBoolean());
            True(catalog.GetProperty("terrain").GetProperty("hazard").GetProperty("hazard").GetBoolean());
            True(!catalog.GetProperty("terrain").GetProperty("impassable").GetProperty("passable").GetBoolean());
            Eq(10, catalog.GetProperty("flanking").GetProperty("bonus_2v1").GetInt32());
            Eq(20, catalog.GetProperty("flanking").GetProperty("bonus_3v1_plus").GetInt32());
        });

        Test("tactical grid text stays original", () =>
        {
            var root = Path.GetDirectoryName(FindDataDir())!;
            var blob = File.ReadAllText(Path.Combine(root, "data", "tactical_maps.json"))
                       + File.ReadAllText(Path.Combine(root, "design", "16-tactical-grid-and-cover-spec.md"));
            var forbidden = new Regex(
                @"\b(warhammer|games workshop|dark heresy|bolter|lasgun|psyker|warp|chaos|imperium|inquisitor|adeptus|servitor|ork|eldar|tyranid|astartes)\b",
                RegexOptions.IgnoreCase);
            True(!forbidden.IsMatch(blob), "forbidden term in tactical grid text");
        });

        Test("validation rejects bad terrain and ragged rows", () =>
        {
            var raw = File.ReadAllText(Path.Combine(FindDataDir(), "tactical_maps.json"));
            using var badCost = JsonDocument.Parse(raw.Replace("\"move_cost\": 1", "\"move_cost\": 9"));
            ThrowsCode(() => TacticalGrid.ValidateTacticalMaps(badCost.RootElement.Clone()), "invalid_terrain");
            using var doc = JsonDocument.Parse(raw);
            var payload = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(doc.RootElement.GetRawText())!;
            var maps = JsonSerializer.Deserialize<List<Dictionary<string, JsonElement>>>(payload["maps"].GetRawText())!;
            var rows = JsonSerializer.Deserialize<List<string>>(maps[0]["rows"].GetRawText())!;
            rows[1] = "short";
            maps[0]["rows"] = JsonSerializer.SerializeToElement(rows);
            payload["maps"] = JsonSerializer.SerializeToElement(maps);
            ThrowsCode(() => TacticalGrid.ValidateTacticalMaps(JsonSerializer.SerializeToElement(payload)), "invalid_map");
        });

        Test("spawn boards place living units", () =>
        {
            var catalog = Catalog();
            var board = TacticalBoard.FromMap("pier_nine_warehouse", catalog, placeSpawns: true);
            True(board.Units.Keys.OrderBy(id => id).SequenceEqual(new[] { "acolyte_1", "acolyte_2", "knife_1", "knife_2" }));
            True(board.Units.Values.All(unit => unit.Alive));
            True(board.UnitAt(3, 10) is not null);
        });

        Test("parity: bresenham fixtures", () =>
        {
            foreach (var c in Fixtures().GetProperty("bresenham").EnumerateArray())
            {
                var line = TacticalGrid.BresenhamLine(
                    c.GetProperty("x0").GetInt32(), c.GetProperty("y0").GetInt32(),
                    c.GetProperty("x1").GetInt32(), c.GetProperty("y1").GetInt32());
                var expected = c.GetProperty("expected").EnumerateArray()
                    .Select(t => (t.GetProperty("x").GetInt32(), t.GetProperty("y").GetInt32())).ToList();
                True(line.SequenceEqual(expected), c.GetProperty("id").GetString() ?? "");
            }
        });

        Test("parity: line of sight fixtures", () =>
        {
            var catalog = Catalog();
            foreach (var c in Fixtures().GetProperty("los").EnumerateArray())
            {
                var board = TacticalBoard.FromMap(c.GetProperty("map_id").GetString()!, catalog);
                Eq(c.GetProperty("expected").GetBoolean(),
                    TacticalGrid.HasLineOfSight(board,
                        c.GetProperty("x0").GetInt32(), c.GetProperty("y0").GetInt32(),
                        c.GetProperty("x1").GetInt32(), c.GetProperty("y1").GetInt32(), catalog),
                    c.GetProperty("id").GetString() ?? "");
            }
        });

        Test("parity: path fixtures", () =>
        {
            var catalog = Catalog();
            foreach (var c in Fixtures().GetProperty("paths").EnumerateArray())
            {
                var board = Board(catalog, c);
                var expected = c.GetProperty("expected");
                try
                {
                    var result = TacticalGrid.FindPath(board, c.GetProperty("unit_id").GetString()!,
                        c.GetProperty("dest_x").GetInt32(), c.GetProperty("dest_y").GetInt32(), catalog);
                    Eq(expected.GetProperty("ok").GetBoolean(), result.Ok, c.GetProperty("id").GetString() ?? "");
                    Eq(expected.GetProperty("cost").GetInt32(), result.Cost);
                    True(result.Path.Select(p => (p.X, p.Y)).SequenceEqual(
                        expected.GetProperty("path").EnumerateArray()
                            .Select(t => (t.GetProperty("x").GetInt32(), t.GetProperty("y").GetInt32()))));
                }
                catch (TacticalGridException ex)
                {
                    True(!expected.GetProperty("ok").GetBoolean(), c.GetProperty("id").GetString() ?? "");
                    Eq(expected.GetProperty("reason").GetString(), ex.Code);
                }
            }
        });

        Test("parity: reachable fixtures", () =>
        {
            var catalog = Catalog();
            foreach (var c in Fixtures().GetProperty("reachable").EnumerateArray())
            {
                var board = Board(catalog, c);
                var got = TacticalGrid.ReachableTiles(board, c.GetProperty("unit_id").GetString()!, catalog);
                var expected = c.GetProperty("expected").EnumerateArray().ToList();
                Eq(expected.Count, got.Count, c.GetProperty("id").GetString() ?? "");
                for (var i = 0; i < got.Count; i++)
                {
                    Eq(expected[i].GetProperty("x").GetInt32(), got[i].X);
                    Eq(expected[i].GetProperty("y").GetInt32(), got[i].Y);
                    Eq(expected[i].GetProperty("cost").GetInt32(), got[i].Cost);
                }
            }
        });

        Test("parity: ranged shot fixtures", () =>
        {
            var catalog = Catalog();
            foreach (var c in Fixtures().GetProperty("ranged").EnumerateArray())
            {
                var board = Board(catalog, c);
                var got = TacticalGrid.EvaluateRangedShot(board,
                    c.GetProperty("attacker_id").GetString()!, c.GetProperty("defender_id").GetString()!, catalog);
                var expected = c.GetProperty("expected");
                var id = c.GetProperty("id").GetString() ?? "";
                Eq(expected.GetProperty("ok").GetBoolean(), got.Ok, id);
                Eq(NullString(expected, "reason"), got.Reason, id);
                Eq(expected.GetProperty("has_los").GetBoolean(), got.HasLos, id);
                Eq(expected.GetProperty("distance").GetInt32(), got.Distance, id);
                Eq(NullString(expected, "range_band"), got.RangeBand, id);
                Eq(expected.GetProperty("range_bs_modifier").GetInt32(), got.RangeBsModifier, id);
                Eq(NullString(expected, "cover_terrain"), got.CoverTerrain, id);
                Eq(expected.GetProperty("cover_ap").GetInt32(), got.CoverAp, id);
                Eq(expected.GetProperty("cover_bs_modifier").GetInt32(), got.CoverBsModifier, id);
                Eq(expected.GetProperty("total_bs_modifier").GetInt32(), got.TotalBsModifier, id);
            }
        });

        Test("parity: melee engagement fixtures", () =>
        {
            var catalog = Catalog();
            foreach (var c in Fixtures().GetProperty("melee").EnumerateArray())
            {
                var board = Board(catalog, c);
                var got = TacticalGrid.EvaluateMeleeEngagement(board,
                    c.GetProperty("attacker_id").GetString()!, c.GetProperty("defender_id").GetString()!, catalog);
                var expected = c.GetProperty("expected");
                var id = c.GetProperty("id").GetString() ?? "";
                Eq(expected.GetProperty("ok").GetBoolean(), got.Ok, id);
                Eq(NullString(expected, "reason"), got.Reason, id);
                Eq(expected.GetProperty("adjacent").GetBoolean(), got.Adjacent, id);
                Eq(expected.GetProperty("distance").GetInt32(), got.Distance, id);
                True(got.AlliesEngaging.SequenceEqual(expected.GetProperty("allies_engaging").EnumerateArray().Select(v => v.GetString()!)), id);
                Eq(expected.GetProperty("ally_count").GetInt32(), got.AllyCount, id);
                Eq(expected.GetProperty("gang_bonus").GetInt32(), got.GangBonus, id);
                Eq(expected.GetProperty("attacker_engaged").GetBoolean(), got.AttackerEngaged, id);
                Eq(expected.GetProperty("defender_engaged").GetBoolean(), got.DefenderEngaged, id);
            }
        });

        Test("parity: opportunity attack fixtures", () =>
        {
            var catalog = Catalog();
            foreach (var c in Fixtures().GetProperty("opportunity").EnumerateArray())
            {
                var board = Board(catalog, c);
                var got = TacticalGrid.DisengageTriggersOpportunityAttack(board,
                    c.GetProperty("unit_id").GetString()!,
                    c.GetProperty("dest_x").GetInt32(), c.GetProperty("dest_y").GetInt32(), catalog);
                var expected = c.GetProperty("expected");
                Eq(expected.GetProperty("triggers").GetBoolean(), got.Triggers, c.GetProperty("id").GetString() ?? "");
                True(got.ThreateningEnemyIds.SequenceEqual(
                    expected.GetProperty("threatening_enemy_ids").EnumerateArray().Select(v => v.GetString()!)));
            }
        });

        Test("parity: blast and cone fixtures", () =>
        {
            var catalog = Catalog();
            foreach (var c in Fixtures().GetProperty("blast").EnumerateArray())
            {
                var board = TacticalBoard.FromMap(c.GetProperty("map_id").GetString()!, catalog);
                var got = TacticalGrid.BlastTiles(board, c.GetProperty("cx").GetInt32(), c.GetProperty("cy").GetInt32(),
                    c.GetProperty("radius").GetInt32());
                True(got.Select(t => (t.X, t.Y)).SequenceEqual(
                    c.GetProperty("expected").EnumerateArray()
                        .Select(t => (t.GetProperty("x").GetInt32(), t.GetProperty("y").GetInt32()))),
                    c.GetProperty("id").GetString() ?? "");
            }
            foreach (var c in Fixtures().GetProperty("cone").EnumerateArray())
            {
                var board = TacticalBoard.FromMap(c.GetProperty("map_id").GetString()!, catalog);
                var got = TacticalGrid.ConeTiles(board, c.GetProperty("ox").GetInt32(), c.GetProperty("oy").GetInt32(),
                    c.GetProperty("facing").GetString()!, c.GetProperty("length").GetInt32(), catalog);
                True(got.Select(t => (t.X, t.Y)).SequenceEqual(
                    c.GetProperty("expected").EnumerateArray()
                        .Select(t => (t.GetProperty("x").GetInt32(), t.GetProperty("y").GetInt32()))),
                    c.GetProperty("id").GetString() ?? "");
            }
        });

        Test("parity: move and range band fixtures", () =>
        {
            var catalog = Catalog();
            foreach (var c in Fixtures().GetProperty("move").EnumerateArray())
            {
                var board = Board(catalog, c);
                var got = TacticalGrid.MoveUnit(board, c.GetProperty("unit_id").GetString()!,
                    c.GetProperty("dest_x").GetInt32(), c.GetProperty("dest_y").GetInt32(), catalog);
                var unit = board.GetUnit(c.GetProperty("unit_id").GetString()!);
                var expected = c.GetProperty("expected");
                var id = c.GetProperty("id").GetString() ?? "";
                Eq(expected.GetProperty("ok").GetBoolean(), got.Ok, id);
                Eq(expected.GetProperty("cost").GetInt32(), got.Cost, id);
                True(got.Path.Select(p => (p.X, p.Y)).SequenceEqual(
                    expected.GetProperty("path").EnumerateArray()
                        .Select(t => (t.GetProperty("x").GetInt32(), t.GetProperty("y").GetInt32()))), id);
                Eq(expected.GetProperty("movement_points").GetInt32(), got.MovementPoints, id);
                Eq(expected.GetProperty("facing").GetString(), got.Facing, id);
                Eq(expected.GetProperty("x").GetInt32(), unit.X, id);
                Eq(expected.GetProperty("y").GetInt32(), unit.Y, id);
                Eq(expected.GetProperty("hazards").GetArrayLength(), got.Hazards.Count, id);
                var i = 0;
                foreach (var hazard in expected.GetProperty("hazards").EnumerateArray())
                {
                    Eq(hazard.GetProperty("x").GetInt32(), got.Hazards[i].X, id);
                    Eq(hazard.GetProperty("tag").GetString(), got.Hazards[i].Tag, id);
                    Eq(hazard.GetProperty("damage").GetString(), got.Hazards[i].Damage, id);
                    i++;
                }
            }
            foreach (var c in Fixtures().GetProperty("range_bands").EnumerateArray())
            {
                var band = TacticalGrid.RangeBandForDistance(c.GetProperty("distance").GetInt32(), catalog);
                True(band is not null);
                Eq(c.GetProperty("expected_id").GetString(), band!.Value.GetProperty("id").GetString());
                Eq(c.GetProperty("expected_bs").GetInt32(), band.Value.GetProperty("bs_modifier").GetInt32());
            }
        });

        Test("parity: board serialization round trip", () =>
        {
            var catalog = Catalog();
            foreach (var c in Fixtures().GetProperty("serialization").EnumerateArray())
            {
                var board = TacticalBoard.FromMap(c.GetProperty("map_id").GetString()!, catalog,
                    c.GetProperty("place_spawns").GetBoolean());
                var payload = JsonSerializer.SerializeToElement(board.ToDictionary());
                var expected = c.GetProperty("expected");
                Eq(expected.GetProperty("map_id").GetString(), payload.GetProperty("map_id").GetString());
                Eq(expected.GetProperty("width").GetInt32(), payload.GetProperty("width").GetInt32());
                Eq(expected.GetProperty("units").GetArrayLength(), payload.GetProperty("units").GetArrayLength());
                var restored = TacticalBoard.FromJson(payload, catalog);
                var again = JsonSerializer.SerializeToElement(restored.ToDictionary());
                Eq(payload.GetProperty("units").GetArrayLength(), again.GetProperty("units").GetArrayLength());
                True(c.GetProperty("round_trip_equal").GetBoolean());
                for (var y = 0; y < board.Height; y++)
                    True(board.Tiles[y].SequenceEqual(restored.Tiles[y]));
            }
        });

        Test("engaged helper ignores dead units", () =>
        {
            var catalog = Catalog();
            var board = TacticalBoard.FromMap("pier_nine_warehouse", catalog);
            board.PlaceUnit(new GridUnit { Id = "a1", Faction = "lanternate", X = 5, Y = 5, MovementPoints = 4 }, catalog);
            board.PlaceUnit(new GridUnit { Id = "e1", Faction = "opposition", X = 5, Y = 6, MovementPoints = 4 }, catalog);
            True(TacticalGrid.IsEngaged(board, "a1", catalog));
            board.Units["e1"].Alive = false;
            True(!TacticalGrid.IsEngaged(board, "a1", catalog));
        });

        return tests;
    }

    static string? NullString(JsonElement obj, string name)
    {
        if (!obj.TryGetProperty(name, out var value) || value.ValueKind == JsonValueKind.Null)
            return null;
        return value.GetString();
    }

    static void Eq<T>(T expected, T actual, string what = "")
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
            throw new InvalidOperationException($"{what} expected {expected}, got {actual}");
    }

    static void True(bool condition, string what = "")
    {
        if (!condition) throw new InvalidOperationException(what is { Length: > 0 } w ? w : "expected true");
    }

    static void ThrowsCode(Action body, string code)
    {
        try { body(); }
        catch (TacticalGridException ex) when (ex.Code == code) { return; }
        throw new InvalidOperationException($"expected TacticalGridException {code}");
    }

    static string FindDataDir()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "data", "characteristics.json")))
                return Path.Combine(dir.FullName, "data");
            dir = dir.Parent;
        }
        throw new FileNotFoundException("could not locate data/characteristics.json from " + AppContext.BaseDirectory);
    }
}

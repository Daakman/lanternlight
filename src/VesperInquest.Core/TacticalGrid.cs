using System.Text.Json;

namespace VesperInquest.Core;

public sealed class TacticalGridException : InvalidOperationException
{
    public string Code { get; }
    public TacticalGridException(string code, string message) : base(message) => Code = code;
}

public sealed class GridUnit
{
    public string Id { get; set; } = "";
    public string Faction { get; set; } = "";
    public int X { get; set; }
    public int Y { get; set; }
    public int MovementPoints { get; set; }
    public string Facing { get; set; } = "n";
    public bool Alive { get; set; } = true;
    /// <summary>True while the unit can fight. Downed units stay on the board
    /// (<see cref="Alive"/> remains true) but do not engage or gang up.</summary>
    public bool Fighting { get; set; } = true;

    public Dictionary<string, object?> ToDictionary() => new()
    {
        ["id"] = Id,
        ["faction"] = Faction,
        ["x"] = X,
        ["y"] = Y,
        ["movement_points"] = MovementPoints,
        ["facing"] = Facing,
        ["alive"] = Alive,
        ["fighting"] = Fighting,
    };

    public static GridUnit FromJson(JsonElement payload)
    {
        TacticalGrid.Require(payload.ValueKind == JsonValueKind.Object, "invalid_unit", "unit payload must be an object");
        var id = payload.TryGetProperty("id", out var idEl) ? idEl.GetString() : null;
        var faction = payload.TryGetProperty("faction", out var facEl) ? facEl.GetString() : null;
        TacticalGrid.Require(!string.IsNullOrEmpty(id), "invalid_unit", "unit id is required");
        TacticalGrid.Require(!string.IsNullOrEmpty(faction), "invalid_unit", "unit faction is required");
        var facing = payload.TryGetProperty("facing", out var faceEl) ? faceEl.GetString() ?? "n" : "n";
        TacticalGrid.Require(TacticalGrid.NeighborOrder.Contains(facing), "invalid_facing", $"unknown facing {facing}");
        var alive = true;
        if (payload.TryGetProperty("alive", out var aliveEl))
        {
            TacticalGrid.Require(aliveEl.ValueKind is JsonValueKind.True or JsonValueKind.False, "invalid_unit", "alive must be a boolean");
            alive = aliveEl.GetBoolean();
        }
        var fighting = alive;
        if (payload.TryGetProperty("fighting", out var fightingEl))
        {
            TacticalGrid.Require(fightingEl.ValueKind is JsonValueKind.True or JsonValueKind.False, "invalid_unit", "fighting must be a boolean");
            fighting = fightingEl.GetBoolean();
        }
        return new GridUnit
        {
            Id = id!,
            Faction = faction!,
            X = TacticalGrid.AsInt(payload, "x", "invalid_unit", "unit x must be an integer"),
            Y = TacticalGrid.AsInt(payload, "y", "invalid_unit", "unit y must be an integer"),
            MovementPoints = TacticalGrid.AsInt(payload, "movement_points", "invalid_unit", "movement_points must be an integer"),
            Facing = facing,
            Alive = alive,
            Fighting = fighting,
        };
    }
}

public sealed class TacticalBoard
{
    public string MapId { get; set; } = "";
    public int Width { get; set; }
    public int Height { get; set; }
    public List<List<string>> Tiles { get; set; } = [];
    public Dictionary<string, GridUnit> Units { get; set; } = new(StringComparer.Ordinal);
    public Dictionary<string, string> HazardProfile { get; set; } = new(StringComparer.Ordinal);

    public bool InBounds(int x, int y) => x >= 0 && y >= 0 && x < Width && y < Height;

    public GridUnit? UnitAt(int x, int y)
    {
        foreach (var unit in Units.Values)
            if (unit.Alive && unit.X == x && unit.Y == y)
                return unit;
        return null;
    }

    public GridUnit GetUnit(string unitId)
    {
        TacticalGrid.Require(Units.TryGetValue(unitId, out var unit), "unknown_unit", $"unknown unit {unitId}");
        return unit!;
    }

    public GridUnit PlaceUnit(GridUnit unit, JsonElement? catalog = null)
    {
        var data = TacticalGrid.Catalog(catalog);
        TacticalGrid.Require(!Units.ContainsKey(unit.Id), "duplicate_id", $"duplicate unit id {unit.Id}");
        TacticalGrid.Require(InBounds(unit.X, unit.Y), "out_of_bounds", $"{unit.Id} is off the map");
        var terrain = TacticalGrid.TerrainDef(data, Tiles[unit.Y][unit.X]);
        TacticalGrid.Require(terrain.GetProperty("passable").GetBoolean(), "impassable", $"{unit.Id} cannot stand on {terrain.GetProperty("id").GetString()}");
        TacticalGrid.Require(UnitAt(unit.X, unit.Y) is null, "occupied", $"tile ({unit.X}, {unit.Y}) is occupied");
        TacticalGrid.Require(TacticalGrid.NeighborOrder.Contains(unit.Facing), "invalid_facing", $"unknown facing {unit.Facing}");
        Units[unit.Id] = unit;
        return unit;
    }

    public Dictionary<string, object?> ToDictionary()
    {
        var units = Units.Keys.OrderBy(id => id, StringComparer.Ordinal).Select(id => Units[id].ToDictionary()).ToList();
        return new Dictionary<string, object?>
        {
            ["map_id"] = MapId,
            ["width"] = Width,
            ["height"] = Height,
            ["tiles"] = Tiles.Select(row => row.ToList()).ToList(),
            ["hazard_profile"] = HazardProfile.ToDictionary(kv => kv.Key, kv => (object?)kv.Value),
            ["units"] = units,
        };
    }

    public static TacticalBoard FromJson(JsonElement payload, JsonElement? catalog = null)
    {
        var data = TacticalGrid.Catalog(catalog);
        TacticalGrid.Require(payload.ValueKind == JsonValueKind.Object, "invalid_board", "board payload must be an object");
        var width = TacticalGrid.AsInt(payload, "width", "invalid_board", "width must be an integer");
        var height = TacticalGrid.AsInt(payload, "height", "invalid_board", "height must be an integer");
        TacticalGrid.Require(payload.TryGetProperty("tiles", out var tilesEl) && tilesEl.ValueKind == JsonValueKind.Array
            && tilesEl.GetArrayLength() == height, "invalid_board", "tiles must match height");
        var tiles = new List<List<string>>();
        var y = 0;
        foreach (var row in tilesEl.EnumerateArray())
        {
            TacticalGrid.Require(row.ValueKind == JsonValueKind.Array && row.GetArrayLength() == width,
                "invalid_board", $"tile row {y} has the wrong width");
            var line = new List<string>();
            foreach (var cell in row.EnumerateArray())
            {
                var terrainId = cell.GetString() ?? "";
                TacticalGrid.Require(data.GetProperty("terrain").TryGetProperty(terrainId, out _),
                    "invalid_board", $"unknown terrain {terrainId}");
                line.Add(terrainId);
            }
            tiles.Add(line);
            y++;
        }
        var hazard = new Dictionary<string, string>(StringComparer.Ordinal);
        if (payload.TryGetProperty("hazard_profile", out var profile) && profile.ValueKind == JsonValueKind.Object)
            foreach (var prop in profile.EnumerateObject())
                hazard[prop.Name] = prop.Value.GetString() ?? "";
        var board = new TacticalBoard
        {
            MapId = payload.TryGetProperty("map_id", out var mapId) ? mapId.GetString() ?? "" : "",
            Width = width,
            Height = height,
            Tiles = tiles,
            HazardProfile = hazard,
        };
        if (payload.TryGetProperty("units", out var unitsEl))
        {
            TacticalGrid.Require(unitsEl.ValueKind == JsonValueKind.Array, "invalid_board", "units must be a list");
            foreach (var entry in unitsEl.EnumerateArray())
                board.PlaceUnit(GridUnit.FromJson(entry), data);
        }
        return board;
    }

    public static TacticalBoard FromMap(string mapId, JsonElement? catalog = null, bool placeSpawns = false)
    {
        var data = TacticalGrid.Catalog(catalog);
        var battleMap = TacticalGrid.GetMap(mapId, data);
        var tiles = TacticalGrid.DecodeMapTiles(battleMap, data);
        var hazard = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var prop in battleMap.GetProperty("hazard_profile").EnumerateObject())
            hazard[prop.Name] = prop.Value.GetString() ?? "";
        var board = new TacticalBoard
        {
            MapId = battleMap.GetProperty("id").GetString()!,
            Width = battleMap.GetProperty("width").GetInt32(),
            Height = battleMap.GetProperty("height").GetInt32(),
            Tiles = tiles,
            HazardProfile = hazard,
        };
        if (placeSpawns)
        {
            var defaultMp = data.GetProperty("movement").GetProperty("default_movement_points").GetInt32();
            foreach (var faction in battleMap.GetProperty("spawns").EnumerateObject())
            {
                foreach (var spawn in faction.Value.EnumerateArray())
                {
                    board.PlaceUnit(new GridUnit
                    {
                        Id = spawn.GetProperty("id").GetString()!,
                        Faction = faction.Name,
                        X = spawn.GetProperty("x").GetInt32(),
                        Y = spawn.GetProperty("y").GetInt32(),
                        MovementPoints = spawn.TryGetProperty("movement_points", out var mp) ? mp.GetInt32() : defaultMp,
                        Facing = spawn.TryGetProperty("facing", out var facing) ? facing.GetString() ?? "n" : "n",
                    }, data);
                }
            }
        }
        return board;
    }
}

public sealed record PathResult(bool Ok, IReadOnlyList<(int X, int Y)> Path, int Cost, string? Reason);
public sealed record ReachableTile(int X, int Y, int Cost);
public sealed record HazardTick(int X, int Y, string? Tag, string? Damage, string? DamageType, string? Condition);
public sealed record MoveResult(bool Ok, IReadOnlyList<(int X, int Y)> Path, int Cost, int MovementPoints, string Facing, IReadOnlyList<HazardTick> Hazards);
public sealed record CoverResult(string? CoverTerrain, int CoverAp, int CoverMarksmanshipModifier, int CoverRank, int? CoverX, int? CoverY);
public sealed record RangedShotContext(
    bool Ok, string? Reason, string AttackerId, string DefenderId, bool HasLos, int Distance,
    string? RangeBand, int RangeMarksmanshipModifier, string? CoverTerrain, int CoverAp, int CoverMarksmanshipModifier, int TotalMarksmanshipModifier);
public sealed record MeleeEngagementContext(
    bool Ok, string? Reason, string AttackerId, string DefenderId, bool Adjacent, int Distance,
    IReadOnlyList<string> AlliesEngaging, int AllyCount, int GangBonus, bool AttackerEngaged, bool DefenderEngaged);
public sealed record OpportunityAttackContext(bool Triggers, string UnitId, int DestX, int DestY, IReadOnlyList<string> ThreateningEnemyIds);
public sealed record TileRef(int X, int Y);

/// <summary>2D tactical grid, LoS, cover, flanking, and movement.
/// Ported from prototype/tactical_grid.py. Loads data/tactical_maps.json on its own.</summary>
public static class TacticalGrid
{
    public static readonly string[] NeighborOrder = ["n", "ne", "e", "se", "s", "sw", "w", "nw"];
    private static readonly string[] RequiredTerrain = ["open", "difficult", "low_cover", "high_cover", "hazard", "impassable"];
    private static readonly string[] RequiredMaps = ["pier_nine_warehouse", "st_vael_cloister", "sealed_lantern_vault"];
    private static readonly string[] RequiredBands = ["point_blank", "short", "standard", "long", "extreme"];
    private static JsonElement? _cached;

    public static void Require(bool condition, string code, string message)
    {
        if (!condition) throw new TacticalGridException(code, message);
    }

    public static int AsInt(JsonElement obj, string name, string code, string message)
    {
        Require(obj.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out _),
            code, message);
        return obj.GetProperty(name).GetInt32();
    }

    public static string DefaultDataDir()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            var candidate = Path.Combine(dir.FullName, "data", "tactical_maps.json");
            if (File.Exists(candidate))
                return Path.Combine(dir.FullName, "data");
            dir = dir.Parent;
        }
        throw new FileNotFoundException("could not locate data/tactical_maps.json from " + AppContext.BaseDirectory);
    }

    public static JsonElement LoadTacticalMaps(string? path = null)
    {
        var target = path ?? Path.Combine(DefaultDataDir(), "tactical_maps.json");
        using var doc = JsonDocument.Parse(File.ReadAllText(target));
        var validated = ValidateTacticalMaps(doc.RootElement.Clone());
        if (path is null) _cached = validated;
        return validated;
    }

    public static JsonElement Catalog(JsonElement? catalog) => catalog ?? _cached ?? LoadTacticalMaps();

    public static JsonElement ValidateTacticalMaps(JsonElement payload)
    {
        Require(payload.ValueKind == JsonValueKind.Object, "invalid_payload", "tactical_maps.json must be an object");
        Require(payload.TryGetProperty("schema_version", out var schema) && schema.GetInt32() == 1, "invalid_schema", "schema_version must be 1");
        Require(payload.TryGetProperty("movement", out var movement) && movement.ValueKind == JsonValueKind.Object, "invalid_movement", "movement rules are required");
        Require(movement.GetProperty("adjacency").GetInt32() == 8, "invalid_movement", "adjacency must be 8");
        Require(movement.GetProperty("distance_metric").GetString() == "chebyshev", "invalid_movement", "distance_metric must be chebyshev");
        Require(movement.GetProperty("default_movement_points").GetInt32() > 0, "invalid_movement", "default_movement_points must be > 0");

        Require(payload.TryGetProperty("facings", out var facings) && facings.EnumerateArray().Select(v => v.GetString()).SequenceEqual(NeighborOrder),
            "invalid_facings", "facings must be n through nw in neighbour order");
        var vectors = payload.GetProperty("facing_vectors");
        var expected = new Dictionary<string, (int, int)>
        {
            ["n"] = (0, -1), ["ne"] = (1, -1), ["e"] = (1, 0), ["se"] = (1, 1),
            ["s"] = (0, 1), ["sw"] = (-1, 1), ["w"] = (-1, 0), ["nw"] = (-1, -1),
        };
        foreach (var (facing, vector) in expected)
        {
            var got = vectors.GetProperty(facing);
            Require(got[0].GetInt32() == vector.Item1 && got[1].GetInt32() == vector.Item2,
                "invalid_facings", $"facing_vectors.{facing} must be [{vector.Item1}, {vector.Item2}]");
        }

        var terrain = payload.GetProperty("terrain");
        foreach (var terrainId in RequiredTerrain)
        {
            Require(terrain.TryGetProperty(terrainId, out var entry) && entry.ValueKind == JsonValueKind.Object,
                "invalid_terrain", $"missing terrain {terrainId}");
            Require(entry.GetProperty("id").GetString() == terrainId, "invalid_terrain", $"terrain {terrainId} id mismatch");
            Require(entry.GetProperty("move_cost").ValueKind == JsonValueKind.Number, "invalid_terrain", $"{terrainId} move_cost must be an integer");
            foreach (var flag in new[] { "passable", "blocks_los", "provides_cover", "hazard" })
                Require(entry.GetProperty(flag).ValueKind is JsonValueKind.True or JsonValueKind.False,
                    "invalid_terrain", $"{terrainId} {flag} must be a boolean");
            if (entry.GetProperty("passable").GetBoolean())
                Require(entry.GetProperty("move_cost").GetInt32() > 0, "invalid_terrain", $"{terrainId} passable tiles need move_cost > 0");
        }
        Require(terrain.GetProperty("open").GetProperty("move_cost").GetInt32() == 1, "invalid_terrain", "open move_cost must be 1");
        Require(terrain.GetProperty("difficult").GetProperty("move_cost").GetInt32() == 2, "invalid_terrain", "difficult move_cost must be 2");
        Require(terrain.GetProperty("low_cover").GetProperty("move_cost").GetInt32() == 2
            && !terrain.GetProperty("low_cover").GetProperty("blocks_los").GetBoolean(),
            "invalid_terrain", "low_cover must cost 2 and not block LoS");
        Require(!terrain.GetProperty("high_cover").GetProperty("passable").GetBoolean()
            && terrain.GetProperty("high_cover").GetProperty("blocks_los").GetBoolean(),
            "invalid_terrain", "high_cover must be impassable and block LoS");
        Require(terrain.GetProperty("hazard").GetProperty("move_cost").GetInt32() == 2
            && terrain.GetProperty("hazard").GetProperty("hazard").GetBoolean(),
            "invalid_terrain", "hazard must cost 2 and set hazard");
        Require(!terrain.GetProperty("impassable").GetProperty("passable").GetBoolean()
            && terrain.GetProperty("impassable").GetProperty("blocks_los").GetBoolean(),
            "invalid_terrain", "impassable must block movement and LoS");

        var bands = payload.GetProperty("range_bands").EnumerateArray().ToList();
        Require(bands.Count == 5, "invalid_range_bands", "five range bands required");
        var seenBands = new List<string>();
        var covered = new HashSet<int>();
        foreach (var band in bands)
        {
            var bandId = band.GetProperty("id").GetString()!;
            Require(RequiredBands.Contains(bandId), "invalid_range_bands", $"unknown range band {bandId}");
            Require(!seenBands.Contains(bandId), "invalid_range_bands", $"duplicate range band {bandId}");
            seenBands.Add(bandId);
            var lo = band.GetProperty("min_distance").GetInt32();
            var hi = band.GetProperty("max_distance").GetInt32();
            Require(lo >= 1 && lo <= hi, "invalid_range_bands", $"{bandId} has an invalid distance span");
            for (var dist = lo; dist <= hi; dist++)
                Require(covered.Add(dist), "invalid_range_bands", $"range bands overlap at {dist}");
        }
        Require(seenBands.SequenceEqual(RequiredBands), "invalid_range_bands", "range bands must be point_blank through extreme");
        var maxDist = bands[^1].GetProperty("max_distance").GetInt32();
        Require(covered.SetEquals(Enumerable.Range(1, maxDist)), "invalid_range_bands", "range bands must cover every distance from 1 to extreme max");

        var flanking = payload.GetProperty("flanking");
        Require(flanking.GetProperty("engaged_distance").GetInt32() == 1, "invalid_flanking", "engaged_distance must be 1");
        Require(flanking.GetProperty("bonus_2v1").GetInt32() == 10, "invalid_flanking", "bonus_2v1 must be 10");
        Require(flanking.GetProperty("bonus_3v1_plus").GetInt32() == 20, "invalid_flanking", "bonus_3v1_plus must be 20");
        var coverRules = payload.GetProperty("cover_rules");
        Require(coverRules.GetProperty("front_arc_neighbors").GetInt32() == 3, "invalid_cover_rules", "front_arc_neighbors must be 3");
        Require(coverRules.GetProperty("occupy_low_cover_counts").GetBoolean(), "invalid_cover_rules", "occupy_low_cover_counts must be true");

        var legend = payload.GetProperty("legend");
        foreach (var glyph in legend.EnumerateObject())
        {
            Require(glyph.Name.Length == 1, "invalid_legend", "legend keys must be single glyphs");
            Require(terrain.TryGetProperty(glyph.Value.GetString()!, out _), "invalid_legend", $"legend glyph {glyph.Name} maps to unknown terrain");
        }

        var maps = payload.GetProperty("maps").EnumerateArray().ToList();
        Require(maps.Count > 0, "invalid_maps", "maps must be a non-empty list");
        var seenMaps = new HashSet<string>(StringComparer.Ordinal);
        var rebuiltMaps = new List<Dictionary<string, object?>>();
        foreach (var battleMap in maps)
        {
            var mapId = battleMap.GetProperty("id").GetString() ?? "";
            Require(mapId.Length > 0, "missing_id", "map id is required");
            Require(seenMaps.Add(mapId), "duplicate_id", $"duplicate map id {mapId}");
            var width = battleMap.GetProperty("width").GetInt32();
            var height = battleMap.GetProperty("height").GetInt32();
            Require(width > 0 && height > 0, "invalid_map", $"{mapId} dimensions must be positive");
            var rows = battleMap.GetProperty("rows").EnumerateArray().Select(v => v.GetString() ?? "").ToList();
            Require(rows.Count == height, "invalid_map", $"{mapId} rows must match height");
            var tiles = new List<List<string>>();
            for (var y = 0; y < height; y++)
            {
                Require(rows[y].Length == width, "invalid_map", $"{mapId} row {y} has the wrong width");
                var line = new List<string>();
                for (var x = 0; x < width; x++)
                {
                    var glyph = rows[y][x].ToString();
                    Require(legend.TryGetProperty(glyph, out var mapped), "invalid_map", $"{mapId} unknown glyph {glyph} at ({x}, {y})");
                    line.Add(mapped.GetString()!);
                }
                tiles.Add(line);
            }
            var profile = battleMap.GetProperty("hazard_profile");
            foreach (var key in new[] { "tag", "damage", "damage_type", "condition" })
                Require(profile.TryGetProperty(key, out var value) && !string.IsNullOrEmpty(value.GetString()),
                    "invalid_map", $"{mapId} hazard_profile.{key} is required");
            var seenUnits = new HashSet<string>(StringComparer.Ordinal);
            foreach (var faction in battleMap.GetProperty("spawns").EnumerateObject())
            {
                foreach (var spawn in faction.Value.EnumerateArray())
                {
                    var unitId = spawn.GetProperty("id").GetString() ?? "";
                    Require(unitId.Length > 0, "invalid_spawn", "spawn id is required");
                    Require(seenUnits.Add(unitId), "duplicate_id", $"duplicate spawn id {unitId}");
                    var sx = spawn.GetProperty("x").GetInt32();
                    var sy = spawn.GetProperty("y").GetInt32();
                    Require(sx >= 0 && sy >= 0 && sx < width && sy < height, "invalid_spawn", $"{unitId} spawn is off the map");
                    var terrainId = tiles[sy][sx];
                    Require(terrain.GetProperty(terrainId).GetProperty("passable").GetBoolean(), "invalid_spawn", $"{unitId} spawn is not passable");
                    var facing = spawn.TryGetProperty("facing", out var faceEl) ? faceEl.GetString() ?? "n" : "n";
                    Require(NeighborOrder.Contains(facing), "invalid_spawn", $"unknown facing {facing}");
                }
            }
            rebuiltMaps.Add(MapToDictionary(battleMap, tiles));
        }
        foreach (var required in RequiredMaps)
            Require(seenMaps.Contains(required), "missing_map", $"required map {required} is missing");

        var root = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(payload.GetRawText())!;
        root["maps"] = JsonSerializer.SerializeToElement(rebuiltMaps);
        return JsonSerializer.SerializeToElement(root);
    }

    private static Dictionary<string, object?> MapToDictionary(JsonElement battleMap, List<List<string>> tiles)
    {
        var dict = JsonSerializer.Deserialize<Dictionary<string, object?>>(battleMap.GetRawText())!;
        dict["_tiles"] = tiles;
        return dict;
    }

    public static List<List<string>> DecodeMapTiles(JsonElement battleMap, JsonElement catalog)
    {
        var legend = catalog.GetProperty("legend");
        var tiles = new List<List<string>>();
        foreach (var rowEl in battleMap.GetProperty("rows").EnumerateArray())
        {
            var row = rowEl.GetString() ?? "";
            var line = new List<string>();
            foreach (var glyph in row)
                line.Add(legend.GetProperty(glyph.ToString()).GetString()!);
            tiles.Add(line);
        }
        return tiles;
    }

    public static JsonElement GetMap(string mapId, JsonElement? catalog = null)
    {
        var data = Catalog(catalog);
        foreach (var battleMap in data.GetProperty("maps").EnumerateArray())
            if (battleMap.GetProperty("id").GetString() == mapId)
                return battleMap;
        throw new TacticalGridException("unknown_map", $"unknown map {mapId}");
    }

    public static JsonElement TerrainDef(JsonElement catalog, string terrainId) =>
        catalog.GetProperty("terrain").GetProperty(terrainId);

    public static int ChebyshevDistance(int x0, int y0, int x1, int y1) =>
        Math.Max(Math.Abs(x1 - x0), Math.Abs(y1 - y0));

    public static List<(int X, int Y)> BresenhamLine(int x0, int y0, int x1, int y1)
    {
        var tiles = new List<(int X, int Y)>();
        var dx = Math.Abs(x1 - x0);
        var dy = Math.Abs(y1 - y0);
        var sx = x0 < x1 ? 1 : -1;
        var sy = y0 < y1 ? 1 : -1;
        var err = dx - dy;
        var x = x0;
        var y = y0;
        while (true)
        {
            tiles.Add((x, y));
            if (x == x1 && y == y1) break;
            var e2 = 2 * err;
            if (e2 > -dy) { err -= dy; x += sx; }
            if (e2 < dx) { err += dx; y += sy; }
        }
        return tiles;
    }

    public static string FacingToward(int x0, int y0, int x1, int y1)
    {
        var dx = Math.Sign(x1 - x0);
        var dy = Math.Sign(y1 - y0);
        Require(!(dx == 0 && dy == 0), "invalid_facing", "cannot face a zero vector");
        return (dx, dy) switch
        {
            (0, -1) => "n",
            (1, -1) => "ne",
            (1, 0) => "e",
            (1, 1) => "se",
            (0, 1) => "s",
            (-1, 1) => "sw",
            (-1, 0) => "w",
            (-1, -1) => "nw",
            _ => throw new TacticalGridException("invalid_facing", "cannot face a zero vector"),
        };
    }

    private static (int Dx, int Dy) Vector(JsonElement catalog, string facing)
    {
        Require(catalog.GetProperty("facing_vectors").TryGetProperty(facing, out var vec), "invalid_facing", $"unknown facing {facing}");
        return (vec[0].GetInt32(), vec[1].GetInt32());
    }

    private static string AdjacentFacing(string facing, int step)
    {
        var index = Array.IndexOf(NeighborOrder, facing);
        return NeighborOrder[(index + step + 8) % 8];
    }

    public static bool CanFight(GridUnit unit) => unit.Alive && unit.Fighting;

    public static bool IsEngaged(TacticalBoard board, string unitId, JsonElement? catalog = null)
    {
        var data = Catalog(catalog);
        var unit = board.GetUnit(unitId);
        if (!CanFight(unit)) return false;
        var reach = data.GetProperty("flanking").GetProperty("engaged_distance").GetInt32();
        foreach (var other in board.Units.Values)
            if (CanFight(other) && other.Faction != unit.Faction
                && ChebyshevDistance(unit.X, unit.Y, other.X, other.Y) == reach)
                return true;
        return false;
    }

    private static bool PassableStep(TacticalBoard board, GridUnit unit, int x, int y, JsonElement catalog)
    {
        if (!board.InBounds(x, y)) return false;
        var terrain = TerrainDef(catalog, board.Tiles[y][x]);
        if (!terrain.GetProperty("passable").GetBoolean()) return false;
        var occupant = board.UnitAt(x, y);
        return occupant is null || occupant.Id == unit.Id;
    }

    public static PathResult FindPath(TacticalBoard board, string unitId, int destX, int destY, JsonElement? catalog = null)
    {
        var data = Catalog(catalog);
        var unit = board.GetUnit(unitId);
        Require(unit.Alive, "unit_dead", $"{unitId} is not alive");
        Require(board.InBounds(destX, destY), "out_of_bounds", $"destination ({destX}, {destY}) is off the map");
        if (unit.X == destX && unit.Y == destY)
            return new PathResult(true, [(unit.X, unit.Y)], 0, null);
        Require(PassableStep(board, unit, destX, destY, data), "blocked", $"destination ({destX}, {destY}) is blocked");

        var start = (unit.X, unit.Y);
        var goal = (destX, destY);
        var best = new Dictionary<(int X, int Y), int> { [start] = 0 };
        var parent = new Dictionary<(int X, int Y), (int X, int Y)>();
        var heap = new PriorityQueue<(int X, int Y), (int Cost, int Y, int X)>();
        heap.Enqueue(start, (0, start.Y, start.X));
        while (heap.Count > 0)
        {
            heap.TryDequeue(out var current, out var priority);
            if (!best.TryGetValue(current, out var recorded) || priority.Cost != recorded)
                continue;
            if (current == goal) break;
            foreach (var facing in NeighborOrder)
            {
                var (dx, dy) = Vector(data, facing);
                var next = (current.X + dx, current.Y + dy);
                if (!PassableStep(board, unit, next.Item1, next.Item2, data)) continue;
                var step = TerrainDef(data, board.Tiles[next.Item2][next.Item1]).GetProperty("move_cost").GetInt32();
                var newCost = priority.Cost + step;
                if (!best.TryGetValue(next, out var previous) || newCost < previous)
                {
                    best[next] = newCost;
                    parent[next] = current;
                    heap.Enqueue(next, (newCost, next.Item2, next.Item1));
                }
            }
        }
        if (!best.ContainsKey(goal))
            return new PathResult(false, [], 0, "no_path");
        var path = new List<(int X, int Y)> { goal };
        var cursor = goal;
        while (cursor != start)
        {
            cursor = parent[cursor];
            path.Add(cursor);
        }
        path.Reverse();
        return new PathResult(true, path, best[goal], null);
    }

    public static List<ReachableTile> ReachableTiles(TacticalBoard board, string unitId, JsonElement? catalog = null, int? movementPoints = null)
    {
        var data = Catalog(catalog);
        var unit = board.GetUnit(unitId);
        Require(unit.Alive, "unit_dead", $"{unitId} is not alive");
        var budget = movementPoints ?? unit.MovementPoints;
        var start = (unit.X, unit.Y);
        var best = new Dictionary<(int X, int Y), int> { [start] = 0 };
        var heap = new PriorityQueue<(int X, int Y), (int Cost, int Y, int X)>();
        heap.Enqueue(start, (0, start.Y, start.X));
        while (heap.Count > 0)
        {
            heap.TryDequeue(out var current, out var priority);
            if (!best.TryGetValue(current, out var recorded) || priority.Cost != recorded)
                continue;
            foreach (var facing in NeighborOrder)
            {
                var (dx, dy) = Vector(data, facing);
                var next = (current.X + dx, current.Y + dy);
                if (!PassableStep(board, unit, next.Item1, next.Item2, data)) continue;
                var step = TerrainDef(data, board.Tiles[next.Item2][next.Item1]).GetProperty("move_cost").GetInt32();
                var newCost = priority.Cost + step;
                if (newCost > budget) continue;
                if (!best.TryGetValue(next, out var previous) || newCost < previous)
                {
                    best[next] = newCost;
                    heap.Enqueue(next, (newCost, next.Item2, next.Item1));
                }
            }
        }
        return best.Where(kv => kv.Key.X != start.X || kv.Key.Y != start.Y)
            .Select(kv => new ReachableTile(kv.Key.X, kv.Key.Y, kv.Value))
            .OrderBy(t => t.Y).ThenBy(t => t.X).ToList();
    }

    public static MoveResult MoveUnit(TacticalBoard board, string unitId, int destX, int destY, JsonElement? catalog = null)
    {
        var data = Catalog(catalog);
        var unit = board.GetUnit(unitId);
        var result = FindPath(board, unitId, destX, destY, data);
        Require(result.Ok, "no_path", $"{unitId} cannot reach ({destX}, {destY})");
        Require(result.Cost <= unit.MovementPoints, "insufficient_mp",
            $"{unitId} needs {result.Cost} MP and has {unit.MovementPoints}");
        var hazards = new List<HazardTick>();
        foreach (var (x, y) in result.Path.Skip(1))
        {
            if (TerrainDef(data, board.Tiles[y][x]).GetProperty("hazard").GetBoolean())
            {
                hazards.Add(new HazardTick(
                    x, y,
                    board.HazardProfile.GetValueOrDefault("tag"),
                    board.HazardProfile.GetValueOrDefault("damage"),
                    board.HazardProfile.GetValueOrDefault("damage_type"),
                    board.HazardProfile.GetValueOrDefault("condition")));
            }
        }
        if (result.Path.Count >= 2)
        {
            var prev = result.Path[^2];
            unit.Facing = FacingToward(prev.X, prev.Y, destX, destY);
        }
        unit.X = destX;
        unit.Y = destY;
        unit.MovementPoints -= result.Cost;
        return new MoveResult(true, result.Path, result.Cost, unit.MovementPoints, unit.Facing, hazards);
    }

    public static bool HasLineOfSight(TacticalBoard board, int x0, int y0, int x1, int y1, JsonElement? catalog = null)
    {
        var data = Catalog(catalog);
        Require(board.InBounds(x0, y0) && board.InBounds(x1, y1), "out_of_bounds", "LoS endpoints must be on the map");
        var line = BresenhamLine(x0, y0, x1, y1);
        for (var i = 1; i < line.Count - 1; i++)
        {
            var (x, y) = line[i];
            if (TerrainDef(data, board.Tiles[y][x]).GetProperty("blocks_los").GetBoolean())
                return false;
        }
        return true;
    }

    public static JsonElement? RangeBandForDistance(int distance, JsonElement? catalog = null)
    {
        var data = Catalog(catalog);
        foreach (var band in data.GetProperty("range_bands").EnumerateArray())
            if (band.GetProperty("min_distance").GetInt32() <= distance && distance <= band.GetProperty("max_distance").GetInt32())
                return band;
        return null;
    }

    public static CoverResult EvaluateCover(TacticalBoard board, GridUnit attacker, GridUnit defender, JsonElement? catalog = null)
    {
        var data = Catalog(catalog);
        var incoming = FacingToward(defender.X, defender.Y, attacker.X, attacker.Y);
        var facings = new[] { AdjacentFacing(incoming, -1), incoming, AdjacentFacing(incoming, 1) };
        var candidates = new List<(int X, int Y)> { (defender.X, defender.Y) };
        foreach (var facing in facings)
        {
            var (dx, dy) = Vector(data, facing);
            candidates.Add((defender.X + dx, defender.Y + dy));
        }
        CoverResult? best = null;
        foreach (var (x, y) in candidates)
        {
            if (!board.InBounds(x, y)) continue;
            var terrain = TerrainDef(data, board.Tiles[y][x]);
            if (!terrain.GetProperty("provides_cover").GetBoolean()) continue;
            if (x == defender.X && y == defender.Y && !data.GetProperty("cover_rules").GetProperty("occupy_low_cover_counts").GetBoolean())
                continue;
            var candidate = new CoverResult(
                terrain.GetProperty("id").GetString(),
                terrain.GetProperty("cover_ap").GetInt32(),
                terrain.GetProperty("mrk_modifier").GetInt32(),
                terrain.GetProperty("cover_rank").GetInt32(),
                x, y);
            if (best is null) { best = candidate; continue; }
            var better = candidate.CoverRank > best.CoverRank
                || (candidate.CoverRank == best.CoverRank && candidate.CoverMarksmanshipModifier < best.CoverMarksmanshipModifier)
                || (candidate.CoverRank == best.CoverRank && candidate.CoverMarksmanshipModifier == best.CoverMarksmanshipModifier
                    && string.CompareOrdinal(candidate.CoverTerrain, best.CoverTerrain) < 0);
            if (better) best = candidate;
        }
        return best ?? new CoverResult(null, 0, 0, 0, null, null);
    }

    public static RangedShotContext EvaluateRangedShot(TacticalBoard board, string attackerId, string defenderId, JsonElement? catalog = null)
    {
        var data = Catalog(catalog);
        var attacker = board.GetUnit(attackerId);
        var defender = board.GetUnit(defenderId);
        if (!attacker.Alive || !defender.Alive)
            return new RangedShotContext(false, "unit_dead", attackerId, defenderId, false, 0, null, 0, null, 0, 0, 0);
        var distance = ChebyshevDistance(attacker.X, attacker.Y, defender.X, defender.Y);
        if (distance == 0)
            return new RangedShotContext(false, "same_tile", attackerId, defenderId, false, 0, null, 0, null, 0, 0, 0);
        var los = HasLineOfSight(board, attacker.X, attacker.Y, defender.X, defender.Y, data);
        if (!los)
            return new RangedShotContext(false, "no_los", attackerId, defenderId, false, distance, null, 0, null, 0, 0, 0);
        var band = RangeBandForDistance(distance, data);
        if (band is null)
            return new RangedShotContext(false, "out_of_range", attackerId, defenderId, true, distance, null, 0, null, 0, 0, 0);
        var cover = EvaluateCover(board, attacker, defender, data);
        var rangeMarksmanship = band.Value.GetProperty("mrk_modifier").GetInt32();
        return new RangedShotContext(
            true, null, attackerId, defenderId, true, distance,
            band.Value.GetProperty("id").GetString(), rangeMarksmanship,
            cover.CoverTerrain, cover.CoverAp, cover.CoverMarksmanshipModifier, rangeMarksmanship + cover.CoverMarksmanshipModifier);
    }

    public static MeleeEngagementContext EvaluateMeleeEngagement(TacticalBoard board, string attackerId, string defenderId, JsonElement? catalog = null)
    {
        var data = Catalog(catalog);
        var attacker = board.GetUnit(attackerId);
        var defender = board.GetUnit(defenderId);
        var reach = data.GetProperty("flanking").GetProperty("engaged_distance").GetInt32();
        var distance = ChebyshevDistance(attacker.X, attacker.Y, defender.X, defender.Y);
        var allies = new List<string>();
        if (CanFight(attacker) && defender.Alive)
        {
            foreach (var unit in board.Units.Values)
                if (CanFight(unit) && unit.Faction == attacker.Faction
                    && ChebyshevDistance(unit.X, unit.Y, defender.X, defender.Y) <= reach)
                    allies.Add(unit.Id);
            allies.Sort(StringComparer.Ordinal);
        }
        var gang = 0;
        if (allies.Count >= 3) gang = data.GetProperty("flanking").GetProperty("bonus_3v1_plus").GetInt32();
        else if (allies.Count == 2) gang = data.GetProperty("flanking").GetProperty("bonus_2v1").GetInt32();
        var adjacent = CanFight(attacker) && defender.Alive && attacker.Faction != defender.Faction && distance == reach;
        string? reason = adjacent ? null : (!CanFight(attacker) || !defender.Alive ? "unit_dead" : "not_adjacent");
        return new MeleeEngagementContext(
            adjacent, reason, attackerId, defenderId, adjacent, distance, allies, allies.Count,
            adjacent ? gang : 0,
            CanFight(attacker) && IsEngaged(board, attackerId, data),
            defender.Alive && IsEngaged(board, defenderId, data));
    }

    public static OpportunityAttackContext DisengageTriggersOpportunityAttack(
        TacticalBoard board, string unitId, int destX, int destY, JsonElement? catalog = null)
    {
        var data = Catalog(catalog);
        var unit = board.GetUnit(unitId);
        Require(board.InBounds(destX, destY), "out_of_bounds", $"destination ({destX}, {destY}) is off the map");
        var reach = data.GetProperty("flanking").GetProperty("engaged_distance").GetInt32();
        var threats = new List<string>();
        if (CanFight(unit))
        {
            foreach (var other in board.Units.Values)
            {
                if (!CanFight(other) || other.Faction == unit.Faction) continue;
                var currently = ChebyshevDistance(unit.X, unit.Y, other.X, other.Y) <= reach;
                var still = ChebyshevDistance(destX, destY, other.X, other.Y) <= reach;
                if (currently && !still) threats.Add(other.Id);
            }
        }
        threats.Sort(StringComparer.Ordinal);
        return new OpportunityAttackContext(threats.Count > 0, unitId, destX, destY, threats);
    }

    public static List<TileRef> BlastTiles(TacticalBoard board, int cx, int cy, int radius)
    {
        Require(radius >= 0, "invalid_radius", "radius must be an integer >= 0");
        Require(board.InBounds(cx, cy), "out_of_bounds", $"blast centre ({cx}, {cy}) is off the map");
        var tiles = new List<TileRef>();
        for (var y = 0; y < board.Height; y++)
            for (var x = 0; x < board.Width; x++)
                if (ChebyshevDistance(cx, cy, x, y) <= radius)
                    tiles.Add(new TileRef(x, y));
        return tiles;
    }

    public static List<TileRef> ConeTiles(TacticalBoard board, int ox, int oy, string facing, int length, JsonElement? catalog = null)
    {
        var data = Catalog(catalog);
        Require(length >= 1, "invalid_length", "length must be an integer >= 1");
        Require(board.InBounds(ox, oy), "out_of_bounds", $"cone origin ({ox}, {oy}) is off the map");
        var (fx, fy) = Vector(data, facing);
        var tiles = new List<TileRef>();
        for (var y = 0; y < board.Height; y++)
        {
            for (var x = 0; x < board.Width; x++)
            {
                var dist = ChebyshevDistance(ox, oy, x, y);
                if (dist < 1 || dist > length) continue;
                var vx = x - ox;
                var vy = y - oy;
                bool inside;
                if (fx != 0 && fy != 0) inside = vx * fx > 0 && vy * fy > 0;
                else if (fx != 0) inside = vx * fx > 0 && Math.Abs(vy) <= Math.Abs(vx);
                else inside = vy * fy > 0 && Math.Abs(vx) <= Math.Abs(vy);
                if (inside) tiles.Add(new TileRef(x, y));
            }
        }
        return tiles.OrderBy(t => t.Y).ThenBy(t => t.X).ToList();
    }
}

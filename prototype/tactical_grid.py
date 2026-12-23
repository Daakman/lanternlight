"""2D tactical grid, line-of-sight, cover, flanking, and movement.

Python is the reference implementation. C# TacticalGrid.cs must match these
APIs and the fixtures in tests/tactical_grid_parity_fixtures.json.

This module loads data/tactical_maps.json on its own so it does not depend on
data_loader.py.
"""
from __future__ import annotations

import heapq
import json
import pathlib
from dataclasses import dataclass, field


class TacticalGridError(ValueError):
    """Structured tactical-grid failure."""

    def __init__(self, code: str, message: str):
        super().__init__(message)
        self.code = code
        self.message = message


NEIGHBOR_ORDER = ("n", "ne", "e", "se", "s", "sw", "w", "nw")
REQUIRED_TERRAIN = ("open", "difficult", "low_cover", "high_cover", "hazard", "impassable")
REQUIRED_MAPS = ("pier_nine_warehouse", "st_vael_cloister", "sealed_lantern_vault")
REQUIRED_BANDS = ("point_blank", "short", "standard", "long", "extreme")


def default_data_dir() -> pathlib.Path:
    return pathlib.Path(__file__).resolve().parents[1] / "data"


def _require(condition, code, message):
    if not condition:
        raise TacticalGridError(code, message)


def _as_int(value, code, message):
    if isinstance(value, bool) or not isinstance(value, int):
        raise TacticalGridError(code, message)
    return value


def _as_bool(value, code, message):
    if not isinstance(value, bool):
        raise TacticalGridError(code, message)
    return value


def _sign(value: int) -> int:
    if value > 0:
        return 1
    if value < 0:
        return -1
    return 0


def chebyshev_distance(x0: int, y0: int, x1: int, y1: int) -> int:
    return max(abs(x1 - x0), abs(y1 - y0))


def bresenham_line(x0: int, y0: int, x1: int, y1: int) -> list[tuple[int, int]]:
    """Integer Bresenham ray, inclusive of both endpoints."""
    tiles: list[tuple[int, int]] = []
    dx = abs(x1 - x0)
    dy = abs(y1 - y0)
    sx = 1 if x0 < x1 else -1
    sy = 1 if y0 < y1 else -1
    err = dx - dy
    x, y = x0, y0
    while True:
        tiles.append((x, y))
        if x == x1 and y == y1:
            break
        e2 = 2 * err
        if e2 > -dy:
            err -= dy
            x += sx
        if e2 < dx:
            err += dx
            y += sy
    return tiles


def validate_tactical_maps(payload: dict) -> dict:
    """Raise TacticalGridError on the first schema problem."""
    _require(isinstance(payload, dict), "invalid_payload", "tactical_maps.json must be an object")
    _require(payload.get("schema_version") == 1, "invalid_schema", "schema_version must be 1")

    movement = payload.get("movement")
    _require(isinstance(movement, dict), "invalid_movement", "movement rules are required")
    _require(movement.get("adjacency") == 8, "invalid_movement", "adjacency must be 8")
    _require(movement.get("distance_metric") == "chebyshev", "invalid_movement", "distance_metric must be chebyshev")
    _as_int(movement.get("default_movement_points"), "invalid_movement", "default_movement_points must be an integer")
    _require(movement["default_movement_points"] > 0, "invalid_movement", "default_movement_points must be > 0")

    facings = payload.get("facings")
    _require(facings == list(NEIGHBOR_ORDER), "invalid_facings", "facings must be n through nw in neighbour order")
    vectors = payload.get("facing_vectors")
    _require(isinstance(vectors, dict), "invalid_facings", "facing_vectors required")
    expected_vectors = {
        "n": [0, -1], "ne": [1, -1], "e": [1, 0], "se": [1, 1],
        "s": [0, 1], "sw": [-1, 1], "w": [-1, 0], "nw": [-1, -1],
    }
    for facing, vector in expected_vectors.items():
        _require(vectors.get(facing) == vector, "invalid_facings", f"facing_vectors.{facing} must be {vector}")

    terrain = payload.get("terrain")
    _require(isinstance(terrain, dict), "invalid_terrain", "terrain definitions required")
    for terrain_id in REQUIRED_TERRAIN:
        entry = terrain.get(terrain_id)
        _require(isinstance(entry, dict), "invalid_terrain", f"missing terrain {terrain_id}")
        _require(entry.get("id") == terrain_id, "invalid_terrain", f"terrain {terrain_id} id mismatch")
        _as_int(entry.get("move_cost"), "invalid_terrain", f"{terrain_id} move_cost must be an integer")
        _as_bool(entry.get("passable"), "invalid_terrain", f"{terrain_id} passable must be a boolean")
        _as_bool(entry.get("blocks_los"), "invalid_terrain", f"{terrain_id} blocks_los must be a boolean")
        _as_bool(entry.get("provides_cover"), "invalid_terrain", f"{terrain_id} provides_cover must be a boolean")
        _as_int(entry.get("cover_rank"), "invalid_terrain", f"{terrain_id} cover_rank must be an integer")
        _as_int(entry.get("cover_ap"), "invalid_terrain", f"{terrain_id} cover_ap must be an integer")
        _as_int(entry.get("bs_modifier"), "invalid_terrain", f"{terrain_id} bs_modifier must be an integer")
        _as_bool(entry.get("hazard"), "invalid_terrain", f"{terrain_id} hazard must be a boolean")
        if entry["passable"]:
            _require(entry["move_cost"] > 0, "invalid_terrain", f"{terrain_id} passable tiles need move_cost > 0")
    _require(terrain["open"]["move_cost"] == 1, "invalid_terrain", "open move_cost must be 1")
    _require(terrain["difficult"]["move_cost"] == 2, "invalid_terrain", "difficult move_cost must be 2")
    _require(terrain["low_cover"]["move_cost"] == 2 and not terrain["low_cover"]["blocks_los"],
             "invalid_terrain", "low_cover must cost 2 and not block LoS")
    _require(not terrain["high_cover"]["passable"] and terrain["high_cover"]["blocks_los"],
             "invalid_terrain", "high_cover must be impassable and block LoS")
    _require(terrain["hazard"]["move_cost"] == 2 and terrain["hazard"]["hazard"],
             "invalid_terrain", "hazard must cost 2 and set hazard")
    _require(not terrain["impassable"]["passable"] and terrain["impassable"]["blocks_los"],
             "invalid_terrain", "impassable must block movement and LoS")

    bands = payload.get("range_bands")
    _require(isinstance(bands, list) and len(bands) == 5, "invalid_range_bands", "five range bands required")
    seen_bands = []
    covered = set()
    for band in bands:
        _require(isinstance(band, dict), "invalid_range_bands", "range band entries must be objects")
        band_id = band.get("id")
        _require(band_id in REQUIRED_BANDS, "invalid_range_bands", f"unknown range band {band_id!r}")
        _require(band_id not in seen_bands, "invalid_range_bands", f"duplicate range band {band_id}")
        seen_bands.append(band_id)
        lo = _as_int(band.get("min_distance"), "invalid_range_bands", "min_distance must be an integer")
        hi = _as_int(band.get("max_distance"), "invalid_range_bands", "max_distance must be an integer")
        _as_int(band.get("bs_modifier"), "invalid_range_bands", "bs_modifier must be an integer")
        _require(1 <= lo <= hi, "invalid_range_bands", f"{band_id} has an invalid distance span")
        for dist in range(lo, hi + 1):
            _require(dist not in covered, "invalid_range_bands", f"range bands overlap at {dist}")
            covered.add(dist)
    _require(tuple(seen_bands) == REQUIRED_BANDS, "invalid_range_bands", "range bands must be point_blank through extreme")
    _require(covered == set(range(1, bands[-1]["max_distance"] + 1)),
             "invalid_range_bands", "range bands must cover every distance from 1 to extreme max")

    flanking = payload.get("flanking")
    _require(isinstance(flanking, dict), "invalid_flanking", "flanking rules required")
    _require(flanking.get("engaged_distance") == 1, "invalid_flanking", "engaged_distance must be 1")
    _require(flanking.get("bonus_2v1") == 10, "invalid_flanking", "bonus_2v1 must be 10")
    _require(flanking.get("bonus_3v1_plus") == 20, "invalid_flanking", "bonus_3v1_plus must be 20")

    cover_rules = payload.get("cover_rules")
    _require(isinstance(cover_rules, dict), "invalid_cover_rules", "cover_rules required")
    _require(cover_rules.get("front_arc_neighbors") == 3, "invalid_cover_rules", "front_arc_neighbors must be 3")
    _require(cover_rules.get("occupy_low_cover_counts") is True, "invalid_cover_rules",
             "occupy_low_cover_counts must be true")

    legend = payload.get("legend")
    _require(isinstance(legend, dict) and legend, "invalid_legend", "legend required")
    for glyph, terrain_id in legend.items():
        _require(isinstance(glyph, str) and len(glyph) == 1, "invalid_legend", "legend keys must be single glyphs")
        _require(terrain_id in terrain, "invalid_legend", f"legend glyph {glyph!r} maps to unknown terrain")

    maps = payload.get("maps")
    _require(isinstance(maps, list) and maps, "invalid_maps", "maps must be a non-empty list")
    seen_maps = set()
    for battle_map in maps:
        _require(isinstance(battle_map, dict), "invalid_maps", "map entries must be objects")
        map_id = battle_map.get("id")
        _require(isinstance(map_id, str) and map_id, "missing_id", "map id is required")
        _require(map_id not in seen_maps, "duplicate_id", f"duplicate map id {map_id!r}")
        seen_maps.add(map_id)
        width = _as_int(battle_map.get("width"), "invalid_map", f"{map_id} width must be an integer")
        height = _as_int(battle_map.get("height"), "invalid_map", f"{map_id} height must be an integer")
        _require(width > 0 and height > 0, "invalid_map", f"{map_id} dimensions must be positive")
        rows = battle_map.get("rows")
        _require(isinstance(rows, list) and len(rows) == height, "invalid_map", f"{map_id} rows must match height")
        tiles = []
        for y, row in enumerate(rows):
            _require(isinstance(row, str) and len(row) == width, "invalid_map", f"{map_id} row {y} has the wrong width")
            line = []
            for x, glyph in enumerate(row):
                _require(glyph in legend, "invalid_map", f"{map_id} unknown glyph {glyph!r} at {(x, y)}")
                line.append(legend[glyph])
            tiles.append(line)
        battle_map["_tiles"] = tiles
        profile = battle_map.get("hazard_profile")
        _require(isinstance(profile, dict), "invalid_map", f"{map_id} needs a hazard_profile")
        for key in ("tag", "damage", "damage_type", "condition"):
            _require(isinstance(profile.get(key), str) and profile[key], "invalid_map",
                     f"{map_id} hazard_profile.{key} is required")
        spawns = battle_map.get("spawns")
        _require(isinstance(spawns, dict) and spawns, "invalid_map", f"{map_id} needs spawns")
        seen_units = set()
        for faction, units in spawns.items():
            _require(isinstance(faction, str) and faction, "invalid_spawn", "spawn faction ids must be strings")
            _require(isinstance(units, list), "invalid_spawn", f"{map_id} spawn list for {faction} must be a list")
            for spawn in units:
                _require(isinstance(spawn, dict), "invalid_spawn", "spawn entries must be objects")
                unit_id = spawn.get("id")
                _require(isinstance(unit_id, str) and unit_id, "invalid_spawn", "spawn id is required")
                _require(unit_id not in seen_units, "duplicate_id", f"duplicate spawn id {unit_id!r}")
                seen_units.add(unit_id)
                sx = _as_int(spawn.get("x"), "invalid_spawn", "spawn x must be an integer")
                sy = _as_int(spawn.get("y"), "invalid_spawn", "spawn y must be an integer")
                _require(0 <= sx < width and 0 <= sy < height, "invalid_spawn", f"{unit_id} spawn is off the map")
                terrain_id = tiles[sy][sx]
                _require(terrain[terrain_id]["passable"], "invalid_spawn", f"{unit_id} spawn is not passable")
                mp = spawn.get("movement_points", movement["default_movement_points"])
                _as_int(mp, "invalid_spawn", "spawn movement_points must be an integer")
                _require(mp >= 0, "invalid_spawn", "spawn movement_points must be >= 0")
                facing = spawn.get("facing", "n")
                _require(facing in NEIGHBOR_ORDER, "invalid_spawn", f"unknown facing {facing!r}")
    for required in REQUIRED_MAPS:
        _require(required in seen_maps, "missing_map", f"required map {required} is missing")
    return payload


def load_tactical_maps(path: str | pathlib.Path | None = None) -> dict:
    target = pathlib.Path(path) if path else default_data_dir() / "tactical_maps.json"
    with open(target, encoding="utf-8") as handle:
        payload = json.load(handle)
    return validate_tactical_maps(payload)


def _catalog(catalog: dict | None) -> dict:
    return catalog if catalog is not None else load_tactical_maps()


def terrain_at(board: TacticalBoard, x: int, y: int, catalog: dict | None = None) -> dict:
    payload = _catalog(catalog)
    _require(board.in_bounds(x, y), "out_of_bounds", f"tile {(x, y)} is off the map")
    return payload["terrain"][board.tiles[y][x]]


def facing_toward(x0: int, y0: int, x1: int, y1: int) -> str:
    dx = _sign(x1 - x0)
    dy = _sign(y1 - y0)
    _require(not (dx == 0 and dy == 0), "invalid_facing", "cannot face a zero vector")
    lookup = {
        (0, -1): "n", (1, -1): "ne", (1, 0): "e", (1, 1): "se",
        (0, 1): "s", (-1, 1): "sw", (-1, 0): "w", (-1, -1): "nw",
    }
    return lookup[(dx, dy)]


def _vector(catalog: dict, facing: str) -> tuple[int, int]:
    _require(facing in catalog["facing_vectors"], "invalid_facing", f"unknown facing {facing!r}")
    vx, vy = catalog["facing_vectors"][facing]
    return int(vx), int(vy)


def _adjacent_facing(facing: str, step: int) -> str:
    index = NEIGHBOR_ORDER.index(facing)
    return NEIGHBOR_ORDER[(index + step) % 8]


@dataclass
class GridUnit:
    id: str
    faction: str
    x: int
    y: int
    movement_points: int
    facing: str = "n"
    alive: bool = True

    def to_dict(self) -> dict:
        return {
            "id": self.id,
            "faction": self.faction,
            "x": self.x,
            "y": self.y,
            "movement_points": self.movement_points,
            "facing": self.facing,
            "alive": self.alive,
        }

    @classmethod
    def from_dict(cls, payload: dict) -> GridUnit:
        _require(isinstance(payload, dict), "invalid_unit", "unit payload must be an object")
        unit_id = payload.get("id")
        faction = payload.get("faction")
        _require(isinstance(unit_id, str) and unit_id, "invalid_unit", "unit id is required")
        _require(isinstance(faction, str) and faction, "invalid_unit", "unit faction is required")
        facing = payload.get("facing", "n")
        _require(facing in NEIGHBOR_ORDER, "invalid_facing", f"unknown facing {facing!r}")
        alive = payload.get("alive", True)
        _require(isinstance(alive, bool), "invalid_unit", "alive must be a boolean")
        return cls(
            id=unit_id,
            faction=faction,
            x=_as_int(payload.get("x"), "invalid_unit", "unit x must be an integer"),
            y=_as_int(payload.get("y"), "invalid_unit", "unit y must be an integer"),
            movement_points=_as_int(payload.get("movement_points"), "invalid_unit",
                                    "movement_points must be an integer"),
            facing=facing,
            alive=alive,
        )


@dataclass
class TacticalBoard:
    map_id: str
    width: int
    height: int
    tiles: list[list[str]]
    units: dict[str, GridUnit] = field(default_factory=dict)
    hazard_profile: dict = field(default_factory=dict)

    def in_bounds(self, x: int, y: int) -> bool:
        return 0 <= x < self.width and 0 <= y < self.height

    def unit_at(self, x: int, y: int) -> GridUnit | None:
        for unit in self.units.values():
            if unit.alive and unit.x == x and unit.y == y:
                return unit
        return None

    def get_unit(self, unit_id: str) -> GridUnit:
        unit = self.units.get(unit_id)
        _require(unit is not None, "unknown_unit", f"unknown unit {unit_id!r}")
        return unit

    def place_unit(self, unit: GridUnit, catalog: dict | None = None) -> GridUnit:
        payload = _catalog(catalog)
        _require(unit.id not in self.units, "duplicate_id", f"duplicate unit id {unit.id!r}")
        _require(self.in_bounds(unit.x, unit.y), "out_of_bounds", f"{unit.id} is off the map")
        terrain = payload["terrain"][self.tiles[unit.y][unit.x]]
        _require(terrain["passable"], "impassable", f"{unit.id} cannot stand on {terrain['id']}")
        occupant = self.unit_at(unit.x, unit.y)
        _require(occupant is None, "occupied", f"tile {(unit.x, unit.y)} is occupied")
        _require(unit.facing in NEIGHBOR_ORDER, "invalid_facing", f"unknown facing {unit.facing!r}")
        self.units[unit.id] = unit
        return unit

    def to_dict(self) -> dict:
        units = [self.units[unit_id].to_dict() for unit_id in sorted(self.units)]
        return {
            "map_id": self.map_id,
            "width": self.width,
            "height": self.height,
            "tiles": [list(row) for row in self.tiles],
            "hazard_profile": dict(self.hazard_profile),
            "units": units,
        }

    @classmethod
    def from_dict(cls, payload: dict, catalog: dict | None = None) -> TacticalBoard:
        data = _catalog(catalog)
        _require(isinstance(payload, dict), "invalid_board", "board payload must be an object")
        width = _as_int(payload.get("width"), "invalid_board", "width must be an integer")
        height = _as_int(payload.get("height"), "invalid_board", "height must be an integer")
        tiles = payload.get("tiles")
        _require(isinstance(tiles, list) and len(tiles) == height, "invalid_board", "tiles must match height")
        parsed = []
        for y, row in enumerate(tiles):
            _require(isinstance(row, list) and len(row) == width, "invalid_board", f"tile row {y} has the wrong width")
            line = []
            for terrain_id in row:
                _require(terrain_id in data["terrain"], "invalid_board", f"unknown terrain {terrain_id!r}")
                line.append(terrain_id)
            parsed.append(line)
        board = cls(
            map_id=str(payload.get("map_id") or ""),
            width=width,
            height=height,
            tiles=parsed,
            hazard_profile=dict(payload.get("hazard_profile") or {}),
        )
        units = payload.get("units") or []
        _require(isinstance(units, list), "invalid_board", "units must be a list")
        for entry in units:
            board.place_unit(GridUnit.from_dict(entry), data)
        return board

    @classmethod
    def from_map(cls, map_id: str, catalog: dict | None = None, place_spawns: bool = False) -> TacticalBoard:
        data = _catalog(catalog)
        battle_map = get_map(map_id, data)
        board = cls(
            map_id=battle_map["id"],
            width=battle_map["width"],
            height=battle_map["height"],
            tiles=[list(row) for row in battle_map["_tiles"]],
            hazard_profile=dict(battle_map["hazard_profile"]),
        )
        if place_spawns:
            for faction, spawns in battle_map["spawns"].items():
                for spawn in spawns:
                    board.place_unit(GridUnit(
                        id=spawn["id"],
                        faction=faction,
                        x=spawn["x"],
                        y=spawn["y"],
                        movement_points=spawn.get("movement_points", data["movement"]["default_movement_points"]),
                        facing=spawn.get("facing", "n"),
                    ), data)
        return board


def get_map(map_id: str, catalog: dict | None = None) -> dict:
    data = _catalog(catalog)
    for battle_map in data["maps"]:
        if battle_map["id"] == map_id:
            return battle_map
    raise TacticalGridError("unknown_map", f"unknown map {map_id!r}")


def is_engaged(board: TacticalBoard, unit_id: str, catalog: dict | None = None) -> bool:
    data = _catalog(catalog)
    unit = board.get_unit(unit_id)
    if not unit.alive:
        return False
    reach = data["flanking"]["engaged_distance"]
    for other in board.units.values():
        if other.alive and other.faction != unit.faction:
            if chebyshev_distance(unit.x, unit.y, other.x, other.y) == reach:
                return True
    return False


def _passable_step(board: TacticalBoard, unit: GridUnit, x: int, y: int, catalog: dict) -> bool:
    if not board.in_bounds(x, y):
        return False
    terrain = catalog["terrain"][board.tiles[y][x]]
    if not terrain["passable"]:
        return False
    occupant = board.unit_at(x, y)
    if occupant is not None and occupant.id != unit.id:
        return False
    return True


def find_path(board: TacticalBoard, unit_id: str, dest_x: int, dest_y: int,
              catalog: dict | None = None) -> dict:
    data = _catalog(catalog)
    unit = board.get_unit(unit_id)
    _require(unit.alive, "unit_dead", f"{unit_id} is not alive")
    _require(board.in_bounds(dest_x, dest_y), "out_of_bounds", f"destination {(dest_x, dest_y)} is off the map")
    if unit.x == dest_x and unit.y == dest_y:
        return {"ok": True, "path": [(unit.x, unit.y)], "cost": 0}
    _require(_passable_step(board, unit, dest_x, dest_y, data), "blocked",
             f"destination {(dest_x, dest_y)} is blocked")

    start = (unit.x, unit.y)
    goal = (dest_x, dest_y)
    best: dict[tuple[int, int], int] = {start: 0}
    parent: dict[tuple[int, int], tuple[int, int]] = {}
    heap: list[tuple[int, int, int]] = [(0, start[1], start[0])]
    while heap:
        cost, y, x = heapq.heappop(heap)
        if cost != best.get((x, y)):
            continue
        if (x, y) == goal:
            break
        for facing in NEIGHBOR_ORDER:
            dx, dy = _vector(data, facing)
            nx, ny = x + dx, y + dy
            if not _passable_step(board, unit, nx, ny, data):
                continue
            step = data["terrain"][board.tiles[ny][nx]]["move_cost"]
            new_cost = cost + step
            previous = best.get((nx, ny))
            if previous is None or new_cost < previous:
                best[(nx, ny)] = new_cost
                parent[(nx, ny)] = (x, y)
                heapq.heappush(heap, (new_cost, ny, nx))
    if goal not in best:
        return {"ok": False, "path": [], "cost": 0, "reason": "no_path"}
    path = [goal]
    cursor = goal
    while cursor != start:
        cursor = parent[cursor]
        path.append(cursor)
    path.reverse()
    return {"ok": True, "path": path, "cost": best[goal]}


def reachable_tiles(board: TacticalBoard, unit_id: str, catalog: dict | None = None,
                    movement_points: int | None = None) -> list[dict]:
    data = _catalog(catalog)
    unit = board.get_unit(unit_id)
    _require(unit.alive, "unit_dead", f"{unit_id} is not alive")
    budget = unit.movement_points if movement_points is None else int(movement_points)
    start = (unit.x, unit.y)
    best: dict[tuple[int, int], int] = {start: 0}
    heap: list[tuple[int, int, int]] = [(0, start[1], start[0])]
    while heap:
        cost, y, x = heapq.heappop(heap)
        if cost != best.get((x, y)):
            continue
        for facing in NEIGHBOR_ORDER:
            dx, dy = _vector(data, facing)
            nx, ny = x + dx, y + dy
            if not _passable_step(board, unit, nx, ny, data):
                continue
            step = data["terrain"][board.tiles[ny][nx]]["move_cost"]
            new_cost = cost + step
            if new_cost > budget:
                continue
            previous = best.get((nx, ny))
            if previous is None or new_cost < previous:
                best[(nx, ny)] = new_cost
                heapq.heappush(heap, (new_cost, ny, nx))
    tiles = [{"x": x, "y": y, "cost": cost} for (x, y), cost in best.items()]
    tiles.sort(key=lambda item: (item["y"], item["x"]))
    return tiles


def move_unit(board: TacticalBoard, unit_id: str, dest_x: int, dest_y: int,
              catalog: dict | None = None) -> dict:
    data = _catalog(catalog)
    unit = board.get_unit(unit_id)
    result = find_path(board, unit_id, dest_x, dest_y, data)
    _require(result["ok"], "no_path", f"{unit_id} cannot reach {(dest_x, dest_y)}")
    _require(result["cost"] <= unit.movement_points, "insufficient_mp",
             f"{unit_id} needs {result['cost']} MP and has {unit.movement_points}")
    hazards = []
    path = result["path"]
    for x, y in path[1:]:
        if data["terrain"][board.tiles[y][x]]["hazard"]:
            hazards.append({
                "x": x,
                "y": y,
                "tag": board.hazard_profile.get("tag"),
                "damage": board.hazard_profile.get("damage"),
                "damage_type": board.hazard_profile.get("damage_type"),
                "condition": board.hazard_profile.get("condition"),
            })
    if len(path) >= 2:
        prev_x, prev_y = path[-2]
        unit.facing = facing_toward(prev_x, prev_y, dest_x, dest_y)
    unit.x = dest_x
    unit.y = dest_y
    unit.movement_points -= result["cost"]
    return {
        "ok": True,
        "path": path,
        "cost": result["cost"],
        "movement_points": unit.movement_points,
        "facing": unit.facing,
        "hazards": hazards,
    }


def has_line_of_sight(board: TacticalBoard, x0: int, y0: int, x1: int, y1: int,
                      catalog: dict | None = None) -> bool:
    data = _catalog(catalog)
    _require(board.in_bounds(x0, y0) and board.in_bounds(x1, y1), "out_of_bounds", "LoS endpoints must be on the map")
    line = bresenham_line(x0, y0, x1, y1)
    for x, y in line[1:-1]:
        if data["terrain"][board.tiles[y][x]]["blocks_los"]:
            return False
    return True


def range_band_for_distance(distance: int, catalog: dict | None = None) -> dict | None:
    data = _catalog(catalog)
    for band in data["range_bands"]:
        if band["min_distance"] <= distance <= band["max_distance"]:
            return band
    return None


def _cover_candidates(board: TacticalBoard, defender: GridUnit, attacker: GridUnit,
                      catalog: dict) -> list[tuple[int, int]]:
    incoming = facing_toward(defender.x, defender.y, attacker.x, attacker.y)
    facings = [_adjacent_facing(incoming, -1), incoming, _adjacent_facing(incoming, 1)]
    tiles = [(defender.x, defender.y)]
    for facing in facings:
        dx, dy = _vector(catalog, facing)
        tiles.append((defender.x + dx, defender.y + dy))
    return tiles


def evaluate_cover(board: TacticalBoard, attacker: GridUnit, defender: GridUnit,
                   catalog: dict | None = None) -> dict:
    data = _catalog(catalog)
    best = None
    for x, y in _cover_candidates(board, defender, attacker, data):
        if not board.in_bounds(x, y):
            continue
        terrain = data["terrain"][board.tiles[y][x]]
        if not terrain["provides_cover"]:
            continue
        if (x, y) == (defender.x, defender.y) and not data["cover_rules"]["occupy_low_cover_counts"]:
            continue
        candidate = {
            "cover_terrain": terrain["id"],
            "cover_ap": terrain["cover_ap"],
            "cover_bs_modifier": terrain["bs_modifier"],
            "cover_rank": terrain["cover_rank"],
            "cover_x": x,
            "cover_y": y,
        }
        if best is None:
            best = candidate
            continue
        better = (
            candidate["cover_rank"] > best["cover_rank"]
            or (candidate["cover_rank"] == best["cover_rank"]
                and candidate["cover_bs_modifier"] < best["cover_bs_modifier"])
            or (candidate["cover_rank"] == best["cover_rank"]
                and candidate["cover_bs_modifier"] == best["cover_bs_modifier"]
                and candidate["cover_terrain"] < best["cover_terrain"])
        )
        if better:
            best = candidate
    if best is None:
        return {
            "cover_terrain": None,
            "cover_ap": 0,
            "cover_bs_modifier": 0,
            "cover_rank": 0,
            "cover_x": None,
            "cover_y": None,
        }
    return best


def evaluate_ranged_shot(board: TacticalBoard, attacker_id: str, defender_id: str,
                         catalog: dict | None = None) -> dict:
    data = _catalog(catalog)
    attacker = board.get_unit(attacker_id)
    defender = board.get_unit(defender_id)
    context = {
        "ok": False,
        "reason": None,
        "attacker_id": attacker_id,
        "defender_id": defender_id,
        "has_los": False,
        "distance": 0,
        "range_band": None,
        "range_bs_modifier": 0,
        "cover_terrain": None,
        "cover_ap": 0,
        "cover_bs_modifier": 0,
        "total_bs_modifier": 0,
    }
    if not attacker.alive or not defender.alive:
        context["reason"] = "unit_dead"
        return context
    distance = chebyshev_distance(attacker.x, attacker.y, defender.x, defender.y)
    context["distance"] = distance
    if distance == 0:
        context["reason"] = "same_tile"
        return context
    los = has_line_of_sight(board, attacker.x, attacker.y, defender.x, defender.y, data)
    context["has_los"] = los
    if not los:
        context["reason"] = "no_los"
        return context
    band = range_band_for_distance(distance, data)
    if band is None:
        context["reason"] = "out_of_range"
        return context
    cover = evaluate_cover(board, attacker, defender, data)
    context["range_band"] = band["id"]
    context["range_bs_modifier"] = band["bs_modifier"]
    context["cover_terrain"] = cover["cover_terrain"]
    context["cover_ap"] = cover["cover_ap"]
    context["cover_bs_modifier"] = cover["cover_bs_modifier"]
    context["total_bs_modifier"] = band["bs_modifier"] + cover["cover_bs_modifier"]
    context["ok"] = True
    return context


def _allies_engaging(board: TacticalBoard, attacker: GridUnit, defender: GridUnit, reach: int) -> list[str]:
    ids = []
    for unit in board.units.values():
        if unit.alive and unit.faction == attacker.faction:
            if chebyshev_distance(unit.x, unit.y, defender.x, defender.y) <= reach:
                ids.append(unit.id)
    ids.sort()
    return ids


def evaluate_melee_engagement(board: TacticalBoard, attacker_id: str, defender_id: str,
                              catalog: dict | None = None) -> dict:
    data = _catalog(catalog)
    attacker = board.get_unit(attacker_id)
    defender = board.get_unit(defender_id)
    reach = data["flanking"]["engaged_distance"]
    distance = chebyshev_distance(attacker.x, attacker.y, defender.x, defender.y)
    allies = _allies_engaging(board, attacker, defender, reach) if attacker.alive and defender.alive else []
    gang = 0
    if len(allies) >= 3:
        gang = data["flanking"]["bonus_3v1_plus"]
    elif len(allies) == 2:
        gang = data["flanking"]["bonus_2v1"]
    adjacent = (
        attacker.alive and defender.alive and attacker.faction != defender.faction and distance == reach
    )
    return {
        "ok": adjacent,
        "reason": None if adjacent else ("unit_dead" if (not attacker.alive or not defender.alive) else "not_adjacent"),
        "attacker_id": attacker_id,
        "defender_id": defender_id,
        "adjacent": adjacent,
        "distance": distance,
        "allies_engaging": allies,
        "ally_count": len(allies),
        "gang_bonus": gang if adjacent else 0,
        "attacker_engaged": is_engaged(board, attacker_id, data) if attacker.alive else False,
        "defender_engaged": is_engaged(board, defender_id, data) if defender.alive else False,
    }


def disengage_triggers_opportunity_attack(board: TacticalBoard, unit_id: str, dest_x: int, dest_y: int,
                                          catalog: dict | None = None) -> dict:
    data = _catalog(catalog)
    unit = board.get_unit(unit_id)
    _require(board.in_bounds(dest_x, dest_y), "out_of_bounds", f"destination {(dest_x, dest_y)} is off the map")
    reach = data["flanking"]["engaged_distance"]
    threats = []
    if unit.alive:
        for other in board.units.values():
            if not other.alive or other.faction == unit.faction:
                continue
            currently = chebyshev_distance(unit.x, unit.y, other.x, other.y) <= reach
            still = chebyshev_distance(dest_x, dest_y, other.x, other.y) <= reach
            if currently and not still:
                threats.append(other.id)
    threats.sort()
    return {
        "triggers": bool(threats),
        "unit_id": unit_id,
        "dest_x": dest_x,
        "dest_y": dest_y,
        "threatening_enemy_ids": threats,
    }


def blast_tiles(board: TacticalBoard, cx: int, cy: int, radius: int) -> list[dict]:
    _require(isinstance(radius, int) and not isinstance(radius, bool) and radius >= 0,
             "invalid_radius", "radius must be an integer >= 0")
    _require(board.in_bounds(cx, cy), "out_of_bounds", f"blast centre {(cx, cy)} is off the map")
    tiles = []
    for y in range(board.height):
        for x in range(board.width):
            if chebyshev_distance(cx, cy, x, y) <= radius:
                tiles.append({"x": x, "y": y})
    return tiles


def cone_tiles(board: TacticalBoard, ox: int, oy: int, facing: str, length: int,
               catalog: dict | None = None) -> list[dict]:
    data = _catalog(catalog)
    _require(isinstance(length, int) and not isinstance(length, bool) and length >= 1,
             "invalid_length", "length must be an integer >= 1")
    _require(board.in_bounds(ox, oy), "out_of_bounds", f"cone origin {(ox, oy)} is off the map")
    fx, fy = _vector(data, facing)
    tiles = []
    for y in range(board.height):
        for x in range(board.width):
            dist = chebyshev_distance(ox, oy, x, y)
            if dist < 1 or dist > length:
                continue
            vx, vy = x - ox, y - oy
            if fx != 0 and fy != 0:
                inside = (vx * fx > 0) and (vy * fy > 0)
            elif fx != 0:
                inside = (vx * fx > 0) and (abs(vy) <= abs(vx))
            else:
                inside = (vy * fy > 0) and (abs(vx) <= abs(vy))
            if inside:
                tiles.append({"x": x, "y": y})
    tiles.sort(key=lambda item: (item["y"], item["x"]))
    return tiles

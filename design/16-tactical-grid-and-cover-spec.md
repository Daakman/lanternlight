# Tactical Grid, Line-of-Sight, Cover, Flanking & Movement Spec

Vesper Inquest confrontations use a square tile grid. All terrain costs,
range bands, cover values, flanking bonuses, and the three Emberreach
maps live in `data/tactical_maps.json`. C#
(`src/VesperInquest.Core/TacticalGrid.cs`) is the only rules engine. It
must match `tests/tactical_grid_parity_fixtures.json`.

The loader is self-contained. It does not go through `data_loader.py` or
`GameData.cs`. Combat resolution stays in the existing combat engines;
this module only answers positioning questions those engines can later
consume.

## 1. Coordinates and facing

- Origin is the north-west tile `(0, 0)`.
- `x` increases east. `y` increases south.
- Distance is Chebyshev: `max(|dx|, |dy|)`.
- Movement is 8-way. A diagonal step costs the destination tile's
  `move_cost`, same as a cardinal step.
- Facings are `n`, `ne`, `e`, `se`, `s`, `sw`, `w`, `nw`.
- `facing_toward(from, to)` snaps the vector with `sign(dx)` and
  `sign(dy)`. A zero vector is rejected.

## 2. Terrain

| Id | Move cost | Passable | Blocks LoS | Cover |
|---|---|---|---|---|
| `open` | 1 | yes | no | none |
| `difficult` | 2 | yes | no | none |
| `low_cover` | 2 | yes | no | AP 2, MRK −10 |
| `high_cover` | — | no | yes | AP 4, MRK −20 when peeked from an adjacent tile |
| `hazard` | 2 | yes | no | none; applies the map hazard profile on enter |
| `impassable` | — | no | yes | none |

Hazard profiles are per map: Pier Nine `ash_burn` (fire / burning),
St. Vael `censer_smoke` (toxic / blinded), Lantern Vault `ward_flare`
(energy / stunned). Entering a hazard tile records a tick; damage
application stays with the combat engines.

## 3. Range bands

Distance is Chebyshev tiles between attacker and defender.

| Band | Distance | MRK modifier |
|---|---|---|
| Point-Blank | 1–2 | +30 |
| Short | 3–6 | +10 |
| Standard | 7–12 | +0 |
| Long | 13–24 | −10 |
| Extreme | 25–99 | −30 |

A shot at distance 0 (same tile) is illegal. Distance above 99 is out of
range.

## 4. Maps

Three original confrontation maps match the Emberreach Campaign Arc:

1. `pier_nine_warehouse` — Case 1, Ash-Ledger of Pier Nine. Crates,
   gantry pillars, ash-drift floor, burning spill.
2. `st_vael_cloister` — Case 2, Cinder Choir of St. Vael. Pews as low
   cover, stone columns, censer hazards.
3. `sealed_lantern_vault` — Case 3, Sealed Lantern Vault. Reliquary
   plinths, warded floor hazards, tight choke points.

Each map stores `width`, `height`, legend rows, a hazard profile, and
default spawns. Load validation rejects unknown glyphs, ragged rows,
duplicate map ids, blocked spawn tiles, and missing required terrain.

## 5. Units and occupancy

A `GridUnit` has `id`, `faction`, `x`, `y`, `movement_points`, `facing`,
and `alive`. Living units occupy their tile. Dead units do not block
movement or grant flanking. Two living units cannot share a tile.
Units do not block line-of-sight.

`is_engaged` is true when a living, fighting enemy is at Chebyshev distance 1. Downed units still occupy their tile, but they do not engage, grant gang-up, or trigger opportunity attacks.

## 6. Pathfinding

`find_path`, `reachable_tiles`, and `move_unit` use Dijkstra on 8-way
steps.

Priority and expansion order are fully deterministic:

1. Lowest path cost
2. Then lowest row `y`
3. Then lowest column `x`

Neighbours are considered in facing order `n`, `ne`, `e`, `se`, `s`,
`sw`, `w`, `nw`. A parent is recorded only when the new cost is strictly
better, so the first writer wins and the path is unique.

The start tile is included in `reachable_tiles` at cost 0. Impassable
tiles, high cover, map edges, and living occupants are blocked. The
moving unit may leave its own tile. `move_unit` spends path cost from
`movement_points`, updates `x`/`y`, faces the last step, and lists
hazard ticks for entered hazard tiles.

## 7. Line-of-sight

`has_line_of_sight` walks an integer Bresenham ray from attacker to
defender:

```
dx = abs(x1 - x0); dy = abs(y1 - y0)
sx = +1 if x0 < x1 else -1
sy = +1 if y0 < y1 else -1
err = dx - dy
loop:
  visit (x, y)
  if (x, y) == (x1, y1): stop
  e2 = 2 * err
  if e2 > -dy: err -= dy; x += sx
  if e2 <  dx: err += dx; y += sy
```

The start and end tiles never block. Any intermediate tile whose terrain
has `blocks_los` breaks the ray. Same-tile rays succeed as a degenerate
line of one tile; ranged shots still reject distance 0.

## 8. Directional cover and ranged shots

`evaluate_ranged_shot` returns a `RangedShotContext`:

- `has_los`, `distance`, `range_band`, `range_bs_modifier`
- `cover_terrain`, `cover_ap`, `cover_bs_modifier`
- `total_bs_modifier` = range MRK + cover MRK
- `ok` is false when LoS is blocked, the units share a tile, a unit is
  missing or dead, or the distance is outside the band table

Cover uses the defender's front arc toward the attacker:

1. `incoming = facing_toward(defender, attacker)`
2. Candidate tiles are the defender's own tile plus the three neighbours
   in the incoming facing and the two adjacent 8-way facings
3. A candidate grants cover when its terrain `provides_cover` is true
4. Occupying `low_cover` counts
5. If several candidates qualify, the highest `cover_rank` wins; ties
   keep the lower `bs_modifier`, then the terrain id

High cover never occupies a unit tile; it applies only when the
defender peeks from an adjacent front-arc tile.

## 9. Melee, flanking, and opportunity attacks

`evaluate_melee_engagement` requires living units at Chebyshev distance
1. `allies_engaging` counts living units of the attacker's faction,
including the attacker, that are adjacent to the defender.

| Allies engaging the defender | MEL bonus |
|---|---|
| 1 | 0 |
| 2 | +10 |
| 3 or more | +20 |

`disengage_triggers_opportunity_attack` is true when the mover is alive
and at least one living enemy is adjacent to the current tile but not
adjacent to the destination. Circling while remaining adjacent to every
current threat does not trigger. The result lists those enemy ids in
id order.

## 10. Area templates

- `blast_tiles(cx, cy, radius)` returns every in-bounds tile whose
  Chebyshev distance from the centre is `<= radius`, sorted by `(y, x)`.
  Radius 0 is the centre tile only.
- `cone_tiles(ox, oy, facing, length)` returns in-bounds tiles at
  Chebyshev distance `1..length` inside a 90-degree cone:
  - Cardinal facing: the forward component is positive and the
    perpendicular offset is `<=` the forward component
  - Diagonal facing: both axis components point along the facing

The origin tile is excluded from a cone.

## 11. Serialization

`TacticalBoard` round-trips through JSON with `map_id`, `width`,
`height`, `tiles` (row-major terrain ids), and `units`. Load rebuilds
occupancy from living units and re-validates bounds, terrain ids, and
unique unit ids.

## 12. Out of scope

Initiative UI, enemy path AI, hit locations, and damage application are
later Phase 3b work. This engine stays a positioning and modifier
oracle.

# Stage 3 — Input subsystem spec

> **Stage 3R.** This spec is amended by `docs/refactor/stage3-reconciliation.md`. Where this file and that reconciliation disagree, the reconciliation wins. Invariant ids are unchanged. Amended invariants are marked `(amended)`.

Doc-only design for the Input subsystem of the Vesper Inquest clean-room port.
Zero behaviour change. Implementation agents port; they do not fix bugs, unify
APIs, or refresh `tests/golden/emberreach_seed42_cases3.txt`.

This spec is the contract for Input after Stage 2 migration step 11. A later
agent can implement from this file plus the current Input-owned source. A third
agent can write tests from the numbered invariants, the public API header, and
the behaviour list without reading design notes.

Game terms: retinue, Acolyte, Lantern-Spark, Hollow Backlash. Placeholder
geometry stays intentional.

---

## 1. Responsibility and boundary

### 1.1 Responsibility (blueprint §2.11)

Input owns UI input and focus routing without Godot: who receives a click,
modal and tooltip capture, HUD versus map, and screen-to-tile picking at
arbitrary zoom and pan. The Godot camera node stays in Input because it is
input plus clamp, not drawing.

Input does **not** interpret a successful map pick as a move, attack, walk, or
dialogue choice. Blueprint §2.6: Game2D tile-click interpretation stays in
Renderer. Blueprint §2.4: exploration pick **geometry** stays in Grid
(`IsoRoomCatalog.PickExplore`); exploration pick **decision** stays in Grid
(`ExplorePickDecider`). Input converts a pointer into world space, asks Grid
to pick, and decides whether the map is allowed to receive that pointer.

### 1.2 What Input owns after the rewrite

| Kind | Paths |
|---|---|
| Current file (move) | `godot/Scripts/Game2D/IsoCamera2D.cs` → `godot/Scripts/Input/IsoCamera2D.cs` |
| New Core | `src/VesperInquest.Core/Input/ViewportTransform.cs`, `IsoPicker.cs`, `FocusSnapshot.cs`, `FocusRouter.cs` |
| New Godot | `godot/Scripts/Input/GodotFocusSnapshot.cs` |
| Added Core (this spec) | `src/VesperInquest.Core/Input/IsoCameraModel.cs` — Godot-free camera state so pan/zoom/follow/clamp are testable headless. See §1.4 Q7. |

Namespace: Core files use `VesperInquest.Core.Input`. Godot node scripts stay
in the global namespace (blueprint §4). Architecture tests key off folder.

### 1.3 Allowed dependencies

Input may depend on:

- **Catalog** — view DTOs and snapshot contracts (`ShellScreen` and related
  view bags once they live under `Catalog/Contracts/`).
- **Grid** — `IsoMath` projection, inverse pick, camera clamp; `IsoRoomView` /
  `IsoRoomPick`; `IsoRoomCatalog.PickExplore`.
- **Hud** — hit rects and text plates (`IsoScreenRect`, label/token rects).
  Godot Hud nodes may be read by `GodotFocusSnapshot` for live rects and
  mouse filters. Input must not change Hud layout.

Input must **not** depend on Session behaviour, Renderer, Combat, Campaign,
Persistence, Entities, Rules, Rng, or Harness. Core Input must not reference
Godot. Godot Input files may use Godot types.

Renderer may call Input. Harness may call Input. Session must not call Input.

### 1.4 Open boundary questions

Each item records the least invasive assumption this spec uses. The boundary
in §1.1–§1.3 is unchanged.

**Q1. Current pick and focus code lives in Renderer and Hud files.**
Today Input owns only `IsoCamera2D.cs`. Screen-to-world conversion, board
unhandled clicks, `MapClickBlocked`, overlay mouse filters, and modal no-ops
live in Renderer (`Game2D*.cs`, `TacticalBoard2D.cs`, `ExplorationBoard2D.cs`)
and Hud (`CombatHud2D.cs`, `ExplorationHud2D.cs`). Blueprint step 11 adds Core
picker/router and moves the camera; step 12 lets Renderer call Input.
**Assumption:** Input extraction adds the Core APIs and moves the camera.
Until Renderer step 12, live Game2D keeps its current call sites. After both
steps, live picking and routing must match the behaviours in §8. Input agents
do not edit Renderer or Hud files.

**Q2. Combat HUD canvas layer.**
Blueprint §8.2 says “combat HUD 0”. `CombatHud2D` never assigns `Layer`.
Godot 4 `CanvasLayer.Layer` defaults to **1**. Background is `-1`
(`Game2D.cs:126`), narrative overlay `10` / sparks `12`
(`Game2DScreens.cs:413-418`), exploration HUD `11` (`ExplorationHud2D.cs:65`).
**Ruling (Stage 3R Input Q2):** preserve the live default layer **1** for combat HUD. Do not correct it to 0.

**Q3. `ShellScreen` and view DTOs are not yet under Catalog.**
Blueprint §3 says Hud and Input read view DTOs from Catalog, not Session.
On this branch `ShellScreen` lives in `src/VesperInquest.Core/Shell/GameShellViews.cs`.
`IsoRoomView` lives in Grid’s `IsoRoomLayout.cs`.
**Assumption:** Input compiles against the current type names in
`VesperInquest.Core`. After Catalog contracts land, the same type names remain.
Input never calls `GameShell`.

**Q4. Tooltip capture is named in the blueprint; live Game2D has no tooltip node.**
Hover text is a click-through Hud label (`CombatHud2D` hover `MouseFilter.Ignore`).
**Assumption:** `FocusSnapshot.TooltipVisible` is false and `TooltipRects` is
empty unless an adapter supplies rects. When rects are supplied, a hit on a
blocking tooltip rect routes to `PointerTargetKind.Tooltip` and sets
`MapClickAllowed = false`.

**Q5. Live pick uses Godot’s canvas inverse; Core uses `ViewportTransform`.**
Live boards today do
`GetGlobalTransformWithCanvas().AffineInverse() * mouse.Position`
(`TacticalBoard2D.cs:60-61`, `ExplorationBoard2D.cs:174-175`).
`Game2D.PointerWorld` does the same (`Game2D.cs:464-468`).
**Assumption:** after the port, live Godot picking may keep that canvas
inverse **or** fill `ViewportTransform` from the live camera, provided the
world point is identical. Headless tests use `ViewportTransform` only. Stretch
mode is `canvas_items` / aspect `keep` (`project.godot:23-24`); mouse event
positions in Godot 4 are viewport-space, so live stretch scale is identity
unless a test feeds window-space points.

**Q6. `BattleTargetClick` is Combat-owned.**
`src/VesperInquest.Core/BattleTargetClick.cs` is assigned to Combat
(blueprint §10). Input does not own or wrap it.

**Q7. Blueprint §11.12 does not list `IsoCameraModel.cs`.**
Camera pan, zoom, follow, and clamp are Input behaviour and must be testable
with no Godot (blueprint §2.11).
**Assumption:** add `IsoCameraModel.cs` as an Input-owned Core file.
`IsoCamera2D` becomes a thin Godot wrapper over that model. Public camera
method names and numeric constants stay the same.

**Q8. `MapClickBlocked` today is a Game2D method.**
`Game2D.MapClickBlocked` / `FirstBlockingFullRect` (`Game2D.cs:248-280`) are
Renderer-owned. Blueprint §8.2 places `FocusRouter.MapClickBlocked` in Input.
**Assumption:** Core implements the same predicate. Renderer may keep the
public Game2D methods as facades that build a snapshot and call Input. Input
does not edit `Game2D.cs`.

**Q9. Reaction and battle-status no-ops sit in Renderer tile interpretation.**
`OnBoardTile` returns when `PendingReaction` or `Status != "active"`
(`Game2DCombat.cs:132-133`). That interpretation stays in Renderer
(blueprint §2.6). Input still reports whether the pointer hit the map or a
modal. **Assumption:** `FocusRouter` sets `MapClickAllowed = false` when
`ReactionModalVisible` is true, matching the player-facing result that a map
click does nothing. Renderer’s own guard stays as well.

---

## 2. Data structures

All Core types below are in `VesperInquest.Core.Input`. Nullable enabled.
No `dynamic`. Collections exposed on snapshots are read-only views; the
producer owns the backing list. Records are immutable after construction
except where noted.

### 2.1 Points and viewport

```csharp
public readonly record struct ScreenPoint(float X, float Y);
public readonly record struct WorldPoint(float X, float Y);

public readonly record struct ViewportTransform(
    float CameraX,
    float CameraY,
    float Zoom,
    float ViewportWidth,
    float ViewportHeight,
    float StretchScaleX,
    float StretchScaleY,
    float StretchOffsetX,
    float StretchOffsetY)
```

Ownership: value type, copied freely. No heap ownership.

Field meaning:

| Field | Meaning |
|---|---|
| `CameraX`, `CameraY` | Camera2D position: world point at the **viewport centre** (Godot `ANCHOR_MODE_DRAG_CENTER`). |
| `Zoom` | Isotropic camera zoom. Live camera writes `Zoom = (z, z)`. |
| `ViewportWidth`, `ViewportHeight` | Viewport size in viewport pixels (`GetViewportRect().Size`). |
| `StretchScaleX/Y`, `StretchOffsetX/Y` | Window→viewport stretch. Identity is scale `1`, offset `0`. |

`ScreenToWorld` and `WorldToScreen` are specified in §5.1.

Identity used by tests that already have world coordinates:

```csharp
public static ViewportTransform IdentityWorldAsScreen { get; }
// Camera (0,0), Zoom 1, Viewport 0×0, stretch identity.
// ScreenToWorld returns (screen.X, screen.Y) with no camera offset.
```

`IdentityWorldAsScreen` exists only so Grid pick tests can keep feeding world
coordinates. Live camera picks must **not** use it.

### 2.2 Hit rectangles and routing

```csharp
public enum PointerTargetKind
{
    None,
    HudControl,
    Modal,
    Tooltip,
    Map,
    Overlay
}

public readonly record struct HitRect(
    float X,
    float Y,
    float Width,
    float Height,
    bool BlocksPointer,
    int Layer,
    string? ControlId = null);
```

`HitRect` is a value. `Contains(ScreenPoint)` is true when
`X <= p.X < X+Width` and `Y <= p.Y < Y+Height` and `Width > 0` and `Height > 0`.
A rect with `BlocksPointer == false` never captures a click (click-through).

`ControlId` is optional diagnostic text (Godot node path or a stable test id).
It is not parsed.

```csharp
public sealed class FocusSnapshot
{
    public ShellScreen Screen { get; init; }
    public bool TransitionModalVisible { get; init; }
    public bool ReactionModalVisible { get; init; }
    public bool SparksPromptVisible { get; init; }
    public bool DialogueOpen { get; init; }
    public bool TooltipVisible { get; init; }
    public bool ExplorePopupVisible { get; init; }
    public bool Exploring { get; init; }
    public IReadOnlyList<HitRect> HudRects { get; init; } = [];
    public IReadOnlyList<HitRect> ModalRects { get; init; } = [];
    public IReadOnlyList<HitRect> TooltipRects { get; init; } = [];
    public IReadOnlyList<HitRect> OverlayRects { get; init; } = [];
    public IReadOnlyList<FullRectProbe> FullRectProbes { get; init; } = [];
}

public readonly record struct FullRectProbe(
    string ControlId,
    float RectX,
    float RectY,
    float RectWidth,
    float RectHeight,
    float AnchorLeft,
    float AnchorTop,
    float AnchorRight,
    float AnchorBottom,
    bool Visible,
    bool MouseFilterStop,
    bool AncestorCanvasVisible);

public readonly record struct PointerRoute(
    PointerTargetKind Kind,
    bool MapClickAllowed,
    string? BlockingControlId);
```

`FocusSnapshot` is immutable after init. Lists default to empty, never null.
The adapter that builds a snapshot owns the arrays until the snapshot is
constructed; after that the snapshot owns the read-only lists.

`Exploring` is true iff `Screen` is `Hub` or `Case`, matching
`Game2D.IsExplorationScreen` (`Game2D.cs:428-429`).

`FullRectProbe` exists so `MapClickBlocked` can reproduce the live tree walk
without Godot. Live `GodotFocusSnapshot` fills probes in depth-first order:
node, then children (`Game2D.cs:256-280`).

### 2.3 Camera model (Core)

```csharp
public sealed class IsoCameraModel
{
    public const float MinZoom = 0.55f;
    public const float MaxZoom = 1.85f;
    public const float DefaultZoom = 1f;
    public const float KeyboardPanPixelsPerSecond = 420f;
    public const float WheelZoomFactor = 1.08f;
    public const float FollowSharpness = 6f;
    public const float FollowSnapDistance = 0.6f;
    public const int DefaultBoardWidth = 18;
    public const int DefaultBoardHeight = 12;

    public int BoardWidth { get; }
    public int BoardHeight { get; }
    public float PositionX { get; }
    public float PositionY { get; }
    public float Zoom { get; }
    public bool Enabled { get; set; }
    public bool HasFollowTarget { get; }
    public bool Dragging { get; }
}
```

Ownership: the model owns its numeric state. `IsoCamera2D` owns one model
instance and copies `Position` / `Zoom` to and from the Godot node.

Mutating methods are listed in §5.5. Getters never return NaN after a
successful clamp: `IsoMath.ClampCamera` uses `Math.Max(0.01f, zoom)`.

### 2.4 Godot camera node

`IsoCamera2D : Camera2D` keeps the current public surface:

- constants `MinZoom`, `MaxZoom` with the same values
- `SetBoard`, `FocusTile`, `Pan`, `ZoomBy`, `RefreshClamp`
- `_Ready`, `_Process`, `_UnhandledInput`

Private fields today (`_boardWidth`, `_dragging`, `_lastMouse`, `_target`,
`_hasTarget`) move into `IsoCameraModel`. The node still reads
`GetViewportRect().Size` for clamp.

### 2.5 Types Input reads and does not own

| Type | Owner today | Input use |
|---|---|---|
| `IsoMath`, `IsoMath.Point` | Grid | projection, `TryScreenToTile`, `ClampCamera` |
| `IsoRoomView`, `IsoRoomPick`, `IsoRoomActor` | Grid | explore pick |
| `IsoRoomCatalog.PickExplore` | Grid | explore pick order |
| `IsoScreenRect` | Hud | optional conversion into `HitRect` |
| `ShellScreen` | Catalog contract (Session file today) | snapshot screen |
| `IsoBoardView` | Hud | **not** required for pick; combat pick uses board width/height only |

Input does not copy these types. Input does not mutate `IsoRoomView`.

---

## 3. State machines

### 3.1 Camera

The camera is a single model. Follow and drag are flags, not exclusive Godot
nodes. Zoom is continuous inside `[MinZoom, MaxZoom]`.

```mermaid
stateDiagram-v2
    [*] --> Ready: construct / _Ready
    Ready --> Idle: Enabled=true, no follow, not dragging
    Ready --> Disabled: Enabled=false
    Idle --> Following: FocusTile(instant=false)
    Idle --> Idle: FocusTile(instant=true) then clamp
    Idle --> Dragging: middle or right press
    Idle --> Idle: Pan / ZoomBy / keyboard pan / clamp
    Following --> Following: Tick while distance >= 0.6
    Following --> Idle: Tick and distance < 0.6
    Following --> Idle: Pan or middle/right press (clears follow)
    Following --> Following: ZoomBy (follow kept)
    Dragging --> Dragging: mouse motion Pan
    Dragging --> Idle: middle or right release
    Idle --> Disabled: Enabled=false
    Following --> Disabled: Enabled=false
    Dragging --> Disabled: Enabled=false
    Disabled --> Idle: Enabled=true
```

| State | Events | Guard | Next | Side effects |
|---|---|---|---|---|
| Ready | `_Ready` | always | Idle if Enabled | `Enabled=true`, zoom `(1,1)`, smoothing off |
| Idle | `SetBoard(w,h)` | always | Idle | width/height `Max(1, value)`, clamp |
| Idle | `FocusTile(x,y,false)` | always | Following | target = `IsoMath.TileToScreen(x,y)` |
| Idle | `FocusTile(x,y,true)` | always | Idle | position = target, clamp, follow cleared only by instant path after clamp; `_hasTarget` stays true until snap rule — **preserve current:** instant sets position and clamp but does **not** clear `_hasTarget` (`IsoCamera2D.cs:36-40`) |
| Idle / Following | `Pan(delta)` | always | Idle | `Position += delta / Zoom`, clear follow, clamp |
| Idle / Following | keyboard pan tick | `Enabled` and any of WASD/arrows | Idle | `Pan(normalized * 420 * delta)` |
| Idle / Following | `ZoomBy(factor)` | always | same follow flag | zoom `Clamp(Zoom * factor, 0.55, 1.85)`, clamp; follow **not** cleared |
| Idle | wheel up press | `Enabled` | Idle | `ZoomBy(1.08)` |
| Idle | wheel down press | `Enabled` | Idle | `ZoomBy(1/1.08)` |
| Idle / Following | middle or right press | `Enabled` | Dragging | store mouse, clear follow |
| Dragging | mouse motion | `Enabled` and dragging | Dragging | `Pan(last - current)`, store mouse |
| Dragging | middle or right release | `Enabled` | Idle | dragging false |
| Following | `Tick(delta)` | `Enabled` and has target | Following or Idle | `Position = Lerp(Position, target, 1 - exp(-6*delta))`, clamp; if distance `< 0.6` clear follow |
| any | `Enabled=false` | always | Disabled | `_Process` and `_UnhandledInput` return immediately; `SetBoard` / `FocusTile` / `Pan` / `ZoomBy` / `RefreshClamp` still run |
| any | `RefreshClamp` / viewport resize | always | same | clamp with current viewport size |

Terminal states: none. The camera lives for the Game2D session.

Disabled is not terminal: Game2D sets `_camera.Enabled = inBattle || exploring`
(`Game2D.cs:368`).

### 3.2 Pointer routing (pure, per event)

Routing is a function of `(ScreenPoint, FocusSnapshot)`, not a stored state.
The diagram is the evaluation order.

```mermaid
stateDiagram-v2
    [*] --> ReadSnapshot
    ReadSnapshot --> ModalHit: blocking ModalRects contain point
    ReadSnapshot --> TooltipHit: else TooltipVisible and blocking TooltipRects contain point
    ReadSnapshot --> OverlayHit: else blocking OverlayRects contain point
    ReadSnapshot --> HudHit: else blocking HudRects contain point (highest Layer, then last in list)
    ReadSnapshot --> MapHit: else
    ModalHit --> [*]: Kind=Modal, MapClickAllowed=false
    TooltipHit --> [*]: Kind=Tooltip, MapClickAllowed=false
    OverlayHit --> [*]: Kind=Overlay, MapClickAllowed=false
    HudHit --> [*]: Kind=HudControl, MapClickAllowed=false
    MapHit --> MapBlocked: Transition or Dialogue or Sparks or Reaction
    MapHit --> MapAllowed: otherwise
    MapBlocked --> [*]: Kind=Map, MapClickAllowed=false
    MapAllowed --> [*]: Kind=Map, MapClickAllowed=true
```

| Step | Guard | Result |
|---|---|---|
| 1 | any `ModalRects` with `BlocksPointer` and `Contains(point)`, highest `Layer`, then last in list | `Kind=Modal`, `MapClickAllowed=false`, `BlockingControlId` set |
| 2 | `TooltipVisible` and blocking tooltip hit | `Kind=Tooltip`, blocked |
| 3 | blocking overlay hit | `Kind=Overlay`, blocked |
| 4 | blocking HUD hit | `Kind=HudControl`, blocked |
| 5 | `TransitionModalVisible` or `DialogueOpen` or `SparksPromptVisible` or `ReactionModalVisible` | `Kind=Map`, `MapClickAllowed=false` |
| 6 | else | `Kind=Map`, `MapClickAllowed=true` |

`ExplorePopupVisible` does **not** block the map. Live explore pick dismisses
the popup and returns (`Game2DExploration.cs:398-403`). That dismissal stays
in Renderer. Input reports `MapClickAllowed=true` so the click still reaches
the board.

Hover is not a click. Live Game2D updates hover in `_Process` from
`PointerWorld` without consulting `MapClickBlocked` (`Game2D.cs:185-216`).
Preserve that: pick helpers do not call the focus router.

`MapClickBlocked` is a separate predicate (§5.4). It does not use the click
point. It returns false immediately when the screen is not Hub or Case
(`Game2D.cs:248-251`).

---

## 4. Invariants

Tests cite these ids.

**Input-INV-01.** Core Input assemblies and folders never reference Godot.

**Input-INV-02.** Input never calls `GameShell` or any Session type method.
Snapshots and view DTOs are data only.

**Input-INV-03.** `ViewportTransform.ScreenToWorld` then `WorldToScreen`
round-trips a viewport point to within `1e-4` when `Zoom > 0` and stretch
scales are non-zero.

**Input-INV-04.** With stretch identity, viewport centre maps to
`(CameraX, CameraY)`.

**Input-INV-05.** With stretch identity and zoom `z`, a viewport offset of
`(dx, dy)` from centre maps to world
`(CameraX + dx/z, CameraY + dy/z)`.

**Input-INV-06.** `IsoPicker.TryPickCombatTile` returns the same tile as
`IsoMath.TryScreenToTile` on the world point produced by the viewport
transform, including the 3×3 diamond search and the `dx+dy <= 1.0001`
containment (`IsoMath.cs:55-84`).

**Input-INV-07.** `IsoPicker.TryPickCombatTile` returns false when
`boardWidth <= 0` or `boardHeight <= 0`, matching `IsoMath.TryScreenToTile`.

**Input-INV-08.** `IsoPicker.PickExplore` returns the same `IsoRoomPick?` as
`IsoRoomCatalog.PickExplore` on the transformed world point. Pick order stays
Grid’s: diamond interactable/actor first (with front upper-body steal), then
upright actors, interactables, and props front-to-back, then floor
(`IsoRoomLayout.cs:211-338`).

**Input-INV-09.** Combat pick uses floor diamonds only. It does not apply
explore upright silhouette hits.

**Input-INV-10.** A blocking hit rect (`BlocksPointer == true`) that contains
the point prevents `MapClickAllowed`. A click-through rect
(`BlocksPointer == false`) never captures.

**Input-INV-11.** HUD click on a Stop control does not fall through to the
map. `PointerRoute.Kind` is `HudControl` or `Modal` or `Overlay` or
`Tooltip`, and `MapClickAllowed` is false.

**Input-INV-12.** When `TransitionModalVisible` is true, a map-point route
has `MapClickAllowed == false` (battle intro modal; `Game2DCombat.cs:126`,
`Game2DExploration.cs:395`).

**Input-INV-13.** When `DialogueOpen` is true, a map-point route has
`MapClickAllowed == false` (`Game2DExploration.cs:396-397`).

**Input-INV-14.** When `SparksPromptVisible` is true, map clicks are not
allowed. Live overlay layer is 12 (`Game2DScreens.cs:418`).

**Input-INV-15.** When `ReactionModalVisible` is true, map clicks are not
allowed (player-facing no-op; live guard `Game2DCombat.cs:133`).

**Input-INV-16.** `ExplorePopupVisible` does not by itself set
`MapClickAllowed` false.

**Input-INV-17.** Explore HUD root, notice panel, notice row, and outcome
drawer are click-through (`BlocksPointer == false`) except the Dismiss
button and other Stop children (`ExplorationHud2D.cs:66-68`, `:95-107`,
`:224-231`).

**Input-INV-18.** While exploring, narrative overlay, overlay root, body
scroll, and body are click-through; while not exploring they Stop
(`Game2D.cs:444-450`). Overlay fill stays Ignore.

**Input-INV-19.** `MapClickBlocked` is false when `Screen` is not Hub or
Case.

**Input-INV-20.** `MapClickBlocked` is true on Hub/Case when any visible
Stop control either (a) covers the view centre and is at least 80% of view
width and height while the view is at least 640×360, or (b) has full-rect
anchors `<= 0.01` / `>= 0.99` (`Game2D.cs:262-273`). Hidden canvas layers
and hidden canvas items are skipped (`Game2D.cs:258-261`).

**Input-INV-21.** Camera zoom stays in `[0.55, 1.85]` after every `ZoomBy`
and wheel event (`IsoCamera2D.cs:7-8`, `:50-54`).

**Input-INV-22.** `Pan` divides the screen delta by `Zoom` (live code uses
`Zoom.X`) and clears the follow target (`IsoCamera2D.cs:43-47`).

**Input-INV-23.** `ZoomBy` does not clear the follow target.

**Input-INV-24.** Middle or right mouse press starts drag and clears follow;
left mouse does not start camera drag (`IsoCamera2D.cs:84-88`).

**Input-INV-25.** `SetBoard` stores `Max(1, width)` and `Max(1, height)` and
clamps (`IsoCamera2D.cs:24-28`).

**Input-INV-26.** Camera clamp calls `IsoMath.ClampCamera` with default tile
size 64×32 and default padding 48 (`IsoCamera2D.cs:102-112`,
`IsoMath.cs:129`).

**Input-INV-27.** When the padded board is smaller than the view on an axis,
clamp centres the camera on the board on that axis (`IsoMath.cs:138-139`).

**Input-INV-28.** Keyboard pan uses 420 viewport pixels per second, axis
normalized, then `Pan` (`IsoCamera2D.cs:62-68`).

**Input-INV-29.** Follow lerp factor is `1 - exp(-6 * delta)`; follow ends
when distance to target is `< 0.6` (`IsoCamera2D.cs:70-76`).

**Input-INV-30.** Instant `FocusTile` sets position to the tile centre and
clamps; it does not lerp (`IsoCamera2D.cs:36-40`). Exploration renders use
instant focus (`Game2DExploration.cs:57-61`). Battle focus uses lerp
(`Game2DCombat.cs:244`).

**Input-INV-31.** Wheel zoom applies only on button press, not release
(`IsoCamera2D.cs:90-93`).

**Input-INV-32.** When `Enabled` is false, process and unhandled input are
ignored; programmatic `SetBoard` / `FocusTile` / `Pan` / `ZoomBy` still
apply.

**Input-INV-33.** Input draws no RNG. Calling any Input API leaves every
named RNG stream unchanged.

**Input-INV-34.** Every Input `.cs` file is ≤ 400 physical lines.

**Input-INV-35.** Godot `IsoCamera2D` public method names, constant values,
and class name stay `IsoCamera2D` so Game2D construction
(`new IsoCamera2D { Name = "IsoCamera2D" }`, `Game2D.cs:142-144`) keeps
compiling.

**Input-INV-36.** `FocusSnapshot` list properties are never null.

**Input-INV-37.** Routing is deterministic: the same point and snapshot
always produce the same `PointerRoute`.

**Input-INV-38.** `IdentityWorldAsScreen.ScreenToWorld(p)` equals
`(p.X, p.Y)`.

**Input-INV-39.** Combat HUD default canvas layer remains 1 (Q2). Exploration
HUD remains 11. Overlay remains 10, or 12 while the sparks prompt is shown.

**Input-INV-40.** Boards receive map clicks through unhandled input, so a
Stop control that handles `_GuiInput` consumes the click before the board
(`TacticalBoard2D.cs:65-81`, `ExplorationBoard2D.cs:179-192`). Input routing
must agree with that outcome.

---

## 5. Public API header

Errors: Core Input methods do not throw for ordinary miss picks. They return
false / null / a blocked route. Argument null on snapshot lists is treated as
empty (INV-36). `IsoCameraModel` does not throw on clamp.

Godot `IsoCamera2D` keeps current behaviour: no custom exceptions.

### 5.1 `ViewportTransform`

```csharp
namespace VesperInquest.Core.Input;

public readonly record struct ScreenPoint(float X, float Y);
public readonly record struct WorldPoint(float X, float Y);

public readonly record struct ViewportTransform(
    float CameraX,
    float CameraY,
    float Zoom,
    float ViewportWidth,
    float ViewportHeight,
    float StretchScaleX,
    float StretchScaleY,
    float StretchOffsetX,
    float StretchOffsetY)
{
    public static ViewportTransform IdentityWorldAsScreen { get; }

    public static ViewportTransform FromCamera(
        float cameraX, float cameraY, float zoom,
        float viewportWidth, float viewportHeight);

    public WorldPoint ScreenToWorld(ScreenPoint screen);
    public ScreenPoint WorldToScreen(WorldPoint world);
    public ScreenPoint WindowToViewport(ScreenPoint window);
}
```

**`FromCamera`**
Pre: none.
Post: stretch identity (`1,1,0,0`); other fields copied.
Errors: none.

**`WindowToViewport`**
Pre: none.
Post: if both stretch scales are 0, treat as identity. Else
`((window.X - StretchOffsetX) / StretchScaleX, (window.Y - StretchOffsetY) / StretchScaleY)`.
Errors: none. Zero scale after the identity check is not expected; if a
scale is 0, that axis returns the window coordinate unchanged.

**`ScreenToWorld`**
Pre: `screen` is viewport-space unless the caller first uses
`WindowToViewport`.
Post, identity-world sentinel (`ViewportWidth == 0` and `ViewportHeight == 0`
and zoom 1 and camera 0): returns `(screen.X, screen.Y)`.
Post, otherwise:
```
vx = screen.X   // already viewport-space
vy = screen.Y
worldX = CameraX + (vx - ViewportWidth  * 0.5) / Zoom
worldY = CameraY + (vy - ViewportHeight * 0.5) / Zoom
```
If `Zoom == 0`, treat zoom as `0.01` for the divide only (clamp path already
does this).
Errors: none.

**`WorldToScreen`**
Inverse of `ScreenToWorld` under the same sentinel and zoom rule.
Errors: none.

### 5.2 `IsoPicker`

```csharp
public static class IsoPicker
{
    public static bool TryPickCombatTile(
        ScreenPoint screen,
        ViewportTransform view,
        int boardWidth,
        int boardHeight,
        out int tileX,
        out int tileY);

    public static IsoRoomPick? PickExplore(
        ScreenPoint screen,
        ViewportTransform view,
        IsoRoomView room);

    public static bool TryPickCombatTileWorld(
        WorldPoint world,
        int boardWidth,
        int boardHeight,
        out int tileX,
        out int tileY);

    public static IsoRoomPick? PickExploreWorld(
        WorldPoint world,
        IsoRoomView room);
}
```

**`TryPickCombatTile`**
Pre: none.
Post: `world = view.ScreenToWorld(screen)`;
`IsoMath.TryScreenToTile(world.X, world.Y, boardWidth, boardHeight, out tileX, out tileY)`.
On false, `tileX` and `tileY` are 0 (Grid contract).
Errors: none.

**`PickExplore`**
Pre: `room` non-null.
Post: `IsoRoomCatalog.PickExplore(world.X, world.Y, room)` after the same
transform. Null when Grid returns null (`view.Width <= 0` or height, or
floor `TryPick` fails).
Errors: none. Null `room` is a programmer error; throw
`ArgumentNullException`.

**World overloads**
Same Grid calls with no viewport transform. Used when the caller already
has a canvas-inverse world point.

### 5.3 Snapshot types

```csharp
public enum PointerTargetKind { None, HudControl, Modal, Tooltip, Map, Overlay }

public readonly record struct HitRect(
    float X, float Y, float Width, float Height,
    bool BlocksPointer, int Layer, string? ControlId = null)
{
    public bool Contains(ScreenPoint point);
}

public sealed class FocusSnapshot { /* fields in §2.2 */ }

public readonly record struct FullRectProbe(/* fields in §2.2 */);

public readonly record struct PointerRoute(
    PointerTargetKind Kind,
    bool MapClickAllowed,
    string? BlockingControlId);
```

**`HitRect.Contains`**
Pre: none.
Post: half-open containment as §2.2. Non-positive width or height → false.
Errors: none.

### 5.4 `FocusRouter`

```csharp
public static class FocusRouter
{
    public static PointerRoute RouteClick(ScreenPoint screen, FocusSnapshot snapshot);

    public static bool MapClickBlocked(
        FocusSnapshot snapshot,
        ScreenPoint viewCentre,
        float viewWidth,
        float viewHeight);

    public static string FirstBlockingFullRect(
        FocusSnapshot snapshot,
        ScreenPoint viewCentre,
        float viewWidth,
        float viewHeight);

    public static bool IsExplorationScreen(ShellScreen screen);
}
```

**`RouteClick`**
Pre: `snapshot` non-null.
Post: evaluation order in §3.2. `Kind` is never `None` for a finished route;
use `Map` when nothing captured the point. `BlockingControlId` is the hit
rect’s `ControlId` when a rect captured, otherwise the flag name
(`transition`, `dialogue`, `sparks`, `reaction`) when a flag blocked the
map, otherwise null.
Errors: `ArgumentNullException` if `snapshot` is null.

**`MapClickBlocked`**
Pre: `snapshot` non-null.
Post: false if `!IsExplorationScreen(snapshot.Screen)`. Else true iff
`FirstBlockingFullRect` returns a non-empty string. Matches
`Game2D.MapClickBlocked` (`Game2D.cs:248-251`).
Errors: `ArgumentNullException` if `snapshot` is null.

**`FirstBlockingFullRect`**
Pre: `snapshot` non-null.
Post: walk `FullRectProbes` in stored order. Skip when
`AncestorCanvasVisible` is false or `Visible` is false. If
`MouseFilterStop`:
- `largeView = viewWidth >= 640 && viewHeight >= 360`
- `coversCentre` = rect contains `viewCentre` (Godot `Rect2.HasPoint`:
  inclusive min, exclusive max)
- if `largeView && coversCentre && RectWidth >= viewWidth*0.8 && RectHeight >= viewHeight*0.8`
  return `ControlId + " " + rect + " view " + (viewWidth, viewHeight)`
  using the same punctuation shape as live code (`Game2D.cs:269`) so
  harness strings stay comparable
- if anchors `AnchorLeft <= 0.01 && AnchorTop <= 0.01 && AnchorRight >= 0.99 && AnchorBottom >= 0.99`
  return `ControlId + " full-rect anchors"`
Return `""` if none match.
Errors: `ArgumentNullException` if `snapshot` is null.

The live method returns `control.GetPath() + " " + rect + " view " + view.Size`.
Core cannot call `GetPath()`. Tests that lock the predicate use the boolean
`MapClickBlocked`. Tests that lock the diagnostic string compare prefix
`ControlId` and the suffixes `" full-rect anchors"` or `" view "`.

**`IsExplorationScreen`**
Post: true iff `screen` is `Hub` or `Case`.

### 5.5 `IsoCameraModel`

```csharp
public sealed class IsoCameraModel
{
    public const float MinZoom = 0.55f;
    public const float MaxZoom = 1.85f;
    public const float DefaultZoom = 1f;
    public const float KeyboardPanPixelsPerSecond = 420f;
    public const float WheelZoomFactor = 1.08f;
    public const float FollowSharpness = 6f;
    public const float FollowSnapDistance = 0.6f;

    public IsoCameraModel();

    public int BoardWidth { get; }
    public int BoardHeight { get; }
    public float PositionX { get; }
    public float PositionY { get; }
    public float Zoom { get; }
    public bool Enabled { get; set; }
    public bool HasFollowTarget { get; }
    public float TargetX { get; }
    public float TargetY { get; }
    public bool Dragging { get; }

    public void SetBoard(int width, int height, float viewWidth, float viewHeight);
    public void FocusTile(int x, int y, bool instant, float viewWidth, float viewHeight);
    public void Pan(float deltaX, float deltaY, float viewWidth, float viewHeight);
    public void ZoomBy(float factor, float viewWidth, float viewHeight);
    public void RefreshClamp(float viewWidth, float viewHeight);
    public void Tick(float delta, float viewWidth, float viewHeight,
        bool keyLeft, bool keyRight, bool keyUp, bool keyDown);
    public void HandleMouseButton(int button, bool pressed, float mouseX, float mouseY);
    public void HandleMouseMotion(float mouseX, float mouseY, float viewWidth, float viewHeight);
}
```

Button codes for the model (Godot-free): `1` left, `2` right, `3` middle,
`4` wheel up, `5` wheel down. Left is ignored. Right and middle match live
drag. Wheel matches live zoom.

**Constructor**
Post: board 18×12, position `(0,0)`, zoom `1`, `Enabled = true`, no follow,
not dragging.

**`SetBoard`**
Post: INV-25, then clamp with the given view size.

**`FocusTile`**
Post: target = `IsoMath.TileToScreen(x,y)` default tile size. If `instant`,
position = target and clamp. Follow flag true in both cases (live instant
path leaves `_hasTarget` true).

**`Pan`**
Post: `Position += delta / Zoom`, follow cleared, clamp.

**`ZoomBy`**
Post: zoom clamped to `[0.55, 1.85]`, follow unchanged, clamp.

**`Tick`**
Pre: none.
Post: if `!Enabled`, return immediately with no change. Else apply keyboard
pan if any key is down, then follow lerp if `HasFollowTarget`.

**`HandleMouseButton` / `HandleMouseMotion`**
Post: if `!Enabled`, no change. Else live drag/wheel rules.

**`RefreshClamp`**
Post: clamp only.

Errors: none of these throw.

### 5.6 Godot `IsoCamera2D`

```csharp
public partial class IsoCamera2D : Camera2D
{
    public const float MinZoom = 0.55f;
    public const float MaxZoom = 1.85f;

    public void SetBoard(int width, int height);
    public void FocusTile(int x, int y, bool instant = false);
    public void Pan(Vector2 delta);
    public void ZoomBy(float factor);
    public void RefreshClamp();

    public override void _Ready();
    public override void _Process(double delta);
    public override void _UnhandledInput(InputEvent @event);
}
```

Each public method forwards to the model and writes `Position` and `Zoom`
back to the node. `_Ready` sets `Enabled = true`, `Zoom = (1,1)`,
`PositionSmoothingEnabled = false`. Clamp reads `GetViewportRect().Size`.
Keyboard reads `Input.IsKeyPressed` for A/Left, D/Right, W/Up, S/Down.
Unhandled input recognises `InputEventMouseButton` and
`InputEventMouseMotion` exactly as today.

### 5.7 Godot `GodotFocusSnapshot`

```csharp
public static class GodotFocusSnapshot
{
    public static FocusSnapshot Capture(
        Node root,
        ShellScreen screen,
        bool transitionModalVisible,
        bool reactionModalVisible,
        bool sparksPromptVisible,
        bool dialogueOpen,
        bool tooltipVisible,
        bool explorePopupVisible);

    public static ViewportTransform CaptureViewport(Camera2D camera, Viewport viewport);
}
```

**`Capture`**
Pre: `root` non-null.
Post: walks the live tree, fills hit rects from visible `Control` global
rects, `BlocksPointer = (MouseFilter == Stop)`, `Layer` from the owning
`CanvasLayer` (default 1 if none). Fills `FullRectProbes` in the same
depth-first order as `FirstBlockingFullRect`. Sets `Exploring` from
`screen`. Does not call `GameShell`.
Errors: `ArgumentNullException` if `root` is null.

**`CaptureViewport`**
Post: camera position and zoom from the node; viewport size from the
viewport; stretch identity (event positions are viewport-space).
Errors: `ArgumentNullException` if either argument is null.

Renderer fills the boolean flags from Hud/Session view data and passes them
in. Input does not read `GameShell`.

---

## 6. File plan

Hard ceiling: 400 physical lines (`wc -l`) per `.cs` file.

| File after rewrite | Responsibility | Est. lines | Maps from |
|---|---|---:|---|
| `src/VesperInquest.Core/Input/ViewportTransform.cs` | Screen/world/window mapping and identity sentinel | 140 | new; live math today inlined in board `AffineInverse` |
| `src/VesperInquest.Core/Input/IsoPicker.cs` | Combat and explore pick after viewport transform | 90 | new; calls Grid pick |
| `src/VesperInquest.Core/Input/FocusSnapshot.cs` | Snapshot, hit rect, probe, route records | 160 | new; data today scattered across Game2D/Hud |
| `src/VesperInquest.Core/Input/FocusRouter.cs` | Click route and full-rect map-block predicate | 260 | new; ports `Game2D.cs:248-280` rules |
| `src/VesperInquest.Core/Input/IsoCameraModel.cs` | Godot-free pan/zoom/follow/clamp/drag | 240 | `IsoCamera2D.cs` logic |
| `godot/Scripts/Input/IsoCamera2D.cs` | Godot Camera2D wrapper; same public API | 160 | `godot/Scripts/Game2D/IsoCamera2D.cs` (114 lines) |
| `godot/Scripts/Input/GodotFocusSnapshot.cs` | Build `FocusSnapshot` and `ViewportTransform` from the live tree | 220 | new; reads Hud/Renderer nodes, does not own them |

Largest planned file: `FocusRouter.cs` at about 260 lines.

Current Input-owned file count: 1. Planned Input file count: 7.

Harness owns the new tests listed in blueprint §11.1
(`tests/VesperInquest.Tests/Input/FocusRouterTests.cs`,
`IsoPickerZoomPanTests.cs`). Input does not add those files in this stage.

`IsoCamera2D.cs.uid` follows the camera source when the file moves.

Renderer updates `Game2D` script paths only in step 12. Until then the
moved camera class name stays `IsoCamera2D` in the global namespace so
`Game2D.cs` still compiles.

---

## 7. Determinism

Input touches **no** RNG streams. It draws nothing from Shell, Encounter,
InitiativeSide, Chargen, Downtime, BestiaryBudget, LegacyShellRandom,
InjectedRandom, or the fuzz picker.

Draw order to preserve: none.

Camera follow uses frame `delta` and is therefore frame-rate dependent, as
today. That is not RNG. Headless tests drive `IsoCameraModel.Tick` with
explicit deltas.

Pick and route are pure functions of their arguments.

---

## 8. Behaviour preservation

The port is a move. Every item below stays byte-identical in player-facing
result, including numeric constants and guard order.

### 8.1 Camera (`godot/Scripts/Game2D/IsoCamera2D.cs`)

| Id | Behaviour | Cite |
|---|---|---|
| CAM-01 | Zoom limits `0.55` and `1.85` | `IsoCamera2D.cs:7-8` |
| CAM-02 | `_Ready`: enabled, zoom 1, smoothing off | `IsoCamera2D.cs:17-22` |
| CAM-03 | `SetBoard` clamps dimensions to at least 1, then clamp | `IsoCamera2D.cs:24-28` |
| CAM-04 | Default board 18×12 before first `SetBoard` | `IsoCamera2D.cs:10-11` |
| CAM-05 | `FocusTile` target is `IsoMath.TileToScreen(x,y)` | `IsoCamera2D.cs:31-35` |
| CAM-06 | Instant focus sets position and clamps; lerp focus only sets the target | `IsoCamera2D.cs:36-40` |
| CAM-07 | `Pan` adds `delta / Zoom.X`, clears follow, clamps | `IsoCamera2D.cs:43-47` |
| CAM-08 | `ZoomBy` multiplies, clamps to min/max, writes isotropic zoom, clamps camera | `IsoCamera2D.cs:50-54` |
| CAM-09 | Keyboard pan 420 px/s, normalized, only while Enabled | `IsoCamera2D.cs:59-68` |
| CAM-10 | Keys: A/Left, D/Right, W/Up, S/Down | `IsoCamera2D.cs:63-66` |
| CAM-11 | Follow lerp `1 - exp(-6*delta)`, snap `< 0.6` | `IsoCamera2D.cs:70-76` |
| CAM-12 | Unhandled input ignored when disabled | `IsoCamera2D.cs:79-81` |
| CAM-13 | Middle or right press toggles drag, stores position, clears follow on press | `IsoCamera2D.cs:82-88` |
| CAM-14 | Wheel up `* 1.08`, wheel down `/ 1.08`, press only | `IsoCamera2D.cs:90-93` |
| CAM-15 | Drag motion `Pan(last - current)` | `IsoCamera2D.cs:95-98` |
| CAM-16 | Clamp uses viewport size and `IsoMath.ClampCamera` defaults | `IsoCamera2D.cs:102-112` |
| CAM-17 | Game2D enables camera only in battle or Hub/Case | `Game2D.cs:368` |
| CAM-18 | Viewport resize refreshes clamp | `Game2D.cs:176-180` |
| CAM-19 | Battle `SetBoard` then lerp-focus current unit, else first ally, when turn key changes | `Game2DCombat.cs:236-244` |
| CAM-20 | Explore `SetBoard` then instant-focus first retinue actor, else first actor | `Game2DExploration.cs:55-61` |

### 8.2 Viewport pick (today Renderer boards; after port Input + Renderer)

| Id | Behaviour | Cite |
|---|---|---|
| PCK-01 | Combat world pick is `IsoMath.TryScreenToTile` on board width/height | `TacticalBoard2D.cs:57-58` |
| PCK-02 | Combat event world = canvas affine inverse × mouse position | `TacticalBoard2D.cs:60-61` |
| PCK-03 | Combat unhandled: ignore if not visible or width ≤ 0 | `TacticalBoard2D.cs:67` |
| PCK-04 | Combat motion hover; miss clears hover | `TacticalBoard2D.cs:68-74` |
| PCK-05 | Combat left press picks and `ClickTile` | `TacticalBoard2D.cs:76-80` |
| PCK-06 | Explore pick is `IsoRoomCatalog.PickExplore` | `ExplorationBoard2D.cs:158-175` |
| PCK-07 | Explore miss on left press does nothing | `ExplorationBoard2D.cs:188-191` |
| PCK-08 | Explore hit fires `Picked` then `ClickTile` | `ExplorationBoard2D.cs:190-191` |
| PCK-09 | Game2D `PointerWorld` uses stored viewport pointer or mouse position, then canvas inverse | `Game2D.cs:455-468` |
| PCK-10 | Battle hover in `_Process` uses `PointerWorld` + board `TryPick` | `Game2D.cs:185-197` |
| PCK-11 | Explore hover in `_Process` uses `PointerWorld` + `Pick` | `Game2D.cs:199-216` |
| PCK-12 | Stretch `canvas_items` / aspect `keep`; viewport 1280×720 | `project.godot:21-24` |
| PCK-13 | Projection centre `((x-y)*halfW, (x+y)*halfH)`, tile 64×32 | `IsoMath.cs:14-18` |
| PCK-14 | Inverse + 3×3 diamond pick | `IsoMath.cs:55-84` |
| PCK-15 | Explore order: diamond interactable/actor, then upright silhouettes, then floor | `IsoRoomLayout.cs:211-338` |

Game2D tile-click interpretation (foe / reachable / disengage) stays in
Renderer (`Game2DCombat.cs:124-154`) and is **not** moved into Input.

### 8.3 Focus, modal, click-through

| Id | Behaviour | Cite |
|---|---|---|
| FOC-01 | Background layer `-1`, mouse Ignore | `Game2D.cs:125-131` |
| FOC-02 | Combat HUD does not set `Layer` (Godot default 1) | `CombatHud2D.cs:9`, `:49-52` |
| FOC-03 | Narrative overlay layer 10 | `Game2D.cs:284` |
| FOC-04 | Sparks prompt raises overlay to 12 and Stop | `Game2DScreens.cs:411-423` |
| FOC-05 | Exploration HUD layer 11 | `ExplorationHud2D.cs:65` |
| FOC-06 | Explore HUD root Ignore, full rect | `ExplorationHud2D.cs:66-68` |
| FOC-07 | Notice panel and row Ignore; Dismiss is a Stop button | `ExplorationHud2D.cs:95-107` |
| FOC-08 | Outcome drawer Ignore when shown; buttons still consume | `ExplorationHud2D.cs:224-231` |
| FOC-09 | Overlay Ignore while exploring; Stop otherwise | `Game2D.cs:444-450` |
| FOC-10 | Combat HUD root Ignore; left/right/bottom Stop in battle, Ignore in exploration chrome | `CombatHud2D.cs:51`, `:195-197` |
| FOC-11 | Hover and banner Ignore | `CombatHud2D.cs:198-199` |
| FOC-12 | Reaction / transition / leave Stop only while visible | `CombatHud2D.cs:200-202` |
| FOC-13 | Battle tile click no-op while transition visible | `Game2DCombat.cs:126` |
| FOC-14 | Explore pick no-op while transition visible | `Game2DExploration.cs:395` |
| FOC-15 | Explore pick no-op while Case dialogue open | `Game2DExploration.cs:396-397` |
| FOC-16 | Explore pick while popup visible dismisses popup and returns | `Game2DExploration.cs:398-403` |
| FOC-17 | `MapClickBlocked` only on exploration screens | `Game2D.cs:248-251` |
| FOC-18 | Full-rect Stop detection: 80% cover of ≥640×360 view, or full anchors | `Game2D.cs:256-273` |
| FOC-19 | Hidden layers/items skipped in the full-rect walk | `Game2D.cs:258-261` |
| FOC-20 | Boards use unhandled input so Stop controls eat clicks first | `TacticalBoard2D.cs:65`, `ExplorationBoard2D.cs:179` |
| FOC-21 | Overlay hidden in battle and exploration; shown on narrative screens | `Game2D.cs:367` |
| FOC-22 | Escape closes power picker, then popup, menu, station, outcome, arrival notice | `Game2D.cs:470-504` — Renderer owns Escape; Input does not take it |

### 8.4 Known bugs preserved (blueprint §12) that fall in this subsystem

| Id | Bug | Evidence | Input duty |
|---|---|---|---|
| B42 | Battle intro modal: tile clicks no-op while transition visible | `Game2DCombat.cs:126` | Preserve. `TransitionModalVisible` blocks map clicks. Do not let the click through. |

No other §12 row cites `IsoCamera2D.cs`. B31 (Game2D vs Shell tile clicks)
and B41 (`_Process` AI) are Renderer. B45 (explore top-bar wrap) is Hud.
B29 (Focus Power on Game2D only) is Renderer. Input does not “fix” those.

Camera quirks that are not in §12 but must stay:

- Instant `FocusTile` leaves `_hasTarget` true (`IsoCamera2D.cs:36-40`).
- `ZoomBy` does not cancel follow.
- `Pan` uses `Zoom.X` only.
- Combat HUD layer is the Godot default, not 0.

---

## 9. Test hooks

### 9.1 Seams (no Godot)

| Seam | How tests use it |
|---|---|
| `ViewportTransform` | Construct with plain floats. Cover zoom `0.55`, `1.0`, `1.85`, pan offsets, stretch scale ≠ 1, identity sentinel. |
| `IsoPicker` | Feed screen points + transform + board size or `IsoRoomView`. Compare to Grid pick on the known world point. |
| `FocusSnapshot` + `FocusRouter` | Synthetic `HitRect` lists and flags. No scene tree. |
| `FullRectProbe` list | Reproduce `MapClickBlocked` without Godot. |
| `IsoCameraModel` | Drive pan, zoom, keys, drag, follow ticks, clamp with explicit view size and delta. |
| `IsoMath.ClampCamera` | Already Grid-owned; camera tests call it through the model. |
| Fake Hud rects | `BlocksPointer` true/false plates standing in for Stop vs Ignore. |
| Fake measurer | Not Input. Text-fit stays Hud. Input may consume Hud `IsoScreenRect` converted to `HitRect` with `BlocksPointer=false` for label plates that must not steal map clicks. |

`GodotFocusSnapshot` and `IsoCamera2D` are covered by existing Godot
playthrough and real-input suites (Harness). Core tests never start Godot.

### 9.2 Key behaviours QA should lock

1. Zoom/pan pick: tile centre under the camera maps back to that tile at
   zoom 0.55, 1.0, and 1.85, and after a pan that stays inside the clamp.
2. Stretch: window-space point with scale ≠ 1 converts to the same tile as
   the equivalent viewport-space point.
3. Combat miss: point far outside the board returns false (same as
   `IsoMathTests` far-point case).
4. Explore pick order unchanged versus `IsoRoomCatalog.PickExplore` for
   diamond, upper-body, prop, and floor samples already used by
   `ClickCleanupTests` / `WalkFixTests`.
5. HUD Stop rect over a map point: route is Hud, map not allowed.
6. Click-through outcome drawer: map allowed under the drawer rect.
7. Notice Dismiss button blocks; notice panel does not.
8. Transition modal flag blocks battle and explore map routes (B42).
9. Dialogue flag blocks explore map routes.
10. Sparks prompt flag blocks map routes.
11. Reaction flag blocks map routes.
12. Popup flag does not block; Renderer still dismisses.
13. `MapClickBlocked` false on Title/Battle; true on Hub when a full-anchor
    Stop probe is present; false when the only full-rect control is Ignore.
14. Camera zoom clamp at both ends; wheel factor 1.08.
15. Pan cancels follow; zoom does not.
16. Instant versus lerp focus.
17. Follow snap at 0.6 after a known delta.
18. Disabled camera ignores tick and mouse, still accepts `SetBoard`.
19. Input calls do not change shell or encounter RNG state (compare seeds
    before/after).
20. Real-input / playthrough: `MapClickBlocked` stays false on Safe House
    and exploration maps (`Game2DPlaythroughSuite.cs:62`, `:163`).

### 9.3 What Input tests must not do

- Do not refresh the golden transcript.
- Do not open Godot from Core tests.
- Do not call `GameShell` to build a focus snapshot.
- Do not change Grid pick order to make a router test pass.
- Do not treat B42 as a defect to fix.

---

## 10. Implementation notes for the extracting agent

1. Create the Core files first; keep `IsoCamera2D` behaviour identical.
2. Move `IsoCamera2D.cs` to `godot/Scripts/Input/`. Keep the class name.
3. Add `GodotFocusSnapshot` without switching Game2D call sites (Renderer
   step 12 does the wiring).
4. Leave every Input `.cs` file ≤ 400 lines.
5. Core stays BCL-only.
6. Run the C# suite and `--check-golden`. Godot suites stay green because
   camera public API is unchanged.
7. Do not edit Renderer, Hud, Session, or Harness files.

---

## 11. Stage 3 close

This document is the Input contract only. No game code, tests, or data
change in this stage.

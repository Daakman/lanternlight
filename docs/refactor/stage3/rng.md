# Stage 3 — Rng subsystem spec

> **Stage 3R.** This spec is amended by `docs/refactor/stage3-reconciliation.md`. Where this file and that reconciliation disagree, the reconciliation wins. Invariant ids are unchanged. Amended invariants are marked `(amended)`.

Doc-only design for the clean-room port of the **Rng** subsystem. Zero behaviour change. This file is the implementation and test contract. Citations are `path:line` against the Stage 2 branch `cursor/refactor-stage2-blueprint-cee8` (commit `2f1b085`), whose game tree matches `61f7c47`.

Game terms: Hollow Backlash, Hollow Ripples, Lantern-Sparks, Fracture, Hollow-Taint, Melee / Marksmanship / Presence, retinue, Acolyte, Magister, Lantern's Wrath, Wound Severity, Volley, Sweep.

---

## 1. Responsibility and boundary

### 1.1 Responsibility (blueprint §2.2)

Rng owns one seeded 32-bit LCG model, FNV-1a 32-bit hashing, the high-bit inclusive range map, and the named stream objects that produce draws. It maps inclusive ranges. It does not change draw counts.

Rng does **not** decide *when* a consumer draws, *which* stream a consumer uses, or *how* a d100 is interpreted as success or failure. Those decisions stay with the consumer subsystems named in blueprint §6.

### 1.2 What Rng owns

From blueprint §2.2 and §11.3:

| Kind | Current location | After the port |
|---|---|---|
| Shared LCG / FNV / range map | `src/VesperInquest.Core/Lcg.cs` | `src/VesperInquest.Core/Rng/Lcg.cs` (facade may remain at the old path) |
| `IRng`, `RandomRng` | `src/VesperInquest.Core/Dice.cs:4-16` | `Rng/IRng.cs`, `Rng/RandomRng.cs` |
| Encounter stream `TurnOrderRng` | `src/VesperInquest.Core/TacticalLoopTypes.cs:23-50` | `Rng/TurnOrderRng.cs` |
| Shell stream `ShellLcg` | `src/VesperInquest.Core/Shell/GameShell.cs:1649-1662` | `Rng/ShellLcg.cs` |
| Legacy shell stream `CountingRandom` | `GameShell.cs:1664-1680` | `Rng/CountingRandom.cs` |
| Shell `IRng` adapter `ShellRng` | `GameShell.cs:1682-1685` | `Rng/ShellRngAdapter.cs` |
| Downtime stream `LcgRng` | `src/VesperInquest.Core/Downtime.cs:17-39` | `Rng/DowntimeLcgRng.cs` (type name stays `LcgRng`) |
| Chargen LCG helpers | `CharGen.cs:287-316`, seed mix `:299-303`, generate draws `:680-710`, characteristic-roll draws `:405-415` and `:445-454` | `Rng/ChargenLcg.cs` holds the pure helpers; Entities keeps the chargen control flow |
| Bestiary budget LCG helpers | `Bestiary.cs:368-378`, seed mix `:487-495` | `Rng/BestiaryBudgetLcg.cs` holds the pure helpers; Entities keeps roster selection |
| Downtime seed mix | `Downtime.cs:474-495` | `Rng/DowntimeLcgRng.cs` (pure mix); Campaign keeps cycle resolution |
| Encounter seed mix | `TacticalLoop.cs:337-341` | `Rng/EncounterSeed.cs` (pure mix); Combat keeps `StartTacticalEncounter` |
| Persisted stream values | `shell.rng_state` / legacy `rng_calls`; encounter `rng_state` | Rng owns the in-memory values and the restore constructors. Persistence and Combat still write and read the save keys. |

Blueprint §10 currently lists only `Dice.cs` and `Lcg.cs` under Rng. The type list above is the §2.2 ownership. See §10 of this spec.

### 1.3 What Rng does not own

- `Dice.RollDie`, `Dice.RollD100`, `Dice.CharacteristicBonus`, `Dice.ResolveTest`, `Dice.RollTest`, `Dice.RollDamage`, and `TestResult` move to Rules in migration step 3 (blueprint §2.3, §11.3). Until that step they stay in `Dice.cs`. Rng step 2 must not change their bodies.
- Catalog JSON files and catalog loaders (Catalog).
- Encounter `state.RngState` field, `ExecuteAction` write-back, `ApplyWounds` fork, initiative order, attack draw order (Combat / Rules).
- Shell `RollD100`, `ForcedRoll`, `ForcedTarget`, `MakeShellRng` call sites (Session / Combat).
- Save envelope keys, checksum, `MaxRngCalls`, `MaxRngState` (Persistence).
- Fuzz picker `new Random(seed)` (Harness).
- Godot, Hud, Input, Renderer.

### 1.4 Allowed dependencies

Rng may depend on **Catalog only**, and only to read `modulus_mask` (and the already-read mix constants `cycle_mix` / `budget_mix`) the way the current stream constructors already do (blueprint §2.2).

Catalog public surface Rng may read:

```csharp
// Existing types; Catalog step 1 may move them. Names stay.
public sealed class TurnOrderCatalog
{
    public JsonElement Root { get; }
    public TurnOrderRules Rules { get; }
}
public sealed record TurnOrderLcgRules(int Multiplier, int Increment, long ModulusMask, long FnvOffset, int FnvPrime);
// TurnOrderCatalog.Rules.Lcg.ModulusMask  — TacticalLoop.cs:217-218

public sealed class CharGenCatalog { public JsonElement Root { get; } }
public sealed class DowntimeCatalog { public JsonElement Root { get; } }
public sealed class BestiaryCatalog { public JsonElement Root { get; } }
```

Rng must not open `data/*.json`. Rng must not call `TacticalLoop.Catalog`, `CharGen.LoadChargenData`, `Bestiary.LoadBestiary`, or `Downtime.ResolveCatalog`. Those load side effects stay on the existing facade methods in Combat / Entities / Campaign (see §8).

Rng must not reference Godot, Rules, Grid, Entities behaviour, Combat, Campaign, Persistence, Session, Hud, Input, Renderer, or Harness.

### 1.5 Namespace and assembly

- Target folder: `src/VesperInquest.Core/Rng/`.
- Target namespace for **new** types (`RngStreamId`, `INamedRng`, seed-mix helpers): `VesperInquest.Core.Rng`.
- Existing public types (`Lcg`, `IRng`, `RandomRng`, `TurnOrderRng`, `LcgRng`) stay in `namespace VesperInquest.Core` for the port so current tests compile (blueprint §4).
- Core assembly stays BCL-only. Nullable enabled. 0 warnings.

---

## 2. Data structures

All stream objects are **mutable**. Each instance owns its own generator state. There is no process-wide Rng cache. Catalog objects passed into constructors are borrowed, not owned; Rng stores the reference only to read `modulus_mask` / mix constants.

### 2.1 Shared constants and pure functions

```csharp
namespace VesperInquest.Core;

public static class Lcg
{
    public const uint Multiplier = 1664525;
    public const uint Increment = 1013904223;
    public const uint FnvOffset = 2166136261;
    public const uint FnvPrime = 16777619;

    public static uint LcgNext(uint state);
    public static uint Fnv1a32(string text);
    public static int RangeInclusive(uint state, int minInclusive, int maxInclusive);
}
```

- Immutable constants.
- `LcgNext`: `unchecked(Multiplier * state + Increment)` — 32-bit wrap (`Lcg.cs:11`).
- `Fnv1a32`: start at `FnvOffset`; for each UTF-16 `char` in `text`, `value ^= ch; value *= FnvPrime` with 32-bit wrap (`Lcg.cs:13-22`). A null `text` throws `NullReferenceException`.
- `RangeInclusive`: `span = (uint)(maxInclusive - minInclusive + 1)`; return `minInclusive + (int)(((ulong)state * span) >> 32)` (`Lcg.cs:24-28`). No bounds check.

Execution always uses these constants. Catalog LCG blocks are validated against them and are **not** substituted into `LcgNext` / `Fnv1a32` (blueprint §2.1; `TacticalLoop.cs:220-232`, `CharGen.cs:287-297`, `Bestiary.cs:368-378`, `Downtime.cs:474-484`).

### 2.2 `IRng`

```csharp
namespace VesperInquest.Core;

public interface IRng
{
    int RandInt(int minInclusive, int maxInclusive);
}
```

Inclusive both ends. Shape must not change (blueprint §2.2). Tests inject stubs through this interface (`Dice.cs:3-8`).

### 2.3 `INamedRng` and `RngStreamId` (new)

```csharp
namespace VesperInquest.Core.Rng;

public enum RngStreamId
{
    Shell,
    Encounter,
    InitiativeSide,
    Chargen,
    Downtime,
    BestiaryBudget,
    LegacyShellRandom,
    InjectedRandom
}

public interface INamedRng : IRng
{
    RngStreamId StreamId { get; }
    uint? LcgState { get; }
    int Calls { get; }
}
```

`INamedRng` is additive. Existing call sites keep using the current concrete types. `Calls` is observational. Adding a counter must not change any draw.

### 2.4 `RandomRng` — stream `InjectedRandom`

```csharp
public sealed class RandomRng : IRng
{
    public RandomRng(int? seed = null);
    public int RandInt(int minInclusive, int maxInclusive);
}
```

- Owns a private `System.Random`.
- Seeded ctor: `new Random(seed.Value)`.
- Unseeded ctor (`seed` omitted or `null`): `new Random()` — time-dependent (B34, `Dice.cs:14`).
- `RandInt` returns `_random.Next(minInclusive, maxInclusive + 1)` (`Dice.cs:15`).
- Does not implement `INamedRng` today. After the port it may implement `INamedRng` with `StreamId = InjectedRandom`, `LcgState = null`, and a `Calls` counter. `IRng.RandInt` stays identical.
- Not persisted.

### 2.5 `TurnOrderRng` — streams `Encounter` and `InitiativeSide`

```csharp
public sealed class TurnOrderRng
{
    public uint State { get; set; }
    public TurnOrderRng(uint state, TurnOrderCatalog catalog);
    public int RandInt(int minInclusive, int maxInclusive);
    public int D100();
    public int D10();
    public int Die(int sides);
}
```

Current type (`TacticalLoopTypes.cs:23-50`):

- Constructor stores `catalog` and sets `State = state & TacticalLoop.LcgMask(catalog)`, where `LcgMask` is `(uint)catalog.Rules.Lcg.ModulusMask` (`TacticalLoop.cs:217-218`). Live catalogs use mask `4294967295`, so the AND is identity for every `uint`.
- `RandInt`: if `maxInclusive < minInclusive`, throw `TacticalLoopException` with code `invalid_rng` and message `randint bounds are inverted`. Else `State = Lcg.LcgNext(State)` then `return Lcg.RangeInclusive(State, minInclusive, maxInclusive)`.
- `D100()`: `RandInt(0, 9) * 10 + RandInt(1, 10)` — two draws (`TacticalLoopTypes.cs:41`).
- `D10()`: `Die(10)`.
- `Die(sides)`: if `sides < 2`, throw `TacticalLoopException` `invalid_rng` / `die must have at least 2 sides`; else `RandInt(1, sides)`.
- Does **not** implement `IRng` today. After the port it implements `INamedRng`. `RandInt` keeps the same guard, exception type, code, and message. `LcgState` returns `State`. `Calls` counts successful `RandInt` invocations on this instance (including those made through `D100` / `Die`). `StreamId` is `Encounter` by default; a factory or constructor flag may mark `InitiativeSide`. The flag must not change draws.
- `State` stays publicly settable. Combat reconstructs instances from `state.RngState` and writes `rng.State` back.
- Encounter `rng_state` is persisted by Combat serialize (`TacticalLoopTypes.cs:322`, `:367-369`). Rng does not serialize.

`TacticalLoopException` stays a Combat type. `TurnOrderRng.RandInt` / `Die` keep throwing it so existing catch sites stay valid. That is a one-way type reference from the moved `TurnOrderRng` body to an existing public exception. See open question Q4.

### 2.6 Shell streams

Current types are private nested on `GameShell` (`GameShell.cs:1642-1685`). After the port they become public Rng types. Session keeps private nested facades until Session step 9.

```csharp
public interface IShellRandom
{
    uint? State { get; }
    int Calls { get; }
    int Next(int minInclusive, int maxExclusive);
}

public sealed class ShellLcg : IShellRandom
{
    public uint StateValue { get; }
    public uint? State { get; }
    public int Calls { get; }
    public ShellLcg(int seed);
    public ShellLcg(uint state);
    public int Next(int minInclusive, int maxExclusive);
}

public sealed class CountingRandom : IShellRandom
{
    public uint? State { get; }  // always null
    public int Calls { get; }
    public CountingRandom(int seed);
    public int Next(int minInclusive, int maxExclusive);
    public void Skip(int calls);
}

public sealed class ShellRng : IRng
{
    public ShellRng(IShellRandom rng);
    public int RandInt(int minInclusive, int maxInclusive);
}
```

`ShellLcg` (`GameShell.cs:1649-1662`):

- `ShellLcg(int seed)`: `StateValue = unchecked((uint)seed)`.
- `ShellLcg(uint state)`: `StateValue = state`. No mask.
- `Next`: `Calls++`; `StateValue = Lcg.LcgNext(StateValue)`; return `Lcg.RangeInclusive(StateValue, minInclusive, maxExclusive - 1)`. Exclusive max. No inverted-bound guard.
- `State` returns `StateValue`.
- Stream id `Shell`. Persisted as `shell.rng_state` when `State` is a `uint` (`SaveLoadController.cs:84-85`).

`CountingRandom` (`GameShell.cs:1664-1680`):

- Owns `System.Random` constructed as `new Random(seed)`.
- `State` is always `null`.
- `Next`: `Calls++`; return `_inner.Next(minInclusive, maxExclusive)` — exclusive max, `System.Random` semantics.
- `Skip(calls)`: loop `calls` times calling `Next(0, 1)`. Each call increments `Calls` and consumes one `System.Random` draw. `Next(0, 1)` always returns `0`.
- Stream id `LegacyShellRandom`. Used only when a save has no `rng_state` (`SaveLoadController.cs:493-500`). Persisted as `shell.rng_calls`.
- Persistence rejects `rng_calls` outside `0..250000` (`SaveLoad.cs:30`, `:973-977`). That guard stays in Persistence. `Skip` itself does not clamp.

`ShellRng`:

- `RandInt(min, max)` returns `rng.Next(min, max + 1)` so inclusive `IRng` maps onto exclusive `IShellRandom.Next`.
- Session `MakeShellRng()` returns this adapter (`GameShellSystems.cs:7`).

`IShellRandom` is public after the port so Persistence/Session facades can hold it. Draw behaviour stays on the two implementations.

### 2.7 `LcgRng` — stream `Downtime`

```csharp
public sealed class LcgRng : IRng
{
    public uint State { get; set; }
    public LcgRng(int seed, DowntimeCatalog catalog);
    public int RandInt(int minInclusive, int maxInclusive);
}
```

Current type (`Downtime.cs:17-39`):

- Constructor stores `catalog`; `State = (uint)seed & mask` with `mask = (uint)catalog.Root.GetProperty("lcg").GetProperty("modulus_mask").GetInt64()`.
- `RandInt`: if `maxInclusive < minInclusive`, throw `DowntimeException` `invalid_rng` / `randint bounds are inverted`. Else `State = Lcg.LcgNext(State)` then `Lcg.RangeInclusive`.
- `State` is publicly settable.
- After the port it implements `INamedRng` with `StreamId = Downtime`, `LcgState = State`. `RandInt` keeps the `DowntimeException` contract.
- Campaign constructs two instances per cycle (`Downtime.cs:897-899`): one from `(int)CycleSeed(...)`, one from `(int)(CycleSeed ^ Fnv1a32($"{CampaignId}:{Cycle}:affliction"))`. The `(int)` cast of a `uint` seed is preserved, including wrap when the mixed seed is greater than `int.MaxValue`.

### 2.8 Chargen helpers — stream `Chargen`

Chargen does not use a class instance today. It threads a `uint state` through static helpers (`CharGen.cs:287-316`).

```csharp
// Pure helpers Rng owns after the port. Entities keeps the public CharGen facades.
public static class ChargenLcg
{
    public static uint SeedState(int seed, string name, uint modulusMask);
    public static uint CharacteristicRollSeed(int seed, uint modulusMask);
    public static (uint State, int Face) AdvanceAndMap(uint state, int minInclusive, int maxInclusive);
    public static (uint State, int Face) D10(uint state, int rolledDieSides);
    public static (uint State, int Face) Die(uint state, int sides);
}
```

Current math, which the helpers must reproduce exactly:

- `SeedState`: `((uint)seed & mask) ^ Lcg.Fnv1a32(name)` (`CharGen.cs:299-303`). Used by `GenerateRandomAcolyte` (`:680`).
- Characteristic rolls: `state = (uint)seed & mask` with **no** FNV mix (`CharGen.cs:408-409`, `:447-448`).
- Advance-then-map: `state = Lcg.LcgNext(state)`; face = `Lcg.RangeInclusive(state, min, max)`.
- `D10`: map `1 .. rolled_die_sides` (`CharGen.cs:305-310`). Live catalog `rolled_die_sides` is `10` (`data/chargen.json:216`).
- Index picks: map `0 .. count-1` (`CharGen.cs:684-706`).

`CharGen.Fnv1a32` / `CharGen.LcgNext` stay as Entities facades. They currently call `Catalog(data)` first, which loads `chargen.json` when `data` is null (`CharGen.cs:275`, `:287-297`). The load stays on the facade. The Rng helper is the pure `Lcg.Fnv1a32` / `Lcg.LcgNext`.

### 2.9 Bestiary budget helpers — stream `BestiaryBudget`

```csharp
public static class BestiaryBudgetLcg
{
    public static uint EncounterSeed(string faction, int budget, int seed, uint modulusMask, uint budgetMix);
    public static (uint State, int Index) NextPick(uint state, int eligibleCount);
}
```

Current seed mix (`Bestiary.cs:487-495`):

```
mask  = (uint)lcg.modulus_mask
mix   = (uint)lcg.budget_mix
mixed = ((uint)seed & mask) ^ Fnv1a32(faction)
mixed ^= (((uint)budget & mask) * mix) & mask
return mixed & mask
```

Live `budget_mix` is `2246822519` (`data/bestiary.json:66`).

Each roster pick (`Bestiary.cs:394-395`): `state = LcgNext(state)`; `index = RangeInclusive(state, 0, eligible.Count - 1)`. Entities keeps the eligibility filter, threat subtraction, and guard of 64.

`Bestiary.Fnv1a32` / `Bestiary.LcgNext` stay as facades that still call `LoadBestiary()` when the catalog argument is null (`Bestiary.cs:368-378`).

### 2.10 Encounter and downtime seed mix

```csharp
public static class EncounterSeed
{
    public static uint Mix(int seed, string mapId, uint modulusMask);
}

public static class DowntimeSeed
{
    public static uint CycleSeed(int hubSeed, string campaignId, int cycle, uint modulusMask, uint cycleMix);
    public static uint AfflictionSeed(uint cycleSeed, string campaignId, int cycle);
}
```

Encounter (`TacticalLoop.cs:337-341`):

```
mask = modulusMask
return (((uint)seed & mask) ^ Fnv1a32(mapId)) & mask
```

Initiative side stream uses the same mix with `mapId + ":" + combatant.Id + ":read_the_room"` (`TacticalLoop.cs:468`). Combat still builds that string and still constructs the side `TurnOrderRng`. Rng only supplies `Mix` and `TurnOrderRng`.

Downtime (`Downtime.cs:488-495`, `:897-899`):

```
mixed = ((uint)hub.Seed & mask) ^ Fnv1a32(hub.CampaignId)
mixed ^= (((uint)hub.Cycle & mask) * cycleMix) & mask
cycleSeed = mixed & mask
afflictionSeed = cycleSeed ^ Fnv1a32($"{campaignId}:{cycle}:affliction")
```

Live `cycle_mix` is `2246822519` (`data/downtime.json:8`).

### 2.11 Two d100 maps (helpers only)

```csharp
public static class D100Maps
{
    public static int RollD100Dice(IRng rng);           // RandInt(0,9)*10 + RandInt(1,10)
    public static int RollD100TurnOrder(TurnOrderRng rng); // rng.D100()
    public static int RollD100Shell(IShellRandom rng);  // rng.Next(1, 101)
}
```

These helpers exist so tests can lock both maps. They must not replace `Dice.RollD100` or `GameShell.RollD100` during the port. Same seed does **not** produce the same percentile on both paths (blueprint §6.3, B08).

### 2.12 Ownership of persisted values

| Value | In-memory owner after the port | Writer / reader of the save key |
|---|---|---|
| Shell LCG `StateValue` | `ShellLcg` | Persistence / Session |
| Legacy `Calls` | `CountingRandom` | Persistence / Session |
| Encounter `RngState` | Combat `TacticalEncounterState`; Rng supplies the `TurnOrderRng` that produces the next value | Combat serialize |
| Chargen / downtime / bestiary states | Call-stack locals in Entities / Campaign | Not persisted as Rng streams today; keep that |

---

## 3. State machines

Rng streams are sequential generators. There is no combat-style action state. The machine below is the lifecycle of one named stream instance.

### 3.1 Diagram

```mermaid
stateDiagram-v2
    [*] --> Constructed: seed / restored state / catalog
    Constructed --> Live: first successful draw or Skip step
    Live --> Live: RandInt / Next / D100 / Die / Skip
    Live --> Reconstructed: consumer builds a new instance from saved or forked state
    Reconstructed --> Live: first successful draw
    Live --> Discarded: consumer drops the instance
    Reconstructed --> Discarded: consumer drops the instance
    Constructed --> Discarded: unused instance dropped
    Discarded --> [*]
```

`Discarded` is the only terminal state. Streams are never "completed"; a later consumer may construct a new instance from a persisted or copied state.

### 3.2 Transition table

| From | Event | Guard | To | Effect |
|---|---|---|---|---|
| (none) | `new ShellLcg(int seed)` | always | Constructed | `StateValue = unchecked((uint)seed)`; `Calls = 0` |
| (none) | `new ShellLcg(uint state)` | always | Constructed | `StateValue = state`; `Calls = 0` |
| (none) | `new CountingRandom(int seed)` | always | Constructed | `System.Random(seed)`; `Calls = 0`; `State = null` |
| (none) | `new TurnOrderRng(uint state, catalog)` | catalog non-null | Constructed | `State = state & mask` |
| (none) | `new LcgRng(int seed, catalog)` | catalog non-null | Constructed | `State = (uint)seed & mask` |
| (none) | `new RandomRng(int? seed)` | always | Constructed | seeded or time-based `System.Random` |
| Constructed or Live | `RandInt` / `Next` / `D100` / `Die` | stream-specific guards in §5 | Live | advance, map, increment `Calls` where the type counts |
| Constructed or Live | `CountingRandom.Skip(n)` | `n >= 0` (negative `n` performs zero iterations, matching `for (i = 0; i < calls; i++)`) | Live | `n` draws of `Next(0, 1)` |
| Live | Combat `new TurnOrderRng(state.RngState, catalog)` | always | Reconstructed | new instance; previous instance discarded by the consumer |
| Live | Persistence restore `rng_state` | key present | Reconstructed | `new ShellLcg(savedState)` |
| Live | Persistence restore legacy | `rng_state` absent | Reconstructed | `new CountingRandom(seed)` then `Skip(rng_calls)` |
| any non-terminal | consumer drops instance | always | Discarded | no further draws |

### 3.3 Guards that reject a draw

| Stream | Guard | Error |
|---|---|---|
| `TurnOrderRng.RandInt` | `maxInclusive >= minInclusive` | `TacticalLoopException("invalid_rng", "randint bounds are inverted")` |
| `TurnOrderRng.Die` | `sides >= 2` | `TacticalLoopException("invalid_rng", "die must have at least 2 sides")` |
| `LcgRng.RandInt` | `maxInclusive >= minInclusive` | `DowntimeException("invalid_rng", "randint bounds are inverted")` |
| `RandomRng.RandInt` | `System.Random.Next` contract | `ArgumentOutOfRangeException` when `minInclusive > maxInclusive + 1` after the `+ 1` (including `maxInclusive == int.MaxValue`, where `maxInclusive + 1` overflows to `int.MinValue`) |
| `ShellLcg.Next` | none in current code | inverted or empty ranges follow `RangeInclusive` with the exclusive-max rewrite; do not add a guard |
| `CountingRandom.Next` | `System.Random.Next` contract | `ArgumentOutOfRangeException` when `minInclusive > maxExclusive` |
| `Dice.RollDie` (still in `Dice.cs` until Rules step 3) | `sides >= 2` | `ArgumentOutOfRangeException(nameof(sides), "die must have at least 2 sides")` |

A rejected draw must not advance state and must not increment `Calls`. Current `TurnOrderRng.RandInt` and `LcgRng.RandInt` check the guard **before** advancing. `ShellLcg.Next` increments `Calls` and advances even when the range is degenerate; keep that.

---

## 4. Invariants

Tests may cite these ids.

**Rng-INV-01.** `Lcg.Multiplier == 1664525`, `Lcg.Increment == 1013904223`, `Lcg.FnvOffset == 2166136261`, `Lcg.FnvPrime == 16777619`.

**Rng-INV-02.** `Lcg.LcgNext(state) == unchecked(1664525u * state + 1013904223u)` for every `uint state`.

**Rng-INV-03.** `Lcg.Fnv1a32` hashes UTF-16 code units in order, starting from `2166136261`, XOR then multiply by `16777619`, 32-bit wrap. Empty string returns the offset basis.

**Rng-INV-04.** `Lcg.RangeInclusive(state, min, max) == min + (int)(((ulong)state * (uint)(max - min + 1)) >> 32)`.

**Rng-INV-05.** Every LCG stream advances **then** maps: the value returned uses the state **after** `LcgNext`, never the state before (`TacticalLoopTypes.cs:34-38`, `GameShell.cs:1656-1661`, `Downtime.cs:29-34`, `CharGen.cs:305-316`).

**Rng-INV-06.** `IRng.RandInt` is inclusive on both ends. `IShellRandom.Next` is inclusive min and exclusive max.

**Rng-INV-07.** Dice / TurnOrder / downtime d100 is two draws: tens `RandInt(0, 9)`, units `RandInt(1, 10)`, result `tens * 10 + units`, range 1..100 with 100 produced by tens 9 and units 10 (`Dice.cs:48-49`, `TacticalLoopTypes.cs:41`, `Downtime.cs:815`).

**Rng-INV-08.** Shell investigation / case d100 is one draw: `Next(1, 101)` (`GameShell.cs:1203`). Rng must keep `ShellLcg.Next` able to serve that call. Rng must not reroute shell case tests onto the two-draw map.

**Rng-INV-09.** Named streams stay separate. A draw on `Shell` does not advance `Encounter`, `InitiativeSide`, `Chargen`, `Downtime`, `BestiaryBudget`, `LegacyShellRandom`, or `InjectedRandom`. The reverse holds for every pair.

**Rng-INV-10.** `TurnOrderRng` constructed from the same `(state, catalog)` produces the same sequence. Reconstructing from `State` continues the sequence. Two instances with the same starting state are independent copies.

**Rng-INV-11.** `InitiativeSide` uses its own `TurnOrderRng`. Draws on that instance do not change the encounter instance (blueprint §6.2).

**Rng-INV-12.** `ShellLcg.State` is a `uint`. `CountingRandom.State` is `null`. Save of a live shell writes `rng_state` when `State` is a `uint`, otherwise `rng_calls` (`SaveLoadController.cs:84-87`).

**Rng-INV-13.** Restoring a save that contains `rng_state` constructs `ShellLcg` from that `uint` and does not construct `CountingRandom` (`SaveLoadController.cs:489-492`).

**Rng-INV-14.** Restoring a save that lacks `rng_state` constructs `CountingRandom(seed)` and `Skip(rng_calls)` (`SaveLoadController.cs:493-500`).

**Rng-INV-15.** Unseeded `RandomRng` constructs `new Random()` and is not deterministic across process starts (B34, `Dice.cs:14`).

**Rng-INV-16.** Seeded `RandomRng(seed)` constructs `new Random(seed)` and `RandInt` uses `Next(min, max + 1)`.

**Rng-INV-17.** `TurnOrderRng.RandInt` throws `TacticalLoopException` `invalid_rng` on inverted bounds and does not advance `State`.

**Rng-INV-18.** `LcgRng.RandInt` throws `DowntimeException` `invalid_rng` on inverted bounds and does not advance `State`.

**Rng-INV-19.** `TurnOrderRng.Die(sides)` throws `TacticalLoopException` `invalid_rng` when `sides < 2` and does not advance `State`.

**Rng-INV-20.** Catalog `multiplier`, `increment`, `fnv_offset`, and `fnv_prime` are not read at draw time. Draws use `Lcg` constants. `modulus_mask` is read at construction / seed mix. Downtime also reads `cycle_mix`. Bestiary also reads `budget_mix`.

**Rng-INV-21.** Encounter seed mix is `(((uint)seed & mask) ^ Fnv1a32(mapId)) & mask` (`TacticalLoop.cs:337-341`).

**Rng-INV-22.** Chargen `GenerateRandomAcolyte` seed is `((uint)seed & mask) ^ Fnv1a32(name)` (`CharGen.cs:299-303`). Characteristic `roll_characteristics` seed is `(uint)seed & mask` with no name mix (`CharGen.cs:408-409`).

**Rng-INV-23.** Bestiary budget seed mix matches §2.9, including `budget_mix` (`Bestiary.cs:487-495`).

**Rng-INV-24.** Downtime cycle seed mix matches §2.10, including `cycle_mix` (`Downtime.cs:488-495`).

**Rng-INV-25.** `Lcg`, `IRng`, `RandomRng`, and every Rng stream type compile in `VesperInquest.Core` with no Godot reference.

**Rng-INV-26.** Rng draw methods allocate no gameplay log lines and raise no events. They only return integers or throw the errors in §3.3.

**Rng-INV-27.** `ShellRng.RandInt(min, max)` equals `IShellRandom.Next(min, max + 1)` for the wrapped instance (`GameShell.cs:1684`).

**Rng-INV-28.** `CountingRandom.Skip(n)` performs exactly `n` calls of `Next(0, 1)` and leaves `Calls` increased by `n`.

**Rng-INV-29.** Public `TurnOrderRng.State` and `LcgRng.State` remain get/set so Combat and Campaign can snapshot and restore without a new API.

**Rng-INV-30.** Rng never merges the two d100 maps, never makes `ApplyWounds` share an action RNG, and never makes `ResolveAttack` write encounter state. Those write-backs stay in Combat.

**Rng-INV-31.** `Fnv1a32` of a given string is identical on `Lcg`, and on the current facades `TacticalLoop.Fnv1a32`, `CharGen.Fnv1a32`, `Bestiary.Fnv1a32`, and `Downtime.Fnv1a32` when those facades are given a non-null catalog.

**Rng-INV-32.** After any successful `TurnOrderRng.RandInt`, `State` equals `Lcg.LcgNext(previousState)` (after the constructor mask). The returned int equals `Lcg.RangeInclusive` of that new state.

---

## 5. Public API header

Every member lists preconditions, postconditions, and errors. "Current" means the live body cited.

### 5.1 `Lcg`

**`public static uint LcgNext(uint state)`**
- Pre: none.
- Post: returns `unchecked(1664525u * state + 1013904223u)`.
- Errors: none.

**`public static uint Fnv1a32(string text)`**
- Pre: `text` is non-null. Current code does not check; null throws `NullReferenceException`. Keep that.
- Post: FNV-1a 32-bit over UTF-16 chars (Rng-INV-03).
- Errors: `NullReferenceException` if `text` is null.

**`public static int RangeInclusive(uint state, int minInclusive, int maxInclusive)`**
- Pre: none. Current code does not validate `max >= min`.
- Post: Rng-INV-04. When `max >= min` and `span` fits in 32 bits, the result is in `[minInclusive, maxInclusive]` except for the documented `RangeInclusive` formula's integer truncation, which is the current formula.
- Errors: none.

### 5.2 `IRng.RandInt(int minInclusive, int maxInclusive)`

- Pre: implementation-specific (§3.3).
- Post: one draw; result is the implementation's inclusive map.
- Errors: implementation-specific.

### 5.3 `RandomRng`

**`public RandomRng(int? seed = null)`**
- Pre: none.
- Post: if `seed.HasValue`, inner RNG is `new Random(seed.Value)`; else `new Random()`.
- Errors: none from this ctor.

**`public int RandInt(int minInclusive, int maxInclusive)`**
- Pre: `minInclusive <= maxInclusive + 1` using unchecked `maxInclusive + 1`.
- Post: `System.Random.Next(minInclusive, maxInclusive + 1)`.
- Errors: `ArgumentOutOfRangeException` from `System.Random` when the pre fails.

### 5.4 `TurnOrderRng`

**`public TurnOrderRng(uint state, TurnOrderCatalog catalog)`**
- Pre: `catalog` non-null; `catalog.Rules` non-null; `catalog.Rules.Lcg` non-null. Current code does not null-check; keep the same null-reference behaviour.
- Post: `State == state & (uint)catalog.Rules.Lcg.ModulusMask`.
- Errors: `NullReferenceException` if catalog or rules are null.

**`public int RandInt(int minInclusive, int maxInclusive)`**
- Pre: `maxInclusive >= minInclusive`.
- Post: Rng-INV-32. Result used for the return is the post-advance state.
- Errors: `TacticalLoopException("invalid_rng", "randint bounds are inverted")` if pre fails; state unchanged.

**`public int D100()`**
- Pre: none beyond `RandInt` bounds, which are valid.
- Post: two `RandInt` draws; `RandInt(0,9) * 10 + RandInt(1,10)`.
- Errors: none.

**`public int D10()`**
- Pre: none.
- Post: `Die(10)`.
- Errors: none.

**`public int Die(int sides)`**
- Pre: `sides >= 2`.
- Post: `RandInt(1, sides)`.
- Errors: `TacticalLoopException("invalid_rng", "die must have at least 2 sides")` if pre fails; state unchanged.

**`public uint State { get; set; }`**
- Pre: none.
- Post: get returns current LCG state; set replaces it with no mask on the setter (mask applies only in the constructor). Keep that: Combat writes `rng.State` after draws, and deserialize assigns `RngState` from JSON then later constructs `TurnOrderRng`.
- Errors: none.

### 5.5 `ShellLcg`

**`public ShellLcg(int seed)`**
- Post: `StateValue == unchecked((uint)seed)`; `Calls == 0`.

**`public ShellLcg(uint state)`**
- Post: `StateValue == state`; `Calls == 0`.

**`public int Next(int minInclusive, int maxExclusive)`**
- Pre: none in current code.
- Post: `Calls` increased by 1; state advanced; return `RangeInclusive(newState, minInclusive, maxExclusive - 1)`.
- Errors: none thrown by current `ShellLcg`. Degenerate ranges follow `RangeInclusive`.

**`public uint? State { get; }`** — returns `StateValue`.
**`public uint StateValue { get; }`** — current getter; keep it.
**`public int Calls { get; }`** — number of `Next` calls on this instance.

### 5.6 `CountingRandom`

**`public CountingRandom(int seed)`**
- Post: inner `new Random(seed)`; `Calls == 0`; `State == null`.

**`public int Next(int minInclusive, int maxExclusive)`**
- Pre: `minInclusive <= maxExclusive`.
- Post: `Calls++`; return `_inner.Next(minInclusive, maxExclusive)`.
- Errors: `ArgumentOutOfRangeException` from `System.Random` if pre fails. Current code increments `Calls` **before** `_inner.Next` (`GameShell.cs:1672-1673`). If `Next` throws, `Calls` has already increased. Preserve that order.

**`public void Skip(int calls)`**
- Pre: none.
- Post: `Next(0, 1)` invoked `max(calls, 0)` times when `calls` is used as the `for` upper bound (`i < calls`).
- Errors: none.

### 5.7 `ShellRng`

**`public ShellRng(IShellRandom rng)`**
- Pre: `rng` non-null. Current primary-constructor body does not check.
- Post: adapter holds `rng`.
- Errors: later `RandInt` throws `NullReferenceException` if `rng` is null.

**`public int RandInt(int minInclusive, int maxInclusive)`**
- Post: `rng.Next(minInclusive, maxInclusive + 1)`.
- Errors: those of the wrapped `Next`. Overflow of `maxInclusive + 1` is preserved.

### 5.8 `LcgRng`

**`public LcgRng(int seed, DowntimeCatalog catalog)`**
- Pre: `catalog` non-null and `catalog.Root` contains `lcg.modulus_mask`. Current code does not validate; missing keys throw from `JsonElement`.
- Post: `State == (uint)seed & mask`.
- Errors: `NullReferenceException` / `KeyNotFoundException` / `InvalidOperationException` from `JsonElement` as today.

**`public int RandInt(int minInclusive, int maxInclusive)`**
- Pre: `maxInclusive >= minInclusive`.
- Post: advance then `RangeInclusive`.
- Errors: `DowntimeException("invalid_rng", "randint bounds are inverted")`.

**`public uint State { get; set; }`** — same contract as `TurnOrderRng.State`.

### 5.9 Seed-mix and chargen / bestiary helpers

**`EncounterSeed.Mix(int seed, string mapId, uint modulusMask)`**
- Pre: `mapId` non-null (FNV).
- Post: Rng-INV-21.
- Errors: `NullReferenceException` if `mapId` is null.

**`ChargenLcg.SeedState(int seed, string name, uint modulusMask)`**
- Pre: `name` non-null.
- Post: Rng-INV-22 first sentence.

**`ChargenLcg.CharacteristicRollSeed(int seed, uint modulusMask)`**
- Post: `(uint)seed & modulusMask`.

**`ChargenLcg.AdvanceAndMap` / `D10` / `Die`**
- Post: return `(LcgNext(state), RangeInclusive(newState, min, max))`. No sides check today on chargen `Die`. Do not add one.

**`BestiaryBudgetLcg.EncounterSeed(...)`**
- Post: Rng-INV-23.

**`BestiaryBudgetLcg.NextPick(uint state, int eligibleCount)`**
- Pre: `eligibleCount >= 1` at the current call site (`Bestiary.cs:393-395` breaks when eligible is empty). The helper itself only maps `0 .. eligibleCount-1`.
- Post: advance then map.

**`DowntimeSeed.CycleSeed` / `AfflictionSeed`**
- Post: Rng-INV-24 and the affliction XOR in §2.10.

### 5.10 `D100Maps`

**`RollD100Dice(IRng rng)`** — two `RandInt`s; same as `Dice.RollD100`.
**`RollD100TurnOrder(TurnOrderRng rng)`** — `rng.D100()`.
**`RollD100Shell(IShellRandom rng)`** — `rng.Next(1, 101)`.

Errors: those of the underlying draw methods. Null rng throws `NullReferenceException`.

### 5.11 `INamedRng` members

- `StreamId`: constant for the instance lifetime.
- `LcgState`: current `uint` state, or `null` for `CountingRandom` and `RandomRng`.
- `Calls`: draws counted on this instance. Must not be written into saves except where Persistence already writes `CountingRandom.Calls` as `rng_calls`.

### 5.12 Facades that must keep compiling

Until later steps delete them:

- `VesperInquest.Core.Lcg` remains the same public type (file may move; namespace stays).
- `VesperInquest.Core.IRng` and `RandomRng` remain.
- `VesperInquest.Core.TurnOrderRng` remains.
- `VesperInquest.Core.LcgRng` remains.
- `CharGen.Fnv1a32`, `CharGen.LcgNext`, `Bestiary.Fnv1a32`, `Bestiary.LcgNext`, `Downtime.Fnv1a32`, `Downtime.LcgNext`, `TacticalLoop.LcgMask`, `TacticalLoop.LcgNext`, `TacticalLoop.Fnv1a32` remain on their current types and keep their current load-if-null side effects.
- `Dice.cs` keeps `TestResult` and `Dice` methods until Rules step 3.

---

## 6. File plan

Hard ceiling: 400 physical lines (`wc -l`). Estimates are post-port sizes.

### 6.1 Files Rng owns after the rewrite

| Path | Responsibility | Est. lines | Mapped from |
|---|---|---:|---|
| `src/VesperInquest.Core/Rng/Lcg.cs` | Constants, `LcgNext`, `Fnv1a32`, `RangeInclusive` | 40 | `Lcg.cs` (29) |
| `src/VesperInquest.Core/Rng/IRng.cs` | `IRng` | 15 | `Dice.cs:4-8` |
| `src/VesperInquest.Core/Rng/RandomRng.cs` | `RandomRng` | 25 | `Dice.cs:10-16` |
| `src/VesperInquest.Core/Rng/RngStreamId.cs` | `RngStreamId` | 20 | new (blueprint §11.3) |
| `src/VesperInquest.Core/Rng/INamedRng.cs` | `INamedRng` | 20 | new (blueprint §11.3) |
| `src/VesperInquest.Core/Rng/IShellRandom.cs` | `IShellRandom` | 15 | `GameShell.cs:1642-1647` |
| `src/VesperInquest.Core/Rng/TurnOrderRng.cs` | Encounter / initiative-side LCG stream | 70 | `TacticalLoopTypes.cs:23-50` |
| `src/VesperInquest.Core/Rng/ShellLcg.cs` | Shell LCG stream | 40 | `GameShell.cs:1649-1662` |
| `src/VesperInquest.Core/Rng/CountingRandom.cs` | Legacy `System.Random` shell stream | 45 | `GameShell.cs:1664-1680` |
| `src/VesperInquest.Core/Rng/ShellRngAdapter.cs` | `ShellRng` `IRng` adapter | 25 | `GameShell.cs:1682-1685` |
| `src/VesperInquest.Core/Rng/DowntimeLcgRng.cs` | `LcgRng` plus downtime seed mix | 80 | `Downtime.cs:17-39`, `:488-495` |
| `src/VesperInquest.Core/Rng/ChargenLcg.cs` | Pure chargen seed and advance-map helpers | 70 | `CharGen.cs:287-316`, `:299-303`, `:408-409` |
| `src/VesperInquest.Core/Rng/BestiaryBudgetLcg.cs` | Pure bestiary seed and pick map | 55 | `Bestiary.cs:368-378`, `:487-495` |
| `src/VesperInquest.Core/Rng/EncounterSeed.cs` | Encounter / initiative-side seed mix | 30 | `TacticalLoop.cs:337-341` |
| `src/VesperInquest.Core/Rng/D100Maps.cs` | Two d100 map helpers | 35 | `Dice.cs:49`, `TacticalLoopTypes.cs:41`, `GameShell.cs:1203` |
| `src/VesperInquest.Core/Lcg.cs` | Facade: same public type, or file deleted after the type lives in `Rng/` with namespace `VesperInquest.Core` | 29 or 0 | `Lcg.cs` |
| `src/VesperInquest.Core/Dice.cs` | Until Rules step 3: `TestResult` and `Dice` methods only | 75 | `Dice.cs` minus `IRng` / `RandomRng` |

Largest planned Rng file: `DowntimeLcgRng.cs` at about 80 lines.

### 6.2 Files Rng does not rewrite

Host files keep their remaining bodies. After the host subsystem's extraction step, the host replaces the moved type with a facade or a using-alias. Rng step 2 must not edit Combat, Session, Campaign, or Entities files (blueprint §9 mixed-file rule). See Q1.

### 6.3 Mapping of currently assigned files

| Current Rng file (§10) | Disposition |
|---|---|
| `src/VesperInquest.Core/Lcg.cs` | Move body to `Rng/Lcg.cs`. Keep namespace `VesperInquest.Core`. |
| `src/VesperInquest.Core/Dice.cs` | Move `IRng` and `RandomRng` only. Leave `TestResult` and `Dice` for Rules step 3. |

---

## 7. Determinism

### 7.1 Streams Rng touches

Rng implements every stream in blueprint §6.2 except the Harness fuzz picker:

| Stream | Touched by Rng | Draw primitive |
|---|---|---|
| `Shell` | yes | `ShellLcg.Next` |
| `LegacyShellRandom` | yes | `CountingRandom.Next` / `Skip` |
| `Encounter` | yes | `TurnOrderRng.RandInt` / `D100` / `Die` |
| `InitiativeSide` | yes | same `TurnOrderRng` type, separate instance |
| `Chargen` | yes | chargen advance-map helpers |
| `Downtime` | yes | `LcgRng.RandInt` |
| `BestiaryBudget` | yes | bestiary advance-map helpers |
| `InjectedRandom` | yes | `RandomRng.RandInt` |
| Fuzz picker | no | Harness `new Random(seed)` |

### 7.2 Exact draw order Rng must preserve

Rng preserves the **per-call** order. Consumers preserve the **sequence of calls**. The port must not insert, drop, or reorder draws inside any Rng method.

Per-call order:

1. Guard (where one exists).
2. Increment `Calls` where the type counts (`ShellLcg`, `CountingRandom`). `CountingRandom` increments before the inner draw.
3. Advance LCG (`LcgNext`) for LCG streams. `System.Random` streams advance inside `Next`.
4. Map with `RangeInclusive` (LCG) or return the `System.Random` value.
5. Composite draws:
   - `TurnOrderRng.D100` / `Dice.RollD100` / downtime `RollD100`: tens, then units.
   - `TurnOrderRng.D10`: one `Die(10)`.
   - `Shell` case d100: one `Next(1, 101)`.
   - Chargen / bestiary index pick: one advance-map.

Consumer sequences Rng must not disturb (blueprint §6.4). Rng's duty is to keep the primitives those sequences call:

1. Combat `ExecuteAction` constructs `TurnOrderRng(state.RngState)` (`TacticalLoopActions.cs:202`) and writes `rng.State` back (`:312`). Early returns for `delay` / `end_turn` also write back (`:296`, `:303`).
2. `ApplyWounds` `critical_survive` constructs a **new** `TurnOrderRng(state.RngState)` (`TacticalLoopCombat.cs:225-227`). Rng must keep construction-from-state cheap and independent so that fork still reads the pre-action state.
3. `BeginTurn` constructs its own `TurnOrderRng` and writes back (`TacticalLoopTurns.cs:113-121`).
4. `ResolveAttack` receives a `TurnOrderRng` and does not write `state.RngState` (B10). `TurnOrderRng` must not write encounter state itself.
5. After a non-evaded hit: `D10` location, then damage `Die` calls (`TacticalLoopAttack.cs:217-220`, `:239-240`). Jam uses the natural d100 already drawn (`:87-92`).
6. Reaction `D100`, optional second `D100` for extra dodge (`TacticalLoopReactions.cs:28-37`).
7. Initiative: Combat iterates unit ids in ordinal order; side stream draws `Die` three times and keeps the third (`TacticalLoop.cs:463-473`).
8. Battle Focus Power uses `MakeShellRng()` / Shell stream (`BattleController.cs:508`).
9. Tactical `use_power`: `rng.D100()` then `rng.Die(...)` on the encounter stream (`TacticalLoopActions.cs:274-279`).

### 7.3 How the port keeps order

- Wrap existing types. Do not replace the LCG or the range map (blueprint §6.5).
- Do not unify the two d100 maps.
- Do not route battle Focus Power onto Encounter.
- Do not make `ApplyWounds` use the action RNG.
- Do not make `ResolveAttack` write `state.RngState`.
- Golden transcript, parity fixtures, and `--check-golden` stay the byte-identity gate.

### 7.4 Worked LCG examples (for tests)

These follow Rng-INV-02 and Rng-INV-04. Implementers and testers can recompute them; they are not a substitute for golden.

- `LcgNext(0) == 1013904223`.
- `LcgNext(1) == unchecked(1664525u * 1u + 1013904223u) == 1015568748`.
- `Fnv1a32("") == 2166136261`.
- `RangeInclusive(state, 5, 5) == 5` for every state (`span == 1`).

Shell `Next(1, 101)` uses inclusive map `1 .. 100` after one advance.

---

## 8. Behaviour preservation

The refactor is a port with zero behaviour change. Every item below must stay byte-identical in results, exceptions, and draw counts.

### 8.1 `Lcg.cs` (entire file, 29 lines)

- Constants and three methods exactly as `Lcg.cs:5-28`.
- `Fnv1a32` iterates `char`, not Unicode scalars.
- `RangeInclusive` uses the multiply-high formula with no clamp.

### 8.2 `Dice.cs` Rng half

- `IRng.RandInt` inclusive contract (`Dice.cs:4-8`).
- `RandomRng` seeded and unseeded ctors (`Dice.cs:14`).
- `RandomRng.RandInt` = `Next(min, max + 1)` (`Dice.cs:15`).

### 8.3 `Dice.cs` remainder (unchanged until Rules step 3)

While these members still live in the Rng-owned file, Rng step 2 must not edit them:

- `RollDie` sides check and message (`Dice.cs:41-46`).
- `RollD100` two-draw map (`Dice.cs:48-49`).
- `CharacteristicBonus` (`Dice.cs:51-57`) — B38 lives here and in Combat; do not unify.
- `ResolveTest` 01 always succeeds, 100 always fails (`Dice.cs:59-72`).
- `RollTest` (`Dice.cs:74`).
- `RollDamage` regex, parse, loop, modifier (`Dice.cs:76-88`). Damage dice do not explode (B01 is Rules/Combat; Rng must not add explosion).

### 8.4 `TurnOrderRng`

- Constructor mask (`TacticalLoopTypes.cs:28-32`).
- Advance-then-map `RandInt` (`:34-38`).
- `D100` / `D10` / `Die` (`:41-49`).
- Inverted-bound and sides errors as §3.3.
- Public get/set `State`.

### 8.5 Shell streams

- `ShellLcg(int)` unchecked cast (`GameShell.cs:1654`).
- `ShellLcg.Next` exclusive max via `maxExclusive - 1` (`:1656-1661`).
- `CountingRandom` uses `System.Random` (`:1669-1673`).
- `Skip` uses `Next(0, 1)` (`:1675-1678`).
- `ShellRng` adds 1 to max (`:1684`).
- GameShell ctor seeds `new ShellLcg(seed)` (`GameShell.cs:114`). Session keeps that call; Rng supplies the type.
- Save writes `rng_state` or `rng_calls` (`SaveLoadController.cs:84-87`). Restore rules `:489-500`.

### 8.6 Downtime `LcgRng`

- int seed masked (`Downtime.cs:22-27`).
- `DowntimeException` on inverted bounds (`:31-32`).
- Advance via `Downtime.LcgNext`, which ignores catalog constants and calls `Lcg.LcgNext` (`:33`, `:480-484`).
- Cycle constructs two RNGs (`:897-899`).
- Downtime tests use the two-draw d100 (`:815`).

### 8.7 Chargen LCG

- Facade load-if-null (`CharGen.cs:275`, `:287-297`).
- `SeedState` name mix (`:299-303`).
- Characteristic roll seed without name mix (`:408-409`, `:447-448`).
- `GenerateRandomAcolyte` draw order (`:680-710`):
  1. seed mix with name
  2. homeworld index `0 .. count-1`
  3. background index
  4. career index
  5. `needed` d10 faces, `needed = rolled_dice_count * characteristic_ids.Length`
  6. talent option index
  7. skill option index
  8. wounds die, sparks die, omen die
- Reroll path continues the same characteristic-roll stream after skipping the original `needed` faces (`:445-454`).
- Lists used for index picks are sorted by id before the draw (`:681-683`). Sorting stays in Entities; Rng only maps the index.

### 8.8 Bestiary budget LCG

- Facade load-if-null (`Bestiary.cs:368-378`).
- Seed mix (`:487-495`).
- Build loop: filter by faction, order by id, while pool and remaining budget and `guard < 64`, pick among eligible (`:380-400`). Loop stays in Entities. Each successful pick is one LCG advance.

### 8.9 Catalog constants versus execution

- Turn-order validation requires mask `4294967295` and matching multiplier/increment (`TacticalLoop.cs:239-244`). Validation stays in Catalog/Combat.
- Execution uses `Lcg.*` even though catalogs repeat the constants.
- Downtime validation requires `cycle_mix` present (`Downtime.cs:323`) but does not require it to equal a `Lcg` constant. Seed mix reads the catalog value.

### 8.10 Known bugs preserved (blueprint §12) that fall in this subsystem

| Id | Bug | Evidence | Port rule |
|---|---|---|---|
| B08 | Two d100 mappings: Dice/TurnOrder two-draw vs shell one-draw | `Dice.cs:49`; `TacticalLoopTypes.cs:41`; `GameShell.cs:1203` | Keep both maps. Do not unify. |
| B34 | Unseeded `RandomRng` uses time | `Dice.cs:14` | Keep `new Random()` when seed is absent. |
| B38 | Duplicate characteristic-bonus implementations | `Dice.cs:52-56`; `TacticalLoop.cs:107-110` | Do not edit `Dice.CharacteristicBonus` in the Rng step. |

Bugs Rng must not "fix" even though the draw sites live in other subsystems:

| Id | Why Rng is involved | Port rule |
|---|---|---|
| B09 | `ApplyWounds` builds a new `TurnOrderRng` from stale `state.RngState` | Keep `TurnOrderRng` constructible from a raw `uint`. Do not add a shared encounter RNG object. |
| B10 | `ResolveAttack` does not write `state.RngState` | `TurnOrderRng` must not write encounter state. |
| B46 | `critical_survive` test calls `ResolveAttack` directly | Same as B09/B10. |

No other §12 row is implemented inside `Lcg.cs` or the `IRng` / `RandomRng` half of `Dice.cs`.

### 8.11 Facade side effects that must stay

These are not Rng draws, but moving helpers must not drop them:

- `TacticalLoop.LcgNext` / `Fnv1a32` call `Catalog(catalog)` first (`TacticalLoop.cs:220-232`).
- `CharGen.Fnv1a32` / `LcgNext` call `Catalog(data)` first (`CharGen.cs:287-297`).
- `Bestiary.Fnv1a32` / `LcgNext` call `LoadBestiary()` when the catalog is null (`Bestiary.cs:368-378`).
- `Downtime.Fnv1a32` / `LcgNext` call `ResolveCatalog` (`Downtime.cs:474-484`).
- `TacticalLoop.LcgNext(long)` casts to `uint` then advances (`TacticalLoop.cs:226-227`).
- `Downtime.LcgNext(int)` casts to `uint` (`Downtime.cs:486`).

---

## 9. Test hooks

Headless. No Godot. Harness owns test files (blueprint §10). This section tells Harness what to lock. Blueprint §11.1 already reserves `tests/VesperInquest.Tests/Rng/NamedStreamDrawOrderTests.cs`.

### 9.1 Seams

| Seam | How to use it |
|---|---|
| `IRng` stub | Existing tests inject a stub. Keep the interface. |
| `new TurnOrderRng(state, catalog)` | Reconstruct any encounter state. Catalog can be the loaded turn-order catalog. |
| `new ShellLcg(seed)` / `new ShellLcg(state)` | Drive the shell stream without `GameShell`. |
| `new CountingRandom(seed)` + `Skip` | Drive legacy saves without Persistence. |
| `new LcgRng(seed, downtimeCatalog)` | Drive downtime draws without a hub. |
| `new RandomRng(seed)` | Deterministic injected stream. |
| `new RandomRng()` | Only for the B34 non-determinism check; do not use in golden paths. |
| Pure `Lcg.*` | No catalog, no IO. |
| Pure seed-mix helpers | Pass mask / mix integers read from a loaded catalog or from the live JSON values in §2. |
| `D100Maps` | Compare one-draw vs two-draw maps for the same starting state. |
| Recording `IRng` | Count draws; assert Rules still makes two draws for `Dice.RollD100`. |

No Rng type needs a Godot runtime, a display, or a clock, except unseeded `RandomRng`.

### 9.2 Key behaviours a QA lead should lock

1. `Lcg` constants and the three pure functions, including empty-string FNV and `LcgNext(0)` (Rng-INV-01..04).
2. Advance-then-map on `TurnOrderRng`, `ShellLcg`, `LcgRng`, and chargen helpers (Rng-INV-05, Rng-INV-32).
3. Two-draw d100 versus shell one-draw `Next(1, 101)` produce different sequences from the same numeric seed (B08, Rng-INV-07, Rng-INV-08).
4. `TurnOrderRng.D100` matches `Dice.RollD100` when both wrap the same LCG sequence (same start state, same catalog mask).
5. Inverted `TurnOrderRng.RandInt` throws `TacticalLoopException` `invalid_rng` and leaves `State` unchanged (Rng-INV-17).
6. Inverted `LcgRng.RandInt` throws `DowntimeException` `invalid_rng` and leaves `State` unchanged (Rng-INV-18).
7. `TurnOrderRng.Die(1)` throws `invalid_rng`; `Dice.RollDie(rng, 1)` throws `ArgumentOutOfRangeException` (Rng-INV-19; `Dice.cs:43-44`).
8. `ShellLcg(int seed)` and `ShellLcg(unchecked((uint)seed))` match, including negative seeds (Rng-INV-12).
9. `CountingRandom.Skip(n)` advances `Calls` by `n` and matches `n` manual `Next(0, 1)` calls (Rng-INV-28).
10. `CountingRandom.State` is null; `ShellLcg.State` is non-null (Rng-INV-12).
11. Seeded `RandomRng` is repeatable; two unseeded instances are allowed to differ (B34). Do not assert that they differ on every run; assert only that the unseeded ctor does not take a seed.
12. Encounter mix and initiative-side mix strings (`mapId` vs `mapId:id:read_the_room`) produce different `TurnOrderRng` sequences (Rng-INV-11, Rng-INV-21).
13. Initiative side stream draws three `Die` results and the third is the kept reroll; the encounter stream's state is unchanged by those three draws (blueprint §6.2). This test constructs two `TurnOrderRng`s; Combat still owns the talent check.
14. Chargen `GenerateRandomAcolyte` draw count and order in §8.7, using a recording helper or by replaying `ChargenLcg`.
15. Characteristic roll seed ignores the acolyte name (Rng-INV-22).
16. Bestiary seed changes when faction, budget, or seed changes (Rng-INV-23).
17. Downtime cycle seed changes when cycle changes; affliction seed is cycle seed XOR FNV of the affliction label (Rng-INV-24).
18. `ShellRng.RandInt(1, 100)` equals `ShellLcg.Next(1, 101)` (Rng-INV-27).
19. Reconstructing `TurnOrderRng` from `State` continues the sequence (Rng-INV-10).
20. Two `TurnOrderRng` instances started from the same state do not share mutations (Rng-INV-10).
21. Golden `--check-golden` after the Rng extraction step.
22. Existing dice / parity tests that already pin `Dice.RollD100` and tactical draws.
23. `Fnv1a32` facades match `Lcg.Fnv1a32` when catalogs are supplied (Rng-INV-31).
24. Core Rng files have no Godot reference (Rng-INV-25).

### 9.3 What not to test as a "fix"

- Do not add a test that requires `ApplyWounds` to use post-attack RNG.
- Do not add a test that requires shell d100 to equal dice d100.
- Do not add a test that requires unseeded `RandomRng` to be deterministic.
- Do not refresh `tests/golden/emberreach_seed42_cases3.txt`.

---

## 10. Open boundary questions

The blueprint is the authority. Each item below records an ambiguity and the least invasive assumption used in this spec. None of these assumptions change a draw, a save key, or a golden byte.

**Q1. File ownership versus type ownership.**
Blueprint §10 assigns Rng only `Dice.cs` and `Lcg.cs`. Blueprint §2.2 and §11.3 assign Rng `TurnOrderRng`, `ShellLcg`, `CountingRandom`, `LcgRng`, and chargen / bestiary LCG helpers, which currently live in Combat, Session, Campaign, and Entities files. Blueprint §9 says only the current file owner may edit a mixed file, and migration step 2 says Rng moves those stream types.
**Assumption:** Rng step 2 adds the `Rng/` files and moves only `Lcg.cs` plus `IRng` / `RandomRng`. Host files keep their current type bodies until the host subsystem's own step replaces them with facades that call the Rng types. Both copies must match for the overlap. This obeys the mixed-file rule and still delivers the §11.3 files.

**Q2. `Dice.cs` is mixed Rng / Rules.**
§10 gives the whole file to Rng. §2.3 gives `Dice.RollD100`, `ResolveTest`, `CharacteristicBonus`, and `RollDamage` to Rules. §11.3 says `Dice.ResolveTest` moves in step 3.
**Assumption:** Step 2 moves only `IRng` and `RandomRng`. `Dice.cs` stays at its current path with the Rules methods until step 3. Rng does not edit those methods.

**Q3. `IRng` namespace.**
§2.2 shows `IRng` inside `VesperInquest.Core.Rng` and also says `IRng` stays in a Core namespace that existing tests already import.
**Assumption:** `IRng`, `RandomRng`, `Lcg`, `TurnOrderRng`, and `LcgRng` remain in `namespace VesperInquest.Core`. New types use `VesperInquest.Core.Rng`. Architecture tests key off folder (blueprint §4).

**Q4. `TurnOrderRng` throws `TacticalLoopException`; `LcgRng` throws `DowntimeException`.**
Those exception types belong to Combat and Campaign. Rng may not depend on Combat or Campaign (blueprint §2.2, §3).
**Ruling (Stage 3R Rng Q4, EX-19, EX-20):** Keep the current exception types and messages. `TacticalLoopException` and `DowntimeException` live in Catalog contracts so Rng does not depend on Combat or Campaign. Do not replace them with a new Rng exception.

**Q5. `TurnOrderRng` does not implement `IRng` today.**
§2.2 says `TurnOrderRng : INamedRng`, and `INamedRng : IRng`.
**Assumption:** After the port, `TurnOrderRng` implements `INamedRng`. `RandInt` keeps the current guard and exception. Existing call sites keep using `D100` / `Die` / `RandInt` on the concrete type. No call site is rewritten to `IRng` in the Rng step.

**Q6. `INamedRng.Calls` on types that do not count today.**
`TurnOrderRng` and `LcgRng` have no `Calls` field. Persistence does not save those counts.
**Assumption:** Add observational counters that increment on successful draws. Do not persist them. Do not let them affect `State` or returned values.

**Q7. Catalog load side effects on current LCG facades.**
`TacticalLoop.LcgNext`, `CharGen.LcgNext`, `Bestiary.LcgNext`, and `Downtime.LcgNext` load catalogs when the argument is null, then ignore catalog constants and call `Lcg.LcgNext`.
**Assumption:** Those facades stay on Combat / Entities / Campaign and keep the load. Rng helpers are pure and require the caller to pass mask / mix values or a catalog reference already in hand.

**Q8. Who owns seed-mix functions.**
Blueprint §6.4 lists encounter seed mix as a Combat preserve (`TacticalLoop.cs:337-340`). The mix uses `Lcg.Fnv1a32`, which Rng owns.
**Assumption:** Rng owns the pure mix functions in §2.10. Combat / Campaign / Entities keep the call sites and the strings they pass in (`mapId`, `read_the_room` suffix, campaign id, faction).

**Q9. `DowntimeLcgRng.cs` versus type name `LcgRng`.**
§11.3 names the file `DowntimeLcgRng.cs`. §2.2 names the type `LcgRng`.
**Assumption:** File name follows §11.3. Public type name stays `LcgRng`.

**Q10. Persistence owns save keys; Rng owns stream values.**
§2.2 says Rng owns `shell.rng_state` / `rng_calls` and encounter `rng_state`. Persistence and Combat currently read and write those keys.
**Assumption:** Rng owns the in-memory fields and restore constructors. Persistence and Combat keep serialize / deserialize of the keys. Rng does not open save files.

**Q11. `ShellLcg` and `CountingRandom` are private nested types today.**
§2.2 makes them public sealed classes.
**Assumption:** Public Rng types are added. `GameShell` keeps private nested facades with the same names until Session step 9, so Session source stays compiling without a flag day.

**Q12. Rng reading Catalog `JsonElement` roots.**
`LcgRng`, chargen, downtime mix, and bestiary mix currently read `catalog.Root.GetProperty("lcg")`. Catalog's target public interface in §2.1 does not list typed LCG fields for those catalogs.
**Assumption:** During the port, Rng may read `modulus_mask`, `cycle_mix`, and `budget_mix` from the existing catalog `Root` / `Rules.Lcg` surface those constructors already use. Rng still does not load files.

---

## 11. Implementation checklist for the Rng extraction agent

1. Read this spec and blueprint §2.2, §6, §9 step 2, §11.3, §12 B08/B34/B38.
2. Create the §6.1 files. Keep every file ≤ 400 lines.
3. Move `Lcg`, `IRng`, and `RandomRng` without changing bodies.
4. Add stream types that match §2 and §5. Do not edit Combat / Session / Campaign / Entities files (Q1).
5. Leave `Dice` Rules methods untouched.
6. Do not change draw counts, exception codes, or save keys.
7. Run the C# suite and `--check-golden`. Do not run `--write-golden`.
8. Core must not reference Godot.

This document is the Stage 3 Rng deliverable. It changes no game code, tests, or data.

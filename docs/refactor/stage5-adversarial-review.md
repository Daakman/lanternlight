# Stage 5 — adversarial review of the Stage 4 safety net

Hostile mutation review of `refactor/stage4-combined` (`7cd4cde`, PR #55). Production code was mutated in place, suites were run, and every mutant was reverted. The branch ends with game code and data byte-identical to the start. Only this report and `tools/mutation/` are new.

**Repeat:** `python3 tools/mutation/run_mutants.py`  
Catalog: `tools/mutation/mutants-*.jsonl` (208 mutants, 16 per subsystem).  
Results: `tools/mutation/results.jsonl`.

Method: apply one unique string replacement; rebuild the C# harness (and the Playtester when that tree changed); run the subsystem name filter; on a filter pass, run the full 1392-test C# suite; for Hud, Input, and Renderer also rebuild Godot and run the matching headless suite. A mutant is **killed** if any executed suite fails. Survivors then received a full-suite confirmation.

Playtester `Program.cs` mutants were re-run after a forced Playtester rebuild. `HarnessSupport.PlaytesterDll()` returns an existing `bin/Debug` assembly and skips `EnsureBuilt`, so the first pass executed a stale Playtester.

## Verdict

**No subsystem PASSes.** PASS required every mutant killed or proved equivalent, and no blocking test-quality defect. Every subsystem has at least one non-equivalent survivor or a test that cannot fail.

| Subsystem | Mutants | Killed | Survived | Verdict |
|---|---|---|---|---|
| Catalog | 16 | 13 | 3 | FAIL |
| Rng | 16 | 11 | 5 | FAIL |
| Rules | 16 | 13 | 3 | FAIL |
| Grid | 16 | 14 | 2 | FAIL |
| Entities | 16 | 14 | 2 | FAIL |
| Combat | 16 | 8 | 8 | FAIL |
| Campaign | 16 | 11 | 5 | FAIL |
| Persistence | 16 | 13 | 3 | FAIL |
| Session | 16 | 14 | 2 | FAIL |
| Hud | 16 | 14 | 2 | FAIL |
| Input | 16 | 11 | 5 | FAIL |
| Renderer | 16 | 11 | 5 | FAIL |
| Harness | 16 | 12 | 4 | FAIL |
| **Total** | **208** | **159** | **49** | **FAIL** |

Kill rate 159/208 (76%). Equivalent survivors, proved after the run: `RNG-13` and `CBT-01` (`modulus_mask` is `4294967295`, so dropping `& mask` is a no-op on `uint`); `CAM-01` and `CAM-14` (`AssistCap * AssistBonusPer` already equals `AssistBonusMax`, and `AssistantsCounted` is computed on a separate line). Those four do not rescue a PASS: each of those subsystems still has other survivors.

## Whole-repo invariants

**Rules and combat run headless with deterministic seeded RNG.** The C# harness constructs `GameShell` and `TacticalLoop` with no Godot. Session pins the shell one-draw `Next(1, 101)` (seed 42 fourth draw `23`). Combat pins encounter mix, initiative order, and B09/B10 write-back. Campaign pins downtime two-draw d100 and cycle seed. Gaps: shell `ShellRng.RandInt` exclusive-max (`RNG-11`) and `CountingRandom.Skip` (`RNG-12`) survived the full suite; downtime `cycle_mix` (`RNG-14`, `CAM-08`) survived; Combat `BattleSerial` in the battle seed (`CBT-11`) survived.

**UI never leaks input to the map.** Godot Input tests do click Journal, combat chrome, sparks, and dialogue and assert walker/unit fingerprints. Gaps: `INP-14` / `REN-01` disable the B42 `TransitionVisible` guard and survive, because the source grep still sees the substring inside `if (false && _hud.TransitionVisible)` and the live click is also stopped by later battle guards. `INP-15` lets dialogue leak to the explore pick. `REN-08` makes `MapClickBlocked` always false. `HUD-14` outcome Stop was killed by the Godot Hud suite; C# Hud never clicks the map. CI runs the Input Godot suite and does **not** run the Hud or Renderer Stage 4 Godot suites.

## Mutant list

K = killed, S = survived. Bug-fix mutants are marked `*`.

**Catalog.** CAT-01 drop `iso_rooms` K; CAT-02 ordinal keys K; CAT-03 drop clone K; CAT-04 skip iso validate K; CAT-05* drop `starting_wounds` check K; CAT-06 case-fold `ById` K; CAT-07 skip difficulty lowercasing K; CAT-08 encounter map priority K; CAT-09 greeting replace ignore-case **S**; CAT-10 turn-order cache always written K; CAT-11 bind clears turn-order cache **S**; CAT-12* maps explicit path writes cache K; CAT-13 schema default 1 K; CAT-14 skip LCG multiplier check K; CAT-15 unordered case files **S**; CAT-16 swap load order K.

**Rng.** RNG-01 LCG subtract K; RNG-02 FNV order K; RNG-03 span off-by-one K; RNG-04 range `>> 31` K; RNG-05* unseeded `Random(0)` **S**; RNG-06 exclusive max K; RNG-07 advance before guard K; RNG-08 swap d100 draws K; RNG-09 drop ctor mask K; RNG-10 shell inclusive max K; RNG-11 `ShellRng` exclusive max **S**; RNG-12 Skip `Next(0,2)` **S**; RNG-13 drop mix mask **S** (equivalent); RNG-14 drop `cycle_mix` **S**; RNG-15 drop `budget_mix` K; RNG-16* shell two-draw d100 K.

**Rules.** RUL-01 ignore 01/100 K; RUL-02 dramatic `> 10` K; RUL-03 swap Dice d100 K; RUL-04 bonus `value/10` K; RUL-05 jam only on hit **S**; RUL-06 burst margin uses degrees K; RUL-07 skip minimum damage **S**; RUL-08* explode on max face K; RUL-09* survive fork xor K; RUL-10 survive `Max-2` K; RUL-11 drop Last Wick standing K; RUL-12* backlash soak K; RUL-13 LightlyWounded `<= 5` K; RUL-14 hit-location overshoot K; RUL-15 swap reliable/unreliable K; RUL-16* fallback body band **S**.

**Grid.** GRD-01 LoS endpoints K; GRD-02 units block LoS K; GRD-03 path key `(Cost,X,Y)` **S**; GRD-04 Bresenham `>=` K; GRD-05 flip occupy cover K; GRD-06 cover rank `<` K; GRD-07 cover ordinal `>` **S**; GRD-08 CanFight ignore Fighting K; GRD-09 gang `< reach` K; GRD-10 dead occupy K; GRD-11 swap projection K; GRD-12 slack `1.0` K; GRD-13 drop explore corner block K; GRD-14 drop walk queue K; GRD-15 room FNV offset K; GRD-16* explicit maps path writes cache K.

**Entities.** ENT-01* LightlyWounded `< 6` K; ENT-02 TakeDamage no wound min K; ENT-03 drop critical cap K; ENT-04 AssistCap 3 K; ENT-05 AssistBonusPer 5 K; ENT-06* legacy advance +5 K; ENT-07 play path +10 K; ENT-08* SpendSparks also sets wounds **S**; ENT-09 swarm drop +1 K; ENT-10 disperse wounds 1 K; ENT-11 broken `<` K; ENT-12 chargen seed without name K; ENT-13 characteristic seed xor K; ENT-14 consumable draws RNG K; ENT-15 MaxPartySize 5 K; ENT-16 low-health `<` **S**.

**Combat.** CBT-01 drop mix mask **S** (equivalent); CBT-02 initiative insertion order K; CBT-03 reroll `>=` **S**; CBT-04 flip faction tie-break K; CBT-05* Last Wick survives SyncPositions K; CBT-06 drop action RNG write-back K; CBT-07* use_power soak K; CBT-08 spend one fewer half action K; CBT-09 advance despite pending reaction **S**; CBT-10 Last Wick counts as living **S**; CBT-11 drop BattleSerial **S**; CBT-12* ExecuteBattle allows pending reaction **S**; CBT-13 click ignores Enabled K; CBT-14 reaction not spent K; CBT-15 AI low-health `<` **S**; CBT-16* battle Focus Power soak **S**.

**Campaign.** CAM-01 assist cap 3 **S** (equivalent today); CAM-02* pending encounter still lists choices K; CAM-03 show pending reroll choice K; CAM-04 reroll with 0 sparks K; CAM-05 never park reroll K; CAM-06* drop Apply Heat copy K; CAM-07 meter seed mask high bit **S**; CAM-08 drop cycle_mix **S**; CAM-09 downtime one-draw d100 K; CAM-10 skip unpaid heat K; CAM-11 requisition always grants K; CAM-12 completed scene still lists choices **S**; CAM-13 cycle seed xor K; CAM-14 drop AssistBonusMax **S** (equivalent today); CAM-15 wrong meter tag K; CAM-16 investigation target +10 K.

**Persistence.** PER-01 checksum uppercase K; PER-02 allow floats K; PER-03 skip payload checksum K; PER-04 skip v1 checksum K; PER-05 legacy rename overwrites current key **S**; PER-06 drop clip_ammo K; PER-07 drop wipe flag K; PER-08 Bren default false K; PER-09* `DateTime.Now` **S**; PER-10 skip first encounter deserialize **S**; PER-11* skip second deserialize K; PER-12 battle remap always Hub K; PER-13 ignore rng_state K; PER-14 migration overwrite K; PER-15 skip migration marker K; PER-16 slot checksum suffix K.

**Session.** SES-01* two-draw shell d100 K; SES-02 ForcedRoll sticky K; SES-03* reroll does not spend spark K; SES-04 assist cap 3 **S**; SES-05* Case() skips Heat copy K; SES-06 skip seal sync K; SES-07* Bren gate always open K; SES-08 wipe recover without flag **S**; SES-09 arrival revision frozen K; SES-10* wipe recover on Case leave K; SES-11 Hub without campaign K; SES-12 Battle without encounter K; SES-13 assist includes leader K; SES-14 ignore ForcedRoll K; SES-15 ignore ForcedTarget K; SES-16 spark cost 2 K.

**Hud.** HUD-01 text width coeff K; HUD-02 pips per row 7 K; HUD-03 pip origin K; HUD-04 null attackable falls back to roster **S**; HUD-05 low cover labelled Open K; HUD-06 hover join comma K; HUD-07 overlay 0.30 K; HUD-08* stance keeps catalog label K; HUD-09 show unavailable burst K; HUD-10 log cap 11 K; HUD-11 ammo 3 lines K; HUD-12 hover wrap K; HUD-13* location wrap WordSmart K; HUD-14 outcome Stop K; HUD-15 choice label without brackets **S**; HUD-16 status wrap K.

**Input.** INP-01 MinZoom K; INP-02 MaxZoom K; INP-03 pan ignores zoom K; INP-04 zoom clears follow K; INP-05 wheel 1.10 K; INP-06 follow exp -5 K; INP-07 keyboard 400 K; INP-08 left-drag K; INP-09 SetBoard allows 0 **S**; INP-10 ignore Enabled **S**; INP-11 snap 0.1 **S**; INP-12 wheel on release K; INP-13 MapClickBlocked false K; INP-14* combat intro click allowed **S**; INP-15 dialogue pick allowed **S**; INP-16 camera always on K.

**Renderer.** REN-01* combat intro click allowed **S**; REN-02* walk `delta * 5f` K; REN-03* Blood Loss → Bleeding K; REN-04* Shell adds use_power K; REN-05 AI guard 8 K; REN-06* Render calls RenderCase K; REN-07* always Enter the confrontation K; REN-08 MapClickBlocked false **S**; REN-09 pick skips camera inverse **S**; REN-10 explore intro click **S**; REN-11 Stunned → Stun K; REN-12 Jammed → Jam K; REN-13 overlay Stop while exploring K; REN-14 explore transition guard removed **S**; REN-15 Prone → Down K; REN-16 explore camera off K.

**Harness.** HAR-01 check-golden always ok **S**; HAR-02* check-golden honours `--seed` K (after rebuild); HAR-03 allow CR **S**; HAR-04 `--list` runs bodies K; HAR-05 empty filter exits 0 K; HAR-06* rename confrontation label K; HAR-07 Safehouse label K; HAR-08 fuzz seed +16 K; HAR-09* advance +5 K; HAR-10 ALL count +1 **S**; HAR-11 golden ok string K (after rebuild); HAR-12 check-golden one case K (after rebuild); HAR-13 zero match exits 0 K; HAR-14 pending prose K; HAR-15 mismatch returns 0 **S**; HAR-16 filter uppercases K.

## Survivors and diffs

Equivalent, not counted as gaps: RNG-13, CBT-01, CAM-01, CAM-14.

Non-equivalent survivors (production diff is `old` → `new` in the catalog):

| Id | Why the suite stayed green |
|---|---|
| CAT-09 | `default_greeting` token is lowercase `{npc}`; ignore-case replace is invisible on shipped data. |
| CAT-11 | INV-33 binds a temp dir, then reads `Catalog(null)`. Clearing `_cached` reloads the default catalog, still `low_health_percent` 25. |
| CAT-15 | INV-35 checks shipped cases validate; it never forces two failing files whose ordinal order matters. |
| RNG-05 | B34 test only asserts unseeded draws sit in 1..100. `Random(0)` also does that. |
| RNG-11 | INV-27 recomputes `Lcg.RangeInclusive` locally and never calls `ShellRng.RandInt`. |
| RNG-12 | INV-14 Skip oracle uses `new Random(42)` in the test, not `CountingRandom.Skip`. |
| RNG-14 / CAM-08 | Cycle tests pin a hardcoded rumour id from a test-local seed helper, or never change `cycle_mix`. |
| RUL-05 | INV-56 searches a seed with `D100() >= 96` and Marksmanship 99, so the jam roll also hits. A jam on a miss is untested. |
| RUL-07 | No attack fixture forces `oneRoll - oneSoak` below `MinimumDamage`. |
| RUL-16 | B40 test reads the live catalog chart, never the `IOException` fallback table. |
| GRD-03 | Shipped maps never need the `(Cost, Y, X)` tie-break; path tests accept the resulting route. |
| GRD-07 | Cover tests compare occupy vs neighbour with the same terrain id, so the ordinal third key never fires. |
| ENT-08 | B27 test checks sparks and conditions, not wounds. Setting `Wounds = Max(1, Wounds)` is invisible on a healthy sheet. |
| ENT-16 | No bestiary fixture sits exactly on `low_health_percent`. |
| CBT-03 | No initiative fixture produces an equal reroll. |
| CBT-09 | `AdvanceIfCurrentDown` is not called while `PendingReaction` is set. |
| CBT-10 | B11 tests check Alive flags, not `NextLivingIndex` skipping Last Wick. |
| CBT-11 | INV-24 pins stored `Seed == 42`, not `Seed + Chapter + BattleSerial`. |
| CBT-12 | INV-25 calls `EndTurn` / `UsePower` / `TryMoveTo`, each with its own guard. `ExecuteBattle` is untested. |
| CBT-15 | AI tests never sit on the low-health equality boundary. |
| CBT-16 | INV-34 asserts soak only `if (used)`. A failed Focus leaves the soak path unchecked. |
| CAM-07 | Meter tests use seed 42, whose high bit is already clear. |
| CAM-12 | Completed-scene tests also see an ending with zero choices, so dropping the `Completed` early return still yields `[]`. |
| PER-05 | Legacy rename tests do not present both the old key and the current key together. |
| PER-09 | Round-trip only regex-matches the timestamp format. On a UTC host `DateTime.Now` still matches. |
| PER-10 | First deserialize result is unused after the second deserialize (B36). Dropping the first stays green. |
| SES-04 | INV-13 sets `ForcedTarget = 33`, so assist cap never enters the target. |
| SES-08 | Wipe tests set `PendingWipeRecovery` before recovery; recovering without the flag is untested. |
| HUD-04 | INV-27 uses `EmptyBattle()` with an empty roster, so falling back to roster ids still marks nothing attackable. |
| HUD-15 | Choice-label tests do not assert the `  [requirement]` suffix. |
| INP-09 | Camera tests never call `SetBoard(0, …)`. |
| INP-10 | No test sends camera input while `Enabled` is false. |
| INP-11 | Follow tests wait long enough that snap 0.1 and 0.6 both finish. |
| INP-14 / REN-01 | B42 source grep matches the mutant substring; live click is also rejected by later battle guards. |
| INP-15 | Dialogue tests that skip when dialogue never opens. |
| REN-08 | Click-through tests assert HUD Stop, not `MapClickBlocked`. |
| REN-09 | Headless pick tests run at identity camera transform. |
| REN-10 / REN-14 | Explore intro tests do not click a tile while the transition is visible. |
| HAR-01 | INV-04 only runs `--check-golden` against the matching golden. |
| HAR-03 | Golden and transcript are already LF; the CR reject never fires. |
| HAR-10 | INV-08 accepts any source containing `TESTS PASSED` and `ALL {`. |
| HAR-15 | INV-04 never feeds a mismatched transcript, so returning 0 on mismatch is invisible. |

## Test-quality defects

Blocking defects (a rewrite can break behaviour while these stay green):

1. **Dead asserts.** `CombatRngWritebackTests.cs:132` `AssertEq(before, before)` leaves Combat-INV-11 unpinned. `CombatBattleSessionTests.cs:174` `AssertTrue(... \|\| true)`. Godot `InputHudClickThroughTests.cs:84` `\|\| true`. Godot `InputModalFocusTests.cs:278` `Eq(fingerprint, fingerprint)`. `HudClipModelTests.cs:45-47` visible-line tautology. `CatalogRefactorContractTests.cs:89` `Eq(ShellScreen.Title, ShellScreen.Title)`. `CampaignSettleEpilogueTests.cs:89-91` both branches return `snapshot.Corruption`.
2. **Soft branches.** `RulesWoundTests.cs` stun/fatal checks sit under `if (shot.CriticalInjuries…)`. `CombatBattleSessionTests.cs:225-234` soak asserts only when Focus succeeds. `RendererExploreTests.cs` skips unreachable-notice and dialogue blocks when the setup misses.
3. **Formula twins.** `HudClipModelTests.cs:62-92` recomputes overlay/chrome/outcome clamps and never calls `CombatHud2D.OverlayReserve`. Godot Hud does call it, and HUD-07 was killed only by that suite. Input camera tests recompute `1-exp(-6*delta)` and `ClampCamera(start + delta/zoom)`.
4. **Source greps as oracles.** `RendererSourceBugTests.cs` pins B42/B43/B44 by substring. `if (false && _hud.TransitionVisible) return;` still contains the searched text. Input architecture tests grep `IsoCamera2D.cs` literals. Harness INV-08 greps the ALL line. Harness INV-14 greps `unchecked(seed + 17 * i)`.
5. **Stale Playtester dll.** `HarnessSupport.PlaytesterDll()` returns the first existing debug assembly and never rebuilds. A Playtester behaviour change can leave Harness INV-04 green.
6. **Coverage by title.** Catalog/Rules coverage tests treat an INV id in a test name as coverage. `RulesPowersTests` cites INV-04 on a B04 power-path test.
7. **Cited but not asserted.** Rng-INV-27 never calls `ShellRng`. Combat-INV-11 never compares post-`end_turn` `RngState`. Session B14 test never reads `PendingWipeRecovery`. Persistence B36 double-deserialize is deferred and uncounted. Renderer-INV-32 `ShowExploreNotice` during arrival is uncited. Input-INV-36 `FocusSnapshot` has no test. Campaign-INV-56 never recuperates a Dead snapshot.
8. **Nondeterminism.** Combat fuzzer prints elapsed milliseconds and fails on a 120 s wall clock. Persistence B35 checks timestamp format only. Unseeded `RandomRng` (B34) is intentionally unenforced.
9. **Stage 6 surfaces.** Entities shell tests pin nested `GameShell` chargen adapters. Combat battle tests pin nested `BattleController`. Grid/Entities namespace pins fail if types move even with identical behaviour. Renderer architecture tests pin current scene script paths.
10. **CI gap.** `.github/workflows/ci.yml` runs the Input Godot suite and skips Hud and Renderer Stage 4 suites. Several Hud/Renderer mutants were killed only by those suites (HUD-07, HUD-13, REN-13, REN-16).

## Invariant spot-check

Five ids per subsystem, chosen from the Stage 3 specs. “Fails?” means a current test would fail if that invariant broke.

| Subsystem | Ids | Fails? |
|---|---|---|
| Catalog | INV-03, INV-14, INV-28, INV-30, INV-33 | INV-03/14/28/30 yes (CAT-16, CAT-06, CAT-14, CAT-10). INV-33 **no** (CAT-11 survived). |
| Rng | INV-02, INV-04, INV-08, INV-15, INV-27 | INV-02/04/08 yes. INV-15 **no** (RNG-05). INV-27 **no** (RNG-11). |
| Rules | INV-02, INV-05, INV-08, INV-56, INV-57 | INV-02/05/08/56 yes for the hit+jam seed. INV-56 miss+jam **no** (RUL-05). INV-57 minimum damage **no** (RUL-07). |
| Grid | INV-05, INV-13, INV-19, INV-20, INV-50 | INV-05/13/19/50 yes. INV-20 ordinal third key **no** (GRD-07). |
| Entities | INV-03, INV-06, INV-19, INV-40, INV-42 | INV-03/06/19/40 yes. INV-42 **no** (ENT-08). |
| Combat | INV-09, INV-10, INV-12, INV-24, INV-25 | INV-09/10/12 yes. INV-24 BattleSerial **no** (CBT-11). INV-25 ExecuteBattle **no** (CBT-12). |
| Campaign | INV-02, INV-08, INV-11, INV-27, INV-41 | INV-02/11/27/41 yes. INV-08 AssistBonus(3) stays 20 (CAM-01 equivalent today). |
| Persistence | INV-04, INV-05, INV-12, INV-29, INV-36 | All five yes on the mutants that touched them (PER-01/02/04/08/14). |
| Session | INV-09, INV-12, INV-13, INV-19, INV-21 | INV-09/12/19/21 yes. INV-13 **no** under ForcedTarget (SES-04). |
| Hud | INV-21, INV-27, INV-29, INV-45, INV-50 | INV-21/29/45 yes. INV-27 **no** on empty roster (HUD-04). INV-50 C# **no**, Godot yes. |
| Input | INV-11, INV-12, INV-21, INV-29, INV-32 | INV-11/21/29 yes. INV-12 **no** (INP-14). INV-32 **no** (INP-10). |
| Renderer | INV-14, INV-20, INV-23, INV-32, INV-44 | INV-20/23 yes. INV-14 **no** (REN-01). INV-32 uncovered. INV-44 source-only. |
| Harness | INV-03, INV-04, INV-05, INV-06, INV-21 | INV-03/05/06/21 yes. INV-04 mismatch path **no** (HAR-01, HAR-15); happy path yes after rebuild (HAR-02, HAR-12). |

## Required fixes

Do not treat Stage 4 coverage fractions as rewrite safety until these exist.

**Catalog.** Assert bind-then-reload with a mutated default `turn_order.json` so clearing `_cached` changes `low_health_percent`. Validate two broken case files whose ordinal order changes the first error. Replace `{npc}` with a mixed-case token in a fixture greeting.

**Rng.** Call live `GameShell` / `ShellRng` for INV-27, including an exclusive-max edge. Drive `CountingRandom.Skip` through a legacy save and a non-`Next(0,1)` skip. Pin downtime `cycle_mix` with a cycle other than the test-local helper. Make B34 compare two process starts or refuse a constant seed.

**Rules.** Jam a ranged miss (`roll >= threshold` and `roll > target`). Force soak above the damage roll and assert `MinimumDamage`. Load hit locations through the `IOException` fallback, not the live catalog.

**Grid.** Build two equal-cost paths that differ only by the `(Cost, Y, X)` heap key. Build two cover candidates equal on rank and Marksmanship modifier with different terrain ids.

**Entities.** Spend sparks on a 0-wound sheet and assert wounds stay 0. Place a swarm exactly on `low_health_percent`.

**Combat.** Assert `ExecuteBattle` rejects a pending reaction. Assert `NextLivingIndex` skips Last Wick. Start two battles and assert the second seed includes `BattleSerial`. Force an equal initiative reroll. Force Focus Power success and assert soak is skipped (B05). Force AI health equal to `LowHealthPercent`. Replace `AssertEq(before, before)` with a real `end_turn` RNG write-back assert. Delete `\|\| true`.

**Campaign.** Use a hub seed with the high bit set. Change `cycle_mix` in a copied catalog and assert the cycle roll moves. Complete a case on a non-ending scene and assert choices stay empty. Stop using `ForcedTarget` in the only assist-cap case test, or assert `AssistantsCounted`.

**Persistence.** Load a blob that contains both a legacy key and the current key. Freeze `SavedAtUtc` and assert UTC, not only the format. Count encounter deserializes or compare a side effect of the first parse (B36).

**Session.** Drive assist cap with a live roll and no `ForcedTarget`. Call wipe recovery with `PendingWipeRecovery` false and assert no heal.

**Hud.** Put a foe on `EmptyBattle().Roster` and assert null `attackableIds` still marks nothing. Assert `ChoiceButtonLabel` includes `  [requirement]`. Make C# overlay tests call `CombatHud2D.OverlayReserve`. Run the Hud Godot suite in CI.

**Input.** `SetBoard(0,0)` then clamp. Send wheel/pan while `Enabled` is false. End follow just inside 0.6. Click a battle tile during the intro through the same path a player uses, and assert the guard is what blocks it. Open dialogue, click the floor, assert the walker does not move. Run these in CI (already partly done).

**Renderer.** Same B42 live click, and stop treating a source substring as the pin. Click explore during the intro. Pick a tile after pan/zoom, not only at identity. Assert `MapClickBlocked` by clicking, not by reading the flag. Cover `ShowExploreNotice` during arrival (INV-32). Run the Renderer Godot suite in CI.

**Harness.** Rebuild the Playtester before `dotnet exec`. Make `--check-golden` fail on a one-byte golden mismatch and on CR. Assert the unfiltered `ALL {n} TESTS PASSED` line from a real run, not a source grep. Keep `--seed 99` ignored by `--check-golden`.

Until those tests exist, a Stage 6 rewrite can change assist caps, downtime seed mix, jam-on-miss, minimum damage, battle seed serial, pending-reaction orchestration, save UTC stamps, HUD choice labels, camera enable, dialogue click-through, and golden mismatch handling, and the Stage 4 net will stay green.

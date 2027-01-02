# Decisions Log

Record every locked decision here, newest first. Format: date — decision — why.

## 2027-01-01 — Wipe recovery no longer revives the Dead
- **Only downed fighters get back up.** `RecoverWipedRetinue` skips any
  member whose snapshot is Dead (`CriticalDamage >= MaxCriticalDamage`):
  no wound floor, no critical-damage cap, no damage-over-time clearing.
  Downed fighters still recover at 1 wound, keep critical damage capped
  at `MaxCriticalDamage - 1`, and lose damage-over-time conditions.
  This covers deaths in the wipe battle and deaths from earlier
  battles alike.
- **Recovery never burns a Lantern-Spark.** A Dead fighter who has
  not yet been offered or declined a choice is left for the existing
  `OfferSparksSurvival` / `ResolveSparksChoice` flow, the same as a
  death in a battle the retinue survives. A declined death, and a
  fighter with no Lantern-Sparks, gets no second chance.
- **Total loss is unchanged apart from the above.** If every fighter
  is Dead, recovery patches no one up; the pending Lantern-Spark
  choice (if any) is the only way back, and with none available the
  retinue still cannot take the grid.

## 2027-01-01 — Pass 2 look-and-feel: exit plates, arrival text, progression names
- **Exit plates never overlap or clip.** `IsoLabelLayout.PlaceExitPlate`
  sweeps a clamped offset grid after the usual candidates fail instead
  of returning an obstructed plate, and `ExplorationBoard2D` now passes
  previously placed plates (and token labels for the hover plate) as
  avoid rects. The exploration camera focuses instantly on render so
  label rects do not drift between capture and the pixel check.
- **Arrival text shows once per scene/room.** On arrival the case
  scene's prose (or the Safe House place description) appears in the
  click-through notice banner, dismissable with its Dismiss button or
  Escape; the panel stays mouse-ignoring so board input passes
  through. No new lore is written — the text comes from existing
  case/room data.
- **Progression uses chargen display names.** One shared
  `GameShell.CharacteristicDisplayName` (e.g. "Presence (PRS)") serves
  chargen and the Spend Experience screen; the golden transcript was
  regenerated for those 16 characteristic-name lines only.

## 2027-01-01 — Wound Severity track replaces the critical-injury tables (combat-tables Pass 3)
- **One cumulative track, no 240-entry table.** `data/criticals.json`
  now holds `wound_severity_bands` (1–3 Staggered, 4–6 Maimed, 7–9
  Critical, 10+ Slain), `location_effects` keyed by location only, and
  `damage_type_riders`. Overflow past 0 wounds still accumulates in
  `CriticalDamage` / `critical_damage` capped at
  `data/combat.json` `critical_damage.max` (10), so combatant,
  downtime, and save wiring is unchanged. Only Slain has
  `instant_death`; filling the pool still kills, and
  `critical_survive` still saves at the cap minus 1.
- **Location-only effects.** Head: stun scaling 1/2/3 rounds with
  fatigue 0/1/2. Arms: fatigue, then a disabled limb. Body: bleeding,
  with heavier fatigue at higher bands. Legs: fatigue, then prone,
  then a disabled limb. Effects apply through the condition system
  (`stunned`, `bleeding`, `prone`, `fatigued`), recording disabled
  limbs as before.
- **At most one rider per damage type.** `damage_type_riders`:
  energy → `burning`, rending → `bleeding`, explosive → `concussed`,
  impact → none. `concussed` is a new condition in
  `data/conditions.json` (1 round, decrement, −10, can act/move/
  defend) and in `data/turn_order.json` (`attack_modifier` −10).
- **Player text shows the band.** Battle log lines name the band label
  (Staggered / Maimed / Critical / Slain), the location effect, and
  the rider, with no odds or numbers. Results carry `band`,
  `band_label`, and `rider` alongside `severity`.
- **Legacy saves migrate.** Encounter payloads with old
  `critical_injuries` entries (severity only, no band/rider) are
  re-derived onto the track on load; party snapshots with
  `critical_damage` past the cap clamp to the cap. Wipe recovery is
  unchanged: a retinue member downed in a wipe gets back up at 1
  wound (critical damage capped at max − 1); members already Dead
  before the battle who sat it out stay Dead. The golden transcript
  is deliberately not regenerated yet.

## 2027-01-01 — Volley and Sweep replace semi/full bursts (combat-tables Pass 2)
- **Extra hits now scale with margin, not degrees of success.**
  `data/combat.json` `firing_modes` uses `margin_per_extra_hit`
  (target minus roll on a hit) instead of `dos_per_extra_hit`, which is
  removed from the data and from `FiringModeRules` /
  `TacticalLoopAttack`. Single Shot: +0, no extra hits. **Volley**
  (`semi_burst`): +5, one extra hit per full 20 margin. **Sweep**
  (`full_burst`): +0, one extra hit per full 15 margin. Both cap at
  min(mode RoF, rounds spent); ammo costs (`rof.semi` / `rof.full`,
  `SpendAmmo`) are unchanged, as are jam thresholds (96 / 94).
- **Volley hits only the primary target** (burst location progression
  as before). **Sweep hit #1 hits the primary target**; extra hits
  round-robin across living hostiles adjacent to the primary target
  (Chebyshev distance 1, same faction, ordered by unit id), then the
  primary target while still alive — all extra hits land on the
  primary when no hostiles are adjacent, and spill continues onto
  adjacents once the primary is downed. Secondary hits roll their own
  d10 location and run the same armour/damage/wounds/critical
  pipeline; every hit is recorded in `HitTargetIds`, per-hit
  `HitDetail.TargetId`, and the combat log, and encounter status is
  refreshed after the Sweep.
- **Player-facing labels are Volley and Sweep** (BattleController
  actions and log, Game2D suites) with no numeric odds or margins in
  player text. Internal ids `semi_burst` / `full_burst` and RoF keys
  `semi` / `full` are unchanged. Critical-damage tables (Pass 3) are
  unchanged, and the golden transcript is deliberately not regenerated
  yet.

## 2027-01-01 — Hit locations use a separate d10 die (combat-tables Pass 1)
- **Hit location no longer reverses the attack roll's digits.** On a hit
  that is not evaded by a reaction, `TacticalLoopAttack` rolls a separate
  d10 location die from the encounter's seeded `TurnOrderRng` stream,
  immediately before hit-location resolution and damage, and looks it up
  in the `data/combat.json` `hit_locations` chart: 1 head, 2 right arm,
  3 left arm, 4–6 body, 7–8 right leg, 9–10 left leg. `ReverseD100Digits`
  is deleted. `GameData` validates the chart covers 1..10 contiguously
  with all six locations, and the `TacticalLoop` fallback bands use the
  same d10 ranges.
- **Aimed attacks shift one step.** When `aimUsed > 0`, the rolled
  location moves one step along the ordered chart
  (head, right arm, left arm, body, right leg, left leg) toward the
  chosen location, defaulting to the head when no explicit location is
  given — including aimed-shot talents such as `lantern_gap`
  (`ranged_called_shot_bonus`). No overshoot past the chosen location.
  Burst/full-auto (Pass 2) and critical-damage tables (Pass 3) are
  unchanged. The golden transcript is deliberately not regenerated yet;
  it will be refreshed after all combat-table passes.

## 2026-12-31 — Internal rename pass 3: characteristic ids and old C# identifiers
- **Characteristic ids `ws` / `bs` / `fel` become `mel` / `mrk` / `prs`** in
  all data files, core, Godot UI, playtester, and tests. Player-facing names
  (Melee, Marksmanship, Presence) and abbreviations (MEL, MRK, PRS) were
  already in use; only the ids changed. Derived keys follow the new ids
  (`mel_bonus`, `*_mrk_modifier`, `expected_mrk`, and so on).
- **Old C# identifiers follow the new wording:** `Fate*` → `Sparks*`
  (`data/fate.json` → `data/sparks.json`), `Insanity*` → `Fracture*`
  (`data/insanity.json` → `data/fracture.json`), `CellParty` →
  `RetinueParty`, `CellState` → `InvestigationState`, and tactical
  `Ws`/`Bs` members become `Melee`/`Marksmanship`. Tactical grid squares
  keep their own naming — only the party sense is renamed.
- **Old saves keep loading:** `SaveLoad.RenameLegacyKeys` now also maps
  `ws`/`bs`/`fel` and the renamed serialized keys (`ws_bonus`,
  `*_bs_modifier`, `fate_declined`, `pending_fate_member`, `insanity_*`)
  recursively, after checksum verification. `MemberSnapshot.FromDict`
  normalizes characteristic ids directly, and the tactical `FromJson`
  readers fall back to `ws`/`bs`/`ws_bonus`/`total_bs_modifier` for saved
  `encounter_json` state. Saves serialize plain JSON dictionaries only —
  no .NET type or assembly names — so no type-name migration is needed.
  The only player-facing change is the raw id shown by `Pretty(id)` in the
  progression screen (`Fel` → `Prs`); the golden transcript was regenerated
  for that alone.

## 2026-12-31 — Internal rename pass 2: environment variables become VESPER_
- **Environment variables take the `VESPER_` prefix** (same suffix as before) in the C# playtester and Godot real-input suite, the PowerShell and shell runners, CI, and the real-input playtest doc. The pre-rename prefix stays as a fallback: `VesperEnvironment` in the shared `FuzzSupport.cs` reads the `VESPER_` name first and, when it is unset or empty, the legacy prefix, and the runners do the same, so existing scripts and CI settings keep working.
- **Forbidden-term scan tightened:** the old prefix is now allowed only on the single fallback-prefix declaration in `VesperEnvironment`; every other occurrence in scanned files is flagged.

## 2026-12-31 — Internal rename: previous identifiers become VesperInquest
- **Namespaces, projects, folders, assemblies, and references** move to `VesperInquest.*` (solution, `VesperInquest.Core`, `VesperInquest.Playtester`, `VesperInquest.Tests`, and the Godot project/assembly). The legacy-prefixed environment variables, characteristic ids, and class names stay for the next pass. The display name `config/name="Vesper Inquest"` is unchanged.
- **Saves stay findable:** Godot derives `OS.GetUserDataDir()` from `application/config/name`, not from `project/assembly_name`, so renaming the assembly does not move the user-data directory. Saves already under the `Vesper Inquest` directory remain where the front ends look, and no second migration is needed. `LegacySaveDirectoryMigration.LegacyProjectDirectoryName` keeps its pre-rename value so saves from before the display-name rename are still copied once.

## 2026-12-31 — QA follow-up: retinue wording, forbidden-term scan, launcher rename
- **Requisition refusal** says "this case" during a case and "this downtime" during downtime, matching the per-period attempt limit.
- **Party-sense ids become retinue ids** in data and parity fixtures (scene, ending, epilogue, choice, encounter, and flag ids). `SaveLoad` migrates exact old id values and keys on load, and the case/campaign progress importers normalize them directly, so old saves keep resolving. Room uses and one technical loot tag stay, allowlisted narrowly in the forbidden-terms test.
- **Forbidden-term scan** now covers `CLAUDE.md`, `godot/project.godot`, and all `godot/**/*.cs` (excluding `bin/`, `obj/`, `.godot/`), and flags the shorthand token for the other franchise (case-insensitive, underscore/hyphen-joined, but not longer unrelated numbers). The party word is scanned only in player-facing data and docs, where the party sense is forbidden.
- **Launcher** is `Launch Vesper Inquest.bat`; the old launcher name is no longer allowlisted. `godot/project.godot` keeps only the retained assembly name, never the old game title in `config/name`.

## 2026-12-31 — Preserve saves across the project rename
- **One-time save-directory migration:** after the project rename changed the name the engine uses to derive the user-data directory, both Godot front ends call `LegacySaveDirectoryMigration.Migrate(OS.GetUserDataDir())` before constructing `GameShell`. The core copies `*.json` files from the sibling previous project saves directory into the current saves directory, never overwriting an existing file and never modifying the originals.
- **Once only:** a marker file in the current user-data directory records completion, so a deleted save is not resurrected. The marker has no `.json` extension and does not live in the saves directory, so `SaveLoad.ListSlots` never treats it as a slot. Copy or I/O failures leave no marker and retry on the next launch; a missing previous directory is a no-op.

## 2026-12-30 — QA round 2: sustained powers, Focus hotbar, and final death choices
- **Sustained power effects** are rebuilt from `sustained_powers` on battle start and on load. Marks are cleared before the bonus is applied, so a load cannot stack or skip the bonus.
- **Drop** ends a sustained power and removes its effects. A downed or incapacitated caster loses every sustained power.
- **Game2D combat** shows Focus Power when the active fighter knows a power. The picker and a target click cast it.
- **Accepting a death** is saved and stays final after load. A pending death prompt is also saved and returns after load.
- **Borrowed Face** stays self-only even though it is opposed.
- **Requisition** allows one attempt per item per case. Leaving and re-entering the Safe House does not reset it.
- **Layout:** the Game2D body minimum width stays 320. Loadout keeps its pinned return button. Requisition keeps its return button in the scrolling body, which is what stopped the footer covering the last request.

## 2026-12-30 — QA round 1: wipe Sparks, power targets, and Last Wick
- **A wipe never spends Lantern-Sparks.** Free wipe recovery stands. A Spark is spent only when the player chooses to burn one.
- **A death with a Spark** prompts Burn or Accept in Game2D, the text Shell, and the playtester. Burning spends one Spark and returns the fighter at 1 wound with critical damage capped. Declining leaves them Dead. Zero Sparks gives no prompt.
- **Combat powers** target from data: opposed or damaging powers need a foe; self-only powers need the channeler; other powers need a living ally. Opposed powers apply their effect only if the target fails the opposed test. Sustained armour and veil bonuses apply while the power is sustained.
- **Last Wick** leaves the fighter standing at 0 wounds until the round ends, then they drop.
- **Requisition** allows one attempt per item per Safe House visit and only from the requisition picker.
- **Shell.tscn** remains a supported secondary front end, so its Safe House lists Learn, Focus, and Follow lead.

## 2026-12-30 — Combat powers, requisition picker, and talent hooks
- **Combat Focus Power** lists each known power. The player chooses the power and a living foe.
- **Safe House requisition** opens one picker of unowned stores. The chosen item's availability is rolled.
- **Twin Steel** adds a melee attack bonus. **Leave the Line** allows a second dodge after a failed dodge, once per round. **Unflinching Watch** penalizes incoming ranged attacks. **Read the Room** rerolls Initiative on a separate die and keeps the better roll, so the encounter attack stream stays intact. **Moving Mark** applies only after the defender has moved this round. **Roof Landing** adds an Athletics bonus. **Refuse the Warrant** allows a Toughness test to stay at the critical cap minus 1. **Whisper Network** adds a Wits bonus when following a rumour lead.
- **Situational talent text** matches the tests the code applies. Dock Sense, Sharp Watch, Quiet Bargain, Lanternate Standing, Unlit Seam, and Moving Mark no longer promise a narrower scene than the engine checks.

## 2026-12-30 — Unconnected systems wired into play
- **Skill tests** add the trained bonus from `data/skills.json` when a skill is trained at +0, and apply the untrained penalty when the skill is not owned.
- **Gear `skill_bonuses`** and starting talent skill bonuses add to the matching tests. Purchased talent skill bonuses stay on the snapshot so they are not counted twice.
- **Wick Reflex** adds +3 Initiative, matching `data/talents.json`. Snap Draw adds +2.
- **Wick-Listener powers** can be learned and focused in exploration and combat. Hollow Backlash entries apply stun and fatigue to the channeler.
- **Requisition** rolls Sway against availability and, on success, adds the item to inventory and gear.
- **Prepared downtime bonuses** apply to the next matching skill test and are then spent. Rumour leads can be followed during a case.
- **Cases** copy retinue Heat and apply the Heat band modifiers from `data/investigation.json`.
- **Burning a Lantern-Spark** survives death or a wipe, spends `sparks_max`, and leaves the acolyte at 1 wound.
- **Loading a save** unequips unowned gear, strips that gear from a live combatant, and does not grant the default starter kit on a later load.

## 2026-12-30 — Dialogue rerolls, session reset, and battle carry-over
- **A failed dialogue skill check** offers the Lantern-Spark reroll inside the conversation. Picking another choice declines the pending reroll first, then handles a spawned encounter or case ending before the next choice runs.
- **A rejected case choice** is validated before any d100 roll. Forced rolls and the RNG stay unchanged.
- **New Campaign and Load** clear dialogue, introduced members, paused scene, and battle session fields.
- **Chargen** records one characteristic roll seed on the draft and uses it for both the preview and the committed recruit.
- **A depleted consumable** leaves Gear. Loadout hides items with 0 uses and defaults missing uses from the item spec only while the item is owned.
- **Fatigue and conditions** carry between the party snapshot and the battle combatant. Weapon and armour swaps are refused during a battle.
- **Armour** can be equipped only when the member owns it.
- **Assign all downtime** skips members who already have an assignment and reports whether every assignment succeeded.
- **Condition durations** carry between the snapshot and the combatant in both directions.
- **A save** that equips armour or a weapon not in that member's inventory or gear unequips the item, leaves it out of inventory, and names the character and item.
- **A pending reroll** shows the failure once and does not report Discretion as already changed. The dialogue notice banner hides only while that reroll is pending.

## 2026-12-30 — Weapon damage keeps the dice count
- **Battle spawn** reads the full `NdS+B` expression, including the dice count. A `2d10+2` weapon rolls two d10s and adds 2.
- **Why:** dropping the count treated `2d10+2` as `1d10+2`, which understated several bestiary weapons.

## 2026-12-30 — Combat validation, targeting, downed engagement, melee controllers
- **Rejected tactical actions** validate every precondition, including path and MP, before spending Half Actions or writing an `ok` log line. A rejected action leaves actions, ammo, RNG, log, and reactions unchanged.
- **Opportunity attacks** resolve only after the move itself is legal.
- **Attacks and powers** cannot target the attacker's own faction. A pending tile attack on an ally is refused.
- **Downed units** still occupy their tile, but they do not engage, grant gang-up, or trigger opportunity attacks.
- **The mover's own tile** is not a reachable destination.
- **Melee controllers** close on the nearest reachable foe and attack when adjacent. Ranged hold-and-suppress behaviour is unchanged.
- **Melee damage** still uses the weapon expression only. LoopCombatant has no Strength, so a Strength bonus is left as a later design decision.
- **Reachable tiles** exclude the mover's own tile in `TacticalGrid.ReachableTiles`.
- **Healing a downed combatant** above 0 wounds clears `downed`, restores `Alive`, and sets board `Fighting`.
- **Charge** may target a downed foe, matching attacks, bursts, and powers. Dead targets stay refused.
- **Mid-fight consumable heals** sync the combatant's current wounds onto the party snapshot first, so a kit adds its listed amount and a downed unit returns at that healed total, not max wounds.
- **Dead** stays sticky. Refreshing life never clears an explicit Dead flag.
- **A jammed AI rifle** clears the jam before it tries to fire.
- **Clear Jam** with no Half Actions left reports that no actions remain, and Game2D keeps the disabled button visible.
- **Heal consumables** refuse a Dead unit with `cannot heal the dead` and a unit already at max wounds with `already at full wounds`. The item is kept.
- **Battle end, leave, and save** copy critical damage and Dead onto the party snapshot. Nonlethal critical damage now persists after a fight. A later batch handles other injury carry-over.
- **A heal item at full wounds** may still be used when it clears a condition the unit has, such as bleeding.
- **Non-heal consumables** are not refused on a Dead unit with `cannot heal the dead`.
- **Player combatants** start a fight with the snapshot's critical damage and Dead state, so nonlethal crit carries into the next battle and a save during that fight writes the same total back.
- **In-battle consumables** check and clear conditions on the combatant, then keep the snapshot in sync. Field Dressing can treat combatant bleeding at full wounds.
- **A wiped retinue:** when every member who fought a battle ends it downed or dead, each of those members gets back up to at least 1 wound. Recovery never lowers wounds already restored after the fight. They keep their existing critical damage, capped at MaxCriticalDamage - 1 so they are alive. Members who were already Dead before that battle, and sat it out, stay Dead. Deaths in a battle the retinue survives stay permanent. This applies to campaign encounters and hub skirmishes alike.
- **Wipe recovery** also clears conditions that deal damage each round, such as bleeding and burning. Non-damaging conditions, including stun, prone, and fatigue, stay. A damage condition carried in from before the battle cannot deal damage on that combatant's first turn, so a 1-wound unit still gets its first action. A damage condition applied mid-battle ticks on the unit's next turn. Older mid-battle saves that lack the carried-condition mark do not get an extra skip.
- **A refused consumable** decides refuse or allow before changing wounds, conditions, uses, or inventory.
- **Safe House entry and wipe recovery** clear a stale LastError so the recovery message is not paired with an old retry refusal.

## 2026-12-30 — Defeat screen notice, opaque Confrontation panel
- **A pending confrontation** hides the notice strip so the defeat line is not repeated under the header.
- **The Confrontation window** uses an opaque panel, and the tile-hover readout stays hidden while that window is up.

## 2026-12-30 — Dismissed outcomes, token-safe exit plates, wipe window
- **Closing the outcome drawer** does not repeat that outcome in the notice strip.
- **Exit plates** avoid token bodies and name labels, including after a lift above the open drawer.
- **A pending confrontation** hides the outcome drawer so the Confrontation window and its button stay clear.

## 2026-12-30 — Outcome drawer height, exit plates, and QA follow-ups
- **Outcome drawer** is 192 px again so a normal outcome is readable without scrolling. Exit plates lift above the open drawer.
- **Notice strip** wraps, does not repeat the drawer text, and clears when the drawer closes.
- **Wiped confrontation button** reads `Retinue down: recover at the Safe House`.
- **Reload** checks for a magazine before spending actions. **Semi-burst and full-burst** reject unknown or dead targets with no state change.
- **Bren duty toggle** sits at the top of the Downtime station panel.

## 2026-12-30 — Fuzz-found shell and battle guards
- **Case choices** require the Case screen. A null or empty choice ID, an unknown NPC, and dialogue or travel from Hub, Loadout, or Battle are rejected through `LastError`.
- **Attack** rejects an explicit unknown or dead target instead of falling back to the nearest living foe. Auto-fight picks a new living foe for a second shot when the first target falls.
- **Unknown consumables and armour** fail with `unknown gear` / `unknown armour` instead of throwing.
- **Reload** stays visible but disabled when the current weapon has no magazine.
- **Roster and board target clicks** select the foe and attack only when the Attack action is enabled.

## 2026-12-30 — Game2D QA: stay-behind Bren, wipe recovery, labels, tags, stretch
- **Stay-behind Bren** is drawn on the Safe House board with the rest of the retinue so the player can see he remained there.
- **A wiped retinue** cannot enter the pending confrontation. The enter control is disabled and labelled `Return to the Safe House to recover`. Game2D shows `LastMessage` the same way it shows `LastError`.
- **Exit plates** sit higher above south-wall tiles, and the outcome drawer sits higher, so a two-line Pier Nine travel label stays readable while the drawer is open.
- **Companion exploration tags** use a short name such as `Bren`, never a lone roster index.
- **Safe House spawn slots** sit off the door column, and the leave plate is placed so it does not intersect any token callsign or name sub-label.
- **Godot stretch** uses `canvas_items` with aspect `keep` from the 1280×720 base so the UI scales up at 1920×1080. Headless and visual runs keep stretch on. The real-input harness maps viewport points through the viewport final transform, so clicks land at both resolutions.

## 2026-12-30 — Split Game2D and TacticalLoop; one shell transition guard
- **`TacticalLoop` is a partial class** split by job: types in `TacticalLoopTypes.cs`, catalog/start/serialize in `TacticalLoop.cs`, hit locations/wounds/criticals in `TacticalLoopCombat.cs`, turn begin/advance in `TacticalLoopTurns.cs`, attack resolution in `TacticalLoopAttack.cs`, reactions in `TacticalLoopReactions.cs`, actions/movement in `TacticalLoopActions.cs`, and AI in `TacticalLoopAi.cs`. Public method names and seeded outcomes stay the same.
- **`Game2D` is a partial class** split into lifecycle/`Render` (`Game2D.cs`), combat input and battle transitions (`Game2DCombat.cs`), exploration input and HUD (`Game2DExploration.cs`), overlay screens (`Game2DScreens.cs`), and widgets (`Game2DWidgets.cs`).
- **`ShellTransitions` is the only screen/phase gate.** `GameShell.Screen` writes call `ShellTransitions.Require`. Case requires an active case; Hub requires a campaign; Battle requires an encounter; downtime resolve requires phase `downtime`. Changing Bren's duty between cases stays on the Safe House. After a mid-case wipe, Hub remains legal so the retinue can be patched and the pending encounter retried.
- **Why:** the two largest files were hard to change safely, and scattered screen writes caused a Case screen with no active case and a wiped retinue stuck because downtime could not resolve mid-case.

## 2026-12-29 — Python prototype retired
- **The Python prototype is removed:** `prototype/` and its tests, the Python lint config (`pyproject.toml`, `uv.lock`), the Python CI jobs, the Python/C# differential parity job, and the Python golden-transcript script (`tests/check_golden_transcript.py`, `tests/run_differential.py`) are deleted. The C# Core is the only rules engine.
- **The protections that still matter stay in C#:** the golden transcript check is now a Playtester mode (`--check-golden` / `--write-golden`), and the differential dump is pinned by the "differential dump is stable json" C# test. The `tests/*parity_fixtures.json` files stay as expected values for the C# tests.
- **The prototype is preserved** in git history at the tag `python-prototype-final`.
- **This supersedes Owner Decision D2** (Python remains in CI, 2026-12-24).

## 2026-12-28 — Exit tiles on walls open as doorways; outcome drawer passes clicks to the board
- **Layout rule: opening a wall tile for an authored exit.** Exit hotspots (e.g. Pier Nine's side doors at (2,9) and (12,9)) may sit on a perimeter wall tile. `IsoRoomCatalog.OpenExitTiles` flips such tiles to `open` after hotspots are read, so the exit is drawable and can be approached. The door prop on the tile still makes it low cover, so exits are reached by adjacency, not walked onto. No data change: every other room's exits were already on open tiles.
- **Outcome drawer:** clicks on the text area of the "What unfolded" drawer reach the board beneath it, so covered exits remain usable. The drawer's buttons and scrolling keep working, and opening a choice popup closes the drawer.
- **Why:** Pier Nine's exits were on wall tiles away from the bottom-centre doorway, so their labels were not drawn, and at 1280x720 the drawer covered the Cinder Warehouse exit and blocked clicks on it.

## 2026-12-30 — NPC token colours and the duplicate ash-broker name
- **Every NPC gets a distinct, stable body colour** from `IsoRoomCatalog.NpcBodyColor(id, name)`, keyed by id *and* name so the duplicated ids (`watch`, `clerk`, `broker`) still differ per person; unknown NPCs fall back to a deterministic hash into a palette that avoids the retinue green (`RetinueBodyColorHex`). `ExplorationToken2D` draws the NPC trim as the body colour lightened toward white. `NpcTokenColorTests` pins the palette against `data/iso_rooms.json`: unique names, pairwise-distinct colours, none equal to retinue green, luminance above the dark-floor threshold.
- **The vault's unnamed "Ash broker" is now "Broker Vell"**, resolving the duplicate ash-broker with Broker Sallow (the same trade and the same second book). Renamed in `data/cases/lantern_vault.json` (`dialogue_npc`), `data/shell_content.json` (greeting key), `data/iso_rooms.json` (NPC name), and the C# tests; the golden transcript was regenerated for this deliberate player-facing change (name-only diff).
- **Why:** all NPCs shared one brown token colour, and two NPCs presented as the same ash-broker role.

## 2026-12-28 — Every named NPC opens a dialogue menu; four menus added
- **All named NPCs in `data/iso_rooms.json` open a `Question <npc>` dialogue menu when clicked.** The existing related investigation choices move into that NPC's dialogue via `"dialogue_npc"` (Harbour watch: `bribe_watch`; Clerk Holm: `intimidate_clerk`; Broker Sallow: `question_broker`; Broker Vell: `press_broker`), each with a per-NPC greeting in `data/shell_content.json` and one no-effect flavor question that resolves and disappears. No clue, flag, or outcome changed; `question_broker` keeps its `infiltrated` gate inside Broker Sallow's menu, so at scene start his menu is flavor only.
- **Why:** probing the board showed those four NPCs (none marked ambient) opened no menu, and the tally-office hotspot was already labelled "Question Clerk Holm". `NpcDialogueMenuTests` now mirrors `Game2D.ActionsForPick` over every bound room so a data change that strands an NPC fails the suite instead of the board.

## 2026-12-26 — Live playtest: omen lock, Bren duty, exploration walk, object interactions
- **Wounds, Lantern-Sparks, and omen** roll once per character-creation session and then lock. A new campaign resets the lock. Characteristic rolls keep their existing repeat/single-reroll behaviour.
- **Acolyte Bren** appears once in the Magister's Study. Magister Ivelle explains that he may stay at the Safe House. Clicking Bren opens come-with-you / stay-behind. Leaving the study or Safe House waits until that choice is made.
- **Game2D exploration** is click-to-walk. Interactions fire only when the walker is adjacent. A distant click walks to an adjacent tile first.
- **Gold interaction tiles** are gone. Choices bind to NPCs, props, and doors. The exploration sidebar stays hidden until a conversation or station opens.
- **People** stand on a visible tile footing. Hovering a person keeps the circle and tooltip and does not highlight the tile behind them.

## 2026-12-25 — Save load rejects corrupt checksums, wraparound integers, and trailing slot newlines
- **v1 checksums** are verified against the stored payload before migration. A present checksum that does not match is `checksum_mismatch`. Schema 0 files still mint a fresh checksum during migration. A stored `migrated_from` key cannot skip that check; only an in-memory v0 hop may.
- **SaveSlot** writes the checksum of the exact payload it serializes, including after party canonicalization drops unknown fields.
- **Integer fields** reject values outside 32-bit range instead of wrapping. Booleans and numeric strings are not coerced to integers.
- **Encounter `rng_state`** must be in `0..4294967295`. Combat-log numbers outside 32-bit range fail load.
- **`current_case_id`** must be a string or null.
- **Slot names** use `\z` so a trailing newline is invalid.

## 2026-12-24 — Game2D combat intro is keyed to each battle instance
- **Combat intro confirmation** is keyed to the map id plus a battle serial. Leaving tactical battle clears the key so a later fight on the same map shows the intro again. Killing a hostile mid-battle does not reopen it.

## 2026-12-24 — Game2D combat intro stays dismissed for the encounter
- **Combat intro confirmation** is keyed to the map id. Remaining-enemy objective text no longer reopens `Enter the confrontation` after the first hostile falls.

## 2026-12-24 — Game2D hotspot diamonds beat neighbouring retinue silhouettes
- **Exploration picking** resolves a click inside a hotspot, NPC, or exit floor diamond before oversized neighbouring actor hitboxes. A retinue token standing beside the Safe House Downtime board can no longer steal that click.

## 2026-12-24 — Game2D map picking uses viewport event coordinates
- **Exploration and tactical picking** convert `InputEventMouse` viewport positions through the canvas transform. Hover and clicks follow the event even when the OS cursor has not moved, which is required for real-input automation and matches a live pointer in play.

## 2026-12-24 — Game2D exploration menu stays on-screen
- **Exploration Menu** closes after Safe House, Leave, Save, Loadout, Spend Experience, and Return to Title.
- **Menu panel height** grows with its button count so `Return to Title` and `Close` stay inside a 1280×720 viewport.

## 2026-12-24 — Game2D real-input playtest harness
- **`Game2DRealInputSuite`** drives `Game2D.tscn` with viewport mouse and keyboard events rather than scene-method clicks, so `MouseFilter` blocking, hover hitboxes, and occluding panels are tested the way a player uses them.
- **Screenshot and report output** lands in gitignored `playtest-artifacts/`. Headless runs skip PNG writes when the viewport has no texture and still emit `report.json`.
- **Multi-seed fuzz** walks exploration, dialogue, stations, rerolls, save/load, and combat and fails on exceptions, softlocks, or unclickable visible controls.

## 2026-12-24 — Game2D QA audit: reroll recover, station Close, drawer Close
- **Dismissed outcome drawer** keeps a pending Lantern-Spark reroll reachable. The exploration HUD shows `Lantern-Spark Reroll`, which reopens the drawer until the reroll is spent or the outcome changes.
- **Safe House downtime/station panel** has a header `Close` button that returns to the isometric Safe House map. `Esc` still closes the panel.
- **Outcome drawer dismiss** is labelled `Close`. A case-advancing `Continue` can appear beside it; two `Continue` buttons never share the drawer.

## 2026-12-24 — Game2D exploration uses map-layer actions
- **Exploration clicks** pass through full-viewport background and HUD wrappers. Only visible panels, popups, and buttons keep `MouseFilter.Stop`.
- **Map picking** tests upright NPC, hotspot, prop, and exit silhouettes front-to-back, then falls back to the floor diamond. Hover highlights the target and shows a floating label.
- **Hub and Case exploration** hide the permanent right-side choice list. Map clicks open a compact action popup. Speaking with an NPC opens a collapsible conversation panel. Narrative outcomes use a dismissible drawer.
- **Every case choice and Safe House action** is bound to a visible map interactable so collapsing the sidebar cannot orphan an action.

## 2026-12-24 — Game2D QA audit: Disengage, dialogue greeting, Safe House downtime
- **2D combat hotbar** includes Disengage. Pressing it arms a pending Half Action; the next destination click executes the core Disengage move and does not provoke opportunity attacks.
- **Opening NPC dialogue** shows the greeting once on `DialoguePrompt`. `LastMessage` stays empty until a question is answered, so the case outcome block does not reprint the greeting.
- **Safe House `Downtime board` hotspot** opens the hub downtime options, matching the side-panel downtime controls.
- **2D combat log** keeps `CombatLogHeader` as the single turn header and omits the duplicate `takes a turn` line. Newest-at-top order and turn-change clearing stay as they were.

## 2026-12-24 — 2D isometric rebuild, PR 3: Game2D is the default main scene
- **`godot/project.godot` `run/main_scene`** is `res://Game2D.tscn`. Launching the Godot project opens the isometric rebuild.
- **`Shell.tscn`** stays in the project as the secondary text-shell and the Emberreach UI regression target.
- **Cold-start Game2D** covers Title, Character Creation, Emberreach briefing, exploration rooms, dialogue, skill tests, combat, Safe House, Spend Experience, Loadout, downtime, Save/Load v2, Return to Title, and Quit.
- **Save/Load v2** stores the screen the player came from, not the Save menu itself, so a load returns to the case or Safe House.

## 2026-12-24 — 2D isometric exploration rooms, PR 2
- **`data/iso_rooms.json`** holds Emberreach Safe House and case-scene isometric layouts. `GameData` and `prototype/data_loader.py` validate shape, bounds, unique ids, and case/scene bindings.
- **Fallback rooms** are generated deterministically from case id, scene id, and title so ending scenes and any unbound scene still render a grounded board.
- **`Game2D.tscn`** shows the exploration room beside the narrative overlay, then a combat transition banner before the tactical board.
- **`Game2DPlaythroughSuite`** uses seed 42, clicks Reload and Clear Jam, and walks exploration → combat → Safe House.

## 2026-12-24 — Loaders keep structural checks; content lint pins balance
- **`GameData` and `prototype/data_loader.py` validate shape, types, unique
  ids, engine domain values, range invariants, and cross-references.**
- **Balance defaults, exact threshold arrays, and catalog-size windows**
  such as Discretion default 50, Hollow-Taint thresholds `[30, 60, 90]`,
  10–12 armour pieces, and 18–24 talents move into content-lint tests.
- **A later data-only balance PR can change those numbers** without
  editing the loaders. Shipped `data/` behaviour stays the same, and
  `tests/golden/emberreach_seed42_cases3.txt` stays byte-identical.

## 2026-12-24 — Emberreach meters and Safe House XP use the rules modules
- **Case close and downtime meter changes** go through `Corruption` and
  `Fracture` (`GainCorruption` / `ReduceCorruption`, `GainFracture` /
  `ReduceFracture`) in both engines. Crossing Hollow-Taint 30 / 60 / 90
  or Mental Fracture 10 / 40 / 60 / 80 now resolves Willpower tests,
  Blights, Trauma, and Disorders instead of raw clamped arithmetic.
- **Reducing a meter never lifts a Blight or Disorder.** Lost-to-Hollow
  and mind-shattered acolytes cannot have those meters reduced.
- **Safe House XP spending** lists affordable characteristic advances,
  skill training, and talents for every retinue member through
  `Progression`, shows the XP cost, and writes the purchase onto that
  member's `MemberSnapshot`. Unaffordable, locked, or duplicate buys
  return a clean rule error.
- **Case and study XP awards** go through `Progression.AwardXp` so
  career rank and rank title stay in lock-step with lifetime XP.
- **Breaking seeded meter outcomes, campaign fixtures, downtime
  fixtures, and the golden transcript is approved** for this wiring.

## 2026-12-24 — Port critical injuries into TacticalLoop (Task 9d)
- **Wounds-buffer critical damage** matches `Combat.cs` immediately before
  PR #49 and `data/combat.json` `critical_damage`. Damage up to remaining
  wounds reduces wounds. Excess spills into `critical_damage`, capped at
  `critical_damage.max` (10). Filling that pool kills. A combatant at 0
  wounds is downed/incapacitated and skips turns, but is not dead until
  the pool fills or an `instant_death` injury lands.
- **Lookup** happens whenever a hit adds critical damage. Severity is the
  defender's cumulative critical total clamped to the table bounds 1..10.
  The entry is keyed by `(damage_type, hit_location, severity)` in
  `data/criticals.json`. Missing `damage_type` defaults to `impact`.
  Player weapons copy `damage_type` from `data/weapons.json`; foes copy
  it from `data/bestiary.json`.
- **Mechanical effects apply** on the tactical loop, unlike the old
  report-only v1 tables. `stunned_rounds` applies Stunned for that many
  rounds (keeping the longer remaining stun). `bleeding` applies Blood
  Loss. `fatigue` adds Fatigue using `data/conditions.json` thresholds
  (Fatigued while Fatigue > 0; Unconscious when Fatigue exceeds the
  Toughness Bonus threshold, minimum 1). A disabled leg applies Prone.
  Disabled limbs are recorded. `instant_death` sets wounds to 0 and fills
  the critical pool.
- **Downed units stay on the board** until dead so a later hit can add
  critical damage. Victory, AI targeting, and turn order still treat 0
  wounds as out of the fight. Burst hits stop once a hit downs or kills
  the defender. Attack results and the combat log include the injury
  entry, critical totals, and applied effects.
- **Serialization** writes `weapon_damage_type`, `critical_damage`,
  `max_critical_damage`, `fatigue`, `critical_injuries`, and
  `disabled_limbs`. Payloads that omit those fields load with defaults
  (`impact`, 0, 10, 0, empty, empty). Breaking seeded combat outcomes and
  regenerating fixtures or the golden transcript is approved pre-release.

## 2026-12-24 — Port burst fire and weapon jams into TacticalLoop (Task 9c)
- **Firing modes stay data-driven** from `data/combat.json` `firing_modes`
  and `data/weapons.json` RoF/clip, matching `Combat.cs` immediately
  before PR #49. Single Shot is +0 MRK, 1 hit, 1 round. Semi-Auto Burst
  is +10 MRK, 1 extra hit per 2 degrees of success. Full-Auto Burst is
  +20 MRK, 1 extra hit per degree of success. Extra hits are capped at
  min(mode RoF, rounds actually fired). A mode whose RoF is 0 is
  unavailable. Clip 0 never runs dry.
- **Ammo:** Single Shot spends 1 round. A burst spends the mode RoF, or
  whatever remains in the clip. Hits cannot exceed rounds spent. An
  empty clip cannot fire and consumes no dice. Reload still does not
  clear a jam.
- **Action costs on the tactical loop:** `standard_attack` (Single Shot)
  and `semi_burst` cost 1 Half Action. `full_burst` costs 1 Full Action.
  `clear_jam` costs 1 Half Action. These costs live in
  `data/turn_order.json`.
- **Jams:** a natural attack roll at or above the mode jam threshold
  (single 96, semi/full 94) jams the weapon. Ammo is still spent, no
  hits land, and the weapon cannot fire until `clear_jam`. A jammed
  ranged weapon never keeps firing. Melee is unaffected. Jam is checked
  before hit/miss and before a dodge. `jammed` persists on
  `LoopCombatant` (default `false`) and round-trips through JSON.
- **Reliable / Unreliable:** when a combatant's `weapon_traits` include
  `reliable` or `unreliable`, `data/combat.json` `weapon_qualities`
  adjusts the jam threshold. Reliable raises the threshold to 100, so
  only a natural 100 jams. Unreliable lowers the mode threshold by 5.
  If both traits are present, both adjustments apply in that order.
  Bestiary weapons already carry `reliable` on some templates; those
  traits copy onto the foe `LoopCombatant`.
- **Burst locations:** the first hit uses reversed-digit lookup; later
  hits follow `burst_location_progression`. Each hit soaks with that
  location's AP, penetration, Toughness, and ranged cover. The defender
  dodges or parries once against the whole burst.
- **Defaults:** a ranged combatant with no RoF fields is Single Shot
  only (`rof_single` 1, semi/full 0). Melee RoF is 0. BattleController
  copies player RoF from `data/weapons.json` and foe traits from the
  bestiary.
- **AI and auto-fight** clear a jam instead of looping on a blocked
  shot. They keep firing Single Shot so seeded walks stay comparable
  except where jam checks change outcomes. Critical injuries stay out
  of this change (Task 9d). Breaking seeded combat outcomes and
  regenerating fixtures or the golden transcript is approved
  pre-release.

## 2026-12-24 — Port hit locations and per-location armour into TacticalLoop (Task 9b)
- **Hit locations resolve from the attack d100 by reversing its two digits**
  (roll 01 reads as 10, roll 100 counts as 00 → 100) and looking the result
  up in `data/combat.json` `hit_locations`. Those bands are the original
  Vesper Inquest table already in data and in `Combat.cs` immediately before
  PR #49: 1–6 head, 7–18 right arm, 19–30 left arm, 31–64 body, 65–82
  right leg, 83–100 left leg. Location lookup consumes no extra dice.
  Misses, dodges, and parries report no location.
- **Each `LoopCombatant` stores per-location AP** for `head`, `right_arm`,
  `left_arm`, `body`, `right_leg`, and `left_leg`. Acolytes take
  `Equipment.ComputeLocationArmour`. Foes take `armour_by_location` from
  `data/bestiary.json`, or a uniform fill of a scalar `armour` integer
  when that map is absent. Serialization writes `armour_by_location` when
  the map is present; payloads that only have scalar `armour` still load
  and soak every location with that scalar.
- **Soak uses the struck location:** `effective_ap = max(0, location_ap +
  cover_ap − weapon_pen)`, then `damage = max(minimum_damage, raw_damage −
  effective_ap − Toughness Bonus)`. Cover AP still applies to ranged hits
  only. Burst fire, jams, and critical injuries stay out of this change
  (Tasks 9c and 9d).
- **Attack results and the combat log include `hit_location` and
  `location_ap`.** Player-facing lines name the location (`Head`, `Body`,
  `Right Arm`). Breaking seeded combat outcomes and regenerating the
  golden transcript is approved pre-release.

## 2026-12-24 — Retire the v1 Silent Bell stack (Owner Decision D1)
- **The v1 Silent Bell stack is removed from both engines:** `Adventure`,
  `Combat`, `Encounter`, `Character`, the Python Silent Bell CLI, the
  Tkinter GUI, `data/adventures/`, and `data/enemies.json`.
- **v2 Emberreach callers now use `MemberSnapshot` / `CellParty`.** Shared
  rules helpers for equipment, progression, powers, corruption, fracture,
  sparks, conditions, and investigation no longer construct a v1 `Character`.
- **Shared rules data stays** for later combat-depth work: `criticals.json`,
  `weapons.json`, `armour.json`, `bestiary.json`, cases, maps, and
  `shell_content.json`. Burst fire and critical injuries are not yet
  ported into `TacticalLoop`. Hit locations and per-location armour
  land in Task 9b.
- **Python remains in CI** (Owner Decision D2) until C# coverage is fully
  trusted. Emberreach gameplay, RNG draw order, save schema v2, and
  `tests/golden/emberreach_seed42_cases3.txt` stay unchanged.

## 2026-12-24 — Shell content tables live in data/shell_content.json
- **Case maps, conflict-map fallbacks, NPC dialogue greetings, title/hub
  skirmish definitions, and the companion roster** move out of
  `src/VesperInquest.Core/Shell/` into `data/shell_content.json`.
- **`GameData` and `prototype/data_loader.py` load and validate that file**,
  including cross-references to tactical maps, bestiary adversaries, and
  weapon/armour/gear item ids. Malformed or missing entries fail loudly.
- **`GameShell` public APIs stay unchanged.** Player-facing wording, RNG
  draw order, and save schema v2 stay the same, and
  `tests/golden/emberreach_seed42_cases3.txt` stays byte-identical.

## 2026-12-24 — Shell catches typed domain exceptions
- **`ShellRuleException` covers expected shell guard-clause rejections**
  such as a missing campaign, an action with no active encounter, or an
  incomplete chargen commit. It inherits `InvalidOperationException` so
  existing callers that catch that base type still see the same failures.
- **`GameShell` and its extracted controllers catch only the domain
  exceptions that can occur at each call site** (`PartyException`,
  `CaseEngineException`, `CampaignException`, `DowntimeException`,
  `TacticalLoopException`, `TacticalGridException`, `CharGenException`,
  `BestiaryException`, `SaveLoadException`, `ShellRuleException`). Load
  restoration also catches `JsonException` at the JSON boundary.
- **Unexpected programming errors propagate** instead of becoming UI
  notices. Player-facing wording for legitimate rule errors is unchanged,
  and `tests/golden/emberreach_seed42_cases3.txt` stays byte-identical.

## 2026-12-24 — LoadoutController owns loadout shell flow
- **`LoadoutController` owns** loadout menu state, member selection,
  weapon/armour/gear equip actions, item catalog lookups, field-issue kit,
  loadout summaries, and loadout screen and option builders.
- **`GameShell` keeps the public loadout API** and delegates to
  `LoadoutController` so Godot, the Playtester, and tests stay unchanged.
- **Behaviour is pinned** by `tests/golden/emberreach_seed42_cases3.txt`.

## 2026-12-24 — SaveLoadController owns save/load shell flow
- **`SaveLoadController` owns** save slot listing, save/load menu state,
  v2 payload assembly and restoration (`shell` + `campaign` sections,
  RNG state restore, legacy v1 `rng_calls` handling), overwrite checks,
  and load-time catalog validation.
- **`GameShell` keeps the public save/load API** and delegates to
  `SaveLoadController` so Godot, the Playtester, and tests stay unchanged.
- **Behaviour is pinned** by `tests/golden/emberreach_seed42_cases3.txt`.

## 2026-12-24 — CharGenController owns character creation shell flow
- **`CharGenController` owns** the chargen wizard flow, draft and recruit
  state, option builders, rolling/rerolling/allocation/confirmation
  helpers, and chargen view construction.
- **`GameShell` keeps the public chargen API** and delegates to
  `CharGenController` so Godot, the Playtester, and tests stay unchanged.
- **Behaviour is pinned** by `tests/golden/emberreach_seed42_cases3.txt`.

## 2026-12-24 — BattleController owns tactical shell flow
- **`BattleController` owns** encounter setup, turn flow, reactions,
  auto-fight, combatant construction, battle-log formatting, and the
  battle restore fields used by v2 `shell` saves.
- **`GameShell` keeps the public battle API** and delegates to
  `BattleController` so Godot, the Playtester, and tests stay unchanged.
- **Behaviour is pinned** by `tests/golden/emberreach_seed42_cases3.txt`.

## 2026-12-24 — Save schema v2
- **`CURRENT_SCHEMA_VERSION` is 2.** Payload sections are `party`,
  `investigation_state`, `world_flags`, `encounter_log`, `campaign`, and
  `shell`. Campaign progress and shell restore state are no longer
  stashed in `encounter_log`.
- **Migration chains v0→v1→v2.** v1 loads lift `campaign` and `shell`
  out of `encounter_log` and strip those stash entries. A v1 shell that
  only has `rng_calls` still restores the prior `System.Random` stream
  so the session continues identically.
- **`GameShell` rolls use the shared LCG** and persist one `uint`
  `rng_state`. `saveDirectory` is required; missing or blank values
  throw.

## 2026-12-24 — Collapse Lantern-Sparks into SparksCurrent / SparksMax
- **Lantern-Sparks have one representation:** `SparksCurrent` / `SparksMax`
  (`sparks_current` / `sparks_max`) on characters and member snapshots in both
  engines. The duplicate legacy `FatePoints` / `fate_points` field is removed.
- **Adventure rerolls, progression spends, and chargen** read and write
  `sparks_current` / `sparks_max`. Generated characters start from
  `starting_sparks_max` in `data/sparks.json`.
- **Serialization** writes `sparks_current` and `sparks_max` only. Older
  payloads that only have `fate_points` hydrate both current and max from
  that legacy pool.
- **Parity fixtures** drop `fate_points`. The Task 5 drift detector still
  requires zero party/hub drift.

## 2026-12-24 — CellParty owns campaign member state
- **`CellParty` is the single owner** of roster member state in both
  engines. `CampaignHubState` keeps a live party reference; `ListMembers` /
  `MemberById` / `WriteMembers` (and the Python equivalents) read and write
  that party. Hub `notes` and `stash` are the same fields as
  `CellParty.Notes` / `SharedStash`.
- **Duplicate hub member copies and manual sync are removed:**
  `SpendLeadSpark` and `WriteBattleWounds` dual writes, `SyncHubSnapshot`,
  and `ApplyHubToParty` / `apply_hub_to_party`.
- **Serialized hub payloads still include `members`, `notes`, and `stash`**
  so existing saves and parity fixtures keep the same shape. Runtime state
  is no longer a second copy.
- **The Task 5 drift detector requires zero party/hub drift.**

## 2026-12-23 — High-bit LCG range mapping and shared RNG module
- **Range mapping** uses the high bits of the 32-bit LCG:
  `min + ((state * span) >> 32)` with `span = max - min + 1`. Low-bit
  `state % span` made consecutive draws alternate parity, so tactical d100
  rolls could not produce 01 or 100 and rolled 2d10 totals were always odd.
- **LCG constants stay** `a=1664525`, `c=1013904223`, `m=2^32`. Raw
  `lcg_next` state sequences are unchanged; only the state-to-range map
  changes. Breaking seeded rolls is approved pre-release.
- **One RNG home per engine:** `src/VesperInquest.Core/Lcg.cs` and
  `prototype/rng.py` own `LcgNext`/`next`, `Fnv1a32`/`fnv1a32`, and the
  inclusive range helper. Tactical loop, downtime, chargen, and bestiary
  wrappers keep their public signatures and delegate to that module.
- **Parity fixtures** for those systems are regenerated from the Python
  engine with `python -m prototype.tools.regen_fixtures`.

## 2026-12-23 — Fresh 2D isometric rebuild, PR 1
- **Old Silent Bell Godot world** (`Main.tscn`, `WorldBuilder`, `PlaythroughSuite`, `UiHarness`) is removed. The Python/C# adventure engines stay because unit tests and the CLI/GUI still use them.
- **`Game2D.tscn`** is a new isometric front-end over `GameShell`. `Shell.tscn` remains the project main scene until a later cutover.
- **Isometric math** (`IsoMath`, `IsoBoardView`) lives in `VesperInquest.Core` so tile projection, picking, and board view-models are unit-tested without Godot.
- **Click-to-move** spends a Half Move when the destination is inside the half budget, otherwise a Full Move. Combat rules stay in `TacticalLoop`.

## 2026-12-23 — Fuzz crash fixes, save hardening, and content validation
- **Bestiary loads** use the configured data folder, including campaign start.
- **0-wound units** lose the turn immediately; reachable-tile queries skip them.
- **Safe House pause** stores the case id and restores a scene only for that case.
- **Debrief and downtime loads** return to the debrief or Safe House without requiring an active case.
- **Companions** use stable ids such as `companion_bren`, so a lead named Acolyte Bren stays distinct.
- **Saves** cap `rng_calls`, validate party ranges, and write atomically.
- **Case and adventure JSON** are reference-checked in both engines.
- **Combat log** keeps `Round N: … takes a turn.` above the newest action block.
- **Omens** show mechanical stat shifts beside the flavour text.
- **Unavailable Seal actions** appear in a non-numbered CLI block.

## 2026-12-23 — V2 playtest polish: debrief, Seal routes, chargen help, combat log
- **Case debrief** prints the ending title and resolution once. XP reports
  the per-acolyte award and the Safe House retinue total so the two numbers
  match after Continue.
- **Presented Seal routes** spend no fresh invocation. Copy says the
  retinue is using authority already shown on the case.
- **Pier Nine travel** keeps one clear route per destination once a lead,
  escort, or presented Seal is in hand. After the shrine fight, only the
  emptied-shrine purge route remains.
- **Character creation** labels the wounds roll against max wounds, explains
  the omen, describes every skill and talent pick, and names baseline
  Lanternate issue such as the Case Ledger and Far-Glass.
- **Allied tactical turns** say the player controls that acolyte and show
  the equipped weapon and ammo. Combat log keeps the newest action block
  at the top, with `uses Attack` above its HIT/MISS lines.
- **Unavailable Seal actions** stay in the action list, not in
  `What unfolded`.

## 2026-12-23 — Comprehensive QA and audit fix pass
- **Case endings** stay on a debrief screen with narrative and resource
  deltas before the Safe House. Campaign settlement waits for Continue.
- **Travel tags** name in-world locations only. Ending titles never appear
  in `[Travel → ...]`, and descriptions do not repeat the tag.
- **Shrine Under the Pier** uses its own tactical map. Clip ammo carries
  between fights; empty clips reload with a log line.
- **Careers** are the six Vesper Inquest vocations in both `chargen.json` and
  `careers.json`. Talents, hit-location bands, burst progression, and
  firing-mode math are original Vesper Inquest tables.
- **Saves** persist the battle unit-to-member map, restore RNG progress,
  reject out-of-range party data, and load atomically.
- **0-wound** acolytes stay off the grid until Recuperate.
- **License** is all rights reserved; Godot packages keep MIT notices.

## 2026-12-23 — Automated Emberreach QA layers and attack retarget
- **Emberreach playthrough suite** runs in C# CI and as a Godot headless
  `Shell.tscn` click-through so chargen, dialogue, Safe House, Loadout,
  cases, and combat regressions fail before a live playtest.
- **Blind-playtester CLI** (`src/VesperInquest.Playtester`) prints only
  player-facing screens for `@QA Bot`, with interactive stdin and
  `--auto-transcript` modes.
- **Attack retargets** the nearest living hostile when the selected
  target is already down, so Attack does not fail with a dead-target
  error after the first kill.

## 2026-12-23 — Playtest kit balance, retinue wording, dialogue, and combat log
- **Starting kits** each keep a tactical identity: Enforcer precision,
  Autorifle sustained fire, Stormgun close-quarters, Sidearm field
  utility, Warden heavy armour. No kit is strictly better than another.
- **Character creation step 9** tells the player the Magister may assign
  other acolytes to the retinue as deemed necessary.
- **Player-facing party language** uses `retinue`. Grid tiles and the
  choir-master's room stay; party-sense internal ids were renamed to
  retinue wording (see 2026-12-31).
- **Case choices** describe the action, mark travel as
  `[Travel → Destination]`, and hide results, target numbers, and odds.
- **NPC questions** open a dialogue submenu. Answers stay on screen
  until the player asks another question or steps back.
- **Combat log** shows the current unit's turn, newest line first, and
  clears when the next unit's turn begins.
- **Safe House bottom controls** describe what Resolve Cycle, Assign
  Remaining to Recuperate, Leave, Loadout, Save, and Return to Title do.

## 2026-12-23 — Playtest Safe House descriptions, chargen kits, travel labels, ammo, and encounter locks
- **Safe House upgrades** show Sway cost and a concrete mechanical
  description from `data/downtime.json`. Returning to the case restores
  the exact scene the player left, including the Magister's Study.
- **Safe House roster** lists only introduced companions. Acolyte Bren
  joins at the Magister briefing. Unintroduced names stay off the roster.
- **Character creation** adds a Starting Equipment step. The chosen kit
  is equipped before Case 1.
- **Case choices** show a short description. Travel choices are marked
  with their destination. Target numbers stay hidden.
- **Tactical rifles** track clip ammo, block fire at 0, and Reload with
  the weapon's Half or Full cost. Combat logs explain cover, range, Aim,
  dodge, and parry in plain words. Hit math was already authentic d100
  roll-under; Case 1 spawn shots land near MRK plus range modifiers.
- **Cleared encounters** persist on case state. Alternate choices cannot
  restart the same warehouse, shrine, chapel, or well fight.

## 2026-12-23 — Playtest Safe House, loadout, Seal wording, and tactical reactions
- **Safe House** shows Sway, Discretion, Heat, Lantern-Sparks, and XP
  at the top, explains how Sway is earned, describes the cellar,
  lists downtime advantages and tradeoffs, and always offers a Leave
  button back to the case or the next case.
- **Acolyte Bren** is assigned by Magister Ivelle in the briefing. The
  player can take him onto the case or leave him at the Safe House.
- **Lanternate Seal** is a badge of office. Case copy says present /
  invoke the Seal. Remaining formal invocations stay gated by `min_seals`.
- **Field issue** gives every new acolyte an Enforcer rifle, combat
  stick, padded hab-vest, and Field Apothecary Kit.
- **Tactical Grid** shows remaining Half/Full actions and Reaction,
  labels action costs, logs enemy attacks, and pauses for Dodge / Parry
  / Take the Hit when a player unit is hit.

## 2026-12-23 — Magister briefings before field work, and a compact tactical grid
- **Each Emberreach case** opens on `magister_briefing` in the Magister's
  Study. Magister Ivelle briefs the retinue, answers optional questions, and
  only then sends the acolytes into the field. Spending a Lanternate seal
  or calling an escort is a field choice after departure, not the first
  encounter.
- **Campaign carry-over leads** (Pier Nine buyer mark, Curia escort,
  Saint Vael guide, choir cipher) stay on the briefing so a prior clean
  close can still open a quieter road.
- **Tactical grid** uses a two-column battle view: grid and a two-line
  legend on the left, combat actions, roster, and a short log on the
  right, so a 1280×720 window does not need a vertical legend wall.

## 2026-12-23 — Resolved case choices, Lantern-Spark rerolls, and readable tactical grid
- **Resolved choices** are stored per scene on case state and persist
  through save/load. Same-scene investigation choices leave the list
  after a non-test pick, a successful test, or a failed test that cannot
  be rerolled. Scene-transition choices stay available so returning to a
  visited location never soft-locks the case.
- **Failed skill tests** defer their branch when the lead has at least
  one Lantern-Spark and that choice has not already been rerolled. The
  UI offers one `Spend Lantern-Spark to reroll` action. Spending the
  Spark rerolls once; success or failure then consumes the choice.
- **Tactical grid** carries the triggering narrative into the battle
  view, names YOU / allies / numbered hostiles, marks the active unit
  and selected target, labels cover, and writes plain-English combat
  log lines. Victory or defeat shows a status banner and Return to Case.

## 2026-12-23 — Playtest case UX: hidden targets, outcome prose, grounded scenes
- **Choice buttons** in the campaign shell show only the skill name being
  tested. Target numbers, difficulty modifiers, and odds stay inside the
  engines and are not printed on player-facing labels.
- **Outcome narrative** lives on case choices: `outcome_text` for
  unconditional choices, and `text` on `on_success` / `on_failure`.
  `apply_choice` / `ApplyChoice` return that prose. The shell shows it
  after each choice, with only a subtle clue cue instead of roll math.
- **Scene descriptions** in Cases 1–3 are 3–5 sentences and introduce
  every person, object, and lead named by that scene's choices.

## 2026-12-23 — Empty burst lists, fatal criticals, and explosive weapons
- **Empty `burst_location_progression` lists** are treated as missing
  data. Python and C# both fall back to the default progression for the
  starting location.
- **`instant_death` critical injuries kill immediately.** Combat sets
  wounds to 0 and fills the critical-damage pool so the defender is
  dead and incapacitated. A later burst hit then adds no further
  critical damage because the pool is already full. Other injury
  effect flags remain report-only.
- **`cinder_charge`** is the original explosive weapon in
  `data/weapons.json`, so explosive critical rows are reachable in
  weapon combat.

## 2026-12-23 — Audit fixes: pending encounters, armour sync, battle persistence
- **Pending encounters gate the case.** `get_available_choices` /
  `GetAvailableChoices` return no progression choices while
  `pending_encounter` is set. Victory clears the encounter; defeat or
  retreat leaves it unresolved so a lost fight cannot be skipped.
- **Save/load keeps the fight.** Shell saves persist `shell_screen`,
  battle return, and serialized encounter JSON. Reloading mid-battle
  restores the grid; reloading a pending encounter returns to the case
  gate. Opening the Safe House during a case is preserved.
- **Equipped armour writes per-location AP** onto
  `Character.armour_by_location` so hit-location combat applies it.
  Enemy templates and party snapshots carry the same map into combat.
- **Tactical-loop tests use `resolve_test` / `Dice.ResolveTest`**, so
  roll 01 always succeeds and roll 100 always fails.
- **Grid wounds write back** to the party and hub snapshots. Player
  weapon stats come from equipped/`data/weapons.json` gear, with an
  unarmed 1d5 fallback. Spent ranged weapons must Reload before firing.

## 2026-12-23 — Combat bugfixes: burst ammo cap, unlimited clips, crit dice, live encounters
- **Burst hits** are capped at `min(RoF, ammo_spent)` so a partial clip
  cannot score more hits than rounds fired.
- **Clip 0** is unlimited ammunition: the weapon never runs dry and never
  jams from being empty. A jam still blocks fire until Clear Jam.
- **Roll 01** always succeeds and **roll 100** always fails, including
  when the target is `<= 0` or `>= 100`. Dodge uses `resolve_test`.
- **All-Out Attack** stores its +20 on `CombatState`; the next melee
  attack applies that bonus even if the caller omits `all_out=True`.
- **Live adventure combat** (`run_encounter` / `run_party_encounter`)
  uses `ranged_attack` / `melee_attack`, so firing modes, ammo, and jams
  apply. A jammed weapon is cleared instead of firing; an empty clip is
  reloaded instead of firing.
- **Suppressive fire** raises if `targets` and `target_states` lengths
  differ.

## 2026-12-23 — Hit locations and critical injuries
- **Digit-reversal hit location**: reverse the attack roll's two digits
  and look the result up in `hit_locations` bands in `data/combat.json`
  (head 1–10, arms 11–30, body 31–70, legs 71–100). No extra dice.
  Misses, jams and dodges report no location.
- **Per-location armour** with fallback to the scalar `armour_rating`;
  each burst hit uses its own location's armour.
- **Burst progression** from `burst_location_progression` in
  `data/combat.json`, `arm`/`leg` tokens resolving to the starting side
  (right side otherwise); overflow stays on the last listed location.
- **Critical-injury tables** in `data/criticals.json`: 240 entries
  (4 damage types × 6 locations × severities 1–10), looked up by damage
  type, location and cumulative critical total clamped to 1–10 whenever
  a hit adds critical damage. Entries are reported on the attack result
  (with `fatal` from `instant_death`) but effects are not yet applied;
  death remains "critical pool full". All 240 descriptions were written
  individually per damage type, location and severity.

## 2026-12-23 — Godot C# UI shell
- **Headless controller** `GameShell` drives Title, Character Creation,
  Emberreach cases, Safe House downtime, tactical grid combat, save/load,
  and the campaign epilogue without a window.
- **Godot views** bind to those view-models. Existing Silent Bell scenes
  stay in place. Details: `design/18-godot-ui-shell-spec.md`.

## 2026-12-23 — Tactical turn-order and encounter loop
- **Turn-order data** lives in `data/turn_order.json`: `1d10 + Agility
  Bonus` initiative, Half/Full action economy, reactions, condition and
  hazard ticks, and AI role maps.
- **Encounter loop** sorts by initiative, agility, player faction, then
  `unit_id`. Python and C# share the 32-bit LCG and
  `tests/tactical_loop_parity_fixtures.json`. Details:
  `design/17-tactical-turn-order-spec.md`.

## 2026-12-23 — Tactical grid, line-of-sight, cover, and movement
- **Tactical maps** live in `data/tactical_maps.json`: six terrain types,
  five range bands, flanking bonuses, and the Pier Nine, St. Vael, and
  Lantern Vault boards.
- **Positioning engine** uses 8-way Dijkstra with `(cost, y, x)` ties,
  integer Bresenham LoS, directional cover, ganging-up, opportunity
  attacks, and blast/cone templates. Python and C# share
  `tests/tactical_grid_parity_fixtures.json`. Details:
  `design/16-tactical-grid-and-cover-spec.md`.

## 2026-12-23 — Cases 2–3 and the Emberreach campaign arc
- **Case 2** `data/cases/cinder_choir.json` and **Case 3**
  `data/cases/lantern_vault.json` follow the CaseEngine schema, each with
  12 scenes and three endings.
- **Campaign runner** chains Ash-Ledger → downtime → Cinder Choir →
  downtime → Lantern Vault → epilogue, carrying hub Discretion, Sway,
  seals, faction standing, and ending flags. Details:
  `design/15-campaign-arc-spec.md`.

## 2026-12-23 — Between-case downtime, safe houses, and campaign hub
- **Downtime data** lives in `data/downtime.json`: four safe-house tiers,
  six modular upgrades, eight weekly actions, five original factions, and
  rumour hooks. Sway pays install costs and weekly upkeep.
- **Campaign hub** copies `MemberSnapshot` / `CellParty` state without
  changing party or save files. Cycles apply upkeep, heat decay, seeded
  d100 action tests, standing shifts, recovery, and rumour leads.
- **Faction standing** runs −100 to +100 with named tiers from `hunted`
  to `sworn_ally`. Python and C# share the 32-bit LCG. Details:
  `design/14-downtime-and-safehouse-spec.md`.

## 2026-12-23 — Character creation wizard
- **Wizard data** lives in `data/chargen.json`: six original homeworlds,
  six backgrounds, six careers, and a 10-band omen table covering 01–100.
- **Rolled stats** are `20 + 2d10` plus homeworld `+5/−5`. Optional
  reroll-lowest replaces the lowest base total, ties taking the first
  characteristic in standard order.
- **Point-buy** starts at 25 and spends exactly 60 points, 0–15 per
  stat, before homeworld modifiers.
- **Output** is a `MemberSnapshot` plus `CharGenSummary`. Careers start
  at 400 XP and rank 1. Details: `design/13-character-creation-spec.md`.

## 2026-12-23 — Narrative case / mission engine
- **Cases** live in `data/cases/*.json` as scene graphs with gated
  choices, d100 skill checks, clue and flag effects, and terminal
  debriefs. The first complete case is **The Ash-Ledger of Pier Nine**.
- **Gating** uses `requires_flags`, `forbids_flags`, `requires_clues`,
  `min_discretion`, and `min_seals`. Discretion starts from the caller
  (default 50) and clamps 0–100; seals clamp at 0.
- **Skill checks** add the choice modifier and +10 per qualified
  assistant, capped at two assistants / +20. Roll 01 always succeeds;
  roll 100 always fails.
- **Encounters** are pending payloads that name bestiary adversary ids.
  Progress export/import round-trips the run state. Details:
  `design/12-narrative-case-engine-spec.md`.

## 2026-12-23 — Expanded grimdark bestiary and encounter threat
- **Bestiary** lives in `data/bestiary.json`: 20 original adversaries,
  five per faction (`spire_underworld`, `hollow_cult`,
  `unlight_horrors`, `rogue_mechanisms`), with threat tiers, Fear,
  six-location armour, and inline weapon profiles.
- **Encounter budgets** scale with party size and average rank.
  Difficulties `routine` / `standard` / `perilous` / `deadly` use
  integer multipliers 75 / 100 / 150 / 200.
- **Encounter builder** uses a shared 32-bit LCG so Python and C#
  produce the same roster for any `(faction, budget, seed)`.
- **Swarms** track magnitude; blast/flame deals extra magnitude loss;
  25% remaining breaks morale. **AI intent** is a deterministic role ×
  distance table with a low-health fallback. Details:
  `design/11-bestiary-and-encounters-spec.md`.

## 2026-12-23 — Party / squad management and versioned save/load
- **Retinue parties** hold 1–6 members (default 4) with leader, formation
  slots (`front` / `mid` / `rear`), shared seals, and a shared stash.
- **Assist tests** grant +10 per qualified assistant, capped at two
  assistants / +20. **Group tests** succeed when at least `ceil(n / 2)`
  members pass a standard d100 roll-under.
- **Rest**: short rest clears 1 Fatigue; long rest clears Fatigue, heals
  lightly wounded members, and refills spent Lantern-Sparks without
  restoring burned Sparks.
- **Saves** use schema v1 with a SHA-256 checksum of canonical payload
  JSON, a v0→v1 migration path, and validated disk slots. Details:
  `design/10-party-and-save-load-spec.md`.

## 2026-12-23 — Investigation, Sway, and Requisition
- **Discretion** is a retinue score 0–100 (default 50) with bands Compromised
  through Invisible. Covert modifiers and standard shift events live in
  `data/investigation.json`.
- **Sway** is an additive character field (default 25). Requisition
  is a d100 Sway test modified by item availability, Peer
  (Lanternate), Dock Sense, and an optional Lanternate-seal trade
  (−10 Discretion for +10 on the test).
- **Case boards** track clues (`physical`, `testimony`, `ledger`,
  `hollow_trace`), lead status, heat, and a clock. Details:
  `design/09-investigation-and-requisition-spec.md`.

## 2026-12-23 — Lantern-Sparks, Conditions, Fatigue, and Gear
- **Lantern-Sparks** use additive `sparks_max` / `sparks_current` (default 2).
  Spend options and Burn live in `data/sparks.json`. Adventure rerolls
  spend the same `sparks_current` pool.
- **Burn** permanently reduces `sparks_max` by 1, stabilizes the character
  at 1 wound, and clears bleeding and stun.
- **Conditions** (`stunned`, `bleeding`, `blinded`, `prone`, `deafened`,
  `burning`, `fatigued`, `unconscious`) and Fatigue live in
  `data/conditions.json`. Fatigue threshold is Toughness bonus, minimum 1.
  Fatigue above 0 is −10 to tests; Fatigue above the threshold causes
  unconsciousness.
- **Armour and gear** live in `data/armour.json` and `data/gear.json`.
  Per-location AP is computed for later hit-location combat. Carry limit
  is keyed by Strength bonus + Toughness bonus. Details:
  `design/08-sparks-conditions-and-gear-spec.md`.

## 2026-12-23 — Lanternlight Powers and Hollow Backlash
- **Channel Rating** is an additive character field (default 0). Known and
  sustained powers are id lists. Each sustained power applies −1 to
  available rating.
- **Disciplines** are Luminance, Resonance, Mending, Veilcraft, and
  Read the Room. Powers live in `data/powers.json`.
- **Restrained** uses `ceil(available / 2)` (min 1) and never triggers
  Hollow Ripples on doubles, including 100. **Steady** uses the full
  available rating and triggers Ripples on 11–99 doubles and 100.
  **Overdriven** adds `overdrive_bonus` 1–3, always rolls Ripples at
  `+10 × overdrive_bonus`, and escalates to Hollow Backlash at 75+.
- Focus is a Willpower test: `WP + 5 × effective rating + power modifier`.
  Hollow Backlash Corruption and Fracture go through the Hollow-Taint and Mental
  Fracture engines. Details: `design/07-powers-and-perils-spec.md`.

## 2026-12-23 — Hollow-Taint and Mental Fracture
- **Corruption** uses stages at 30 / 60 / 90 / 100. Crossing 30, 60, or
  90 forces a Willpower test or a Minor / Major / Severe Blight. 100
  sets `lost_to_hollow`.
- **Fracture** uses stages at 10 / 40 / 60 / 80 / 100. Each crossing
  rolls Trauma, then a Willpower test that can assign or escalate a
  Disorder. 100 sets `mind_shattered`.
- **Fear** ratings 1–4 apply Willpower modifiers 0 / −10 / −20 / −30.
  A failed Fear test rolls Shock as `d100 + 10 × Degrees of Failure`.
  Fear Ward, Lantern Oath, and Case-Hardened apply from
  `data/talents.json`.
- Purification can reduce Corruption; Blights persist unless a named
  cleansing succeeds. Legacy `gain_corruption` / `gain_fracture` meter
  helpers stay in place. Details: `design/06-corruption-and-fracture-spec.md`.

## 2026-12-23 — Talents, XP progression, and career ranks
- **Eight career ranks** keyed off lifetime `xp_total` (0–499 through
  10000+), with original titles per career in `data/progression.json`.
- **Characteristic advances** are four +5 steps (Simple / Intermediate /
  Trained / Expert) with aptitude costs 100/250/500/750 for primary
  stats and higher costs for secondary and unaligned stats. Max +20.
- **Skill training** is a Trained → +10 → +20 chain. Starting +10
  skills count as already at the +10 tier.
- **Talents** live in `data/talents.json` with prerequisites, optional
  repeat ranks, and immediate effects (Thick Hide: +1 wound).
- Legacy `advance_characteristic` / `advance_skill` (+10, old XP chart)
  stay in place so existing tests and saves keep working. New purchases
  use the scheme APIs. Details: `design/05-progression-spec.md`.

## 2026-12-23 — Weapon & tactical combat upgrade
- **Degrees of success/failure** added as computed properties on test
  results (`floor((target - roll) / 10)` on success, mirrored on
  failure); critical failure (100) is always a failure.
- **Firing modes, ammo and jams** are data-driven (`firing_modes` in
  `data/combat.json`, RoF/clip/reload per weapon). Semi/full bursts
  gain extra hits from degrees of success, capped at RoF; natural rolls
  at/above the mode jam threshold jam the weapon (ammo still spent).
  A new `ranged_attack` path handles bursts so the existing single-shot
  `attack` stays byte-for-byte compatible apart from Lantern's Wrath.
- **Burst dodge**: one dodge attempt against the whole burst; extra
  hits are not individually dodged.
- **Tactical actions**: Half/Full Aim (+10/+20, consumed by next
  attack), All-Out Attack (+20 MEL, cannot defend until next turn),
  Defensive Stance (−20 incoming), Suppressive Fire (MRK −20, targets'
  WP −20 or Pinned until a successful Rally). State is held in a
  per-combatant `CombatState` cleared at turn start for the
  "until next turn" flags only.
- **Lantern's Wrath**: maximum damage dice explode on a d100
  confirmation against the attack target, one extra die per confirmed
  chain, capped at 5 extra dice, before Toughness/armour. Disabled or
  missing data restores the old behaviour; existing tests that roll a
  maximum damage die now stub a failing confirmation.

## 2026-12-20 — Phase 1.1 balance patch
- **Adopt a wounds buffer.** Starting wounds `6 + TGH bonus + d5 +
  homeworld modifier` (roughly 8-16) instead of a plain `d5 + modifier`
  (1-7), and a separate critical-damage pool (cap 10) for overkill.
  Rationale: a d5-only model made one lucky hit lethal; a wounds buffer
  fixes exactly this while keeping the grimdark lethality. Everything else
  stays original to the d100 system.

## 2026-12-19 — Phase 0 started
- **Scope: 1–4 players.** Solo is the Phase 2 target; 2–4 hot-seat/local co-op
  is a Phase 4 goal. Online play is out of scope.
- **Combat: turn-based tactical**, tabletop-style. Rejected real-time action
  for v1: it would require throwing away the dice-driven resolution that
  defines Vesper Inquest's original rules.
- **Original system, original setting.** Keep the d100
  roll-under system, 9 characteristics, careers, corruption/fracture, all
  written for Vesper Inquest. Every faction, place, organisation, and proper
  noun is original (see `03-ip-and-naming.md`).
- **Platform: PC only.**
- **Engine: undecided.** Godot 4 recommended over Unity (free, open-source,
  no licensing friction, sufficient 3D); final call after the Phase 1
  prototype proves the rules feel right. Both run the same data files.

## Phase 0 open questions (resolve before Phase 2)
1. Title: "Vesper Inquest" replaces the placeholder working title.
2. Original setting name for the sector/home system (proposed: the
   *Emberreach Sector* — confirm or replace).
3. Starting party size for the first adventure: 1 solo acolyte or 4?
   (Leaning 1, expandable — decision needed when writing the adventure.)
4. Do we keep the 9-characteristic names/abbreviations (MEL, MRK, STR, TGH,
   AGIL, INT, PER, WP, PRS) — they are generic enough to keep; confirm.

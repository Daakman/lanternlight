# Godot C# UI Shell Spec

Vesper Inquest's playable front-end is a Godot 4.8 Mono Control shell over a
headless C# controller. Rules stay in the C# core. The shell does not
duplicate the rules engine and does not change combat, character, or
data-loader files.

## 1. Layers

| Layer | Location | Role |
|---|---|---|
| Controller / view-models | `src/VesperInquest.Core/Shell/` | Pure C# game loop. Testable with `dotnet run --project tests/VesperInquest.Tests`. |
| Godot views | `godot/Shell.tscn`, `godot/Scripts/Shell.cs` | Thin Control scenes that render view-models and forward clicks. |
| Engines | existing `CharGen`, `Downtime`, `Campaign`, `CaseEngine`, `TacticalGrid`, `TacticalLoop`, `SaveLoad` | Authoritative rules. |

`GameShell` is BCL-only. It has no Godot dependency. Tactical encounter setup, turn flow, reactions, auto-fight, combatant construction, and battle-log formatting live in `BattleController`; character creation flow, draft state, option builders, rolling, allocation, confirmation, and chargen view construction live in `CharGenController`; save slot listing, save/load menu state, v2 payload assembly and restoration, RNG restore, and load-time catalog checks live in `SaveLoadController`; loadout menu state, member selection, weapon/armour/gear equip actions, item catalog lookups, field-issue kit, and loadout screen and option builders live in `LoadoutController`; `GameShell` keeps the public battle, chargen, save/load, and loadout APIs and delegates to those controllers.

## 2. Screens

1. **Title** — Start New Emberreach Campaign, Load Saved Game, Quick Tactical Skirmish.
2. **Character Creation** — Name, homeworld, background, career, rolled or point-buy stats, skill/talent choices, wounds / Lantern-Spark / omen rolls, then Starting Equipment with weapon, armour, clip, and reload stats, then a Retinue step that says the Magister may assign other acolytes as deemed necessary. Builds a `CellParty`, `CampaignHubState`, and `CampaignRunState`.
3. **Case Runner** — Scene title and grounded prose, Discretion, clues, Lantern-Sparks, gated choices labelled with the skill name only. Each choice shows a short action description. Travel choices are marked `[Travel → destination]`. Target numbers stay hidden. NPC questions such as Magister Ivelle's briefing topics open a dialogue submenu; answers stay visible until the player asks another question or chooses Finish speaking / Step back. Resolved investigation choices leave the list. A failed test with Sparks remaining offers one Lantern-Spark reroll. After each choice the shell shows the outcome narrative, not raw roll math. Completing a case records the ending on the Emberreach Arc and moves to downtime or the epilogue.
4. **Safe House Hub** — Place description, Sway / Discretion / Heat / Lantern-Sparks / XP, how to earn Sway, five faction standings, introduced party members only, wounds / Hollow-Taint / Mental Fracture, Acolyte Bren accompaniment, downtime assignments with advantages and tradeoffs, upgrade / install with mechanical descriptions, Inspect Loadout, Spend Experience, and a prominent Leave button that restores the exact case scene. Bottom controls such as Assign Remaining to Recuperate, Resolve Cycle, Save Game, and Return to Title show concrete descriptions before they are clicked.
5. **Spend Experience** — Lists each introduced retinue member, available XP, and affordable characteristic advances, skill training, and talents with their XP cost. A purchase writes the `Progression` result onto that member's snapshot. Return goes back to the Safe House.
6. **Loadout** — Inspect and swap weapons, armour, and usable gear from the Safe House, case, or tactical grid. Shows weapon damage, range, penetration, and traits, armour AP, and consumable uses.
7. **Tactical Grid** — Two-column battle view for a 1280×720 window. Left: objective, round and turn-order strip, compact tile board with YOU / ally / numbered hostile callsigns, and a two-line terrain/unit legend under the grid. Right: remaining Half/Full actions and Reaction, cost-labelled combat actions, loadout summary with `Ammo: X/Y`, compact unit roster with target buttons, and a combat log headed by the current unit's turn. Log lines name cover, range, Aim, dodge, or parry, appear newest first, and clear when the next unit's turn begins. Empty clips block Attack until Reload. Enemy hits pause for Dodge, Parry, or Take the Hit when a Reaction remains. Enemy turns auto-advance after End Turn unless a Reaction is waiting. Victory or defeat shows a status banner and Return to Case.
8. **Epilogue** — Campaign close title and summary, then return to Title.

Pending case encounters open the tactical screen on the matching Emberreach map, then return to the case.

## 3. Persistence

Saves use `SaveLoad.SaveSlot` / `LoadSlot`. The party and investigation patch travel in the standard envelope. Campaign progress and shell restore state live in the v2 `campaign` and `shell` payload sections. `GameShell` requires an explicit `saveDirectory` and persists its shared LCG state as `shell.rng_state`.

## 4. Godot presentation

- Dark charcoal / iron panels, lantern-gold accents, parchment text.
- No external paid assets.
- `Game2D.tscn` is the default main scene: the isometric rebuild over the same `GameShell`.
- During Hub and Case exploration the isometric room fills the viewport. The player selects a retinue member and clicks a walkable tile to walk there. Choices live on NPCs, props, and doors, and fire only when the walker is adjacent; a distant click walks to an adjacent tile first. Gold interaction tiles are not drawn. Hovering a person keeps the hover circle and tooltip and does not highlight the tile behind them. A conversation opens a collapsible right-side panel; narrative outcomes use a dismissible drawer whose dismiss control is labelled `Close`. If a Lantern-Spark reroll is still pending after the drawer is dismissed, the exploration HUD shows `Lantern-Spark Reroll` so the player can reopen the drawer and spend it. The Safe House downtime/station panel has a header `Close` button and still closes with `Esc`. Title, chargen, load, save, loadout, spend XP, and epilogue stay full-screen overlays. Battle uses `CombatHud2D`.
- `Shell.tscn` remains the secondary text-shell.
- `EmberreachPlaythroughSuite.tscn` drives the real `Shell.tscn` campaign UI headlessly.

## 5. Tests

`tests/VesperInquest.Tests/GameShellTests.cs` drives Title → Character Creation → Case 1 → Downtime Hub → Tactical Skirmish → Save/Load → Cases 2–3 → Epilogue without a window.

`tests/VesperInquest.Tests/EmberreachPlaythroughTests.cs` is the automated Emberreach playthrough suite. It runs in CI on every PR through `dotnet run --project tests/VesperInquest.Tests` and walks chargen kits, the Magister dialogue submenu, Safe House return, Loadout, all three cases, and tactical combat.

`godot/EmberreachPlaythroughSuite.tscn` boots the real `Shell.tscn` UI headlessly and clicks the same campaign controls. `godot/Game2DPlaythroughSuite.tscn` boots the default `Game2D.tscn` cold-start path and drives chargen, dialogue, skill tests, Save/Load v2, exploration, and the isometric board. `godot/Game2DRealInputSuite.tscn` repeats the Game2D walk with real viewport mouse and keyboard events, layout checks, screenshot capture, and multi-seed fuzzing (`design/19-game2d-real-input-playtest.md`). `godot/Run Playthrough Test.bat` runs the two method-driven suites.

## 5.1 Blind-playtester CLI for `@QA Bot`

`@QA Bot` can audit UX, prose, and clarity without a GUI:

```
# Interactive: prints only the player-facing screen and numbered actions
dotnet run --project src/VesperInquest.Playtester

# Full-run transcript: chargen, Magister's Study, Safe House, Loadout, a case, and a tactical battle
dotnet run --project src/VesperInquest.Playtester -- --auto-transcript --seed 42
```

Interactive mode accepts a choice index or `q` to quit. Auto-transcript writes Markdown of every screen a first-time player would see.

## 6. Out of scope

Hit locations, the Wound Severity track, UI duplication, and edits to locked combat / data files.

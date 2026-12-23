# Godot C# UI Shell Spec

Lanternfall's playable front-end is a Godot 4.8 Mono Control shell over a
headless C# controller. Rules stay in the existing engines. The shell does
not duplicate Python and does not change combat, character, or data-loader
files.

## 1. Layers

| Layer | Location | Role |
|---|---|---|
| Controller / view-models | `src/Lanternfall.Core/Shell/` | Pure C# game loop. Testable with `dotnet run --project tests/Lanternfall.Tests`. |
| Godot views | `godot/Shell.tscn`, `godot/Scripts/Shell.cs` | Thin Control scenes that render view-models and forward clicks. |
| Engines | existing `CharGen`, `Downtime`, `Campaign`, `CaseEngine`, `TacticalGrid`, `TacticalLoop`, `SaveLoad` | Authoritative rules. |

`GameShell` is BCL-only. It has no Godot dependency.

## 2. Screens

1. **Title** — Start New Emberreach Campaign, Load Saved Game, Quick Tactical Skirmish.
2. **Character Creation** — Name, homeworld, background, career, rolled or point-buy stats, skill/talent choices, wounds / Lantern-Spark / omen rolls. Builds a `CellParty`, `CampaignHubState`, and `CampaignRunState`.
3. **Case Runner** — Scene title and grounded prose, Subtlety, clues, Lantern-Sparks, gated choices labelled with the skill name only. Target numbers stay hidden. Resolved investigation choices leave the list. A failed test with Sparks remaining offers one Lantern-Spark reroll. After each choice the shell shows the outcome narrative, not raw roll math. Completing a case records the ending on the Emberreach Arc and moves to downtime or the epilogue.
4. **Safe House Hub** — Tier, Influence, Subtlety, Heat, five faction standings, party wounds / Hollow-Taint / Mental Fracture, upgrade / install, downtime assignments, resolve cycle, launch next case.
5. **Tactical Grid** — Intro and objective banner, tile board with YOU / ally / numbered hostile callsigns, active-turn and selected-target marks, cover legend and tile tooltips, combatant roster with target buttons, round and turn-order strip, plain-English combat log, enemy turns auto-advanced after End Turn, and a Return to Case button on victory or defeat.
6. **Epilogue** — Campaign close title and summary, then return to Title.

Pending case encounters open the tactical screen on the matching Emberreach map, then return to the case.

## 3. Persistence

Saves use `SaveLoad.SaveSlot` / `LoadSlot`. The party and investigation patch travel in the standard envelope. Campaign progress is stored in `encounter_log` so the existing save schema stays unchanged.

## 4. Godot presentation

- Dark charcoal / iron panels, lantern-gold accents, parchment text.
- No external paid assets.
- Existing `Main.tscn` Silent Bell world and `PlaythroughSuite.tscn` stay intact.
- Project main scene is the new shell so opening the Godot project starts the campaign UI.

## 5. Tests

`tests/Lanternfall.Tests/GameShellTests.cs` drives Title → Character Creation → Case 1 → Downtime Hub → Tactical Skirmish → Save/Load → Cases 2–3 → Epilogue without a window.

## 6. Out of scope

Hit locations, critical injury tables, Python UI duplication, and edits to locked combat / data files.

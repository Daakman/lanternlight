# Game2D real-input playtest

`Game2DPlaythroughSuite.tscn` still drives the isometric campaign through
scene methods. `Game2DRealInputSuite.tscn` walks the same `Game2D.tscn`
front-end with viewport mouse and keyboard events so blocked clicks,
hover hitboxes, clipped panels, and off-screen buttons fail in automation.

## What it covers

- Safe House exploration, station panel, and header `Close`
- Hover and click on Magister Ivelle and study props, then the on-map action popup
- Collapsible conversation panel, including the check that it stays collapsed in free exploration
- Skill checks, outcome drawer labels, hidden target numbers, and the `Lantern-Spark Reroll` HUD button
- Save/load round-trip
- Tactical combat through movement, cover, action economy, attack/reload/aim/modes, enemy turns, and reactions
- Layout sanity: visible buttons stay inside the viewport and are not covered by another `Control`
- Multi-seed fuzz walking of exploration, dialogue, stations, rerolls, save/load, and combat

The suite writes `playtest-artifacts/report.json`. Visual runs also write
numbered PNGs such as `screenshots/1280x720/01_safe_house.png` and
`screenshots/1920x1080/07_tactical_combat.png`.
Headless runs skip PNG writes when the viewport has no texture and still
run every input, layout, and fuzz assertion.

## Fast headless mode

Linux:

```
godot/run_real_input_playtest.sh
```

Windows:

```
godot\Run Real Input Playtest.bat
```

Useful flags: `--mode=walk`, `--mode=fuzz`, `--seed=42`,
`--resolution=1920x1080`, `--both-resolutions`, `--fuzz-seeds=2`,
`--fuzz-steps=36`. The same values can be set with
`LANTERNFALL_PLAYTEST_WIDTH`, `LANTERNFALL_PLAYTEST_HEIGHT`,
`LANTERNFALL_PLAYTEST_RESOLUTION`, `LANTERNFALL_FUZZ_SEEDS`,
`LANTERNFALL_FUZZ_STEPS`, `LANTERNFALL_SCREENSHOT_DIR`, and
`LANTERNFALL_REPORT`.

## Visual screenshot mode

Linux software rendering:

```
godot/run_real_input_playtest.sh --visual --resolution=1280x720
```

The Linux runner uses `xvfb-run` and `--rendering-driver opengl3` when a
display is not already available. Windows visual mode:

```
powershell -File godot\run_real_input_playtest.ps1 -Visual -Width 1920 -Height 1080
```

`--deep` raises the fuzz seed count and step budget for a local box run.

Set `GODOT_EXE` if the runner cannot find a Godot 4.8 Mono binary.

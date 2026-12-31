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
`VESPER_PLAYTEST_WIDTH`, `VESPER_PLAYTEST_HEIGHT`,
`VESPER_PLAYTEST_RESOLUTION`, `VESPER_FUZZ_SEEDS`,
`VESPER_FUZZ_STEPS`, `VESPER_SCREENSHOT_DIR`, and
`VESPER_REPORT`. The pre-rename prefix is still honoured as a fallback
when a `VESPER_` name is unset or empty, so existing settings keep
working.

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

## Fuzz hardening

The deterministic walkthrough stays strict: a missing or disabled button
there still fails. Random fuzz steps validate targets before acting and
record a `SKIP` with a reason when a target is unknown, stale, on the wrong
screen, or blocked.

The fuzz report separates skips, harness errors, and game errors, with the
step, seed, and screen. An exception raised only in tester code is a harness
error; the walk continues, and stops that seed after five consecutive harness
errors. Exceptions raised in game code, layout failures, and softlocks are
game errors and fail the seed. A stuck warning is reported when five battles
or sixty steps pass without leaving the same campaign scene.

Before the seed loop, fuzz mode sends invalid IDs and wrong-screen actions
directly to the game on isolated shells and checks that the game rejects them
without exceptions or state changes. During the walk it also checks that the
harness skips invalid targets and that the UI ignores exploration input during
combat and dialogue.

Known game bugs are listed in `InvalidActionProbes.KnownIssues` and printed as
`KNOWN GAME BUG` on every run. New failures, and known bugs that change or
stop reproducing, fail the run. Set `VESPER_FUZZ_STRICT=1` to fail on
known bugs as well. Remove an entry from that list when the game bug is fixed.

The blind playtester runs the same probes:

```
dotnet run --project src/VesperInquest.Playtester -- --fuzz --seed 42 --fuzz-seeds 8 --steps 200
```

The shared fuzz support lives in `src/VesperInquest.Playtester/FuzzSupport.cs`
and is linked into the Godot project and the test suite.

## Mouse coordinates and content stretch

The harness picks click points in viewport (canvas) coordinates. PushInput
treats event positions as window coordinates unless told otherwise, and
Input.WarpMouse uses window pixels. With content stretch on, the window is
larger than the 1280x720 viewport, so the harness maps each point through
the viewport final transform before sending it. With stretch off that
transform is the identity. The exit-label pixel check reads the captured
image, which is in window pixels, and maps label rectangles the same way.

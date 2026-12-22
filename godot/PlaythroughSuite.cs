using Godot;
using System;
using System.Collections.Generic;
using System.Threading.Tasks;

/// <summary>
/// Multi-strategy UI playthrough suite: boots a fresh Main per run
/// and drives the real UI through many paths of "The Silent Bell"
/// (stances, investigation routes, approaches, failure branches,
/// timeouts). Skill values are forced to 95/5 where a branch must
/// be exercised deterministically; elsewhere runs are outcome-
/// tolerant. Run: godot/Run Playthrough Test.bat
/// Exit code 0 = all strategies passed, 1 = at least one failed.
/// </summary>
public partial class PlaythroughSuite : Node3D
{
    private static async Task Intro(UiHarness h)
    {
        await h.OpenPanel("intro");
        await h.Press("Ask about the silent bell");
        await h.ScenePress("Ask Ostrane why you were chosen");
        await h.ScenePress("Ask about the rest of your retinue");
        await h.ScenePress("Ask Ostrane what happens if you fail tonight");
        await h.ScenePress("Take the dataslate");
        h.Assert(h.Scene == "safehouse", $"intro -> {h.Scene}");
    }

    private static async Task Wardrobe(UiHarness h, string button, bool isSkill, string expectedOutfit)
    {
        await h.OpenPanel("safehouse");
        await h.Press("Open the wardrobe");
        if (isSkill) { h.SetSkill("sleight_of_hand", 95); await h.TrySkill(button); }
        else await h.ScenePress(button);
        h.Assert(h.Outfit == expectedOutfit, $"outfit is {h.Outfit}, expected {expectedOutfit}");
        await h.ScenePress("Close the wardrobe and leave");
        h.Assert(h.Scene == "safehouse", "wardrobe -> " + h.Scene);
    }

    private static void DebriefAssert(UiHarness h)
    {
        h.Assert(h.PanelOpen, $"no endgame panel (scene={h.Scene})");
        var text = h.PanelText();
        h.Assert(text.Contains("Debrief") || text.Contains("==="),
            $"endgame panel unexpected: {text[..Math.Min(80, text.Length)]}");
    }

    private static async Task Endgame(UiHarness h, string? aftermathAction = null, bool aftermathIsSkill = false)
    {
        if (h.Scene == "aftermath")
        {
            if (aftermathIsSkill) await h.TrySkill(aftermathAction!);
            else await h.ScenePress(aftermathAction ?? "Hand her over to Ostrane");
        }
        DebriefAssert(h);
    }

    private static async Task DocksTokenPlay(UiHarness h)
    {
        await h.TrySkill("Search the crates");
        if (!h.HasClue("bell_token")) { GD.Print("  (crates failed; granting bell_token as setup)"); h.GrantClue("bell_token"); }
        await h.TrySkill("Show the bell token");
        if (!h.HasClue("smuggling_route")) { GD.Print("  (token play failed; granting smuggling_route as setup)"); h.GrantClue("smuggling_route"); }
    }

    private static async Task Undercover(UiHarness h)
    {
        await Intro(h);
        await Wardrobe(h, "Put on the dockhand's clothes", isSkill: true, "dockhand");
        await h.Travel("to_docks", "docks");
        await h.ScenePress("Work undercover");
        await DocksTokenPlay(h);
        await h.Travel("to_archive", "archive");
        await h.TrySkill("Work the machine ledger");
        await h.Travel("to_informant", "informant");
        await h.ScenePress("Show her the bell-shaped token");
        await h.Travel("to_chapel", "chapel");
        await h.TrySkill("Listen at the chapel door");
        await h.ScenePress("Move on the store-room now");
        await h.ScenePress("Knock and parley");
        if (h.PanelOpen) await h.RerollLoop();
        if (h.Scene == "chapel_approach") await h.ScenePress("Charge straight in");
        await Endgame(h);
        h.Assert(h.HasClue("culprit_name"), "undercover run should find culprit_name");
    }

    private static async Task Authority(UiHarness h)
    {
        await Intro(h);
        await Wardrobe(h, "Put on the operational Lanternate dress", isSkill: false, "uniform");
        await h.Travel("to_docks", "docks");
        await h.ScenePress("Present your Lanternate credentials");
        h.SetSkill("interrogation", 95);
        await h.TrySkill("Interrogate the dock foreman");
        await DocksTokenPlay(h);
        await h.Travel("to_archive", "archive");
        h.SetSkill("diplomacy", 95);
        await h.TrySkill("Present the route to the archivist");
        if (!h.HasClue("ledger_entry")) h.GrantClue("ledger_entry");
        await h.Travel("to_docks", "docks");
        await h.TrySkill("Show the ledger entry to the workers");
        h.Assert(h.HasFlag("informant_willing"), "showing the ledger should set informant_willing");
        await h.Travel("to_informant", "informant");
        await h.ScenePress("Trade the ledger entry for her name");
        h.Assert(h.HasClue("culprit_name"), "authority run should find culprit_name");
        // The authority route is long; reset the clock so the chapel
        // phase tests UI coverage, not time pressure (budget is 10h).
        h.SetHours(0);
        await h.Travel("to_chapel", "chapel");
        h.SetSkill("lore_fall", 95);
        await h.TrySkill("Study the chalk mark on the chapel exterior");
        h.Assert(h.HasClue("fall_mark"), "authority run should find fall_mark");
        await h.ScenePress("Move on the store-room now");
        await h.ScenePress("Charge straight in");
        h.SetSkill("interrogation", 95);
        await Endgame(h, "Interrogate Sister Corva", aftermathIsSkill: true);
    }

    private static async Task FallMarkAndSneak(UiHarness h)
    {
        await Intro(h);
        await h.Travel("to_docks", "docks");
        await h.ScenePress("Present your Lanternate credentials");
        await DocksTokenPlay(h);
        await h.Travel("to_archive", "archive");
        await h.TrySkill("Hand-copy the ledger by eye");
        if (!h.HasClue("ledger_entry")) h.GrantClue("ledger_entry");
        h.SetSkill("lore_fall", 95);
        await h.TrySkill("Study the chalk mark by the chapel door");
        h.Assert(h.HasClue("fall_mark"), "fall-mark run should find fall_mark in the archive");
        await h.Travel("to_chapel", "chapel");
        h.SetSkill("awareness", 95);
        await h.TrySkill("Search the chapel porch");
        await h.TrySkill("Listen at the chapel door");
        await h.ScenePress("Move on the store-room now");
        h.SetSkill("mobility", 95);
        await h.ScenePress("Slip in unseen");
        await Endgame(h);
    }

    private static async Task CrewConfrontationCalm(UiHarness h)
    {
        await Intro(h);
        await h.Travel("to_docks", "docks");
        // In the default outfit the dock gate offers this shortcut.
        await h.ScenePress("Go back and change into the wardrobe first");
        h.Assert(h.Scene == "safehouse", $"prepare_first -> {h.Scene}");
        await h.Travel("to_docks", "docks");
        h.ForceNearFail("intimidation", "fel");
        await h.ScenePress("Demand answers, loudly");
        if (h.Scene == "crew_confrontation")
        {
            h.SetSkill("diplomacy", 95);
            await h.TrySkill("Calm the crew down");
            h.Assert(h.Scene == "docks", $"calm crew -> {h.Scene}");
        }
        else
        {
            // The 1-in-100 success: the route is yours instead.
            h.Assert(h.HasClue("smuggling_route"), $"demand -> {h.Scene} without smuggling_route");
        }
        await h.ScenePress("Back to the safehouse");
        await h.OpenPanel("safehouse");
        await h.Press("Read your notebook");
        h.Assert(h.PanelText().Contains("--- Notebook ---"), "notebook panel did not open");
        await h.Press("Back to the safehouse");
        await h.OpenPanel("safehouse");
        await h.Press("Save and quit");
        h.Assert(!h.PanelOpen, "panel should close after save/quit");
    }

    private static async Task CrewFight(UiHarness h)
    {
        await Intro(h);
        await h.Travel("to_docks", "docks");
        h.ForceNearFail("intimidation", "fel");
        await h.ScenePress("Demand answers, loudly");
        if (h.Scene == "crew_confrontation")
        {
            await h.ScenePress("Fight the crew");
            h.Assert(h.Scene == "docks" || h.Scene == "safehouse",
                $"workers fight ended in {h.Scene} (expected docks on win, safehouse on loss)");
        }
        else
        {
            h.Assert(h.HasClue("smuggling_route"), $"demand -> {h.Scene} without smuggling_route");
        }
    }

    private static async Task CrewRetreat(UiHarness h)
    {
        await Intro(h);
        await h.Travel("to_docks", "docks");
        h.ForceNearFail("intimidation", "fel");
        await h.ScenePress("Demand answers, loudly");
        if (h.Scene == "crew_confrontation")
        {
            await h.ScenePress("Retreat to the safehouse");
            h.Assert(h.Scene == "safehouse", $"retreat -> {h.Scene}");
        }
        else
        {
            h.Assert(h.HasClue("smuggling_route"), $"demand -> {h.Scene} without smuggling_route");
        }
    }

    private static async Task ParleyWin(UiHarness h)
    {
        await Intro(h);
        await h.Travel("to_docks", "docks");
        await h.ScenePress("Present your Lanternate credentials");
        await DocksTokenPlay(h);
        await h.Travel("to_informant", "informant");
        await h.ScenePress("Show her the bell-shaped token");
        await h.Travel("to_chapel", "chapel");
        await h.ScenePress("Move on the store-room now");
        h.SetSkill("diplomacy", 95);
        await h.ScenePress("Knock and parley");
        h.Assert(h.Scene == "__debrief__", $"parley with diplomacy 95 -> {h.Scene}, expected __debrief__");
        DebriefAssert(h);
    }

    private static async Task MidnightNotebook(UiHarness h)
    {
        await Intro(h);
        await h.Travel("to_docks", "docks");
        await h.ScenePress("Present your Lanternate credentials");
        await DocksTokenPlay(h);
        h.SetHours(23.9);
        await h.Travel("to_archive", "midnight");
        await h.ScenePress("Present your notebook to Ostrane");
        h.Assert(h.Scene == "__debrief__", $"midnight notebook -> {h.Scene}");
        DebriefAssert(h);
    }

    private static async Task MidnightSayNothing(UiHarness h)
    {
        await Intro(h);
        h.SetHours(23.9);
        await h.Travel("to_docks", "midnight");
        await h.ScenePress("Say nothing");
        h.Assert(h.Scene == "__debrief__", $"midnight say-nothing -> {h.Scene}");
        DebriefAssert(h);
    }

    private static async Task InformantOutfitsRoster(UiHarness h)
    {
        await Intro(h);
        await Wardrobe(h, "Put on the combat armour", isSkill: false, "armour");
        await Wardrobe(h, "Put on the pilgrim's robes", isSkill: false, "pilgrim");
        await Wardrobe(h, "Put on the dockhand's clothes", isSkill: true, "dockhand");
        await h.Travel("to_docks", "docks");
        await h.ScenePress("Work undercover");
        h.SetSkill("diplomacy", 95);
        await h.TrySkill("Persuade the workers to talk");
        h.Assert(h.HasFlag("informant_willing"), "bribe should set informant_willing");
        await h.Travel("to_informant", "informant");
        await h.TrySkill("Persuade her with promises");
        h.Assert(h.HasClue("culprit_name"), "persuading the informant should give culprit_name");
        await h.ScenePress("Back to the safehouse");
        await h.OpenPanel("safehouse");
        await h.Press("Change active acolyte");
        await h.Press("2.");
        h.Assert(h.ActiveIndex == 1, $"active acolyte is {h.ActiveIndex}, expected 1");
        await h.ScenePress("Confront the chapel store-room now");
        h.Assert(h.Scene == "chapel_approach", $"safehouse confront -> {h.Scene}");
        await h.ScenePress("Charge straight in");
        await Endgame(h);
    }

    private static async Task SoftPersuasion(UiHarness h)
    {
        await Intro(h);
        await Wardrobe(h, "Put on the dockhand's clothes", isSkill: true, "dockhand");
        await h.Travel("to_docks", "docks");
        await h.ScenePress("Work undercover");
        h.SetSkill("diplomacy", 95);
        await h.TrySkill("Persuade the workers to talk");
        h.Assert(h.HasClue("bell_token"), "bribe should give bell_token");
        await h.Travel("to_archive", "archive");
        await h.TrySkill("Work the machine ledger");
        await h.Travel("to_informant", "informant");
        h.SetSkill("intimidation", 95);
        await h.TrySkill("Press her hard");
        h.Assert(h.HasClue("culprit_name"), "pressing the informant should give culprit_name");
        // No route/fall-mark, so the chapel gate is locked -- confront
        // from the safehouse on the strength of the name instead.
        await h.ScenePress("Back to the safehouse");
        await h.ScenePress("Confront the chapel store-room now");
        h.Assert(h.Scene == "chapel_approach", $"safehouse confront -> {h.Scene}");
        await h.ScenePress("Charge straight in");
        await Endgame(h, "Press Sister Corva hard", aftermathIsSkill: true);
    }

    private static async Task PauseMenu(UiHarness h)
    {
        await Intro(h);
        h.Assert(!h.PauseMenuVisible, "pause menu should start hidden");
        h.SetPauseMenu(true);
        await h.Frames();
        h.Assert(h.PauseMenuVisible, "pause menu did not open");
        h.Assert(!h.PlayerInputEnabled, "player input should be blocked while paused");
        h.SetPauseMenu(false);
        await h.Frames();
        h.Assert(!h.PauseMenuVisible, "pause menu did not close");
        h.Assert(h.PlayerInputEnabled, "player input should be restored after resume");
    }

    // The only strategy that actually walks: WASD + E, no teleporting.
    // Spawn is (0, 48); Ostrane's hotspot is (-32, -19.2) and the
    // wardrobe's is (-57.6, -46.4), both within the 38 px radius.
    private static async Task WalkTheSafehouse(UiHarness h)
    {
        // Still in the intro scene, so Ostrane's hotspot is live.
        await h.OpenPanel("intro");
        await h.Press("Ask about the silent bell");
        await h.HoldKey(Key.W, 0.95);
        await h.HoldKey(Key.A, 0.15);
        await h.PressKey(Key.E);
        h.Assert(h.PanelOpen, "walking to Ostrane and pressing E should open the intro panel");
        await h.Press("Take the dataslate");
        h.Assert(h.Scene == "safehouse", $"accepting the assignment -> {h.Scene}");
        // Accepting teleported the player back to the spawn (0, 48).
        await h.HoldKey(Key.W, 1.3);
        await h.HoldKey(Key.A, 0.8);
        await h.PressKey(Key.E);
        h.Assert(h.Scene == "wardrobe", $"walking to the wardrobe and pressing E -> {h.Scene}");
    }

    public override async void _Ready()
    {
        var strategies = new List<(string Name, Func<UiHarness, Task> Run)>
        {
            ("walk the safehouse", WalkTheSafehouse),
            ("pause menu", PauseMenu),
            ("undercover", Undercover),
            ("authority", Authority),
            ("fall-mark + sneak", FallMarkAndSneak),
            ("crew confrontation: calm", CrewConfrontationCalm),
            ("crew fight", CrewFight),
            ("crew retreat", CrewRetreat),
            ("parley win", ParleyWin),
            ("midnight: notebook", MidnightNotebook),
            ("midnight: say nothing", MidnightSayNothing),
            ("informant + outfits + roster", InformantOutfitsRoster),
            ("soft persuasion", SoftPersuasion),
        };
        var failures = 0;
        foreach (var (name, run) in strategies)
        {
            UiHarness? harness = null;
            try
            {
                harness = await UiHarness.Boot(this);
                await run(harness);
                await harness.LogStress();
                GD.Print($"SUITE OK: {name}");
            }
            catch (Exception e)
            {
                failures++;
                GD.Print($"SUITE FAIL: {name}: {e.Message}");
            }
            finally
            {
                harness?.Dispose();
            }
        }
        if (failures == 0)
        {
            GD.Print("SUITE ALL PASSED");
            GetTree().Quit(0);
        }
        else
        {
            GD.Print($"SUITE FAILED: {failures}/{strategies.Count} strategies failed");
            GetTree().Quit(1);
        }
    }
}

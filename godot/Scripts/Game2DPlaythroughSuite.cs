using Godot;
using Lanternfall.Core;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

/// <summary>
/// Headless Game2D playthrough: boots Game2D.tscn, finishes chargen,
/// walks Pier Nine into the Cinder Warehouse fight, and drives the
/// isometric board through tile clicks, target clicks, the action bar,
/// and Dodge/Parry. Exit code 0 = all strategies passed.
/// </summary>
public partial class Game2DPlaythroughSuite : Control
{
    static readonly Regex OddsLeak = new(
        @"target\s+\d|\b\d+\s*%|\bodds\b|difficulty\s*[+\-−]?\d",
        RegexOptions.IgnoreCase);

    static async Task ChargenAndCaseOverlay(Game2DUiHarness h)
    {
        await h.FinishCharGen("Enforcer kit");
        h.Assert(h.Shell.Party!.Members[0].Snapshot.EquippedWeapon == "enforcer_rifle", "enforcer kit did not equip");
        var text = h.VisibleText();
        h.Assert(!OddsLeak.IsMatch(text), "chargen/case leaked odds: " + text);
        h.Assert(h.ButtonLabels().Any(label => label.Contains("[Travel →")), "travel choice unmarked");
        foreach (var label in h.ButtonLabels())
            h.Assert(!OddsLeak.IsMatch(label), "choice leaked odds: " + label);
        h.Assert(!Regex.IsMatch(text.Replace("cellar", ""), @"\bcell\b", RegexOptions.IgnoreCase), "player-facing cell wording");
        h.Assert(h.Ui.ExploreVisible, "isometric exploration room was not shown");
        h.Assert(h.Ui.Explore.View.Width > 0, "exploration room dimensions missing");
        h.Assert(h.Ui.Explore.TokenCount > 0, "retinue tokens missing from the study");
        h.Assert(h.Shell.Seed == 42, "playthrough seed was not deterministic");
        h.Assert(h.ButtonLabels().Any(label => label.Contains("Speak with Magister Ivelle")), "NPC conversation opener missing");
        h.Assert(!h.ButtonLabels().Any(label => label.StartsWith("Ask why")), "NPC questions leaked onto the scene");
    }

    static async Task SafeHouseAndLoadout(Game2DUiHarness h)
    {
        await h.FinishCharGen();
        await h.Press("Safe House");
        h.Assert(h.Screen == ShellScreen.Hub, "Safe House button did not open the hub");
        var text = h.VisibleText();
        h.Assert(text.Contains("Influence"), "Influence missing");
        h.Assert(text.Contains("Leave the Safe House"), "Leave missing");
        h.Assert(text.Contains("Acolyte Bren"), "Bren missing from roster");
        h.Assert(h.Ui.ExploreVisible, "Safe House isometric room was not shown");
        h.Assert(h.Ui.Explore.View.RoomId == "emberreach_safehouse" || h.Ui.Explore.View.Name.Contains("Safe House"), "Safe House room id missing");
        await h.Press("Inspect Loadout");
        h.Assert(h.VisibleText().Contains("Weapon:"), "safe house loadout missing weapon");
        await h.Press("Return to the Safe House");
        await h.Press("Spend Experience");
        h.Assert(h.Screen == ShellScreen.SpendXp, "Spend Experience did not open");
        await h.Press("Return to the Safe House");
        await h.Press("Save Game");
        h.Assert(h.Screen == ShellScreen.Save, "Save Game did not open");
        await h.Press("Back");
        await h.Press("Leave the Safe House");
        h.Assert(h.Screen == ShellScreen.Case, "Leave did not return to the case");
        h.Assert(h.Ui.ExploreVisible, "case room missing after leaving the Safe House");
    }

    static async Task WarehouseBoardCombat(Game2DUiHarness h)
    {
        await h.FinishCharGen();
        h.Assert(h.Ui.ExploreVisible, "study room missing before travel");
        var travel = h.Ui.Explore.View.Interactables.FirstOrDefault(item => item.Kind == "exit" || item.Label.Contains("[Travel"));
        if (travel is not null)
            await h.ClickExplore(travel.X, travel.Y);
        if (h.Screen == ShellScreen.Case && h.Shell.Case().SceneId == "magister_briefing")
            await h.Choose("[Travel → Pier Nine]");
        else
            h.Assert(h.Shell.Case().SceneTitle.Contains("Pier Nine") || h.VisibleText().Contains("Pier Nine"), "travel hotspot did not reach Pier Nine");
        h.Assert(h.Ui.ExploreVisible, "Pier Nine room missing");
        await h.Choose("plain clothes");
        h.ForceRoll(1);
        await h.Choose("Search the pilings");
        await h.Choose("Follow the ash-stain");
        h.ForceRoll(1);
        await h.Choose("missing tally");
        await h.Choose("Leave for the cinder warehouse");
        await h.Press("Kick the warehouse doors");
        h.Assert(h.Screen == ShellScreen.Battle, "warehouse fight did not open");
        var intro = h.VisibleText();
        h.Assert(intro.Contains("Objective") || intro.Contains("Callsigns") || intro.Contains("Enter the confrontation"), "combat transition banner missing: " + intro);
        await h.ConfirmBattleIntro();
        h.Assert(h.Ui.BoardVisible, "isometric board was not shown");
        h.Assert(h.Ui.Board.View.Width > 0 && h.Ui.Board.View.Height > 0, "board dimensions missing");
        h.Assert(h.Ui.Board.TokenCount > 0, "unit tokens missing");
        h.Assert(h.Ui.Board.View.Tiles.Any(tile => tile.Impassable), "walls missing from board view");
        h.Assert(h.Ui.Board.View.Tiles.Any(tile => tile.HalfCover || tile.FullCover), "cover props missing");
        var hud = h.VisibleText();
        h.Assert(hud.Contains("Combat Log"), "combat log missing");
        h.Assert(hud.Contains("Retinue"), "retinue strip missing");
        h.Assert(h.Ui.Hud.HotbarLabels().Any(label => label.Contains("Attack")), "Attack hotbar missing");
        h.Assert(h.Ui.Hud.HotbarLabels().Any(label => label.Contains("Aim")), "Aim hotbar missing");
        h.Assert(h.Ui.Hud.HotbarLabels().Any(label => label.Contains("Reload")), "Reload hotbar missing");
        h.Assert(h.Ui.Hud.HotbarLabels().Any(label => label.Contains("Semi-Auto")), "Semi-Auto Burst missing for the enforcer rifle");
        h.Assert(h.Ui.Hud.HotbarLabels().Any(label => label.Contains("Overwatch") || label.Contains("End Turn")), "hotbar incomplete");
        h.Assert(h.VisibleText().Contains("Ammo:"), "clip ammo count missing");
        h.Assert(h.VisibleText().Contains("Half") || h.VisibleText().Contains("Reaction"), "action economy missing");

        if (!h.Shell.Battle().PlayerTurn && !h.Shell.Battle().PendingReaction)
            h.Shell.StepAiUntilPlayer();
        if (h.Shell.Battle().PendingReaction)
            await h.React(h.Shell.Battle().CanParry ? "parry" : "dodge");

        if (h.Shell.Battle().PlayerTurn)
        {
            var actor = TacticalLoop.CurrentCombatant(h.Shell.Encounter!)!;
            var beforeX = actor.X;
            var beforeY = actor.Y;
            var reachable = h.Shell.ReachableMoveTiles();
            h.Assert(reachable.Count > 0, "no reachable tiles on player turn");
            h.Assert(h.Ui.Board.View.Tiles.Any(tile => tile.Reachable), "reachable overlay missing");
            var dest = reachable.First(tile => h.Shell.Encounter!.Board.UnitAt(tile.X, tile.Y) is null);
            await h.ClickTile(dest.X, dest.Y);
            actor = h.Shell.Encounter!.Combatants[actor.Id];
            h.Assert(actor.X != beforeX || actor.Y != beforeY, "tile click did not move the active unit");
        }

        if (h.Screen == ShellScreen.Battle && h.Shell.Battle().PlayerTurn && !h.Shell.Battle().PendingReaction)
        {
            var attackable = h.Shell.AttackableEnemyIds();
            if (attackable.Count > 0)
            {
                var before = h.Shell.Battle().ActionBudget;
                await h.ClickTarget(attackable[0]);
                var after = h.VisibleText();
                h.Assert(h.Shell.Battle().ActionBudget != before || h.Shell.Battle().PendingReaction || h.Screen != ShellScreen.Battle || after.Contains("HIT") || after.Contains("MISS") || after.Contains("Dodge") || after.Contains("Attack"),
                    "target click did not resolve an attack");
            }
            else
            {
                await h.Hotbar("aim");
            }
        }

        if (h.Screen == ShellScreen.Battle && h.Shell.Battle().PendingReaction)
        {
            var prompt = h.VisibleText();
            h.Assert(prompt.Contains("Dodge") || prompt.Contains("Take the Hit"), "reaction modal missing: " + prompt);
            await h.React(h.Shell.Battle().CanParry ? "parry" : "dodge");
        }

        if (h.Screen == ShellScreen.Battle && h.Shell.Encounter is { Status: "active" } && h.Shell.Battle().PlayerTurn)
        {
            await h.Hotbar("end_turn");
        }

        await h.FightToEnd();
        h.Assert(h.Screen == ShellScreen.Case, "victory/defeat did not return to the case");
        h.Assert(!h.Ui.BoardVisible, "board stayed visible after returning to the case");
        h.Assert(h.Ui.ExploreVisible, "exploration room did not return after combat");
        await h.Press("Safe House");
        h.Assert(h.Screen == ShellScreen.Hub, "Safe House did not open after combat");
        h.Assert(h.Ui.ExploreVisible, "Safe House room missing after combat");
    }

    public override async void _Ready()
    {
        var strategies = new List<(string Name, Func<Game2DUiHarness, Task> Run)>
        {
            ("chargen overlay and case choices", ChargenAndCaseOverlay),
            ("safe house and loadout overlays", SafeHouseAndLoadout),
            ("pier nine warehouse isometric combat", WarehouseBoardCombat),
        };
        var failures = 0;
        foreach (var (name, run) in strategies)
        {
            Game2DUiHarness? harness = null;
            try
            {
                harness = await Game2DUiHarness.Boot(this);
                await run(harness);
                GD.Print($"GAME2D SUITE OK: {name}");
            }
            catch (Exception e)
            {
                failures++;
                GD.Print($"GAME2D SUITE FAIL: {name}: {e.Message}");
            }
            finally
            {
                harness?.Dispose();
            }
        }
        if (failures == 0)
        {
            GD.Print("GAME2D SUITE ALL PASSED");
            GetTree().Quit(0);
        }
        else
        {
            GD.Print($"GAME2D SUITE FAILED: {failures}/{strategies.Count} strategies failed");
            GetTree().Quit(1);
        }
    }
}

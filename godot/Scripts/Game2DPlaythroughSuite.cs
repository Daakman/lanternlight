using Godot;
using VesperInquest.Core;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

/// <summary>
/// Headless Game2D playthrough: boots the default Game2D.tscn cold-start
/// path, finishes chargen, walks dialogue, skill tests, Save/Load v2,
/// Pier Nine into the Cinder Warehouse fight, and drives the isometric
/// board through tile clicks, target clicks, the action bar, and
/// Dodge/Parry. Exit code 0 = all strategies passed.
/// </summary>
public partial class Game2DPlaythroughSuite : Control
{
    static readonly Regex OddsLeak = new(
        @"target\s+\d|\b\d+\s*%|\bodds\b|difficulty\s*[+\-−]?\d",
        RegexOptions.IgnoreCase);

    static async Task ColdStartTitle(Game2DUiHarness h)
    {
        h.Assert(h.Screen == ShellScreen.Title, "cold start did not open the title screen");
        h.Assert(h.Shell.Seed == 42, "playthrough seed was not deterministic");
        var labels = h.ButtonLabels();
        h.Assert(labels.Any(label => label.Contains("Start New Emberreach Campaign")), "New Game missing");
        h.Assert(labels.Any(label => label.Contains("Load Saved Game")), "Load Saved Game missing");
        h.Assert(labels.Any(label => label.Contains("Quick Tactical Skirmish")), "Quick Tactical Skirmish missing");
        h.Assert(labels.Any(label => label == "Quit"), "Quit missing from title");
        h.Assert(!h.Ui.ExploreVisible && !h.Ui.BoardVisible, "title screen showed a board");
        var text = h.VisibleText();
        h.Assert(!Regex.IsMatch(text.Replace("cellar", ""), @"\bcell\b", RegexOptions.IgnoreCase), "title leaked cell wording");
        h.Assert(!text.Contains("res://Shell.tscn"), "title leaked the developer scene path");
        h.Assert(!text.Contains("text-shell"), "title leaked the text-shell developer note");
        await h.ResizeWindow(1280, 720);
        h.Assert(h.ButtonLabels().Any(label => label.Contains("Start New Emberreach Campaign")), "1280x720 title lost New Game");
        await h.ResizeWindow(1920, 1080);
        h.Assert(h.ButtonLabels().Any(label => label.Contains("Start New Emberreach Campaign")), "1920x1080 title lost New Game");
        await h.ResizeWindow(1280, 720);
    }

    static async Task ChargenAndCaseOverlay(Game2DUiHarness h)
    {
        await h.FinishCharGen("Enforcer kit");
        await h.ResizeWindow(1280, 720);
        h.Assert(h.Shell.Party!.Members[0].Snapshot.EquippedWeapon == "enforcer_rifle", "enforcer kit did not equip");
        var text = h.VisibleText();
        h.Assert(!OddsLeak.IsMatch(text), "chargen/case leaked odds: " + text);
        h.Assert(h.Ui.Explore.View.Interactables.Any(item => item.Label.Contains("[Travel →")), "travel choice unmarked");
        foreach (var label in h.ButtonLabels())
            h.Assert(!OddsLeak.IsMatch(label), "choice leaked odds: " + label);
        h.Assert(!Regex.IsMatch(text.Replace("cellar", ""), @"\bcell\b", RegexOptions.IgnoreCase), "player-facing cell wording");
        h.Assert(h.Ui.ExploreVisible, "isometric exploration room was not shown");
        h.Assert(h.Ui.Explore.View.Width > 0, "exploration room dimensions missing");
        h.Assert(h.Ui.Explore.TokenCount > 0, "retinue tokens missing from the study");
        h.Assert(h.Shell.Seed == 42, "playthrough seed was not deterministic");
        h.Assert(h.Ui.Explore.View.Interactables.Any(item => item.Label.Contains("Speak with Magister Ivelle") || item.Label.Contains("Magister Ivelle")), "NPC conversation opener missing");
        h.Assert(!h.ButtonLabels().Any(label => label.StartsWith("Ask why")), "NPC questions leaked onto the scene");
        h.Assert(h.Ui.ExplorationSidebarCollapsed, "exploration sidebar stayed open");
        h.Assert(!h.Ui.MapClickBlocked(), "a full-rect Stop control blocked the exploration map: " + h.Ui.FirstBlockingFullRect());
        await h.ResizeWindow(1920, 1080);
        h.Assert(h.Ui.ExploreVisible, "exploration room vanished after 1920x1080 resize");
        h.Assert(h.Ui.Explore.View.Interactables.Any(item => item.Label.Contains("[Travel →")), "travel choice missing after resize");
        await h.ResizeWindow(1280, 720);
    }

    static async Task MagisterDialogue(Game2DUiHarness h)
    {
        await h.FinishCharGen();
        h.Assert(h.Ui.Explore.View.Actors.Any(actor => actor.Name.Contains("Magister Ivelle")),
            "Magister Ivelle token missing: " + string.Join(" | ", h.Ui.Explore.View.Actors.Select(actor => actor.Name)));
        h.Assert(h.Ui.Explore.View.Actors.Count(actor => actor.Name == "Acolyte Bren") == 1,
            "Magister's Study spawned Acolyte Bren more than once: " + string.Join(" | ", h.Ui.Explore.View.Actors.Select(actor => actor.Name)));
        h.Assert(h.Ui.ExplorationSidebarCollapsed, "sidebar was open before speaking");
        var upright = h.Ui.ExploreActorUprightPoint("Magister Ivelle");
        await h.ClickExploreWorld(upright.X, upright.Y);
        h.Assert(h.Ui.ActionPopupVisible, "clicking Ivelle's upright body did not open the on-map action popup");
        h.Assert(h.Ui.ExplorationSidebarCollapsed, "sidebar opened before the conversation started");
        h.Assert(h.ButtonLabels().Any(label => label.Contains("Speak with Magister Ivelle")),
            "Speak with Magister Ivelle missing: " + string.Join(" | ", h.ButtonLabels()));
        await h.Press("Speak with Magister Ivelle");
        var opened = h.VisibleText();
        h.Assert(h.Ui.ConversationPanelVisible, "conversation panel did not open");
        h.Assert(opened.Contains("Conversation with Magister Ivelle"), "dialogue submenu did not open");
        var greeting = h.Shell.Case().DialoguePrompt;
        h.Assert(greeting.Contains("Ivelle does not rise"), "Ivelle greeting missing from DialoguePrompt: " + greeting);
        h.Assert(CountOccurrences(opened, greeting) == 1, "opening dialogue duplicated the greeting: " + opened);
        h.Assert(string.IsNullOrEmpty(h.Shell.Case().OutcomeNarrative), "opening dialogue left a duplicate outcome: " + h.Shell.Case().OutcomeNarrative);
        await h.Press("Ask why Pier Nine matters");
        var after = h.VisibleText();
        h.Assert(after.Contains("Ivelle taps the warrant"), "Ivelle's answer was not visible: " + after);
        h.Assert(after.Contains("Pier Nine"), "Ivelle's answer omitted Pier Nine: " + after);
        h.Assert(h.ButtonLabels().Any(label => label.Contains("Step back")), "step back missing");
        foreach (var label in h.ButtonLabels())
            h.Assert(!OddsLeak.IsMatch(label), "dialogue choice leaked odds: " + label);
        await h.Press("Finish speaking / Step back");
        h.Assert(h.Shell.Case().SceneId == "magister_briefing", "did not return to the study");
        h.Assert(h.Ui.ExplorationSidebarCollapsed, "sidebar stayed open after leaving conversation");
        h.Assert(!h.Ui.ConversationPanelVisible, "conversation panel stayed open after step back");
        h.Assert(h.Ui.Explore.View.Interactables.Any(item => item.Label.Contains("Speak with Magister Ivelle") || item.Label.Contains("Magister Ivelle")), "dialogue opener missing after step back");
    }

    static async Task SkillTestRerollAndResolvedChoices(Game2DUiHarness h)
    {
        await h.FinishCharGen();
        await h.Choose("[Travel → Pier Nine]");
        await h.Choose("plain clothes");
        h.Assert(!h.Ui.Explore.View.Interactables.Any(item => item.Label.Contains("plain clothes")), "resolved brief stayed visible");
        await h.DismissOutcome();
        h.ForceRoll(100);
        await h.Press("Search the pilings");
        var failed = h.VisibleText();
        h.Assert(failed.Contains("river takes the sample"), "failure flavour missing: " + failed);
        h.Assert(!OddsLeak.IsMatch(failed), "failed test leaked odds: " + failed);
        h.Assert(h.Shell.Case().PendingReroll, "failed test did not offer a Lantern-Spark reroll");
        h.Assert(h.ButtonLabels().Any(label => label.Contains("Lantern-Spark")), "Lantern-Spark reroll button missing");
        h.Assert(h.ContinueButtonCount() <= 1, "outcome drawer showed duplicate Continue buttons after a failed test");
        h.ForceRoll(1);
        await h.Press("Lantern-Spark");
        var success = h.VisibleText();
        h.Assert(success.Contains("ash clings"), "reroll success flavour missing: " + success);
        h.Assert(!h.Ui.Explore.View.Interactables.Any(item => item.Label.Contains("Search the pilings")), "resolved search stayed visible");
        h.Assert(h.Ui.ExploreVisible, "Pier Nine room missing after the skill test");
    }

    static async Task SaveLoadRoundTrip(Game2DUiHarness h)
    {
        await h.FinishCharGen();
        var scene = h.Shell.Case().SceneId;
        var lead = h.Shell.Party!.Members[0].Name;
        await h.Press("Save Game");
        h.Assert(h.Screen == ShellScreen.Save, "Save Game did not open from the case");
        if (h.ButtonLabels().Any(label => label.Contains("Overwrite slot_1")))
            await h.Press("Overwrite slot_1");
        else
            await h.Press("Save to slot_1");
        h.AssertSaveV2("slot_1");
        await h.Press("Safe House");
        await h.Press("Return to Title");
        h.Assert(h.Screen == ShellScreen.Title, "Return to Title did not leave the Safe House");
        h.Assert(h.Shell.Title().CanLoad, "title Load stayed disabled after a v2 save");
        await h.Press("Load Saved Game");
        await h.Press("Load slot_1");
        h.Assert(h.Screen == ShellScreen.Case, "v2 load did not restore the case: " + h.Screen + " " + h.Shell.LastError);
        h.Assert(h.Shell.Party!.Members[0].Name == lead, "v2 load lost the lead acolyte");
        h.Assert(h.Shell.Case().SceneId == scene, "v2 load restored the wrong scene");
        h.Assert(h.Ui.ExploreVisible, "exploration room missing after v2 load");
    }

    static async Task SafeHouseAndLoadout(Game2DUiHarness h)
    {
        await h.FinishCharGen();
        await h.Press("Safe House");
        h.Assert(h.Screen == ShellScreen.Hub, "Safe House button did not open the hub");
        var text = h.VisibleText();
        h.Assert(text.Contains("Sway"), "Sway missing");
        h.Assert(h.Ui.Explore.View.Interactables.Any(item => item.Action == "leave" || item.Label.Contains("Leave")), "Leave missing");
        h.Assert(h.Ui.ExploreVisible, "Safe House isometric room was not shown");
        h.Assert(h.Ui.Explore.View.RoomId == "emberreach_safehouse", "Safe House room id missing");
        h.Assert(h.Ui.ExplorationSidebarCollapsed, "Safe House sidebar stayed open");
        h.Assert(!h.Ui.MapClickBlocked(), "a full-rect Stop control blocked the Safe House map: " + h.Ui.FirstBlockingFullRect());
        var downtime = h.Ui.Explore.View.Interactables.FirstOrDefault(item => item.Action == "downtime");
        h.Assert(downtime is not null, "Downtime board hotspot missing");
        await h.ClickExplore(downtime!.X, downtime.Y);
        h.Assert(h.Ui.ActionPopupVisible, "Downtime board click did not open an action popup");
        await h.Press("Downtime");
        h.Assert(h.Screen == ShellScreen.Hub, "Downtime board did not keep the Safe House open");
        h.Assert(h.VisibleText().Contains("Downtime action"), "Downtime board did not show downtime options");
        h.Assert(h.Ui.StationPanelVisible, "Safe House station panel did not open");
        h.Assert(h.ButtonLabels().Any(label => label == "Close"), "Safe House station Close button missing");
        var station = h.VisibleText();
        var hub = h.Shell.Hub();
        var locked = hub.Upgrades.Where(upgrade => !upgrade.Enabled && !hub.Installed.Contains(upgrade.Id)).ToList();
        h.Assert(locked.Count > 0, "starting Safe House had no locked upgrades");
        foreach (var upgrade in locked)
        {
            h.Assert(station.Contains($"{upgrade.Label} (locked)"), "locked upgrade missing locked label: " + upgrade.Label);
            h.Assert(!station.Contains($"{upgrade.Label} (installed)"), "locked upgrade shown as installed: " + upgrade.Label);
        }
        await h.Press("Inspect Loadout");
        h.Assert(h.VisibleText().Contains("Weapon:"), "safe house loadout missing weapon");
        await h.Press("Return to the Safe House");
        await h.Press("Spend Experience");
        h.Assert(h.Screen == ShellScreen.SpendXp, "Spend Experience did not open");
        h.Assert(h.VisibleText().Contains("XP"), "Spend Experience summary missing");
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
        h.Assert(h.Screen == ShellScreen.Case, "travel left the case screen");
        if (h.Shell.Case().SceneId == "magister_briefing")
            await h.Choose("[Travel → Pier Nine]");
        h.Assert(h.Shell.Case().SceneTitle.Contains("Pier Nine"), "travel hotspot did not reach Pier Nine: " + h.Shell.Case().SceneTitle);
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
        h.Assert(intro.Contains("Enter the confrontation"), "combat transition banner missing: " + intro);
        h.Assert(intro.Contains("Objective"), "combat objective missing: " + intro);
        h.Assert(intro.Contains("Callsigns"), "combat callsigns missing: " + intro);
        h.Assert(h.Ui.BattleIntroVisible, "combat intro was not visible");
        var introActor = TacticalLoop.CurrentCombatant(h.Shell.Encounter!)!;
        var introX = introActor.X;
        var introY = introActor.Y;
        var introBudget = h.Shell.Battle().ActionBudget;
        var introReachable = h.Shell.ReachableMoveTiles();
        var introTile = introReachable.Count > 0
            ? introReachable[0]
            : (h.Shell.Battle().Tiles.First(tile => tile.UnitId == introActor.Id).X,
               h.Shell.Battle().Tiles.First(tile => tile.UnitId == introActor.Id).Y);
        await h.ClickTile(introTile.X, introTile.Y);
        introActor = h.Shell.Encounter!.Combatants[introActor.Id];
        h.Assert(h.Ui.BattleIntroVisible, "board click dismissed the combat intro");
        h.Assert(introActor.X == introX && introActor.Y == introY, "board click moved a unit while the combat intro was open");
        h.Assert(h.Shell.Battle().ActionBudget == introBudget, "board click spent actions while the combat intro was open");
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
        h.Assert(h.Ui.Hud.HotbarLabels().Any(label => label.Contains("Volley")), "Volley missing for the enforcer rifle");
        h.Assert(h.Ui.Hud.HotbarLabels().Any(label => label.Contains("Overwatch")), "Overwatch hotbar missing");
        h.Assert(h.Ui.Hud.HotbarLabels().Any(label => label.Contains("Disengage")), "Disengage hotbar missing");
        h.Assert(h.Ui.Hud.HotbarLabels().Any(label => label.Contains("End Turn")), "End Turn hotbar missing");
        h.Assert(h.VisibleText().Contains("Ammo:"), "clip ammo count missing");
        h.Assert(h.VisibleText().Contains("Half"), "Half action economy missing");
        h.Assert(h.VisibleText().Contains("Reaction"), "Reaction economy missing");
        var combatHud = h.VisibleText();
        h.Assert(combatHud.Contains(h.Shell.Battle().CombatLogHeader), "combat log header missing: " + combatHud);
        h.Assert(!combatHud.Contains(" takes a turn."), "2D combat log repeated the turn header: " + combatHud);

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

        if (h.Screen == ShellScreen.Battle && h.Shell.Battle().PlayerTurn && !h.Shell.Battle().PendingReaction
            && h.Shell.Battle().HalfActionsLeft > 0)
        {
            var attackable = h.Shell.AttackableEnemyIds();
            var attack = h.Shell.Battle().Actions.FirstOrDefault(action => action.Id == "attack");
            if (attackable.Count > 0 && attack is { Enabled: true })
            {
                var before = h.Shell.Battle().ActionBudget;
                await h.ClickTarget(attackable[0]);
                var after = h.VisibleText();
                h.Assert(h.Shell.Battle().ActionBudget != before
                    || h.Shell.Battle().PendingReaction
                    || h.Screen != ShellScreen.Battle
                    || after.Contains("HIT")
                    || after.Contains("MISS")
                    || after.Contains("fires at")
                    || after.Contains("strikes"),
                    "target click did not resolve an attack: " + after);
            }
            else
            {
                var aim = h.Shell.Battle().Actions.FirstOrDefault(action => action.Id == "aim");
                h.Assert(aim is { Enabled: true }, "Aim was not available after the opening move");
                await h.Hotbar("aim");
            }
        }

        if (h.Screen == ShellScreen.Battle && h.Shell.Battle().PendingReaction)
        {
            var prompt = h.VisibleText();
            h.Assert(prompt.Contains("Dodge"), "Dodge missing from reaction modal: " + prompt);
            h.Assert(prompt.Contains("Take the Hit"), "Take the Hit missing from reaction modal: " + prompt);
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
        await h.Press("Spend Experience");
        h.Assert(h.Screen == ShellScreen.SpendXp, "post-combat Spend Experience did not open");
        var spend = h.VisibleText();
        h.Assert(spend.Contains("XP"), "post-combat XP summary missing: " + spend);
        var xp = h.Shell.SpendXp();
        var characteristic = xp.Characteristics.FirstOrDefault(option => option.Enabled);
        var skill = xp.Skills.FirstOrDefault(option => option.Enabled);
        var talent = xp.Talents.FirstOrDefault(option => option.Enabled);
        if (characteristic is not null)
            await h.Press("Advance " + characteristic.Label);
        else if (skill is not null)
            await h.Press("Train " + skill.Label);
        else if (talent is not null)
            await h.Press("Buy " + talent.Label);
        else
            h.Assert(false, "post-combat Spend Experience had no affordable advance");
        await h.Press("Return to the Safe House");
        await h.Press("Return to Title");
        h.Assert(h.Screen == ShellScreen.Title, "post-combat Return to Title failed");
    }

    static async Task HubSaveLoadRoundTrip(Game2DUiHarness h)
    {
        await h.FinishCharGen();
        await h.Press("Safe House");
        h.Assert(h.Screen == ShellScreen.Hub, "Safe House did not open before the hub save");
        var lead = h.Shell.Party!.Members[0].Name;
        var hubName = h.Shell.Hub().SafehouseName;
        await h.Press("Save Game");
        h.Assert(h.Screen == ShellScreen.Save, "Save Game did not open from the Safe House");
        if (h.ButtonLabels().Any(label => label.Contains("Overwrite slot_2")))
            await h.Press("Overwrite slot_2");
        else
            await h.Press("Save to slot_2");
        h.AssertSaveV2("slot_2");
        h.Assert(h.Screen == ShellScreen.Hub, "saving from the Safe House did not return to the hub: " + h.Screen);
        await h.Press("Return to Title");
        h.Assert(h.Screen == ShellScreen.Title, "Return to Title did not leave the Safe House");
        h.Assert(h.Shell.Title().CanLoad, "title Load stayed disabled after a hub v2 save");
        await h.Press("Load Saved Game");
        await h.Press("Load slot_2");
        h.Assert(h.Screen == ShellScreen.Hub, "hub v2 load did not restore the Safe House: " + h.Screen + " " + h.Shell.LastError);
        h.Assert(h.Shell.Party!.Members[0].Name == lead, "hub v2 load lost the lead acolyte");
        h.Assert(h.Shell.Hub().SafehouseName == hubName, "hub v2 load restored the wrong Safe House");
        h.Assert(h.Ui.ExploreVisible, "Safe House room missing after hub v2 load");
        h.Assert(h.Ui.Explore.View.RoomId == "emberreach_safehouse", "hub v2 load showed the wrong room");
        h.Assert(h.Ui.Explore.View.Interactables.Any(item => item.Action == "downtime"), "hub v2 load did not restore the Downtime board");
    }

    static async Task DisengageHotbarAction(Game2DUiHarness h)
    {
        await OpenWarehouseFight(h);
        h.Assert(h.Ui.Hud.HotbarLabels().Any(label => label.Contains("Disengage")), "Disengage hotbar missing");
        await ReachPlayerTurn(h);
        h.Assert(h.Shell.Battle().PlayerTurn, "could not reach a player turn for Disengage");
        var engaged = await CloseToMelee(h);
        h.Assert(engaged, "could not engage a hostile to test Disengage");
        await ReachPlayerTurn(h);
        var actor = TacticalLoop.CurrentCombatant(h.Shell.Encounter!)!;
        if (!IsEngaged(h) || actor.HalfActionsLeft < 1)
        {
            if (h.Shell.Battle().PlayerTurn)
                await h.Hotbar("end_turn");
            h.Assert(await CloseToMelee(h), "could not re-engage a hostile with a Half Action left");
            await ReachPlayerTurn(h);
            actor = TacticalLoop.CurrentCombatant(h.Shell.Encounter!)!;
        }
        var ready = 0;
        while (ready++ < 12 && h.Screen == ShellScreen.Battle && h.Shell.Encounter is { Status: "active" }
            && (!IsEngaged(h) || TacticalLoop.CurrentCombatant(h.Shell.Encounter)!.HalfActionsLeft < 1))
        {
            if (h.Shell.Battle().PlayerTurn)
                await h.Hotbar("end_turn");
            h.Assert(await CloseToMelee(h), "could not re-engage a hostile with a Half Action left");
            await ReachPlayerTurn(h);
        }
        actor = TacticalLoop.CurrentCombatant(h.Shell.Encounter!)!;
        h.Assert(IsEngaged(h), "active unit was not engaged before Disengage");
        h.Assert(actor.HalfActionsLeft >= 1, "active unit had no Half Action left for Disengage");
        var beforeX = actor.X;
        var beforeY = actor.Y;
        var halves = actor.HalfActionsLeft;
        await h.Hotbar("disengage");
        h.Assert(h.Shell.Battle().PendingAction == "disengage", "Disengage hotbar did not arm a pending Disengage");
        var reachable = h.Shell.ReachableMoveTiles();
        h.Assert(reachable.Count > 0, "Disengage had no reachable destination tiles");
        var dest = reachable
            .Where(tile => h.Shell.Encounter!.Board.UnitAt(tile.X, tile.Y) is null)
            .OrderByDescending(tile => DistanceToNearestFoe(h, tile.X, tile.Y))
            .First();
        await h.ClickTile(dest.X, dest.Y);
        actor = h.Shell.Encounter!.Combatants[actor.Id];
        h.Assert(actor.X != beforeX || actor.Y != beforeY, "Disengage destination click did not move the active unit");
        h.Assert(actor.HalfActionsLeft < halves, "Disengage did not spend a Half Action");
        h.Assert(h.Shell.Battle().PendingAction != "disengage", "Disengage stayed pending after the destination click");
        var log = string.Join(" | ", h.Shell.Battle().CombatLog);
        h.Assert(log.Contains("disengages to"), "Disengage did not write a disengage log line: " + log);
        h.Assert(!h.Shell.Battle().PendingReaction, "Disengage provoked a reaction");
        h.Assert(h.VisibleText().Contains("disengages to"), "2D combat log omitted the Disengage move");
    }

    static async Task OpenWarehouseFight(Game2DUiHarness h)
    {
        await h.FinishCharGen();
        var travel = h.Ui.Explore.View.Interactables.FirstOrDefault(item => item.Kind == "exit" || item.Label.Contains("[Travel"));
        if (travel is not null)
            await h.ClickExplore(travel.X, travel.Y);
        h.Assert(h.Screen == ShellScreen.Case, "travel left the case screen");
        if (h.Shell.Case().SceneId == "magister_briefing")
            await h.Choose("[Travel → Pier Nine]");
        h.Assert(h.Shell.Case().SceneTitle.Contains("Pier Nine"), "did not reach Pier Nine");
        await h.Choose("plain clothes");
        h.ForceRoll(1);
        await h.Choose("Search the pilings");
        await h.Choose("Follow the ash-stain");
        h.ForceRoll(1);
        await h.Choose("missing tally");
        await h.Choose("Leave for the cinder warehouse");
        await h.Press("Kick the warehouse doors");
        h.Assert(h.Screen == ShellScreen.Battle, "warehouse fight did not open");
        await h.ConfirmBattleIntro();
        h.Assert(h.Ui.BoardVisible, "isometric board was not shown");
    }

    static async Task ReachPlayerTurn(Game2DUiHarness h)
    {
        var guard = 0;
        while (h.Screen == ShellScreen.Battle && h.Shell.Encounter is { Status: "active" } && guard++ < 48)
        {
            if (h.Shell.Battle().PendingReaction)
            {
                await h.React(h.Shell.Battle().CanParry ? "parry" : "dodge");
                continue;
            }
            if (!h.Shell.Battle().PlayerTurn)
            {
                h.Shell.StepAiUntilPlayer();
                await h.Frames(2);
                continue;
            }
            return;
        }
    }

    static async Task<bool> CloseToMelee(Game2DUiHarness h)
    {
        var guard = 0;
        while (h.Screen == ShellScreen.Battle && h.Shell.Encounter is { Status: "active" } && guard++ < 48)
        {
            await ReachPlayerTurn(h);
            if (h.Screen != ShellScreen.Battle || h.Shell.Encounter is not { Status: "active" })
                return false;
            if (IsEngaged(h))
                return true;
            var reachable = h.Shell.ReachableMoveTiles()
                .Where(tile => h.Shell.Encounter!.Board.UnitAt(tile.X, tile.Y) is null)
                .OrderBy(tile => DistanceToNearestFoe(h, tile.X, tile.Y))
                .ToList();
            if (reachable.Count > 0)
            {
                await h.ClickTile(reachable[0].X, reachable[0].Y);
                continue;
            }
            if (h.Shell.Battle().PlayerTurn)
                await h.Hotbar("end_turn");
        }
        return IsEngaged(h);
    }

    static bool IsEngaged(Game2DUiHarness h)
    {
        if (h.Shell.Encounter is null) return false;
        var actor = TacticalLoop.CurrentCombatant(h.Shell.Encounter);
        if (actor is null || !actor.Alive || actor.Wounds <= 0) return false;
        foreach (var other in h.Shell.Encounter.Combatants.Values)
        {
            if (!other.Alive || other.Wounds <= 0 || other.Faction == actor.Faction) continue;
            if (Chebyshev(actor.X, actor.Y, other.X, other.Y) <= 1)
                return true;
        }
        return false;
    }

    static int DistanceToNearestFoe(Game2DUiHarness h, int x, int y)
    {
        var best = int.MaxValue;
        if (h.Shell.Encounter is null) return best;
        var actor = TacticalLoop.CurrentCombatant(h.Shell.Encounter);
        foreach (var other in h.Shell.Encounter.Combatants.Values)
        {
            if (!other.Alive || other.Wounds <= 0) continue;
            if (actor is not null && other.Faction == actor.Faction) continue;
            best = Math.Min(best, Chebyshev(x, y, other.X, other.Y));
        }
        return best;
    }

    static int Chebyshev(int ax, int ay, int bx, int by) => Math.Max(Math.Abs(ax - bx), Math.Abs(ay - by));

    static async Task MapLayerExplorationReachability(Game2DUiHarness h)
    {
        await h.FinishCharGen();
        h.Assert(!h.Ui.MapClickBlocked(), "exploration map clicks were blocked: " + h.Ui.FirstBlockingFullRect());
        h.Assert(h.Ui.ExplorationSidebarCollapsed, "case exploration sidebar was not collapsed");
        foreach (var choice in h.Shell.Case().Choices.Where(choice => !choice.IsReroll))
        {
            var bound = h.Ui.Explore.View.Interactables.Any(item =>
                item.ChoiceId == choice.Id
                || item.Label.Contains(choice.Label, StringComparison.OrdinalIgnoreCase)
                || choice.Label.Contains(item.Label, StringComparison.OrdinalIgnoreCase));
            h.Assert(bound, "case choice was not reachable from the map: " + choice.Label);
        }
        await h.Press("Safe House");
        h.Assert(h.Screen == ShellScreen.Hub, "Safe House did not open from exploration");
        foreach (var action in new[] { "loadout", "spend_xp", "save", "leave", "downtime" })
            h.Assert(h.Ui.Explore.View.Interactables.Any(item => item.Action == action), "Safe House action missing from the map: " + action);
        await h.Press("Leave the Safe House");
        h.Assert(h.Screen == ShellScreen.Case, "Leave did not return to the case");
        h.AssertEveryChoiceReachable();
    }

    static void AssertNoDuplicateContinue(Game2DUiHarness h, string context)
    {
        h.Assert(h.ContinueButtonCount() <= 1, context + " showed duplicate Continue buttons: " + string.Join(" | ", h.ButtonLabels()));
    }

    static async Task LanternSparkRerollSurvivesDrawerDismiss(Game2DUiHarness h)
    {
        await h.FinishCharGen();
        await h.Choose("[Travel → Pier Nine]");
        await h.Choose("plain clothes");
        await h.DismissOutcome();
        h.ForceRoll(100);
        await h.Press("Search the pilings");
        h.Assert(h.Shell.Case().PendingReroll, "failed test did not offer a Lantern-Spark reroll");
        h.Assert(h.Ui.OutcomeDrawerVisible, "failed test did not open the outcome drawer");
        h.Assert(h.ButtonLabels().Any(label => label.Contains("Lantern-Spark")), "Lantern-Spark reroll button missing from the drawer");
        AssertNoDuplicateContinue(h, "failed skill-check drawer");
        await h.Press("Close");
        h.Assert(!h.Ui.OutcomeDrawerVisible, "Close did not dismiss the outcome drawer");
        h.Assert(h.Shell.Case().PendingReroll, "dismissing the drawer spent or cleared the Lantern-Spark reroll");
        h.Assert(h.Ui.RerollRecoverVisible, "Lantern-Spark Reroll recover control missing after dismissing the drawer");
        h.Assert(h.ButtonLabels().Any(label => label == "Lantern-Spark Reroll"), "Lantern-Spark Reroll button missing from the exploration HUD");
        h.Assert(!h.Ui.MapClickBlocked(), "reroll recover control blocked the exploration map: " + h.Ui.FirstBlockingFullRect());
        await h.Press("Lantern-Spark Reroll");
        h.Assert(h.Ui.OutcomeDrawerVisible, "Lantern-Spark Reroll did not reopen the outcome drawer");
        h.Assert(!h.Ui.RerollRecoverVisible, "recover control stayed visible after reopening the drawer");
        h.Assert(h.ButtonLabels().Any(label => label.Contains("Spend Lantern-Spark")), "reopened drawer lost the Lantern-Spark reroll");
        h.ForceRoll(1);
        await h.Press("Spend Lantern-Spark");
        h.Assert(!h.Shell.Case().PendingReroll, "Lantern-Spark reroll stayed pending after it was spent");
        h.Assert(!h.Ui.RerollRecoverVisible, "recover control stayed visible after the reroll was spent");
        h.Assert(h.VisibleText().Contains("ash clings"), "reroll success flavour missing after recovering the drawer");
    }

    static async Task SafeHouseStationCloseButton(Game2DUiHarness h)
    {
        await h.FinishCharGen();
        await h.Press("Safe House");
        h.Assert(h.Screen == ShellScreen.Hub, "Safe House button did not open the hub");
        var downtime = h.Ui.Explore.View.Interactables.FirstOrDefault(item => item.Action == "downtime");
        h.Assert(downtime is not null, "Downtime board hotspot missing");
        await h.ClickExplore(downtime!.X, downtime.Y);
        await h.Press("Downtime");
        h.Assert(h.Ui.StationPanelVisible, "Downtime board did not open the Safe House station panel");
        h.Assert(h.VisibleText().Contains("Downtime action"), "station panel omitted downtime options");
        h.Assert(h.ButtonLabels().Any(label => label == "Close"), "Safe House station Close button missing");
        h.Assert(!h.Ui.ExplorationSidebarCollapsed, "station panel did not expand the Safe House sidebar");
        await h.Press("Close");
        h.Assert(!h.Ui.StationPanelVisible, "Close did not hide the Safe House station panel");
        h.Assert(h.Screen == ShellScreen.Hub, "Close left the Safe House");
        h.Assert(h.Ui.ExploreVisible, "Close did not return to the isometric Safe House map");
        h.Assert(h.Ui.Explore.View.RoomId == "emberreach_safehouse", "Close showed the wrong room");
        h.Assert(h.Ui.ExplorationSidebarCollapsed, "Safe House sidebar stayed open after Close");
        h.Assert(!h.Ui.MapClickBlocked(), "a full-rect Stop control blocked the Safe House map after Close: " + h.Ui.FirstBlockingFullRect());
        h.Assert(h.Ui.Explore.View.Interactables.Any(item => item.Action == "downtime"), "Downtime board missing after Close");
    }

    static async Task ChooseCaseId(Game2DUiHarness h, string choiceId)
    {
        var choice = h.Shell.Case().Choices.FirstOrDefault(row => row.Id == choiceId);
        h.Assert(choice is not null, "case choice missing: " + choiceId + " available: " + string.Join(" | ", h.Shell.Case().Choices.Select(row => row.Id)));
        await h.Choose(choice!.Label);
        if (h.Ui.OutcomeDrawerVisible)
        {
            AssertNoDuplicateContinue(h, "outcome drawer after " + choiceId);
            if (h.ButtonLabels().Any(label => label == "Continue"))
                h.Assert(h.ButtonLabels().Any(label => label == "Close"), "advancing Continue appeared without a distinct Close after " + choiceId);
        }
    }

    static async Task OutcomeDrawerContinueButtonsStayUnique(Game2DUiHarness h)
    {
        await h.FinishCharGen();
        await h.Choose("[Travel → Pier Nine]");
        if (h.Ui.OutcomeDrawerVisible)
            AssertNoDuplicateContinue(h, "travel outcome drawer");
        await h.DismissOutcome();
        await ChooseCaseId(h, "take_quiet_brief");
        h.Assert(h.Ui.OutcomeDrawerVisible, "plain-clothes outcome drawer missing");
        AssertNoDuplicateContinue(h, "plain-clothes outcome drawer");
        h.Assert(h.ButtonLabels().Any(label => label == "Close"), "outcome drawer Close button missing");
        await h.DismissOutcome();
        h.ForceRoll(100);
        await h.Press("Search the pilings");
        h.Assert(h.Ui.OutcomeDrawerVisible, "failed search outcome drawer missing");
        AssertNoDuplicateContinue(h, "failed search outcome drawer");
        h.Assert(h.ButtonLabels().Any(label => label == "Close"), "failed search drawer Close missing");
        await h.Press("Close");
        await h.Press("Lantern-Spark Reroll");
        h.ForceRoll(1);
        await h.Press("Spend Lantern-Spark");
        AssertNoDuplicateContinue(h, "successful reroll outcome drawer");
        await h.DismissOutcome();
        await ChooseCaseId(h, "follow_ash_stain");
        await ChooseCaseId(h, "decode_ash_ledger");
        await ChooseCaseId(h, "tally_to_warehouse");
        await ChooseCaseId(h, "infiltrate_stacks");
        await ChooseCaseId(h, "warehouse_to_shrine");
        await ChooseCaseId(h, "read_rite");
        await ChooseCaseId(h, "shrine_to_confrontation");
        await ChooseCaseId(h, "quiet_purge");
        h.Assert(h.Shell.Case().Completed, "quiet purge did not complete the case");
        h.Assert(h.Ui.OutcomeDrawerVisible, "case ending drawer missing");
        AssertNoDuplicateContinue(h, "case ending drawer");
        h.Assert(h.ButtonLabels().Any(label => label == "Close"), "case ending drawer Close missing");
        await h.Press("Close");
        h.Assert(!h.Ui.OutcomeDrawerVisible, "Close did not dismiss the case ending drawer");
        AssertNoDuplicateContinue(h, "dismissed case ending");
        h.AssertEveryChoiceReachable();
    }

    static async Task SaveViaUi(Game2DUiHarness h, string slot)
    {
        await h.Press("Save Game");
        h.Assert(h.Screen == ShellScreen.Save, "Save Game did not open for arrival test");
        if (h.ButtonLabels().Any(label => label.Contains("Overwrite " + slot)))
            await h.Press("Overwrite " + slot);
        else
            await h.Press("Save to " + slot);
        h.AssertSaveV2(slot);
        h.Assert(h.Screen == ShellScreen.Case, "saving did not return to the case: " + h.Screen);
    }

    static void AssertSavedArrival(Game2DUiHarness h, string slot, bool dismissed, string scene)
    {
        using var doc = JsonDocument.Parse(h.ReadSaveJson(slot));
        var shell = doc.RootElement.GetProperty("payload").GetProperty("shell");
        h.Assert(shell.TryGetProperty("arrival_dismissed", out var flag) && flag.GetBoolean() == dismissed,
            $"saved arrival_dismissed mismatch for {slot}");
        h.Assert(shell.TryGetProperty("arrival_scene_id", out var id) && id.GetString() == scene,
            $"saved arrival_scene_id mismatch for {slot}");
    }

    static async Task ArrivalBannerSurvivesDrawerTileRefreshAndSave(Game2DUiHarness h)
    {
        await h.FinishCharGenWithoutBrenDecision();
        var prose = h.Shell.Case().Prose;
        h.Assert(!string.IsNullOrEmpty(prose), "arrival prose missing");
        h.Assert(h.Ui.ExploreHud.NoticeVisible, "arrival notice panel not visible after Begin");
        h.Assert(h.Ui.ExploreNotice == prose, "arrival banner did not show scene prose: " + h.Ui.ExploreNotice);
        h.Assert(h.Ui.OutcomeDrawerVisible, "arrival drawer missing after Begin");
        await h.Press("Close");
        h.Assert(!h.Ui.OutcomeDrawerVisible, "first drawer Close did not dismiss the drawer");
        h.Assert(h.Ui.ExploreNotice == prose, "closing the drawer hid the arrival banner: " + h.Ui.ExploreNotice);
        var empty = h.Ui.Explore.View.Tiles.FirstOrDefault(tile =>
            !tile.Impassable
            && h.Ui.Explore.View.InteractableAt(tile.X, tile.Y) is null
            && !h.Ui.Explore.View.Actors.Any(actor => actor.X == tile.X && actor.Y == tile.Y));
        h.Assert(empty is not null, "no empty tile to click");
        await h.ClickExplore(empty!.X, empty.Y);
        h.Assert(h.Ui.ExploreNotice == prose, "clicking an empty tile hid the arrival banner: " + h.Ui.ExploreNotice);
        h.Ui.Refresh();
        await h.Frames(2);
        h.Assert(h.Ui.ExploreNotice == prose, "UI refresh hid the arrival banner: " + h.Ui.ExploreNotice);
        await SaveViaUi(h, "slot_3");
        h.Assert(h.Ui.ExploreNotice == prose, "opening/saving hid the arrival banner: " + h.Ui.ExploreNotice);
        await h.Press("Dismiss");
        h.Assert(h.Ui.ExploreNotice != prose, "Dismiss did not hide the arrival banner");
        h.Ui.Refresh();
        await h.Frames(2);
        h.Assert(h.Ui.ExploreNotice != prose, "arrival banner came back after Dismiss");
    }

    static async Task DismissedArrivalStaysDismissedAfterFreshLoad(Game2DUiHarness h)
    {
        await h.FinishCharGenWithoutBrenDecision();
        var prose = h.Shell.Case().Prose;
        h.Assert(h.Ui.ExploreNotice == prose, "arrival banner missing before dismiss");
        await h.Press("Dismiss");
        h.Assert(h.Ui.ExploreNotice != prose, "Dismiss did not hide the arrival banner");
        await SaveViaUi(h, "slot_3");
        AssertSavedArrival(h, "slot_3", dismissed: true, scene: "magister_briefing");
        var fresh = await h.RebootFresh();
        try
        {
            await fresh.Press("Load Saved Game");
            await fresh.Press("Load slot_3");
            fresh.Assert(fresh.Screen == ShellScreen.Case, "fresh load did not restore the case: " + fresh.Screen);
            fresh.Assert(fresh.Shell.ArrivalDismissed, "fresh load lost the dismissed arrival state");
            fresh.Assert(fresh.Shell.ArrivalSceneId == "magister_briefing", "fresh load lost the arrival scene");
            fresh.Assert(fresh.Ui.ExploreNotice != prose, "dismissed arrival banner reappeared after fresh load: " + fresh.Ui.ExploreNotice);
            // Travel is gated on the Bren duty decision, which the
            // no-decision chargen path deliberately leaves open.
            fresh.Shell.ChooseCase("take_bren_along");
            fresh.Ui.Refresh();
            await fresh.Frames(2);
            await fresh.Choose("[Travel → Pier Nine]");
            fresh.Assert(fresh.Shell.Case().SceneId != "magister_briefing", "travel did not leave the study");
            fresh.Assert(fresh.Ui.ExploreNotice == fresh.Shell.Case().Prose,
                "a different scene did not show its own arrival banner: " + fresh.Ui.ExploreNotice);
        }
        finally
        {
            fresh.Dispose();
        }
    }

    static async Task VisibleArrivalSurvivesFreshLoad(Game2DUiHarness h)
    {
        await h.FinishCharGenWithoutBrenDecision();
        var prose = h.Shell.Case().Prose;
        h.Assert(h.Ui.ExploreNotice == prose, "arrival banner missing before save");
        await SaveViaUi(h, "slot_2");
        AssertSavedArrival(h, "slot_2", dismissed: false, scene: "magister_briefing");
        var fresh = await h.RebootFresh();
        try
        {
            await fresh.Press("Load Saved Game");
            await fresh.Press("Load slot_2");
            fresh.Assert(fresh.Screen == ShellScreen.Case, "fresh load did not restore the case: " + fresh.Screen);
            fresh.Assert(!fresh.Shell.ArrivalDismissed, "fresh load marked a visible arrival dismissed");
            fresh.Assert(fresh.Ui.ExploreNotice == prose, "visible arrival banner did not survive fresh load: " + fresh.Ui.ExploreNotice);
        }
        finally
        {
            fresh.Dispose();
        }
    }

    static int CountOccurrences(string text, string needle)
    {
        if (string.IsNullOrEmpty(needle)) return 0;
        var count = 0;
        for (var index = 0; (index = text.IndexOf(needle, index, StringComparison.Ordinal)) >= 0; index += needle.Length)
            count++;
        return count;
    }

    public override async void _Ready()
    {
        var strategies = new List<(string Name, Func<Game2DUiHarness, Task> Run)>
        {
            ("cold start title screen", ColdStartTitle),
            ("chargen overlay and case choices", ChargenAndCaseOverlay),
            ("magister dialogue submenu", MagisterDialogue),
            ("skill test reroll and resolved choices", SkillTestRerollAndResolvedChoices),
            ("save load v2 round trip", SaveLoadRoundTrip),
            ("safe house hub save load v2 round trip", HubSaveLoadRoundTrip),
            ("safe house and loadout overlays", SafeHouseAndLoadout),
            ("pier nine warehouse isometric combat", WarehouseBoardCombat),
            ("disengage hotbar action", DisengageHotbarAction),
            ("map layer exploration reachability", MapLayerExplorationReachability),
            ("lantern-spark reroll survives drawer dismiss", LanternSparkRerollSurvivesDrawerDismiss),
            ("safe house station close button", SafeHouseStationCloseButton),
            ("outcome drawer continue buttons stay unique", OutcomeDrawerContinueButtonsStayUnique),
            ("arrival banner survives drawer, tile, refresh, and save", ArrivalBannerSurvivesDrawerTileRefreshAndSave),
            ("dismissed arrival stays dismissed after fresh load", DismissedArrivalStaysDismissedAfterFreshLoad),
            ("visible arrival survives fresh load", VisibleArrivalSurvivesFreshLoad),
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

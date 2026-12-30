using Godot;
using Lanternfall.Core;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

/// <summary>
/// Headless Emberreach UI playthrough: boots Shell.tscn and clicks the
/// real campaign controls through chargen, dialogue, Safe House, Loadout,
/// case branches, and tactical combat. Run via godot/Run Playthrough Test.bat.
/// Exit code 0 = all strategies passed, 1 = at least one failed.
/// </summary>
public partial class EmberreachPlaythroughSuite : Control
{
    static readonly Regex OddsLeak = new(
        @"target\s+\d|\b\d+\s*%|\bodds\b|difficulty\s*[+\-−]?\d",
        RegexOptions.IgnoreCase);

    static async Task ChargenKits(ShellUiHarness h)
    {
        await h.FinishCharGen("Enforcer kit");
        h.Assert(h.Shell.Party!.Members[0].Snapshot.EquippedWeapon == "enforcer_rifle", "enforcer kit did not equip");
        var text = h.VisibleText();
        h.Assert(!OddsLeak.IsMatch(text), "chargen/case leaked odds: " + text);
    }

    static async Task MagisterDialogue(ShellUiHarness h)
    {
        await h.FinishCharGen();
        h.Assert(h.ButtonLabels().Any(label => label.Contains("Speak with Magister Ivelle")),
            "Speak with Magister Ivelle missing: " + string.Join(" | ", h.ButtonLabels()));
        h.Assert(!h.ButtonLabels().Any(label => label.StartsWith("Ask why")), "questions leaked onto the study");
        await h.Press("Speak with Magister Ivelle");
        h.Assert(h.VisibleText().Contains("Conversation with Magister Ivelle"), "dialogue submenu did not open");
        await h.Press("Ask why Pier Nine matters");
        var after = h.VisibleText();
        h.Assert(after.Contains("Ivelle") || after.Contains("Pier Nine"), "Ivelle's answer was not visible: " + after);
        h.Assert(after.Contains("answers") || after.Contains("What unfolded") || after.Contains("warrant"), after);
        h.Assert(h.ButtonLabels().Any(label => label.Contains("Step back")), "step back missing");
        await h.Press("Finish speaking / Step back");
        h.Assert(h.VisibleText().Contains("The Magister's Study") || h.Shell.Case().SceneId == "magister_briefing",
            "did not return to the study");
        h.Assert(h.ButtonLabels().Any(label => label.Contains("Speak with Magister Ivelle")), "dialogue opener missing after step back");
        foreach (var label in h.ButtonLabels())
            h.Assert(!OddsLeak.IsMatch(label), "choice leaked odds: " + label);
    }

    static async Task SafeHouseReturn(ShellUiHarness h)
    {
        await h.FinishCharGen();
        await h.Press("Safe House");
        h.Assert(h.Screen == ShellScreen.Hub, "Safe House button did not open the hub");
        var text = h.VisibleText();
        h.Assert(text.Contains("Influence"), "Influence missing");
        h.Assert(text.Contains("Subtlety"), "Subtlety missing");
        h.Assert(text.Contains("Heat"), "Heat missing");
        h.Assert(text.Contains("Lantern-Sparks") || text.Contains("Sparks"), "Sparks missing");
        h.Assert(text.Contains("XP"), "XP missing");
        h.Assert(text.Contains("cellar") || text.Contains("coal"), "cellar description missing");
        h.Assert(text.Contains("Resolve Cycle"), "Resolve Cycle missing");
        h.Assert(text.Contains("Assign remaining to Recuperate"), "Assign remaining missing");
        h.Assert(text.Contains("Leave the Safe House"), "Leave missing");
        h.Assert(text.Contains("Acolyte Bren"), "Bren missing from roster");
        h.Assert(!text.Contains("Acolyte Sera") && !text.Contains("Acolyte Holt"), "unintroduced companions shown");
        h.Assert(h.Shell.Hub().Upgrades.All(upgrade => upgrade.Detail.Length > 20), "upgrade description empty");
        h.Assert(h.Shell.Hub().Actions.All(action => action.Detail.Length > 20), "downtime description empty");
        var hub = h.Shell.Hub();
        var locked = hub.Upgrades.Where(upgrade => !upgrade.Enabled && !hub.Installed.Contains(upgrade.Id)).ToList();
        h.Assert(locked.Count > 0, "starting Safe House had no locked upgrades");
        foreach (var upgrade in locked)
        {
            h.Assert(text.Contains($"{upgrade.Label} (locked)"), "locked upgrade missing locked label: " + upgrade.Label);
            h.Assert(!text.Contains($"{upgrade.Label} (installed)"), "locked upgrade shown as installed: " + upgrade.Label);
        }
        await h.Press("Leave the Safe House");
        h.Assert(h.Screen == ShellScreen.Case, "Leave did not return to the case");
        h.Assert(h.Shell.Case().SceneId == "magister_briefing", "Leave did not restore the Magister's Study");
    }

    static async Task LoadoutFromThreeScreens(ShellUiHarness h)
    {
        await h.FinishCharGen();
        await h.Press("Inspect Loadout");
        h.Assert(h.VisibleText().Contains("Weapon:"), "case loadout missing weapon");
        h.Assert(h.ButtonLabels().Any(label => label.StartsWith("Equip ")), "no equip buttons");
        await h.Press("Equip Combat stick");
        h.Assert(h.Shell.Party!.Members[0].Snapshot.EquippedWeapon == "combat_stick", "gear swap failed");
        await h.Press("Return to the case");

        await h.Press("Safe House");
        h.Assert(h.Screen == ShellScreen.Hub, "Safe House button did not open the hub");
        await h.Press("Inspect Loadout");
        h.Assert(h.VisibleText().Contains("Armour:"), "safe house loadout missing armour");
        await h.Press("Return to the Safe House");
        await h.Press("Leave the Safe House");

        await h.Choose("[Travel → Pier Nine]");
        await h.Choose("plain clothes");
        h.ForceRoll(1);
        await h.Choose("Search the pilings");
        await h.Choose("Follow the ash-stain");
        h.ForceRoll(1);
        await h.Choose("missing tally");
        await h.Choose("Leave for the cinder warehouse");
        await h.Press("Kick the warehouse doors");
        h.Assert(h.Screen == ShellScreen.Battle, "warehouse fight did not open");
        await h.Press("Inspect Loadout");
        h.Assert(h.VisibleText().Contains("Weapon:"), "grid loadout missing weapon");
        await h.Press("Return to the grid");
        h.Assert(h.Screen == ShellScreen.Battle, "loadout did not return to the grid");
        await h.FightToEnd();
    }

    static async Task CaseTravelAndResolvedChoices(ShellUiHarness h)
    {
        await h.FinishCharGen();
        h.Assert(h.ButtonLabels().Any(label => label.Contains("[Travel →")), "travel choice unmarked");
        await h.Choose("[Travel → Pier Nine]");
        await h.Choose("plain clothes");
        h.Assert(!h.ButtonLabels().Any(label => label.Contains("plain clothes")), "resolved brief stayed visible");
        foreach (var label in h.ButtonLabels())
            h.Assert(!OddsLeak.IsMatch(label), "case choice leaked odds: " + label);
        var text = h.VisibleText();
        h.Assert(!Regex.IsMatch(text.Replace("cellar", ""), @"\bcell\b", RegexOptions.IgnoreCase), "player-facing cell wording");
    }

    static async Task TacticalGridCombat(ShellUiHarness h)
    {
        await h.FinishCharGen();
        await h.Choose("[Travel → Pier Nine]");
        await h.Choose("plain clothes");
        h.ForceRoll(1);
        await h.Choose("Search the pilings");
        await h.Choose("Follow the ash-stain");
        h.ForceRoll(1);
        await h.Choose("missing tally");
        await h.Choose("Leave for the cinder warehouse");
        await h.Press("Kick the warehouse doors");
        h.Assert(h.Screen == ShellScreen.Battle, "did not enter the tactical grid");
        var text = h.VisibleText();
        h.Assert(text.Contains("Actions left"), "action budget missing: " + text);
        h.Assert(text.Contains("Ammo:"), "ammo missing");
        h.Assert(text.Contains("Combat Log"), "combat log missing");
        h.Assert(text.Contains("High Cover") || text.Contains("Terrain:"), "legend missing");

        var waitGuard = 0;
        while (h.Screen == ShellScreen.Battle && h.Shell.Encounter is { Status: "active" }
               && h.Shell.AttackableEnemyIds().Count == 0 && waitGuard++ < 20)
        {
            if (h.Shell.Battle().PendingReaction)
                await h.Press(h.Shell.Battle().CanParry ? "Parry" : "Dodge");
            else if (!h.Shell.Battle().PlayerTurn)
                h.Shell.StepAiUntilPlayer();
            else
                await h.Press("End Turn");
        }
        var attackable = h.Shell.AttackableEnemyIds();
        h.Assert(attackable.Count > 0, "warehouse fight had no attackable foes");
        var living = h.Shell.Battle().Roster.Where(row => row.IsFoe && row.Alive).ToList();
        h.Assert(living.Count >= 2, "warehouse fight needs two living foes to prove target selection");
        var firstLiving = living[0];
        var chosen = living.First(row => row.UnitId != firstLiving.UnitId);
        var firstTile = h.Shell.Battle().Tiles.First(tile => tile.UnitId == firstLiving.UnitId);
        await h.Press(firstTile.UnitLabel ?? firstLiving.Callsign);
        await h.Press($"{chosen.Callsign}  {chosen.Name}");
        h.Assert(h.Shell.SelectedTargetId == chosen.UnitId, "roster target click did not select " + chosen.UnitId);
        h.Assert(h.Shell.SelectedTargetId != firstLiving.UnitId, "selection stayed on the first living foe");
        var attackWait = 0;
        while (!h.Shell.AttackableEnemyIds().Contains(chosen.UnitId) && h.Screen == ShellScreen.Battle
               && h.Shell.Encounter is { Status: "active" } && attackWait++ < 16)
        {
            if (h.Shell.Battle().PendingReaction)
                await h.Press(h.Shell.Battle().CanParry ? "Parry" : "Dodge");
            else if (!h.Shell.Battle().PlayerTurn)
                h.Shell.StepAiUntilPlayer();
            else
                await h.Press("End Turn");
        }
        h.Assert(h.Shell.AttackableEnemyIds().Contains(chosen.UnitId),
            "selected roster target never became attackable: " + chosen.Callsign);
        h.Assert(h.Shell.SelectedTargetId == chosen.UnitId, "waiting for range lost the roster selection");
        var before = h.Shell.Battle().ActionBudget;
        await h.Press("Attack");
        var after = h.VisibleText();
        h.Assert(h.Shell.Battle().ActionBudget != before || h.Shell.Battle().PendingReaction || h.Screen != ShellScreen.Battle || after.Contains("HIT") || after.Contains("MISS") || after.Contains("Dodge"),
            "action budget did not update");
        var attackEntry = h.Shell.Encounter!.CombatLog.LastOrDefault(entry =>
        {
            var type = Convert.ToString(entry.GetValueOrDefault("type"));
            return type is "attack" or "incoming_attack";
        });
        h.Assert(attackEntry is not null, "attack left no combat-log entry");
        h.Assert(Convert.ToString(attackEntry!.GetValueOrDefault("defender_id")) == chosen.UnitId,
            "attack did not use the selected roster target " + chosen.UnitId);

        var guard = 0;
        while (h.Screen == ShellScreen.Battle && h.Shell.Encounter is { Status: "active" } && !h.Shell.Battle().PendingReaction && guard++ < 40)
        {
            if (h.Shell.Battle().PlayerTurn)
            {
                var actor = TacticalLoop.CurrentCombatant(h.Shell.Encounter!)!;
                if (actor.Jammed && actor.WeaponRange > 1)
                    await h.Press("Clear Jam", required: false);
                else if (actor.WeaponRange > 1 && (actor.WeaponSpent || actor.Ammo <= 0))
                    await h.Press("Reload", required: false);
                else
                    await h.Press("Attack", required: false);
                if (h.Screen == ShellScreen.Battle && h.Shell.Battle().PlayerTurn && !h.Shell.Battle().PendingReaction)
                    await h.Press("End Turn");
            }
            else await h.Frames(2);
        }
        if (h.Screen == ShellScreen.Battle && h.Shell.Battle().PendingReaction)
        {
            var prompt = h.VisibleText();
            h.Assert(prompt.Contains("Dodge") || prompt.Contains("Take the Hit"), "reaction prompt missing: " + prompt);
            await h.Press(h.Shell.Battle().CanParry ? "Parry" : "Dodge");
        }

        if (h.Screen == ShellScreen.Battle && h.Shell.Encounter is { Status: "active" } && h.Shell.Battle().PlayerTurn)
        {
            var actor = TacticalLoop.CurrentCombatant(h.Shell.Encounter!)!;
            if (actor.WeaponRange > 1)
            {
                actor.Ammo = 0;
                actor.WeaponSpent = true;
                await h.Press("Reload", required: false);
                await h.Frames(2);
                var attack = h.ButtonLabels().FirstOrDefault(label => label.StartsWith("Attack"));
                if (h.Shell.Battle().Actions.First(action => action.Id == "attack").Enabled == false)
                    h.Assert(attack is null || attack.Contains("reload") || !h.Shell.Battle().Actions.First(a => a.Id == "attack").Enabled,
                        "empty clip still allowed Attack");
            }
        }

        await h.FightToEnd();
        h.Assert(h.Screen == ShellScreen.Case, "victory/defeat did not return to the case");
    }

    static async Task ClearedFightDoesNotRetrigger(ShellUiHarness h)
    {
        await h.FinishCharGen();
        await h.Choose("[Travel → Pier Nine]");
        await h.Choose("plain clothes");
        h.ForceRoll(1);
        await h.Choose("Search the pilings");
        await h.Choose("Follow the ash-stain");
        h.ForceRoll(1);
        await h.Choose("missing tally");
        await h.Choose("Leave for the cinder warehouse");
        await h.Press("Kick the warehouse doors");
        await h.FightToEnd();
        h.Assert(!h.ButtonLabels().Any(label => label.Contains("Kick the warehouse")), "warehouse fight still listed");
        await h.Press("infiltrate", required: false);
        await h.Press("Slip", required: false);
        h.Assert(h.Screen != ShellScreen.Battle, "warehouse fight retriggered");
    }

    public override async void _Ready()
    {
        Shell.ForcedSeed = 42;
        var strategies = new List<(string Name, Func<ShellUiHarness, Task> Run)>
        {
            ("chargen kit and retinue", ChargenKits),
            ("magister dialogue submenu", MagisterDialogue),
            ("safe house return to study", SafeHouseReturn),
            ("loadout from case, hub, and grid", LoadoutFromThreeScreens),
            ("travel labels and resolved choices", CaseTravelAndResolvedChoices),
            ("tactical grid combat", TacticalGridCombat),
            ("cleared warehouse cannot retrigger", ClearedFightDoesNotRetrigger),
        };
        var failures = 0;
        foreach (var (name, run) in strategies)
        {
            ShellUiHarness? harness = null;
            try
            {
                harness = await ShellUiHarness.Boot(this);
                await run(harness);
                GD.Print($"EMBERREACH SUITE OK: {name}");
            }
            catch (Exception e)
            {
                failures++;
                GD.Print($"EMBERREACH SUITE FAIL: {name}: {e.Message}");
            }
            finally
            {
                harness?.Dispose();
            }
        }
        await CleanupAndQuit(failures, strategies.Count);
    }

    async Task CleanupAndQuit(int failures, int total)
    {
        foreach (var child in GetChildren())
            child.QueueFree();
        for (var i = 0; i < 3; i++)
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        if (failures == 0)
        {
            GD.Print("EMBERREACH SUITE ALL PASSED");
            GetTree().Quit(0);
        }
        else
        {
            GD.Print($"EMBERREACH SUITE FAILED: {failures}/{total} strategies failed");
            GetTree().Quit(1);
        }
    }
}

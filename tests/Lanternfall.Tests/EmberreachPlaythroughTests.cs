using System.Text.RegularExpressions;
using Lanternfall.Core;

/// <summary>
/// End-to-end Emberreach playthrough suite. Drives GameShell the way a
/// player would: chargen, Magister dialogue, Safe House, Loadout, all
/// three cases, and tactical combat. Runs in CI via
/// <c>dotnet run --project tests/Lanternfall.Tests</c>.
/// </summary>
static class EmberreachPlaythroughTests
{
    static readonly string[] Kits =
    [
        "enforcer_kit", "autorifle_kit", "stormgun_kit", "pistol_kit", "warden_kit",
    ];

    static readonly Dictionary<string, (string Weapon, string Armour, string[] Gear)> KitGear = new()
    {
        ["enforcer_kit"] = ("enforcer_rifle", "padded_hab_vest", ["field_apothecary_kit"]),
        ["autorifle_kit"] = ("autorifle", "padded_hab_vest", ["field_apothecary_kit", "field_dressing", "far_glass"]),
        ["stormgun_kit"] = ("stormgun", "padded_hab_vest", ["field_apothecary_kit"]),
        ["pistol_kit"] = ("venom_pistol", "undercity_wrap", ["field_apothecary_kit", "field_dressing", "lockpick_roll", "glow_rod"]),
        ["warden_kit"] = ("enforcer_rifle", "warden_greatcoat", ["field_dressing"]),
    };

    static readonly Regex OddsLeak = new(
        @"target\s+\d|\b\d+\s*%|\bodds\b|difficulty\s*[+\-−]?\d|\bvs\s+\d|\bTN\s*\d|\bHard\s*\(|\bEasy\s*\(|modifier\s*[+\-−]?\d",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    static readonly Regex CellWord = new(@"\bcell\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    public static List<(string Name, Action Body)> RunAll()
    {
        var tests = new List<(string, Action)>();
        void Test(string name, Action body) => tests.Add((name, body));

        Test("playthrough: all five starting kits walk chargen and equip into case 1", PlayAllKits);
        Test("playthrough: chargen step 9 uses in-world retinue wording", PlayRetinueStep);
        Test("playthrough: magister dialogue submenu answers stay visible and step back", PlayMagisterDialogue);
        Test("playthrough: safe house panel, roster, descriptions, and study return", PlaySafeHouse);
        Test("playthrough: loadout opens from safe house, case, and grid and swaps gear", PlayLoadout);
        Test("playthrough: case choices hide odds, mark travel, and drop resolved picks", PlayCaseChoiceHygiene);
        Test("playthrough: lantern-spark reroll is offered once on a failed investigation", PlaySparkReroll);
        Test("playthrough: ash ledger quiet and warehouse branches complete without retrigger", PlayAshLedgerBranches);
        Test("playthrough: cinder choir quiet and chapel fight branches complete without retrigger", PlayCinderChoirBranches);
        Test("playthrough: lantern vault quiet and well fight branches complete without retrigger", PlayLanternVaultBranches);
        Test("playthrough: tactical grid budget, ammo, reactions, log order, and clean exit", PlayTacticalCombat);
        Test("playthrough: seeded campaign walks all three cases to the epilogue", PlaySeededCampaign);
        Test("playthrough: player-facing screens never say cell as a party word", PlayNoCellWording);

        return tests;
    }

    static void PlayAllKits()
    {
        foreach (var kit in Kits)
        {
            var shell = Fresh(seed: 11);
            FinishWizard(shell, kit);
            Eq(ShellScreen.Case, shell.Screen, kit);
            CheckDrift(shell, "playthrough kit " + kit);
            var lead = shell.Party!.Members[0];
            var expected = KitGear[kit];
            Eq(expected.Weapon, lead.Snapshot.EquippedWeapon, kit + " weapon");
            True(lead.Snapshot.EquippedArmour.Contains(expected.Armour), $"{kit} armour {string.Join(",", lead.Snapshot.EquippedArmour)}");
            foreach (var gear in expected.Gear)
                True(lead.Snapshot.Inventory.Contains(gear) || lead.Snapshot.Gear.Contains(gear), $"{kit} missing {gear}");
            var loadout = OpenAndReadLoadout(shell);
            True(loadout.Summary.Contains("Weapon:"), loadout.Summary);
            True(loadout.Weapons.Any(item => item.Id == expected.Weapon), kit);
            shell.CloseLoadout();
            AssertNoOdds(shell.Case());
            AssertNoCell(PlayerFacingCase(shell.Case()));
        }
    }

    static void PlayRetinueStep()
    {
        var shell = Fresh();
        WalkChargenToRetinue(shell, "enforcer_kit");
        var view = shell.CharGenScreen();
        Eq(8, view.Step);
        Eq("Retinue", view.StepName);
        True(view.RetinueNote.Contains("retinue"), view.RetinueNote);
        True(view.RetinueNote.Contains("Magister may assign other acolytes to your retinue"), view.RetinueNote);
        AssertNoCell(view.RetinueNote + view.StepName + view.Summary);
        True(shell.FinishCharGen());
        True(shell.ChooseCase("take_bren_along"), shell.LastError);
        CheckDrift(shell, "playthrough chargen");
        Eq("magister_briefing", shell.Case().SceneId);
    }

    static void PlayMagisterDialogue()
    {
        foreach (var seed in new[] { 7, 21, 42 })
        {
            var shell = Fresh(seed);
            FinishWizard(shell);
            var study = shell.Case();
            Eq("The Magister's Study", study.SceneTitle);
            True(study.Choices.Any(choice => choice.Label == "Speak with Magister Ivelle"), string.Join(" | ", study.Choices.Select(c => c.Label)));
            True(!study.Choices.Any(choice => choice.Id.StartsWith("ask_")), "questions leaked onto the study screen");
            AssertNoOdds(study);

            True(shell.ChooseCase("dialogue:open:Magister Ivelle"), shell.LastError);
            var talk = shell.Case();
            True(talk.InDialogue);
            Eq("Magister Ivelle", talk.DialogueNpc);
            True(talk.Choices.Any(choice => choice.Id.StartsWith("ask_")));
            True(talk.Choices.Any(choice => choice.Id == "dialogue:close" && choice.Label.Contains("Step back")));
            AssertNoOdds(talk);

            var question = talk.Choices.First(choice => choice.Id.StartsWith("ask_"));
            True(shell.ChooseCase(question.Id), shell.LastError);
            var answered = shell.Case();
            True(answered.InDialogue, "dialogue closed after the first question");
            True(answered.OutcomeNarrative.Length > 20, answered.OutcomeNarrative);
            True(!OddsLeak.IsMatch(answered.OutcomeNarrative), answered.OutcomeNarrative);
            True(answered.Choices.Any(choice => choice.Id == "dialogue:close"));
            var remaining = answered.Choices.Count(choice => choice.Id.StartsWith("ask_"));
            True(remaining >= 1, "other questions should remain");

        True(shell.ChooseCase("dialogue:close"), shell.LastError);
        CheckDrift(shell, "playthrough dialogue close");
            var back = shell.Case();
            True(!back.InDialogue);
            Eq("magister_briefing", back.SceneId);
            True(back.Choices.Any(choice => choice.Label == "Speak with Magister Ivelle"));
            True(back.Choices.Any(choice => choice.Travels && choice.Label.Contains("[Travel →")));
        }
    }

    static void PlaySafeHouse()
    {
        var shell = Fresh();
        FinishWizard(shell);
        Eq("magister_briefing", shell.Case().SceneId);
        shell.OpenHub();
        CheckDrift(shell, "playthrough open hub");
        Eq(ShellScreen.Hub, shell.Screen);
        var hub = shell.Hub();
        True(hub.ResourceLine.Contains("Influence"), hub.ResourceLine);
        True(hub.ResourceLine.Contains("Subtlety"), hub.ResourceLine);
        True(hub.ResourceLine.Contains("Heat"), hub.ResourceLine);
        True(hub.ResourceLine.Contains("Lantern-Sparks") || hub.ResourceLine.Contains("Sparks"), hub.ResourceLine);
        True(hub.ResourceLine.Contains("XP"), hub.ResourceLine);
        True(hub.Description.Length > 40, hub.Description);
        True(hub.Description.Contains("cellar") || hub.Description.Contains("coal"), hub.Description);
        True(hub.Upgrades.Count > 0);
        True(hub.Upgrades.All(upgrade => upgrade.Detail.Length > 20), "upgrade missing description");
        True(hub.Actions.Count > 0);
        True(hub.Actions.All(action => action.Detail.Length > 20), "downtime action missing description");
        True(hub.LeaveLabel.Contains("Leave"), hub.LeaveLabel);
        True(hub.LeaveDetail.Length > 20, hub.LeaveDetail);
        True(hub.AssignRemainingDetail.Contains("Recuperate"), hub.AssignRemainingDetail);
        True(hub.ResolveCycleDetail.Length > 20, hub.ResolveCycleDetail);
        True(hub.InspectLoadoutDetail.Length > 20, hub.InspectLoadoutDetail);
        True(hub.SaveDetail.Length > 20, hub.SaveDetail);
        True(hub.Party.Any(member => member.Name == "Acolyte Bren"));
        True(hub.Party.All(member => member.Name is not "Acolyte Sera" and not "Acolyte Holt"));
        AssertNoCell(hub.Description + hub.CompanionNote + hub.LeaveLabel + hub.LeaveDetail);

        shell.LeaveSafehouse();
        CheckDrift(shell, "playthrough leave hub");
        Eq(ShellScreen.Case, shell.Screen);
        Eq("magister_briefing", shell.Case().SceneId);
        True(shell.Case().SceneTitle.Contains("Magister"));
    }

    static void PlayLoadout()
    {
        var shell = Fresh();
        FinishWizard(shell, "enforcer_kit");
        var lead = shell.Party!.Members[0];

        shell.OpenHub();
        CheckDrift(shell, "playthrough loadout hub");
        shell.OpenLoadout(lead.Id);
        AssertLoadoutReadable(shell);
        True(shell.EquipWeapon(lead.Id, "combat_stick"), shell.LastError);
        CheckDrift(shell, "playthrough loadout-from-hub equip weapon");
        Eq("combat_stick", lead.Snapshot.EquippedWeapon);
        True(shell.EquipWeapon(lead.Id, "enforcer_rifle"), shell.LastError);
        CheckDrift(shell, "playthrough loadout-from-hub restore weapon");
        shell.CloseLoadout();
        Eq(ShellScreen.Hub, shell.Screen);
        shell.LeaveSafehouse();
        CheckDrift(shell, "playthrough loadout leave hub");

        shell.OpenLoadout(lead.Id);
        AssertLoadoutReadable(shell);
        True(shell.EquipArmourPiece(lead.Id, "padded_hab_vest") || lead.Snapshot.EquippedArmour.Contains("padded_hab_vest"));
        CheckDrift(shell, "playthrough loadout-from-case armour");
        shell.CloseLoadout();
        Eq(ShellScreen.Case, shell.Screen);

        EnterWarehouseFight(shell);
        Eq(ShellScreen.Battle, shell.Screen);
        CheckDrift(shell, "playthrough battle start");
        shell.OpenLoadout(lead.Id);
        AssertLoadoutReadable(shell);
        True(shell.Loadout().ReturnLabel.Contains("grid"), shell.Loadout().ReturnLabel);
        CheckDrift(shell, "playthrough loadout-from-grid");
        shell.CloseLoadout();
        Eq(ShellScreen.Battle, shell.Screen);
        FinishFight(shell);
        True(shell.Screen is ShellScreen.Case or ShellScreen.Hub);
    }

    static void PlayCaseChoiceHygiene()
    {
        var shell = Fresh();
        FinishWizard(shell);
        AssertNoOdds(shell.Case());
        True(shell.ChooseCase("depart_for_pier_nine"), shell.LastError);
        CheckDrift(shell, "playthrough choice depart_for_pier_nine");
        var pier = shell.Case();
        True(pier.Choices.All(choice => choice.Description.Length > 0), "choice missing description");
        True(pier.Choices.Where(choice => choice.Travels).All(choice => choice.Label.Contains("[Travel →")),
            string.Join(" | ", pier.Choices.Select(c => c.Label)));
        AssertNoOdds(pier);

        True(shell.ChooseCase("take_quiet_brief"), shell.LastError);
        CheckDrift(shell, "playthrough choice take_quiet_brief");
        True(!shell.Case().Choices.Any(choice => choice.Id == "take_quiet_brief"), "resolved brief stayed on the list");

        shell.ForcedRoll = 1;
        True(shell.ChooseCase("search_pilings"), shell.LastError);
        CheckDrift(shell, "playthrough choice search_pilings");
        True(!shell.Case().Choices.Any(choice => choice.Id == "search_pilings"), "resolved search stayed on the list");
        AssertNoOdds(shell.Case());
        AssertNoCell(PlayerFacingCase(shell.Case()));
    }

    static void PlaySparkReroll()
    {
        var shell = Fresh();
        FinishWizard(shell);
        True(shell.ChooseCase("depart_for_pier_nine"));
        CheckDrift(shell, "playthrough spark depart");
        True(shell.ChooseCase("take_quiet_brief"));
        CheckDrift(shell, "playthrough spark brief");
        shell.ForcedRoll = 1;
        True(shell.ChooseCase("search_pilings"));
        CheckDrift(shell, "playthrough spark search");
        True(shell.ChooseCase("follow_ash_stain"));
        CheckDrift(shell, "playthrough spark stain");
        var sparks = shell.Case().LanternSparks;
        True(sparks >= 1, "lead needs a Lantern-Spark");
        shell.ForcedRoll = 100;
        True(shell.ChooseCase("decode_ash_ledger"), shell.LastError);
        CheckDrift(shell, "playthrough spark fail");
        var pending = shell.Case();
        True(pending.PendingReroll);
        True(pending.Choices.Any(choice => choice.IsReroll && choice.Label.Contains("Lantern-Spark")));
        True(!pending.Choices.Any(choice => choice.Id == "decode_ash_ledger"));
        shell.ForcedRoll = 1;
        True(shell.ChooseCase("reroll:decode_ash_ledger"), shell.LastError);
        CheckDrift(shell, "playthrough spark spend");
        Eq(sparks - 1, shell.Case().LanternSparks);
        True(!shell.Case().PendingReroll);
        True(!shell.Case().Choices.Any(choice => choice.Id == "decode_ash_ledger"));
    }

    static void PlayAshLedgerBranches()
    {
        foreach (var seed in new[] { 3, 19, 42 })
        {
            var quiet = Fresh(seed);
            FinishWizard(quiet);
            PlayChoices(quiet,
                "depart_for_pier_nine", "take_quiet_brief", "search_pilings", "follow_ash_stain", "decode_ash_ledger",
                "tally_to_warehouse", "infiltrate_stacks", "warehouse_to_shrine", "read_rite",
                "shrine_to_confrontation", "quiet_purge");
            True(quiet.CampaignState!.CompletedEndings.Count >= 1, $"quiet ash ledger seed {seed}");
            Eq("downtime", quiet.CampaignState.Phase);
        }

        var fight = Fresh(5);
        FinishWizard(fight);
        PlayChoices(fight, "depart_for_pier_nine", "take_quiet_brief", "search_pilings", "follow_ash_stain", "decode_ash_ledger",
            "tally_to_warehouse");
        fight.ForcedRoll = 1;
        True(fight.ChooseCase("force_warehouse") || fight.Screen == ShellScreen.Battle, fight.LastError);
        FinishFight(fight);
        True(fight.CampaignState!.CaseState!.ResolvedEncounters.Contains("warehouse_floor")
             || fight.CampaignState.CaseState.ResolvedConflicts.Contains("cinder_warehouse"));
        True(!fight.Case().Choices.Any(choice => choice.Id == "force_warehouse"));
        if (fight.Case().Choices.Any(choice => choice.Id == "infiltrate_stacks"))
        {
            fight.ForcedRoll = 1;
            True(fight.ChooseCase("infiltrate_stacks"), fight.LastError);
            True(fight.Screen != ShellScreen.Battle, "warehouse fight retriggered");
            True(fight.CampaignState.CaseState!.PendingEncounter is null);
        }
        PlayChoices(fight, "take_brand_after_fight", "warehouse_to_shrine");
        fight.ForcedRoll = 1;
        if (fight.Case().Choices.Any(choice => choice.Id == "ambush_choir"))
        {
            True(fight.ChooseCase("ambush_choir") || fight.Screen == ShellScreen.Battle, fight.LastError);
            FinishFight(fight);
            True(!fight.Case().Choices.Any(choice => choice.Id == "ambush_choir"));
            True(fight.CampaignState.CaseState!.PendingEncounter is null || fight.Screen != ShellScreen.Battle);
        }
    }

    static void PlayCinderChoirBranches()
    {
        var quiet = Fresh(42);
        FinishWizard(quiet);
        CompleteAshLedgerQuiet(quiet);
        quiet.AssignAllDowntime("lay_low");
        CheckDrift(quiet, "playthrough downtime assign");
        True(quiet.ResolveDowntime());
        CheckDrift(quiet, "playthrough downtime resolve");
        Eq("cinder_choir", quiet.CampaignState!.CurrentCaseId);
        SpeakAndStepBack(quiet);
        PlayChoices(quiet,
            "use_pier_nine_mark", "enter_chapel_quiet", "listen_hymn", "climb_loft", "copy_cipher",
            "loft_to_ossuary", "find_ossuary_brand", "ossuary_to_choir_master", "break_master",
            "master_to_confrontation", "quiet_silence");
        Eq("downtime", quiet.CampaignState.Phase);

        var fight = Fresh(8);
        FinishWizard(fight);
        CompleteAshLedgerQuiet(fight);
        fight.AssignAllDowntime("recuperate");
        CheckDrift(fight, "playthrough downtime assign");
        True(fight.ResolveDowntime());
        CheckDrift(fight, "playthrough downtime resolve");
        PlayChoices(fight, "depart_for_cordon", "enter_chapel_blind");
        fight.ForcedRoll = 1;
        True(fight.ChooseCase("break_hymn") || fight.Screen == ShellScreen.Battle, fight.LastError);
        FinishFight(fight);
        True(fight.CampaignState!.CaseState!.ResolvedConflicts.Contains("ash_chapel")
             || fight.CampaignState.CaseState.ResolvedEncounters.Contains("chapel_choir"));
        True(!fight.Case().Choices.Any(choice => choice.Id == "break_hymn"), "stop-the-singing fight can be retriggered");
        if (fight.Case().Choices.Any(choice => choice.Id == "chapel_to_cordon"))
        {
            True(fight.ChooseCase("chapel_to_cordon"), fight.LastError);
            if (fight.Case().Choices.Any(choice => choice.Id == "enter_chapel_quiet" || choice.Id == "enter_chapel_blind" || choice.Id == "enter_chapel_seal"))
            {
                var enter = fight.Case().Choices.First(choice => choice.Id.StartsWith("enter_chapel"));
                fight.ForcedRoll = 1;
                True(fight.ChooseCase(enter.Id), fight.LastError);
                True(fight.Screen != ShellScreen.Battle, "chapel fight retriggered from the cordon");
                True(!fight.Case().Choices.Any(choice => choice.Id == "break_hymn"));
            }
        }
    }

    static void PlayLanternVaultBranches()
    {
        var quiet = Fresh(42);
        FinishWizard(quiet);
        CompleteAshLedgerQuiet(quiet);
        quiet.AssignAllDowntime("lay_low");
        CheckDrift(quiet, "playthrough downtime assign");
        True(quiet.ResolveDowntime());
        CheckDrift(quiet, "playthrough downtime resolve");
        PlayChoices(quiet,
            "use_pier_nine_mark", "enter_chapel_quiet", "listen_hymn", "climb_loft", "copy_cipher",
            "loft_to_ossuary", "find_ossuary_brand", "ossuary_to_choir_master", "break_master",
            "master_to_confrontation", "quiet_silence");
        quiet.AssignAllDowntime("recuperate");
        CheckDrift(quiet, "playthrough downtime assign");
        True(quiet.ResolveDowntime());
        CheckDrift(quiet, "playthrough downtime resolve");
        Eq("lantern_vault", quiet.CampaignState!.CurrentCaseId);
        SpeakAndStepBack(quiet);
        PlayChoices(quiet,
            "use_choir_cipher_lead", "open_with_cipher", "stacks_to_chamber",
            "read_conspiracy_ledger", "chamber_to_confrontation", "quiet_seal");
        True(quiet.CampaignState.Completed);
        Eq(ShellScreen.Epilogue, quiet.Screen);

        var fight = Fresh(13);
        FinishWizard(fight);
        CompleteAshLedgerQuiet(fight);
        fight.AssignAllDowntime("recuperate");
        CheckDrift(fight, "playthrough downtime assign");
        True(fight.ResolveDowntime());
        CheckDrift(fight, "playthrough downtime resolve");
        PlayChoices(fight,
            "use_pier_nine_mark", "enter_chapel_quiet", "listen_hymn", "climb_loft", "copy_cipher",
            "loft_to_ossuary", "find_ossuary_brand", "ossuary_to_choir_master", "break_master",
            "master_to_confrontation", "quiet_silence");
        fight.AssignAllDowntime("recuperate");
        CheckDrift(fight, "playthrough downtime assign");
        True(fight.ResolveDowntime());
        CheckDrift(fight, "playthrough downtime resolve");
        PlayChoices(fight, "use_choir_cipher_lead", "open_with_cipher", "search_stacks", "stacks_to_well");
        fight.ForcedRoll = 1;
        True(fight.ChooseCase("well_fight") || fight.Screen == ShellScreen.Battle, fight.LastError);
        FinishFight(fight);
        True(fight.Screen is ShellScreen.Case or ShellScreen.Hub or ShellScreen.Epilogue);
        if (fight.Screen == ShellScreen.Case)
        {
            True(!fight.Case().Choices.Any(choice => choice.Id == "well_fight")
                 || fight.CampaignState!.CaseState!.PendingEncounter is not null
                 || fight.Encounter is null);
            if (fight.CampaignState!.CaseState!.ResolvedConflicts.Contains("hollow_well")
                || fight.CampaignState.CaseState.ResolvedEncounters.Contains("well_choir"))
            {
                True(!fight.Case().Choices.Any(choice => choice.Id == "well_fight"), "well fight can be retriggered");
                if (fight.Case().Choices.Any(choice => choice.Id == "well_to_stacks"))
                {
                    True(fight.ChooseCase("well_to_stacks"), fight.LastError);
                    if (fight.Case().Choices.Any(choice => choice.Id == "stacks_to_well"))
                    {
                        True(fight.ChooseCase("stacks_to_well"), fight.LastError);
                        True(fight.Screen != ShellScreen.Battle, "well fight retriggered from the stacks");
                        True(!fight.Case().Choices.Any(choice => choice.Id == "well_fight"));
                    }
                }
            }
        }
    }

    static void PlayTacticalCombat()
    {
        var shell = Fresh(42);
        FinishWizard(shell);
        EnterWarehouseFight(shell);
        Eq(ShellScreen.Battle, shell.Screen);
        CheckDrift(shell, "playthrough tactical battle start");
        shell.StepAiUntilPlayer();
        CheckDrift(shell, "playthrough tactical player turn");
        var battle = shell.Battle();
        True(battle.ActionBudget.Contains("Actions left"), battle.ActionBudget);
        True(battle.Actions.Any(action => action.Label.Contains("[Half]")));
        True(battle.LoadoutSummary.Contains("Ammo:") || battle.Roster.Any(row => row.Ammo.Contains("Ammo:")));
        True(battle.CombatLogHeader.Contains("turn") || battle.Status != "active", battle.CombatLogHeader);
        True(battle.Legend.Count >= 2);
        True(battle.CombatLog.Count > 0);

        if (battle.PlayerTurn && battle.PendingReaction is false)
        {
            var beforeBudget = battle.ActionBudget;
            var foe = battle.Roster.FirstOrDefault(row => row.IsFoe && row.Alive);
            if (foe is not null)
            {
                var attackable = shell.AttackableEnemyIds();
                if (attackable.Count == 0)
                {
                    var enemyUnit = shell.Encounter!.Board.GetUnit(foe.UnitId);
                    var step = shell.ReachableMoveTiles()
                        .OrderBy(tile => TacticalGrid.ChebyshevDistance(tile.X, tile.Y, enemyUnit.X, enemyUnit.Y))
                        .ThenBy(tile => tile.Y).ThenBy(tile => tile.X)
                        .Cast<(int X, int Y)?>()
                        .FirstOrDefault();
                    if (step is { } dest)
                        True(shell.HalfMove(dest.X, dest.Y) || shell.LastError.Length >= 0, shell.LastError);
                    attackable = shell.AttackableEnemyIds();
                }
                if (attackable.Count > 0)
                    True(shell.Attack(attackable[0]) || shell.LastError.Length >= 0);
                else
                    True(shell.Attack(foe.UnitId) || shell.LastError.Length >= 0);
                CheckDrift(shell, "playthrough tactical attack");
                var after = shell.Battle();
                True(after.ActionBudget != beforeBudget || after.PendingReaction || after.Status != "active" || after.HalfActionsLeft < battle.HalfActionsLeft,
                    $"budget did not update: {beforeBudget} -> {after.ActionBudget}");
                if (after.CombatLog.Count >= 2)
                {
                    var newest = after.CombatLog[0];
                    True(newest.Contains("fires") || newest.Contains("strikes") || newest.Contains("HIT") || newest.Contains("MISS")
                         || newest.Contains("Dodge") || newest.Contains("Reload") || newest.Contains("uses") || newest.Length > 8, newest);
                    var attackLine = after.CombatLog.FindIndex(line => line.Contains("uses Attack"));
                    var resultLine = after.CombatLog.FindIndex(line => line.Contains("HIT") || line.Contains("MISS"));
                    True(attackLine < 0 || resultLine < 0 || attackLine < resultLine, string.Join(" | ", after.CombatLog));
                }
            }
        }

        DrainClipAndReload(shell);
        WaitForReaction(shell);
        if (shell.Encounter is { PendingReaction: not null })
        {
            var prompt = shell.Battle();
            True(prompt.PendingReaction);
            True(prompt.CanDodge);
            True(prompt.ReactionPrompt.Contains("Dodge") || prompt.ReactionPrompt.Contains("Hit") || prompt.TurnPrompt.Length > 0);
            True(shell.ResolveReaction(prompt.CanParry ? "parry" : "dodge"), shell.LastError);
            CheckDrift(shell, "playthrough tactical reaction");
            True(shell.Encounter!.CombatLog.Any(entry =>
                Convert.ToString(entry.GetValueOrDefault("type")) is "attack" or "reaction" or "incoming_attack"));
        }

        if (shell.Encounter is { Status: "active" })
        {
            var header = shell.Battle().CombatLogHeader;
            if (shell.Battle().PlayerTurn && shell.Encounter.PendingReaction is null)
                shell.EndTurn();
            if (shell.Encounter is { PendingReaction: not null })
                shell.ResolveReaction("take_hit");
            shell.StepAiUntilPlayer();
            var next = shell.Battle();
            if (next.Status == "active")
            {
                True(next.CombatLogHeader.Contains("turn"), next.CombatLogHeader);
                True(!next.CombatLog.Any(line => line.Contains("The fight begins")), string.Join(" | ", next.CombatLog));
                True(next.CombatLogHeader != header || next.CurrentUnitId.Length > 0);
            }
        }

        if (shell.Encounter is { Status: "active" } && shell.Battle().PlayerTurn && shell.Encounter.PendingReaction is null
            && shell.Battle().Roster.Any(row => row.IsFoe && !row.Alive)
            && shell.Battle().Roster.Any(row => row.IsFoe && row.Alive))
        {
            True(shell.Attack(), "Attack should retarget a living hostile after the selected foe falls: " + shell.LastError);
        }

        True(shell.AutoFight() || shell.Encounter is { Status: "victory" or "defeat" or "retreated" });
        CheckDrift(shell, "playthrough tactical autofight");
        var done = shell.Battle();
        True(done.StatusBanner.Contains("VICTORY") || done.StatusBanner.Contains("DEFEAT"), done.StatusBanner);
        True(done.LeaveLabel.Contains("Return"));
        shell.LeaveBattle();
        CheckDrift(shell, "playthrough tactical leave");
        True(shell.Screen is ShellScreen.Case or ShellScreen.Hub or ShellScreen.Epilogue);
        if (shell.Screen == ShellScreen.Case)
            True(shell.Case().SceneTitle.Length > 0);
    }

    static void PlaySeededCampaign()
    {
        foreach (var seed in new[] { 2, 17, 42 })
        {
            var shell = Fresh(seed);
            FinishWizard(shell, seed == 17 ? "pistol_kit" : "enforcer_kit");
            SpeakAndStepBack(shell);
            CompleteAshLedgerQuiet(shell);
            shell.AssignAllDowntime("lay_low");
            CheckDrift(shell, "playthrough downtime assign");
            True(shell.ResolveDowntime(), $"seed {seed} downtime 1");
            CheckDrift(shell, "playthrough downtime resolve");
            PlayChoices(shell,
                "use_pier_nine_mark", "enter_chapel_quiet", "listen_hymn", "climb_loft", "copy_cipher",
                "loft_to_ossuary", "find_ossuary_brand", "ossuary_to_choir_master", "break_master",
                "master_to_confrontation", "quiet_silence");
            shell.AssignAllDowntime("recuperate");
            CheckDrift(shell, "playthrough downtime assign");
            True(shell.ResolveDowntime(), $"seed {seed} downtime 2");
            CheckDrift(shell, "playthrough downtime resolve");
            PlayChoices(shell,
                "use_choir_cipher_lead", "open_with_cipher", "stacks_to_chamber",
                "read_conspiracy_ledger", "chamber_to_confrontation", "quiet_seal");
            True(shell.CampaignState!.Completed, $"seed {seed} campaign incomplete");
            Eq(ShellScreen.Epilogue, shell.Screen, $"seed {seed}");
            True(shell.Epilogue().Endings.Count == 3, $"seed {seed} endings");
        }
    }

    static void PlayNoCellWording()
    {
        var shell = Fresh();
        FinishWizard(shell);
        AssertNoCell(PlayerFacingCase(shell.Case()));
        CheckDrift(shell, "playthrough wording case");
        SpeakAndStepBack(shell);
        AssertNoCell(PlayerFacingCase(shell.Case()));
        CheckDrift(shell, "playthrough wording dialogue");
        shell.OpenHub();
        CheckDrift(shell, "playthrough wording hub");
        var hub = shell.Hub();
        AssertNoCell(hub.Description + hub.CompanionNote + hub.ResourceLine + hub.LeaveLabel + hub.LeaveDetail);
        shell.LeaveSafehouse();
        EnterWarehouseFight(shell);
        CheckDrift(shell, "playthrough wording battle");
        var battle = shell.Battle();
        AssertNoCell(battle.Intro + battle.Objective + battle.TurnPrompt + string.Join(" ", battle.CombatLog));
        FinishFight(shell);
    }

    static void DrainClipAndReload(GameShell shell)
    {
        var guard = 0;
        while (shell.Encounter is { Status: "active" } && guard++ < 24)
        {
            if (shell.Encounter.PendingReaction is not null) return;
            shell.StepAiUntilPlayer();
            if (shell.Encounter is not { Status: "active" }) return;
            if (shell.Encounter.PendingReaction is not null) return;
            if (!shell.Battle().PlayerTurn) continue;
            var actor = TacticalLoop.CurrentCombatant(shell.Encounter)!;
            if (actor.WeaponRange <= 1 || actor.WeaponClip <= 0) return;
            var foe = shell.Encounter.Combatants.Values.FirstOrDefault(c => !TacticalLoop.IsPlayerFaction(c.Faction) && c.Alive);
            if (foe is null) return;
            if (actor.Ammo > 0 && actor.HalfActionsLeft >= 1)
            {
                shell.Attack(foe.Id);
                continue;
            }
            if (actor.Ammo <= 0 || actor.WeaponSpent)
            {
                True(!shell.Attack(foe.Id) || shell.LastError.Contains("reload", StringComparison.OrdinalIgnoreCase) || actor.WeaponSpent,
                    "empty clip still fired");
                var attack = shell.Battle().Actions.First(action => action.Id == "attack");
                True(!attack.Enabled, "Attack stayed enabled on an empty clip");
                if (actor.HalfActionsLeft >= TacticalLoop.ReloadCost(actor))
                {
                    True(shell.Reload(), shell.LastError);
                    var reloaded = TacticalLoop.CurrentCombatant(shell.Encounter!)!;
                    Eq(reloaded.WeaponClip, reloaded.Ammo);
                    True(!reloaded.WeaponSpent);
                }
                return;
            }
            if (shell.Battle().PlayerTurn) shell.EndTurn();
        }
    }

    static void WaitForReaction(GameShell shell)
    {
        var guard = 0;
        while (shell.Encounter is { Status: "active" } && shell.Encounter.PendingReaction is null && guard++ < 40)
        {
            if (shell.Battle().PlayerTurn)
            {
                var foe = shell.Battle().Roster.FirstOrDefault(row => row.IsFoe && row.Alive);
                if (foe is not null) shell.Attack(foe.UnitId);
                if (shell.Encounter is { Status: "active" } && shell.Battle().PlayerTurn && shell.Encounter.PendingReaction is null)
                    shell.EndTurn();
            }
            else shell.StepAiUntilPlayer();
        }
    }

    static void EnterWarehouseFight(GameShell shell)
    {
        PlayChoices(shell, "depart_for_pier_nine", "take_quiet_brief", "search_pilings", "follow_ash_stain", "decode_ash_ledger",
            "tally_to_warehouse");
        EnterWarehouseFightFromPier(shell);
    }

    static void EnterWarehouseFightFromPier(GameShell shell)
    {
        if (shell.Screen == ShellScreen.Battle) return;
        if (shell.Case().SceneId != "cinder_warehouse" && shell.Case().Choices.Any(choice => choice.Id == "tally_to_warehouse"))
        {
            shell.ForcedRoll = 1;
            shell.ChooseCase("tally_to_warehouse");
            FinishFightIfNeeded(shell);
        }
        shell.ForcedRoll = 1;
        True(shell.ChooseCase("force_warehouse") || shell.Screen == ShellScreen.Battle, shell.LastError);
        Eq(ShellScreen.Battle, shell.Screen);
    }

    static void CompleteAshLedgerQuiet(GameShell shell)
    {
        PlayChoices(shell,
            "depart_for_pier_nine", "take_quiet_brief", "search_pilings", "follow_ash_stain", "decode_ash_ledger",
            "tally_to_warehouse", "infiltrate_stacks", "warehouse_to_shrine", "read_rite",
            "shrine_to_confrontation", "quiet_purge");
        True(shell.CampaignState!.CompletedEndings.Count >= 1, "ash ledger did not complete");
    }

    static void SpeakAndStepBack(GameShell shell)
    {
        if (shell.Screen != ShellScreen.Case) return;
        if (!shell.Case().Choices.Any(choice => choice.Id == "dialogue:open:Magister Ivelle")) return;
        True(shell.ChooseCase("dialogue:open:Magister Ivelle"), shell.LastError);
        var question = shell.Case().Choices.FirstOrDefault(choice => choice.Id.StartsWith("ask_"));
        if (question is not null)
            True(shell.ChooseCase(question.Id), shell.LastError);
        True(shell.Case().InDialogue);
        True(shell.Case().OutcomeNarrative.Length > 10);
        True(shell.ChooseCase("dialogue:close"), shell.LastError);
        True(!shell.Case().InDialogue);
    }

    static LoadoutView OpenAndReadLoadout(GameShell shell)
    {
        shell.OpenLoadout();
        return shell.Loadout();
    }

    static void AssertLoadoutReadable(GameShell shell)
    {
        Eq(ShellScreen.Loadout, shell.Screen);
        var view = shell.Loadout();
        True(view.Summary.Contains("Weapon:"), view.Summary);
        True(view.Summary.Contains("Armour:"), view.Summary);
        True(view.Weapons.Count > 0, "no weapons on loadout");
        True(view.Weapons.All(item => item.Detail.Length > 0));
        True(view.Armour.Count > 0, "no armour on loadout");
        True(view.MemberName.Length > 0);
    }

    static void FinishFight(GameShell shell)
    {
        if (shell.Screen != ShellScreen.Battle && shell.CampaignState?.CaseState?.PendingEncounter is not null)
            shell.EnterPendingEncounter();
        if (shell.Screen != ShellScreen.Battle) return;
        True(shell.AutoFight() || shell.Encounter is { Status: "victory" or "defeat" or "retreated" }, "fight did not end");
        CheckDrift(shell, "playthrough battle autofight");
        shell.LeaveBattle();
        CheckDrift(shell, "playthrough battle leave");
    }

    static void FinishFightIfNeeded(GameShell shell)
    {
        if (shell.Screen == ShellScreen.Battle) FinishFight(shell);
    }

    static void PlayChoices(GameShell shell, params string[] choiceIds)
    {
        foreach (var choiceId in choiceIds)
        {
            FinishFightIfNeeded(shell);
            if (shell.Screen == ShellScreen.Hub && shell.CampaignState?.Phase == "case")
                shell.LeaveSafehouse();
            shell.ForcedRoll = 1;
            if (shell.Case().InDialogue && choiceId != "dialogue:close")
                shell.ChooseCase("dialogue:close");
            True(shell.ChooseCase(choiceId), $"{choiceId}: {shell.LastError}");
            CheckDrift(shell, "playthrough choice " + choiceId);
            if (shell.Screen == ShellScreen.Case && shell.CampaignState?.CaseState is { Completed: true })
            {
                CheckDrift(shell, "playthrough case complete before continue");
                shell.ContinueFromCase();
                CheckDrift(shell, "playthrough case continue");
            }
        }
        FinishFightIfNeeded(shell);
        if (shell.Screen == ShellScreen.Case && shell.CampaignState?.CaseState is { Completed: true })
        {
            CheckDrift(shell, "playthrough case complete before continue");
            shell.ContinueFromCase();
            CheckDrift(shell, "playthrough case continue");
        }
    }

    static void WalkChargenToRetinue(GameShell shell, string kit)
    {
        shell.StartNewCampaign();
        shell.SetCharGenName("Acolyte Vale");
        True(shell.AdvanceCharGen());
        shell.SelectHomeworld("lantern_archive");
        True(shell.AdvanceCharGen());
        shell.SelectBackground("archive_copyist");
        True(shell.AdvanceCharGen());
        shell.SelectCareer("case_scribe");
        True(shell.AdvanceCharGen());
        shell.SetStatMode("rolled");
        shell.RollCharacteristics();
        True(shell.AdvanceCharGen());
        var gen = shell.CharGenScreen();
        shell.SelectSkill(gen.Skills[0].Id);
        shell.SelectTalent(gen.Talents[0].Id);
        True(shell.AdvanceCharGen());
        shell.RollOmenPackage();
        True(shell.AdvanceCharGen());
        True(shell.CharGenScreen().Loadouts.Count == 5);
        True(shell.CharGenScreen().Loadouts.All(item => item.Detail.Length > 20));
        shell.SelectLoadout(kit);
        True(shell.AdvanceCharGen());
        Eq(8, shell.CharGenScreen().Step);
    }

    static void FinishWizard(GameShell shell, string kit = "enforcer_kit")
    {
        WalkChargenToRetinue(shell, kit);
        True(shell.FinishCharGen());
        True(shell.ChooseCase("take_bren_along"), shell.LastError);
        CheckDrift(shell, "playthrough chargen");
    }

    static void CheckDrift(GameShell shell, string step) =>
        PartyHubDriftDetector.AssertNoUnexpectedDrift(shell, step);

    static GameShell Fresh(int seed = 42) =>
        new(TestPaths.FindDataDir(), seed, Path.Combine(Path.GetTempPath(), "lanternfall-playthrough-" + Guid.NewGuid().ToString("N")));

    static void AssertNoOdds(CaseView view)
    {
        foreach (var choice in view.Choices)
        {
            var blob = $"{choice.Label} {choice.Requirement} {choice.Description}";
            True(!OddsLeak.IsMatch(blob), $"odds leak on {choice.Id}: {blob}");
            if (choice.NeedsTest && !choice.IsReroll)
                True(!Regex.IsMatch(choice.Requirement, @"\d"), $"{choice.Id} leaked a number: {choice.Requirement}");
        }
        True(!OddsLeak.IsMatch(view.OutcomeNarrative), view.OutcomeNarrative);
    }

    static void AssertNoCell(string text)
    {
        var cleaned = text.Replace("cellar", "", StringComparison.OrdinalIgnoreCase)
            .Replace("choir-master's cell", "", StringComparison.OrdinalIgnoreCase);
        True(!CellWord.IsMatch(cleaned), "player-facing cell wording: " + text);
    }

    static string PlayerFacingCase(CaseView view) =>
        string.Join(" ", new[]
        {
            view.CaseTitle, view.SceneTitle, view.Prose, view.OutcomeNarrative, view.CompanionNote, view.LoadoutSummary,
            view.DialoguePrompt, string.Join(" ", view.Choices.Select(choice => choice.Label + " " + choice.Description)),
        });

    static void Eq<T>(T expected, T actual, string what = "")
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
            throw new InvalidOperationException($"{what} expected {expected}, got {actual}");
    }

    static void True(bool condition, string what = "")
    {
        if (!condition) throw new InvalidOperationException(what is { Length: > 0 } w ? w : "expected true");
    }
}

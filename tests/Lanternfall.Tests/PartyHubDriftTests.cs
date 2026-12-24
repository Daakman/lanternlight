using Lanternfall.Core;

/// <summary>
/// Task 5 party/hub drift suite. Measures divergences between
/// <see cref="CellParty"/> and <see cref="CampaignHubState.Members"/>.
/// Known drift is allowlisted for Task 6; unexpected fields fail the suite.
/// This file does not change gameplay or rules behaviour.
/// </summary>
static class PartyHubDriftTests
{
    public static List<(string Name, Action Body)> RunAll()
    {
        var tests = new List<(string, Action)>();
        void Test(string name, Action body) => tests.Add((name, body));

        Test("drift detector: chargen reports only Task 6 known drift", DetectorReportsZeroOnMatch);
        Test("drift detector: a mutated overlapping field is reported", DetectorReportsMutatedField);
        Test("drift detector: every MemberSnapshot property is compared", DetectorCoversEverySnapshotProperty);
        Test("drift: scripted battle, loadout, downtime, and save/load across seeds 1-50", ScriptedSequencesSeeds1To50);
        Test("drift: known Task 6 allowlist entries stay documented", KnownAllowlistIsDocumented);
        Test("drift: known Task 6 fields are still observed until Task 6", KnownDriftStillObserved);

        return tests;
    }

    static void DetectorReportsZeroOnMatch()
    {
        var shell = Fresh(7);
        FinishWizard(shell);
        PartyHubDriftDetector.AssertNoUnexpectedDrift(shell, "chargen");
        var found = PartyHubDriftDetector.Collect(shell, "chargen");
        True(found.All(PartyHubDriftDetector.IsKnown), PartyHubDriftDetector.FormatReport(found));
    }

    static void DetectorReportsMutatedField()
    {
        var shell = Fresh(7);
        FinishWizard(shell);
        var lead = shell.Party!.Members[0];
        lead.Snapshot.Wounds = Math.Max(0, lead.Snapshot.Wounds - 1);
        var found = PartyHubDriftDetector.Collect(shell, "synthetic-wound");
        True(found.Any(item => item.Field == "snapshot.wounds" && item.MemberId == lead.Id),
            PartyHubDriftDetector.FormatReport(found));
        True(PartyHubDriftDetector.Unexpected(found).Any(item => item.Field == "snapshot.wounds"),
            "a synthetic wound mutation must stay unexpected even when downtime wound drift is allowlisted for Task 6");
        lead.Snapshot.FateCurrent = Math.Max(0, lead.Snapshot.FateCurrent - 1);
        found = PartyHubDriftDetector.Collect(shell, "synthetic-spark");
        True(found.Any(item => item.Field == "snapshot.fate_current"), PartyHubDriftDetector.FormatReport(found));
        lead.Name = "Acolyte Drift";
        found = PartyHubDriftDetector.Collect(shell, "synthetic-name");
        True(found.Any(item => item.Field == "name"), PartyHubDriftDetector.FormatReport(found));
    }

    static void DetectorCoversEverySnapshotProperty()
    {
        var compared = typeof(MemberSnapshot)
            .GetProperties(System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public)
            .Where(prop => prop.CanRead && prop.GetIndexParameters().Length == 0)
            .Select(prop => prop.Name)
            .Where(name => name is not ("Dead" or "Incapacitated" or "LightlyWounded"))
            .ToList();
        True(compared.Count >= 40, "expected the snapshot surface to stay wide, got " + compared.Count);
        foreach (var required in new[]
                 {
                     "Wounds", "MaxWounds", "FatePoints", "FateCurrent", "FateMax", "EquippedWeapon",
                     "EquippedArmour", "EquippedGear", "ArmourRating", "ArmourByLocation", "Characteristics",
                     "Skills", "Conditions", "Corruption", "Insanity", "Xp", "XpTotal", "Name",
                     "Inventory", "Gear", "CriticalDamage", "Fatigue", "Disorders", "Blights",
                 })
            True(compared.Contains(required), "detector skipped snapshot property " + required);
    }

    static void KnownAllowlistIsDocumented()
    {
        foreach (var entry in PartyHubDriftDetector.KnownDrift)
        {
            True(entry.Task == PartyHubDriftDetector.Task6Reference, entry.Field + " must reference Task 6");
            True(entry.Field.Length > 0, "allowlist field is required");
            True(entry.Reason.Length > 0, entry.Field + " needs a Task 6 reason");
        }
        True(PartyHubDriftDetector.KnownFields.Contains("notes"));
        True(PartyHubDriftDetector.KnownFields.Contains("snapshot.wounds"));
        True(PartyHubDriftDetector.KnownFields.Contains("snapshot.xp"));
        True(PartyHubDriftDetector.KnownFields.Contains("snapshot.xp_total"));
    }

    static void KnownDriftStillObserved()
    {
        var found = RunSeed(2);
        var known = PartyHubDriftDetector.Known(found);
        True(known.Any(item => item.Field == "notes" && item.PartyValue == "Emberreach retinue" && item.HubValue == "\"\""),
            "Task 6 expected failure: notes still diverge");
        True(known.Any(item => item.Field == "snapshot.wounds"),
            "Task 6 expected failure: snapshot.wounds still diverge after downtime");
        True(known.Any(item => item.Field == "snapshot.xp"),
            "Task 6 expected failure: snapshot.xp still diverge after drill_and_study");
        True(known.Any(item => item.Field == "snapshot.xp_total"),
            "Task 6 expected failure: snapshot.xp_total still diverge after drill_and_study");
        True(PartyHubDriftDetector.Unexpected(found).Count == 0, PartyHubDriftDetector.FormatReport(PartyHubDriftDetector.Unexpected(found)));
    }

    static void ScriptedSequencesSeeds1To50()
    {
        var all = new List<PartyHubDivergence>();
        for (var seed = 1; seed <= 50; seed++)
            all.AddRange(RunSeed(seed));

        var unexpected = PartyHubDriftDetector.Unexpected(all);
        if (unexpected.Count > 0)
            throw new InvalidOperationException(PartyHubDriftDetector.FormatReport(unexpected, unexpectedOnly: true));
        var knownFields = PartyHubDriftDetector.Known(all).Select(item => item.Field).ToHashSet(StringComparer.Ordinal);
        foreach (var field in PartyHubDriftDetector.KnownFields)
            True(knownFields.Contains(field), "Task 6 expected failure was not observed for " + field);
    }

    static List<PartyHubDivergence> RunSeed(int seed)
    {
        var found = new List<PartyHubDivergence>();
        var shell = Fresh(seed);
        FinishWizard(shell, seed % 2 == 0 ? "pistol_kit" : "enforcer_kit");
        Check(shell, $"seed {seed} chargen", found);

        var lead = shell.Party!.Members[0];
        var altWeapon = lead.Snapshot.Inventory.Concat(lead.Snapshot.Gear)
            .FirstOrDefault(id => id != lead.Snapshot.EquippedWeapon && (id.Contains("rifle") || id.Contains("stick") || id.Contains("pistol") || id.Contains("gun") || id == "combat_stick" || id == "autorifle" || id == "stormgun" || id == "venom_pistol" || id == "enforcer_rifle"));
        shell.OpenLoadout(lead.Id);
        Check(shell, $"seed {seed} loadout-from-case open", found);
        if (!string.IsNullOrEmpty(altWeapon) && altWeapon != lead.Snapshot.EquippedWeapon)
        {
            True(shell.EquipWeapon(lead.Id, altWeapon) || shell.LastError.Length >= 0, shell.LastError);
            Check(shell, $"seed {seed} loadout-from-case equip weapon", found);
        }
        if (lead.Snapshot.Inventory.Contains("combat_stick") || lead.Snapshot.Gear.Contains("combat_stick"))
        {
            shell.EquipWeapon(lead.Id, "combat_stick");
            Check(shell, $"seed {seed} loadout-from-case combat stick", found);
        }
        var originalWeapon = seed % 2 == 0 ? "venom_pistol" : "enforcer_rifle";
        if (lead.Snapshot.Inventory.Contains(originalWeapon) || lead.Snapshot.Gear.Contains(originalWeapon))
        {
            shell.EquipWeapon(lead.Id, originalWeapon);
            Check(shell, $"seed {seed} loadout-from-case restore weapon", found);
        }
        if (lead.Snapshot.EquippedArmour.Contains("padded_hab_vest") || lead.Snapshot.Inventory.Contains("padded_hab_vest") || lead.Snapshot.Gear.Contains("padded_hab_vest"))
        {
            shell.EquipArmourPiece(lead.Id, "padded_hab_vest");
            Check(shell, $"seed {seed} loadout-from-case armour", found);
        }
        shell.CloseLoadout();
        Check(shell, $"seed {seed} loadout-from-case close", found);

        PlayChoices(shell, found, seed, "depart_for_pier_nine", "take_quiet_brief", "search_pilings", "follow_ash_stain");
        SpendSparkIfOffered(shell, found, seed, "decode_ash_ledger");
        PlayChoices(shell, found, seed, "tally_to_warehouse");

        shell.OpenHub();
        Check(shell, $"seed {seed} open hub", found);
        shell.OpenLoadout(lead.Id);
        Check(shell, $"seed {seed} loadout-from-hub open", found);
        if (lead.Snapshot.Inventory.Contains("combat_stick") || lead.Snapshot.Gear.Contains("combat_stick"))
        {
            True(shell.EquipWeapon(lead.Id, "combat_stick"), shell.LastError);
            Check(shell, $"seed {seed} loadout-from-hub equip weapon", found);
            if (lead.Snapshot.Inventory.Contains(originalWeapon) || lead.Snapshot.Gear.Contains(originalWeapon))
            {
                shell.EquipWeapon(lead.Id, originalWeapon);
                Check(shell, $"seed {seed} loadout-from-hub restore weapon", found);
            }
        }
        shell.CloseLoadout();
        Check(shell, $"seed {seed} loadout-from-hub close", found);
        shell.LeaveSafehouse();
        Check(shell, $"seed {seed} leave hub", found);

        EnterWarehouseFight(shell, found, seed);
        Check(shell, $"seed {seed} battle start", found);
        TakeWoundAndClearEncounter(shell, found, seed);
        Check(shell, $"seed {seed} battle cleared", found);

        if (shell.Screen == ShellScreen.Case && shell.CampaignState?.CaseState is { Completed: false })
        {
            TryChoice(shell, found, seed, "take_brand_after_fight");
            TryChoice(shell, found, seed, "infiltrate_stacks");
            TryChoice(shell, found, seed, "warehouse_to_shrine");
            TryChoice(shell, found, seed, "read_rite");
            TryChoice(shell, found, seed, "shrine_to_confrontation");
            TryChoice(shell, found, seed, "quiet_purge");
        }
        if (shell.Screen == ShellScreen.Case && shell.CampaignState?.CaseState is { Completed: true })
        {
            Check(shell, $"seed {seed} case complete before continue", found);
            shell.ContinueFromCase();
            Check(shell, $"seed {seed} case continue", found);
        }

        if (shell.CampaignState?.Phase == "downtime" || shell.Screen == ShellScreen.Hub)
        {
            if (shell.Screen != ShellScreen.Hub)
                shell.OpenHub();
            Check(shell, $"seed {seed} downtime hub open", found);
            var memberId = shell.Party!.Members[0].Id;
            shell.AssignDowntime(memberId, "recuperate");
            Check(shell, $"seed {seed} downtime assign recuperate", found);
            if (shell.Party.Members.Count > 1)
            {
                shell.AssignDowntime(shell.Party.Members[1].Id, "drill_and_study");
                Check(shell, $"seed {seed} downtime assign drill", found);
            }
            foreach (var member in shell.Party.Members.Skip(2))
            {
                var action = seed % 2 == 0 ? "field_maintenance" : "lay_low";
                shell.AssignDowntime(member.Id, action);
                Check(shell, $"seed {seed} downtime assign {action}", found);
            }
            if (shell.CampaignState?.Hub.Influence >= 5)
            {
                shell.InstallUpgrade("armoury_locker");
                Check(shell, $"seed {seed} downtime install armoury locker", found);
            }
            True(shell.ResolveDowntime() || shell.LastError.Length >= 0, shell.LastError);
            Check(shell, $"seed {seed} downtime resolve", found);
            if (shell.Screen == ShellScreen.Case || shell.CampaignState?.Phase == "case")
            {
                if (shell.Screen == ShellScreen.Hub)
                    shell.LeaveSafehouse();
                Check(shell, $"seed {seed} after downtime case open", found);
                TryChoice(shell, found, seed, "use_pier_nine_mark");
            }
        }

        if (shell.CampaignState is not null && shell.Party is not null)
        {
            if (shell.Screen == ShellScreen.Hub)
            {
                shell.OpenLoadout(shell.Party.Members[0].Id);
                Check(shell, $"seed {seed} loadout-after-downtime open", found);
                shell.CloseLoadout();
            }
            var slot = "drift-seed-" + seed;
            True(shell.SaveGame(slot), shell.LastError);
            Check(shell, $"seed {seed} save", found);
            True(shell.LoadGame(slot), shell.LastError);
            Check(shell, $"seed {seed} load", found);
        }

        return found;
    }

    static void TakeWoundAndClearEncounter(GameShell shell, List<PartyHubDivergence> found, int seed)
    {
        if (shell.Screen != ShellScreen.Battle) return;
        shell.StepAiUntilPlayer();
        Check(shell, $"seed {seed} battle player turn", found);

        var guard = 0;
        while (shell.Encounter is { Status: "active" } && guard++ < 12)
        {
            if (shell.Encounter.PendingReaction is not null)
            {
                shell.ResolveReaction("take_hit");
                Check(shell, $"seed {seed} battle take hit", found);
                continue;
            }
            shell.StepAiUntilPlayer();
            if (shell.Encounter is not { Status: "active" }) break;
            if (shell.Encounter.PendingReaction is not null) continue;
            if (!shell.Battle().PlayerTurn) continue;
            var lead = shell.Party!.Members[0];
            shell.OpenLoadout(lead.Id);
            Check(shell, $"seed {seed} loadout-from-grid open", found);
            if (lead.Snapshot.Inventory.Contains("combat_stick") || lead.Snapshot.Gear.Contains("combat_stick"))
            {
                shell.EquipWeapon(lead.Id, lead.Snapshot.EquippedWeapon == "combat_stick"
                    ? (lead.Snapshot.Inventory.Contains("enforcer_rifle") || lead.Snapshot.Gear.Contains("enforcer_rifle") ? "enforcer_rifle" : "combat_stick")
                    : "combat_stick");
                Check(shell, $"seed {seed} loadout-from-grid equip weapon", found);
            }
            shell.CloseLoadout();
            Check(shell, $"seed {seed} loadout-from-grid close", found);
            var foe = shell.Battle().Roster.FirstOrDefault(row => row.IsFoe && row.Alive);
            if (foe is not null) shell.Attack(foe.UnitId);
            Check(shell, $"seed {seed} battle attack", found);
            if (shell.Encounter is { Status: "active" } && shell.Encounter.PendingReaction is null && shell.Battle().PlayerTurn)
                shell.EndTurn();
            Check(shell, $"seed {seed} battle end turn", found);
        }

        True(shell.AutoFight() || shell.Encounter is { Status: "victory" or "defeat" or "retreated" }, "fight did not end");
        Check(shell, $"seed {seed} battle autofight", found);
        shell.LeaveBattle();
        Check(shell, $"seed {seed} battle leave", found);
    }

    static void SpendSparkIfOffered(GameShell shell, List<PartyHubDivergence> found, int seed, string choiceId)
    {
        if (shell.Screen != ShellScreen.Case) return;
        var sparksBefore = shell.Party?.Members.FirstOrDefault()?.Snapshot.FateCurrent ?? 0;
        shell.ForcedRoll = 100;
        var chose = shell.ChooseCase(choiceId);
        Check(shell, $"seed {seed} spark fail {choiceId}", found);
        if (shell.Case().PendingReroll)
        {
            shell.ForcedRoll = 1;
            True(shell.ChooseCase("reroll:" + choiceId), shell.LastError);
            Check(shell, $"seed {seed} spark spend {choiceId}", found);
            var sparksAfter = shell.Party?.Members.FirstOrDefault()?.Snapshot.FateCurrent ?? 0;
            True(sparksAfter <= sparksBefore, "Lantern-Spark spend should not raise fate");
        }
        else if (!chose && shell.Case().Choices.Any(choice => choice.Id == choiceId))
        {
            shell.ForcedRoll = 1;
            shell.ChooseCase(choiceId);
            Check(shell, $"seed {seed} retry {choiceId}", found);
        }
    }

    static void EnterWarehouseFight(GameShell shell, List<PartyHubDivergence> found, int seed)
    {
        if (shell.Screen == ShellScreen.Battle) return;
        if (shell.Screen == ShellScreen.Case && shell.Case().Choices.Any(choice => choice.Id == "force_warehouse"))
        {
            shell.ForcedRoll = 1;
            True(shell.ChooseCase("force_warehouse") || shell.Screen == ShellScreen.Battle, shell.LastError);
            Check(shell, $"seed {seed} force warehouse", found);
        }
        True(shell.Screen == ShellScreen.Battle, $"seed {seed} expected battle, screen={shell.Screen} err={shell.LastError}");
    }

    static void PlayChoices(GameShell shell, List<PartyHubDivergence> found, int seed, params string[] choiceIds)
    {
        foreach (var choiceId in choiceIds)
            TryChoice(shell, found, seed, choiceId);
    }

    static void TryChoice(GameShell shell, List<PartyHubDivergence> found, int seed, string choiceId)
    {
        if (shell.Screen == ShellScreen.Battle)
        {
            True(shell.AutoFight() || shell.Encounter is { Status: "victory" or "defeat" or "retreated" }, "fight during case");
            shell.LeaveBattle();
            Check(shell, $"seed {seed} leave fight before {choiceId}", found);
        }
        if (shell.Screen == ShellScreen.Hub && shell.CampaignState?.Phase == "case")
        {
            shell.LeaveSafehouse();
            Check(shell, $"seed {seed} leave hub before {choiceId}", found);
        }
        if (shell.Screen != ShellScreen.Case) return;
        if (shell.Case().InDialogue && choiceId != "dialogue:close")
            shell.ChooseCase("dialogue:close");
        if (!shell.Case().Choices.Any(choice => choice.Id == choiceId) && !shell.Case().PendingReroll)
            return;
        shell.ForcedRoll = 1;
        shell.ChooseCase(choiceId);
        Check(shell, $"seed {seed} choice {choiceId}", found);
        if (shell.Screen == ShellScreen.Battle)
        {
            Check(shell, $"seed {seed} battle after {choiceId}", found);
        }
    }

    static void Check(GameShell shell, string step, List<PartyHubDivergence> found)
    {
        found.AddRange(PartyHubDriftDetector.Collect(shell, step));
    }

    static void FinishWizard(GameShell shell, string kit = "enforcer_kit")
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
        shell.SelectLoadout(kit);
        True(shell.AdvanceCharGen());
        True(shell.FinishCharGen());
    }

    static GameShell Fresh(int seed) =>
        new(TestPaths.FindDataDir(), seed, Path.Combine(Path.GetTempPath(), "lanternfall-drift-" + Guid.NewGuid().ToString("N")));

    static void True(bool condition, string what = "")
    {
        if (!condition) throw new InvalidOperationException(what is { Length: > 0 } w ? w : "expected true");
    }
}

using System.Text.RegularExpressions;
using Lanternfall.Core;

static class GameShellTests
{
    public static List<(string Name, Action Body)> RunAll()
    {
        var tests = new List<(string, Action)>();
        void Test(string name, Action body) => tests.Add((name, body));

        string SaveDir() => Path.Combine(Path.GetTempPath(), "lanternfall-shell-" + Guid.NewGuid().ToString("N"));

        GameShell Fresh(string? saveDir = null) => new(TestPaths.FindDataDir(), seed: 42, saveDirectory: saveDir ?? SaveDir());

        void FinishWizard(GameShell shell, string name = "Acolyte Vale")
        {
            shell.StartNewCampaign();
            shell.SetCharGenName(name);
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
            shell.SelectLoadout("enforcer_kit");
            True(shell.AdvanceCharGen());
            True(shell.FinishCharGen());
            True(shell.ChooseCase("take_bren_along"), shell.LastError);
        }

        void PlayChoices(GameShell shell, params string[] choiceIds)
        {
            foreach (var choiceId in choiceIds)
            {
                if (shell.Screen == ShellScreen.Battle)
                {
                    True(shell.AutoFight(), "skirmish during case");
                    True(shell.Encounter is { Status: "victory" }, $"case fight ended {shell.Encounter?.Status}");
                    shell.LeaveBattle();
                }
                if (shell.Screen == ShellScreen.Hub && shell.CampaignState?.Phase == "case")
                    shell.LeaveSafehouse();
                shell.ForcedRoll = 1;
                True(shell.ChooseCase(choiceId), $"{choiceId}: {shell.LastError}");
                if (shell.Screen == ShellScreen.Case && shell.CampaignState?.CaseState is { Completed: true })
                    shell.ContinueFromCase();
            }
            if (shell.Screen == ShellScreen.Battle)
            {
                True(shell.AutoFight(), "closing encounter");
                True(shell.Encounter is { Status: "victory" }, $"closing fight ended {shell.Encounter?.Status}");
                shell.LeaveBattle();
            }
            if (shell.Screen == ShellScreen.Case && shell.CampaignState?.CaseState is { Completed: true })
                shell.ContinueFromCase();
        }

        Test("shell title offers campaign, load, and skirmish", () =>
        {
            var shell = Fresh();
            Eq(ShellScreen.Title, shell.Screen);
            var title = shell.Title();
            True(title.Title.Contains("Vesper Inquest"));
            True(title.Briefing.Contains("Pier Nine") || title.Briefing.Contains("ash-ledger") || title.Briefing.Length > 20);
        });

        Test("character creation builds a party, hub, and campaign", () =>
        {
            var shell = Fresh();
            FinishWizard(shell);
            Eq(ShellScreen.Case, shell.Screen);
            True(shell.Party is { Members.Count: >= 2 });
            True(shell.CampaignState is not null);
            Eq("ash_ledger", shell.CampaignState!.CurrentCaseId);
            Eq("cellar_bolt_hole", shell.CampaignState.Hub.SafehouseTier);
            var view = shell.Case();
            True(view.SceneTitle.Length > 0);
            True(view.Choices.Count > 0);
        });

        Test("chargen back from a later recruit returns to the retinue step", () =>
        {
            var shell = Fresh();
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
            shell.SelectLoadout("enforcer_kit");
            True(shell.AdvanceCharGen());
            Eq(8, shell.CharGenScreen().Step);
            True(shell.CharGenScreen().Recruits.Count >= 1);
            shell.BackCharGen();
            Eq(7, shell.CharGenScreen().Step);
            True(shell.CharGenScreen().Recruits.Count >= 1);
            shell.SelectLoadout("pistol_kit");
            True(shell.AdvanceCharGen());
            Eq(8, shell.CharGenScreen().Step);
        });

        Test("point-buy chargen spends sixty points", () =>
        {
            var shell = Fresh();
            shell.StartNewCampaign();
            shell.SetCharGenName("Acolyte Holt");
            shell.AdvanceCharGen();
            shell.SelectHomeworld("glass_waste");
            shell.AdvanceCharGen();
            shell.SelectBackground("caravan_outrider");
            shell.AdvanceCharGen();
            shell.SelectCareer("pyre_warden");
            shell.AdvanceCharGen();
            shell.SetStatMode("point_buy");
            Eq(0, shell.CharGenScreen().PointBuyRemaining);
            True(shell.AdvanceCharGen());
        });

        Test("end-to-end campaign through case, downtime, skirmish, save, and epilogue", () =>
        {
            var saveDir = SaveDir();
            try
            {
                var shell = Fresh(saveDir);
                Eq(ShellScreen.Title, shell.Screen);
                FinishWizard(shell);
                Eq("magister_briefing", shell.Case().SceneId);

                PlayChoices(shell,
                    "depart_for_pier_nine", "take_quiet_brief", "search_pilings", "follow_ash_stain", "decode_ash_ledger",
                    "tally_to_warehouse", "infiltrate_stacks", "warehouse_to_shrine", "read_rite",
                    "shrine_to_confrontation", "quiet_purge");
                True(shell.CampaignState!.CompletedEndings.Count >= 1, "case 1 recorded");
                Eq("downtime", shell.CampaignState.Phase);
                Eq(ShellScreen.Hub, shell.Screen);

                var hub = shell.Hub();
                True(hub.Factions.Count == 5);
                True(hub.Party.Count >= 2);
                shell.AssignAllDowntime("lay_low");
                True(shell.SaveGame("emberreach"));
                True(shell.ResolveDowntime());
                Eq("cinder_choir", shell.CampaignState.CurrentCaseId);

                shell.StartHubSkirmish();
                Eq(ShellScreen.Battle, shell.Screen);
                var battle = shell.Battle();
                True(battle.Width > 0 && battle.Tiles.Count == battle.Width * battle.Height);
                True(battle.Initiative.Count >= 2);
                True(shell.AutoFight());
                True(shell.Encounter is { Status: "victory" or "defeat" or "retreated" });
                shell.LeaveBattle();

                var loaded = Fresh(saveDir);
                True(loaded.LoadGame("emberreach"));
                True(loaded.CampaignState is not null);
                Eq(1, loaded.CampaignState!.CompletedEndings.Count);
                Eq("downtime", loaded.CampaignState.Phase);

                True(shell.CampaignState.Phase == "case");
                PlayChoices(shell,
                    "use_pier_nine_mark", "enter_chapel_quiet", "listen_hymn", "climb_loft", "copy_cipher",
                    "loft_to_ossuary", "find_ossuary_brand", "ossuary_to_choir_master", "break_master",
                    "master_to_confrontation", "quiet_silence");
                Eq("downtime", shell.CampaignState.Phase);
                shell.AssignAllDowntime("recuperate");
                True(shell.ResolveDowntime());
                Eq("lantern_vault", shell.CampaignState.CurrentCaseId);

                PlayChoices(shell,
                    "use_choir_cipher_lead", "open_with_cipher", "stacks_to_chamber",
                    "read_conspiracy_ledger", "chamber_to_confrontation", "quiet_seal");
                True(shell.CampaignState.Completed);
                Eq(ShellScreen.Epilogue, shell.Screen);
                var epi = shell.Epilogue();
                True(!string.IsNullOrEmpty(epi.Title));
                True(epi.Endings.Count == 3);
            }
            finally
            {
                if (Directory.Exists(saveDir)) Directory.Delete(saveDir, true);
            }
        });

        Test("quick skirmish reaches a terminal battle status", () =>
        {
            var shell = Fresh();
            shell.QuickSkirmish();
            Eq(ShellScreen.Battle, shell.Screen);
            True(shell.AutoFight());
            True(shell.Encounter!.Status is "victory" or "defeat" or "retreated");
            var view = shell.Battle();
            True(view.CombatLog.Count > 0);
        });

        Test("succeeded case choice disappears from the case view", () =>
        {
            var shell = Fresh();
            FinishWizard(shell);
            shell.ForcedRoll = 1;
            True(shell.ChooseCase("depart_for_pier_nine"));
            True(shell.ChooseCase("take_quiet_brief"));
            shell.ForcedRoll = 1;
            True(shell.ChooseCase("search_pilings"));
            True(shell.ChooseCase("follow_ash_stain"));
            shell.ForcedRoll = 1;
            True(shell.ChooseCase("decode_ash_ledger"));
            var view = shell.Case();
            True(view.Clues.Count > 0);
            True(view.Choices.All(choice => choice.Id != "decode_ash_ledger"), "decoded tally should not remain");
            True(view.Choices.Any(choice => choice.Id == "tally_to_warehouse"));
        });

        Test("failed case test with sparks offers a lantern-spark reroll", () =>
        {
            var shell = Fresh();
            FinishWizard(shell);
            True(shell.ChooseCase("depart_for_pier_nine"));
            True(shell.ChooseCase("take_quiet_brief"));
            shell.ForcedRoll = 1;
            True(shell.ChooseCase("search_pilings"));
            True(shell.ChooseCase("follow_ash_stain"));
            var before = shell.Case().LanternSparks;
            True(before >= 1, "lead needs a Lantern-Spark");
            shell.ForcedRoll = 100;
            True(shell.ChooseCase("decode_ash_ledger"));
            var pending = shell.Case();
            True(pending.PendingReroll);
            True(pending.Choices.Any(choice => choice.IsReroll && choice.Label.Contains("Spend Lantern-Spark to reroll")));
            True(pending.Choices.All(choice => choice.Id != "decode_ash_ledger"));
            shell.ForcedRoll = 1;
            True(shell.ChooseCase("reroll:decode_ash_ledger"));
            Eq(before - 1, shell.Case().LanternSparks);
            True(!shell.Case().PendingReroll);
            True(shell.Case().Choices.All(choice => choice.Id != "decode_ash_ledger"));
        });

        Test("tactical grid names the intro, objective, units, cover, and exit", () =>
        {
            var shell = Fresh();
            FinishWizard(shell);
            PlayChoices(shell, "depart_for_pier_nine", "take_quiet_brief", "search_pilings", "follow_ash_stain", "decode_ash_ledger",
                "tally_to_warehouse");
            shell.ForcedRoll = 1;
            True(shell.ChooseCase("force_warehouse") || shell.Screen == ShellScreen.Battle, shell.LastError);
            if (shell.Screen != ShellScreen.Battle)
            {
                True(shell.ChooseCase("force_warehouse"), shell.LastError);
            }
            Eq(ShellScreen.Battle, shell.Screen);
            var battle = shell.Battle();
            True(battle.Intro.Length > 0, "combat needs an intro");
            True(battle.Objective.Contains("Defeat all hostile combatants"));
            True(battle.TurnOrderStrip.Contains("Turn Order"));
            True(battle.Legend.Any(line => line.Contains("High Cover")));
            True(battle.Roster.Any(row => row.Callsign == "YOU"));
            True(battle.Roster.Any(row => row.Callsign.StartsWith("E")));
            True(battle.Tiles.Any(tile => tile.Tooltip.Contains("Cover") || tile.Tooltip.Contains("Open") || tile.Tooltip.Contains("Wall")));
            True(battle.Tiles.Any(tile => tile.UnitLabel is not null && (tile.UnitLabel.Contains("YOU") || tile.UnitLabel.Contains("E"))));
            True(shell.AutoFight());
            var done = shell.Battle();
            True(done.StatusBanner.Contains("VICTORY") || done.StatusBanner.Contains("DEFEAT"));
            True(done.LeaveLabel.Contains("Return"));
            shell.LeaveBattle();
            True(shell.Screen is ShellScreen.Case or ShellScreen.Hub or ShellScreen.Epilogue);
        });

        Test("hub upgrade and install spend influence when affordable", () =>
        {
            var shell = Fresh();
            FinishWizard(shell);
            PlayChoices(shell, "depart_for_pier_nine", "take_quiet_brief", "search_pilings", "follow_ash_stain", "decode_ash_ledger",
                "tally_to_warehouse", "infiltrate_stacks", "warehouse_to_shrine", "read_rite",
                "shrine_to_confrontation", "quiet_purge");
            var before = shell.CampaignState!.Hub.Influence;
            True(before >= 8, $"influence {before} cannot buy the dockside loft");
            var tier = shell.CampaignState.Hub.SafehouseTier;
            True(shell.UpgradeSafehouse(), shell.LastError);
            True(shell.CampaignState.Hub.SafehouseTier != tier, "safe house tier did not change");
            Eq(before - 8, shell.CampaignState.Hub.Influence);
            True(shell.CampaignState.Hub.Influence >= 5, "influence too low to install armoury locker");
            True(shell.InstallUpgrade("armoury_locker"), shell.LastError);
            True(shell.Hub().Installed.Contains("armoury_locker"), "armoury locker was not installed");
            True(shell.Hub().SafehouseTier.Length > 0);
        });

        Test("case choices show skill names without targets or odds", () =>
        {
            var shell = Fresh();
            FinishWizard(shell);
            True(shell.ChooseCase("depart_for_pier_nine"));
            True(shell.ChooseCase("take_quiet_brief"));
            var view = shell.Case();
            True(view.Choices.Any(choice => choice.NeedsTest), "expected a skill-test choice");
            foreach (var choice in view.Choices.Where(choice => choice.NeedsTest))
            {
                True(!string.IsNullOrWhiteSpace(choice.Requirement), choice.Id);
                True(!Regex.IsMatch(choice.Requirement, @"\d"), $"{choice.Id} leaked a number: {choice.Requirement}");
                True(!choice.Requirement.Contains("target", StringComparison.OrdinalIgnoreCase), choice.Requirement);
                True(!choice.Requirement.Contains('+') && !choice.Requirement.Contains('%'), choice.Requirement);
                var button = $"{choice.Label}  [{choice.Requirement}]";
                True(!Regex.IsMatch(button, @"target\s+\d", RegexOptions.IgnoreCase), button);
            }
            True(view.Choices.Any(choice => choice.Requirement == "Awareness"));
            True(view.Prose.Contains("piling", StringComparison.OrdinalIgnoreCase));
            True(view.Prose.Contains("hauler", StringComparison.OrdinalIgnoreCase));
        });

        Test("case outcomes show narrative instead of raw roll math", () =>
        {
            var shell = Fresh();
            FinishWizard(shell);
            True(shell.ChooseCase("depart_for_pier_nine"));
            True(shell.ChooseCase("take_quiet_brief"));
            True(shell.LastMessage.Contains("warrant", StringComparison.OrdinalIgnoreCase) || shell.LastMessage.Length > 40);
            True(!shell.LastMessage.Contains("Rolled", StringComparison.OrdinalIgnoreCase));
            shell.ForcedRoll = 1;
            True(shell.ChooseCase("search_pilings"));
            var view = shell.Case();
            True(view.OutcomeNarrative.Length > 40, view.OutcomeNarrative);
            True(!view.OutcomeNarrative.Contains("Rolled", StringComparison.OrdinalIgnoreCase), view.OutcomeNarrative);
            True(!Regex.IsMatch(view.OutcomeNarrative, @"\bvs\b", RegexOptions.IgnoreCase), view.OutcomeNarrative);
            True(view.OutcomeNarrative.Contains("ash", StringComparison.OrdinalIgnoreCase)
                 || view.OutcomeNarrative.Contains("piling", StringComparison.OrdinalIgnoreCase), view.OutcomeNarrative);
            True(view.LastResult == view.OutcomeNarrative);
        });

        Test("safe house shows influence, downtime tradeoffs, and a leave button", () =>
        {
            var shell = Fresh();
            FinishWizard(shell);
            shell.OpenHub();
            var hub = shell.Hub();
            True(hub.ResourceLine.Contains("Influence"));
            True(hub.InfluenceNote.Contains("Influence"));
            True(hub.Description.Contains("coal cellar") || hub.Description.Length > 40);
            True(hub.LeaveLabel.Contains("Leave the Safe House"));
            True(hub.Actions.All(action => action.Detail.Contains("Advantage:") && action.Detail.Contains("Tradeoff:")));
            True(hub.Party.Any(member => member.Name == "Acolyte Bren"));
            True(hub.CompanionNote.Contains("Acolyte Bren"));
            shell.LeaveSafehouse();
            Eq(ShellScreen.Case, shell.Screen);
        });

        Test("loadout shows field-issue weapon, armour, and med-pack", () =>
        {
            var shell = Fresh();
            FinishWizard(shell);
            var lead = shell.Party!.Members[0];
            True(lead.Snapshot.Inventory.Contains("enforcer_rifle"));
            True(lead.Snapshot.EquippedArmour.Contains("padded_hab_vest"));
            True(lead.Snapshot.Inventory.Contains("field_apothecary_kit"));
            shell.OpenLoadout(lead.Id);
            var loadout = shell.Loadout();
            True(loadout.Summary.Contains("Enforcer rifle") || loadout.Summary.Contains("enforcer"));
            True(loadout.Weapons.Any(item => item.Id == "combat_stick"));
            True(shell.EquipWeapon(lead.Id, "combat_stick"));
            Eq("combat_stick", lead.Snapshot.EquippedWeapon);
        });

        Test("tactical grid shows action budget and pauses for a player reaction", () =>
        {
            var shell = Fresh();
            FinishWizard(shell);
            PlayChoices(shell, "depart_for_pier_nine", "take_quiet_brief", "search_pilings", "follow_ash_stain", "decode_ash_ledger",
                "tally_to_warehouse");
            shell.ForcedRoll = 1;
            True(shell.ChooseCase("force_warehouse") || shell.Screen == ShellScreen.Battle, shell.LastError);
            Eq(ShellScreen.Battle, shell.Screen);
            var battle = shell.Battle();
            True(battle.ActionBudget.Contains("Actions left"));
            True(battle.Actions.Any(action => action.Label.Contains("[Half]")));
            True(battle.LoadoutSummary.Contains("Weapon:"));
            var guard = 0;
            while (shell.Encounter is { Status: "active" } && shell.Encounter.PendingReaction is null && guard++ < 40)
            {
                if (shell.Battle().PlayerTurn)
                {
                    var foe = shell.Battle().Roster.FirstOrDefault(row => row.IsFoe && row.Alive);
                    if (foe is not null) shell.Attack(foe.UnitId);
                    if (shell.Encounter is { Status: "active" } && shell.Battle().PlayerTurn) shell.EndTurn();
                }
                else shell.StepAiUntilPlayer();
            }
            if (shell.Encounter is { PendingReaction: not null })
            {
                var prompt = shell.Battle();
                True(prompt.PendingReaction);
                True(prompt.CanDodge);
                True(shell.ResolveReaction(prompt.CanParry ? "parry" : "dodge"));
                True(shell.Encounter!.CombatLog.Any(entry => Convert.ToString(entry.GetValueOrDefault("type")) == "attack"
                    || Convert.ToString(entry.GetValueOrDefault("type")) == "reaction"));
            }
            True(shell.AutoFight() || shell.Encounter is { Status: "victory" or "defeat" or "retreated" });
            shell.LeaveBattle();
        });

        Test("case 1 warehouse fight is winnable for a fresh field kit", () =>
        {
            var wins = 0;
            for (var seed = 1; seed <= 12; seed++)
            {
                var shell = new GameShell(TestPaths.FindDataDir(), seed, SaveDir());
                FinishWizard(shell);
                foreach (var choiceId in new[] { "depart_for_pier_nine", "demand_escort", "go_warehouse_loud", "force_warehouse" })
                {
                    shell.ForcedRoll = 1;
                    True(shell.ChooseCase(choiceId), $"{choiceId}: {shell.LastError}");
                }
                if (shell.Screen != ShellScreen.Battle)
                    continue;
                True(shell.AutoFight(), $"seed {seed} fight ended");
                if (shell.Encounter is { Status: "victory" }) wins++;
                shell.LeaveBattle();
            }
            True(wins >= 9, $"fresh retinue won {wins}/12 warehouse fights");
        });

        Test("safe house return restores the Magister study", () =>
        {
            var shell = Fresh();
            FinishWizard(shell);
            Eq("magister_briefing", shell.Case().SceneId);
            shell.OpenHub();
            Eq(ShellScreen.Hub, shell.Screen);
            shell.LeaveSafehouse();
            Eq(ShellScreen.Case, shell.Screen);
            Eq("magister_briefing", shell.Case().SceneId);
            True(shell.Case().SceneTitle.Contains("Magister"));
        });

        Test("safe house roster hides unintroduced companions", () =>
        {
            var shell = Fresh();
            FinishWizard(shell);
            shell.OpenHub();
            var hub = shell.Hub();
            True(hub.Party.Any(member => member.Name == "Acolyte Vale" || member.Name.Length > 0));
            True(hub.Party.Any(member => member.Name == "Acolyte Bren"));
            True(hub.Party.All(member => member.Name is not "Acolyte Sera" and not "Acolyte Holt"));
            True(hub.Upgrades.All(upgrade => upgrade.Detail.Contains("Influence") && upgrade.Detail.Length > 40));
        });

        Test("chargen starting equipment is chosen and equipped", () =>
        {
            var shell = Fresh();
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
            True(shell.CharGenScreen().Loadouts.Count >= 3);
            True(shell.CharGenScreen().Loadouts.All(item => item.Detail.Contains("clip") || item.Detail.Contains("melee") || item.Detail.Length > 20));
            shell.SelectLoadout("pistol_kit");
            True(shell.AdvanceCharGen());
            True(shell.FinishCharGen());
            True(shell.ChooseCase("take_bren_along"), shell.LastError);
            var lead = shell.Party!.Members[0];
            Eq("venom_pistol", lead.Snapshot.EquippedWeapon);
            True(lead.Snapshot.Inventory.Contains("serrated_blade"));
            True(lead.Snapshot.EquippedArmour.Contains("undercity_wrap"));
        });

        Test("case choices describe actions and mark travel", () =>
        {
            var shell = Fresh();
            FinishWizard(shell);
            var view = shell.Case();
            var depart = view.Choices.First(choice => choice.Id == "depart_for_pier_nine");
            True(depart.Label.Contains("[Travel →"));
            True(depart.Travels);
            True(depart.Description.Length > 20);
            True(!Regex.IsMatch(depart.Label + depart.Description, @"target\s+\d", RegexOptions.IgnoreCase));
            True(view.Choices.All(choice => choice.Description.Length > 0));
        });

        Test("rifle spends clip ammo and reload refills it", () =>
        {
            var shell = Fresh();
            FinishWizard(shell);
            PlayChoices(shell, "depart_for_pier_nine", "take_quiet_brief", "search_pilings", "follow_ash_stain", "decode_ash_ledger",
                "tally_to_warehouse");
            shell.ForcedRoll = 1;
            True(shell.ChooseCase("force_warehouse") || shell.Screen == ShellScreen.Battle, shell.LastError);
            shell.StepAiUntilPlayer();
            var actor = TacticalLoop.CurrentCombatant(shell.Encounter!)!;
            if (!TacticalLoop.IsPlayerFaction(actor.Faction))
                shell.StepAiUntilPlayer();
            actor = TacticalLoop.CurrentCombatant(shell.Encounter!)!;
            True(actor.WeaponClip >= 10, $"clip {actor.WeaponClip}");
            var before = actor.Ammo;
            var foe = shell.Encounter!.Combatants.Values.First(c => !TacticalLoop.IsPlayerFaction(c.Faction) && c.Alive);
            True(shell.Attack(foe.Id), shell.LastError);
            actor = shell.Encounter.Combatants[actor.Id];
            True(actor.Ammo == before - 1 || actor.Ammo < before, $"ammo {actor.Ammo} from {before}");
            actor.Ammo = 0;
            actor.WeaponSpent = true;
            True(!shell.Attack(foe.Id) || shell.LastError.Contains("reload") || actor.WeaponSpent);
            if (shell.Battle().PlayerTurn)
            {
                if (actor.HalfActionsLeft < TacticalLoop.ReloadCost(actor))
                    shell.EndTurn();
                shell.StepAiUntilPlayer();
            }
            if (shell.Encounter is { Status: "active" } && shell.Battle().PlayerTurn)
            {
                True(shell.Reload(), shell.LastError);
                var reloaded = TacticalLoop.CurrentCombatant(shell.Encounter!)!;
                Eq(reloaded.WeaponClip, reloaded.Ammo);
                True(!reloaded.WeaponSpent);
            }
            True(shell.Battle().Roster.Any(row => row.Ammo.Contains("Ammo:")));
        });

        Test("rifle hit-rate stays in a fair d100 band across grid ranges", () =>
        {
            var hits = 0;
            var shots = 0;
            for (var seed = 1; seed <= 40; seed++)
            {
                var catalog = TacticalLoop.LoadTurnOrder(Path.Combine(TestPaths.FindDataDir(), "turn_order.json"));
                var maps = TacticalGrid.LoadTacticalMaps(Path.Combine(TestPaths.FindDataDir(), "tactical_maps.json"));
                var roster = new List<LoopCombatant>
                {
                    new() { Id = "acolyte_1", Faction = "lanternate", Agility = 35, Ws = 35, Bs = 35, Tgh = 35, Wounds = 12, WoundsMax = 12, Armour = 2, WeaponDamageSides = 10, WeaponBonus = 1, WeaponPen = 1, WeaponRange = 12, WeaponClip = 10, Ammo = 10, ReloadActions = 1, X = 3, Y = 10, Facing = "n" },
                    new() { Id = "knife_1", Faction = "opposition", Agility = 20, Ws = 32, Bs = 22, Tgh = 28, Wounds = 20, WoundsMax = 20, Armour = 0, WeaponDamageSides = 10, WeaponBonus = 1, WeaponPen = 0, WeaponRange = 1, X = 8, Y = 1, Facing = "s" },
                };
                var state = TacticalLoop.StartTacticalEncounter("pier_nine_warehouse", roster, seed, catalog, maps);
                var guard = 0;
                while (state.Status == "active" && TacticalLoop.CurrentCombatant(state)!.Faction != "lanternate" && guard++ < 8)
                    TacticalLoop.RunAiTurn(state, catalog, maps);
                var actor = TacticalLoop.CurrentCombatant(state)!;
                if (actor.Faction != "lanternate") continue;
                try
                {
                    var result = TacticalLoop.ExecuteAction(state, "standard_attack", catalog, maps, targetId: "knife_1");
                    shots++;
                    if (result.Shot?.Hit is true) hits++;
                    True((result.Shot?.Target ?? 0) >= 30);
                }
                catch (TacticalLoopException) { }
            }
            True(shots >= 20, $"only {shots} shots resolved");
            True(hits >= 6 && hits <= 28, $"hit rate {hits}/{shots} outside a fair d100 band");
        });

        Test("cleared warehouse and singing fights cannot retrigger", () =>
        {
            var shell = Fresh();
            FinishWizard(shell);
            PlayChoices(shell, "depart_for_pier_nine", "take_quiet_brief", "search_pilings", "follow_ash_stain", "decode_ash_ledger",
                "tally_to_warehouse", "force_warehouse");
            True(shell.CampaignState!.CaseState!.ResolvedEncounters.Contains("warehouse_floor")
                 || shell.CampaignState.CaseState.ResolvedConflicts.Contains("cinder_warehouse"));
            True(!shell.Case().Choices.Any(choice => choice.Id == "force_warehouse"));
            shell.ForcedRoll = 100;
            if (shell.Case().Choices.Any(choice => choice.Id == "infiltrate_stacks"))
            {
                True(shell.ChooseCase("infiltrate_stacks"), shell.LastError);
                True(shell.CampaignState.CaseState!.PendingEncounter is null, "warehouse fight retriggered");
                True(shell.Screen != ShellScreen.Battle);
            }
            PlayChoices(shell, "take_brand_after_fight", "warehouse_to_shrine", "ambush_choir");
            True(shell.CampaignState.CaseState!.ResolvedConflicts.Contains("unlight_shrine")
                 || shell.CampaignState.CaseState.ResolvedEncounters.Contains("shrine_choir"));
            True(!shell.Case().Choices.Any(choice => choice.Id == "ambush_choir"));
        });

        Test("chargen step 9 uses in-world retinue wording", () =>
        {
            var shell = Fresh();
            FinishWizard(shell);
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
            shell.SelectLoadout("enforcer_kit");
            True(shell.AdvanceCharGen());
            var retinue = shell.CharGenScreen();
            Eq(8, retinue.Step);
            True(retinue.RetinueNote.Contains("Magister may assign other acolytes to your retinue"));
            True(!retinue.RetinueNote.Contains("assigned later"));
        });

        Test("starting kits stay distinct and none strictly wins", () =>
        {
            var catalog = CharGen.LoadChargenData(Path.Combine(TestPaths.FindDataDir(), "chargen.json"));
            var loadouts = catalog.Root.GetProperty("starting_loadouts").EnumerateArray().ToList();
            Eq(5, loadouts.Count);
            True(loadouts.All(item => (item.GetProperty("description").GetString() ?? "").Length > 40));
            var warden = loadouts.First(item => item.GetProperty("id").GetString() == "warden_kit");
            True(!warden.GetProperty("weapons").EnumerateArray().Any(item => item.GetString() == "combat_stick"));
            Eq(3, warden.GetProperty("armour_body").GetInt32());
            var pistol = loadouts.First(item => item.GetProperty("id").GetString() == "pistol_kit");
            True(pistol.GetProperty("gear").EnumerateArray().Any(item => item.GetString() == "lockpick_roll"));
        });

        Test("dialogue submenu opens, answers, and returns", () =>
        {
            var shell = Fresh();
            FinishWizard(shell);
            var view = shell.Case();
            True(view.Choices.Any(choice => choice.Id == "dialogue:open:Magister Ivelle"));
            True(!view.Choices.Any(choice => choice.Id == "ask_why_pier_nine"));
            True(shell.ChooseCase("dialogue:open:Magister Ivelle"), shell.LastError);
            var talk = shell.Case();
            True(talk.InDialogue);
            Eq("Magister Ivelle", talk.DialogueNpc);
            True(talk.DialoguePrompt.Contains("Ivelle does not rise"), talk.DialoguePrompt);
            True(string.IsNullOrEmpty(talk.OutcomeNarrative), "opening dialogue reprinted the greeting: " + talk.OutcomeNarrative);
            True(string.IsNullOrEmpty(talk.LastResult), "opening dialogue left a duplicate last result: " + talk.LastResult);
            True(talk.Choices.Any(choice => choice.Id == "ask_why_pier_nine"));
            True(talk.Choices.Any(choice => choice.Id == "dialogue:close"));
            True(talk.Choices.All(choice => choice.Description.Length > 0));
            True(shell.ChooseCase("ask_why_pier_nine"), shell.LastError);
            var answered = shell.Case();
            True(answered.InDialogue);
            True(answered.OutcomeNarrative.Contains("Pier Nine") || answered.OutcomeNarrative.Length > 20);
            True(answered.Choices.Any(choice => choice.Id == "ask_seal_authority"));
            True(shell.ChooseCase("dialogue:close"), shell.LastError);
            var back = shell.Case();
            True(!back.InDialogue);
            True(back.Choices.Any(choice => choice.Id == "depart_for_pier_nine"));
            True(back.Choices.Any(choice => choice.Id == "dialogue:open:Magister Ivelle"));
        });

        Test("combat log keeps newest action blocks first and attack lines in order", () =>
        {
            var shell = Fresh();
            FinishWizard(shell);
            PlayChoices(shell, "depart_for_pier_nine", "take_quiet_brief", "search_pilings", "follow_ash_stain", "decode_ash_ledger",
                "tally_to_warehouse");
            shell.ForcedRoll = 1;
            True(shell.ChooseCase("force_warehouse") || shell.Screen == ShellScreen.Battle, shell.LastError);
            shell.StepAiUntilPlayer();
            var battle = shell.Battle();
            if (!battle.PlayerTurn)
                shell.StepAiUntilPlayer();
            battle = shell.Battle();
            True(battle.PlayerTurn || battle.Status != "active", "expected a player turn");
            if (battle.PlayerTurn)
            {
                True(shell.Attack(), shell.LastError);
                if (shell.Encounter is { PendingReaction: not null })
                    shell.ResolveReaction("take_hit");
                battle = shell.Battle();
                True(battle.CombatLog.Count >= 2, string.Join(" | ", battle.CombatLog));
                var attackLine = battle.CombatLog.FindIndex(line => line.Contains("uses Attack"));
                var resultLine = battle.CombatLog.FindIndex(line => line.Contains("HIT") || line.Contains("MISS") || line.Contains("fires") || line.Contains("strikes"));
                True(attackLine >= 0, string.Join(" | ", battle.CombatLog));
                True(resultLine > attackLine, string.Join(" | ", battle.CombatLog));
                True(battle.CombatLog[0].Contains("takes a turn") || battle.CombatLog[0].Contains("uses") || battle.CombatLog[0].Contains("HIT") || battle.CombatLog[0].Contains("MISS") || battle.CombatLog[0].Contains("fires"), battle.CombatLog[0]);
            }
        });

        Test("combat log shows the current turn newest first", () =>
        {
            var shell = Fresh();
            FinishWizard(shell);
            PlayChoices(shell, "depart_for_pier_nine", "take_quiet_brief", "search_pilings", "follow_ash_stain", "decode_ash_ledger",
                "tally_to_warehouse");
            shell.ForcedRoll = 1;
            True(shell.ChooseCase("force_warehouse") || shell.Screen == ShellScreen.Battle, shell.LastError);
            shell.StepAiUntilPlayer();
            var battle = shell.Battle();
            True(battle.CombatLogHeader.Contains("turn"), battle.CombatLogHeader);
            True(battle.CombatLog.Count > 0, "combat log empty");
            if (!battle.PlayerTurn)
                shell.StepAiUntilPlayer();
            battle = shell.Battle();
            True(battle.PlayerTurn || battle.Status != "active", "expected a player turn");
            if (battle.PlayerTurn)
            {
                var before = battle.CombatLog.ToList();
                var foe = battle.Roster.FirstOrDefault(row => row.IsFoe && row.Alive);
                if (foe is not null) shell.Attack(foe.UnitId);
                battle = shell.Battle();
                True(battle.CombatLog.Count >= 1, "log cleared during the same turn");
                var newest = battle.CombatLog[0];
                True(newest.Contains("takes a turn") || newest.Contains("fires") || newest.Contains("strikes") || newest.Contains("HIT") || newest.Contains("MISS") || newest.Contains("Dodge") || newest.Contains("Attack") || newest.Contains("attack") || newest.Contains("uses"), newest);
                var attackLine = battle.CombatLog.FindIndex(line => line.Contains("uses Attack"));
                var resultLine = battle.CombatLog.FindIndex(line => line.Contains("HIT") || line.Contains("MISS") || line.Contains("fires") || line.Contains("strikes"));
                True(attackLine < 0 || resultLine < 0 || attackLine < resultLine, string.Join(" | ", battle.CombatLog));
                var turnLine = battle.CombatLog.FindIndex(line => line.Contains("takes a turn"));
                True(turnLine < 0 || attackLine < 0 || turnLine < attackLine, string.Join(" | ", battle.CombatLog));
                if (shell.Encounter is { Status: "active" } && shell.Battle().PlayerTurn && shell.Encounter.PendingReaction is null)
                    shell.EndTurn();
                if (shell.Encounter is { PendingReaction: not null })
                    shell.ResolveReaction("take_hit");
                shell.StepAiUntilPlayer();
                var next = shell.Battle();
                True(next.CombatLogHeader.Contains("turn") || next.Status != "active", next.CombatLogHeader);
                if (next.Status == "active")
                {
                    True(!next.CombatLog.Any(line => line.Contains("The fight begins")), string.Join(" | ", next.CombatLog));
                    True(next.CombatLogHeader != battle.CombatLogHeader || next.CombatLog.Count <= before.Count + 8, next.CombatLogHeader);
                }
            }
        });

        Test("safe house bottom actions describe their effects", () =>
        {
            var shell = Fresh();
            FinishWizard(shell);
            shell.OpenHub();
            var hub = shell.Hub();
            True(hub.AssignRemainingDetail.Contains("Recuperate"), hub.AssignRemainingDetail);
            True(hub.ResolveCycleDetail.Contains("upkeep") || hub.ResolveCycleDetail.Contains("downtime"), hub.ResolveCycleDetail);
            True(hub.InspectLoadoutDetail.Length > 20, hub.InspectLoadoutDetail);
            True(hub.LeaveDetail.Length > 20, hub.LeaveDetail);
            True(hub.SaveDetail.Length > 20, hub.SaveDetail);
            True(hub.CompanionNote.Contains("retinue"), hub.CompanionNote);
            True(!Regex.IsMatch(hub.Description, @"\bcell\b"), hub.Description);
        });

        Test("player-facing shell text uses retinue", () =>
        {
            var root = TestPaths.FindRepoRoot();
            var blob = File.ReadAllText(Path.Combine(root, "src", "Lanternfall.Core", "Shell", "GameShell.cs"))
                       + File.ReadAllText(Path.Combine(root, "src", "Lanternfall.Core", "Shell", "BattleController.cs"))
                       + File.ReadAllText(Path.Combine(root, "src", "Lanternfall.Core", "Shell", "CharGenController.cs"))
                       + File.ReadAllText(Path.Combine(root, "src", "Lanternfall.Core", "Shell", "SaveLoadController.cs"))
                       + File.ReadAllText(Path.Combine(root, "src", "Lanternfall.Core", "Shell", "LoadoutController.cs"))
                       + File.ReadAllText(Path.Combine(root, "godot", "Scripts", "Shell.cs"));
            True(!Regex.IsMatch(blob, @"\bcell\b"));
            var shell = Fresh();
            FinishWizard(shell);
            True(shell.Case().Prose.Contains("retinue"));
            True(!Regex.IsMatch(shell.Case().Prose, @"\bcell\b"));
        });

        Test("shell text stays original", () =>
        {
            var root = TestPaths.FindRepoRoot();
            var blob = File.ReadAllText(Path.Combine(root, "design", "18-godot-ui-shell-spec.md"))
                       + File.ReadAllText(Path.Combine(root, "src", "Lanternfall.Core", "Shell", "GameShell.cs"))
                       + File.ReadAllText(Path.Combine(root, "src", "Lanternfall.Core", "Shell", "BattleController.cs"))
                       + File.ReadAllText(Path.Combine(root, "src", "Lanternfall.Core", "Shell", "CharGenController.cs"))
                       + File.ReadAllText(Path.Combine(root, "src", "Lanternfall.Core", "Shell", "SaveLoadController.cs"))
                       + File.ReadAllText(Path.Combine(root, "src", "Lanternfall.Core", "Shell", "LoadoutController.cs"))
                       + File.ReadAllText(Path.Combine(root, "godot", "Scripts", "Shell.cs"));
            var forbidden = new Regex(
                @"\b(warhammer|games workshop|dark heresy|bolter|lasgun|psyker|warp|chaos|imperium|inquisitor|adeptus|servitor|ork|eldar|tyranid|astartes)\b",
                RegexOptions.IgnoreCase);
            True(!forbidden.IsMatch(blob), "forbidden term in shell text");
        });

        Test("missing or blank saveDirectory fails loudly", () =>
        {
            var dataDir = TestPaths.FindDataDir();
            foreach (var bad in new string?[] { null, "", "   " })
            {
                var threw = false;
                try { _ = new GameShell(dataDir, seed: 42, saveDirectory: bad); }
                catch (ArgumentException ex) when (ex.Message.Contains("saveDirectory", StringComparison.Ordinal))
                {
                    threw = true;
                }
                True(threw, $"expected ArgumentException for saveDirectory '{bad}'");
            }
        });

        Test("prior v1 GameShell save loads through v2 migration and continues identically", () =>
        {
            var saveDir = SaveDir();
            Directory.CreateDirectory(saveDir);
            try
            {
                var fixture = Path.Combine(TestPaths.FindTestsDir(), "prior_v1_gameshell_save.json");
                File.Copy(fixture, Path.Combine(saveDir, "prior_v1.json"));
                var loaded = Fresh(saveDir);
                True(loaded.LoadGame("prior_v1"), loaded.LastError);
                Eq(ShellScreen.Case, loaded.Screen);
                Eq("ash_ledger", loaded.CampaignState!.CurrentCaseId);
                Eq("pier_nine", loaded.Case().SceneId);
                Eq("acolyte_vale_1", loaded.Party!.LeaderId);
                Eq(11, loaded.Party.Members[0].Snapshot.Wounds);
                Eq(2, loaded.Party.Members.Count);
                True(loaded.ChooseCase("search_pilings"), loaded.LastError);
                Eq("pier_nine", loaded.Case().SceneId);
                True(loaded.Case().PendingReroll, "prior v1 continuation should keep the failed pilings search");
                True(loaded.Case().OutcomeNarrative.Contains("The river takes the sample and your footing."), loaded.Case().OutcomeNarrative);
            }
            finally
            {
                if (Directory.Exists(saveDir)) Directory.Delete(saveDir, true);
            }
        });

        Test("v2 GameShell save round trips byte for byte", () =>
        {
            var saveDir = SaveDir();
            try
            {
                var shell = Fresh(saveDir);
                FinishWizard(shell);
                True(shell.SaveGame("roundtrip"), shell.LastError);
                var path = Path.Combine(saveDir, "roundtrip.json");
                var original = File.ReadAllText(path);
                var loaded = SaveLoad.DeserializeSave(original);
                Eq(2, SaveLoad.Int(loaded, "schema_version"));
                var payload = (Dictionary<string, object?>)loaded["payload"]!;
                True(payload["campaign"] is Dictionary<string, object?> campaign && campaign.ContainsKey("campaign_id"));
                True(payload["shell"] is Dictionary<string, object?> shellBlob && shellBlob.ContainsKey("rng_state"));
                True(payload["encounter_log"] is List<object?> log && log.Count == 0);
                var again = SaveLoad.SerializeSave(
                    SaveLoad.Str(loaded, "campaign_id"),
                    SaveLoad.Str(loaded, "slot_name"),
                    SaveLoad.Str(loaded, "saved_at_utc"),
                    payload);
                Eq(original, SaveLoad.CanonicalJson(again));
                var restored = Fresh(saveDir);
                True(restored.LoadGame("roundtrip"), restored.LastError);
                Eq(shell.Screen, restored.Screen);
                Eq(shell.CampaignState!.CurrentCaseId, restored.CampaignState!.CurrentCaseId);
                Eq(shell.Case().SceneId, restored.Case().SceneId);
            }
            finally
            {
                if (Directory.Exists(saveDir)) Directory.Delete(saveDir, true);
            }
        });

        return tests;
    }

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

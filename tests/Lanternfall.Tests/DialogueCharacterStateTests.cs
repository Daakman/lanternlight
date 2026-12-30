using Lanternfall.Core;
using Lanternfall.Playtester;
using Lanternfall.TestSupport;

static class DialogueCharacterStateTests
{
    public static List<(string Name, Action Body)> RunAll()
    {
        var tests = new List<(string, Action)>();
        void Test(string name, Action body) => tests.Add((name, body));

        string SaveDir() => Path.Combine(Path.GetTempPath(), "lanternfall-dialogue-state-" + Guid.NewGuid().ToString("N"));
        GameShell Fresh() => new(TestPaths.FindDataDir(), seed: 42, saveDirectory: SaveDir());

        void FinishWizard(GameShell shell)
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
            shell.SelectLoadout("enforcer_kit");
            True(shell.AdvanceCharGen());
            True(shell.FinishCharGen(), shell.LastError);
            True(shell.ChooseCase("take_bren_along"), shell.LastError);
        }

        void WalkToWarehouse(GameShell shell)
        {
            FinishWizard(shell);
            True(shell.ChooseCase("depart_for_pier_nine"), shell.LastError);
            True(shell.ChooseCase("demand_escort"), shell.LastError);
            True(shell.ChooseCase("go_warehouse_loud"), shell.LastError);
            shell.ForcedRoll = 1;
            True(shell.ChooseCase("infiltrate_stacks"), shell.LastError);
        }

        Test("dialogue offers a Lantern-Spark reroll and declining it starts the encounter before the next choice", () =>
        {
            var shell = Fresh();
            WalkToWarehouse(shell);
            if (!shell.CampaignState!.CaseState!.Flags.Contains("infiltrated"))
                shell.CampaignState.CaseState.Flags.Add("infiltrated");
            True(shell.ChooseCase("dialogue:open:Broker Sallow"), shell.LastError);
            True(shell.Case().InDialogue);
            shell.ForcedRoll = 100;
            True(shell.ChooseCase("question_broker") || shell.CampaignState!.CaseState!.PendingReroll is not null, shell.LastError);
            True(shell.CampaignState!.CaseState!.PendingReroll is not null, "failed dialogue check should wait for a reroll");
            True(shell.Case().InDialogue);
            True(shell.Case().Choices.Any(c => c.IsReroll), "dialogue should offer the pending reroll");
            True(shell.ChooseCase("ask_runner_stacks"), shell.LastError);
            True(shell.CampaignState.CaseState!.PendingReroll is null, "picking another choice should decline the reroll");
            True(shell.Screen == ShellScreen.Battle || shell.CampaignState.CaseState.PendingEncounter is not null,
                "declined failure should start the encounter before the next choice");
            True(shell.LastError.Length == 0, shell.LastError);
        });

        Test("a rejected case choice leaves ForcedRoll and the RNG unchanged", () =>
        {
            var shell = Fresh();
            FinishWizard(shell);
            shell.ForcedRoll = 17;
            shell.ForcedTarget = 40;
            True(!shell.ChooseCase("no_such_choice"));
            Eq(17, shell.ForcedRoll);
            Eq(40, shell.ForcedTarget);
            True(shell.ChooseCase("depart_for_pier_nine"), shell.LastError);
            Eq<int?>(null, shell.ForcedRoll);
        });

        Test("new campaign and load clear leftover dialogue and battle session state", () =>
        {
            var dir = SaveDir();
            var shell = new GameShell(TestPaths.FindDataDir(), seed: 42, saveDirectory: dir);
            FinishWizard(shell);
            True(shell.ChooseCase("dialogue:open:Magister Ivelle"), shell.LastError);
            True(shell.Case().InDialogue);
            True(shell.SaveGame("session"), shell.LastError);
            shell.StartNewCampaign();
            FinishWizard(shell);
            True(!shell.Case().InDialogue, "new campaign kept the previous dialogue open");

            True(shell.ChooseCase("dialogue:open:Magister Ivelle"), shell.LastError);
            True(shell.LoadGame("session"), shell.LastError);
            True(!shell.Case().InDialogue, "load kept a dialogue that was not in the save");
        });

        Test("chargen preview stats match the committed recruit", () =>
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
            var preview = new Dictionary<string, int>(shell.CharGenScreen().Characteristics);
            True(shell.AdvanceCharGen());
            var gen = shell.CharGenScreen();
            shell.SelectSkill(gen.Skills[0].Id);
            shell.SelectTalent(gen.Talents[0].Id);
            True(shell.AdvanceCharGen());
            shell.RollOmenPackage();
            var omenRoll = shell.CharGenScreen().OmenRoll!.Value;
            True(shell.AdvanceCharGen());
            shell.SelectLoadout("enforcer_kit");
            True(shell.AdvanceCharGen());
            True(shell.FinishCharGen(), shell.LastError);
            var catalog = CharGen.LoadChargenData(Path.Combine(TestPaths.FindDataDir(), "chargen.json"));
            var expected = new Dictionary<string, int>(preview);
            var omen = catalog.Root.GetProperty("omens").EnumerateArray()
                .First(entry => omenRoll >= entry.GetProperty("min").GetInt32() && omenRoll <= entry.GetProperty("max").GetInt32());
            if (omen.TryGetProperty("characteristic_modifiers", out var mods))
                foreach (var prop in mods.EnumerateObject())
                    expected[prop.Name] = expected[prop.Name] + prop.Value.GetInt32();
            foreach (var pair in expected)
                Eq(pair.Value, shell.Party!.Members[0].Snapshot.Characteristics[pair.Key], pair.Key);
        });

        Test("a spent consumable leaves Gear and the loadout list", () =>
        {
            var shell = Fresh();
            FinishWizard(shell);
            var lead = shell.Party!.Members[0];
            if (!lead.Snapshot.Inventory.Contains("field_dressing") && !lead.Snapshot.Gear.Contains("field_dressing"))
            {
                lead.Snapshot.Inventory.Add("field_dressing");
                lead.Snapshot.Gear.Add("field_dressing");
            }
            lead.Snapshot.ConsumableUses["field_dressing"] = 1;
            lead.Snapshot.Wounds = Math.Max(1, lead.Snapshot.MaxWounds - 1);
            True(shell.UseConsumable(lead.Id, "field_dressing"), shell.LastError);
            True(!lead.Snapshot.Gear.Contains("field_dressing"));
            True(!lead.Snapshot.Inventory.Contains("field_dressing"));
            shell.OpenLoadout(lead.Id);
            True(!shell.Loadout().Consumables.Any(item => item.Id == "field_dressing"), "spent dressing still listed");
        });

        Test("fatigue and conditions carry into and out of battle", () =>
        {
            var shell = Fresh();
            FinishWizard(shell);
            var lead = shell.Party!.Members[0];
            lead.Snapshot.Fatigue = 2;
            lead.Snapshot.Conditions["bleeding"] = 1;
            shell.StartHubSkirmish();
            True(shell.Encounter is not null, shell.LastError);
            var combatant = shell.Encounter!.Combatants.Values.First(c => TacticalLoop.IsPlayerFaction(c.Faction));
            Eq(2, combatant.Fatigue);
            True(combatant.Conditions.Contains("bleeding"));
            combatant.Fatigue = 3;
            if (!combatant.Conditions.Contains("stunned"))
                combatant.Conditions.Add("stunned");
            foreach (var foe in shell.Encounter.Combatants.Values.Where(c => !TacticalLoop.IsPlayerFaction(c.Faction)))
            {
                foe.Wounds = 0;
                foe.Alive = false;
                foe.Dead = true;
            }
            TacticalLoop.RefreshStatus(shell.Encounter);
            shell.LeaveBattle();
            Eq(3, lead.Snapshot.Fatigue);
            True(lead.Snapshot.Conditions.ContainsKey("bleeding"));
            True(lead.Snapshot.Conditions.ContainsKey("stunned"));
        });

        Test("weapon and armour swaps are refused during battle", () =>
        {
            var shell = Fresh();
            FinishWizard(shell);
            shell.StartHubSkirmish();
            True(shell.Encounter is not null, shell.LastError);
            var lead = shell.Party!.Members[0];
            True(!shell.EquipWeapon(lead.Id, lead.Snapshot.EquippedWeapon));
            Eq("cannot change weapons or armour during a battle", shell.LastError);
            True(!shell.EquipArmourPiece(lead.Id, "padded_hab_vest"));
            Eq("cannot change weapons or armour during a battle", shell.LastError);
        });

        Test("unowned armour cannot be equipped", () =>
        {
            var shell = Fresh();
            FinishWizard(shell);
            var lead = shell.Party!.Members[0];
            lead.Snapshot.Inventory.Remove("riveted_plate_cuirass");
            lead.Snapshot.Gear.Remove("riveted_plate_cuirass");
            True(!shell.EquipArmourPiece(lead.Id, "riveted_plate_cuirass"));
            Eq("that armour is not in inventory", shell.LastError);
            True(!lead.Snapshot.EquippedArmour.Contains("riveted_plate_cuirass"));
        });

        Test("AssignAllDowntime keeps existing assignments and reports failure", () =>
        {
            var shell = Fresh();
            FinishWizard(shell);
            void Choose(string id)
            {
                if (shell.Screen == ShellScreen.Battle)
                {
                    foreach (var foe in shell.Encounter!.Combatants.Values.Where(c => !TacticalLoop.IsPlayerFaction(c.Faction)))
                    {
                        foe.Wounds = 0;
                        foe.Alive = false;
                        foe.Dead = true;
                    }
                    TacticalLoop.RefreshStatus(shell.Encounter);
                    shell.LeaveBattle();
                }
                shell.ForcedRoll = 1;
                True(shell.ChooseCase(id), $"{id}: {shell.LastError} screen={shell.Screen}");
            }
            Choose("depart_for_pier_nine");
            Choose("take_quiet_brief");
            Choose("search_pilings");
            Choose("follow_ash_stain");
            Choose("decode_ash_ledger");
            Choose("tally_to_warehouse");
            Choose("force_warehouse");
            Choose("take_brand_after_fight");
            Choose("warehouse_to_shrine");
            Choose("ambush_choir");
            Choose("shrine_fight_to_confrontation");
            foreach (var member in shell.Party!.Members)
            {
                member.Snapshot.Wounds = Math.Max(1, member.Snapshot.MaxWounds);
                member.Snapshot.CriticalDamage = 0;
            }
            Choose("loud_purge");
            if (shell.Screen == ShellScreen.Battle)
            {
                foreach (var foe in shell.Encounter!.Combatants.Values.Where(c => !TacticalLoop.IsPlayerFaction(c.Faction)))
                {
                    foe.Wounds = 0;
                    foe.Alive = false;
                    foe.Dead = true;
                }
                TacticalLoop.RefreshStatus(shell.Encounter);
                shell.LeaveBattle();
            }
            if (shell.Screen == ShellScreen.Case)
                True(shell.ChooseCase("continue_from_ending"), shell.LastError);
            Eq("downtime", shell.CampaignState!.Phase);
            var lead = shell.Party.Members[0];
            True(shell.AssignDowntime(lead.Id, "lay_low"), shell.LastError);
            True(shell.AssignAllDowntime("recuperate"), shell.LastError);
            Eq("lay_low", shell.CampaignState.Hub.Assignments[lead.Id]["action_id"]);
        });

        Test("a bleeding wipe retry stays playable and stun duration carries", () =>
        {
            var shell = Fresh();
            FinishWizard(shell);
            True(shell.ChooseCase("depart_for_pier_nine"), shell.LastError);
            True(shell.ChooseCase("demand_escort"), shell.LastError);
            True(shell.ChooseCase("go_warehouse_loud"), shell.LastError);
            shell.ForcedRoll = 1;
            True(shell.ChooseCase("force_warehouse") || shell.Screen == ShellScreen.Battle, shell.LastError);
            Eq(ShellScreen.Battle, shell.Screen);
            foreach (var unit in shell.Encounter!.Combatants.Values.Where(c => TacticalLoop.IsPlayerFaction(c.Faction)))
            {
                unit.Wounds = 0;
                unit.Alive = false;
                if (!unit.Conditions.Contains("bleeding")) unit.Conditions.Add("bleeding");
                if (!unit.Conditions.Contains("stunned")) unit.Conditions.Add("stunned");
                unit.ConditionRounds["stunned"] = 3;
            }
            Eq("defeat", TacticalLoop.RefreshStatus(shell.Encounter));
            shell.LeaveBattle();
            shell.OpenHub();
            True(shell.Party!.Members.Where(m => m.Active).All(m => m.Snapshot.Wounds >= 1));
            True(shell.Party.Members.Where(m => m.Active).All(m => !m.Snapshot.Conditions.ContainsKey("bleeding")), "wipe recovery should clear bleeding");
            True(shell.Party.Members.Any(m => m.Snapshot.Conditions.GetValueOrDefault("stunned") == 3), "stun should survive wipe recovery");
            True(shell.EnterPendingEncounter(), shell.LastError);
            var stunned = shell.Encounter!.Combatants.Values.First(c => TacticalLoop.IsPlayerFaction(c.Faction) && c.Conditions.Contains("stunned"));
            True(stunned.ConditionRounds.GetValueOrDefault("stunned") >= 1, "stun duration should carry into the retry");
            True(shell.Encounter.Combatants.Values.Where(c => TacticalLoop.IsPlayerFaction(c.Faction)).All(c => c.Wounds >= 1));
            if (!shell.Encounter.TurnBegun)
                TacticalLoop.BeginTurn(shell.Encounter);
            True(shell.Encounter.Combatants.Values.Where(c => TacticalLoop.IsPlayerFaction(c.Faction)).All(c => c.Wounds >= 1),
                "a carried condition killed the unit before its first action");
        });

        Test("stun rounds survive leaving and re-entering battle", () =>
        {
            var shell = Fresh();
            FinishWizard(shell);
            shell.StartHubSkirmish();
            var combatant = shell.Encounter!.Combatants.Values.First(c => TacticalLoop.IsPlayerFaction(c.Faction));
            if (!combatant.Conditions.Contains("stunned")) combatant.Conditions.Add("stunned");
            combatant.ConditionRounds["stunned"] = 3;
            foreach (var foe in shell.Encounter.Combatants.Values.Where(c => !TacticalLoop.IsPlayerFaction(c.Faction)))
            {
                foe.Wounds = 0;
                foe.Alive = false;
                foe.Dead = true;
            }
            Eq(3, combatant.ConditionRounds.GetValueOrDefault("stunned"));
            TacticalLoop.RefreshStatus(shell.Encounter);
            shell.LeaveBattle();
            var carried = shell.Party!.Members.First(m => m.Snapshot.Conditions.ContainsKey("stunned"));
            Eq(3, carried.Snapshot.Conditions.GetValueOrDefault("stunned"));
            shell.StartHubSkirmish();
            var again = shell.Encounter!.Combatants.Values.First(c => c.Conditions.Contains("stunned"));
            True(again.ConditionRounds.GetValueOrDefault("stunned") is 3 or 2, "stun rounds should carry into the next battle");
        });

        Test("a crafted save cannot equip unowned armour", () =>
        {
            var dir = SaveDir();
            var shell = new GameShell(TestPaths.FindDataDir(), seed: 42, saveDirectory: dir);
            FinishWizard(shell);
            True(shell.SaveGame("owned"), shell.LastError);
            var lead = shell.Party!.Members[0];
            lead.Snapshot.EquippedArmour.Add("riveted_plate_cuirass");
            lead.Snapshot.Inventory.Remove("riveted_plate_cuirass");
            lead.Snapshot.Gear.Remove("riveted_plate_cuirass");
            True(shell.SaveGame("crafted"), shell.LastError);
            True(!shell.LoadGame("crafted"));
            True(shell.LastError.Contains("not in inventory or gear"), shell.LastError);
            True(shell.LoadGame("owned"), shell.LastError);
        });

        Test("a pending reroll does not report Subtlety as already settled", () =>
        {
            var shell = Fresh();
            FinishWizard(shell);
            True(shell.ChooseCase("depart_for_pier_nine"), shell.LastError);
            var before = shell.CampaignState!.CaseState!.Subtlety;
            shell.ForcedRoll = 100;
            True(shell.ChooseCase("bribe_watch") || shell.CampaignState.CaseState.PendingReroll is not null, shell.LastError);
            if (shell.CampaignState.CaseState.PendingReroll is null)
                return;
            True(!shell.LastMessage.Contains("is now"), shell.LastMessage);
            True(shell.LastMessage.Contains("not settled"), shell.LastMessage);
            Eq(before, shell.CampaignState.CaseState.Subtlety);
        });

        Test("menu wandering after a defeat is stuck when the case does not progress", () =>
        {
            var shell = Fresh();
            FinishWizard(shell);
            True(shell.ChooseCase("depart_for_pier_nine"), shell.LastError);
            True(shell.ChooseCase("demand_escort"), shell.LastError);
            True(shell.ChooseCase("go_warehouse_loud"), shell.LastError);
            shell.ForcedRoll = 1;
            True(shell.ChooseCase("force_warehouse") || shell.Screen == ShellScreen.Battle, shell.LastError);
            foreach (var unit in shell.Encounter!.Combatants.Values.Where(c => TacticalLoop.IsPlayerFaction(c.Faction)))
            {
                unit.Wounds = 0;
                unit.Alive = false;
            }
            Eq("defeat", TacticalLoop.RefreshStatus(shell.Encounter));
            var detector = new StuckDetector();
            detector.Initialize(shell);
            detector.Observe(shell, 0, 42, "defeat");
            shell.LeaveBattle();
            shell.OpenHub();
            detector.Observe(shell, 1, 42, "Safe House");
            detector.NoteFailedForward();
            FuzzStuckReport? stuck = null;
            for (var step = 0; step < 30 && stuck is null; step++)
            {
                if (step % 3 == 0) shell.OpenLoadout();
                else if (step % 3 == 1) shell.CloseLoadout();
                else shell.OpenSave();
                stuck = detector.Observe(shell, step, 42, step % 3 == 2 ? "Save Game" : "Inspect Loadout");
            }
            True(stuck is not null, "menu wandering after defeat should count as stuck");
        });

        Test("a failed forward action is reported by the action guard", () =>
        {
            var shell = Fresh();
            var report = new FuzzReportData();
            PlayerScreen.Render(shell, out var actions);
            var start = actions.First(a => a.Label.Contains("Start New Emberreach"));
            True(ActionGuard.Apply(shell, start, report, 0, 42));
            var fake = new PlayerScreen.ActionItem { Label = "Enter the confrontation", Apply = () => false, ScreenAtRender = shell.Screen };
            True(!ActionGuard.Apply(shell, fake, report, 1, 42));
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

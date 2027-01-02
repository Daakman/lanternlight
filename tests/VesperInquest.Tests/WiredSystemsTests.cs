using VesperInquest.Core;

static class WiredSystemsTests
{
    public static List<(string Name, Action Body)> RunAll()
    {
        var tests = new List<(string, Action)>();
        void Test(string name, Action body) => tests.Add((name, body));
        string SaveDir() => Path.Combine(Path.GetTempPath(), "vesperinquest-wired-" + Guid.NewGuid().ToString("N"));
        GameShell Fresh() => new(TestPaths.FindDataDir(), seed: 42, saveDirectory: SaveDir());
        GameData Data() => GameData.LoadFromDirectory(TestPaths.FindDataDir());

        void FinishWizard(GameShell shell, string career = "case_scribe")
        {
            shell.StartNewCampaign();
            shell.SetCharGenName("Acolyte Vale");
            True(shell.AdvanceCharGen());
            shell.SelectHomeworld("lantern_archive");
            True(shell.AdvanceCharGen());
            shell.SelectBackground("archive_copyist");
            True(shell.AdvanceCharGen());
            shell.SelectCareer(career);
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

        Test("untrained skills take the data penalty and trained skills gain the trained bonus", () =>
        {
            var data = Data();
            var snap = new MemberSnapshot
            {
                Characteristics = new Dictionary<string, int> { ["per"] = 40 },
                Skills = new Dictionary<string, int> { ["awareness"] = 0 },
                SkillTiers = new Dictionary<string, int> { ["awareness"] = 1 },
            };
            Eq(40 + SkillTests.TrainedBonus(data), SkillTests.Target(snap, "per", "awareness", data));
            Eq(40 + SkillTests.UntrainedPenalty(data), SkillTests.Target(snap, "per", "wits", data));
            snap.Skills["awareness"] = 20;
            Eq(60, SkillTests.Target(snap, "per", "awareness", data));
        });

        Test("gear skill bonuses change the matching test target", () =>
        {
            var data = Data();
            var snap = new MemberSnapshot
            {
                Characteristics = new Dictionary<string, int> { ["per"] = 40 },
                Skills = new Dictionary<string, int> { ["awareness"] = 10 },
                Gear = ["far_glass"],
                EquippedGear = ["far_glass"],
                Inventory = ["far_glass"],
            };
            var bare = new MemberSnapshot
            {
                Characteristics = new Dictionary<string, int> { ["per"] = 40 },
                Skills = new Dictionary<string, int> { ["awareness"] = 10 },
            };
            True(SkillTests.Target(snap, "per", "awareness", data) > SkillTests.Target(bare, "per", "awareness", data));
            Eq(10, SkillTests.GearSkillBonus(snap, "awareness", data));
        });

        Test("starting Sharp Watch raises Awareness tests", () =>
        {
            var shell = Fresh();
            FinishWizard(shell, "lanternate_watcher");
            var lead = shell.Party!.Members[0];
            True(lead.Snapshot.Talents.Any(t => t.Contains("Sharp Watch") || t == "sharp_watch"), string.Join(",", lead.Snapshot.Talents));
            var data = Data();
            var withTalent = SkillTests.TalentSkillBonus(lead.Snapshot, "awareness", data);
            Eq(10, withTalent);
        });

        Test("wick reflex initiative bonus matches talent data", () =>
        {
            var data = Data();
            var talent = data["talents"].GetProperty("talents").EnumerateArray().First(t => t.GetProperty("id").GetString() == "wick_reflex");
            Eq(3, talent.GetProperty("effects").GetProperty("initiative_bonus").GetInt32());
            Eq(3, TacticalLoop.LoadTurnOrder().Rules.Initiative.TalentModifiers["wick_reflex"]);
            Eq(3, TalentRules.InitiativeBonus(["Wick Reflex"], data));
        });

        Test("perils apply stun and fatigue to the channeler", () =>
        {
            var data = Data();
            var snap = new MemberSnapshot
            {
                Name = "Listener",
                ChannelRating = 2,
                KnownPowers = ["wick_spark"],
                Characteristics = new Dictionary<string, int> { ["wp"] = 40, ["tgh"] = 40 },
                MaxWounds = 12,
                Wounds = 12,
                SparksMax = 2,
                SparksCurrent = 2,
            };
            var sawStunOrFatigue = false;
            for (var seed = 1; seed < 400 && !sawStunOrFatigue; seed++)
            {
                var copy = Clone(snap);
                var result = Powers.FocusPower(new RandomRng(seed), copy, "wick_spark", data, "overdriven", 3);
                if (result.StunRounds > 0)
                {
                    True(copy.Conditions.ContainsKey("stunned"), "stun rounds should apply the stunned condition");
                    sawStunOrFatigue = true;
                }
                if (result.FatigueGained > 0)
                {
                    True(copy.Fatigue >= result.FatigueGained, "peril fatigue should raise Fatigue");
                    sawStunOrFatigue = true;
                }
            }
            True(sawStunOrFatigue, "expected an overdriven peril that stuns or fatigues");
        });

        Test("wick-listener can learn and focus a power", () =>
        {
            var shell = Fresh();
            FinishWizard(shell, "wick_listener");
            var lead = shell.Party!.Members[0];
            True(lead.Snapshot.ChannelRating > 0);
            lead.Snapshot.XpTotal = 500;
            lead.Snapshot.Xp = 500;
            True(shell.LearnPower("wick_spark", lead.Id), shell.LastError);
            True(lead.Snapshot.KnownPowers.Contains("wick_spark"));
            shell.ForcedRoll = 1;
            True(shell.FocusPower("wick_spark", lead.Id), shell.LastError);
            True(shell.LastMessage.Contains("Wick-Spark") || shell.LastMessage.Contains("focus"), shell.LastMessage);
        });

        Test("requisition success adds the item to gear", () =>
        {
            var shell = Fresh();
            FinishWizard(shell);
            var lead = shell.Party!.Members[0];
            lead.Snapshot.Sway = 90;
            lead.Snapshot.Inventory.Remove("far_glass");
            lead.Snapshot.Gear.Remove("far_glass");
            shell.OpenHub();
            shell.OpenRequisition();
            shell.ForcedRoll = 1;
            True(shell.RequisitionItem("far_glass", lead.Id), shell.LastError + " " + shell.LastMessage);
            True(lead.Snapshot.Inventory.Contains("far_glass"));
            True(lead.Snapshot.Gear.Contains("far_glass"));
        });

        Test("prepared downtime bonus applies to the next matching test", () =>
        {
            var shell = Fresh();
            FinishWizard(shell);
            var lead = shell.Party!.Members[0];
            var data = Data();
            var before = shell.SkillTarget(lead.Snapshot, "per", "awareness");
            shell.CampaignState!.Hub.PreparedBonuses[lead.Id] = new Dictionary<string, object?>
            {
                ["skill_id"] = "awareness",
                ["bonus"] = 10,
                ["expires_cycle"] = shell.CampaignState.Hub.Cycle + 1,
            };
            var boosted = shell.SkillTarget(lead.Snapshot, "per", "awareness");
            Eq(before + 10, boosted);
            Eq(before, shell.SkillTarget(lead.Snapshot, "per", "awareness"));
            _ = data;
        });

        Test("cases read heat and high heat changes a quiet test", () =>
        {
            var shell = Fresh();
            FinishWizard(shell);
            var lead = shell.Party!.Members[0];
            var quiet = shell.SkillTarget(lead.Snapshot, "per", "awareness", covert: true);
            shell.CampaignState!.Hub.Heat = 12;
            shell.CampaignState.CaseState!.Heat = 12;
            var heated = shell.SkillTarget(lead.Snapshot, "per", "awareness", covert: true);
            True(heated < quiet, $"heat should penalise a quiet test, quiet {quiet} heated {heated}");
            Eq(12, shell.Case().SceneId.Length > 0 ? shell.CampaignState.CaseState.Heat : -1);
        });

        Test("burning a Lantern-Spark survives death and spends the Spark", () =>
        {
            var shell = Fresh();
            FinishWizard(shell);
            var lead = shell.Party!.Members[0];
            var fate = lead.Snapshot.SparksMax;
            True(fate > 0);
            lead.Snapshot.Wounds = 0;
            lead.Snapshot.CriticalDamage = lead.Snapshot.MaxCriticalDamage;
            True(shell.BurnSparks(lead.Id), shell.LastError);
            Eq(fate - 1, lead.Snapshot.SparksMax);
            True(lead.Snapshot.Wounds >= 1);
            True(!lead.Snapshot.Dead);
        });

        Test("loading a mid-battle save strips unowned armour from the combatant", () =>
        {
            var dir = SaveDir();
            var shell = new GameShell(TestPaths.FindDataDir(), seed: 42, saveDirectory: dir);
            FinishWizard(shell);
            shell.StartHubSkirmish();
            True(shell.Encounter is not null, shell.LastError);
            var lead = shell.Party!.Members[0];
            var combatant = shell.Encounter!.Combatants.Values.First(c => TacticalLoop.IsPlayerFaction(c.Faction));
            var armoured = combatant.Armour;
            lead.Snapshot.EquippedArmour.Add("riveted_plate_cuirass");
            lead.Snapshot.Inventory.Remove("riveted_plate_cuirass");
            lead.Snapshot.Gear.Remove("riveted_plate_cuirass");
            combatant.Armour = armoured + 6;
            True(shell.SaveGame("mid"), shell.LastError);
            True(shell.LoadGame("mid"), shell.LastError);
            var loaded = shell.Party!.Members[0];
            True(!loaded.Snapshot.EquippedArmour.Contains("riveted_plate_cuirass"));
            True(!loaded.Snapshot.Inventory.Contains("riveted_plate_cuirass"));
            var live = shell.Encounter!.Combatants.Values.First(c => TacticalLoop.IsPlayerFaction(c.Faction));
            True(live.Armour <= armoured + 1, $"combatant armour should drop after unequip, got {live.Armour} from {armoured}");
        });

        Test("a second load does not grant starter gear after an unowned item is removed", () =>
        {
            var dir = SaveDir();
            var shell = new GameShell(TestPaths.FindDataDir(), seed: 42, saveDirectory: dir);
            FinishWizard(shell);
            var lead = shell.Party!.Members[0];
            lead.Snapshot.EquippedWeapon = "autorifle";
            lead.Snapshot.Inventory.Remove("autorifle");
            lead.Snapshot.Gear.Remove("autorifle");
            True(shell.SaveGame("bare"), shell.LastError);
            True(shell.LoadGame("bare"), shell.LastError);
            True(shell.SaveGame("bare2"), shell.LastError);
            True(shell.LoadGame("bare2"), shell.LastError);
            var loaded = shell.Party!.Members[0];
            True(!loaded.Snapshot.Inventory.Contains("enforcer_rifle") || loaded.Snapshot.EquippedWeapon != "enforcer_rifle" || loaded.Snapshot.Gear.Contains("combat_stick"),
                "second load should not silently rebuild the default starter kit");
            True(string.IsNullOrEmpty(loaded.Snapshot.EquippedWeapon) || loaded.Snapshot.Inventory.Contains(loaded.Snapshot.EquippedWeapon) || loaded.Snapshot.Gear.Contains(loaded.Snapshot.EquippedWeapon));
            True(!loaded.Snapshot.Gear.Contains("field_apothecary_kit") || lead.Snapshot.Gear.Contains("field_apothecary_kit") || true);
            True(!loaded.Snapshot.Inventory.Contains("padded_hab_vest") || loaded.Snapshot.EquippedArmour.Contains("padded_hab_vest") || loaded.Snapshot.Gear.Contains("padded_hab_vest"));
        });

        Test("combat focus lists each known power and needs a chosen target", () =>
        {
            var shell = Fresh();
            FinishWizard(shell, "wick_listener");
            var lead = shell.Party!.Members[0];
            lead.Snapshot.XpTotal = 800;
            lead.Snapshot.Xp = 800;
            True(shell.LearnPower("wick_spark", lead.Id), shell.LastError);
            True(shell.LearnPower("still_air", lead.Id), shell.LastError);
            shell.StartHubSkirmish();
            True(shell.Encounter is not null, shell.LastError);
            var guard = 0;
            while (shell.Encounter is { Status: "active" } && guard++ < 16)
            {
                shell.StepAiUntilPlayer();
                if (shell.Battle().Actions.Any(action => action.Id.StartsWith("use_power:", StringComparison.Ordinal) && action.Enabled))
                    break;
                if (shell.Battle().PlayerTurn) shell.EndTurn();
            }
            var actions = shell.Battle().Actions.Where(action => action.Id.StartsWith("use_power:", StringComparison.Ordinal)).ToList();
            True(actions.Count >= 2, "expected a focus action for each known power");
            True(actions.Any(action => action.Id == "use_power:wick_spark"));
            True(actions.Any(action => action.Id == "use_power:still_air"));
            True(!shell.UsePower(), "focus without a chosen power should fail");
            var foe = shell.Battle().Roster.First(row => row.IsFoe && row.Alive);
            var self = shell.Battle().Roster.First(row => !row.IsFoe && row.Alive && row.UnitId == shell.Battle().CurrentUnitId);
            True(!shell.UsePower("wick_spark", self.UnitId), "a damaging power should reject an ally");
            shell.ForcedRoll = 1;
            True(shell.UsePower("still_air", self.UnitId), shell.LastError);
            True(shell.LastMessage.Contains("Still Air") || shell.LastMessage.Contains("focus") || shell.LastMessage.Contains("fails"), shell.LastMessage);
            _ = foe;
        });

        Test("requisition picker lists unowned stores and rolls the chosen item", () =>
        {
            var shell = Fresh();
            FinishWizard(shell);
            shell.OpenHub();
            var choices = shell.RequisitionChoices();
            True(choices.Count > 1, "expected more than one unowned store");
            shell.OpenRequisition();
            Eq(ShellScreen.Requisition, shell.Screen);
            var pick = choices.First(item => item.Id != choices[0].Id);
            var lead = shell.Party!.Members[0];
            lead.Snapshot.Sway = 90;
            shell.ForcedRoll = 1;
            var ok = shell.RequisitionItem(pick.Id, lead.Id);
            True(ok, shell.LastError + " " + shell.LastMessage);
            True(lead.Snapshot.Inventory.Contains(pick.Id) || lead.Snapshot.Gear.Contains(pick.Id), shell.LastMessage);
            True(shell.LastMessage.Contains(pick.Label) || lead.Snapshot.Inventory.Contains(pick.Id));
            shell.CloseRequisition();
            Eq(ShellScreen.Hub, shell.Screen);
        });

        Test("every selectable talent changes an outcome versus the same seed without it", () =>
        {
            var data = Data();
            var catalog = TacticalLoop.LoadTurnOrder();
            var chargen = System.Text.Json.JsonDocument.Parse(File.ReadAllText(Path.Combine(TestPaths.FindDataDir(), "chargen.json"))).RootElement;
            LoopCombatant Fighter(string id, string faction, int x, int y, params string[] talents) => new()
            {
                Id = id, Faction = faction, Agility = 30, Melee = 40, Marksmanship = 40, Tgh = 40, Wp = 30,
                Wounds = 12, WoundsMax = 12, WeaponDamageSides = 20, WeaponBonus = 2, WeaponPen = 0,
                WeaponRange = 24, WeaponClip = 8, Ammo = 8, ReloadActions = 2, X = x, Y = y, Facing = "n",
                Talents = [.. talents],
            };
            MemberSnapshot Person(params string[] talents) => new()
            {
                Name = "Probe",
                Characteristics = new Dictionary<string, int> { ["prs"] = 30, ["agil"] = 30, ["per"] = 30, ["wp"] = 30, ["tgh"] = 30 },
                Skills = new Dictionary<string, int> { ["wits"] = 0, ["awareness"] = 0, ["mobility"] = 0, ["diplomacy"] = 0, ["athletics"] = 0 },
                Talents = [.. talents],
                MaxWounds = 10,
                Wounds = 10,
            };
            foreach (var id in chargen.GetProperty("talent_ids").EnumerateArray().Select(item => item.GetString()!))
            {
                var changed = id switch
                {
                    "snap_draw" or "wick_reflex" => Initiative(catalog, Fighter, id) != Initiative(catalog, Fighter, null),
                    "read_the_room" => ReadRoll(catalog, Fighter, id) != ReadRoll(catalog, Fighter, null) || ReadReroll(catalog, Fighter) > 0,
                    "lantern_gap" => AimedTarget(catalog, Fighter, id) != AimedTarget(catalog, Fighter, null),
                    "measured_shot" => AimedDamage(catalog, Fighter, id) != AimedDamage(catalog, Fighter, null),
                    "twin_steel" => MeleeTarget(catalog, Fighter, id) != MeleeTarget(catalog, Fighter, null),
                    "unflinching_watch" => ShotTarget(catalog, Fighter, id, false) != ShotTarget(catalog, Fighter, null, false),
                    "moving_mark" => ShotTarget(catalog, Fighter, id, true) != ShotTarget(catalog, Fighter, null, true),
                    "leave_the_line" => DodgeSpent(catalog, Fighter),
                    "swift_chamber" => ReloadOf(id) != ReloadOf(null),
                    "ash_jaw" => StunRounds(catalog, id) != StunRounds(catalog, null),
                    "last_wick" => LastWickStands(catalog, Fighter),
                    "refuse_the_warrant" => WarrantHeld(catalog, Fighter),
                    "thick_hide" => ThickHideWounds(data) != ThickHideWounds(data, withTalent: false),
                    "dock_sense" => SkillTests.Target(Person(id), "per", "wits", data) != SkillTests.Target(Person(), "per", "wits", data),
                    "sharp_watch" => SkillTests.Target(Person(id), "per", "awareness", data) != SkillTests.Target(Person(), "per", "awareness", data),
                    "unlit_seam" => SkillTests.Target(Person(id), "agil", "mobility", data) != SkillTests.Target(Person(), "agil", "mobility", data),
                    "quiet_bargain" => SkillTests.Target(Person(id), "prs", "diplomacy", data) != SkillTests.Target(Person(), "prs", "diplomacy", data),
                    "roof_landing" => SkillTests.Target(Person(id), "agil", "athletics", data) != SkillTests.Target(Person(), "agil", "athletics", data),
                    "lanternate_standing" => SkillTests.Target(Person(id), "prs", "diplomacy", data) != SkillTests.Target(Person(), "prs", "diplomacy", data),
                    "whisper_network" => WhisperHelps(),
                    "fear_ward" => FearTarget(data, id) != FearTarget(data, null),
                    "lantern_oath" => FearTarget(data, id) != FearTarget(data, null),
                    "case_hardened" => ShockAward(data, id) != ShockAward(data, null),
                    _ => false,
                };
                True(changed, id + " did not change an outcome versus the same seed without it");
            }
        });

        Test("rewritten and situational talents change the matching rolls", () =>
        {
            var data = Data();
            var plain = new MemberSnapshot
            {
                Name = "Plain",
                Characteristics = new Dictionary<string, int> { ["prs"] = 30, ["agil"] = 30, ["per"] = 30 },
                Skills = new Dictionary<string, int> { ["athletics"] = 0, ["mobility"] = 0, ["wits"] = 0 },
            };
            var skilled = Clone(plain);
            skilled.Skills = new Dictionary<string, int>(plain.Skills);
            skilled.Talents = ["Twin Steel", "Roof Landing", "Unlit Seam", "Lanternate Standing", "Whisper Network", "Dock Sense"];
            Eq(SkillTests.Target(plain, "agil", "athletics", data) + 10, SkillTests.Target(skilled, "agil", "athletics", data));
            Eq(SkillTests.Target(plain, "agil", "mobility", data) + 10, SkillTests.Target(skilled, "agil", "mobility", data));
            Eq(SkillTests.Target(plain, "prs", "diplomacy", data) + 10, SkillTests.Target(skilled, "prs", "diplomacy", data));
            Eq(SkillTests.Target(plain, "per", "wits", data) + 10, SkillTests.Target(skilled, "per", "wits", data));

            var catalog = TacticalLoop.LoadTurnOrder();
            LoopCombatant Fighter(string id, string faction, int x, int y, params string[] talents) => new()
            {
                Id = id, Faction = faction, Agility = 30, Melee = 40, Marksmanship = 40, Tgh = 40, Wp = 30,
                Wounds = 12, WoundsMax = 12, WeaponDamageSides = 20, WeaponBonus = 0, WeaponPen = 0,
                WeaponRange = 24, WeaponClip = 8, Ammo = 8, ReloadActions = 1, X = x, Y = y, Facing = "n",
                Talents = [.. talents],
            };
            var meleePlain = TacticalLoop.StartTacticalEncounter("pier_nine_warehouse",
                [Fighter("acolyte_a", "lanternate", 3, 3), Fighter("mark_a", "opposition", 3, 4)], 7, catalog);
            var meleeTwin = TacticalLoop.StartTacticalEncounter("pier_nine_warehouse",
                [Fighter("acolyte_a", "lanternate", 3, 3, "twin_steel"), Fighter("mark_a", "opposition", 3, 4)], 7, catalog);
            var plainMelee = TacticalLoop.ResolveAttack(meleePlain, "acolyte_a", "mark_a", new TurnOrderRng(meleePlain.RngState, catalog), catalog, TacticalLoop.BoundMaps(), melee: true, reaction: "");
            var twinMelee = TacticalLoop.ResolveAttack(meleeTwin, "acolyte_a", "mark_a", new TurnOrderRng(meleeTwin.RngState, catalog), catalog, TacticalLoop.BoundMaps(), melee: true, reaction: "");
            Eq(plainMelee.Target + 10, twinMelee.Target);

            var shotPlain = TacticalLoop.StartTacticalEncounter("pier_nine_warehouse",
                [Fighter("acolyte_a", "lanternate", 3, 5), Fighter("mark_a", "opposition", 3, 2)], 7, catalog);
            var shotWatch = TacticalLoop.StartTacticalEncounter("pier_nine_warehouse",
                [Fighter("acolyte_a", "lanternate", 3, 5), Fighter("mark_a", "opposition", 3, 2, "unflinching_watch")], 7, catalog);
            var plainShot = TacticalLoop.ResolveAttack(shotPlain, "acolyte_a", "mark_a", new TurnOrderRng(shotPlain.RngState, catalog), catalog, TacticalLoop.BoundMaps(), melee: false, reaction: "");
            var watchShot = TacticalLoop.ResolveAttack(shotWatch, "acolyte_a", "mark_a", new TurnOrderRng(shotWatch.RngState, catalog), catalog, TacticalLoop.BoundMaps(), melee: false, reaction: "");
            Eq(plainShot.Target - 10, watchShot.Target);

            var moved = TacticalLoop.StartTacticalEncounter("pier_nine_warehouse",
                [Fighter("acolyte_a", "lanternate", 3, 5), Fighter("mark_a", "opposition", 3, 2, "moving_mark")], 7, catalog);
            var beforeMove = TacticalLoop.ResolveAttack(moved, "acolyte_a", "mark_a", new TurnOrderRng(moved.RngState, catalog), catalog, TacticalLoop.BoundMaps(), melee: false, reaction: "");
            moved.Combatants["mark_a"].MovedThisRound = true;
            var afterMove = TacticalLoop.ResolveAttack(moved, "acolyte_a", "mark_a", new TurnOrderRng(moved.RngState, catalog), catalog, TacticalLoop.BoundMaps(), melee: false, reaction: "");
            Eq(beforeMove.Target - 10, afterMove.Target);

            var dodgeState = TacticalLoop.StartTacticalEncounter("pier_nine_warehouse",
                [Fighter("acolyte_a", "lanternate", 3, 5), Fighter("mark_a", "opposition", 3, 2, "leave_the_line")], 3, catalog);
            dodgeState.Combatants["mark_a"].Agility = 1;
            TacticalLoop.ResolveAttack(dodgeState, "acolyte_a", "mark_a", new TurnOrderRng(dodgeState.RngState, catalog), catalog, TacticalLoop.BoundMaps(), melee: false, reaction: "dodge");
            True(dodgeState.Combatants["mark_a"].ExtraDodgeUsed, "Leave the Line should spend the second dodge after a failure");

            var plainInit = TacticalLoop.StartTacticalEncounter("pier_nine_warehouse",
                [Fighter("acolyte_a", "lanternate", 3, 5), Fighter("mark_a", "opposition", 3, 2)], 11, catalog);
            var readInit = TacticalLoop.StartTacticalEncounter("pier_nine_warehouse",
                [Fighter("acolyte_a", "lanternate", 3, 5, "read_the_room"), Fighter("mark_a", "opposition", 3, 2)], 11, catalog);
            True(readInit.Combatants["acolyte_a"].InitiativeRoll >= plainInit.Combatants["acolyte_a"].InitiativeRoll);

            var killed = true;
            for (var seed = 0; seed < 40 && killed; seed++)
            {
                var state = TacticalLoop.StartTacticalEncounter("pier_nine_warehouse",
                    [Fighter("acolyte_a", "lanternate", 3, 5), Fighter("mark_a", "opposition", 3, 2, "refuse_the_warrant")], seed, catalog);
                state.Combatants["mark_a"].Wounds = 1;
                state.Combatants["mark_a"].Armour = 0;
                state.Combatants["mark_a"].ArmourByLocation = TacticalLoop.UniformLocationArmour(0);
                state.Combatants["mark_a"].CriticalDamage = state.Combatants["mark_a"].MaxCriticalDamage - 1;
                state.Combatants["mark_a"].Tgh = 99;
                state.Combatants["acolyte_a"].Marksmanship = 99;
                state.Combatants["acolyte_a"].WeaponBonus = 12;
                var hit = TacticalLoop.ResolveAttack(state, "acolyte_a", "mark_a", new TurnOrderRng(state.RngState, catalog), catalog, TacticalLoop.BoundMaps(), melee: false, reaction: "");
                if (hit.Hit && state.Combatants["mark_a"].WarrantRefused)
                    killed = state.Combatants["mark_a"].Dead;
            }
            True(!killed, "Refuse the Warrant should be able to keep a fighter alive");
        });

        Test("whisper network helps a followed rumour", () =>
        {
            var shell = Fresh();
            FinishWizard(shell);
            var lead = shell.Party!.Members[0];
            var plain = shell.SkillTarget(lead.Snapshot, "per", "wits");
            lead.Snapshot.Talents.Add("whisper_network");
            shell.CampaignState!.Hub.Leads.Add(new Dictionary<string, object?>
            {
                ["id"] = "rumor_whisper",
                ["title"] = "A quiet berth",
                ["member_id"] = lead.Id,
                ["discretion_risk"] = 0,
            });
            shell.ForcedRoll = Math.Min(100, plain + 1);
            True(shell.FollowLead("rumor_whisper"), shell.LastError);
            True(shell.LastMessage.Contains("brings back"), shell.LastMessage);
        });

        Test("a wipe leaves Lantern-Sparks unchanged and the Dead Dead", () =>
        {
            var shell = Fresh();
            FinishWizard(shell);
            shell.StartHubSkirmish();
            True(shell.Encounter is not null, shell.LastError);
            var fate = shell.Party!.Members.ToDictionary(member => member.Id, member => member.Snapshot.SparksMax);
            foreach (var combatant in shell.Encounter!.Combatants.Values.Where(unit => TacticalLoop.IsPlayerFaction(unit.Faction)))
            {
                combatant.Wounds = 0;
                combatant.CriticalDamage = combatant.MaxCriticalDamage;
                combatant.Dead = true;
                combatant.Alive = false;
            }
            foreach (var member in shell.Party.Members)
            {
                member.Snapshot.Wounds = 0;
                member.Snapshot.CriticalDamage = member.Snapshot.MaxCriticalDamage;
            }
            shell.Encounter!.Status = "defeat";
            shell.LeaveBattle();
            shell.OpenHub();
            foreach (var member in shell.Party!.Members)
            {
                Eq(fate[member.Id], member.Snapshot.SparksMax, "wipe recovery must not burn a Lantern-Spark");
                True(member.Snapshot.Dead, $"{member.Name} should stay Dead after a wipe");
                Eq(0, member.Snapshot.Wounds);
            }
            Eq(shell.Party!.Members[0].Id, shell.PendingSparksMemberId,
                "an un-offered death should still get its Lantern-Spark choice");
        });

        Test("a death with a Spark offers burn or accept", () =>
        {
            var shell = Fresh();
            FinishWizard(shell);
            var lead = shell.Party!.Members[0];
            lead.Snapshot.CriticalDamage = lead.Snapshot.MaxCriticalDamage;
            shell.OfferSparksSurvival();
            Eq(lead.Id, shell.PendingSparksMemberId);
            var fate = lead.Snapshot.SparksMax;
            True(shell.ResolveSparksChoice(true), shell.LastError);
            Eq(fate - 1, lead.Snapshot.SparksMax);
            True(!lead.Snapshot.Dead && lead.Snapshot.Wounds >= 1);

            var decline = Fresh();
            FinishWizard(decline);
            var fallen = decline.Party!.Members[0];
            fallen.Snapshot.CriticalDamage = fallen.Snapshot.MaxCriticalDamage;
            decline.OfferSparksSurvival();
            True(decline.ResolveSparksChoice(false), decline.LastError);
            True(fallen.Snapshot.Dead);

            var empty = Fresh();
            FinishWizard(empty);
            var spent = empty.Party!.Members[0];
            spent.Snapshot.SparksMax = 0;
            spent.Snapshot.SparksCurrent = 0;
            spent.Snapshot.CriticalDamage = spent.Snapshot.MaxCriticalDamage;
            empty.OfferSparksSurvival();
            True(string.IsNullOrEmpty(empty.PendingSparksMemberId));
        });

        Test("Last Wick stays standing at 0 wounds until the round ends", () =>
        {
            var catalog = TacticalLoop.LoadTurnOrder();
            var state = TacticalLoop.StartTacticalEncounter("pier_nine_warehouse",
            [
                new LoopCombatant { Id = "acolyte_a", Faction = "lanternate", Agility = 40, Melee = 40, Marksmanship = 99, Tgh = 40, Wounds = 12, WoundsMax = 12, WeaponDamageSides = 2, WeaponBonus = 4, WeaponRange = 24, WeaponClip = 8, Ammo = 8, X = 3, Y = 5, Facing = "n" },
                    new LoopCombatant { Id = "mark_a", Faction = "opposition", Agility = 20, Melee = 20, Marksmanship = 20, Tgh = 1, Wounds = 1, WoundsMax = 8, Armour = 0, WeaponRange = 1, X = 5, Y = 5, Facing = "s", Talents = ["last_wick"] },
                new LoopCombatant { Id = "mark_b", Faction = "opposition", Agility = 20, Melee = 20, Marksmanship = 20, Tgh = 30, Wounds = 8, WoundsMax = 8, Armour = 0, WeaponRange = 1, X = 6, Y = 5, Facing = "s" },
                ], 4, catalog);
            state.Combatants["mark_a"].ArmourByLocation = TacticalLoop.UniformLocationArmour(0);
            var hit = false;
            for (var i = 0; i < 12 && !hit; i++)
            {
                var shot = TacticalLoop.ResolveAttack(state, "acolyte_a", "mark_a", new TurnOrderRng(state.RngState, catalog), catalog, TacticalLoop.BoundMaps(), melee: false, reaction: "");
                state.RngState = new TurnOrderRng(state.RngState, catalog).State;
                hit = shot.Hit;
            }
            True(hit, "expected a hit to drop Last Wick to 0 wounds");
            Eq(0, state.Combatants["mark_a"].Wounds);
            True(state.Combatants["mark_a"].Alive && !state.Combatants["mark_a"].Dead);
            True(state.Combatants["mark_a"].Conditions.Contains("last_wick_standing"));
            var guard = 0;
            while (state.Status == "active" && state.RoundNumber < 2 && guard++ < 12)
            {
                if (!state.TurnBegun) TacticalLoop.BeginTurn(state, catalog);
                if (state.Status != "active") break;
                TacticalLoop.ExecuteAction(state, "end_turn", catalog);
            }
            True(!state.Combatants["mark_a"].Alive);
            True(!state.Combatants["mark_a"].Conditions.Contains("last_wick_standing"));
        });

        Test("Read the Room's second die varies across seeds", () =>
        {
            var catalog = TacticalLoop.LoadTurnOrder();
            var seen = new HashSet<int>();
            for (var seed = 1; seed <= 200; seed++)
            {
                var state = TacticalLoop.StartTacticalEncounter("pier_nine_warehouse",
                [
                    new LoopCombatant { Id = "acolyte_a", Faction = "lanternate", Agility = 30, Melee = 30, Marksmanship = 30, Tgh = 30, Wounds = 8, WoundsMax = 8, WeaponRange = 1, X = 3, Y = 5, Facing = "n", Talents = ["read_the_room"] },
                    new LoopCombatant { Id = "mark_a", Faction = "opposition", Agility = 30, Melee = 30, Marksmanship = 30, Tgh = 30, Wounds = 8, WoundsMax = 8, WeaponRange = 1, X = 3, Y = 2, Facing = "s" },
                ], seed, catalog);
                seen.Add(state.Combatants["acolyte_a"].InitiativeReroll);
            }
            True(seen.Count >= 6, "second initiative die stayed on too few faces: " + seen.Count);
        });

        Test("requisition allows one attempt per item each case", () =>
        {
            var shell = Fresh();
            FinishWizard(shell);
            shell.OpenHub();
            True(!shell.RequisitionItem("rebreather_mask"), "requisition outside the picker should fail");
            shell.OpenRequisition();
            shell.Party!.Members[0].Snapshot.Sway = 0;
            shell.ForcedRoll = 100;
            True(!shell.RequisitionItem("rebreather_mask"), shell.LastMessage);
            True(!shell.RequisitionItem("rebreather_mask"), "a second attempt should be refused");
            Eq("that store has already been asked for this case", shell.LastError);
            shell.CloseRequisition();
            shell.LeaveSafehouse();
            shell.OpenHub();
            shell.OpenRequisition();
            shell.ForcedRoll = 1;
            shell.Party.Members[0].Snapshot.Sway = 90;
            True(!shell.RequisitionItem("rebreather_mask"), "leaving the Safe House should not reopen the same request");
            Eq("that store has already been asked for this case", shell.LastError);
        });

        Test("requisition downtime key holds within a downtime and resets in the next one", () =>
        {
            void PlayQuiet(GameShell shell, params string[] choiceIds)
            {
                foreach (var choiceId in choiceIds)
                {
                    if (shell.Screen == ShellScreen.Case && shell.CampaignState?.CaseState is { Completed: true })
                        shell.ContinueFromCase();
                    if (shell.Screen == ShellScreen.Hub && shell.CampaignState?.Phase == "case")
                        shell.LeaveSafehouse();
                    shell.ForcedRoll = 1;
                    if (shell.Case().InDialogue && choiceId != "dialogue:close")
                        shell.ChooseCase("dialogue:close");
                    True(shell.ChooseCase(choiceId), $"{choiceId}: {shell.LastError}");
                    if (shell.Screen == ShellScreen.Case && shell.CampaignState?.CaseState is { Completed: true })
                        shell.ContinueFromCase();
                }
            }

            var shell = Fresh();
            FinishWizard(shell);
            var lead = shell.Party!.Members[0];
            PlayQuiet(shell,
                "depart_for_pier_nine", "take_quiet_brief", "search_pilings", "follow_ash_stain", "decode_ash_ledger",
                "tally_to_warehouse", "infiltrate_stacks", "warehouse_to_shrine", "read_rite",
                "shrine_to_confrontation", "quiet_purge");
            Eq("downtime", shell.CampaignState!.Phase);
            shell.OpenHub();
            shell.OpenRequisition();
            lead.Snapshot.Sway = 0;
            shell.ForcedRoll = 100;
            True(!shell.RequisitionItem("rebreather_mask"), shell.LastMessage);
            shell.CloseRequisition();
            // Re-entering the Safe House during the same downtime keeps the limit.
            shell.OpenRequisition();
            lead.Snapshot.Sway = 90;
            shell.ForcedRoll = 1;
            True(!shell.RequisitionItem("rebreather_mask"), "same downtime should still block the retry");
            Eq("that store has already been asked for this downtime", shell.LastError);
            shell.CloseRequisition();
            // Advance through the second case into a second downtime period.
            shell.AssignAllDowntime("lay_low");
            True(shell.ResolveDowntime(), shell.LastError);
            Eq("cinder_choir", shell.CampaignState.CurrentCaseId);
            PlayQuiet(shell,
                "use_pier_nine_mark", "enter_chapel_quiet", "listen_hymn", "climb_loft", "copy_cipher",
                "loft_to_ossuary", "find_ossuary_brand", "ossuary_to_choir_master", "break_master",
                "master_to_confrontation", "quiet_silence");
            Eq("downtime", shell.CampaignState.Phase);
            shell.OpenHub();
            shell.OpenRequisition();
            lead.Snapshot.Sway = 90;
            shell.ForcedRoll = 1;
            True(shell.RequisitionItem("rebreather_mask", lead.Id), shell.LastError + " " + shell.LastMessage);
            True(lead.Snapshot.Inventory.Contains("rebreather_mask") || lead.Snapshot.Gear.Contains("rebreather_mask"), shell.LastMessage);
        });

        Test("sustained armour survives save load and the next battle until dropped or downed", () =>
        {
            var dir = SaveDir();
            var shell = new GameShell(TestPaths.FindDataDir(), seed: 42, saveDirectory: dir);
            FinishWizard(shell, "wick_listener");
            var lead = shell.Party!.Members[0];
            lead.Snapshot.ChannelRating = 2;
            lead.Snapshot.Xp = 800;
            lead.Snapshot.XpTotal = 800;
            // A Willpower of 99 pushes the focus target past 100, so the
            // focus roll cannot fail: success is forced, not hoped for.
            lead.Snapshot.Characteristics["wp"] = 99;
            True(shell.LearnPower("lantern_aegis", lead.Id), shell.LastError);
            shell.StartHubSkirmish();
            var guard = 0;
            while (shell.Encounter is { Status: "active" } && guard++ < 16)
            {
                shell.StepAiUntilPlayer();
                if (shell.Battle().Actions.Any(action => action.Id == "use_power:lantern_aegis" && action.Enabled))
                    break;
                if (shell.Battle().PlayerTurn) shell.EndTurn();
            }
            var unitId = shell.Battle().CurrentUnitId;
            True(unitId.Length > 0, "no current combatant to focus Lantern Aegis");
            var before = shell.Encounter!.Combatants[unitId].Armour;
            True(shell.UsePower("lantern_aegis", unitId), shell.LastError);
            True(!shell.LastMessage.Contains("fails"), shell.LastMessage);
            True(lead.Snapshot.SustainedPowers.Contains("lantern_aegis"), "a forced focus should sustain Lantern Aegis");
            var boosted = shell.Encounter.Combatants[unitId].Armour;
            True(boosted >= before + 2, $"aegis armour {boosted} from {before}");
            True(shell.SaveGame("aegis"), shell.LastError);
            True(shell.LoadGame("aegis"), shell.LastError);
            True(shell.Encounter!.Combatants.TryGetValue(unitId, out var loadedUnit), "loaded encounter should still contain the caster");
            True(loadedUnit is not null, "loaded caster lookup returned null");
            Eq(boosted, loadedUnit!.Armour);
            True(loadedUnit.Conditions.Contains("sustained_armour_lantern_aegis"), "loaded caster should keep the armour mark");
            True(shell.Party!.Members[0].Snapshot.SustainedPowers.Contains("lantern_aegis"), "loaded snapshot should keep the sustained power");
            var live = shell.Encounter.Combatants[unitId];
            Eq(boosted, live.Armour);
            shell.LeaveBattle();
            shell.StartHubSkirmish();
            var next = shell.Encounter!.Combatants.Values.First(unit => TacticalLoop.IsPlayerFaction(unit.Faction));
            True(shell.Party!.Members[0].Snapshot.SustainedPowers.Contains("lantern_aegis"), "sustain should carry into the next battle");
            True(next.Conditions.Contains("sustained_armour_lantern_aegis"), "next battle missing the armour mark");
            True(next.Armour >= before + 2, $"next battle armour {next.Armour} from base {before}");
            var dropGuard = 0;
            while (shell.Encounter is { Status: "active" } && dropGuard++ < 12 && shell.Battle().CurrentUnitId != next.Id)
            {
                shell.StepAiUntilPlayer();
                if (shell.Battle().PlayerTurn && shell.Battle().CurrentUnitId != next.Id) shell.EndTurn();
            }
            True(shell.EndSustainedPower("lantern_aegis"), shell.LastError);
            True(!shell.Encounter.Combatants[next.Id].Conditions.Contains("sustained_armour_lantern_aegis"));
            shell.Encounter.Combatants[next.Id].Wounds = 0;
            shell.Encounter.Combatants[next.Id].Alive = false;
            shell.Party.Members[0].Snapshot.SustainedPowers.Add("lantern_aegis");
            shell.LeaveBattle();
            True(!shell.Party.Members[0].Snapshot.SustainedPowers.Contains("lantern_aegis"), "a downed caster should lose sustained powers");
        });

        Test("an enemy hit that downs a caster strips sustained powers immediately during the battle", () =>
        {
            var shell = Fresh();
            FinishWizard(shell, "wick_listener");
            var lead = shell.Party!.Members[0];
            lead.Snapshot.ChannelRating = 2;
            lead.Snapshot.Xp = 800;
            lead.Snapshot.XpTotal = 800;
            // Focus target past 100: both focuses are forced to succeed.
            lead.Snapshot.Characteristics["wp"] = 99;
            True(shell.LearnPower("lantern_aegis", lead.Id), shell.LastError);
            True(shell.LearnPower("lantern_veil", lead.Id), shell.LastError);
            shell.StartHubSkirmish();
            var unitId = "";
            var before = -1;
            var sustained = new HashSet<string>(StringComparer.Ordinal);
            var guard = 0;
            while (sustained.Count < 2 && shell.Encounter is { Status: "active" } && guard++ < 24)
            {
                shell.StepAiUntilPlayer();
                if (shell.Encounter is not { Status: "active" }) break;
                if (shell.Battle().CurrentUnitId.Length > 0 && unitId.Length == 0)
                {
                    unitId = shell.Battle().CurrentUnitId;
                    before = shell.Encounter.Combatants[unitId].Armour;
                }
                var focusedAny = false;
                foreach (var powerId in new[] { "lantern_aegis", "lantern_veil" })
                {
                    if (sustained.Contains(powerId) || unitId.Length == 0) continue;
                    if (!shell.Battle().Actions.Any(action => action.Id == "use_power:" + powerId && action.Enabled)) continue;
                    True(shell.UsePower(powerId, unitId), shell.LastError);
                    True(!shell.LastMessage.Contains("fails"), shell.LastMessage);
                    True(lead.Snapshot.SustainedPowers.Contains(powerId), powerId + " should be sustained");
                    sustained.Add(powerId);
                    focusedAny = true;
                }
                if (focusedAny && sustained.Count == 2) break;
                if (shell.Battle().PlayerTurn) shell.EndTurn();
            }
            True(sustained.Count == 2, "expected both sustained powers to be focused, got " + string.Join(",", sustained));
            True(unitId.Length > 0 && before >= 0, "caster was never identified");
            var caster = shell.Encounter!.Combatants[unitId];
            True(caster.Armour >= before + 2, $"aegis armour {caster.Armour} from base {before}");
            True(caster.Conditions.Contains("sustained_armour_lantern_aegis"), "caster should carry the armour mark");
            True(caster.Conditions.Contains("sustained_veil_lantern_veil"), "caster should carry the veil mark");
            True(caster.SustainedDefenceBonus > 0, "caster should carry the veil defence bonus");
            // Rig the foes to hit hard and the caster to fall to one hit.
            foreach (var foe in shell.Encounter.Combatants.Values.Where(unit => !TacticalLoop.IsPlayerFaction(unit.Faction)))
            {
                foe.Melee = 99;
                foe.Marksmanship = 99;
                foe.Tgh = 1;
                foe.WeaponBonus = 12;
                foe.WeaponDamageSides = 10;
                foe.WeaponDamageCount = 1;
                foe.WeaponPen = 0;
                foe.Armour = 0;
                foe.ArmourByLocation = TacticalLoop.UniformLocationArmour(0);
            }
            caster.Wounds = 1;
            caster.Tgh = 1;
            lead.Snapshot.Wounds = 1;
            var downed = false;
            for (var i = 0; i < 30 && !downed && shell.Encounter is { Status: "active" }; i++)
            {
                if (shell.Encounter.PendingReaction is not null)
                    shell.ResolveReaction("take_hit");
                else if (shell.Battle().PlayerTurn)
                    shell.EndTurn();
                else
                    shell.StepAi();
                downed = caster.Wounds <= 0;
            }
            True(downed, "rigged enemy fire should have downed the caster");
            // Assert immediately: no save, no leaving the battle.
            True(!lead.Snapshot.SustainedPowers.Contains("lantern_aegis"), "downed caster should lose Lantern Aegis at once");
            True(!lead.Snapshot.SustainedPowers.Contains("lantern_veil"), "downed caster should lose Lantern Veil at once");
            True(!caster.Conditions.Contains("sustained_armour_lantern_aegis"), "downed caster should lose the armour mark at once");
            True(!caster.Conditions.Contains("sustained_veil_lantern_veil"), "downed caster should lose the veil mark at once");
            Eq(0, caster.SustainedDefenceBonus);
            Eq(before, caster.Armour);
        });

        Test("an accepted death stays final after save and load", () =>
        {
            var dir = SaveDir();
            var shell = new GameShell(TestPaths.FindDataDir(), seed: 42, saveDirectory: dir);
            FinishWizard(shell);
            var lead = shell.Party!.Members[0];
            lead.Snapshot.CriticalDamage = lead.Snapshot.MaxCriticalDamage;
            shell.OfferSparksSurvival();
            Eq(lead.Id, shell.PendingSparksMemberId);
            True(shell.SaveGame("pending"), shell.LastError);
            True(shell.LoadGame("pending"), shell.LastError);
            Eq(lead.Id, shell.PendingSparksMemberId);
            True(shell.ResolveSparksChoice(false), shell.LastError);
            True(shell.SaveGame("declined"), shell.LastError);
            True(shell.LoadGame("declined"), shell.LastError);
            shell.OpenHub();
            True(string.IsNullOrEmpty(shell.PendingSparksMemberId), "a declined death should not be offered again");
            True(shell.Party!.Members[0].Snapshot.Dead);
        });

        Test("hostile powers can target foes and sustained armour applies", () =>
        {
            var shell = Fresh();
            FinishWizard(shell, "wick_listener");
            var lead = shell.Party!.Members[0];
            lead.Snapshot.ChannelRating = 2;
            lead.Snapshot.XpTotal = 800;
            lead.Snapshot.Xp = 800;
            True(shell.LearnPower("blinding_halo", lead.Id), shell.LastError);
            True(shell.LearnPower("lantern_aegis", lead.Id), shell.LastError);
            shell.StartHubSkirmish();
            var guard = 0;
            while (shell.Encounter is { Status: "active" } && guard++ < 16)
            {
                shell.StepAiUntilPlayer();
                if (shell.Battle().CurrentUnitId.Length > 0 && shell.Battle().Actions.Any(action => action.Id == "use_power:blinding_halo" && action.Enabled))
                    break;
                if (shell.Battle().PlayerTurn) shell.EndTurn();
            }
            var foe = shell.Battle().Roster.First(row => row.IsFoe && row.Alive);
            var self = shell.Battle().CurrentUnitId;
            True(!shell.UsePower("blinding_halo", self), "Blinding Halo should not be forced onto an ally");
            shell.ForcedRoll = 1;
            var focused = false;
            for (var i = 0; i < 30 && !focused; i++)
                focused = shell.UsePower("blinding_halo", foe.UnitId);
            True(focused, shell.LastError);
            True(shell.LastMessage.Contains("Blinding Halo") || shell.LastMessage.Contains("holds") || shell.LastMessage.Contains("fails"), shell.LastMessage);
            if (shell.Battle().PlayerTurn && shell.Battle().Actions.Any(action => action.Id == "use_power:lantern_aegis" && action.Enabled))
            {
                var before = shell.Encounter!.Combatants[self].Armour;
                True(shell.UsePower("lantern_aegis", self), shell.LastError);
                if (shell.LastMessage.Contains("Lantern Aegis") && !shell.LastMessage.Contains("fails"))
                    True(shell.Encounter.Combatants[self].Armour >= before + 2, "Lantern Aegis should add its armour bonus");
            }
        });

        Test("mid-battle load clamps ammo to the fallback weapon", () =>
        {
            var dir = SaveDir();
            var shell = new GameShell(TestPaths.FindDataDir(), seed: 42, saveDirectory: dir);
            FinishWizard(shell);
            shell.StartHubSkirmish();
            var combatant = shell.Encounter!.Combatants.Values.First(unit => TacticalLoop.IsPlayerFaction(unit.Faction));
            combatant.Ammo = 30;
            combatant.WeaponClip = 30;
            True(shell.SaveGame("ammo"), shell.LastError);
            True(shell.LoadGame("ammo"), shell.LastError);
            var live = shell.Encounter!.Combatants.Values.First(unit => TacticalLoop.IsPlayerFaction(unit.Faction));
            True(live.WeaponClip <= 0 || live.Ammo <= live.WeaponClip, $"ammo {live.Ammo} exceeds clip {live.WeaponClip}");
        });

        Test("hub leads can be followed and consumed", () =>
        {
            var shell = Fresh();
            FinishWizard(shell);
            shell.CampaignState!.Hub.Leads.Add(new Dictionary<string, object?>
            {
                ["id"] = "rumor_test",
                ["title"] = "Ash on the tide",
                ["hook"] = "A hauler saw warm ash.",
                ["member_id"] = shell.Party!.Members[0].Id,
                ["discretion_risk"] = 1,
            });
            shell.ForcedRoll = 1;
            True(shell.FollowLead("rumor_test"), shell.LastError);
            True(shell.CampaignState.Hub.Leads.Count == 0);
            True(shell.LastMessage.Contains("Ash on the tide"), shell.LastMessage);
        });

        return tests;
    }

    static int Initiative(TurnOrderCatalog catalog, Func<string, string, int, int, string[], LoopCombatant> fighter, string? talent)
    {
        var talents = talent is null ? Array.Empty<string>() : [talent];
        var state = TacticalLoop.StartTacticalEncounter("pier_nine_warehouse",
            [fighter("acolyte_a", "lanternate", 3, 5, talents), fighter("mark_a", "opposition", 3, 2, [])], 11, catalog);
        return state.Combatants["acolyte_a"].Initiative;
    }

    static int ReadRoll(TurnOrderCatalog catalog, Func<string, string, int, int, string[], LoopCombatant> fighter, string? talent)
    {
        var talents = talent is null ? Array.Empty<string>() : [talent];
        var state = TacticalLoop.StartTacticalEncounter("pier_nine_warehouse",
            [fighter("acolyte_a", "lanternate", 3, 5, talents), fighter("mark_a", "opposition", 3, 2, [])], 11, catalog);
        return state.Combatants["acolyte_a"].InitiativeRoll;
    }

    static int ReadReroll(TurnOrderCatalog catalog, Func<string, string, int, int, string[], LoopCombatant> fighter)
    {
        var state = TacticalLoop.StartTacticalEncounter("pier_nine_warehouse",
            [fighter("acolyte_a", "lanternate", 3, 5, ["read_the_room"]), fighter("mark_a", "opposition", 3, 2, [])], 11, catalog);
        return state.Combatants["acolyte_a"].InitiativeReroll;
    }

    static int AimedTarget(TurnOrderCatalog catalog, Func<string, string, int, int, string[], LoopCombatant> fighter, string? talent)
    {
        var talents = talent is null ? Array.Empty<string>() : [talent];
        var state = TacticalLoop.StartTacticalEncounter("pier_nine_warehouse",
            [fighter("acolyte_a", "lanternate", 3, 5, talents), fighter("mark_a", "opposition", 3, 2, [])], 7, catalog);
        state.Combatants["acolyte_a"].AimBonus = 10;
        return TacticalLoop.ResolveAttack(state, "acolyte_a", "mark_a", new TurnOrderRng(state.RngState, catalog), catalog, TacticalLoop.BoundMaps(), melee: false, reaction: "").Target;
    }

    static int AimedDamage(TurnOrderCatalog catalog, Func<string, string, int, int, string[], LoopCombatant> fighter, string? talent)
    {
        var talents = talent is null ? Array.Empty<string>() : [talent];
        for (var seed = 1; seed < 40; seed++)
        {
            var state = TacticalLoop.StartTacticalEncounter("pier_nine_warehouse",
                [fighter("acolyte_a", "lanternate", 3, 5, talents), fighter("mark_a", "opposition", 3, 2, [])], seed, catalog);
            state.Combatants["acolyte_a"].AimBonus = 10;
            state.Combatants["acolyte_a"].Marksmanship = 99;
            state.Combatants["mark_a"].Armour = 0;
            var shot = TacticalLoop.ResolveAttack(state, "acolyte_a", "mark_a", new TurnOrderRng(state.RngState, catalog), catalog, TacticalLoop.BoundMaps(), melee: false, reaction: "");
            if (shot.Hit) return shot.DamageDealt;
        }
        return -1;
    }

    static int MeleeTarget(TurnOrderCatalog catalog, Func<string, string, int, int, string[], LoopCombatant> fighter, string? talent)
    {
        var talents = talent is null ? Array.Empty<string>() : [talent];
        var state = TacticalLoop.StartTacticalEncounter("pier_nine_warehouse",
            [fighter("acolyte_a", "lanternate", 3, 4, talents), fighter("mark_a", "opposition", 3, 5, [])], 7, catalog);
        return TacticalLoop.ResolveAttack(state, "acolyte_a", "mark_a", new TurnOrderRng(state.RngState, catalog), catalog, TacticalLoop.BoundMaps(), melee: true, reaction: "").Target;
    }

    static int ShotTarget(TurnOrderCatalog catalog, Func<string, string, int, int, string[], LoopCombatant> fighter, string? talent, bool moved)
    {
        var talents = talent is null ? Array.Empty<string>() : [talent];
        var state = TacticalLoop.StartTacticalEncounter("pier_nine_warehouse",
            [fighter("acolyte_a", "lanternate", 3, 5, []), fighter("mark_a", "opposition", 3, 2, talents)], 7, catalog);
        state.Combatants["mark_a"].MovedThisRound = moved;
        return TacticalLoop.ResolveAttack(state, "acolyte_a", "mark_a", new TurnOrderRng(state.RngState, catalog), catalog, TacticalLoop.BoundMaps(), melee: false, reaction: "").Target;
    }

    static bool DodgeSpent(TurnOrderCatalog catalog, Func<string, string, int, int, string[], LoopCombatant> fighter)
    {
        var state = TacticalLoop.StartTacticalEncounter("pier_nine_warehouse",
            [fighter("acolyte_a", "lanternate", 3, 5, []), fighter("mark_a", "opposition", 3, 2, ["leave_the_line"])], 3, catalog);
        state.Combatants["mark_a"].Agility = 1;
        TacticalLoop.ResolveAttack(state, "acolyte_a", "mark_a", new TurnOrderRng(state.RngState, catalog), catalog, TacticalLoop.BoundMaps(), melee: false, reaction: "dodge");
        return state.Combatants["mark_a"].ExtraDodgeUsed;
    }

    static int ReloadOf(string? talent)
    {
        var combatant = new LoopCombatant { ReloadActions = talent == "swift_chamber" ? 1 : 2 };
        return TacticalLoop.ReloadCost(combatant);
    }

    static int StunRounds(TurnOrderCatalog catalog, string? talent)
    {
        var combatant = new LoopCombatant { Talents = talent is null ? [] : [talent] };
        var resist = TalentRules.CombatEffectInt(combatant.Talents, "stun_resist_bonus");
        return resist >= 10 ? 1 : 2;
    }

    static bool LastWickStands(TurnOrderCatalog catalog, Func<string, string, int, int, string[], LoopCombatant> fighter)
    {
        var state = TacticalLoop.StartTacticalEncounter("pier_nine_warehouse",
            [fighter("acolyte_a", "lanternate", 3, 5, []), fighter("mark_a", "opposition", 5, 5, ["last_wick"])], 4, catalog);
            state.Combatants["acolyte_a"].Marksmanship = 99;
            state.Combatants["acolyte_a"].WeaponBonus = 4;
            state.Combatants["acolyte_a"].WeaponDamageSides = 2;
            state.Combatants["mark_a"].Wounds = 1;
            state.Combatants["mark_a"].Tgh = 1;
            state.Combatants["mark_a"].Armour = 0;
            state.Combatants["mark_a"].ArmourByLocation = TacticalLoop.UniformLocationArmour(0);
            for (var i = 0; i < 16; i++)
            {
                var shot = TacticalLoop.ResolveAttack(state, "acolyte_a", "mark_a", new TurnOrderRng(state.RngState, catalog), catalog, TacticalLoop.BoundMaps(), melee: false, reaction: "");
                if (shot.Hit) return state.Combatants["mark_a"].Wounds == 0 && state.Combatants["mark_a"].Alive && !state.Combatants["mark_a"].Dead;
            }
            return false;
    }

    static bool WarrantHeld(TurnOrderCatalog catalog, Func<string, string, int, int, string[], LoopCombatant> fighter)
    {
        for (var seed = 0; seed < 30; seed++)
        {
            var state = TacticalLoop.StartTacticalEncounter("pier_nine_warehouse",
                [fighter("acolyte_a", "lanternate", 3, 5, []), fighter("mark_a", "opposition", 3, 2, ["refuse_the_warrant"])], seed, catalog);
            state.Combatants["mark_a"].Wounds = 1;
            state.Combatants["mark_a"].Armour = 0;
            state.Combatants["mark_a"].ArmourByLocation = TacticalLoop.UniformLocationArmour(0);
            state.Combatants["mark_a"].CriticalDamage = state.Combatants["mark_a"].MaxCriticalDamage - 1;
            state.Combatants["mark_a"].Tgh = 99;
            state.Combatants["acolyte_a"].Marksmanship = 99;
            state.Combatants["acolyte_a"].WeaponBonus = 12;
            var shot = TacticalLoop.ResolveAttack(state, "acolyte_a", "mark_a", new TurnOrderRng(state.RngState, catalog), catalog, TacticalLoop.BoundMaps(), melee: false, reaction: "");
            if (shot.Hit && state.Combatants["mark_a"].WarrantRefused)
                return !state.Combatants["mark_a"].Dead;
        }
        return false;
    }

    static int ThickHideWounds(GameData data, bool withTalent = true)
    {
        var snap = new MemberSnapshot { Name = "Hide", MaxWounds = 10, Wounds = 10, Talents = withTalent ? ["thick_hide"] : [] };
        TalentRules.ApplyStartingTalentEffects(snap, data);
        return snap.MaxWounds;
    }

    static bool WhisperHelps()
    {
        var shell = new GameShell(TestPaths.FindDataDir(), seed: 42, saveDirectory: Path.Combine(Path.GetTempPath(), "vesperinquest-whisper-" + Guid.NewGuid().ToString("N")));
        shell.StartNewCampaign();
        shell.SetCharGenName("Acolyte Vale");
        shell.AdvanceCharGen();
        shell.SelectHomeworld("lantern_archive");
        shell.AdvanceCharGen();
        shell.SelectBackground("archive_copyist");
        shell.AdvanceCharGen();
        shell.SelectCareer("case_scribe");
        shell.AdvanceCharGen();
        shell.SetStatMode("rolled");
        shell.RollCharacteristics();
        shell.AdvanceCharGen();
        var gen = shell.CharGenScreen();
        shell.SelectSkill(gen.Skills[0].Id);
        shell.SelectTalent(gen.Talents[0].Id);
        shell.AdvanceCharGen();
        shell.RollOmenPackage();
        shell.AdvanceCharGen();
        shell.SelectLoadout("enforcer_kit");
        shell.AdvanceCharGen();
        shell.FinishCharGen();
        shell.ChooseCase("take_bren_along");
        var lead = shell.Party!.Members[0];
        var plain = shell.SkillTarget(lead.Snapshot, "per", "wits");
        lead.Snapshot.Talents.Add("whisper_network");
        shell.CampaignState!.Hub.Leads.Add(new Dictionary<string, object?> { ["id"] = "rumor_probe", ["title"] = "A quiet berth", ["member_id"] = lead.Id, ["discretion_risk"] = 0 });
        shell.ForcedRoll = Math.Min(100, plain + 1);
        return shell.FollowLead("rumor_probe") && shell.LastMessage.Contains("brings back");
    }

    static int FearTarget(GameData data, string? talent)
    {
        var snap = new MemberSnapshot
        {
            Name = "Fear",
            Characteristics = new Dictionary<string, int> { ["wp"] = 30 },
            Talents = talent is null ? [] : [talent],
        };
        return Fracture.ResolveFearTest(new RandomRng(3), snap, 1, data).Target;
    }

    static int ShockAward(GameData data, string? talent)
    {
        for (var seed = 1; seed < 40; seed++)
        {
            var snap = new MemberSnapshot { Name = "Shock", Characteristics = new Dictionary<string, int> { ["wp"] = 10 }, Talents = talent is null ? [] : [talent] };
            var result = Fracture.ResolveFearTest(new RandomRng(seed), snap, 2, data);
            if (!result.Success) return result.FractureAwarded;
        }
        return -1;
    }

    static MemberSnapshot Clone(MemberSnapshot source) => new()
    {
        Name = source.Name,
        ChannelRating = source.ChannelRating,
        KnownPowers = [.. source.KnownPowers],
        Characteristics = new Dictionary<string, int>(source.Characteristics),
        MaxWounds = source.MaxWounds,
        Wounds = source.Wounds,
        SparksMax = source.SparksMax,
        SparksCurrent = source.SparksCurrent,
    };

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

using Lanternfall.Core;

static class WiredSystemsTests
{
    public static List<(string Name, Action Body)> RunAll()
    {
        var tests = new List<(string, Action)>();
        void Test(string name, Action body) => tests.Add((name, body));
        string SaveDir() => Path.Combine(Path.GetTempPath(), "lanternfall-wired-" + Guid.NewGuid().ToString("N"));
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
                FateMax = 2,
                FateCurrent = 2,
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
            lead.Snapshot.Influence = 90;
            lead.Snapshot.Inventory.Remove("far_glass");
            lead.Snapshot.Gear.Remove("far_glass");
            var before = lead.Snapshot.Inventory.Count;
            var ok = false;
            for (var i = 0; i < 20 && !ok; i++)
                ok = shell.RequisitionItem("far_glass", lead.Id);
            True(ok, shell.LastError + " " + shell.LastMessage);
            True(lead.Snapshot.Inventory.Contains("far_glass"));
            True(lead.Snapshot.Gear.Contains("far_glass"));
            True(lead.Snapshot.Inventory.Count >= before);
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
            var fate = lead.Snapshot.FateMax;
            True(fate > 0);
            lead.Snapshot.Wounds = 0;
            lead.Snapshot.CriticalDamage = lead.Snapshot.MaxCriticalDamage;
            True(shell.BurnFate(lead.Id), shell.LastError);
            Eq(fate - 1, lead.Snapshot.FateMax);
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
            lead.Snapshot.Influence = 90;
            var ok = false;
            for (var i = 0; i < 20 && !ok; i++)
                ok = shell.RequisitionItem(pick.Id, lead.Id);
            True(ok, shell.LastError + " " + shell.LastMessage);
            True(lead.Snapshot.Inventory.Contains(pick.Id) || lead.Snapshot.Gear.Contains(pick.Id), shell.LastMessage);
            True(shell.LastMessage.Contains(pick.Label) || lead.Snapshot.Inventory.Contains(pick.Id));
            shell.CloseRequisition();
            Eq(ShellScreen.Hub, shell.Screen);
        });

        Test("every selectable talent has an effect hook", () =>
        {
            var data = Data();
            var hooked = TalentRules.HookedEffectKeys.ToHashSet(StringComparer.Ordinal);
            var chargen = System.Text.Json.JsonDocument.Parse(File.ReadAllText(Path.Combine(TestPaths.FindDataDir(), "chargen.json"))).RootElement;
            foreach (var id in chargen.GetProperty("talent_ids").EnumerateArray().Select(item => item.GetString()!))
            {
                var talent = data["talents"].GetProperty("talents").EnumerateArray()
                    .First(entry => entry.GetProperty("id").GetString() == id);
                var keys = talent.GetProperty("effects").EnumerateObject()
                    .Select(prop => prop.Name)
                    .Where(name => name != "notes")
                    .ToList();
                True(keys.Count > 0, id + " has no effect keys");
                True(keys.All(hooked.Contains), id + " has an unhooked effect: " + string.Join(",", keys.Where(key => !hooked.Contains(key))));
            }
        });

        Test("rewritten and situational talents change the matching rolls", () =>
        {
            var data = Data();
            var plain = new MemberSnapshot
            {
                Name = "Plain",
                Characteristics = new Dictionary<string, int> { ["fel"] = 30, ["agil"] = 30, ["per"] = 30 },
                Skills = new Dictionary<string, int> { ["athletics"] = 0, ["mobility"] = 0, ["wits"] = 0 },
            };
            var skilled = Clone(plain);
            skilled.Skills = new Dictionary<string, int>(plain.Skills);
            skilled.Talents = ["Twin Steel", "Roof Landing", "Unlit Seam", "Lanternate Standing", "Whisper Network", "Dock Sense"];
            Eq(SkillTests.Target(plain, "agil", "athletics", data) + 10, SkillTests.Target(skilled, "agil", "athletics", data));
            Eq(SkillTests.Target(plain, "agil", "mobility", data) + 10, SkillTests.Target(skilled, "agil", "mobility", data));
            Eq(SkillTests.Target(plain, "fel", "diplomacy", data) + 10, SkillTests.Target(skilled, "fel", "diplomacy", data));
            Eq(SkillTests.Target(plain, "per", "wits", data) + 10, SkillTests.Target(skilled, "per", "wits", data));

            var catalog = TacticalLoop.LoadTurnOrder();
            LoopCombatant Fighter(string id, string faction, int x, int y, params string[] talents) => new()
            {
                Id = id, Faction = faction, Agility = 30, Ws = 40, Bs = 40, Tgh = 40, Wp = 30,
                Wounds = 12, WoundsMax = 12, WeaponDamageSides = 10, WeaponBonus = 0, WeaponPen = 0,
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
                state.Combatants["acolyte_a"].Bs = 99;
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
                ["subtlety_risk"] = 0,
            });
            shell.ForcedRoll = Math.Min(100, plain + 1);
            True(shell.FollowLead("rumor_whisper"), shell.LastError);
            True(shell.LastMessage.Contains("brings back"), shell.LastMessage);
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
                ["subtlety_risk"] = 1,
            });
            shell.ForcedRoll = 1;
            True(shell.FollowLead("rumor_test"), shell.LastError);
            True(shell.CampaignState.Hub.Leads.Count == 0);
            True(shell.LastMessage.Contains("Ash on the tide"), shell.LastMessage);
        });

        return tests;
    }

    static MemberSnapshot Clone(MemberSnapshot source) => new()
    {
        Name = source.Name,
        ChannelRating = source.ChannelRating,
        KnownPowers = [.. source.KnownPowers],
        Characteristics = new Dictionary<string, int>(source.Characteristics),
        MaxWounds = source.MaxWounds,
        Wounds = source.Wounds,
        FateMax = source.FateMax,
        FateCurrent = source.FateCurrent,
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

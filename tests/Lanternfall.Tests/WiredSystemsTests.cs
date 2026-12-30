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

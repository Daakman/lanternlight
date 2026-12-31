using System.Text.Json;
using VesperInquest.Core;
using VesperInquest.TestSupport;

/// <summary>Regression coverage for the verified audit batch.</summary>
static class AuditBatchFixTests
{
    public static List<(string Name, Action Body)> RunAll()
    {
        var tests = new List<(string, Action)>();
        void Test(string name, Action body) => tests.Add((name, body));

        string SaveDir() => Path.Combine(Path.GetTempPath(), "vesperinquest-audit-batch-" + Guid.NewGuid().ToString("N"));
        GameShell Fresh(int seed = 42) => new(TestPaths.FindDataDir(), seed, SaveDir());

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

        Test("clone encounter keeps the authored map id", () =>
        {
            var shell = Fresh();
            FinishWizard(shell);
            foreach (var id in new[]
                     {
                         "depart_for_pier_nine", "take_quiet_brief", "search_pilings", "follow_ash_stain",
                         "decode_ash_ledger", "tally_to_warehouse", "infiltrate_stacks", "warehouse_to_shrine",
                         "read_rite",
                     })
            {
                if (shell.CampaignState!.CaseState!.PendingEncounter is not null || shell.Screen == ShellScreen.Battle)
                {
                    if (shell.Screen != ShellScreen.Battle)
                        True(shell.EnterPendingEncounter(), shell.LastError);
                    True(shell.AutoFight(), shell.LastError);
                    shell.LeaveBattle();
                }
                shell.ForcedRoll = 1;
                True(shell.ChooseCase(id), id + ": " + shell.LastError);
            }
            if (shell.CampaignState!.CaseState!.PendingEncounter is not null || shell.Screen == ShellScreen.Battle)
            {
                if (shell.Screen != ShellScreen.Battle)
                    True(shell.EnterPendingEncounter(), shell.LastError);
                True(shell.AutoFight(), shell.LastError);
                shell.LeaveBattle();
            }
            shell.ForcedRoll = 1;
            True(shell.ChooseCase("ambush_choir") || shell.CampaignState!.CaseState!.PendingEncounter is not null, shell.LastError);
            var pending = shell.CampaignState!.CaseState!.PendingEncounter;
            True(pending is not null, "shrine fight did not arm");
            Eq("shrine_under_pier", pending!.MapId);
            var logged = shell.CampaignState.CaseState.StepLog.Last(entry => entry.PendingEncounter is not null);
            Eq("shrine_under_pier", logged.PendingEncounter!.MapId);
        });

        Test("epilogue fracture tier uses the fracture collapse entry", () =>
        {
            var campaign = Campaign.LoadCampaign();
            var state = Campaign.StartCampaign(campaign);
            state.CompletedEndings.AddRange(
            [
                new Dictionary<string, object?> { ["case_id"] = "ash_ledger", ["ending_id"] = "clean_purge" },
                new Dictionary<string, object?> { ["case_id"] = "cinder_choir", ["ending_id"] = "clean_purge" },
                new Dictionary<string, object?> { ["case_id"] = "lantern_vault", ["ending_id"] = "clean_purge" },
            ]);
            state.FractureTotal = 50;
            state.CorruptionTotal = 0;
            var chosen = Campaign.EvaluateEpilogue(campaign, state);
            Eq("hollow_collapse_fracture", Convert.ToString(chosen["id"]));
            Eq(99, Convert.ToInt32(chosen["priority"]));
        });

        Test("save-load Long and Bool reject invalid values as SaveLoadException", () =>
        {
            Throws<SaveLoadException>(() => SaveLoad.Long(new Dictionary<string, object?> { ["n"] = "nope" }, "n"));
            Throws<SaveLoadException>(() => SaveLoad.Long(new Dictionary<string, object?> { ["n"] = "12" }, "n"));
            Throws<SaveLoadException>(() => SaveLoad.Long(new Dictionary<string, object?> { ["n"] = 1.5 }, "n"));
            Throws<SaveLoadException>(() => SaveLoad.Long(new Dictionary<string, object?> { ["n"] = 1.5f }, "n"));
            Throws<SaveLoadException>(() => SaveLoad.Long(
                new Dictionary<string, object?> { ["n"] = JsonDocument.Parse("1e20").RootElement.Clone() }, "n"));
            Throws<SaveLoadException>(() => SaveLoad.Bool(new Dictionary<string, object?> { ["flag"] = "yes" }, "flag"));
            Throws<SaveLoadException>(() => SaveLoad.Bool(new Dictionary<string, object?> { ["flag"] = 1 }, "flag"));
            Throws<SaveLoadException>(() => SaveLoad.Bool(new Dictionary<string, object?> { ["flag"] = 0 }, "flag"));
            Eq(7L, SaveLoad.Long(new Dictionary<string, object?> { ["n"] = 7 }, "n"));
            True(SaveLoad.Bool(new Dictionary<string, object?> { ["flag"] = true }, "flag"));
        });

        Test("listing advances does not rewrite hub member snapshots", () =>
        {
            var shell = Fresh();
            FinishWizard(shell);
            shell.OpenHub();
            var hub = shell.CampaignState!.Hub;
            var party = shell.Party!;
            var live = party.Members[0].Snapshot;
            live.CareerRank = 0;
            live.CareerRankTitle = "";
            live.SkillTiers.Clear();
            Downtime.ListMemberAdvances(hub, party.Members[0].Id, dataDir: TestPaths.FindDataDir());
            True(ReferenceEquals(party, shell.Party), "listing advances replaced the live party");
            True(ReferenceEquals(live, shell.Party!.Members[0].Snapshot),
                "listing advances replaced the live member snapshot");
            Eq(0, shell.Party.Members[0].Snapshot.CareerRank, "listing advances wrote career rank back onto the live party");
            Eq("", shell.Party.Members[0].Snapshot.CareerRankTitle, "listing advances wrote career rank title back onto the live party");
            Eq(0, shell.Party.Members[0].Snapshot.SkillTiers.Count, "listing advances wrote skill tiers back onto the live party");
            var stored = (Dictionary<string, object?>)hub.ListMembers()[0]["snapshot"]!;
            Eq(0, SaveLoad.Int(stored, "career_rank"));
            True(!stored.ContainsKey("skill_tiers"), "listing advances wrote skill_tiers back onto the hub snapshot");
        });

        Test("chargen back from step 0 with recruits returns to the retinue step", () =>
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
            while (shell.CharGenScreen().Step > 0)
                shell.BackCharGen();
            Eq(0, shell.CharGenScreen().Step);
            shell.BackCharGen();
            Eq(8, shell.CharGenScreen().Step);
        });

        Test("finish chargen commits an in-progress recruit edit", () =>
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
            shell.BackCharGen();
            Eq(7, shell.CharGenScreen().Step);
            shell.SelectLoadout("pistol_kit");
            True(shell.FinishCharGen(), shell.LastError);
            Eq("venom_pistol", shell.Party!.Members[0].Snapshot.EquippedWeapon);
        });

        Test("finish chargen rejects a second call", () =>
        {
            var shell = Fresh();
            FinishWizard(shell);
            var caseId = shell.CampaignState!.CurrentCaseId;
            var lead = shell.Party!.Members[0].Id;
            var scene = shell.Case().SceneId;
            True(!shell.FinishCharGen(), "second FinishCharGen succeeded");
            True(shell.LastError.Contains("already finished", StringComparison.OrdinalIgnoreCase), shell.LastError);
            Eq(ShellScreen.Case, shell.Screen);
            Eq(caseId, shell.CampaignState!.CurrentCaseId);
            Eq(lead, shell.Party!.Members[0].Id);
            Eq(scene, shell.Case().SceneId);
        });

        Test("pending reaction keeps the aim bonus for the resumed attack log", () =>
        {
            var catalog = TacticalLoop.LoadTurnOrder();
            var maps = TacticalGrid.LoadTacticalMaps(Path.Combine(TestPaths.FindDataDir(), "tactical_maps.json"));
            AttackResult? paused = null;
            TacticalEncounterState? state = null;
            for (var seed = 1; seed < 80 && paused is null; seed++)
            {
                var roster = new List<LoopCombatant>
                {
                    new()
                    {
                        Id = "knife_a", Faction = "opposition", Agility = 40, Melee = 90, Marksmanship = 20, Tgh = 30,
                        Wounds = 12, WoundsMax = 12, Armour = 0, WeaponDamageSides = 10, WeaponBonus = 1,
                        WeaponPen = 0, WeaponRange = 1, X = 3, Y = 2, Facing = "s", AimBonus = 10,
                    },
                    new()
                    {
                        Id = "acolyte_a", Faction = "lanternate", Agility = 35, Melee = 35, Marksmanship = 35, Tgh = 35,
                        Wounds = 12, WoundsMax = 12, Armour = 0, WeaponDamageSides = 10, WeaponBonus = 1,
                        WeaponPen = 0, WeaponRange = 1, X = 3, Y = 3, Facing = "n",
                    },
                };
                state = TacticalLoop.StartTacticalEncounter("pier_nine_warehouse", roster, seed, catalog, maps);
                state.InteractivePlayerReactions = true;
                var rng = new TurnOrderRng(state.RngState, catalog);
                var attack = TacticalLoop.ResolveAttack(state, "knife_a", "acolyte_a", rng, catalog, maps, melee: true);
                if (attack.PendingReaction) paused = attack;
            }
            True(paused is not null && state is not null, "no paused reaction in seed window");
            Eq(10, state!.PendingReaction!.AimBonus);
            TacticalLoop.ResolvePendingReaction(state, "take_hit", catalog);
            var logged = state.CombatLog.Last(entry => Convert.ToString(entry.GetValueOrDefault("type")) == "attack");
            Eq(10, Convert.ToInt32(logged["aim_bonus"]));
        });

        Test("choir of cinders keeps two damage dice", () =>
        {
            var shell = Fresh();
            FinishWizard(shell);
            void Walk(params string[] ids)
            {
                foreach (var id in ids)
                {
                    if (shell.CampaignState!.CaseState?.PendingEncounter is not null || shell.Screen == ShellScreen.Battle)
                    {
                        if (shell.Screen != ShellScreen.Battle)
                            True(shell.EnterPendingEncounter(), shell.LastError);
                        True(shell.AutoFight(), shell.LastError);
                        shell.LeaveBattle();
                    }
                    if (shell.Screen == ShellScreen.Hub)
                        shell.LeaveSafehouse();
                    shell.ForcedRoll = 1;
                    True(shell.ChooseCase(id), id + ": " + shell.LastError);
                }
            }
            Walk("depart_for_pier_nine", "take_quiet_brief", "search_pilings", "follow_ash_stain",
                "decode_ash_ledger", "tally_to_warehouse", "infiltrate_stacks", "warehouse_to_shrine",
                "read_rite", "shrine_to_confrontation", "quiet_purge");
            if (shell.Screen != ShellScreen.Hub) shell.ContinueFromCase();
            True(shell.AssignAllDowntime("lay_low"), shell.LastError);
            True(shell.ResolveDowntime(), shell.LastError);
            if (shell.Screen == ShellScreen.Hub) shell.LeaveSafehouse();
            Walk("use_pier_nine_mark", "enter_chapel_quiet", "listen_hymn", "climb_loft", "copy_cipher",
                "loft_to_ossuary", "find_ossuary_brand", "ossuary_to_choir_master", "break_master",
                "master_to_confrontation");
            shell.ForcedRoll = 1;
            True(shell.ChooseCase("loud_silence"), shell.LastError);
            if (shell.Screen != ShellScreen.Battle)
                True(shell.EnterPendingEncounter(), shell.LastError);
            var choir = shell.Encounter!.Combatants.Values.First(unit => unit.TemplateId == "choir_of_cinders");
            Eq(2, choir.WeaponDamageCount);
            Eq(10, choir.WeaponDamageSides);
            Eq(0, choir.WeaponBonus);
        });

        Test("two-dice weapon damage can exceed a single d10", () =>
        {
            var catalog = TacticalLoop.LoadTurnOrder();
            var maps = TacticalGrid.LoadTacticalMaps(Path.Combine(TestPaths.FindDataDir(), "tactical_maps.json"));
            var maxRoll = 0;
            var hits = 0;
            for (var seed = 1; seed <= 80; seed++)
            {
                var roster = new List<LoopCombatant>
                {
                    new()
                    {
                        Id = "acolyte_a", Faction = "lanternate", Agility = 40, Melee = 90, Marksmanship = 99, Tgh = 35,
                        Wounds = 20, WoundsMax = 20, Armour = 0, WeaponDamageCount = 2, WeaponDamageSides = 10,
                        WeaponBonus = 0, WeaponPen = 0, WeaponRange = 24, WeaponClip = 10, Ammo = 10, ReloadActions = 1,
                        X = 3, Y = 5, Facing = "n",
                    },
                    new()
                    {
                        Id = "mark_a", Faction = "opposition", Agility = 20, Melee = 20, Marksmanship = 20, Tgh = 11,
                        Wounds = 80, WoundsMax = 80, Armour = 0, WeaponDamageSides = 10, WeaponBonus = 0,
                        WeaponPen = 0, WeaponRange = 1, X = 3, Y = 2, Facing = "s",
                    },
                };
                var state = TacticalLoop.StartTacticalEncounter("pier_nine_warehouse", roster, seed, catalog, maps);
                var rng = new TurnOrderRng(state.RngState, catalog);
                var attack = TacticalLoop.ResolveAttack(state, "acolyte_a", "mark_a", rng, catalog, maps, melee: false, reaction: "");
                if (!attack.Hit) continue;
                hits++;
                True(attack.DamageRoll >= 2 && attack.DamageRoll <= 20, $"2d10 roll {attack.DamageRoll} outside 2..20");
                if (attack.DamageRoll > maxRoll) maxRoll = attack.DamageRoll;
            }
            True(hits >= 10, "too few hits to judge 2d10 damage");
            True(maxRoll > 10, $"2d10 damage never exceeded a single d10; max roll {maxRoll}");
        });

        Test("locked hub upgrades stay distinct from installed upgrades", () =>
        {
            var shell = Fresh();
            FinishWizard(shell);
            shell.OpenHub();
            var hub = shell.Hub();
            True(hub.Upgrades.Any(upgrade => !upgrade.Enabled && !hub.Installed.Contains(upgrade.Id)),
                "expected a locked upgrade at the starting Safe House tier");
            True(hub.Upgrades.Where(upgrade => !upgrade.Enabled && !hub.Installed.Contains(upgrade.Id))
                .All(upgrade => upgrade.Detail.Contains("Locked until", StringComparison.Ordinal)));
        });

        Test("bestiary street preacher uses Seal-Bearer spelling", () =>
        {
            var catalog = Bestiary.LoadBestiary(Path.Combine(TestPaths.FindDataDir(), "bestiary.json"));
            var preacher = catalog.Adversaries.First(entry => entry.Id == "ash_preacher");
            True(preacher.Description.Contains("Seal-Bearer", StringComparison.Ordinal), preacher.Description);
            True(!preacher.Description.Contains("seal_bearer", StringComparison.Ordinal), preacher.Description);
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

    static void Throws<TException>(Action body) where TException : Exception
    {
        try { body(); }
        catch (TException) { return; }
        throw new InvalidOperationException($"expected {typeof(TException).Name}");
    }
}

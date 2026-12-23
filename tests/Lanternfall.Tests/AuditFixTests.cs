using System.Reflection;
using System.Text.Json;
using Lanternfall.Core;

static class AuditFixTests
{
    public static List<(string Name, Action Body)> RunAll()
    {
        var tests = new List<(string, Action)>();
        void Test(string name, Action body) => tests.Add((name, body));

        string SaveDir() => Path.Combine(Path.GetTempPath(), "lanternfall-audit-" + Guid.NewGuid().ToString("N"));
        GameShell Fresh(string? saveDir = null) => new(FindDataDir(), seed: 42, saveDirectory: saveDir ?? SaveDir());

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
        }

        void Choose(GameShell shell, string choiceId)
        {
            if (shell.Screen == ShellScreen.Battle)
            {
                True(shell.AutoFight(), "fight before choice");
                True(shell.Encounter is { Status: "victory" }, $"fight ended {shell.Encounter?.Status}");
                shell.LeaveBattle();
            }
            shell.ForcedRoll = 1;
            True(shell.ChooseCase(choiceId), $"{choiceId}: {shell.LastError}");
        }

        Character Fixture(string name) => new()
        {
            Name = name,
            HomeworldId = "n/a",
            CareerId = "fixture",
            Characteristics = new Dictionary<string, int>
            {
                ["ws"] = 40, ["bs"] = 40, ["str"] = 30, ["tgh"] = 30, ["agil"] = 40,
                ["int"] = 30, ["per"] = 30, ["wp"] = 30, ["fel"] = 30,
            },
            Skills = [],
            MaxWounds = 100,
            Wounds = 100,
        };

        JsonElement LoopFixtures()
        {
            var root = Path.GetDirectoryName(FindDataDir())!;
            return JsonDocument.Parse(File.ReadAllText(Path.Combine(root, "tests", "tactical_loop_parity_fixtures.json"))).RootElement.Clone();
        }

        Test("H1 pending encounter blocks case progression until victory", () =>
        {
            var caseDef = CaseEngine.LoadCase(Path.Combine(FindDataDir(), "cases", "ash_ledger.json"));
            var state = CaseEngine.StartCase(caseDef, seals: 0);
            CaseEngine.ApplyChoice(caseDef, state, "depart_for_pier_nine");
            CaseEngine.ApplyChoice(caseDef, state, "demand_escort");
            CaseEngine.ApplyChoice(caseDef, state, "go_warehouse_blind");
            CaseEngine.ApplyChoice(caseDef, state, "force_warehouse");
            True(state.PendingEncounter is not null);
            Eq(0, CaseEngine.GetAvailableChoices(caseDef, state).Count);
            ThrowsCode(() => CaseEngine.ApplyChoice(caseDef, state, "take_brand_after_fight"), "choice_unavailable");
            CaseEngine.ResolvePendingEncounter(state, "defeat");
            True(state.PendingEncounter is not null);
            Eq(0, CaseEngine.GetAvailableChoices(caseDef, state).Count);
            CaseEngine.ResolvePendingEncounter(state, "victory");
            True(state.PendingEncounter is null);
            True(CaseEngine.GetAvailableChoices(caseDef, state).Any(c => c.GetProperty("id").GetString() == "take_brand_after_fight"));
        });

        Test("H1 GameShell defeat keeps the pending encounter unresolved", () =>
        {
            var shell = Fresh();
            FinishWizard(shell);
            Choose(shell, "depart_for_pier_nine");
            Choose(shell, "demand_escort");
            Choose(shell, "go_warehouse_blind");
            Choose(shell, "force_warehouse");
            Eq(ShellScreen.Battle, shell.Screen);
            foreach (var unit in shell.Encounter!.Combatants.Values.Where(c => TacticalLoop.IsPlayerFaction(c.Faction)))
            {
                unit.Wounds = 0;
                unit.Alive = false;
            }
            Eq("defeat", TacticalLoop.RefreshStatus(shell.Encounter));
            shell.LeaveBattle();
            True(shell.CampaignState!.CaseState!.PendingEncounter is not null);
            Eq(0, shell.Case().Choices.Count);
            True(!shell.ChooseCase("take_brand_after_fight"));
            True(shell.EnterPendingEncounter());
            foreach (var unit in shell.Encounter!.Combatants.Values.Where(c => !TacticalLoop.IsPlayerFaction(c.Faction)))
            {
                unit.Wounds = 0;
                unit.Alive = false;
            }
            Eq("victory", TacticalLoop.RefreshStatus(shell.Encounter));
            shell.LeaveBattle();
            True(shell.CampaignState.CaseState!.PendingEncounter is null);
            True(shell.Case().Choices.Any(c => c.Id == "take_brand_after_fight"));
        });

        Test("H2 save and load restore a pending encounter and a mid-battle grid", () =>
        {
            var saveDir = SaveDir();
            try
            {
                var shell = Fresh(saveDir);
                FinishWizard(shell);
                Choose(shell, "depart_for_pier_nine");
                Choose(shell, "demand_escort");
                Choose(shell, "go_warehouse_blind");
                Choose(shell, "force_warehouse");
                Eq(ShellScreen.Battle, shell.Screen);
                True(shell.SaveGame("midfight"));
                var mid = Fresh(saveDir);
                True(mid.LoadGame("midfight"));
                Eq(ShellScreen.Battle, mid.Screen);
                True(mid.Encounter is not null);
                True(mid.CampaignState!.CaseState!.PendingEncounter is not null);

                foreach (var unit in shell.Encounter!.Combatants.Values.Where(c => TacticalLoop.IsPlayerFaction(c.Faction)))
                {
                    unit.Wounds = 0;
                    unit.Alive = false;
                }
                TacticalLoop.RefreshStatus(shell.Encounter);
                shell.LeaveBattle();
                True(shell.SaveGame("pending"));
                var pending = Fresh(saveDir);
                True(pending.LoadGame("pending"));
                Eq(ShellScreen.Case, pending.Screen);
                True(pending.CampaignState!.CaseState!.PendingEncounter is not null);
                Eq(0, pending.Case().Choices.Count);
            }
            finally
            {
                if (Directory.Exists(saveDir)) Directory.Delete(saveDir, true);
            }
        });

        Test("H3 riveted plate cuirass gives body AP 6 in hit-location combat", () =>
        {
            var data = GameData.LoadFromDirectory(FindDataDir());
            var defender = Fixture("D");
            var equipped = Equipment.EquipArmour(defender, "riveted_plate_cuirass", data);
            True(equipped.Ok);
            Eq(6, defender.ArmourByLocation["body"]);
            Eq(6, defender.ArmourRating);
            var armoured = Combat.RangedAttack(data, new StubRng([1, 3, 5]), Fixture("A"), defender, "sunlance_rifle", fireMode: "single");
            True(armoured.Hit);
            Eq("body", armoured.HitLocation);
            Eq(0, armoured.DamageDealt);
            True(Equipment.UnequipArmour(defender, "riveted_plate_cuirass", data).Ok);
            Eq(0, defender.ArmourByLocation.GetValueOrDefault("body"));
            var bare = Combat.RangedAttack(data, new StubRng([1, 3, 5]), Fixture("A"), defender, "sunlance_rifle", fireMode: "single");
            Eq(6, bare.DamageDealt);
        });

        Test("H4 tactical loop 01 always succeeds and 100 always fails", () =>
        {
            var method = typeof(TacticalLoop).GetMethod("ResolveTest", BindingFlags.NonPublic | BindingFlags.Static)!;
            True((bool)method.Invoke(null, [1, 0])!);
            True((bool)method.Invoke(null, [1, -10])!);
            True(!(bool)method.Invoke(null, [100, 120])!);
            True(!(bool)method.Invoke(null, [100, 100])!);
        });

        Test("H5 battle wounds write back to the party and hub", () =>
        {
            var shell = Fresh();
            FinishWizard(shell);
            Choose(shell, "depart_for_pier_nine");
            Choose(shell, "demand_escort");
            Choose(shell, "go_warehouse_blind");
            Choose(shell, "force_warehouse");
            var player = shell.Encounter!.Combatants.Values.First(c => TacticalLoop.IsPlayerFaction(c.Faction));
            player.Wounds = Math.Max(1, player.Wounds - 3);
            var wounded = player.Wounds;
            foreach (var unit in shell.Encounter.Combatants.Values.Where(c => !TacticalLoop.IsPlayerFaction(c.Faction)))
            {
                unit.Wounds = 0;
                unit.Alive = false;
            }
            Eq("victory", TacticalLoop.RefreshStatus(shell.Encounter));
            shell.LeaveBattle();
            True(shell.Party!.Members.Any(m => m.Snapshot.Wounds == wounded));
            True(shell.CampaignState!.Hub.Members.Any(m =>
            {
                var snap = m.GetValueOrDefault("snapshot");
                return snap is Dictionary<string, object?> dict && Convert.ToInt32(dict.GetValueOrDefault("wounds") ?? -1) == wounded
                    || Convert.ToInt32(m.GetValueOrDefault("wounds") ?? -1) == wounded;
            }));
        });

        Test("M1 player combatants use equipped weapon stats or unarmed fallback", () =>
        {
            var shell = Fresh();
            FinishWizard(shell);
            var lead = shell.Party!.Members[0];
            Choose(shell, "depart_for_pier_nine");
            Choose(shell, "demand_escort");
            Choose(shell, "go_warehouse_blind");
            Choose(shell, "force_warehouse");
            var players = shell.Encounter!.Combatants.Values.Where(c => TacticalLoop.IsPlayerFaction(c.Faction)).ToList();
            True(players.Any(c => c.WeaponDamageSides == 10 && c.WeaponBonus == 1 && c.WeaponPen == 1 && c.WeaponRange == 12),
                "fresh case-scribe should start with the field-issue enforcer rifle");
            True(players.Any(c => c.Armour >= 2), "fresh case-scribe should start with padded armour");
            foreach (var unit in shell.Encounter.Combatants.Values.Where(c => !TacticalLoop.IsPlayerFaction(c.Faction)))
            {
                unit.Wounds = 0;
                unit.Alive = false;
            }
            TacticalLoop.RefreshStatus(shell.Encounter);
            shell.LeaveBattle();
            lead.Snapshot.EquippedWeapon = "";
            lead.Snapshot.Gear.RemoveAll(id => id is "enforcer_rifle" or "combat_stick");
            lead.Snapshot.Inventory.RemoveAll(id => id is "enforcer_rifle" or "combat_stick");
            lead.Snapshot.EquippedGear.RemoveAll(id => id is "enforcer_rifle" or "combat_stick");
            shell.StartHubSkirmish();
            var unarmed = shell.Encounter!.Combatants.Values.Where(c => TacticalLoop.IsPlayerFaction(c.Faction)).ToList();
            True(unarmed.Any(c => c.WeaponDamageSides == 5 && c.WeaponBonus == 0 && c.WeaponPen == 0 && c.WeaponRange == 1),
                "a stripped loadout should still fall back to unarmed");
        });

        Test("M2 spent ranged weapon cannot fire until Reload", () =>
        {
            var catalog = TacticalLoop.LoadTurnOrder(Path.Combine(FindDataDir(), "turn_order.json"));
            var maps = TacticalGrid.LoadTacticalMaps(Path.Combine(FindDataDir(), "tactical_maps.json"));
            var ranged = LoopFixtures().GetProperty("ranged")[0];
            var roster = ranged.GetProperty("combatants").EnumerateArray().Select(LoopCombatant.FromJson).ToList();
            var state = TacticalLoop.StartTacticalEncounter(ranged.GetProperty("map_id").GetString()!, roster, ranged.GetProperty("seed").GetInt32(), catalog, maps);
            var actorId = TacticalLoop.CurrentCombatant(state)!.Id;
            var first = TacticalLoop.ExecuteAction(state, "standard_attack", catalog, maps, targetId: ranged.GetProperty("target_id").GetString());
            Eq("ranged", Convert.ToString(first.GetValueOrDefault("kind")));
            True(state.Combatants[actorId].WeaponSpent);
            ThrowsLoop(() => TacticalLoop.ExecuteAction(state, "standard_attack", catalog, maps, targetId: ranged.GetProperty("target_id").GetString()), "weapon_spent");
            TacticalLoop.ExecuteAction(state, "end_turn", catalog, maps);
            var guard = 0;
            while (state.Status == "active" && TacticalLoop.CurrentCombatant(state)!.Id != actorId && guard++ < 16)
            {
                var current = TacticalLoop.CurrentCombatant(state)!;
                if (TacticalLoop.IsPlayerFaction(current.Faction, catalog))
                    TacticalLoop.ExecuteAction(state, "end_turn", catalog, maps);
                else
                    TacticalLoop.RunAiTurn(state, catalog, maps);
            }
            Eq(actorId, TacticalLoop.CurrentCombatant(state)!.Id);
            True(state.Combatants[actorId].WeaponSpent);
            TacticalLoop.ExecuteAction(state, "reload", catalog, maps);
            True(!state.Combatants[actorId].WeaponSpent);

            var shell = Fresh();
            FinishWizard(shell);
            shell.Party!.Members[0].Snapshot.Gear.Add("enforcer_rifle");
            shell.StartHubSkirmish();
            shell.StepAiUntilPlayer();
            var actor = TacticalLoop.CurrentCombatant(shell.Encounter!)!;
            actor.WeaponSpent = true;
            True(shell.Reload(), shell.LastError);
            True(!actor.WeaponSpent);
        });

        Test("M3 battle move preview does not mutate live movement points", () =>
        {
            var shell = Fresh();
            shell.QuickSkirmish();
            shell.StepAiUntilPlayer();
            var actor = TacticalLoop.CurrentCombatant(shell.Encounter!)!;
            var unit = shell.Encounter!.Board.GetUnit(actor.Id);
            var before = unit.MovementPoints;
            shell.BeginPendingAction("half_move");
            var view = shell.Battle();
            True(view.Tiles.Any(t => t.Reachable));
            Eq(before, shell.Encounter.Board.GetUnit(actor.Id).MovementPoints);
        });

        Test("M4 spending a seal updates Party.Seals and survives save/load", () =>
        {
            var saveDir = SaveDir();
            try
            {
                var shell = Fresh(saveDir);
                FinishWizard(shell);
                shell.CampaignState!.Seals = 2;
                shell.CampaignState.CaseState!.Seals = 2;
                shell.Party!.Seals = 2;
                var start = shell.Party.Seals;
                Choose(shell, "depart_for_pier_nine");
                Choose(shell, "flash_authority");
                Eq(start - 1, shell.Party.Seals);
                Eq(shell.CampaignState!.Seals, shell.Party.Seals);
                True(shell.SaveGame("seals"));
                var loaded = Fresh(saveDir);
                True(loaded.LoadGame("seals"));
                Eq(start - 1, loaded.Party!.Seals);
                Eq(loaded.CampaignState!.Seals, loaded.Party.Seals);
            }
            finally
            {
                if (Directory.Exists(saveDir)) Directory.Delete(saveDir, true);
            }
        });

        Test("M5 OpenHub during a case is restored on load", () =>
        {
            var saveDir = SaveDir();
            try
            {
                var shell = Fresh(saveDir);
                FinishWizard(shell);
                Eq(ShellScreen.Case, shell.Screen);
                shell.OpenHub();
                Eq(ShellScreen.Hub, shell.Screen);
                True(shell.SaveGame("hubcase"));
                var loaded = Fresh(saveDir);
                True(loaded.LoadGame("hubcase"));
                Eq(ShellScreen.Hub, loaded.Screen);
                Eq("case", loaded.CampaignState!.Phase);
            }
            finally
            {
                if (Directory.Exists(saveDir)) Directory.Delete(saveDir, true);
            }
        });

        Test("M6 StartCampaign uses the caller data directory", () =>
        {
            var dataDir = FindDataDir();
            var campaign = Campaign.LoadCampaign(Path.Combine(dataDir, "campaigns", "emberreach_arc.json"), dataDir);
            var state = Campaign.StartCampaign(campaign, seed: 7, dataDir: dataDir);
            Eq("ash_ledger", state.CurrentCaseId);
            Eq("case", state.Phase);
        });

        Test("M7 Godot shell wires load, cultivate contacts, attack target, and reload", () =>
        {
            var root = Path.GetDirectoryName(FindDataDir())!;
            var src = File.ReadAllText(Path.Combine(root, "godot", "Scripts", "Shell.cs"));
            True(src.Contains("view.CanLoad)"));
            True(!src.Contains("view.CanLoad || true"));
            True(src.Contains("cultivate_contacts"));
            True(src.Contains("_selectedFactionId"));
            True(!src.Contains("AssignDowntime(_selectedMemberId, \"cultivate_contacts\", \"lanternate_curia\")"));
            True(src.Contains("_shell.Attack("));
            True(src.Contains("_selectedBattleTargetId"));
            True(src.Contains("Reload"));
        });

        Test("M8 enemy and party snapshot armour_by_location reach combat", () =>
        {
            var data = GameData.LoadFromDirectory(FindDataDir());
            var enemy = Combat.MakeEnemy(data, new StubRng([3]), "E", "armed_enforcer");
            Eq(2, enemy.ArmourByLocation["body"]);
            Eq(2, enemy.ArmourByLocation["head"]);
            var snap = MemberSnapshot.FromCharacter(enemy);
            Eq(2, snap.ArmourByLocation["body"]);
            var restored = Fixture("R");
            snap.ApplyToCharacter(restored);
            Eq(2, restored.ArmourByLocation["head"]);
            var shot = Combat.RangedAttack(data, new StubRng([1, 3, 5]), Fixture("A"), restored, "sunlance_rifle", fireMode: "single");
            Eq("body", shot.HitLocation);
            Eq(4, shot.DamageDealt);

            var shell = Fresh();
            FinishWizard(shell);
            shell.Party!.Members[0].Snapshot.ArmourByLocation["body"] = 6;
            shell.Party.Members[0].Snapshot.ArmourByLocation["head"] = 4;
            shell.StartHubSkirmish();
            var player = shell.Encounter!.Combatants.Values.First(c => TacticalLoop.IsPlayerFaction(c.Faction));
            Eq(6, player.ArmourByLocation.GetValueOrDefault("body"));
            Eq(4, player.ArmourByLocation.GetValueOrDefault("head"));
            var foe = shell.Encounter.Combatants.Values.First(c => !TacticalLoop.IsPlayerFaction(c.Faction));
            True(foe.ArmourByLocation.Count > 0);
            Eq(foe.Armour, foe.ArmourByLocation.GetValueOrDefault("body", foe.Armour));
        });

        Test("L1 AddCompanion with zero recruits returns cleanly", () =>
        {
            var shell = Fresh();
            shell.StartNewCampaign();
            shell.AddCompanion();
            True(shell.LastError.Length > 0);
            Eq(ShellScreen.CharGen, shell.Screen);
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

    static void ThrowsCode(Action body, string code)
    {
        try { body(); }
        catch (CaseEngineException ex) when (ex.Code == code) { return; }
        throw new InvalidOperationException($"expected CaseEngineException {code}");
    }

    static void ThrowsLoop(Action body, string code)
    {
        try { body(); }
        catch (TacticalLoopException ex) when (ex.Code == code) { return; }
        throw new InvalidOperationException($"expected TacticalLoopException {code}");
    }

    static string FindDataDir()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "data", "characteristics.json")))
                return Path.Combine(dir.FullName, "data");
            dir = dir.Parent;
        }
        throw new FileNotFoundException("could not locate data/characteristics.json from " + AppContext.BaseDirectory);
    }
}

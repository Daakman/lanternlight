using System.Text.Json;
using VesperInquest.Core;

static class HardeningTests
{
    public static List<(string Name, Action Body)> RunAll()
    {
        var tests = new List<(string, Action)>();
        void Test(string name, Action body) => tests.Add((name, body));

        string SaveDir() => Path.Combine(Path.GetTempPath(), "vesperinquest-hard-" + Guid.NewGuid().ToString("N"));
        GameShell Fresh(string? dataDir = null, string? saveDir = null, int seed = 42) =>
            new(dataDir ?? TestPaths.FindDataDir(), seed, saveDir ?? SaveDir());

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
            True(shell.FinishCharGen(), shell.LastError);
            True(shell.ChooseCase("take_bren_along"), shell.LastError);
        }

        Test("chargen finishes from a working directory outside the repo", () =>
        {
            var source = TestPaths.FindDataDir();
            var dataCopy = Path.Combine(Path.GetTempPath(), "vesperinquest-data-" + Guid.NewGuid().ToString("N"));
            CopyDirectory(source, dataCopy);
            var previous = Directory.GetCurrentDirectory();
            var outside = Path.Combine(Path.GetTempPath(), "vesperinquest-cwd-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(outside);
            try
            {
                Directory.SetCurrentDirectory(outside);
                var shell = Fresh(dataCopy);
                FinishWizard(shell);
                Eq(ShellScreen.Case, shell.Screen);
                True(shell.Party!.Members.Count >= 1);
            }
            finally
            {
                Directory.SetCurrentDirectory(previous);
                try { Directory.Delete(dataCopy, true); } catch { /* temp */ }
                try { Directory.Delete(outside, true); } catch { /* temp */ }
            }
        });

        Test("dead current unit advances on player and AI turns", () =>
        {
            var catalog = TacticalLoop.LoadTurnOrder(Path.Combine(TestPaths.FindDataDir(), "turn_order.json"));
            var maps = TacticalGrid.LoadTacticalMaps(Path.Combine(TestPaths.FindDataDir(), "tactical_maps.json"));
            var combatants = new List<LoopCombatant>
            {
                new() { Id = "acolyte_1", Faction = "lanternate", Agility = 45, Melee = 40, Marksmanship = 40, Tgh = 35, Wp = 35, Wounds = 10, WoundsMax = 10, X = 3, Y = 10 },
                new() { Id = "knife_1", Faction = "opposition", Agility = 20, Melee = 30, Marksmanship = 25, Tgh = 30, Wp = 25, Wounds = 6, WoundsMax = 6, TemplateId = "gutter_knife_pack", AiRole = "skirmisher", X = 8, Y = 1 },
            };
            var state = TacticalLoop.StartTacticalEncounter("pier_nine_warehouse", combatants, 7, catalog, maps);
            var current = TacticalLoop.CurrentCombatant(state)!;
            current.Wounds = 0;
            current.Alive = false;
            state.Board.GetUnit(current.Id).Alive = false;
            TacticalLoop.AdvanceIfCurrentDown(state, catalog, maps);
            var next = TacticalLoop.CurrentCombatant(state);
            True(next is null || next.Id != current.Id || state.Status != "active", "dead unit kept the turn");
            if (state.Status == "active" && next is { Faction: "opposition" })
            {
                next.Wounds = 0;
                next.Alive = false;
                state.Board.GetUnit(next.Id).Alive = false;
                var ai = TacticalLoop.RunAiTurn(state, catalog, maps, Bestiary.LoadBestiary(Path.Combine(TestPaths.FindDataDir(), "bestiary.json")));
                True(ai.Ok);
            }

            var shell = Fresh();
            FinishWizard(shell);
            shell.QuickSkirmish();
            True(shell.Encounter is not null);
            var actor = TacticalLoop.CurrentCombatant(shell.Encounter!)!;
            actor.Wounds = 0;
            actor.Alive = false;
            shell.Encounter!.Board.GetUnit(actor.Id).Alive = false;
            shell.BeginPendingAction("half_move");
            var battle = shell.Battle();
            True(battle.CurrentUnitId != actor.Id || battle.Status != "active", "shell queried a dead unit");
        });

        Test("safe house pause does not restore a previous case scene", () =>
        {
            var shell = Fresh();
            FinishWizard(shell);
            Eq("ash_ledger", shell.CampaignState!.CurrentCaseId);
            var paused = shell.Case().SceneId;
            shell.OpenHub();
            shell.LeaveSafehouse();
            Eq(paused, shell.Case().SceneId);

            shell.CampaignState!.CaseState!.Completed = true;
            shell.CampaignState.CaseState.EndingId = "clean_purge";
            shell.CampaignState.CaseState.Debrief = new CaseDebrief { XpReward = 10, SwayReward = 1, EndingTier = "clean", Summary = "Closed." };
            shell.ContinueFromCase();
            Eq(ShellScreen.Hub, shell.Screen);
            Eq("downtime", shell.CampaignState.Phase);
            True(shell.AssignAllDowntime(), shell.LastError);
            True(shell.ResolveDowntime(), shell.LastError);
            Eq("cinder_choir", shell.CampaignState.CurrentCaseId);
            if (shell.Screen == ShellScreen.Hub)
                shell.LeaveSafehouse();
            Eq(ShellScreen.Case, shell.Screen);
            var scene = shell.Case().SceneId;
            True(shell.CampaignState.CaseState!.CurrentSceneId == scene);
            Eq("cinder_choir", shell.CampaignState.CurrentCaseId);
            True(!scene.Contains("pier"), scene);
            True(scene.Length > 0);
        });

        Test("loading a debrief or downtime save does not require an active case", () =>
        {
            var dir = SaveDir();
            var shell = Fresh(saveDir: dir);
            FinishWizard(shell);
            shell.CampaignState!.CaseState!.Completed = true;
            shell.CampaignState.CaseState.EndingId = "clean_purge";
            shell.CampaignState.CaseState.Debrief = new CaseDebrief { XpReward = 8, SwayReward = 1, EndingTier = "clean", Summary = "The ledger is closed." };
            True(shell.SaveGame("debrief"));
            var loaded = Fresh(saveDir: dir);
            True(loaded.LoadGame("debrief"), loaded.LastError);
            True(loaded.Screen is ShellScreen.Case or ShellScreen.Hub, loaded.Screen.ToString());
            if (loaded.Screen == ShellScreen.Case)
            {
                True(loaded.Case().Completed, "debrief save should restore a completed case");
                True(loaded.Case().DebriefSummary.Contains("The ledger is closed."), loaded.Case().DebriefSummary);
            }
            else
            {
                True(loaded.CampaignState!.CaseState is { Completed: true }, "hub load lost the completed debrief case");
            }

            True(shell.ChooseCase("continue_from_ending") || shell.Screen == ShellScreen.Hub, shell.LastError);
            if (shell.Screen != ShellScreen.Hub) shell.ContinueFromCase();
            Eq(ShellScreen.Hub, shell.Screen);
            True(shell.SaveGame("downtime"));
            var downtime = Fresh(saveDir: dir);
            True(downtime.LoadGame("downtime"), downtime.LastError);
            Eq(ShellScreen.Hub, downtime.Screen);
            True(downtime.Hub().Party.Count >= 1);
        });

        Test("lead named Acolyte Bren does not steal the companion slot", () =>
        {
            var shell = Fresh();
            FinishWizard(shell, "Acolyte Bren");
            var lead = shell.Party!.Members[0];
            Eq("Acolyte Bren", lead.Name);
            var companion = shell.Party.Members.FirstOrDefault(member => member.Id == GameShell.CompanionBrenId);
            True(companion is not null, "companion Bren missing");
            True(companion!.Id != lead.Id);
            True(shell.ToggleBrenAccompanying());
            True(shell.Party.Members[0].Active, "bench toggled the lead");
            True(!companion.Active || companion.Id == GameShell.CompanionBrenId);
            True(shell.ToggleBrenAccompanying());
            True(shell.Party.MemberById(GameShell.CompanionBrenId)!.Active);
            Eq(lead.Id, shell.Party.Members[0].Id);
        });

        Test("seeded random play of 250 games raises no unhandled exceptions", () =>
        {
            var rng = new Random(42);
            for (var game = 0; game < 250; game++)
            {
                var shell = Fresh(seed: 1000 + game);
                FinishWizard(shell, game % 17 == 0 ? "Acolyte Bren" : "Acolyte Vale");
                var steps = 8 + rng.Next(8);
                for (var step = 0; step < steps; step++)
                {
                    try
                    {
                        switch (shell.Screen)
                        {
                            case ShellScreen.Case:
                                var view = shell.Case();
                                if (view.PendingEncounter) { shell.EnterPendingEncounter(); break; }
                                if (view.Completed) { shell.ContinueFromCase(); break; }
                                var enabled = view.Choices.Where(choice => choice.Enabled).ToList();
                                if (enabled.Count == 0) { shell.OpenHub(); break; }
                                shell.ForcedRoll = 1;
                                shell.ChooseCase(enabled[rng.Next(enabled.Count)].Id);
                                break;
                            case ShellScreen.Hub:
                                if (rng.Next(3) == 0) shell.SaveGame("fuzz");
                                shell.LeaveSafehouse();
                                break;
                            case ShellScreen.Battle:
                                shell.AutoFight(24);
                                if (shell.Encounter is { Status: "victory" or "defeat" or "retreated" })
                                    shell.LeaveBattle();
                                else
                                    shell.EndTurn();
                                break;
                            case ShellScreen.Loadout:
                                shell.CloseLoadout();
                                break;
                            default:
                                shell.OpenHub();
                                break;
                        }
                    }
                    catch (Exception ex)
                    {
                        throw new InvalidOperationException($"fuzz game {game} step {step} screen {shell.Screen}: {ex.Message}");
                    }
                }
                if (shell.Party is not null)
                {
                    True(shell.SaveGame("fuzz"));
                    var loaded = Fresh(seed: 1000 + game, saveDir: shell.SaveDirectory);
                    True(loaded.LoadGame("fuzz"), loaded.LastError);
                }
            }
        });

        Test("combat log puts the turn header above the newest action block", () =>
        {
            var shell = Fresh();
            FinishWizard(shell);
            shell.QuickSkirmish();
            shell.StepAiUntilPlayer();
            var battle = shell.Battle();
            if (battle.PlayerTurn)
            {
                var foe = battle.Roster.FirstOrDefault(row => row.IsFoe && row.Alive);
                if (foe is not null) shell.Attack(foe.UnitId);
                if (shell.Encounter is { PendingReaction: not null })
                    shell.ResolveReaction("take_hit");
                battle = shell.Battle();
                var turnLine = battle.CombatLog.FindIndex(line => line.Contains("takes a turn"));
                var attackLine = battle.CombatLog.FindIndex(line => line.Contains("uses Attack"));
                True(turnLine >= 0, string.Join(" | ", battle.CombatLog));
                True(attackLine < 0 || turnLine < attackLine, string.Join(" | ", battle.CombatLog));
            }
        });

        Test("rolled omen text includes mechanical stat shifts", () =>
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
            var omen = shell.CharGenScreen();
            True(omen.OmenDescription.Contains("("), omen.OmenDescription);
        });

        Test("content validator accepts shipped cases", () =>
        {
            ContentValidator.ValidateDataDirectory(TestPaths.FindDataDir());
        });

        Test("malformed and oversized saves are rejected", () =>
        {
            ThrowsSave(() => SaveLoad.DeserializeSave("{"), "malformed_json");
            var envelope = SaveLoad.SerializeSave("test", "slot_a", "2026-12-23T00:00:00Z", party: new Dictionary<string, object?>
            {
                ["max_size"] = 4,
                ["members"] = new List<object?>
                {
                    new Dictionary<string, object?>
                    {
                        ["id"] = "vess", ["name"] = "Vess", ["role"] = "acolyte", ["formation_slot"] = "mid", ["active"] = true,
                        ["snapshot"] = new Dictionary<string, object?> { ["name"] = "Vess", ["max_wounds"] = 12, ["wounds"] = 12 },
                    },
                },
                ["leader_id"] = "vess",
                ["seals"] = 0,
            }, encounterLog: [new Dictionary<string, object?> { ["rng_calls"] = SaveLoad.MaxRngCalls + 1 }]);
            ThrowsSave(() => SaveLoad.DeserializeSave(envelope), "invalid_save");
        });

        Test("differential dump is stable json", () =>
        {
            const string expected = """{"fate_heal":{"sparks_current":1,"heal_roll":3,"healed":3,"ok":true,"rng_used":1,"wounds":7},"incapacitation":{"incapacitated":true,"wounds":0},"save_load":{"checksum":"500447fcce1073ba75225ddb46605a104f802b18e2e7070e6b12ba203113a319","leader_id":"lead","ok":true,"wounds":9,"xp_total":40},"tactical_hit_location":{"cover_ap":2,"damage_dealt":0,"defender_wounds":40,"hit":true,"hit_location":"body","location_ap":8,"mapping":{"1":"right_arm","10":"head","100":"left_leg","11":"right_arm","20":"head","21":"right_arm","30":"head","31":"right_arm","70":"right_arm","71":"right_arm","85":"body","86":"right_leg"},"roll":93,"soak":8},"xp":{"career_rank":1,"xp":40,"xp_total":40}}""";
            var actual = DifferentialDump.Run();
            using var expectedDoc = JsonDocument.Parse(expected);
            using var actualDoc = JsonDocument.Parse(actual);
            if (!JsonValuesEqual(expectedDoc.RootElement, actualDoc.RootElement))
                throw new InvalidOperationException($"differential dump mismatch\nexpected: {expected}\nactual:   {actual}");
        });

        return tests;
    }

    static void CopyDirectory(string source, string dest)
    {
        Directory.CreateDirectory(dest);
        foreach (var dir in Directory.GetDirectories(source, "*", SearchOption.AllDirectories))
            Directory.CreateDirectory(dir.Replace(source, dest));
        foreach (var file in Directory.GetFiles(source, "*", SearchOption.AllDirectories))
            File.Copy(file, file.Replace(source, dest), overwrite: true);
    }

    static bool JsonValuesEqual(JsonElement expected, JsonElement actual)
    {
        if (expected.ValueKind != actual.ValueKind) return false;
        switch (expected.ValueKind)
        {
            case JsonValueKind.Object:
            {
                var expectedProps = expected.EnumerateObject().ToDictionary(p => p.Name, p => p.Value, StringComparer.Ordinal);
                var actualProps = actual.EnumerateObject().ToDictionary(p => p.Name, p => p.Value, StringComparer.Ordinal);
                if (expectedProps.Count != actualProps.Count) return false;
                return expectedProps.All(pair => actualProps.TryGetValue(pair.Key, out var other)
                    && JsonValuesEqual(pair.Value, other));
            }
            case JsonValueKind.Array:
            {
                var expectedItems = expected.EnumerateArray().ToList();
                var actualItems = actual.EnumerateArray().ToList();
                return expectedItems.Count == actualItems.Count
                    && expectedItems.Zip(actualItems).All(pair => JsonValuesEqual(pair.First, pair.Second));
            }
            case JsonValueKind.Number:
                try { return expected.GetDecimal() == actual.GetDecimal(); }
                catch (FormatException) { return expected.GetRawText() == actual.GetRawText(); }
            case JsonValueKind.String:
                return expected.GetString() == actual.GetString();
            default:
                return true;
        }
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

    static void ThrowsSave(Action body, string code)
    {
        try { body(); }
        catch (SaveLoadException ex) when (ex.Code == code) { return; }
        throw new InvalidOperationException($"expected SaveLoadException {code}");
    }
}

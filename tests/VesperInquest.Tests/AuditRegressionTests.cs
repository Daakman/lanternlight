using System.Text.Json;
using VesperInquest.Core;

static class AuditRegressionTests
{
    public static List<(string Name, Action Body)> RunAll()
    {
        var tests = new List<(string, Action)>();
        void Test(string name, Action body) => tests.Add((name, body));

        string SaveDir() => Path.Combine(Path.GetTempPath(), "vesperinquest-audit-reg-" + Guid.NewGuid().ToString("N"));
        GameShell Fresh(string? dataDir = null, string? saveDir = null) =>
            new(dataDir ?? TestPaths.FindDataDir(), seed: 42, saveDirectory: saveDir ?? SaveDir());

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

        Test("mid-battle combat log reload normalizes JsonElement values and renders reactions", () =>
        {
            var saveDir = SaveDir();
            try
            {
                var shell = Fresh(saveDir: saveDir);
                shell.QuickSkirmish();
                True(shell.Encounter is not null, shell.LastError);
                var encounter = shell.Encounter!;
                var player = encounter.Combatants.Values.First(c => TacticalLoop.IsPlayerFaction(c.Faction));
                var foe = encounter.Combatants.Values.First(c => !TacticalLoop.IsPlayerFaction(c.Faction));
                encounter.CombatLog.Add(new Dictionary<string, object?>
                {
                    ["type"] = "begin_turn",
                    ["unit_id"] = player.Id,
                    ["round"] = encounter.RoundNumber,
                });
                encounter.CombatLog.Add(new Dictionary<string, object?>
                {
                    ["type"] = "power",
                    ["unit_id"] = player.Id,
                    ["target_id"] = foe.Id,
                    ["hit"] = true,
                    ["damage_dealt"] = 4,
                });
                encounter.CombatLog.Add(new Dictionary<string, object?>
                {
                    ["type"] = "hazard_tick",
                    ["unit_id"] = player.Id,
                    ["damage"] = 2,
                });
                encounter.CombatLog.Add(new Dictionary<string, object?>
                {
                    ["type"] = "reaction",
                    ["unit_id"] = player.Id,
                    ["reaction"] = "dodge",
                    ["success"] = true,
                });
                encounter.CombatLog.Add(new Dictionary<string, object?>
                {
                    ["type"] = "reaction",
                    ["unit_id"] = player.Id,
                    ["reaction"] = "parry",
                    ["success"] = true,
                });
                player.CriticalInjuries.Add(new Dictionary<string, object?>
                {
                    ["description"] = "A cracked rib slows every breath.",
                    ["fatal"] = false,
                    ["location"] = "body",
                });
                encounter.CombatLog.Add(new Dictionary<string, object?>
                {
                    ["type"] = "attack",
                    ["attacker_id"] = foe.Id,
                    ["defender_id"] = player.Id,
                    ["kind"] = "melee",
                    ["hit"] = true,
                    ["damage_dealt"] = 3,
                    ["damage_roll"] = 6,
                    ["defender_wounds"] = Math.Max(0, player.Wounds - 3),
                    ["soak"] = 3,
                    ["armour"] = 2,
                    ["cover_ap"] = 0,
                    ["hit_location"] = "body",
                    ["critical_injuries"] = new List<object?>
                    {
                        new Dictionary<string, object?>
                        {
                            ["description"] = "A cracked rib slows every breath.",
                            ["fatal"] = false,
                        },
                    },
                });

                var blob = TacticalLoop.SerializeEncounter(encounter);
                using var doc = JsonDocument.Parse(blob);
                var restored = TacticalEncounterState.FromJson(doc.RootElement.Clone(),
                    TacticalLoop.LoadTurnOrder(Path.Combine(TestPaths.FindDataDir(), "turn_order.json")),
                    TacticalGrid.LoadTacticalMaps(Path.Combine(TestPaths.FindDataDir(), "tactical_maps.json")));
                AssertNormalizedLog(restored);
                AssertCombatantInjury(restored, player.Id);

                True(shell.SaveGame("midlog"), shell.LastError);
                var loaded = Fresh(saveDir: saveDir);
                True(loaded.LoadGame("midlog"), loaded.LastError);
                True(loaded.Encounter is not null);
                AssertNormalizedLog(loaded.Encounter!);
                AssertCombatantInjury(loaded.Encounter!, player.Id);
                var lines = loaded.Battle().CombatLog;
                True(lines.Any(line => line.Contains("power", StringComparison.OrdinalIgnoreCase) && line.Contains("HIT", StringComparison.Ordinal)),
                    string.Join(" | ", lines));
                True(lines.Any(line => line.Contains("hazard", StringComparison.OrdinalIgnoreCase) && line.Contains("2", StringComparison.Ordinal)),
                    string.Join(" | ", lines));
                True(lines.Any(line => line.Contains("dodge", StringComparison.OrdinalIgnoreCase) && line.Contains("SUCCESS", StringComparison.Ordinal)),
                    string.Join(" | ", lines));
                True(lines.Any(line => line.Contains("parry", StringComparison.OrdinalIgnoreCase) && line.Contains("SUCCESS", StringComparison.Ordinal)),
                    string.Join(" | ", lines));
                True(lines.Any(line => line.Contains("cracked rib", StringComparison.OrdinalIgnoreCase)),
                    string.Join(" | ", lines));
                True(lines.All(line => !line.Contains("FAIL", StringComparison.Ordinal) || !line.Contains("dodge", StringComparison.OrdinalIgnoreCase)),
                    string.Join(" | ", lines));
            }
            finally
            {
                if (Directory.Exists(saveDir)) Directory.Delete(saveDir, true);
            }
        });

        Test("malformed mid-campaign saves fail cleanly and leave live state untouched", () =>
        {
            var saveDir = SaveDir();
            try
            {
                var shell = Fresh(saveDir: saveDir);
                FinishWizard(shell);
                True(shell.SaveGame("emberreach"), shell.LastError);
                var beforeName = shell.Party!.Members[0].Name;
                var beforeScene = shell.CampaignState!.CaseState!.CurrentSceneId;
                var beforeSeals = shell.Party.Seals;
                var beforeFlags = shell.CampaignState.CampaignFlags.ToList();
                var beforeCorruption = shell.CampaignState.CorruptionTotal;
                var beforeSeed = shell.Seed;
                var beforeScreen = shell.Screen;
                var beforeEncounter = shell.Encounter;
                var path = Path.Combine(saveDir, "emberreach.json");
                var original = File.ReadAllText(path);

                void AssertUntouched(string label)
                {
                    Eq(beforeName, shell.Party!.Members[0].Name, label + " party");
                    Eq(beforeScene, shell.CampaignState!.CaseState!.CurrentSceneId, label + " scene");
                    Eq(beforeSeals, shell.Party.Seals, label + " seals");
                    Eq(beforeCorruption, shell.CampaignState.CorruptionTotal, label + " corruption");
                    True(shell.CampaignState.CampaignFlags.SequenceEqual(beforeFlags), label + " flags");
                    Eq(beforeSeed, shell.Seed, label + " seed");
                    Eq(beforeScreen, shell.Screen, label + " screen");
                    True(ReferenceEquals(beforeEncounter, shell.Encounter), label + " encounter");
                    True(!string.IsNullOrEmpty(shell.LastError), label + " error");
                }

                void Tamper(Action<Dictionary<string, object?>> mutate)
                {
                    File.WriteAllText(path, original);
                    var envelope = SaveLoad.ParseObject(original);
                    var payload = (Dictionary<string, object?>)envelope["payload"]!;
                    mutate(payload);
                    envelope["checksum"] = SaveLoad.PayloadChecksum(payload);
                    File.WriteAllText(path, SaveLoad.CanonicalJson(envelope));
                }

                Tamper(payload =>
                {
                    var shellBlob = (Dictionary<string, object?>)payload["shell"]!;
                    shellBlob["seed"] = "not-a-number";
                });
                True(!shell.LoadGame("emberreach"));
                AssertUntouched("seed");

                Tamper(payload =>
                {
                    var shellBlob = (Dictionary<string, object?>)payload["shell"]!;
                    shellBlob["battle_serial"] = "nope";
                });
                True(!shell.LoadGame("emberreach"));
                AssertUntouched("battle_serial");

                Tamper(payload =>
                {
                    var shellBlob = (Dictionary<string, object?>)payload["shell"]!;
                    shellBlob["encounter_json"] = "{}";
                    shellBlob["shell_screen"] = "Battle";
                });
                True(!shell.LoadGame("emberreach"));
                AssertUntouched("encounter_json");

                Tamper(payload =>
                {
                    var campaign = (Dictionary<string, object?>)payload["campaign"]!;
                    campaign["corruption_total"] = "broken";
                });
                True(!shell.LoadGame("emberreach"));
                AssertUntouched("corruption_total");

                Tamper(payload =>
                {
                    var campaign = (Dictionary<string, object?>)payload["campaign"]!;
                    campaign["campaign_flags"] = "not-a-list";
                });
                True(!shell.LoadGame("emberreach"));
                AssertUntouched("campaign_flags");
            }
            finally
            {
                if (Directory.Exists(saveDir)) Directory.Delete(saveDir, true);
            }
        });

        Test("explicit data directory is honored without default lookup", () =>
        {
            var source = TestPaths.FindDataDir();
            var dataCopy = Path.Combine(Path.GetTempPath(), "vesperinquest-data-" + Guid.NewGuid().ToString("N"));
            var outside = Path.Combine(Path.GetTempPath(), "vesperinquest-cwd-" + Guid.NewGuid().ToString("N"));
            CopyDirectory(source, dataCopy);
            Directory.CreateDirectory(outside);
            var combatPath = Path.Combine(dataCopy, "combat.json");
            var combatText = File.ReadAllText(combatPath);
            var rewritten = System.Text.RegularExpressions.Regex.Replace(
                combatText,
                "(\"critical_damage\"\\s*:\\s*\\{\\s*\"max\"\\s*:\\s*)10",
                "${1}11");
            True(rewritten != combatText, "copied combat.json critical_damage.max was not rewritten");
            File.WriteAllText(combatPath, rewritten);
            var previous = Directory.GetCurrentDirectory();
            try
            {
                Directory.SetCurrentDirectory(outside);
                var catalog = Campaign.LoadCampaign(Path.Combine(dataCopy, "campaigns", "emberreach_arc.json"), dataCopy);
                var downtime = Downtime.LoadDowntimeFromDirectory(dataCopy);
                var party = Party.NewParty();
                Party.AddMember(party, PartyMember.FromDict(new Dictionary<string, object?>
                {
                    ["id"] = "vess",
                    ["name"] = "Vess",
                    ["role"] = "acolyte",
                    ["formation_slot"] = "mid",
                    ["active"] = true,
                    ["snapshot"] = new Dictionary<string, object?>
                    {
                        ["name"] = "Vess",
                        ["career_id"] = "case_scribe",
                        ["max_wounds"] = 12,
                        ["wounds"] = 12,
                    },
                }));
                var hub = Downtime.CreateHub(party, campaignId: "emberreach_arc", seed: 7, dataDir: dataCopy);
                var started = Campaign.StartCampaign(catalog, hub, 50, 1, 7, 40, party, "emberreach_arc", dataCopy);
                Eq("emberreach_arc", started.CampaignId);
                Eq(11, TacticalLoop.CombatCatalog(dataCopy).MaxCriticalDamage);
                var cycleHub = Downtime.CreateHub(party, campaignId: "emberreach_arc", seed: 7, data: downtime);
                foreach (var member in cycleHub.ListMembers())
                    Downtime.AssignDowntimeAction(cycleHub, SaveLoad.Str(member, "id"), "recuperate", dataDir: dataCopy);
                var cycle = Downtime.ResolveDowntimeCycle(cycleHub, dataDir: dataCopy);
                True(cycle.ContainsKey("cycle") || cycle.ContainsKey("ok") || cycle.Count > 0, "downtime cycle produced a result");
                Downtime.ListMemberAdvances(cycleHub, "vess", dataDir: dataCopy);

                var saveDir = SaveDir();
                var shell = Fresh(dataCopy, saveDir);
                FinishWizard(shell);
                Eq(ShellScreen.Case, shell.Screen);
                True(shell.Party!.Members.Count >= 1);
                if (Directory.Exists(saveDir)) Directory.Delete(saveDir, true);
            }
            finally
            {
                Directory.SetCurrentDirectory(previous);
                try { Directory.Delete(dataCopy, true); } catch { /* temp */ }
                try { Directory.Delete(outside, true); } catch { /* temp */ }
            }
        });

        Test("save format rejects checksum, range, and slot-name defects", () =>
        {
            var save = JsonDocument.Parse(File.ReadAllText(Path.Combine(TestPaths.FindTestsDir(), "party_save_parity_fixtures.json"))).RootElement;
            var fixture = save.GetProperty("save");
            var envelope = SaveLoad.SerializeSave(
                fixture.GetProperty("campaign_id").GetString()!,
                fixture.GetProperty("slot_name").GetString()!,
                fixture.GetProperty("saved_at_utc").GetString()!,
                (Dictionary<string, object?>)SaveLoad.FromJsonElement(fixture.GetProperty("payload"))!);
            var payload = (Dictionary<string, object?>)envelope["payload"]!;
            var party = (Dictionary<string, object?>)payload["party"]!;
            party["extra_banner"] = "keep-out";
            envelope["checksum"] = SaveLoad.PayloadChecksum(payload);
            var tmp = SaveDir();
            Directory.CreateDirectory(tmp);
            try
            {
                var written = SaveLoad.SaveSlot(tmp, "slot_a", envelope);
                True(written.GetValueOrDefault("ok") is true, Convert.ToString(written.GetValueOrDefault("error")) ?? "save failed");
                var loaded = SaveLoad.LoadSlot(tmp, "slot_a");
                True(loaded.GetValueOrDefault("ok") is true, Convert.ToString(loaded.GetValueOrDefault("error")) ?? "load failed");
                var loadedPayload = (Dictionary<string, object?>)loaded["payload"]!;
                Eq(SaveLoad.PayloadChecksum(loadedPayload), SaveLoad.Str(loaded, "checksum"));
                var disk = SaveLoad.ParseObject(File.ReadAllText(Path.Combine(tmp, "slot_a.json")));
                Eq(SaveLoad.Str(disk, "checksum"), SaveLoad.PayloadChecksum(disk["payload"]!));
            }
            finally
            {
                if (Directory.Exists(tmp)) Directory.Delete(tmp, true);
            }

            var v1 = (Dictionary<string, object?>)SaveLoad.FromJsonElement(save.GetProperty("legacy_v1"))!;
            v1["checksum"] = new string('f', 64);
            ThrowsSave(() => SaveLoad.DeserializeSave(v1), "checksum_mismatch");
            ThrowsSave(() => SaveLoad.MigrateSaveData(v1), "checksum_mismatch");
            v1["migrated_from"] = 1;
            ThrowsSave(() => SaveLoad.DeserializeSave(v1), "checksum_mismatch");
            ThrowsSave(() => SaveLoad.MigrateSaveData(v1), "checksum_mismatch");

            ThrowsSave(() => SaveLoad.ToInt32(true, "seed"), "invalid_save");
            ThrowsSave(() => SaveLoad.ToInt32("7", "seed"), "invalid_save");

            var oversized = SaveLoad.SerializeSave(
                fixture.GetProperty("campaign_id").GetString()!,
                fixture.GetProperty("slot_name").GetString()!,
                fixture.GetProperty("saved_at_utc").GetString()!,
                (Dictionary<string, object?>)SaveLoad.FromJsonElement(fixture.GetProperty("payload"))!);
            var oversizedPayload = (Dictionary<string, object?>)oversized["payload"]!;
            var oversizedParty = (Dictionary<string, object?>)oversizedPayload["party"]!;
            oversizedParty["seals"] = 4294967301L;
            oversized["checksum"] = SaveLoad.PayloadChecksum(oversizedPayload);
            ThrowsSave(() => SaveLoad.DeserializeSave(oversized), "invalid_save");
            try
            {
                var wrapped = RetinueParty.FromDict(oversizedParty);
                True(wrapped.Seals != 5, "oversized seals wrapped to 5");
            }
            catch (SaveLoadException)
            {
                // FromDict now rejects the wraparound value.
            }

            ThrowsSave(() => SaveLoad.ValidateSlotName("slot1\n"), "invalid_slot");
            var slotDir = SaveDir();
            Directory.CreateDirectory(slotDir);
            try
            {
                var badSlot = SaveLoad.SaveSlot(slotDir, "slot1\n", envelope);
                True(badSlot.GetValueOrDefault("ok") is not true);
            }
            finally
            {
                if (Directory.Exists(slotDir)) Directory.Delete(slotDir, true);
            }
        });

        Test("QA hardening rejects migrated_from bypass, oversized combat ints, and coerced fields", () =>
        {
            var saveDir = SaveDir();
            try
            {
                var shell = Fresh(saveDir: saveDir);
                FinishWizard(shell);
                True(shell.SaveGame("emberreach"), shell.LastError);
                var beforeSeed = shell.Seed;
                var beforeScreen = shell.Screen;
                var beforeScene = shell.CampaignState!.CaseState!.CurrentSceneId;
                var path = Path.Combine(saveDir, "emberreach.json");
                var original = File.ReadAllText(path);

                void Tamper(Action<Dictionary<string, object?>> mutate)
                {
                    File.WriteAllText(path, original);
                    var envelope = SaveLoad.ParseObject(original);
                    var payload = (Dictionary<string, object?>)envelope["payload"]!;
                    mutate(payload);
                    envelope["checksum"] = SaveLoad.PayloadChecksum(payload);
                    File.WriteAllText(path, SaveLoad.CanonicalJson(envelope));
                }

                Tamper(payload =>
                {
                    var shellBlob = (Dictionary<string, object?>)payload["shell"]!;
                    shellBlob["seed"] = true;
                });
                True(!shell.LoadGame("emberreach"));
                Eq(beforeSeed, shell.Seed);
                Eq(beforeScreen, shell.Screen);
                Eq(beforeScene, shell.CampaignState!.CaseState!.CurrentSceneId);

                Tamper(payload =>
                {
                    var shellBlob = (Dictionary<string, object?>)payload["shell"]!;
                    shellBlob["seed"] = "7";
                });
                True(!shell.LoadGame("emberreach"));
                Eq(beforeSeed, shell.Seed);
                Eq(beforeScreen, shell.Screen);

                Tamper(payload =>
                {
                    var campaign = (Dictionary<string, object?>)payload["campaign"]!;
                    campaign["current_case_id"] = new Dictionary<string, object?>();
                });
                True(!shell.LoadGame("emberreach"));
                Eq(beforeScreen, shell.Screen);
                Eq(beforeScene, shell.CampaignState!.CaseState!.CurrentSceneId);
                True(shell.CampaignState.CaseState is not null, "case state dropped after bad current_case_id");

                shell.QuickSkirmish();
                True(shell.Encounter is not null, shell.LastError);
                True(shell.SaveGame("midlog"), shell.LastError);
                var midPath = Path.Combine(saveDir, "midlog.json");
                var midOriginal = File.ReadAllText(midPath);
                var battleShell = Fresh(saveDir: saveDir);
                True(battleShell.LoadGame("midlog"), battleShell.LastError);
                var beforeBattleSeed = battleShell.Seed;
                var beforeBattleScreen = battleShell.Screen;
                var beforeRound = battleShell.Encounter!.RoundNumber;

                void TamperEncounter(Action<Dictionary<string, object?>> mutateEncounter)
                {
                    File.WriteAllText(midPath, midOriginal);
                    var envelope = SaveLoad.ParseObject(midOriginal);
                    var payload = (Dictionary<string, object?>)envelope["payload"]!;
                    var shellBlob = (Dictionary<string, object?>)payload["shell"]!;
                    var encounter = SaveLoad.ParseObject(SaveLoad.Str(shellBlob, "encounter_json"));
                    mutateEncounter(encounter);
                    shellBlob["encounter_json"] = SaveLoad.CanonicalJson(encounter);
                    envelope["checksum"] = SaveLoad.PayloadChecksum(payload);
                    File.WriteAllText(midPath, SaveLoad.CanonicalJson(envelope));
                }

                TamperEncounter(encounter =>
                {
                    var log = encounter["combat_log"] as List<object?> ?? [];
                    log.Add(new Dictionary<string, object?>
                    {
                        ["type"] = "hazard_tick",
                        ["unit_id"] = battleShell.Encounter!.Combatants.Keys.First(),
                        ["damage"] = 4294967301L,
                    });
                    encounter["combat_log"] = log;
                });
                True(!battleShell.LoadGame("midlog"));
                Eq(beforeBattleSeed, battleShell.Seed);
                Eq(beforeBattleScreen, battleShell.Screen);
                Eq(beforeRound, battleShell.Encounter!.RoundNumber);
                _ = battleShell.Battle();

                TamperEncounter(encounter =>
                {
                    var log = encounter["combat_log"] as List<object?> ?? [];
                    log.Add(new Dictionary<string, object?>
                    {
                        ["type"] = "power",
                        ["unit_id"] = battleShell.Encounter!.Combatants.Keys.First(),
                        ["target_id"] = battleShell.Encounter.Combatants.Keys.Last(),
                        ["hit"] = true,
                        ["damage_dealt"] = 4294967301L,
                    });
                    encounter["combat_log"] = log;
                });
                True(!battleShell.LoadGame("midlog"));
                Eq(beforeRound, battleShell.Encounter!.RoundNumber);
                _ = battleShell.Battle();

                TamperEncounter(encounter => encounter["rng_state"] = 4294967296L);
                True(!battleShell.LoadGame("midlog"));
                Eq(beforeRound, battleShell.Encounter!.RoundNumber);

                TamperEncounter(encounter => encounter["rng_state"] = -1L);
                True(!battleShell.LoadGame("midlog"));
                Eq(beforeRound, battleShell.Encounter!.RoundNumber);
            }
            finally
            {
                if (Directory.Exists(saveDir)) Directory.Delete(saveDir, true);
            }
        });

        Test("unknown current_case_id fails load and leaves live state untouched", () =>
        {
            var saveDir = SaveDir();
            try
            {
                var shell = Fresh(saveDir: saveDir);
                FinishWizard(shell);
                True(shell.SaveGame("emberreach"), shell.LastError);
                var beforeName = shell.Party!.Members[0].Name;
                var beforeCase = shell.CampaignState!.CurrentCaseId;
                var beforeScene = shell.CampaignState.CaseState!.CurrentSceneId;
                var beforeSeed = shell.Seed;
                var beforeScreen = shell.Screen;
                True(!string.IsNullOrEmpty(beforeCase), "fixture save has no active case");
                var path = Path.Combine(saveDir, "emberreach.json");
                var envelope = SaveLoad.ParseObject(File.ReadAllText(path));
                var payload = (Dictionary<string, object?>)envelope["payload"]!;
                var campaign = (Dictionary<string, object?>)payload["campaign"]!;
                campaign["current_case_id"] = "x";
                envelope["checksum"] = SaveLoad.PayloadChecksum(payload);
                File.WriteAllText(path, SaveLoad.CanonicalJson(envelope));

                var loadedOk = true;
                try { loadedOk = shell.LoadGame("emberreach"); }
                catch (Exception ex) { throw new InvalidOperationException("LoadGame threw " + ex.GetType().Name); }
                True(!loadedOk, "unknown current_case_id was accepted");
                True(shell.LastError.Contains("unknown case id", StringComparison.Ordinal), "error: " + shell.LastError);
                Eq(beforeName, shell.Party!.Members[0].Name, "party");
                Eq(beforeCase, shell.CampaignState!.CurrentCaseId, "current case");
                Eq(beforeScene, shell.CampaignState.CaseState!.CurrentSceneId, "scene");
                Eq(beforeSeed, shell.Seed, "seed");
                Eq(beforeScreen, shell.Screen, "screen");
                _ = shell.Case();
            }
            finally
            {
                if (Directory.Exists(saveDir)) Directory.Delete(saveDir, true);
            }
        });

        Test("stored v1 save without a checksum is rejected", () =>
        {
            var fixtures = JsonDocument.Parse(File.ReadAllText(Path.Combine(TestPaths.FindTestsDir(), "party_save_parity_fixtures.json"))).RootElement;
            var v1 = (Dictionary<string, object?>)SaveLoad.FromJsonElement(fixtures.GetProperty("legacy_v1"))!;
            True(v1.Remove("checksum"), "legacy_v1 fixture has no checksum");
            ThrowsSave(() => SaveLoad.DeserializeSave(v1), "missing_field");
            ThrowsSave(() => SaveLoad.MigrateSaveData(v1), "missing_field");
            v1["checksum"] = "";
            ThrowsSave(() => SaveLoad.DeserializeSave(v1), "missing_field");
            v1["checksum"] = null;
            ThrowsSave(() => SaveLoad.DeserializeSave(v1), "missing_field");
            v1["migrated_from"] = 0;
            ThrowsSave(() => SaveLoad.DeserializeSave(v1), "missing_field");

            var validV1 = SaveLoad.DeserializeSave(Obj(fixtures.GetProperty("legacy_v1")));
            Eq(2, SaveLoad.Int(validV1, "schema_version"), "checksummed v1");
            var v0 = SaveLoad.DeserializeSave(Obj(fixtures.GetProperty("legacy_v0")));
            Eq(2, SaveLoad.Int(v0, "schema_version"), "migrated v0");
        });

        return tests;
    }

    static Dictionary<string, object?> Obj(JsonElement element) =>
        (Dictionary<string, object?>)SaveLoad.FromJsonElement(element)!;

    static void AssertCombatantInjury(TacticalEncounterState encounter, string unitId)
    {
        True(encounter.Combatants.TryGetValue(unitId, out var combatant), "missing combatant " + unitId);
        True(combatant!.CriticalInjuries.Count >= 1, "combatant critical injuries dropped");
        Eq("A cracked rib slows every breath.", SaveLoad.Str(combatant.CriticalInjuries[0], "description"));
        foreach (var pair in combatant.CriticalInjuries[0])
            AssertNormalizedValue(pair.Value, pair.Key);
    }

    static void AssertNormalizedLog(TacticalEncounterState encounter)
    {
        True(encounter.CombatLog.Count > 0);
        foreach (var entry in encounter.CombatLog)
        {
            foreach (var pair in entry)
                AssertNormalizedValue(pair.Value, pair.Key);
        }
        var power = encounter.CombatLog.Last(entry => SaveLoad.Str(entry, "type") == "power");
        True(power["damage_dealt"] is int or long, "power damage_dealt type " + power["damage_dealt"]?.GetType().Name);
        True(power["hit"] is true, "power hit");
        var hazard = encounter.CombatLog.Last(entry => SaveLoad.Str(entry, "type") == "hazard_tick");
        True(hazard["damage"] is int or long, "hazard damage type " + hazard["damage"]?.GetType().Name);
        var dodge = encounter.CombatLog.Last(entry => SaveLoad.Str(entry, "type") == "reaction" && SaveLoad.Str(entry, "reaction") == "dodge");
        True(dodge["success"] is true, "dodge success");
        var parry = encounter.CombatLog.Last(entry => SaveLoad.Str(entry, "type") == "reaction" && SaveLoad.Str(entry, "reaction") == "parry");
        True(parry["success"] is true, "parry success");
        var attack = encounter.CombatLog.Last(entry => SaveLoad.Str(entry, "type") == "attack" && entry.ContainsKey("critical_injuries"));
        True(attack["critical_injuries"] is List<object?>, "critical_injuries type");
        var injuries = (List<object?>)attack["critical_injuries"]!;
        True(injuries[0] is Dictionary<string, object?>, "critical injury row type");
        Eq("A cracked rib slows every breath.", SaveLoad.Str((Dictionary<string, object?>)injuries[0]!, "description"));
    }

    static void AssertNormalizedValue(object? value, string key)
    {
        if (value is null or string or bool or int or long) return;
        if (value is Dictionary<string, object?> dict)
        {
            foreach (var pair in dict) AssertNormalizedValue(pair.Value, pair.Key);
            return;
        }
        if (value is List<object?> list)
        {
            foreach (var item in list) AssertNormalizedValue(item, key);
            return;
        }
        throw new InvalidOperationException($"combat log field {key} retained {value.GetType().Name}");
    }

    static void CopyDirectory(string source, string dest)
    {
        Directory.CreateDirectory(dest);
        foreach (var dir in Directory.GetDirectories(source, "*", SearchOption.AllDirectories))
            Directory.CreateDirectory(dir.Replace(source, dest));
        foreach (var file in Directory.GetFiles(source, "*", SearchOption.AllDirectories))
            File.Copy(file, file.Replace(source, dest), overwrite: true);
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

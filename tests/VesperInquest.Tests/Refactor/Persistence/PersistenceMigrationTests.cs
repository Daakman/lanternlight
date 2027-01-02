using VesperInquest.Core;

static class PersistenceMigrationTests
{
    public static List<(string Name, Action Body)> RunAll()
    {
        var tests = new List<(string, Action)>();
        void Test(string name, Action body) => tests.Add((name, body));

        Dictionary<string, object?> V0Character() => new()
        {
            ["name"] = "Acolyte Vale",
            ["homeworld_id"] = "feral_world",
            ["career_id"] = "case_scribe",
            ["characteristics"] = new Dictionary<string, object?>
            {
                ["ws"] = 30, ["bs"] = 31, ["str"] = 32, ["tgh"] = 33, ["agil"] = 34,
                ["int"] = 35, ["per"] = 36, ["wp"] = 37, ["fel"] = 38,
            },
            ["max_wounds"] = 10,
            ["wounds"] = 9,
            ["career_rank"] = 1,
            ["insanity"] = 4,
            ["influence"] = 41,
            ["fate_max"] = 3,
            ["fate_current"] = 1,
        };

        Test("Persistence-INV-12 v0 hop skips checksum and fills INV-18 defaults", () =>
        {
            var v0 = new Dictionary<string, object?>
            {
                ["characters"] = new List<object?> { V0Character() },
            };
            var migrated = SaveLoad.MigrateSaveData(v0);
            PersistenceTestSupport.Eq(2, SaveLoad.Int(migrated, "schema_version"));
            PersistenceTestSupport.Eq("legacy", SaveLoad.Str(migrated, "campaign_id"));
            PersistenceTestSupport.Eq("legacy", SaveLoad.Str(migrated, "slot_name"));
            PersistenceTestSupport.Eq("1970-01-01T00:00:00Z", SaveLoad.Str(migrated, "saved_at_utc"));
            PersistenceTestSupport.Eq(0, SaveLoad.Int(migrated, "migrated_from"));
            var loaded = SaveLoad.DeserializeSave(v0);
            var party = (RetinueParty)loaded["party"]!;
            PersistenceTestSupport.Eq("acolyte_vale", party.Members[0].Id);
            PersistenceTestSupport.Eq("acolyte", party.Members[0].Role);
            PersistenceTestSupport.Eq("mid", party.Members[0].FormationSlot);
            PersistenceTestSupport.True(party.Members[0].Active);
            PersistenceTestSupport.Eq("bracken_world", party.Members[0].Snapshot.HomeworldId);
            PersistenceTestSupport.Eq(30, party.Members[0].Snapshot.Characteristics["mel"]);
            PersistenceTestSupport.Eq(31, party.Members[0].Snapshot.Characteristics["mrk"]);
            PersistenceTestSupport.Eq(38, party.Members[0].Snapshot.Characteristics["prs"]);
            PersistenceTestSupport.Eq(4, party.Members[0].Snapshot.Fracture);
            PersistenceTestSupport.Eq(41, party.Members[0].Snapshot.Sway);
        });

        Test("Persistence-INV-12 v0 characters search order and empty slug member_N", () =>
        {
            var payloadParty = new Dictionary<string, object?>
            {
                ["payload"] = new Dictionary<string, object?>
                {
                    ["characters"] = new List<object?>
                    {
                        new Dictionary<string, object?> { ["name"] = "!!!", ["max_wounds"] = 8, ["wounds"] = 8, ["career_rank"] = 1 },
                    },
                },
            };
            var loaded = SaveLoad.DeserializeSave(payloadParty);
            var party = (RetinueParty)loaded["party"]!;
            PersistenceTestSupport.Eq("member_1", party.Members[0].Id);

            var topPartyWins = new Dictionary<string, object?>
            {
                ["party"] = new List<object?> { V0Character() },
                ["characters"] = new List<object?>
                {
                    new Dictionary<string, object?> { ["name"] = "Other", ["max_wounds"] = 8, ["wounds"] = 8, ["career_rank"] = 1 },
                },
            };
            var ordered = (RetinueParty)SaveLoad.DeserializeSave(topPartyWins)["party"]!;
            PersistenceTestSupport.Eq("Other", ordered.Members[0].Name);
        });

        Test("Persistence-INV-12 stored v1 requires matching checksum before rename", () =>
        {
            var payload = new Dictionary<string, object?>
            {
                ["party"] = PersistenceTestSupport.ValidParty(),
                ["investigation_state"] = SaveLoad.DefaultInvestigationState(),
                ["world_flags"] = new List<object?>(),
                ["encounter_log"] = new List<object?>(),
            };
            var v1 = new Dictionary<string, object?>
            {
                ["schema_version"] = 1,
                ["campaign_id"] = "emberreach_arc",
                ["slot_name"] = "v1slot",
                ["saved_at_utc"] = PersistenceTestSupport.Stamp,
                ["payload"] = payload,
            };
            PersistenceTestSupport.ThrowsCode(() => SaveLoad.MigrateSaveData(v1), "missing_field",
                "missing required field checksum");
            v1["checksum"] = "";
            PersistenceTestSupport.ThrowsCode(() => SaveLoad.MigrateSaveData(v1), "missing_field",
                "missing required field checksum");
            v1["checksum"] = new string('a', 64);
            PersistenceTestSupport.ThrowsCode(() => SaveLoad.MigrateSaveData(v1), "checksum_mismatch",
                "save checksum does not match payload");
            v1["checksum"] = SaveLoad.PayloadChecksum(payload);
            var migrated = SaveLoad.MigrateSaveData(v1);
            PersistenceTestSupport.Eq(2, SaveLoad.Int(migrated, "schema_version"));
        });

        Test("Persistence-INV-12 stored migrated_from on v1 cannot skip checksum", () =>
        {
            var payload = new Dictionary<string, object?>
            {
                ["party"] = PersistenceTestSupport.ValidParty(),
                ["investigation_state"] = SaveLoad.DefaultInvestigationState(),
                ["world_flags"] = new List<object?>(),
                ["encounter_log"] = new List<object?>(),
            };
            var v1 = new Dictionary<string, object?>
            {
                ["schema_version"] = 1,
                ["campaign_id"] = "emberreach_arc",
                ["slot_name"] = "v1slot",
                ["saved_at_utc"] = PersistenceTestSupport.Stamp,
                ["payload"] = payload,
                ["migrated_from"] = 0,
                ["checksum"] = new string('b', 64),
            };
            PersistenceTestSupport.ThrowsCode(() => SaveLoad.DeserializeSave(v1), "checksum_mismatch",
                "save checksum does not match payload");
        });

        Test("Persistence-INV-13 v2 checksum is verified before rename", () =>
        {
            var snapshot = PersistenceTestSupport.ValidSnapshot();
            snapshot.Remove("sparks_max");
            snapshot.Remove("sparks_current");
            snapshot["fate_max"] = 3;
            snapshot["fate_current"] = 2;
            var party = PersistenceTestSupport.ValidParty();
            PersistenceTestSupport.SnapshotOf(party).Clear();
            foreach (var pair in snapshot) PersistenceTestSupport.SnapshotOf(party)[pair.Key] = pair.Value;
            var envelope = PersistenceTestSupport.ValidEnvelope(party);
            envelope["checksum"] = new string('c', 64);
            PersistenceTestSupport.ThrowsCode(() => SaveLoad.DeserializeSave(envelope), "checksum_mismatch");
            envelope["checksum"] = SaveLoad.PayloadChecksum(envelope["payload"]!);
            var loaded = SaveLoad.DeserializeSave(envelope);
            var hydrated = (RetinueParty)loaded["party"]!;
            PersistenceTestSupport.Eq(3, hydrated.Members[0].Snapshot.SparksMax);
            PersistenceTestSupport.Eq(2, hydrated.Members[0].Snapshot.SparksCurrent);
        });

        Test("Persistence-INV-17 v1 stash lift and payload campaign/shell win", () =>
        {
            var campaignStash = new Dictionary<string, object?>
            {
                ["campaign_id"] = "emberreach_arc",
                ["phase"] = "case",
            };
            var shellStash = new Dictionary<string, object?>
            {
                ["shell_screen"] = "Case",
                ["seed"] = 42,
            };
            var leftover = new Dictionary<string, object?> { ["note"] = "keep" };
            var payload = new Dictionary<string, object?>
            {
                ["party"] = PersistenceTestSupport.ValidParty(),
                ["investigation_state"] = SaveLoad.DefaultInvestigationState(),
                ["world_flags"] = new List<object?>(),
                ["encounter_log"] = new List<object?> { campaignStash, shellStash, leftover },
            };
            var v1 = new Dictionary<string, object?>
            {
                ["schema_version"] = 1,
                ["campaign_id"] = "emberreach_arc",
                ["slot_name"] = "stash",
                ["saved_at_utc"] = PersistenceTestSupport.Stamp,
                ["checksum"] = SaveLoad.PayloadChecksum(payload),
                ["payload"] = payload,
            };
            var migrated = SaveLoad.MigrateSaveData(v1);
            var migratedPayload = (Dictionary<string, object?>)migrated["payload"]!;
            PersistenceTestSupport.Eq("emberreach_arc",
                SaveLoad.Str((Dictionary<string, object?>)migratedPayload["campaign"]!, "campaign_id"));
            PersistenceTestSupport.Eq("Case",
                SaveLoad.Str((Dictionary<string, object?>)migratedPayload["shell"]!, "shell_screen"));
            var remaining = (List<object?>)migratedPayload["encounter_log"]!;
            PersistenceTestSupport.Eq(1, remaining.Count);
            PersistenceTestSupport.Eq("keep", SaveLoad.Str((Dictionary<string, object?>)remaining[0]!, "note"));

            payload["campaign"] = new Dictionary<string, object?> { ["campaign_id"] = "payload_wins" };
            payload["shell"] = new Dictionary<string, object?> { ["shell_screen"] = "Hub" };
            v1["checksum"] = SaveLoad.PayloadChecksum(payload);
            var won = (Dictionary<string, object?>)SaveLoad.MigrateSaveData(v1)["payload"]!;
            PersistenceTestSupport.Eq("payload_wins",
                SaveLoad.Str((Dictionary<string, object?>)won["campaign"]!, "campaign_id"));
            PersistenceTestSupport.Eq("Hub",
                SaveLoad.Str((Dictionary<string, object?>)won["shell"]!, "shell_screen"));
        });

        Test("Persistence-INV-18 v2 missing envelope defaults", () =>
        {
            var envelope = PersistenceTestSupport.ValidEnvelope();
            envelope["campaign_id"] = "";
            envelope["slot_name"] = "";
            envelope["saved_at_utc"] = "";
            var payload = (Dictionary<string, object?>)envelope["payload"]!;
            payload["campaign_id"] = "from_payload";
            envelope["checksum"] = SaveLoad.PayloadChecksum(payload);
            var migrated = SaveLoad.MigrateSaveData(envelope);
            PersistenceTestSupport.Eq(2, SaveLoad.Int(migrated, "schema_version"));
            var loaded = SaveLoad.DeserializeSave(envelope);
            PersistenceTestSupport.Eq("", SaveLoad.Str(loaded, "campaign_id"));
        });

        Test("Persistence-schema 3 rejected and v2 MigrateSaveData returns a shallow copy without checksum", () =>
        {
            PersistenceTestSupport.ThrowsCode(
                () => SaveLoad.MigrateSaveData(new Dictionary<string, object?> { ["schema_version"] = 3 }),
                "unsupported_schema", "schema version 3 is newer than 2");
            var envelope = PersistenceTestSupport.ValidEnvelope();
            envelope["checksum"] = "not-checked-here";
            var copy = SaveLoad.MigrateSaveData(envelope);
            PersistenceTestSupport.Eq("not-checked-here", SaveLoad.Str(copy, "checksum"));
            PersistenceTestSupport.True(!ReferenceEquals(copy, envelope));
        });

        Test("Persistence-INV-38 prior_v1_gameshell_save.json loads schema 1 stash and legacy keys", () =>
        {
            var fixture = Path.Combine(TestPaths.FindTestsDir(), "prior_v1_gameshell_save.json");
            var text = File.ReadAllText(fixture);
            var parsed = SaveLoad.ParseObject(text);
            PersistenceTestSupport.Eq(1, SaveLoad.Int(parsed, "schema_version"));
            var loaded = SaveLoad.DeserializeSave(text);
            PersistenceTestSupport.Eq(2, SaveLoad.Int(loaded, "schema_version"));
            var party = (RetinueParty)loaded["party"]!;
            PersistenceTestSupport.Eq("acolyte_vale_1", party.LeaderId);
            PersistenceTestSupport.Eq(2, party.Members.Count);
            PersistenceTestSupport.Eq(24, party.Members[0].Snapshot.Characteristics["mel"]);
            PersistenceTestSupport.Eq(29, party.Members[0].Snapshot.Characteristics["mrk"]);
            PersistenceTestSupport.Eq(32, party.Members[0].Snapshot.Characteristics["prs"]);
            PersistenceTestSupport.Eq(2, party.Members[0].Snapshot.SparksMax);
            PersistenceTestSupport.Eq(0, party.Members[0].Snapshot.Fracture);
            PersistenceTestSupport.Eq(25, party.Members[0].Snapshot.Sway);
            var payload = (Dictionary<string, object?>)loaded["payload"]!;
            var campaign = (Dictionary<string, object?>)payload["campaign"]!;
            var shell = (Dictionary<string, object?>)payload["shell"]!;
            PersistenceTestSupport.Eq("emberreach_arc", SaveLoad.Str(campaign, "campaign_id"));
            PersistenceTestSupport.Eq("Case", SaveLoad.Str(shell, "shell_screen"));
            PersistenceTestSupport.Eq(3, SaveLoad.Int(shell, "rng_calls"));
            PersistenceTestSupport.Eq(0, ((List<object?>)payload["encounter_log"]!).Count);

            var dir = PersistenceTestSupport.TempDir("priorv1");
            try
            {
                Directory.CreateDirectory(dir);
                File.Copy(fixture, Path.Combine(dir, "prior_v1.json"));
                var shellHost = PersistenceTestSupport.Fresh(dir);
                PersistenceTestSupport.True(shellHost.LoadGame("prior_v1"), shellHost.LastError);
                PersistenceTestSupport.Eq(ShellScreen.Case, shellHost.Screen);
                PersistenceTestSupport.Eq("ash_ledger", shellHost.CampaignState!.CurrentCaseId);
                PersistenceTestSupport.Eq("Loaded slot prior_v1.", shellHost.LastMessage);
            }
            finally { PersistenceTestSupport.Cleanup(dir); }
        });

        Test("Persistence-v0 seals from currency then seals then payload seals then 0", () =>
        {
            Dictionary<string, object?> Base() => new()
            {
                ["characters"] = new List<object?> { V0Character() },
            };
            var currency = Base();
            currency["currency"] = 7;
            currency["seals"] = 3;
            PersistenceTestSupport.Eq(7, ((RetinueParty)SaveLoad.DeserializeSave(currency)["party"]!).Seals);
            var seals = Base();
            seals["seals"] = 3;
            PersistenceTestSupport.Eq(3, ((RetinueParty)SaveLoad.DeserializeSave(seals)["party"]!).Seals);
            var none = Base();
            PersistenceTestSupport.Eq(0, ((RetinueParty)SaveLoad.DeserializeSave(none)["party"]!).Seals);
        });

        return tests;
    }
}

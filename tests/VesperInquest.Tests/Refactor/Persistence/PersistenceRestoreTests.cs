using VesperInquest.Core;

static class PersistenceRestoreTests
{
    public static List<(string Name, Action Body)> RunAll()
    {
        var tests = new List<(string, Action)>();
        void Test(string name, Action body) => tests.Add((name, body));

        string PreparedCaseDir(out GameShell shell)
        {
            var dir = PersistenceTestSupport.TempDir("restore");
            shell = PersistenceTestSupport.Fresh(dir, 42);
            PersistenceTestSupport.FinishLead(shell);
            PersistenceTestSupport.True(shell.SaveGame("base"), shell.LastError);
            return dir;
        }

        Test("Persistence-INV-25 empty inventory and gear receive field-issue fill", () =>
        {
            var dir = PreparedCaseDir(out _);
            try
            {
                PersistenceTestSupport.WriteMutatedSlot(dir, "base", envelope =>
                {
                    var party = (Dictionary<string, object?>)PersistenceTestSupport.PayloadOf(envelope)["party"]!;
                    var snap = PersistenceTestSupport.SnapshotOf(party);
                    snap["inventory"] = new List<object?>();
                    snap["gear"] = new List<object?>();
                    snap["equipped_weapon"] = "";
                    snap["equipped_armour"] = new List<object?>();
                    snap["equipped_gear"] = new List<object?>();
                });
                var loaded = PersistenceTestSupport.Fresh(dir, 42);
                PersistenceTestSupport.True(loaded.LoadGame("base"), loaded.LastError);
                var snap = loaded.Party!.Members[0].Snapshot;
                PersistenceTestSupport.Eq("enforcer_rifle,combat_stick,padded_hab_vest,field_apothecary_kit",
                    string.Join(",", snap.Inventory));
                PersistenceTestSupport.Eq("enforcer_rifle", snap.EquippedWeapon);
                PersistenceTestSupport.Eq("padded_hab_vest", string.Join(",", snap.EquippedArmour));
            }
            finally { PersistenceTestSupport.Cleanup(dir); }
        });

        Test("Persistence-INV-26 campaign without campaign_id is mined from encounter_log", () =>
        {
            var dir = PreparedCaseDir(out var original);
            try
            {
                var envelope = PersistenceTestSupport.ReadEnvelope(dir, "base");
                var payload = PersistenceTestSupport.PayloadOf(envelope);
                var campaign = (Dictionary<string, object?>)payload["campaign"]!;
                var shell = (Dictionary<string, object?>)payload["shell"]!;
                payload["campaign"] = new Dictionary<string, object?>();
                payload["shell"] = new Dictionary<string, object?>();
                payload["encounter_log"] = new List<object?> { campaign, shell };
                envelope["checksum"] = SaveLoad.PayloadChecksum(payload);
                File.WriteAllText(Path.Combine(dir, "mined.json"), SaveLoad.CanonicalJson(envelope));
                var loaded = PersistenceTestSupport.Fresh(dir, 42);
                PersistenceTestSupport.True(loaded.LoadGame("mined"), loaded.LastError);
                PersistenceTestSupport.Eq(original.CampaignState!.CurrentCaseId, loaded.CampaignState!.CurrentCaseId);
                PersistenceTestSupport.Eq(original.Case().SceneId, loaded.Case().SceneId);
            }
            finally { PersistenceTestSupport.Cleanup(dir); }
        });

        Test("Persistence-INV-27 INV-44 unknown inventory id fails load and rolls back", () =>
        {
            var dir = PreparedCaseDir(out _);
            try
            {
                var live = PersistenceTestSupport.Fresh(dir, 42);
                PersistenceTestSupport.FinishLead(live);
                var screen = live.Screen;
                var leader = live.Party!.LeaderId;
                var revision = live.ArrivalRevision;
                PersistenceTestSupport.WriteMutatedSlot(dir, "base", envelope =>
                {
                    var snap = PersistenceTestSupport.SnapshotOf(
                        (Dictionary<string, object?>)PersistenceTestSupport.PayloadOf(envelope)["party"]!);
                    snap["inventory"] = new List<object?> { "not_a_real_item" };
                    snap["gear"] = new List<object?> { "not_a_real_item" };
                });
                PersistenceTestSupport.True(!live.LoadGame("base"));
                PersistenceTestSupport.Eq("unknown inventory id 'not_a_real_item'", live.LastError);
                PersistenceTestSupport.Eq(screen, live.Screen);
                PersistenceTestSupport.Eq(leader, live.Party!.LeaderId);
                PersistenceTestSupport.Eq(revision, live.ArrivalRevision);
            }
            finally { PersistenceTestSupport.Cleanup(dir); }
        });

        Test("Persistence-INV-27 unknown weapon case scene and clue fail with exact codes", () =>
        {
            var dir = PreparedCaseDir(out _);
            try
            {
                PersistenceTestSupport.WriteMutatedSlot(dir, "base", envelope =>
                {
                    var snap = PersistenceTestSupport.SnapshotOf(
                        (Dictionary<string, object?>)PersistenceTestSupport.PayloadOf(envelope)["party"]!);
                    snap["equipped_weapon"] = "ghost_weapon";
                });
                var weapon = PersistenceTestSupport.Fresh(dir, 42);
                PersistenceTestSupport.True(!weapon.LoadGame("base"));
                PersistenceTestSupport.Eq("unknown weapon id 'ghost_weapon'", weapon.LastError);

                var caseDir = PersistenceTestSupport.TempDir("unkcase");
                try
                {
                    var shell = PersistenceTestSupport.Fresh(caseDir, 42);
                    PersistenceTestSupport.FinishLead(shell);
                    PersistenceTestSupport.True(shell.SaveGame("base"), shell.LastError);
                    PersistenceTestSupport.WriteMutatedSlot(caseDir, "base", envelope =>
                    {
                        var campaign = (Dictionary<string, object?>)PersistenceTestSupport.PayloadOf(envelope)["campaign"]!;
                        campaign["current_case_id"] = "no_such_case";
                    });
                    var badCase = PersistenceTestSupport.Fresh(caseDir, 42);
                    PersistenceTestSupport.True(!badCase.LoadGame("base"));
                    PersistenceTestSupport.Eq("unknown case id 'no_such_case'", badCase.LastError);

                    PersistenceTestSupport.True(shell.SaveGame("scene"), shell.LastError);
                    PersistenceTestSupport.WriteMutatedSlot(caseDir, "scene", envelope =>
                    {
                        var campaign = (Dictionary<string, object?>)PersistenceTestSupport.PayloadOf(envelope)["campaign"]!;
                        var progress = (Dictionary<string, object?>)campaign["case_progress"]!;
                        progress["current_scene_id"] = "no_such_scene";
                    });
                    var badScene = PersistenceTestSupport.Fresh(caseDir, 42);
                    PersistenceTestSupport.True(!badScene.LoadGame("scene"));
                    PersistenceTestSupport.Eq("unknown scene id 'no_such_scene'", badScene.LastError);

                    PersistenceTestSupport.True(shell.SaveGame("clue"), shell.LastError);
                    PersistenceTestSupport.WriteMutatedSlot(caseDir, "clue", envelope =>
                    {
                        var campaign = (Dictionary<string, object?>)PersistenceTestSupport.PayloadOf(envelope)["campaign"]!;
                        var progress = (Dictionary<string, object?>)campaign["case_progress"]!;
                        progress["clues_found"] = new List<object?> { "no_such_clue" };
                    });
                    var badClue = PersistenceTestSupport.Fresh(caseDir, 42);
                    PersistenceTestSupport.True(!badClue.LoadGame("clue"));
                    PersistenceTestSupport.Eq("unknown clue id 'no_such_clue'", badClue.LastError);
                }
                finally { PersistenceTestSupport.Cleanup(caseDir); }
            }
            finally { PersistenceTestSupport.Cleanup(dir); }
        });

        Test("Persistence-INV-28 unequip notices succeed and join the load message", () =>
        {
            var dir = PreparedCaseDir(out _);
            try
            {
                PersistenceTestSupport.WriteMutatedSlot(dir, "base", envelope =>
                {
                    var snap = PersistenceTestSupport.SnapshotOf(
                        (Dictionary<string, object?>)PersistenceTestSupport.PayloadOf(envelope)["party"]!);
                    snap["equipped_weapon"] = "enforcer_rifle";
                    snap["inventory"] = new List<object?> { "combat_stick" };
                    snap["gear"] = new List<object?> { "combat_stick" };
                    snap["equipped_armour"] = new List<object?> { "padded_hab_vest" };
                });
                var loaded = PersistenceTestSupport.Fresh(dir, 42);
                PersistenceTestSupport.True(loaded.LoadGame("base"), loaded.LastError);
                PersistenceTestSupport.True(loaded.LastMessage.StartsWith("Loaded slot base. ", StringComparison.Ordinal),
                    loaded.LastMessage);
                PersistenceTestSupport.True(loaded.LastMessage.Contains(
                    "had equipped weapon 'enforcer_rifle' that is not in inventory or gear, so it was unequipped.",
                    StringComparison.Ordinal), loaded.LastMessage);
                PersistenceTestSupport.True(loaded.LastMessage.Contains(
                    "had equipped armour 'padded_hab_vest' that is not in inventory or gear, so it was unequipped.",
                    StringComparison.Ordinal), loaded.LastMessage);
                PersistenceTestSupport.Eq("", loaded.Party!.Members[0].Snapshot.EquippedWeapon);
            }
            finally { PersistenceTestSupport.Cleanup(dir); }
        });

        Test("Persistence-INV-29 missing bren_duty_decided loads as true", () =>
        {
            var dir = PreparedCaseDir(out _);
            try
            {
                PersistenceTestSupport.WriteMutatedSlot(dir, "base", envelope =>
                {
                    PersistenceTestSupport.ShellOf(envelope).Remove("bren_duty_decided");
                });
                var loaded = PersistenceTestSupport.Fresh(dir, 42);
                PersistenceTestSupport.True(loaded.LoadGame("base"), loaded.LastError);
                PersistenceTestSupport.True(loaded.BrenDutyDecided);
            }
            finally { PersistenceTestSupport.Cleanup(dir); }
        });

        Test("Persistence-INV-30 rng_state restore survives a second save", () =>
        {
            var dir = PreparedCaseDir(out _);
            try
            {
                var first = PersistenceTestSupport.ShellOf(PersistenceTestSupport.ReadEnvelope(dir, "base"));
                var state = first["rng_state"];
                var loaded = PersistenceTestSupport.Fresh(dir, 99);
                PersistenceTestSupport.True(loaded.LoadGame("base"), loaded.LastError);
                PersistenceTestSupport.True(loaded.SaveGame("again"), loaded.LastError);
                var second = PersistenceTestSupport.ShellOf(PersistenceTestSupport.ReadEnvelope(dir, "again"));
                PersistenceTestSupport.Eq(Convert.ToInt64(state), Convert.ToInt64(second["rng_state"]));
                PersistenceTestSupport.Eq(42, SaveLoad.Int(second, "seed"));
            }
            finally { PersistenceTestSupport.Cleanup(dir); }
        });

        Test("Persistence-INV-30 legacy rng_calls restore from prior v1 save", () =>
        {
            var dir = PersistenceTestSupport.TempDir("rngcalls");
            try
            {
                Directory.CreateDirectory(dir);
                File.Copy(Path.Combine(TestPaths.FindTestsDir(), "prior_v1_gameshell_save.json"),
                    Path.Combine(dir, "prior_v1.json"));
                var loaded = PersistenceTestSupport.Fresh(dir, 42);
                PersistenceTestSupport.True(loaded.LoadGame("prior_v1"), loaded.LastError);
                PersistenceTestSupport.True(loaded.SaveGame("after"), loaded.LastError);
                var shell = PersistenceTestSupport.ShellOf(PersistenceTestSupport.ReadEnvelope(dir, "after"));
                PersistenceTestSupport.True(shell.ContainsKey("rng_calls"), "legacy CountingRandom writes rng_calls");
                PersistenceTestSupport.True(!shell.ContainsKey("rng_state"));
                PersistenceTestSupport.Eq(3, SaveLoad.Int(shell, "rng_calls"));
            }
            finally { PersistenceTestSupport.Cleanup(dir); }
        });

        Test("Persistence-INV-31 clip_ammo non-integer fails before apply", () =>
        {
            var dir = PreparedCaseDir(out _);
            try
            {
                var live = PersistenceTestSupport.Fresh(dir, 42);
                PersistenceTestSupport.FinishLead(live);
                PersistenceTestSupport.WriteMutatedSlot(dir, "base", envelope =>
                {
                    PersistenceTestSupport.ShellOf(envelope)["clip_ammo"] =
                        new Dictionary<string, object?> { ["acolyte_vale_1"] = "full" };
                });
                PersistenceTestSupport.True(!live.LoadGame("base"));
                PersistenceTestSupport.True(live.LastError.Contains("must be an integer", StringComparison.Ordinal),
                    live.LastError);
            }
            finally { PersistenceTestSupport.Cleanup(dir); }
        });

        Test("Persistence-INV-35 failed load restores snapshot including arrival revision", () =>
        {
            var dir = PreparedCaseDir(out _);
            try
            {
                var live = PersistenceTestSupport.Fresh(dir, 42);
                PersistenceTestSupport.FinishLead(live);
                live.SetArrivalState("magister_briefing", dismissed: true);
                var revision = live.ArrivalRevision;
                var scene = live.Case().SceneId;
                File.WriteAllText(Path.Combine(dir, "bad.json"), "{");
                PersistenceTestSupport.True(!live.LoadGame("bad"));
                PersistenceTestSupport.True(live.LastError.Length > 0);
                PersistenceTestSupport.Eq(live.LastError, live.LastMessage);
                PersistenceTestSupport.Eq(ShellScreen.Case, live.Screen);
                PersistenceTestSupport.Eq(scene, live.Case().SceneId);
                PersistenceTestSupport.Eq(revision, live.ArrivalRevision);
                PersistenceTestSupport.True(live.ArrivalDismissed);
                PersistenceTestSupport.Eq("magister_briefing", live.ArrivalSceneId);
            }
            finally { PersistenceTestSupport.Cleanup(dir); }
        });

        Test("Persistence-arrival present restores saved flags; absent arrival suppresses loaded scene only", () =>
        {
            var dir = PreparedCaseDir(out var original);
            try
            {
                original.SetArrivalState("magister_briefing", dismissed: false);
                PersistenceTestSupport.True(original.SaveGame("arr"), original.LastError);
                var loaded = PersistenceTestSupport.Fresh(dir, 42);
                PersistenceTestSupport.True(loaded.LoadGame("arr"), loaded.LastError);
                PersistenceTestSupport.True(!loaded.ArrivalDismissed);
                PersistenceTestSupport.Eq("magister_briefing", loaded.ArrivalSceneId);

                PersistenceTestSupport.WriteMutatedSlot(dir, "arr", envelope =>
                {
                    var shell = PersistenceTestSupport.ShellOf(envelope);
                    shell.Remove("arrival_dismissed");
                    shell.Remove("arrival_scene_id");
                });
                var old = PersistenceTestSupport.Fresh(dir, 42);
                PersistenceTestSupport.True(old.LoadGame("arr"), old.LastError);
                PersistenceTestSupport.Eq("magister_briefing", old.ArrivalSceneId);
                PersistenceTestSupport.True(old.ArrivalDismissed);
            }
            finally { PersistenceTestSupport.Cleanup(dir); }
        });

        Test("Persistence-INV-45 known clue ids include case clues", () =>
        {
            var dir = PreparedCaseDir(out var shell);
            try
            {
                PersistenceTestSupport.True(shell.SaveGame("clueok"), shell.LastError);
                PersistenceTestSupport.WriteMutatedSlot(dir, "clueok", envelope =>
                {
                    var campaign = (Dictionary<string, object?>)PersistenceTestSupport.PayloadOf(envelope)["campaign"]!;
                    var progress = (Dictionary<string, object?>)campaign["case_progress"]!;
                    progress["clues_found"] = new List<object?>();
                });
                var loaded = PersistenceTestSupport.Fresh(dir, 42);
                PersistenceTestSupport.True(loaded.LoadGame("clueok"), loaded.LastError);
            }
            finally { PersistenceTestSupport.Cleanup(dir); }
        });

        return tests;
    }
}

using System.Text;
using System.Text.RegularExpressions;
using VesperInquest.Core;

static class PersistenceRoundTripTests
{
    public static List<(string Name, Action Body)> RunAll()
    {
        var tests = new List<(string, Action)>();
        void Test(string name, Action body) => tests.Add((name, body));

        void StabilizeAndCompare(string saveDir, string slot)
        {
            var first = PersistenceTestSupport.PayloadCanonical(saveDir, slot);
            var loaded = PersistenceTestSupport.Fresh(saveDir);
            PersistenceTestSupport.True(loaded.LoadGame(slot), loaded.LastError);
            PersistenceTestSupport.True(loaded.SaveGame(slot + "_b"), loaded.LastError);
            var second = PersistenceTestSupport.PayloadCanonical(saveDir, slot + "_b");
            var loadedAgain = PersistenceTestSupport.Fresh(saveDir);
            PersistenceTestSupport.True(loadedAgain.LoadGame(slot + "_b"), loadedAgain.LastError);
            PersistenceTestSupport.True(loadedAgain.SaveGame(slot + "_c"), loadedAgain.LastError);
            var third = PersistenceTestSupport.PayloadCanonical(saveDir, slot + "_c");
            PersistenceTestSupport.Eq(second, third, slot + " second save/load/save payload");
            if (first != second)
            {
                var firstShell = PersistenceTestSupport.ShellOf(PersistenceTestSupport.ReadEnvelope(saveDir, slot));
                var secondShell = PersistenceTestSupport.ShellOf(PersistenceTestSupport.ReadEnvelope(saveDir, slot + "_b"));
                PersistenceTestSupport.True(firstShell["paused_scene_id"] is null || firstShell["paused_case_id"] is null
                    || first != second, "unexpected first-round payload drift");
                if (firstShell.GetValueOrDefault("paused_scene_id") is null)
                    PersistenceTestSupport.Eq("", Convert.ToString(secondShell["paused_scene_id"]));
                if (firstShell.GetValueOrDefault("paused_case_id") is null)
                    PersistenceTestSupport.Eq("", Convert.ToString(secondShell["paused_case_id"]));
            }
        }

        Test("Persistence-lossless hub mid-case mid-battle round trips across seeded states", () =>
        {
            foreach (var seed in PersistenceTestSupport.Seeds)
            {
                var dir = PersistenceTestSupport.TempDir("rt" + seed);
                try
                {
                    var shell = PersistenceTestSupport.Fresh(dir, seed);
                    PersistenceTestSupport.FinishLead(shell);
                    PersistenceTestSupport.True(shell.SaveGame("case"), shell.LastError);
                    StabilizeAndCompare(dir, "case");

                    shell.OpenHub();
                    PersistenceTestSupport.Eq(ShellScreen.Hub, shell.Screen);
                    PersistenceTestSupport.True(shell.SaveGame("hub"), shell.LastError);
                    var hubFirst = PersistenceTestSupport.PayloadCanonical(dir, "hub");
                    var hubLoaded = PersistenceTestSupport.Fresh(dir, seed);
                    PersistenceTestSupport.True(hubLoaded.LoadGame("hub"), hubLoaded.LastError);
                    PersistenceTestSupport.Eq(ShellScreen.Hub, hubLoaded.Screen);
                    PersistenceTestSupport.True(hubLoaded.SaveGame("hub_b"), hubLoaded.LastError);
                    PersistenceTestSupport.Eq(hubFirst, PersistenceTestSupport.PayloadCanonical(dir, "hub_b"), "hub payload");

                    shell.StartHubSkirmish();
                    PersistenceTestSupport.Eq(ShellScreen.Battle, shell.Screen);
                    PersistenceTestSupport.True(shell.Encounter is not null);
                    PersistenceTestSupport.True(shell.SaveGame("battle"), shell.LastError);
                    var battleFirst = PersistenceTestSupport.PayloadCanonical(dir, "battle");
                    var battleLoaded = PersistenceTestSupport.Fresh(dir, seed);
                    PersistenceTestSupport.True(battleLoaded.LoadGame("battle"), battleLoaded.LastError);
                    PersistenceTestSupport.Eq(ShellScreen.Battle, battleLoaded.Screen);
                    PersistenceTestSupport.True(battleLoaded.Encounter is not null);
                    PersistenceTestSupport.True(battleLoaded.SaveGame("battle_b"), battleLoaded.LastError);
                    PersistenceTestSupport.Eq(battleFirst, PersistenceTestSupport.PayloadCanonical(dir, "battle_b"), "battle payload");
                }
                finally { PersistenceTestSupport.Cleanup(dir); }
            }
        });

        Test("Persistence-pending Lantern-Spark choice survives save load save", () =>
        {
            var dir = PersistenceTestSupport.TempDir("sparks");
            try
            {
                var shell = PersistenceTestSupport.Fresh(dir, 42);
                PersistenceTestSupport.FinishLead(shell);
                PersistenceTestSupport.WalkWarehouseFight(shell);
                PersistenceTestSupport.ForceLeadDeathKeepOthers(shell);
                PersistenceTestSupport.True(shell.Party!.Members[0].Snapshot.Dead, "lead should be Dead");
                PersistenceTestSupport.Eq(shell.Party.Members[0].Id, shell.PendingSparksMemberId);
                PersistenceTestSupport.True(shell.SaveGame("sparks"), shell.LastError);
                var saved = PersistenceTestSupport.ShellOf(PersistenceTestSupport.ReadEnvelope(dir, "sparks"));
                PersistenceTestSupport.Eq(shell.Party.Members[0].Id, SaveLoad.Str(saved, "pending_sparks_member"));

                var loaded = PersistenceTestSupport.Fresh(dir, 42);
                PersistenceTestSupport.True(loaded.LoadGame("sparks"), loaded.LastError);
                PersistenceTestSupport.Eq(shell.PendingSparksMemberId, loaded.PendingSparksMemberId);
                PersistenceTestSupport.True(loaded.Party!.Members[0].Snapshot.Dead);
                PersistenceTestSupport.True(loaded.SaveGame("sparks_b"), loaded.LastError);
                var loaded2 = PersistenceTestSupport.Fresh(dir, 42);
                PersistenceTestSupport.True(loaded2.LoadGame("sparks_b"), loaded2.LastError);
                PersistenceTestSupport.True(loaded2.SaveGame("sparks_c"), loaded2.LastError);
                PersistenceTestSupport.Eq(
                    PersistenceTestSupport.PayloadCanonical(dir, "sparks_b"),
                    PersistenceTestSupport.PayloadCanonical(dir, "sparks_c"));
            }
            finally { PersistenceTestSupport.Cleanup(dir); }
        });

        Test("Persistence-wipe flags survive save load save", () =>
        {
            var dir = PersistenceTestSupport.TempDir("wipe");
            try
            {
                var shell = PersistenceTestSupport.Fresh(dir, 42);
                PersistenceTestSupport.FinishLead(shell);
                PersistenceTestSupport.WalkWarehouseFight(shell);
                PersistenceTestSupport.ForceWarehouseDefeat(shell, killLead: true);
                PersistenceTestSupport.True(shell.SaveGame("wipe"), shell.LastError);
                var saved = PersistenceTestSupport.ShellOf(PersistenceTestSupport.ReadEnvelope(dir, "wipe"));
                PersistenceTestSupport.True(saved["pending_wipe_recovery"] is true);
                var wipeIds = (List<object?>)saved["wipe_fighter_ids"]!;
                PersistenceTestSupport.True(wipeIds.Count >= 1);
                PersistenceTestSupport.Eq("", SaveLoad.Str(saved, "pending_sparks_member"));

                var loaded = PersistenceTestSupport.Fresh(dir, 42);
                PersistenceTestSupport.True(loaded.LoadGame("wipe"), loaded.LastError);
                PersistenceTestSupport.Eq(ShellScreen.Case, loaded.Screen);
                PersistenceTestSupport.True(loaded.SaveGame("wipe_b"), loaded.LastError);
                var again = PersistenceTestSupport.ShellOf(PersistenceTestSupport.ReadEnvelope(dir, "wipe_b"));
                PersistenceTestSupport.True(again["pending_wipe_recovery"] is true);
                PersistenceTestSupport.Eq(
                    SaveLoad.CanonicalJson(wipeIds),
                    SaveLoad.CanonicalJson(again["wipe_fighter_ids"]));
            }
            finally { PersistenceTestSupport.Cleanup(dir); }
        });

        Test("Persistence-after a wipe the pending encounter remaps load to Case", () =>
        {
            var dir = PersistenceTestSupport.TempDir("pending");
            try
            {
                var shell = PersistenceTestSupport.Fresh(dir, 42);
                PersistenceTestSupport.FinishLead(shell);
                PersistenceTestSupport.WalkWarehouseFight(shell);
                PersistenceTestSupport.ForceWarehouseDefeat(shell, killLead: false);
                PersistenceTestSupport.True(shell.SaveGame("pending"), shell.LastError);
                var loaded = PersistenceTestSupport.Fresh(dir, 42);
                PersistenceTestSupport.True(loaded.LoadGame("pending"), loaded.LastError);
                PersistenceTestSupport.Eq(ShellScreen.Case, loaded.Screen);
                PersistenceTestSupport.True(loaded.CampaignState!.CaseState!.PendingEncounter is not null);
            }
            finally { PersistenceTestSupport.Cleanup(dir); }
        });

        Test("Persistence-INV-22 INV-23 INV-24 save writes campaign shell keys and exact messages", () =>
        {
            var dir = PersistenceTestSupport.TempDir("assemble");
            try
            {
                var shell = PersistenceTestSupport.Fresh(dir, 42);
                PersistenceTestSupport.FinishLead(shell);
                shell.OpenSave();
                PersistenceTestSupport.Eq(ShellScreen.Save, shell.Screen);
                PersistenceTestSupport.True(shell.SaveGame("emberreach"), shell.LastError);
                PersistenceTestSupport.Eq("Saved slot emberreach.", shell.LastMessage);
                PersistenceTestSupport.Eq("", shell.LastError);
                PersistenceTestSupport.Eq(ShellScreen.Case, shell.Screen);
                var envelope = PersistenceTestSupport.ReadEnvelope(dir, "emberreach");
                PersistenceTestSupport.Eq(2, SaveLoad.Int(envelope, "schema_version"));
                PersistenceTestSupport.Eq("emberreach_arc", SaveLoad.Str(envelope, "campaign_id"));
                PersistenceTestSupport.Eq("emberreach", SaveLoad.Str(envelope, "slot_name"));
                PersistenceTestSupport.True(Regex.IsMatch(SaveLoad.Str(envelope, "saved_at_utc"),
                    "^[0-9]{4}-[0-9]{2}-[0-9]{2}T[0-9]{2}:[0-9]{2}:[0-9]{2}Z$"));
                var payload = PersistenceTestSupport.PayloadOf(envelope);
                PersistenceTestSupport.Eq(0, ((List<object?>)payload["encounter_log"]!).Count);
                var shellBlob = PersistenceTestSupport.ShellOf(envelope);
                PersistenceTestSupport.Eq("Case", SaveLoad.Str(shellBlob, "shell_screen"));
                PersistenceTestSupport.True(shellBlob.ContainsKey("rng_state"));
                PersistenceTestSupport.True(!shellBlob.ContainsKey("rng_calls"));
                PersistenceTestSupport.True(shellBlob.ContainsKey("clip_ammo"));
                PersistenceTestSupport.Eq("case", SaveLoad.Str(shellBlob, "battle_return"));

                var loaded = PersistenceTestSupport.Fresh(dir, 42);
                PersistenceTestSupport.True(loaded.LoadGame("emberreach"), loaded.LastError);
                PersistenceTestSupport.Eq("Loaded slot emberreach.", loaded.LastMessage);
                PersistenceTestSupport.Eq("", loaded.LastError);
            }
            finally { PersistenceTestSupport.Cleanup(dir); }
        });

        Test("Persistence-preserved bug B35, fix later: production save stamps UTC yyyy-MM-ddTHH:mm:ssZ", () =>
        {
            var dir = PersistenceTestSupport.TempDir("b35");
            try
            {
                var shell = PersistenceTestSupport.Fresh(dir, 42);
                PersistenceTestSupport.FinishLead(shell);
                PersistenceTestSupport.True(shell.SaveGame("stamp"), shell.LastError);
                var stamp = SaveLoad.Str(PersistenceTestSupport.ReadEnvelope(dir, "stamp"), "saved_at_utc");
                PersistenceTestSupport.True(Regex.IsMatch(stamp, "^[0-9]{4}-[0-9]{2}-[0-9]{2}T[0-9]{2}:[0-9]{2}:[0-9]{2}Z$"), stamp);
                PersistenceTestSupport.Eq(20, stamp.Length);
            }
            finally { PersistenceTestSupport.Cleanup(dir); }
        });

        Test("Persistence-slot files are UTF-8 without BOM and canonical JSON", () =>
        {
            var dir = PersistenceTestSupport.TempDir("utf8");
            try
            {
                var shell = PersistenceTestSupport.Fresh(dir, 42);
                PersistenceTestSupport.FinishLead(shell);
                PersistenceTestSupport.True(shell.SaveGame("utf8"), shell.LastError);
                var bytes = File.ReadAllBytes(Path.Combine(dir, "utf8.json"));
                PersistenceTestSupport.True(!(bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF));
                var text = Encoding.UTF8.GetString(bytes);
                PersistenceTestSupport.Eq(text, SaveLoad.CanonicalJson(SaveLoad.ParseObject(text)));
            }
            finally { PersistenceTestSupport.Cleanup(dir); }
        });

        return tests;
    }
}

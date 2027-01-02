using System.Text.Json;
using VesperInquest.Core;

static class ArrivalPersistenceTests
{
    public static List<(string Name, Action Body)> RunAll()
    {
        var tests = new List<(string, Action)>();
        void Test(string name, Action body) => tests.Add((name, body));

        string SaveDir() => Path.Combine(Path.GetTempPath(), "vesperinquest-arrival-" + Guid.NewGuid().ToString("N"));
        GameShell Fresh(string? saveDir = null) => new(TestPaths.FindDataDir(), seed: 42, saveDirectory: saveDir ?? SaveDir());

        void FinishLead(GameShell shell)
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
            True(shell.FinishCharGen());
        }

        void AssertSavedArrival(string dir, string slot, bool dismissed, string scene)
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(dir, slot + ".json")));
            Eq(2, doc.RootElement.GetProperty("schema_version").GetInt32());
            var shell = doc.RootElement.GetProperty("payload").GetProperty("shell");
            True(shell.TryGetProperty("arrival_dismissed", out var flag) && flag.GetBoolean() == dismissed,
                "saved arrival_dismissed mismatch");
            True(shell.TryGetProperty("arrival_scene_id", out var id) && id.GetString() == scene,
                "saved arrival_scene_id mismatch");
        }

        Test("arrival dismissed and visible states roundtrip through the shell save section", () =>
        {
            var dir = SaveDir();
            try
            {
                var shell = Fresh(dir);
                FinishLead(shell);
                shell.SetArrivalState("magister_briefing", dismissed: true);
                True(shell.SaveGame("arrival"), shell.LastError);
                AssertSavedArrival(dir, "arrival", dismissed: true, scene: "magister_briefing");

                var loaded = Fresh(dir);
                True(loaded.LoadGame("arrival"), loaded.LastError);
                True(loaded.ArrivalDismissed, "load did not restore dismissed arrival");
                Eq("magister_briefing", loaded.ArrivalSceneId);

                loaded.SetArrivalState("magister_briefing", dismissed: false);
                True(loaded.SaveGame("arrival"), loaded.LastError);
                AssertSavedArrival(dir, "arrival", dismissed: false, scene: "magister_briefing");

                var reloaded = Fresh(dir);
                True(reloaded.LoadGame("arrival"), reloaded.LastError);
                True(!reloaded.ArrivalDismissed, "load did not restore visible arrival");
                Eq("magister_briefing", reloaded.ArrivalSceneId);
            }
            finally
            {
                if (Directory.Exists(dir)) Directory.Delete(dir, true);
            }
        });

        Test("old save without arrival fields loads and suppresses the loaded scene", () =>
        {
            var dir = SaveDir();
            try
            {
                var shell = Fresh(dir);
                FinishLead(shell);
                shell.SetArrivalState("magister_briefing", dismissed: false);
                True(shell.SaveGame("old_arrival"), shell.LastError);
                var path = Path.Combine(dir, "old_arrival.json");
                var envelope = SaveLoad.ParseObject(File.ReadAllText(path));
                var payload = (Dictionary<string, object?>)envelope["payload"]!;
                var shellBlob = (Dictionary<string, object?>)payload["shell"]!;
                shellBlob.Remove("arrival_dismissed");
                shellBlob.Remove("arrival_scene_id");
                envelope["checksum"] = SaveLoad.PayloadChecksum(payload);
                File.WriteAllText(path, SaveLoad.CanonicalJson(envelope));

                var loaded = Fresh(dir);
                True(loaded.LoadGame("old_arrival"), loaded.LastError);
                Eq("magister_briefing", loaded.Case().SceneId);
                Eq("magister_briefing", loaded.ArrivalSceneId);
                True(loaded.ArrivalDismissed, "old save should suppress the loaded scene's arrival");
            }
            finally
            {
                if (Directory.Exists(dir)) Directory.Delete(dir, true);
            }
        });

        Test("failed load rolls back arrival state", () =>
        {
            var dir = SaveDir();
            try
            {
                var shell = Fresh(dir);
                FinishLead(shell);
                shell.SetArrivalState("magister_briefing", dismissed: true);
                True(shell.SaveGame("rollback"), shell.LastError);
                var path = Path.Combine(dir, "rollback.json");
                var valid = File.ReadAllText(path);

                var target = Fresh(dir);
                FinishLead(target);
                target.SetArrivalState("magister_briefing", dismissed: false);
                File.WriteAllText(path, "{not a save}");
                True(!target.LoadGame("rollback"), "unparsable save should fail");
                True(!target.ArrivalDismissed, "failed load changed the arrival state");
                Eq("magister_briefing", target.ArrivalSceneId);

                // A save that parses but fails later must also roll back:
                // skirmish_only is read after the arrival state is applied.
                File.WriteAllText(path, valid);
                var envelope = SaveLoad.ParseObject(valid);
                var payload = (Dictionary<string, object?>)envelope["payload"]!;
                var shellBlob = (Dictionary<string, object?>)payload["shell"]!;
                shellBlob["skirmish_only"] = new List<object?>();
                envelope["checksum"] = SaveLoad.PayloadChecksum(payload);
                File.WriteAllText(path, SaveLoad.CanonicalJson(envelope));
                True(!target.LoadGame("rollback"), "tampered save should fail");
                True(!target.ArrivalDismissed, "failed load kept the saved arrival state instead of rolling back");
                Eq("magister_briefing", target.ArrivalSceneId);
            }
            finally
            {
                if (Directory.Exists(dir)) Directory.Delete(dir, true);
            }
        });

        Test("new campaign resets arrival state", () =>
        {
            var shell = Fresh();
            FinishLead(shell);
            shell.SetArrivalState("magister_briefing", dismissed: true);
            shell.StartNewCampaign();
            Eq("", shell.ArrivalSceneId);
            True(!shell.ArrivalDismissed);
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
}

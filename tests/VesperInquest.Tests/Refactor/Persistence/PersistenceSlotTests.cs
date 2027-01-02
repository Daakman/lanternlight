using System.Text;
using VesperInquest.Core;

static class PersistenceSlotTests
{
    public static List<(string Name, Action Body)> RunAll()
    {
        var tests = new List<(string, Action)>();
        void Test(string name, Action body) => tests.Add((name, body));

        Test("Persistence-INV-08 slot regex table and invalid names", () =>
        {
            foreach (var ok in new[] { "a", "A", "slot_1", "emberreach", "A-b_9", new string('x', 48) })
                PersistenceTestSupport.Eq(ok, SaveLoad.ValidateSlotName(ok));
            foreach (var bad in new string?[] { null, "", " ", "slot 1", "slot.1", "../x", "a/b", new string('x', 49), "slot!" })
            {
                PersistenceTestSupport.ThrowsCode(() => SaveLoad.ValidateSlotName(bad!), "invalid_slot",
                    "slot name must match ^[a-zA-Z0-9_-]{1,48}$");
            }
        });

        Test("Persistence-INV-08 INV-09 INV-10 SaveSlot temp write, rewrite, slot_name from argument", () =>
        {
            var dir = PersistenceTestSupport.TempDir("slotwrite");
            try
            {
                var envelope = PersistenceTestSupport.ValidEnvelope();
                envelope["slot_name"] = "other_name";
                var saved = SaveLoad.SaveSlot(dir, "slot_a", envelope);
                PersistenceTestSupport.True(saved["ok"] is true, Convert.ToString(saved.GetValueOrDefault("error")) ?? "");
                PersistenceTestSupport.Eq("slot_a", Convert.ToString(saved["slot_name"]));
                PersistenceTestSupport.True(saved.ContainsKey("path"));
                PersistenceTestSupport.True(saved.ContainsKey("checksum"));
                var path = Path.Combine(dir, "slot_a.json");
                PersistenceTestSupport.True(File.Exists(path));
                var bytes = File.ReadAllBytes(path);
                PersistenceTestSupport.True(bytes.Length > 0);
                PersistenceTestSupport.True(!(bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF),
                    "slot file must be UTF-8 without BOM");
                var text = Encoding.UTF8.GetString(bytes);
                PersistenceTestSupport.Eq(text, SaveLoad.CanonicalJson(SaveLoad.ParseObject(text)));
                var onDisk = SaveLoad.ParseObject(text);
                PersistenceTestSupport.Eq("slot_a", SaveLoad.Str(onDisk, "slot_name"));
                PersistenceTestSupport.Eq(Convert.ToString(saved["checksum"]), SaveLoad.Str(onDisk, "checksum"));
                var leftovers = Directory.GetFiles(dir, ".slot_a.*.tmp");
                PersistenceTestSupport.Eq(0, leftovers.Length, "no temp file after success");
            }
            finally { PersistenceTestSupport.Cleanup(dir); }
        });

        Test("Persistence-INV-09 SaveSlot accepts string envelope and creates the directory", () =>
        {
            var dir = PersistenceTestSupport.TempDir("slotstr");
            try
            {
                PersistenceTestSupport.True(!Directory.Exists(dir));
                var text = SaveLoad.SerializeSaveText("emberreach_arc", "slot_a", PersistenceTestSupport.Stamp,
                    party: PersistenceTestSupport.ValidParty());
                var saved = SaveLoad.SaveSlot(dir, "slot_a", text);
                PersistenceTestSupport.True(saved["ok"] is true, Convert.ToString(saved.GetValueOrDefault("error")) ?? "");
                PersistenceTestSupport.True(Directory.Exists(dir));
                PersistenceTestSupport.True(File.Exists(Path.Combine(dir, "slot_a.json")));
            }
            finally { PersistenceTestSupport.Cleanup(dir); }
        });

        Test("Persistence-INV-11 ListSlots ordinal order, regex filter, missing directory empty", () =>
        {
            var missing = SaveLoad.ListSlots(PersistenceTestSupport.TempDir("nolist"));
            PersistenceTestSupport.True(missing["ok"] is true);
            PersistenceTestSupport.Eq(0, ((List<object?>)missing["slots"]!).Count);

            var dir = PersistenceTestSupport.TempDir("list");
            try
            {
                Directory.CreateDirectory(dir);
                var envelope = PersistenceTestSupport.ValidEnvelope();
                PersistenceTestSupport.True(SaveLoad.SaveSlot(dir, "slot_c", envelope)["ok"] is true);
                PersistenceTestSupport.True(SaveLoad.SaveSlot(dir, "slot_a", envelope)["ok"] is true);
                PersistenceTestSupport.True(SaveLoad.SaveSlot(dir, "slot_B", envelope)["ok"] is true);
                File.WriteAllText(Path.Combine(dir, "bad name.json"), "{}");
                File.WriteAllText(Path.Combine(dir, "notes.txt"), "nope");
                File.WriteAllText(Path.Combine(dir, LegacySaveDirectoryMigration.MigrationMarkerFileName), "marker");
                var listed = SaveLoad.ListSlots(dir);
                PersistenceTestSupport.True(listed["ok"] is true);
                var names = ((List<object?>)listed["slots"]!).Select(s => Convert.ToString(s)).ToList();
                PersistenceTestSupport.Eq("slot_B,slot_a,slot_c", string.Join(",", names));
            }
            finally { PersistenceTestSupport.Cleanup(dir); }
        });

        Test("Persistence-LoadSlot missing slot and DeleteSlot missing or present", () =>
        {
            var dir = PersistenceTestSupport.TempDir("delete");
            try
            {
                Directory.CreateDirectory(dir);
                var missing = SaveLoad.LoadSlot(dir, "ghost");
                PersistenceTestSupport.True(missing["ok"] is false);
                PersistenceTestSupport.Eq("missing_slot", Convert.ToString(missing["code"]));
                PersistenceTestSupport.Eq("slot ghost does not exist", Convert.ToString(missing["error"]));
                var delMissing = SaveLoad.DeleteSlot(dir, "ghost");
                PersistenceTestSupport.Eq("missing_slot", Convert.ToString(delMissing["code"]));
                PersistenceTestSupport.True(SaveLoad.SaveSlot(dir, "keep", PersistenceTestSupport.ValidEnvelope())["ok"] is true);
                var loaded = SaveLoad.LoadSlot(dir, "keep");
                PersistenceTestSupport.True(loaded["ok"] is true);
                PersistenceTestSupport.True(loaded.ContainsKey("path"));
                PersistenceTestSupport.True(loaded["party"] is RetinueParty);
                var deleted = SaveLoad.DeleteSlot(dir, "keep");
                PersistenceTestSupport.True(deleted["ok"] is true);
                PersistenceTestSupport.Eq("keep", Convert.ToString(deleted["slot_name"]));
                PersistenceTestSupport.True(!File.Exists(Path.Combine(dir, "keep.json")));
            }
            finally { PersistenceTestSupport.Cleanup(dir); }
        });

        Test("Persistence-SaveSlot LoadSlot DeleteSlot never throw on invalid slot", () =>
        {
            var dir = PersistenceTestSupport.TempDir("nothrow");
            try
            {
                var save = SaveLoad.SaveSlot(dir, "bad slot", PersistenceTestSupport.ValidEnvelope());
                PersistenceTestSupport.True(save["ok"] is false);
                PersistenceTestSupport.Eq("invalid_slot", Convert.ToString(save["code"]));
                var load = SaveLoad.LoadSlot(dir, "bad slot");
                PersistenceTestSupport.Eq("invalid_slot", Convert.ToString(load["code"]));
                var del = SaveLoad.DeleteSlot(dir, "bad slot");
                PersistenceTestSupport.Eq("invalid_slot", Convert.ToString(del["code"]));
            }
            finally { PersistenceTestSupport.Cleanup(dir); }
        });

        Test("Persistence-checksum mismatch on LoadSlot is checksum_mismatch", () =>
        {
            var dir = PersistenceTestSupport.TempDir("tamper");
            try
            {
                PersistenceTestSupport.True(SaveLoad.SaveSlot(dir, "slot_a", PersistenceTestSupport.ValidEnvelope())["ok"] is true);
                var path = Path.Combine(dir, "slot_a.json");
                var envelope = SaveLoad.ParseObject(File.ReadAllText(path));
                envelope["checksum"] = new string('0', 64);
                File.WriteAllText(path, SaveLoad.CanonicalJson(envelope));
                var loaded = SaveLoad.LoadSlot(dir, "slot_a");
                PersistenceTestSupport.True(loaded["ok"] is false);
                PersistenceTestSupport.Eq("checksum_mismatch", Convert.ToString(loaded["code"]));
                PersistenceTestSupport.Eq("save checksum does not match payload", Convert.ToString(loaded["error"]));
            }
            finally { PersistenceTestSupport.Cleanup(dir); }
        });

        Test("Persistence-payload tamper without checksum update fails DeserializeSave", () =>
        {
            var envelope = PersistenceTestSupport.ValidEnvelope();
            var payload = (Dictionary<string, object?>)envelope["payload"]!;
            payload["world_flags"] = new List<object?> { "tampered" };
            PersistenceTestSupport.ThrowsCode(() => SaveLoad.DeserializeSave(envelope), "checksum_mismatch",
                "save checksum does not match payload");
        });

        return tests;
    }
}

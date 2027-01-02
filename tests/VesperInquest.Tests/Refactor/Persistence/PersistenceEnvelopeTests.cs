using System.Text.Json;
using VesperInquest.Core;

static class PersistenceEnvelopeTests
{
    public static List<(string Name, Action Body)> RunAll()
    {
        var tests = new List<(string, Action)>();
        void Test(string name, Action body) => tests.Add((name, body));

        Test("Persistence-INV-03 schema version 2 on SerializeSave and SaveSlot", () =>
        {
            PersistenceTestSupport.Eq(2, SaveLoad.CurrentSchemaVersion);
            var envelope = PersistenceTestSupport.ValidEnvelope();
            PersistenceTestSupport.Eq(2, SaveLoad.Int(envelope, "schema_version"));
            var dir = PersistenceTestSupport.TempDir("schema");
            try
            {
                var saved = SaveLoad.SaveSlot(dir, "slot_a", envelope);
                PersistenceTestSupport.True(saved["ok"] is true, "save ok");
                var loaded = SaveLoad.LoadSlot(dir, "slot_a");
                PersistenceTestSupport.Eq(2, SaveLoad.Int(loaded, "schema_version"));
            }
            finally { PersistenceTestSupport.Cleanup(dir); }
        });

        Test("Persistence-INV-04 payload checksum is lowercase hex SHA-256 of canonical UTF-8", () =>
        {
            PersistenceTestSupport.Eq("44136fa355b3678a1146ad16f7e8649e94fb4fc21fe77e8310c060f61caaff8a",
                SaveLoad.PayloadChecksum(new Dictionary<string, object?>()));
            PersistenceTestSupport.Eq("015abd7f5cc57a2dd94b7590f04ad8084273905ee33ec5cebeae62276a97f862",
                SaveLoad.PayloadChecksum(new Dictionary<string, object?> { ["a"] = 1 }));
            var envelope = PersistenceTestSupport.ValidEnvelope();
            var checksum = SaveLoad.Str(envelope, "checksum");
            PersistenceTestSupport.Eq(64, checksum.Length);
            PersistenceTestSupport.Eq(checksum, checksum.ToLowerInvariant());
            PersistenceTestSupport.Eq(checksum, SaveLoad.PayloadChecksum(envelope["payload"]!));
        });

        Test("Persistence-INV-05 canonical JSON ordinal keys, no whitespace, integers, rejects floats", () =>
        {
            var left = new Dictionary<string, object?> { ["zeta"] = 2, ["alpha"] = 1 };
            var right = new Dictionary<string, object?> { ["alpha"] = 1, ["zeta"] = 2 };
            PersistenceTestSupport.Eq("{\"alpha\":1,\"zeta\":2}", SaveLoad.CanonicalJson(left));
            PersistenceTestSupport.Eq(SaveLoad.CanonicalJson(left), SaveLoad.CanonicalJson(right));
            PersistenceTestSupport.Eq("[1,2,3]", SaveLoad.CanonicalJson(new List<object?> { 1, 2, 3 }));
            PersistenceTestSupport.Eq("true", SaveLoad.CanonicalJson(true));
            PersistenceTestSupport.Eq("null", SaveLoad.CanonicalJson(null));
            PersistenceTestSupport.ThrowsCode(() => SaveLoad.CanonicalJson(1.5), "invalid_payload",
                "canonical payload numbers must be integers");
            PersistenceTestSupport.ThrowsCode(() => SaveLoad.CanonicalJson(1.5f), "invalid_payload",
                "canonical payload numbers must be integers");
            PersistenceTestSupport.ThrowsCode(() => SaveLoad.CanonicalJson(1.5m), "invalid_payload",
                "canonical payload numbers must be integers");
            PersistenceTestSupport.ThrowsCode(() => SaveLoad.CanonicalJson(ulong.MaxValue), "invalid_payload",
                "canonical payload numbers must be integers");
            PersistenceTestSupport.ThrowsCode(() => SaveLoad.CanonicalJson(new object()), "invalid_payload");
        });

        Test("Persistence-INV-06 canonical strings escape quotes, slashes, controls as lowercase hex", () =>
        {
            PersistenceTestSupport.Eq("\"a\\\"b\"", SaveLoad.CanonicalJson("a\"b"));
            PersistenceTestSupport.Eq("\"a\\\\b\"", SaveLoad.CanonicalJson("a\\b"));
            PersistenceTestSupport.Eq("\"\\b\\f\\n\\r\\t\"", SaveLoad.CanonicalJson("\b\f\n\r\t"));
            PersistenceTestSupport.Eq("\"\\u0001\\u001f\"", SaveLoad.CanonicalJson("\u0001\u001f"));
            PersistenceTestSupport.Eq("\"raw space\"", SaveLoad.CanonicalJson("raw space"));
            PersistenceTestSupport.Eq("\"é\"", SaveLoad.CanonicalJson("é"));
        });

        Test("Persistence-INV-07 JSON parse accepts only integer numbers", () =>
        {
            var parsed = SaveLoad.ParseObject("{\"n\":7,\"big\":2147483648}");
            PersistenceTestSupport.Eq(7, parsed["n"]);
            PersistenceTestSupport.Eq(2147483648L, parsed["big"]);
            PersistenceTestSupport.ThrowsCode(() => SaveLoad.ParseObject("{\"n\":1.5}"), "invalid_payload",
                "canonical payload numbers must be integers");
            PersistenceTestSupport.ThrowsCode(() => SaveLoad.ParseObject("[1]"), "malformed_json",
                "save data must be a JSON object");
            PersistenceTestSupport.ThrowsCode(() => SaveLoad.ParseObject("{"), "malformed_json");
            PersistenceTestSupport.ThrowsCode(
                () => SaveLoad.ParseObject("{\"n\":1e2}"), "invalid_payload",
                "canonical payload numbers must be integers");
        });

        Test("Persistence-INV-41 IntMap and StrList coercion quirks", () =>
        {
            var missing = new Dictionary<string, object?>();
            PersistenceTestSupport.Eq(0, SaveLoad.IntMap(missing, "clip").Count);
            PersistenceTestSupport.Eq(0, SaveLoad.StrList(missing, "ids").Count);
            PersistenceTestSupport.Eq(0, SaveLoad.IntMap(new Dictionary<string, object?> { ["clip"] = null }, "clip").Count);
            PersistenceTestSupport.Eq(0, SaveLoad.IntMap(new Dictionary<string, object?> { ["clip"] = "nope" }, "clip").Count);
            var ints = SaveLoad.IntMap(new Dictionary<string, object?>
            {
                ["clip"] = new Dictionary<string, object?> { ["a"] = 3, ["b"] = 4L },
            }, "clip");
            PersistenceTestSupport.Eq(3, ints["a"]);
            PersistenceTestSupport.Eq(4, ints["b"]);
            PersistenceTestSupport.Eq(0, SaveLoad.StrList(new Dictionary<string, object?> { ["ids"] = "x" }, "ids").Count);
            var skipped = SaveLoad.StrList(new Dictionary<string, object?>
            {
                ["ids"] = new List<object?> { "a", null, 7 },
            }, "ids");
            PersistenceTestSupport.Eq(2, skipped.Count);
            PersistenceTestSupport.Eq("a", skipped[0]);
            PersistenceTestSupport.Eq("7", skipped[1]);
            var strings = SaveLoad.StrList(new Dictionary<string, object?>
            {
                ["ids"] = new List<string> { "x", "y" },
            }, "ids");
            PersistenceTestSupport.Eq("x,y", string.Join(",", strings));
        });

        Test("Persistence-INV-42 Bool accepts only bool or JSON true/false", () =>
        {
            PersistenceTestSupport.True(SaveLoad.Bool(new Dictionary<string, object?> { ["f"] = true }, "f"));
            PersistenceTestSupport.True(!SaveLoad.Bool(new Dictionary<string, object?>(), "f"));
            PersistenceTestSupport.True(SaveLoad.Bool(new Dictionary<string, object?> { ["f"] = null }, "f", true));
            using var doc = JsonDocument.Parse("{\"f\":false}");
            PersistenceTestSupport.True(!SaveLoad.Bool(
                new Dictionary<string, object?> { ["f"] = doc.RootElement.GetProperty("f") }, "f", true));
            PersistenceTestSupport.ThrowsCode(
                () => SaveLoad.Bool(new Dictionary<string, object?> { ["f"] = 1 }, "f"),
                "invalid_save", "f must be a boolean");
            PersistenceTestSupport.ThrowsCode(
                () => SaveLoad.Bool(new Dictionary<string, object?> { ["f"] = "true" }, "f"),
                "invalid_save", "f must be a boolean");
        });

        Test("Persistence-INV-43 ToInt32 accepts integer types and rejects strings and floats", () =>
        {
            PersistenceTestSupport.Eq(3, SaveLoad.ToInt32(3));
            PersistenceTestSupport.Eq(4, SaveLoad.ToInt32(4L));
            PersistenceTestSupport.Eq(5, SaveLoad.ToInt32((uint)5));
            PersistenceTestSupport.Eq(6, SaveLoad.ToInt32((ulong)6));
            PersistenceTestSupport.Eq(7, SaveLoad.ToInt32((short)7));
            PersistenceTestSupport.Eq(8, SaveLoad.ToInt32((byte)8));
            using var doc = JsonDocument.Parse("9");
            PersistenceTestSupport.Eq(9, SaveLoad.ToInt32(doc.RootElement));
            PersistenceTestSupport.ThrowsCode(() => SaveLoad.ToInt32("3", "n"), "invalid_save", "n must be an integer");
            PersistenceTestSupport.ThrowsCode(() => SaveLoad.ToInt32(1.5, "n"), "invalid_save", "n must be an integer");
            PersistenceTestSupport.ThrowsCode(() => SaveLoad.ToInt32((long)int.MaxValue + 1, "n"), "invalid_save", "n is out of range");
            PersistenceTestSupport.ThrowsCode(() => SaveLoad.ToInt32((uint)int.MaxValue + 1, "n"), "invalid_save", "n is out of range");
            PersistenceTestSupport.Eq(9, SaveLoad.Int(new Dictionary<string, object?>(), "missing", 9));
            PersistenceTestSupport.ThrowsCode(
                () => SaveLoad.Int(new Dictionary<string, object?> { ["n"] = "3" }, "n", 9),
                "invalid_save");
        });

        Test("Persistence-INV-46 BuildPayload party types and missing party", () =>
        {
            var fromDict = SaveLoad.BuildPayload(PersistenceTestSupport.ValidParty());
            PersistenceTestSupport.True(fromDict["party"] is Dictionary<string, object?>);
            var party = RetinueParty.FromDict(PersistenceTestSupport.ValidParty());
            var fromParty = SaveLoad.BuildPayload(party);
            PersistenceTestSupport.Eq(
                SaveLoad.CanonicalJson(fromDict["party"]),
                SaveLoad.CanonicalJson(fromParty["party"]));
            PersistenceTestSupport.ThrowsCode(() => SaveLoad.BuildPayload("nope"), "invalid_payload",
                "party must be a RetinueParty or dict");
            PersistenceTestSupport.ThrowsCode(
                () => SaveLoad.SerializeSave("emberreach_arc", "slot_a", PersistenceTestSupport.Stamp),
                "invalid_payload", "payload or party is required");
        });

        Test("Persistence-INV-47 NormalizePayload replaces missing or non-dict campaign and shell", () =>
        {
            var payload = SaveLoad.BuildPayload(PersistenceTestSupport.ValidParty());
            payload["campaign"] = "bad";
            payload["shell"] = 3;
            var envelope = SaveLoad.SerializeSave("emberreach_arc", "slot_a", PersistenceTestSupport.Stamp, payload);
            var stored = (Dictionary<string, object?>)envelope["payload"]!;
            PersistenceTestSupport.Eq("{}", SaveLoad.CanonicalJson(stored["campaign"]));
            PersistenceTestSupport.Eq("{}", SaveLoad.CanonicalJson(stored["shell"]));
            PersistenceTestSupport.Eq("{}", SaveLoad.CanonicalJson(SaveLoad.DefaultCampaignSection()));
            PersistenceTestSupport.Eq("{}", SaveLoad.CanonicalJson(SaveLoad.DefaultShellSection()));
            var investigation = SaveLoad.DefaultInvestigationState();
            PersistenceTestSupport.Eq(50, SaveLoad.Int(investigation, "discretion"));
            PersistenceTestSupport.Eq(0, SaveLoad.Int(investigation, "heat"));
            PersistenceTestSupport.Eq("", SaveLoad.Str(investigation, "case_id"));
        });

        Test("Persistence-INV-04 INV-05 SerializeSave checksums pre-canonical payload and stores canonical payload", () =>
        {
            var payload = SaveLoad.BuildPayload(PersistenceTestSupport.ValidParty());
            var envelope = SaveLoad.SerializeSave("emberreach_arc", "slot_a", PersistenceTestSupport.Stamp, payload);
            PersistenceTestSupport.Eq(SaveLoad.PayloadChecksum(payload), SaveLoad.Str(envelope, "checksum"));
            var text = SaveLoad.SerializeSaveText("emberreach_arc", "slot_a", PersistenceTestSupport.Stamp, payload);
            PersistenceTestSupport.Eq(text, SaveLoad.CanonicalJson(envelope));
            var loaded = SaveLoad.DeserializeSave(text);
            PersistenceTestSupport.Eq(SaveLoad.Str(envelope, "checksum"), SaveLoad.Str(loaded, "checksum"));
        });

        Test("Persistence-SaveLoadException ToDict includes field only when non-empty", () =>
        {
            var bare = new SaveLoadException("invalid_save", "bad").ToDict();
            PersistenceTestSupport.True(bare["ok"] is false);
            PersistenceTestSupport.Eq("invalid_save", Convert.ToString(bare["code"]));
            PersistenceTestSupport.Eq("bad", Convert.ToString(bare["error"]));
            PersistenceTestSupport.True(!bare.ContainsKey("field"));
            var withField = new SaveLoadException("invalid_save", "bad", "slot_name").ToDict();
            PersistenceTestSupport.Eq("slot_name", Convert.ToString(withField["field"]));
            var emptyField = new SaveLoadException("invalid_save", "bad", "").ToDict();
            PersistenceTestSupport.True(!emptyField.ContainsKey("field"));
        });

        Test("Persistence-SaveLoad Str Long UInt DisorderList fallbacks and bounds", () =>
        {
            PersistenceTestSupport.Eq("fallback", SaveLoad.Str(new Dictionary<string, object?>(), "k", "fallback"));
            PersistenceTestSupport.Eq("7", SaveLoad.Str(new Dictionary<string, object?> { ["k"] = 7 }, "k"));
            PersistenceTestSupport.Eq(3L, SaveLoad.Long(new Dictionary<string, object?> { ["k"] = 3 }, "k"));
            PersistenceTestSupport.Eq(0u, SaveLoad.UInt(new Dictionary<string, object?>(), "k"));
            PersistenceTestSupport.ThrowsCode(
                () => SaveLoad.UInt(new Dictionary<string, object?> { ["k"] = -1L }, "k"),
                "invalid_save");
            var disorders = SaveLoad.DisorderList(new Dictionary<string, object?>
            {
                ["d"] = new List<object?>
                {
                    new Dictionary<string, object?> { ["id"] = "x" },
                    "plain",
                    null,
                },
            }, "d");
            PersistenceTestSupport.Eq(2, disorders.Count);
            PersistenceTestSupport.Eq("x", SaveLoad.Str(disorders[0], "id"));
            PersistenceTestSupport.Eq("plain", SaveLoad.Str(disorders[1], "id"));
        });

        return tests;
    }
}

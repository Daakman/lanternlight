using System.Text.Json;
using Lanternfall.Core;

static class PartySaveTests
{
    public static List<(string Name, Action Body)> RunAll()
    {
        var tests = new List<(string, Action)>();
        void Test(string name, Action body) => tests.Add((name, body));

        JsonElement Fixtures()
        {
            return JsonDocument.Parse(File.ReadAllText(Path.Combine(TestPaths.FindTestsDir(), "party_save_parity_fixtures.json"))).RootElement.Clone();
        }

        Dictionary<string, object?> Obj(JsonElement element) =>
            (Dictionary<string, object?>)SaveLoad.FromJsonElement(element)!;

        Test("party roster add, leader reassignment, and capacity", () =>
        {
            var party = Party.NewParty(maxSize: 2, seals: 1);
            Party.AddMember(party, PartyMember.FromDict(Member("vess", "Vess", "front")));
            Party.AddMember(party, PartyMember.FromDict(Member("anael", "Anael", "rear")));
            Eq("vess", party.LeaderId);
            ThrowsCode(() => Party.AddMember(party, PartyMember.FromDict(Member("cassian", "Cassian", "mid"))), "party_full");
            ThrowsCode(() => Party.AddMember(party, PartyMember.FromDict(Member("vess", "Other", "mid"))), "duplicate_member");
            Party.SetLeader(party, "anael");
            Eq("anael", party.LeaderId);
            var removed = Party.RemoveMember(party, "anael");
            True((bool)removed["leader_reassigned"]!);
            Eq("vess", party.LeaderId);
            Party.RemoveMember(party, "vess");
            True(party.LeaderId is null);
        });

        Test("party formation, swap, seals, and stash transfer", () =>
        {
            var party = Party.NewParty(seals: 2);
            Party.AddMember(party, PartyMember.FromDict(Member("vess", "Vess", "front", inventory: ["field_kit"])));
            Party.AddMember(party, PartyMember.FromDict(Member("anael", "Anael", "rear")));
            Party.SetFormation(party, "anael", "mid");
            Eq("mid", party.MemberById("anael")!.FormationSlot);
            ThrowsCode(() => Party.SetFormation(party, "anael", "flank"), "invalid_formation");
            Party.SwapOrder(party, 0, 1);
            True(party.Members.Select(m => m.Id).SequenceEqual(new[] { "anael", "vess" }));
            Party.AddSeals(party, 3);
            Eq(5, party.Seals);
            Party.SpendSeals(party, 2);
            Eq(3, party.Seals);
            ThrowsCode(() => Party.AddSeals(party, -1), "invalid_seals");
            ThrowsCode(() => Party.SpendSeals(party, 9), "insufficient_seals");
            party.SharedStash.Add("lantern_oil");
            Party.TransferStashItem(party, "lantern_oil", "stash", "anael");
            True(party.MemberById("anael")!.Snapshot.Inventory.Contains("lantern_oil"));
            Party.TransferStashItem(party, "field_kit", "vess", "stash");
            True(party.SharedStash.Contains("field_kit"));
        });

        Test("member snapshot reads character fields", () =>
        {
            var data = GameData.LoadFromDirectory(TestPaths.FindDataDir());
            var character = Character.GenerateCharacter(data, new RandomRng(2), "Hero", "foundry_world", "case_scribe");
            character.Fatigue = 2;
            character.FateCurrent = 1;
            var snap = MemberSnapshot.FromCharacter(character);
            Eq("Hero", snap.Name);
            Eq(2, snap.Fatigue);
            Eq(1, snap.FateCurrent);
            snap.Wounds = Math.Max(1, snap.Wounds - 1);
            snap.ApplyToCharacter(character);
            Eq(snap.Wounds, character.Wounds);
            True(!snap.ToDict().ContainsKey("fate_points"));
            var legacy = MemberSnapshot.FromDict(new Dictionary<string, object?>
            {
                ["name"] = "Hero",
                ["fate_points"] = 3,
            });
            Eq(3, legacy.FateMax);
            Eq(3, legacy.FateCurrent);
        });

        Test("party max size bounds", () =>
        {
            ThrowsCode(() => Party.NewParty(maxSize: 0), "invalid_max_size");
            ThrowsCode(() => Party.NewParty(maxSize: 7), "invalid_max_size");
            Eq(6, Party.NewParty(maxSize: 6).MaxSize);
        });

        Test("assisted test parity fixtures", () =>
        {
            foreach (var fixture in Fixtures().GetProperty("assisted_tests").EnumerateArray())
            {
                var assistants = fixture.GetProperty("qualified_assistants").EnumerateArray().Select(v => v.GetString()!).ToList();
                var result = Party.ResolveAssistedTest(
                    fixture.GetProperty("lead_target").GetInt32(),
                    fixture.GetProperty("roll").GetInt32(),
                    assistants,
                    fixture.TryGetProperty("modifier", out var mod) ? mod.GetInt32() : 0);
                var expected = fixture.GetProperty("expected");
                var id = fixture.GetProperty("id").GetString() ?? "";
                Eq(expected.GetProperty("target").GetInt32(), result.Target, id);
                Eq(expected.GetProperty("success").GetBoolean(), result.Success, id);
                if (expected.TryGetProperty("assist_bonus", out var bonus)) Eq(bonus.GetInt32(), result.AssistBonus, id);
                if (expected.TryGetProperty("assistants_counted", out var counted)) Eq(counted.GetInt32(), result.AssistantsCounted, id);
                if (expected.TryGetProperty("critical_success", out var cs)) Eq(cs.GetBoolean(), result.CriticalSuccess, id);
                if (expected.TryGetProperty("critical_failure", out var cf)) Eq(cf.GetBoolean(), result.CriticalFailure, id);
                if (expected.TryGetProperty("degrees_of_success", out var dos)) Eq(dos.GetInt32(), result.DegreesOfSuccess, id);
                if (expected.TryGetProperty("degrees_of_failure", out var dof)) Eq(dof.GetInt32(), result.DegreesOfFailure, id);
            }
        });

        Test("group test parity fixtures", () =>
        {
            foreach (var fixture in Fixtures().GetProperty("group_tests").EnumerateArray())
            {
                var targets = fixture.GetProperty("member_targets").EnumerateArray().Select(v => v.GetInt32()).ToList();
                var rolls = fixture.GetProperty("rolls").EnumerateArray().Select(v => v.GetInt32()).ToList();
                var result = Party.ResolveGroupTest(targets, rolls, fixture.TryGetProperty("modifier", out var mod) ? mod.GetInt32() : 0);
                var expected = fixture.GetProperty("expected");
                var id = fixture.GetProperty("id").GetString() ?? "";
                Eq(expected.GetProperty("success").GetBoolean(), result.Success, id);
                Eq(expected.GetProperty("pass_count").GetInt32(), result.PassCount, id);
                Eq(expected.GetProperty("required_count").GetInt32(), result.RequiredCount, id);
                if (expected.TryGetProperty("member_count", out var count)) Eq(count.GetInt32(), result.MemberCount, id);
                if (expected.TryGetProperty("net_degrees", out var net)) Eq(net.GetInt32(), result.NetDegrees, id);
                Eq(rolls.Count, result.Members.Count, id);
            }
        });

        Test("rest parity fixtures", () =>
        {
            foreach (var fixture in Fixtures().GetProperty("rest").EnumerateArray())
            {
                var party = CellParty.FromDict(Obj(Fixtures().GetProperty("rest_party")));
                Party.ApplyRest(party, fixture.GetProperty("kind").GetString()!, fixture.GetProperty("tending_success").GetBoolean());
                foreach (var expectedMember in fixture.GetProperty("expected").EnumerateObject())
                {
                    var snap = party.MemberById(expectedMember.Name)!.Snapshot;
                    var expected = expectedMember.Value;
                    var id = $"{fixture.GetProperty("id").GetString()} {expectedMember.Name}";
                    if (expected.TryGetProperty("fatigue", out var fatigue)) Eq(fatigue.GetInt32(), snap.Fatigue, id);
                    if (expected.TryGetProperty("wounds", out var wounds)) Eq(wounds.GetInt32(), snap.Wounds, id);
                    if (expected.TryGetProperty("fate_current", out var fate)) Eq(fate.GetInt32(), snap.FateCurrent, id);
                    if (expected.TryGetProperty("fate_max", out var fateMax)) Eq(fateMax.GetInt32(), snap.FateMax, id);
                }
            }
        });

        Test("invalid rest and group tests throw", () =>
        {
            var party = CellParty.FromDict(Obj(Fixtures().GetProperty("rest_party")));
            ThrowsCode(() => Party.ApplyRest(party, "camp"), "invalid_rest");
            ThrowsCode(() => Party.ResolveGroupTest([40], [10, 20]), "mismatched_rolls");
            ThrowsCode(() => Party.ResolveGroupTest([], []), "empty_group");
        });

        Test("canonical json samples and save checksum fixture", () =>
        {
            foreach (var sample in Fixtures().GetProperty("canonical_samples").EnumerateArray())
            {
                var value = SaveLoad.FromJsonElement(sample.GetProperty("value"));
                Eq(sample.GetProperty("canonical").GetString(), SaveLoad.CanonicalJson(value), sample.GetProperty("id").GetString() ?? "");
            }
            var save = Fixtures().GetProperty("save");
            var payload = Obj(save.GetProperty("payload"));
            Eq(save.GetProperty("canonical_payload").GetString(), SaveLoad.CanonicalJson(payload));
            Eq(save.GetProperty("checksum").GetString(), SaveLoad.PayloadChecksum(payload));
            var envelope = SaveLoad.SerializeSave(
                save.GetProperty("campaign_id").GetString()!,
                save.GetProperty("slot_name").GetString()!,
                save.GetProperty("saved_at_utc").GetString()!,
                payload);
            Eq(save.GetProperty("checksum").GetString(), SaveLoad.Str(envelope, "checksum"));
            var loaded = SaveLoad.DeserializeSave(envelope);
            Eq(save.GetProperty("checksum").GetString(), SaveLoad.Str(loaded, "checksum"));
            Eq("vess", ((CellParty)loaded["party"]!).LeaderId);
            var investigation = (Dictionary<string, object?>)((Dictionary<string, object?>)loaded["payload"]!)["investigation_state"]!;
            Eq(42, SaveLoad.Int(investigation, "subtlety"));
            var influence = (Dictionary<string, object?>)investigation["influence"]!;
            Eq(30, Convert.ToInt32(influence["anael"]));
        });

        Test("save text round trip keeps checksum", () =>
        {
            var save = Fixtures().GetProperty("save");
            var payload = Obj(save.GetProperty("payload"));
            var envelope = SaveLoad.SerializeSave(
                save.GetProperty("campaign_id").GetString()!,
                save.GetProperty("slot_name").GetString()!,
                save.GetProperty("saved_at_utc").GetString()!,
                payload);
            var loaded = SaveLoad.DeserializeSave(SaveLoad.CanonicalJson(envelope));
            var again = SaveLoad.SerializeSave(
                SaveLoad.Str(loaded, "campaign_id"),
                SaveLoad.Str(loaded, "slot_name"),
                SaveLoad.Str(loaded, "saved_at_utc"),
                (Dictionary<string, object?>)loaded["payload"]!);
            Eq(SaveLoad.Str(envelope, "checksum"), SaveLoad.Str(again, "checksum"));
        });

        Test("save validation errors", () =>
        {
            ThrowsSave(() => SaveLoad.DeserializeSave("{not json"), "malformed_json");
            ThrowsSave(() => SaveLoad.DeserializeSave(new Dictionary<string, object?> { ["schema_version"] = 1, ["campaign_id"] = "x" }), "missing_field");
            ThrowsSave(() => SaveLoad.MigrateSaveData(new Dictionary<string, object?> { ["schema_version"] = 3, ["payload"] = new Dictionary<string, object?>() }), "unsupported_schema");
            var save = Fixtures().GetProperty("save");
            var envelope = SaveLoad.SerializeSave(
                save.GetProperty("campaign_id").GetString()!,
                save.GetProperty("slot_name").GetString()!,
                save.GetProperty("saved_at_utc").GetString()!,
                Obj(save.GetProperty("payload")));
            envelope["checksum"] = new string('0', 64);
            ThrowsSave(() => SaveLoad.DeserializeSave(envelope), "checksum_mismatch");
        });

        Test("legacy v0 migration parity fixture", () =>
        {
            var migrated = SaveLoad.MigrateSaveData(Obj(Fixtures().GetProperty("legacy_v0")));
            var expected = Fixtures().GetProperty("migrated_v2");
            var hop = Fixtures().GetProperty("migrated_v1");
            Eq(2, SaveLoad.Int(migrated, "schema_version"));
            Eq(expected.GetProperty("checksum").GetString(), SaveLoad.Str(migrated, "checksum"));
            var party = (Dictionary<string, object?>)((Dictionary<string, object?>)migrated["payload"]!)["party"]!;
            Eq(hop.GetProperty("seals").GetInt32(), SaveLoad.Int(party, "seals"));
            var ids = ((List<object?>)party["members"]!).Select(m => SaveLoad.Str((Dictionary<string, object?>)m!, "id")).ToList();
            True(ids.SequenceEqual(hop.GetProperty("member_ids").EnumerateArray().Select(v => v.GetString()!)));
            Eq(hop.GetProperty("leader_id").GetString(), SaveLoad.Str(party, "leader_id"));
            Eq(expected.GetProperty("canonical_payload").GetString(), SaveLoad.CanonicalJson(migrated["payload"]));
            var loaded = SaveLoad.DeserializeSave(Obj(Fixtures().GetProperty("legacy_v0")));
            Eq(expected.GetProperty("checksum").GetString(), SaveLoad.Str(loaded, "checksum"));
            Eq(7, ((CellParty)loaded["party"]!).Seals);
            Eq(2, SaveLoad.Int(loaded, "schema_version"));
        });

        Test("legacy v1 migration lifts campaign and shell", () =>
        {
            var migrated = SaveLoad.MigrateSaveData(Obj(Fixtures().GetProperty("legacy_v1")));
            var expected = Fixtures().GetProperty("migrated_v2_from_v1");
            Eq(2, SaveLoad.Int(migrated, "schema_version"));
            Eq(expected.GetProperty("checksum").GetString(), SaveLoad.Str(migrated, "checksum"));
            Eq(expected.GetProperty("canonical_payload").GetString(), SaveLoad.CanonicalJson(migrated["payload"]));
            var payload = (Dictionary<string, object?>)migrated["payload"]!;
            Eq(SaveLoad.CanonicalJson(SaveLoad.FromJsonElement(expected.GetProperty("campaign"))), SaveLoad.CanonicalJson(payload["campaign"]));
            Eq(SaveLoad.CanonicalJson(SaveLoad.FromJsonElement(expected.GetProperty("shell"))), SaveLoad.CanonicalJson(payload["shell"]));
            Eq(SaveLoad.CanonicalJson(SaveLoad.FromJsonElement(expected.GetProperty("encounter_log"))), SaveLoad.CanonicalJson(payload["encounter_log"]));
            var loaded = SaveLoad.DeserializeSave(Obj(Fixtures().GetProperty("legacy_v1")));
            Eq(2, SaveLoad.Int(loaded, "schema_version"));
            var loadedPayload = (Dictionary<string, object?>)loaded["payload"]!;
            Eq("emberreach", SaveLoad.Str((Dictionary<string, object?>)loadedPayload["campaign"]!, "campaign_id"));
            Eq(3, SaveLoad.Int((Dictionary<string, object?>)loadedPayload["shell"]!, "rng_calls"));
        });

        Test("v2 save round trip is byte identical", () =>
        {
            var save = Fixtures().GetProperty("save");
            var envelope = SaveLoad.SerializeSave(
                save.GetProperty("campaign_id").GetString()!,
                save.GetProperty("slot_name").GetString()!,
                save.GetProperty("saved_at_utc").GetString()!,
                Obj(save.GetProperty("payload")));
            var text = SaveLoad.CanonicalJson(envelope);
            var loaded = SaveLoad.DeserializeSave(text);
            var again = SaveLoad.SerializeSave(
                SaveLoad.Str(loaded, "campaign_id"),
                SaveLoad.Str(loaded, "slot_name"),
                SaveLoad.Str(loaded, "saved_at_utc"),
                (Dictionary<string, object?>)loaded["payload"]!);
            Eq(text, SaveLoad.CanonicalJson(again));
        });

        Test("slot name validation", () =>
        {
            foreach (var name in Fixtures().GetProperty("valid_slots").EnumerateArray())
                Eq(name.GetString(), SaveLoad.ValidateSlotName(name.GetString()!));
            foreach (var name in Fixtures().GetProperty("invalid_slots").EnumerateArray())
                ThrowsSave(() => SaveLoad.ValidateSlotName(name.GetString() ?? ""), "invalid_slot");
        });

        Test("disk slot round trip", () =>
        {
            var save = Fixtures().GetProperty("save");
            var envelope = SaveLoad.SerializeSave(
                save.GetProperty("campaign_id").GetString()!,
                save.GetProperty("slot_name").GetString()!,
                save.GetProperty("saved_at_utc").GetString()!,
                Obj(save.GetProperty("payload")));
            var tmp = Path.Combine(Path.GetTempPath(), "lanternfall-party-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tmp);
            try
            {
                var written = SaveLoad.SaveSlot(tmp, "slot_a", envelope);
                True((bool)written["ok"]!, written.GetValueOrDefault("error")?.ToString() ?? "");
                var listed = SaveLoad.ListSlots(tmp);
                True(((List<object?>)listed["slots"]!).Select(v => v?.ToString()).SequenceEqual(new[] { "slot_a" }));
                var loaded = SaveLoad.LoadSlot(tmp, "slot_a");
                True((bool)loaded["ok"]!, loaded.GetValueOrDefault("error")?.ToString() ?? "");
                Eq(save.GetProperty("checksum").GetString(), SaveLoad.Str(loaded, "checksum"));
                var blocked = SaveLoad.SaveSlot(tmp, "../escape", envelope);
                True(!(bool)blocked["ok"]!);
                Eq("invalid_slot", blocked["code"]?.ToString());
                var missing = SaveLoad.LoadSlot(tmp, "nope");
                True(!(bool)missing["ok"]!);
                True((bool)SaveLoad.DeleteSlot(tmp, "slot_a")["ok"]!);
                Eq(0, ((List<object?>)SaveLoad.ListSlots(tmp)["slots"]!).Count);
            }
            finally
            {
                if (Directory.Exists(tmp)) Directory.Delete(tmp, true);
            }
        });

        Test("default investigation state has subtlety and influence", () =>
        {
            var state = SaveLoad.DefaultInvestigationState();
            Eq(50, SaveLoad.Int(state, "subtlety"));
            True(state["influence"] is Dictionary<string, object?>);
            True(state.ContainsKey("clues") && state.ContainsKey("leads"));
            Eq(2, SaveLoad.CurrentSchemaVersion);
        });

        return tests;
    }

    static Dictionary<string, object?> Member(string id, string name, string slot, List<string>? inventory = null) => new()
    {
        ["id"] = id,
        ["name"] = name,
        ["role"] = "acolyte",
        ["formation_slot"] = slot,
        ["active"] = true,
        ["snapshot"] = new Dictionary<string, object?>
        {
            ["name"] = name,
            ["max_wounds"] = 12,
            ["wounds"] = 12,
            ["fatigue"] = 0,
            ["fate_max"] = 2,
            ["fate_current"] = 2,
            ["inventory"] = (inventory ?? []).Cast<object?>().ToList(),
        },
    };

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
        catch (PartyException ex) when (ex.Code == code) { return; }
        throw new InvalidOperationException($"expected PartyException {code}");
    }

    static void ThrowsSave(Action body, string code)
    {
        try { body(); }
        catch (SaveLoadException ex) when (ex.Code == code) { return; }
        throw new InvalidOperationException($"expected SaveLoadException {code}");
    }
}

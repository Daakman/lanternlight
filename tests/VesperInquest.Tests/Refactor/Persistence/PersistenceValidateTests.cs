using VesperInquest.Core;

static class PersistenceValidateTests
{
    public static List<(string Name, Action Body)> RunAll()
    {
        var tests = new List<(string, Action)>();
        void Test(string name, Action body) => tests.Add((name, body));

        void MutateParty(Action<Dictionary<string, object?>> mutate, string code, string message)
        {
            var party = PersistenceTestSupport.ValidParty();
            mutate(party);
            PersistenceTestSupport.ThrowsCode(
                () => SaveLoad.DeserializeSave(PersistenceTestSupport.ValidEnvelope(party)),
                code, message);
        }

        Test("Persistence-INV-19 DeserializeSave rebuilds party and returns recomputed checksum", () =>
        {
            var envelope = PersistenceTestSupport.ValidEnvelope();
            var loaded = SaveLoad.DeserializeSave(envelope);
            PersistenceTestSupport.True(loaded["party"] is RetinueParty);
            var payload = (Dictionary<string, object?>)loaded["payload"]!;
            PersistenceTestSupport.Eq(SaveLoad.PayloadChecksum(envelope["payload"]!), SaveLoad.Str(loaded, "checksum"));
            PersistenceTestSupport.True(payload["party"] is Dictionary<string, object?>);
            PersistenceTestSupport.Eq(1, ((RetinueParty)loaded["party"]!).Members.Count);
        });

        Test("Persistence-INV-20 party range table at boundaries", () =>
        {
            foreach (var size in new[] { 1, 4, 6 })
            {
                var loaded = SaveLoad.DeserializeSave(PersistenceTestSupport.ValidEnvelope(
                    PersistenceTestSupport.ValidParty(members: 1, maxSize: size)));
                PersistenceTestSupport.Eq(size, ((RetinueParty)loaded["party"]!).MaxSize);
            }
            MutateParty(p => p["max_size"] = 0, "invalid_party", "max_size must be 1..6");
            MutateParty(p => p["max_size"] = 7, "invalid_party", "max_size must be 1..6");
            PersistenceTestSupport.ThrowsCode(
                () => SaveLoad.DeserializeSave(PersistenceTestSupport.ValidEnvelope(PersistenceTestSupport.ValidParty(members: 0))),
                "invalid_party", "party size must be 1..6");
            var six = SaveLoad.DeserializeSave(PersistenceTestSupport.ValidEnvelope(PersistenceTestSupport.ValidParty(members: 6, maxSize: 6)));
            PersistenceTestSupport.Eq(6, ((RetinueParty)six["party"]!).Members.Count);
            PersistenceTestSupport.ThrowsCode(
                () => SaveLoad.DeserializeSave(PersistenceTestSupport.ValidEnvelope(PersistenceTestSupport.ValidParty(members: 7, maxSize: 6))),
                "invalid_party", "party size must be 1..6");

            MutateParty(p => PersistenceTestSupport.SnapshotOf(p)["crowns"] = -1, "invalid_party", "crowns must be >= 0");
            MutateParty(p => PersistenceTestSupport.SnapshotOf(p)["max_wounds"] = 0, "invalid_party", "max_wounds must be 1..100");
            MutateParty(p => PersistenceTestSupport.SnapshotOf(p)["max_wounds"] = 101, "invalid_party", "max_wounds must be 1..100");
            MutateParty(p =>
            {
                PersistenceTestSupport.SnapshotOf(p)["max_wounds"] = 10;
                PersistenceTestSupport.SnapshotOf(p)["wounds"] = 11;
            }, "invalid_party", "wounds must be 0..max_wounds");
            MutateParty(p => PersistenceTestSupport.SnapshotOf(p)["wounds"] = -1, "invalid_party", "wounds must be 0..max_wounds");
            var zeroWounds = PersistenceTestSupport.ValidParty();
            PersistenceTestSupport.SnapshotOf(zeroWounds)["wounds"] = 0;
            PersistenceTestSupport.Eq(0, ((RetinueParty)SaveLoad.DeserializeSave(PersistenceTestSupport.ValidEnvelope(zeroWounds))["party"]!).Members[0].Snapshot.Wounds);

            MutateParty(p => PersistenceTestSupport.SnapshotOf(p)["sway"] = -1, "invalid_party", "sway must be 0..100");
            MutateParty(p => PersistenceTestSupport.SnapshotOf(p)["sway"] = 101, "invalid_party", "sway must be 0..100");
            foreach (var sway in new[] { 0, 100 })
            {
                var party = PersistenceTestSupport.ValidParty();
                PersistenceTestSupport.SnapshotOf(party)["sway"] = sway;
                PersistenceTestSupport.Eq(sway, ((RetinueParty)SaveLoad.DeserializeSave(PersistenceTestSupport.ValidEnvelope(party))["party"]!).Members[0].Snapshot.Sway);
            }

            MutateParty(p =>
            {
                var chars = (Dictionary<string, object?>)PersistenceTestSupport.SnapshotOf(p)["characteristics"]!;
                chars["mel"] = 0;
            }, "invalid_party", "characteristics must be 1..100");
            MutateParty(p =>
            {
                var chars = (Dictionary<string, object?>)PersistenceTestSupport.SnapshotOf(p)["characteristics"]!;
                chars["mel"] = 101;
            }, "invalid_party", "characteristics must be 1..100");
            foreach (var value in new[] { 1, 100 })
            {
                var party = PersistenceTestSupport.ValidParty();
                ((Dictionary<string, object?>)PersistenceTestSupport.SnapshotOf(party)["characteristics"]!)["mel"] = value;
                PersistenceTestSupport.Eq(value, ((RetinueParty)SaveLoad.DeserializeSave(PersistenceTestSupport.ValidEnvelope(party))["party"]!).Members[0].Snapshot.Characteristics["mel"]);
            }

            MutateParty(p => PersistenceTestSupport.SnapshotOf(p)["corruption"] = 101, "invalid_party", "corruption must be 0..100");
            MutateParty(p => PersistenceTestSupport.SnapshotOf(p)["fracture"] = -1, "invalid_party", "fracture must be 0..100");
            MutateParty(p => PersistenceTestSupport.SnapshotOf(p)["sparks_max"] = 21, "invalid_party", "Lantern-Spark values are out of range");
            MutateParty(p =>
            {
                PersistenceTestSupport.SnapshotOf(p)["sparks_max"] = 2;
                PersistenceTestSupport.SnapshotOf(p)["sparks_current"] = 3;
            }, "invalid_party", "Lantern-Spark values are out of range");
            MutateParty(p => PersistenceTestSupport.SnapshotOf(p)["xp"] = -1, "invalid_party", "xp values must be >= 0");
            MutateParty(p => PersistenceTestSupport.SnapshotOf(p)["career_rank"] = 0, "invalid_party", "career_rank must be 1..20");
            MutateParty(p => PersistenceTestSupport.SnapshotOf(p)["career_rank"] = 21, "invalid_party", "career_rank must be 1..20");
            MutateParty(p =>
            {
                var members = (List<object?>)p["members"]!;
                ((Dictionary<string, object?>)members[0]!)["id"] = "  ";
            }, "invalid_party", "member id is required");
            MutateParty(p =>
            {
                var members = (List<object?>)p["members"]!;
                members.Add(members[0]);
            }, "invalid_party", "member ids must be unique");
        });

        Test("Persistence-INV-20 FromDict clamps seals and repairs leader before range check", () =>
        {
            var seals = PersistenceTestSupport.ValidParty(seals: -3);
            var loadedSeals = (RetinueParty)SaveLoad.DeserializeSave(PersistenceTestSupport.ValidEnvelope(seals))["party"]!;
            PersistenceTestSupport.Eq(0, loadedSeals.Seals);
            var leader = PersistenceTestSupport.ValidParty();
            leader["leader_id"] = "nobody";
            var loadedLeader = (RetinueParty)SaveLoad.DeserializeSave(PersistenceTestSupport.ValidEnvelope(leader))["party"]!;
            PersistenceTestSupport.Eq("member_1", loadedLeader.LeaderId);
        });

        Test("Persistence-INV-21 encounter_log and shell rng bounds", () =>
        {
            foreach (var calls in new[] { 0, 1, 250000 })
            {
                var log = new List<object?> { new Dictionary<string, object?> { ["rng_calls"] = calls } };
                var loaded = SaveLoad.DeserializeSave(PersistenceTestSupport.ValidEnvelope(encounterLog: log));
                PersistenceTestSupport.Eq(2, SaveLoad.Int(loaded, "schema_version"));
            }
            PersistenceTestSupport.ThrowsCode(
                () => SaveLoad.DeserializeSave(PersistenceTestSupport.ValidEnvelope(
                    encounterLog: [new Dictionary<string, object?> { ["rng_calls"] = -1 }])),
                "invalid_save", "rng_calls must be 0..250000");
            PersistenceTestSupport.ThrowsCode(
                () => SaveLoad.DeserializeSave(PersistenceTestSupport.ValidEnvelope(
                    encounterLog: [new Dictionary<string, object?> { ["rng_calls"] = 250001 }])),
                "invalid_save", "rng_calls must be 0..250000");

            foreach (var calls in new[] { 0, 250000 })
            {
                var loaded = SaveLoad.DeserializeSave(PersistenceTestSupport.ValidEnvelope(
                    shell: new Dictionary<string, object?> { ["rng_calls"] = calls }));
                PersistenceTestSupport.Eq(2, SaveLoad.Int(loaded, "schema_version"));
            }
            PersistenceTestSupport.ThrowsCode(
                () => SaveLoad.DeserializeSave(PersistenceTestSupport.ValidEnvelope(
                    shell: new Dictionary<string, object?> { ["rng_calls"] = -1 })),
                "invalid_save", "rng_calls must be 0..250000");
            PersistenceTestSupport.ThrowsCode(
                () => SaveLoad.DeserializeSave(PersistenceTestSupport.ValidEnvelope(
                    shell: new Dictionary<string, object?> { ["rng_calls"] = 250001 })),
                "invalid_save", "rng_calls must be 0..250000");

            foreach (var state in new object[] { 0, 1, uint.MaxValue })
            {
                var loaded = SaveLoad.DeserializeSave(PersistenceTestSupport.ValidEnvelope(
                    shell: new Dictionary<string, object?> { ["rng_state"] = state is uint u ? (long)u : Convert.ToInt64(state) }));
                PersistenceTestSupport.Eq(2, SaveLoad.Int(loaded, "schema_version"));
            }
            PersistenceTestSupport.ThrowsCode(
                () => SaveLoad.DeserializeSave(PersistenceTestSupport.ValidEnvelope(
                    shell: new Dictionary<string, object?> { ["rng_state"] = -1L })),
                "invalid_save", $"rng_state must be 0..{uint.MaxValue}");
            PersistenceTestSupport.ThrowsCode(
                () => SaveLoad.DeserializeSave(PersistenceTestSupport.ValidEnvelope(
                    shell: new Dictionary<string, object?> { ["rng_state"] = (long)uint.MaxValue + 1 })),
                "invalid_save", $"rng_state must be 0..{uint.MaxValue}");
        });

        Test("Persistence-DeserializeSave missing campaign or shell dict fails missing_field", () =>
        {
            var envelope = PersistenceTestSupport.ValidEnvelope();
            var payload = (Dictionary<string, object?>)envelope["payload"]!;
            payload.Remove("campaign");
            envelope["checksum"] = SaveLoad.PayloadChecksum(payload);
            PersistenceTestSupport.ThrowsCode(() => SaveLoad.DeserializeSave(envelope), "missing_field");
        });

        return tests;
    }
}

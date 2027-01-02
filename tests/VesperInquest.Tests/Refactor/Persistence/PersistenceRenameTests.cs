using VesperInquest.Core;

static class PersistenceRenameTests
{
    public static List<(string Name, Action Body)> RunAll()
    {
        var tests = new List<(string, Action)>();
        void Test(string name, Action body) => tests.Add((name, body));

        Test("Persistence-INV-14 current key wins when both legacy and current keys exist", () =>
        {
            var snapshot = PersistenceTestSupport.ValidSnapshot();
            snapshot["fate_max"] = 1;
            snapshot["sparks_max"] = 4;
            snapshot["fate_current"] = 1;
            snapshot["sparks_current"] = 3;
            snapshot["insanity"] = 9;
            snapshot["fracture"] = 2;
            snapshot["influence"] = 11;
            snapshot["sway"] = 40;
            snapshot["ws"] = 10;
            var chars = (Dictionary<string, object?>)snapshot["characteristics"]!;
            chars["ws"] = 12;
            chars["mel"] = 44;
            var party = PersistenceTestSupport.ValidParty();
            var target = PersistenceTestSupport.SnapshotOf(party);
            target.Clear();
            foreach (var pair in snapshot) target[pair.Key] = pair.Value;
            var loaded = SaveLoad.DeserializeSave(PersistenceTestSupport.ValidEnvelope(party));
            var snap = ((RetinueParty)loaded["party"]!).Members[0].Snapshot;
            PersistenceTestSupport.Eq(4, snap.SparksMax);
            PersistenceTestSupport.Eq(3, snap.SparksCurrent);
            PersistenceTestSupport.Eq(2, snap.Fracture);
            PersistenceTestSupport.Eq(40, snap.Sway);
            PersistenceTestSupport.Eq(44, snap.Characteristics["mel"]);
            var shell = new Dictionary<string, object?>
            {
                ["fate_declined"] = new List<object?> { "legacy" },
                ["sparks_declined"] = new List<object?> { "current" },
                ["pending_fate_member"] = "legacy_member",
                ["pending_sparks_member"] = "current_member",
            };
            var loadedShell = (Dictionary<string, object?>)((Dictionary<string, object?>)
                SaveLoad.DeserializeSave(PersistenceTestSupport.ValidEnvelope(shell: shell))["payload"]!)["shell"]!;
            PersistenceTestSupport.Eq("current",
                Convert.ToString(((List<object?>)loadedShell["sparks_declined"]!)[0]));
            PersistenceTestSupport.Eq("current_member", SaveLoad.Str(loadedShell, "pending_sparks_member"));
            PersistenceTestSupport.True(!loadedShell.ContainsKey("fate_declined"));
            PersistenceTestSupport.True(!loadedShell.ContainsKey("pending_fate_member"));
        });

        Test("Persistence-INV-15 legacy id rename is exact-string only and prose is never rewritten", () =>
        {
            var campaign = new Dictionary<string, object?>
            {
                ["campaign_id"] = "emberreach_arc",
                ["flag"] = "cell_exposed",
                ["prose"] = "the cell_exposed banner stays",
                ["nested"] = new List<object?> { "cell_burned", "not cell_burned" },
            };
            var loaded = SaveLoad.DeserializeSave(PersistenceTestSupport.ValidEnvelope(campaign: campaign));
            var restored = (Dictionary<string, object?>)((Dictionary<string, object?>)loaded["payload"]!)["campaign"]!;
            PersistenceTestSupport.Eq("retinue_exposed", SaveLoad.Str(restored, "flag"));
            PersistenceTestSupport.Eq("the cell_exposed banner stays", SaveLoad.Str(restored, "prose"));
            var nested = (List<object?>)restored["nested"]!;
            PersistenceTestSupport.Eq("retinue_burned", Convert.ToString(nested[0]));
            PersistenceTestSupport.Eq("not cell_burned", Convert.ToString(nested[1]));
        });

        Test("Persistence-INV-16 homeworld ids remap only on homeworld_id or homeworld keys", () =>
        {
            var snapshot = PersistenceTestSupport.ValidSnapshot();
            snapshot["homeworld_id"] = "feral_world";
            snapshot["career_id"] = "feral_world";
            var party = PersistenceTestSupport.ValidParty();
            var target = PersistenceTestSupport.SnapshotOf(party);
            target.Clear();
            foreach (var pair in snapshot) target[pair.Key] = pair.Value;
            var campaign = new Dictionary<string, object?>
            {
                ["homeworld"] = "voidborn",
                ["label"] = "voidborn",
            };
            var loaded = SaveLoad.DeserializeSave(PersistenceTestSupport.ValidEnvelope(party, campaign: campaign));
            var snap = ((RetinueParty)loaded["party"]!).Members[0].Snapshot;
            PersistenceTestSupport.Eq("bracken_world", snap.HomeworldId);
            var restoredCampaign = (Dictionary<string, object?>)((Dictionary<string, object?>)loaded["payload"]!)["campaign"]!;
            PersistenceTestSupport.Eq("shipborn", SaveLoad.Str(restoredCampaign, "homeworld"));
            PersistenceTestSupport.Eq("voidborn", SaveLoad.Str(restoredCampaign, "label"));
            var restoredSnap = PersistenceTestSupport.SnapshotOf(
                (Dictionary<string, object?>)((Dictionary<string, object?>)loaded["payload"]!)["party"]!);
            PersistenceTestSupport.Eq("feral_world", SaveLoad.Str(restoredSnap, "career_id"));
        });

        Test("Persistence-legacy investigation keys discretion and sway rename on deserialize", () =>
        {
            var envelope = PersistenceTestSupport.ValidEnvelope();
            var payload = (Dictionary<string, object?>)envelope["payload"]!;
            payload["investigation_state"] = new Dictionary<string, object?>
            {
                ["subtlety"] = 33,
                ["influence"] = new Dictionary<string, object?>(),
                ["clues"] = new List<object?>(),
                ["leads"] = new List<object?>(),
                ["heat_events"] = new List<object?>(),
                ["heat"] = 0,
                ["clock"] = 0,
                ["case_id"] = "",
                ["conclusion_lead_id"] = "",
                ["required_lead_ids"] = new List<object?>(),
            };
            envelope["checksum"] = SaveLoad.PayloadChecksum(payload);
            var loaded = SaveLoad.DeserializeSave(envelope);
            var investigation = (Dictionary<string, object?>)((Dictionary<string, object?>)loaded["payload"]!)["investigation_state"]!;
            PersistenceTestSupport.Eq(33, SaveLoad.Int(investigation, "discretion"));
            PersistenceTestSupport.True(investigation.ContainsKey("sway"));
            PersistenceTestSupport.True(!investigation.ContainsKey("subtlety"));
            PersistenceTestSupport.True(!investigation.ContainsKey("influence"));
        });

        return tests;
    }
}

using VesperInquest.Core;

namespace VesperInquest.Tests.Refactor.Entities;

static class EntitiesRosterTests
{
    public static List<(string Name, Action Body)> RunAll()
    {
        var tests = new List<(string, Action)>();
        void Test(string name, Action body) => tests.Add((name, body));

        Test("Entities-INV-14 NewParty accepts maxSize 1..6 and seals >= 0", () =>
        {
            EntitiesKit.Eq(1, Party.MinPartySize);
            EntitiesKit.Eq(6, Party.MaxPartySize);
            EntitiesKit.Eq(4, Party.DefaultPartySize);
            foreach (var size in new[] { 1, 4, 6 })
                EntitiesKit.Eq(size, Party.NewParty(size, 0).MaxSize);
            EntitiesKit.Eq(3, Party.NewParty(seals: 3).Seals);
            EntitiesKit.Eq("", Party.NewParty(notes: null!).Notes);
            var sizeEx = EntitiesKit.ThrowsCode<PartyException>(() => Party.NewParty(0), "invalid_max_size");
            EntitiesKit.Eq("max_size must be 1..6", sizeEx.Message);
            EntitiesKit.ThrowsCode<PartyException>(() => Party.NewParty(7), "invalid_max_size");
            var sealEx = EntitiesKit.ThrowsCode<PartyException>(() => Party.NewParty(seals: -1), "invalid_seals");
            EntitiesKit.Eq("seals must be >= 0", sealEx.Message);
        });

        Test("Entities-INV-15 roster ids unique and non-empty", () =>
        {
            var party = Party.NewParty(maxSize: 2);
            var added = Party.AddMember(party, EntitiesKit.Recruit("vale", "Vale", "front"));
            EntitiesKit.Eq(true, added["ok"]);
            EntitiesKit.Eq("vale", added["member_id"]);
            EntitiesKit.Eq("vale", added["leader_id"]);
            EntitiesKit.Eq(1, added["size"]);
            var missing = EntitiesKit.ThrowsCode<PartyException>(() => Party.AddMember(party, EntitiesKit.Recruit("", "X")), "invalid_member");
            EntitiesKit.Eq("member id is required", missing.Message);
            var dup = EntitiesKit.ThrowsCode<PartyException>(() => Party.AddMember(party, EntitiesKit.Recruit("vale", "Other")), "duplicate_member");
            EntitiesKit.Eq("member vale is already on the roster", dup.Message);
            Party.AddMember(party, EntitiesKit.Recruit("bren", "Bren"));
            var full = EntitiesKit.ThrowsCode<PartyException>(() => Party.AddMember(party, EntitiesKit.Recruit("holt", "Holt")), "party_full");
            EntitiesKit.Eq("party is full (2)", full.Message);
        });

        Test("Entities-INV-16 formation slots are exactly front, mid, rear", () =>
        {
            EntitiesKit.Seq(["front", "mid", "rear"], Party.FormationSlots);
            var party = Party.NewParty();
            Party.AddMember(party, EntitiesKit.Recruit("vale", "Vale"));
            EntitiesKit.Eq("mid", party.Members[0].FormationSlot);
            Party.SetFormation(party, "vale", "rear");
            EntitiesKit.Eq("rear", party.Members[0].FormationSlot);
            var bad = EntitiesKit.ThrowsCode<PartyException>(() => Party.SetFormation(party, "vale", "flank"), "invalid_formation");
            EntitiesKit.Eq("formation_slot must be one of front/mid/rear", bad.Message);
        });

        Test("Entities-INV-17 first member leads; removing leader assigns Members[0] or null", () =>
        {
            var party = Party.NewParty();
            Party.AddMember(party, EntitiesKit.Recruit("vale", "Vale", "front"));
            Party.AddMember(party, EntitiesKit.Recruit("bren", "Bren", "mid"));
            EntitiesKit.Eq("vale", party.LeaderId);
            Party.SetLeader(party, "bren");
            var removed = Party.RemoveMember(party, "bren");
            EntitiesKit.Eq(true, removed["leader_reassigned"]);
            EntitiesKit.Eq("vale", party.LeaderId);
            Party.RemoveMember(party, "vale");
            EntitiesKit.True(party.LeaderId is null);
            EntitiesKit.Eq(-1, party.IndexOf("vale"));
            EntitiesKit.True(party.MemberById("vale") is null);
        });

        Test("Entities-INV-18 party FromDict repairs missing leader and clamps seals", () =>
        {
            var hydrated = RetinueParty.FromDict(new Dictionary<string, object?>
            {
                ["leader_id"] = "missing",
                ["seals"] = -4,
                ["members"] = new List<object?>
                {
                    new Dictionary<string, object?> { ["id"] = "vale", ["name"] = "Vale" },
                    new Dictionary<string, object?> { ["id"] = "bren", ["name"] = "Bren" },
                },
            });
            EntitiesKit.Eq("vale", hydrated.LeaderId);
            EntitiesKit.Eq(0, hydrated.Seals);
            var nullLeader = RetinueParty.FromDict(new Dictionary<string, object?>
            {
                ["members"] = new List<object?> { new Dictionary<string, object?> { ["id"] = "holt", ["name"] = "Holt" } },
            });
            EntitiesKit.Eq("holt", nullLeader.LeaderId);
            var empty = RetinueParty.FromDict(null);
            EntitiesKit.True(empty.LeaderId is null);
            EntitiesKit.Eq(4, empty.MaxSize);
        });

        Test("Entities-INV-19 INV-57 assist cap 2 bonus +10 max +20; preserved bug B21, fix later", () =>
        {
            EntitiesKit.Eq(10, Party.AssistBonusPer);
            EntitiesKit.Eq(2, Party.AssistCap);
            EntitiesKit.Eq(20, Party.AssistBonusMax);
            var none = Party.ResolveAssistedTest(50, 50);
            EntitiesKit.Eq(0, none.AssistantsCounted);
            EntitiesKit.Eq(0, none.AssistBonus);
            EntitiesKit.Eq(50, none.Target);
            EntitiesKit.Eq(true, none.Success);
            var one = Party.ResolveAssistedTest(50, 51, 1);
            EntitiesKit.Eq(1, one.AssistantsCounted);
            EntitiesKit.Eq(10, one.AssistBonus);
            EntitiesKit.Eq(60, one.Target);
            EntitiesKit.Eq(true, one.Success);
            var two = Party.ResolveAssistedTest(50, 70, new[] { "a", "b" });
            EntitiesKit.Eq(2, two.AssistantsCounted);
            EntitiesKit.Eq(20, two.AssistBonus);
            var three = Party.ResolveAssistedTest(50, 71, new object?[] { "a", "b", "c" });
            EntitiesKit.Eq(2, three.AssistantsCounted, "preserved bug B21, fix later");
            EntitiesKit.Eq(20, three.AssistBonus, "preserved bug B21, fix later");
            EntitiesKit.Eq(70, three.Target);
            EntitiesKit.Eq(false, three.Success);
            EntitiesKit.Eq(0, Party.ResolveAssistedTest(40, 1, "bare").AssistantsCounted);
            EntitiesKit.Eq(0, Party.ResolveAssistedTest(40, 1, -3).AssistantsCounted);
            var crit = Party.ResolveAssistedTest(5, 1);
            EntitiesKit.Eq(true, crit.CriticalSuccess);
            var fail = Party.ResolveAssistedTest(100, 100);
            EntitiesKit.Eq(true, fail.CriticalFailure);
            EntitiesKit.Throws<ArgumentOutOfRangeException>(() => Party.ResolveAssistedTest(50, 0));
            EntitiesKit.Throws<ArgumentOutOfRangeException>(() => Party.ResolveAssistedTest(50, 101));
        });

        Test("Entities-INV-20 group test RequiredCount is Ceiling(n/2)", () =>
        {
            var one = Party.ResolveGroupTest([50], [50]);
            EntitiesKit.Eq(1, one.RequiredCount);
            EntitiesKit.Eq(true, one.Success);
            EntitiesKit.Eq(0, one.NetDegrees);
            var two = Party.ResolveGroupTest([50, 50], [50, 51]);
            EntitiesKit.Eq(1, two.RequiredCount);
            EntitiesKit.Eq(1, two.PassCount);
            EntitiesKit.Eq(true, two.Success);
            var three = Party.ResolveGroupTest([50, 50, 50], [50, 51, 51]);
            EntitiesKit.Eq(2, three.RequiredCount);
            EntitiesKit.Eq(1, three.PassCount);
            EntitiesKit.Eq(false, three.Success);
            var four = Party.ResolveGroupTest([40, 40, 40, 40], [1, 1, 100, 100]);
            EntitiesKit.Eq(2, four.RequiredCount);
            EntitiesKit.Eq(2, four.PassCount);
            EntitiesKit.Eq(true, four.Success);
            EntitiesKit.ThrowsCode<PartyException>(() => Party.ResolveGroupTest([1], [1, 2]), "mismatched_rolls");
            EntitiesKit.ThrowsCode<PartyException>(() => Party.ResolveGroupTest([], []), "empty_group");
        });

        Test("Entities-INV-21 INV-22 INV-23 rest skips inactive, heals lightly wounded only", () =>
        {
            var party = Party.NewParty();
            var active = EntitiesKit.Recruit("vale", "Vale");
            active.Snapshot.Fatigue = 2;
            active.Snapshot.Wounds = 8;
            active.Snapshot.MaxWounds = 10;
            active.Snapshot.SparksCurrent = 0;
            active.Snapshot.SparksMax = 2;
            active.Snapshot.CriticalDamage = 4;
            var idle = EntitiesKit.Recruit("bren", "Bren");
            idle.Active = false;
            idle.Snapshot.Fatigue = 3;
            idle.Snapshot.Wounds = 5;
            idle.Snapshot.MaxWounds = 10;
            Party.AddMember(party, active);
            Party.AddMember(party, idle);
            var shortRest = Party.ApplyRest(party, "short");
            EntitiesKit.Eq("short", shortRest["kind"]);
            EntitiesKit.Eq(1, active.Snapshot.Fatigue);
            EntitiesKit.Eq(3, idle.Snapshot.Fatigue);
            EntitiesKit.Eq(1, ((List<object?>)shortRest["members"]!).Count);

            active.Snapshot.Fatigue = 2;
            var longRest = Party.ApplyRest(party, "long");
            EntitiesKit.Eq(false, longRest["tending_success"]);
            EntitiesKit.Eq(0, active.Snapshot.Fatigue);
            EntitiesKit.Eq(9, active.Snapshot.Wounds);
            EntitiesKit.Eq(2, active.Snapshot.SparksCurrent);
            EntitiesKit.Eq(5, idle.Snapshot.Wounds);

            active.Snapshot.Wounds = 8;
            active.Snapshot.CriticalDamage = 5;
            Party.ApplyRest(party, "long");
            EntitiesKit.Eq(8, active.Snapshot.Wounds, "INV-23 CriticalDamage >= 5 is not LightlyWounded");

            active.Snapshot.Wounds = 8;
            active.Snapshot.CriticalDamage = 0;
            party.Flags.Add("tending_success");
            var tended = Party.ApplyRest(party, "long");
            EntitiesKit.Eq(true, tended["tending_success"]);
            EntitiesKit.Eq(10, active.Snapshot.Wounds);
            EntitiesKit.ThrowsCode<PartyException>(() => Party.ApplyRest(party, "camp"), "invalid_rest");
        });

        Test("Entities-INV-60 TransferStashItem removes first match; null dest throws", () =>
        {
            var party = Party.NewParty();
            var vale = EntitiesKit.Recruit("vale", "Vale");
            vale.Snapshot.Inventory.AddRange(["kit", "kit", "lens"]);
            Party.AddMember(party, vale);
            party.SharedStash.AddRange(["kit", "seal"]);
            var moved = Party.TransferStashItem(party, "kit", "stash", "vale");
            EntitiesKit.Eq("stash", moved["from_holder"]);
            EntitiesKit.Seq(["seal"], party.SharedStash);
            EntitiesKit.Seq(["kit", "kit", "lens", "kit"], vale.Snapshot.Inventory);
            Party.TransferStashItem(party, "lens", "vale", "");
            EntitiesKit.Seq(["seal", "lens"], party.SharedStash);
            EntitiesKit.ThrowsCode<PartyException>(() => Party.TransferStashItem(party, "kit", "vale", null), "invalid_holder");
            EntitiesKit.ThrowsCode<PartyException>(() => Party.TransferStashItem(party, "", "stash", "vale"), "invalid_item");
            var missing = EntitiesKit.ThrowsCode<PartyException>(() => Party.TransferStashItem(party, "nope", "stash", "vale"), "missing_item");
            EntitiesKit.Eq("nope is not held by stash", missing.Message);
        });

        Test("Entities-INV-15 AddMember fills names both ways and seals spend", () =>
        {
            var party = Party.NewParty(seals: 2);
            var blank = new PartyMember { Id = "vale", Snapshot = new MemberSnapshot { Name = "Vale" } };
            Party.AddMember(party, blank);
            EntitiesKit.Eq("Vale", blank.Name);
            var named = new PartyMember { Id = "bren", Name = "Bren" };
            Party.AddMember(party, named);
            EntitiesKit.Eq("Bren", named.Snapshot.Name);
            EntitiesKit.Eq(5, Party.AddSeals(party, 3)["seals"]);
            EntitiesKit.Eq(3, Party.SpendSeals(party, 2)["seals"]);
            EntitiesKit.ThrowsCode<PartyException>(() => Party.AddSeals(party, -1), "invalid_seals");
            EntitiesKit.ThrowsCode<PartyException>(() => Party.SpendSeals(party, -1), "invalid_seals");
            EntitiesKit.ThrowsCode<PartyException>(() => Party.SpendSeals(party, 9), "insufficient_seals");
            Party.SwapOrder(party, 0, 0);
            EntitiesKit.Seq(["vale", "bren"], party.Members.Select(m => m.Id));
            Party.SwapOrder(party, 0, 1);
            EntitiesKit.Seq(["bren", "vale"], party.Members.Select(m => m.Id));
            EntitiesKit.ThrowsCode<PartyException>(() => Party.SwapOrder(party, 0, 9), "invalid_index");
            EntitiesKit.ThrowsCode<PartyException>(() => Party.RemoveMember(party, "nope"), "unknown_member");
        });

        Test("Entities-INV-18 PartyMember FromDict snapshot fallback and defaults", () =>
        {
            var fromSelf = PartyMember.FromDict(new Dictionary<string, object?>
            {
                ["id"] = "vale", ["homeworld_id"] = "lantern_archive", ["name"] = "",
            });
            EntitiesKit.Eq("lantern_archive", fromSelf.Snapshot.HomeworldId);
            EntitiesKit.Eq("acolyte", fromSelf.Role);
            EntitiesKit.Eq("mid", fromSelf.FormationSlot);
            EntitiesKit.Eq(true, fromSelf.Active);
            var inactive = PartyMember.FromDict(new Dictionary<string, object?>
            {
                ["id"] = "bren", ["name"] = "Bren", ["active"] = false, ["role"] = "",
            });
            EntitiesKit.Eq(false, inactive.Active);
            EntitiesKit.Eq("Bren", inactive.Snapshot.Name);
        });

        return tests;
    }
}

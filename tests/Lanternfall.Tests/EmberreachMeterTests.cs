using Lanternfall.Core;

static class EmberreachMeterTests
{
    public static List<(string Name, Action Body)> RunAll()
    {
        var tests = new List<(string, Action)>();
        void Test(string name, Action body) => tests.Add((name, body));

        Test("reduce corruption keeps blights", ReduceCorruptionKeepsBlights);
        Test("reduce insanity keeps disorders", ReduceInsanityKeepsDisorders);
        Test("apply case meters crosses insanity threshold", ApplyCaseMetersCrossesInsanity);
        Test("apply case meters crosses corruption threshold", ApplyCaseMetersCrossesCorruption);
        Test("apply case meters is deterministic", ApplyCaseMetersDeterministic);
        Test("downtime purge and steady use reduce helpers", DowntimeReduceHelpers);
        Test("safe house lists and spends xp", SafeHouseSpendsXp);
        Test("safe house rejects unaffordable and duplicate advances", SafeHouseRejectsBadBuys);
        Test("gameshell spend xp persists across save/load v2", GameShellSpendXpSaveLoad);
        Test("gameshell spend xp keeps zero party/hub drift", GameShellSpendXpNoDrift);
        return tests;
    }

    static Dictionary<string, object?> Member(string id, string name, int corruption = 0, int insanity = 0,
        int xp = 400, int wp = 42, string careerId = "case_scribe")
    {
        return new Dictionary<string, object?>
        {
            ["id"] = id,
            ["name"] = name,
            ["role"] = "acolyte",
            ["formation_slot"] = "mid",
            ["active"] = true,
            ["snapshot"] = new Dictionary<string, object?>
            {
                ["name"] = name,
                ["career_id"] = careerId,
                ["homeworld_id"] = "lantern_archive",
                ["max_wounds"] = 12,
                ["wounds"] = 12,
                ["corruption"] = corruption,
                ["insanity"] = insanity,
                ["xp"] = xp,
                ["xp_total"] = xp,
                ["xp_spent"] = 0,
                ["career_rank"] = 1,
                ["characteristics"] = new Dictionary<string, object?>
                {
                    ["ws"] = 35, ["bs"] = 35, ["str"] = 30, ["tgh"] = 35, ["agil"] = 35,
                    ["int"] = 40, ["per"] = 38, ["wp"] = wp, ["fel"] = 36,
                },
                ["skills"] = new Dictionary<string, object?> { ["awareness"] = 0, ["mettle"] = 0, ["resistance"] = 0 },
                ["talents"] = new List<object?>(),
            },
        };
    }

    static CampaignHubState Hub(params Dictionary<string, object?>[] members) =>
        Downtime.CreateHub(members.Cast<object?>().ToList(), campaignId: "emberreach_arc", seed: 42, influence: 40);

    static void ReduceCorruptionKeepsBlights()
    {
        var character = MemberSnapshot.FromDict(new Dictionary<string, object?>
        {
            ["corruption"] = 18, ["blights"] = new List<object?> { "hollow_chill" },
        });
        var result = Corruption.ReduceCorruption(character, 5);
        True((bool)result["ok"]!);
        Eq(13, character.Corruption);
        True(character.Blights.SequenceEqual(["hollow_chill"]));
    }

    static void ReduceInsanityKeepsDisorders()
    {
        var character = MemberSnapshot.FromDict(new Dictionary<string, object?>
        {
            ["insanity"] = 12,
            ["disorders"] = new List<object?> { new Dictionary<string, object?> { ["id"] = "night_watch", ["severity"] = "minor" } },
        });
        var result = Insanity.ReduceInsanity(character, 4);
        True((bool)result["ok"]!);
        Eq(8, character.Insanity);
        Eq("night_watch", Convert.ToString(character.Disorders[0]["id"]));
    }

    static void ApplyCaseMetersCrossesInsanity()
    {
        var hub = Hub(Member("vess", "Vess", 18, 9), Member("anael", "Anael", 4, 2));
        var result = Campaign.ApplyCaseMeters(hub, 0, 2);
        var members = ((List<object?>)result["members"]!).Cast<Dictionary<string, object?>>().ToList();
        var vess = members.First(entry => Convert.ToString(entry["member_id"]) == "vess");
        Eq(11, Convert.ToInt32(vess["insanity"]));
        var evt = (Dictionary<string, object?>)vess["insanity_event"]!;
        True(((List<object?>)evt["thresholds_crossed"]!).Select(Convert.ToInt32).Contains(10));
        True(!string.IsNullOrEmpty(Convert.ToString(vess["summary"])));
        True(!(Convert.ToString(result["summary"]) ?? "").Contains("cell", StringComparison.OrdinalIgnoreCase));
        Eq(11, SaveLoad.Int((Dictionary<string, object?>)hub.ListMembers()[0]["snapshot"]!, "insanity"));
    }

    static void ApplyCaseMetersCrossesCorruption()
    {
        var hub = Hub(Member("vess", "Vess", 29, 0, wp: 20));
        var result = Campaign.ApplyCaseMeters(hub, 1, 0);
        var vess = ((List<object?>)result["members"]!).Cast<Dictionary<string, object?>>().First();
        Eq(30, Convert.ToInt32(vess["corruption"]));
        var evt = (Dictionary<string, object?>)vess["corruption_event"]!;
        True(((List<object?>)evt["thresholds_crossed"]!).Select(Convert.ToInt32).Contains(30));
        Eq(1, ((List<object?>)evt["tests"]!).Count);
    }

    static void ApplyCaseMetersDeterministic()
    {
        var first = Campaign.ApplyCaseMeters(Hub(Member("vess", "Vess", 0, 9), Member("anael", "Anael", 0, 8)), 1, 3);
        var second = Campaign.ApplyCaseMeters(Hub(Member("vess", "Vess", 0, 9), Member("anael", "Anael", 0, 8)), 1, 3);
        Eq(Convert.ToString(first["summary"]), Convert.ToString(second["summary"]));
        var firstMembers = ((List<object?>)first["members"]!).Cast<Dictionary<string, object?>>().ToList();
        var secondMembers = ((List<object?>)second["members"]!).Cast<Dictionary<string, object?>>().ToList();
        Eq(Convert.ToInt32(firstMembers[0]["insanity"]), Convert.ToInt32(secondMembers[0]["insanity"]));
        Eq(Convert.ToInt32(firstMembers[0]["corruption"]), Convert.ToInt32(secondMembers[0]["corruption"]));
    }

    static void DowntimeReduceHelpers()
    {
        var hub = Downtime.CreateHub(
            new List<object?> { Member("vess", "Vess", 18, 9), Member("anael", "Anael", 4, 6) },
            campaignId: "ash_ledger", seed: 7, influence: 50);
        Downtime.AssignDowntimeAction(hub, "vess", "purge_taint");
        Downtime.AssignDowntimeAction(hub, "anael", "steady_mind");
        var result = Downtime.ResolveDowntimeCycle(hub);
        var members = ((List<object?>)result["members"]!).Cast<Dictionary<string, object?>>()
            .ToDictionary(entry => Convert.ToString(entry["member_id"])!, entry => entry);
        True(Convert.ToInt32(members["vess"]["corruption"]) <= 18);
        True(Convert.ToInt32(members["anael"]["insanity"]) <= 6);
        True(result.ContainsKey("meter_summary"));
    }

    static void SafeHouseSpendsXp()
    {
        var hub = Hub(Member("vess", "Vess"));
        var listing = Downtime.ListMemberAdvances(hub, "vess");
        True(Convert.ToInt32(listing["xp_available"]) > 0);
        var affordable = ((List<Dictionary<string, object?>>)listing["characteristics"]!).First(row => row["eligible"] is true);
        var bought = Downtime.SpendMemberXp(hub, "vess", "characteristic", Convert.ToString(affordable["id"])!);
        True((bool)bought["ok"]!);
        Eq(Convert.ToInt32(affordable["cost"]), Convert.ToInt32(bought["cost"]));
        var snapshot = (Dictionary<string, object?>)hub.ListMembers()[0]["snapshot"]!;
        Eq(Convert.ToInt32(affordable["cost"]), SaveLoad.Int(snapshot, "xp_spent"));
    }

    static void SafeHouseRejectsBadBuys()
    {
        var poor = Hub(Member("vess", "Vess", xp: 10));
        var listing = Downtime.ListMemberAdvances(poor, "vess");
        var blocked = ((List<Dictionary<string, object?>>)listing["characteristics"]!).First(row => row["eligible"] is not true);
        Throws(() => Downtime.SpendMemberXp(poor, "vess", "characteristic", Convert.ToString(blocked["id"])!));
        var rich = Hub(Member("vess", "Vess", xp: 2000));
        var talents = (List<Dictionary<string, object?>>)Downtime.ListMemberAdvances(rich, "vess")["talents"]!;
        var owned = talents.FirstOrDefault(row => row["eligible"] is true && row["repeatable"] is not true);
        if (owned is null) return;
        Downtime.SpendMemberXp(rich, "vess", "talent", Convert.ToString(owned["id"])!);
        Throws(() => Downtime.SpendMemberXp(rich, "vess", "talent", Convert.ToString(owned["id"])!));
    }

    static GameShell FreshShell(string saveDir) => new(TestPaths.FindDataDir(), seed: 42, saveDirectory: saveDir);

    static void FinishWizard(GameShell shell)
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
        True(shell.ChooseCase("take_bren_along"), shell.LastError);
    }

    static void GameShellSpendXpSaveLoad()
    {
        var saveDir = Path.Combine(Path.GetTempPath(), "lanternfall-xp-" + Guid.NewGuid().ToString("N"));
        var shell = FreshShell(saveDir);
        FinishWizard(shell);
        shell.OpenHub();
        shell.OpenSpendXp();
        Eq(ShellScreen.SpendXp, shell.Screen);
        var view = shell.SpendXp();
        True(view.Characteristics.Count > 0);
        True(view.Characteristics.Any(item => item.Detail.Contains("XP")));
        var pick = view.Characteristics.First(item => item.Enabled);
        True(shell.BuyAdvance(view.MemberId, "characteristic", pick.Id));
        var spent = shell.Party!.Members[0].Snapshot.XpSpent;
        True(spent > 0);
        True(shell.SaveGame("slot_1"));
        var loaded = FreshShell(saveDir);
        True(loaded.LoadGame("slot_1"));
        Eq(spent, loaded.Party!.Members[0].Snapshot.XpSpent);
        Eq(shell.Party.Members[0].Snapshot.Characteristics[pick.Id], loaded.Party.Members[0].Snapshot.Characteristics[pick.Id]);
        shell.CloseSpendXp();
        Eq(ShellScreen.Hub, shell.Screen);
    }

    static void GameShellSpendXpNoDrift()
    {
        var shell = FreshShell(Path.Combine(Path.GetTempPath(), "lanternfall-xp-drift-" + Guid.NewGuid().ToString("N")));
        FinishWizard(shell);
        shell.OpenHub();
        shell.OpenSpendXp();
        var view = shell.SpendXp();
        var pick = view.Characteristics.First(item => item.Enabled);
        True(shell.BuyAdvance(view.MemberId, "characteristic", pick.Id));
        PartyHubDriftDetector.AssertNoUnexpectedDrift(shell, "spend-xp");
        True(ReferenceEquals(shell.Party, shell.CampaignState!.Hub.Party));
    }

    static void True(bool value, string? message = null)
    {
        if (!value) throw new InvalidOperationException(message ?? "assertion failed");
    }

    static void Eq<T>(T expected, T actual, string? message = null)
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
            throw new InvalidOperationException(message ?? $"expected {expected}, got {actual}");
    }

    static void Throws(Action body)
    {
        try { body(); }
        catch (Exception) { return; }
        throw new InvalidOperationException("expected exception");
    }
}

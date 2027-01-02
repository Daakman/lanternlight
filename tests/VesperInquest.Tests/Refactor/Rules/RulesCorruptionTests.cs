using System.Text.Json;
using VesperInquest.Core;

static class RulesCorruptionTests
{
    public static List<(string Name, Action Body)> Collect()
    {
        var tests = new List<(string, Action)>();
        void Test(string name, Action body) => tests.Add((name, body));
        var data = RulesHarness.Data;

        Test("Rules-INV-25 EnsureAfflictionState clamps 0..100, sets lost/shattered flags, and fills empty disorder severity with minor", () =>
        {
            var sheet = RulesHarness.Sheet();
            sheet.Corruption = 140;
            sheet.Fracture = -5;
            sheet.Disorders = [new Dictionary<string, object?> { ["id"] = "hollow_dread", ["severity"] = "" }];
            Corruption.EnsureAfflictionState(sheet);
            RulesHarness.Eq(100, sheet.Corruption);
            RulesHarness.Eq(0, sheet.Fracture);
            RulesHarness.True(sheet.LostToHollow, "corruption 100 loses the soul");
            RulesHarness.True(!sheet.MindShattered, "fracture 0 is intact");
            RulesHarness.Eq("minor", Convert.ToString(sheet.Disorders[0]["severity"]));
            sheet.LostToHollow = true;
            sheet.Corruption = 10;
            Corruption.EnsureAfflictionState(sheet);
            RulesHarness.True(sheet.LostToHollow, "already lost stays lost");
        });

        Test("Rules-INV-26 GetCorruptionStage throws outside 0..100", () =>
        {
            RulesHarness.Throws<ArgumentOutOfRangeException>(() => Corruption.GetCorruptionStage(-1, data));
            RulesHarness.Throws<ArgumentOutOfRangeException>(() => Corruption.GetCorruptionStage(101, data));
            RulesHarness.Eq("untouched", Corruption.GetCorruptionStage(0, data).Id);
            RulesHarness.Eq("tainted", Corruption.GetCorruptionStage(30, data).Id);
            RulesHarness.Eq("lost_to_hollow", Corruption.GetCorruptionStage(100, data).Id);
        });

        Test("Rules-INV-27 GainCorruption rejects negatives, caps at 100, crosses old < t <= new, and adds corruption_resist_bonus without count multiply", () =>
        {
            var sheet = RulesHarness.Sheet(wp: 40);
            RulesHarness.Throws<ArgumentOutOfRangeException>(() => Corruption.GainCorruption(RulesHarness.Stub(), sheet, -1, data));
            var none = Corruption.GainCorruption(RulesHarness.Stub(), sheet, 29, data);
            RulesHarness.Eq(0, none.Old);
            RulesHarness.Eq(29, none.New);
            RulesHarness.Eq(0, none.ThresholdsCrossed.Count);
            RulesHarness.Eq(0, none.Tests.Count);
            sheet.Talents = ["Lantern Oath"];
            sheet.TalentCounts["lantern_oath"] = 3;
            var stub = RulesHarness.StubRolls(50);
            var crossed = Corruption.GainCorruption(stub, sheet, 1, data);
            RulesHarness.Eq(2, stub.Draws);
            RulesHarness.Seq(new[] { 30 }, crossed.ThresholdsCrossed);
            RulesHarness.Eq(50, crossed.Tests[0].Target);
            RulesHarness.True(crossed.Tests[0].Success, "50 vs 50 succeeds");
            RulesHarness.Eq(0, crossed.BlightsGained.Count);
            var capped = Corruption.GainCorruption(RulesHarness.StubRolls(1, 1, 1), sheet, 200, data);
            RulesHarness.Eq(100, capped.New);
            RulesHarness.True(capped.LostToHollow, "lost at 100");
        });

        Test("Rules-INV-28 blight rolls use RollD100 and LookupBand; 12 owned rerolls then first unowned; all owned keeps last roll and does not re-add", () =>
        {
            var sheet = RulesHarness.Sheet(wp: 20);
            var failThenBlight = RulesHarness.StubRolls(90, 5);
            var gained = Corruption.GainCorruption(failThenBlight, sheet, 30, data);
            RulesHarness.Eq(4, failThenBlight.Draws);
            RulesHarness.True(!gained.Tests[0].Success, "90 vs 20 fails");
            RulesHarness.Eq("hollow_chill", gained.Tests[0].BlightId);
            RulesHarness.Eq(5, gained.Tests[0].BlightRoll);
            RulesHarness.True(!gained.Tests[0].DuplicateResolved, "first unowned");
            RulesHarness.Seq(new[] { "hollow_chill" }, sheet.Blights);

            var owned = RulesHarness.Sheet(wp: 20);
            owned.Blights = data["corruption"].GetProperty("blights").EnumerateArray()
                .Select(b => b.GetProperty("id").GetString()!).Take(11).ToList();
            var rerollValues = new List<int>();
            for (var i = 0; i < 12; i++) rerollValues.AddRange(RulesHarness.D100(5));
            var stub = new RulesStubRng(RulesHarness.D100(90).Concat(rerollValues));
            var fallback = Corruption.GainCorruption(stub, owned, 30, data);
            RulesHarness.Eq(2 + 24, stub.Draws);
            RulesHarness.True(fallback.Tests[0].DuplicateResolved, "cap then first unowned");
            RulesHarness.Eq(data["corruption"].GetProperty("blights")[11].GetProperty("id").GetString(), fallback.Tests[0].BlightId);

            var full = RulesHarness.Sheet(wp: 20);
            full.Blights = data["corruption"].GetProperty("blights").EnumerateArray().Select(b => b.GetProperty("id").GetString()!).ToList();
            var fullStub = new RulesStubRng(RulesHarness.D100(90).Concat(Enumerable.Range(0, 12).SelectMany(_ => RulesHarness.D100(5))));
            var exhausted = Corruption.GainCorruption(fullStub, full, 30, data);
            RulesHarness.True(exhausted.Tests[0].DuplicateResolved, "all owned");
            RulesHarness.Eq(12, full.Blights.Count);
            RulesHarness.Eq(0, exhausted.BlightsGained.Count);
        });

        Test("Rules-INV-29 ReduceCorruption refuses lost souls and otherwise floors at 0 while blights stay", () =>
        {
            var sheet = RulesHarness.Sheet();
            sheet.Corruption = 12;
            sheet.Blights = ["hollow_chill"];
            var reduced = Corruption.ReduceCorruption(sheet, 20);
            RulesHarness.True((bool)reduced["ok"]!, "ok");
            RulesHarness.Eq(0, (int)reduced["new"]!);
            RulesHarness.Eq(12, (int)reduced["removed"]!);
            RulesHarness.Seq(new[] { "hollow_chill" }, ((List<string>)reduced["blights"]!));
            sheet.LostToHollow = true;
            sheet.Corruption = 100;
            var refused = Corruption.ReduceCorruption(sheet, 5);
            RulesHarness.True(!(bool)refused["ok"]!, "refused");
            RulesHarness.Eq("lost to the Hollow", (string)refused["reason"]!);
            RulesHarness.Eq(100, sheet.Corruption);
            RulesHarness.Throws<ArgumentOutOfRangeException>(() => Corruption.ReduceCorruption(sheet, -1));
        });

        Test("Rules-INV-30 lanternate_rite always rolls WP; penance_xp spends XP with no roll; unknown method throws; lost refuse", () =>
        {
            var sheet = RulesHarness.Sheet(wp: 40);
            sheet.Corruption = 20;
            var success = Corruption.PurifyCorruption(RulesHarness.StubRolls(40), sheet, data);
            RulesHarness.True((bool)success["ok"]!, "rite ok");
            RulesHarness.Eq(15, sheet.Corruption);
            RulesHarness.Eq(5, (int)success["removed"]!);
            var failSheet = RulesHarness.Sheet(wp: 40);
            failSheet.Corruption = 20;
            var fail = Corruption.PurifyCorruption(RulesHarness.StubRolls(41), failSheet, data);
            RulesHarness.Eq(20, failSheet.Corruption);
            RulesHarness.Eq(0, (int)fail["removed"]!);
            var xp = RulesHarness.Sheet();
            xp.Corruption = 10;
            xp.XpTotal = 200;
            xp.Xp = 200;
            var penance = Corruption.PurifyCorruption(RulesHarness.Stub(), xp, data, "penance_xp", 2);
            RulesHarness.Eq(8, xp.Corruption);
            RulesHarness.Eq(100, (int)penance["xp_spent"]!);
            RulesHarness.Throws<ArgumentException>(() => Corruption.PurifyCorruption(RulesHarness.Stub(), xp, data, "salt_circle"));
            var lost = RulesHarness.Sheet();
            lost.Corruption = 100;
            lost.LostToHollow = true;
            var refused = Corruption.PurifyCorruption(RulesHarness.StubRolls(1), lost, data);
            RulesHarness.True(!(bool)refused["ok"]!, "lost refused");
            RulesHarness.Eq("lost to the Hollow", (string)refused["reason"]!);
        });

        Test("Rules-INV-31 CleanseBlight spends XP even on WP failure; missing blight spends nothing", () =>
        {
            var sheet = RulesHarness.Sheet(wp: 40);
            sheet.Blights = ["hollow_chill"];
            sheet.XpTotal = 400;
            sheet.Xp = 400;
            var fail = Corruption.CleanseBlight(RulesHarness.StubRolls(41), sheet, "hollow_chill", data);
            RulesHarness.True(!(bool)fail["ok"]!, "failed test");
            RulesHarness.Eq("willpower test failed", (string)fail["reason"]!);
            RulesHarness.Eq(200, (int)fail["xp_spent"]!);
            RulesHarness.Seq(new[] { "hollow_chill" }, sheet.Blights);
            var missing = Corruption.CleanseBlight(RulesHarness.StubRolls(1), sheet, "ashen_veins", data);
            RulesHarness.True(!(bool)missing["ok"]!, "missing");
            RulesHarness.True(((string)missing["reason"]!).Contains("blight not present"), (string)missing["reason"]!);
            RulesHarness.Eq(200, sheet.XpSpent);
            var okSheet = RulesHarness.Sheet(wp: 40);
            okSheet.Blights = ["hollow_chill"];
            okSheet.XpTotal = 400;
            okSheet.Xp = 400;
            var ok = Corruption.CleanseBlight(RulesHarness.StubRolls(40), okSheet, "hollow_chill", data);
            RulesHarness.True((bool)ok["ok"]!, "cleansed");
            RulesHarness.Eq(0, okSheet.Blights.Count);
        });

        Test("Rules-INV-77 LookupBand walks inclusive rows and returns the last row when none match; empty arrays return default", () =>
        {
            var blights = data["corruption"].GetProperty("blights");
            RulesHarness.Eq("hollow_chill", Corruption.LookupBand(blights, 1).GetProperty("id").GetString());
            RulesHarness.Eq("hollow_chill", Corruption.LookupBand(blights, 8).GetProperty("id").GetString());
            RulesHarness.Eq("ashen_veins", Corruption.LookupBand(blights, 9).GetProperty("id").GetString());
            var last = blights[blights.GetArrayLength() - 1].GetProperty("id").GetString();
            RulesHarness.Eq(last, Corruption.LookupBand(blights, 0).GetProperty("id").GetString());
            RulesHarness.Eq(last, Corruption.LookupBand(blights, 100).GetProperty("id").GetString());
            using var empty = JsonDocument.Parse("[]");
            RulesHarness.Eq(JsonValueKind.Undefined, Corruption.LookupBand(empty.RootElement, 5).ValueKind);
        });

        Test("Rules-INV-78 GainCorruption calls EnsureAfflictionState before applying points", () =>
        {
            var sheet = RulesHarness.Sheet();
            sheet.Corruption = -8;
            var result = Corruption.GainCorruption(RulesHarness.Stub(), sheet, 3, data);
            RulesHarness.Eq(0, result.Old);
            RulesHarness.Eq(3, result.New);
        });

        return tests;
    }
}

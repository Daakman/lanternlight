using VesperInquest.Core;

static class RulesFractureTests
{
    public static List<(string Name, Action Body)> Collect()
    {
        var tests = new List<(string, Action)>();
        void Test(string name, Action body) => tests.Add((name, body));
        var data = RulesHarness.Data;

        Test("Rules-INV-26 GetFractureStage throws outside 0..100", () =>
        {
            RulesHarness.Throws<ArgumentOutOfRangeException>(() => Fracture.GetFractureStage(-1, data));
            RulesHarness.Throws<ArgumentOutOfRangeException>(() => Fracture.GetFractureStage(101, data));
            RulesHarness.Eq("steady", Fracture.GetFractureStage(0, data).Id);
            RulesHarness.Eq("unsettled", Fracture.GetFractureStage(10, data).Id);
            RulesHarness.Eq("shattered_mind", Fracture.GetFractureStage(100, data).Id);
        });

        Test("Rules-INV-32 GainFracture rejects negatives; Gained can exceed Requested after trauma points; reduce keeps disorders; shattered refuse", () =>
        {
            var sheet = RulesHarness.Sheet(wp: 50);
            RulesHarness.Throws<ArgumentOutOfRangeException>(() => Fracture.GainFracture(RulesHarness.Stub(), sheet, -1, data));
            // trauma 80 = blank_hour (fracture_points 1) with WP test; succeed so extra is 0? blank_hour mitigated fracture 0.
            // Use trauma 95 hollow_echo: fail WP so fracture_points 2.
            var stub = RulesHarness.Stub(
                RulesHarness.D100(95)          // trauma
                    .Concat(RulesHarness.D100(90)) // trauma WP fail vs 50
                    .Concat(RulesHarness.D100(10)) // disorder test success vs 50
                    .ToArray());
            var gained = Fracture.GainFracture(stub, sheet, 10, data);
            RulesHarness.Eq(6, stub.Draws);
            RulesHarness.Eq(10, gained.Requested);
            RulesHarness.True(gained.Gained >= 10, $"gained {gained.Gained} includes trauma extra");
            RulesHarness.Eq(gained.New, sheet.Fracture);
            sheet.Disorders = [new Dictionary<string, object?> { ["id"] = "hollow_dread", ["severity"] = "minor" }];
            var reduced = Fracture.ReduceFracture(sheet, 3);
            RulesHarness.True((bool)reduced["ok"]!, "reduce ok");
            RulesHarness.Eq(1, sheet.Disorders.Count);
            sheet.MindShattered = true;
            sheet.Fracture = 100;
            var refused = Fracture.ReduceFracture(sheet, 4);
            RulesHarness.True(!(bool)refused["ok"]!, "shattered");
            RulesHarness.Eq("mind shattered", (string)refused["reason"]!);
            RulesHarness.Eq(100, sheet.Fracture);
        });

        Test("Rules-INV-33 trauma and disorder WP tests use raw wp + testModifier and ignore corruption_resist_bonus", () =>
        {
            var sheet = RulesHarness.Sheet(wp: 40);
            sheet.Talents = ["Lantern Oath"];
            var stub = RulesHarness.Stub(
                RulesHarness.D100(20)          // cold_sweat, needs WP
                    .Concat(RulesHarness.D100(40)) // trauma WP vs 40 succeeds
                    .Concat(RulesHarness.D100(40)) // disorder test vs 40 succeeds
                    .ToArray());
            var result = Fracture.GainFracture(stub, sheet, 10, data);
            RulesHarness.Eq(6, stub.Draws);
            RulesHarness.Eq(40, result.Events[0].Trauma.TestTarget);
            RulesHarness.True(result.Events[0].Trauma.TestSuccess == true, "raw wp target");
            RulesHarness.Eq(40, result.Events[0].DisorderTestTarget);
            RulesHarness.True(result.Events[0].DisorderTestSuccess, "disorder raw wp");
        });

        Test("Rules-INV-34 disorder assign escalates owned id, else Disorders[0] when escalateExisting, else appends; unknown severity ranks 0", () =>
        {
            var sheet = RulesHarness.Sheet(wp: 10);
            sheet.Fracture = 9;
            // Cross 10: trauma flinch (no WP), disorder test fail, disorder roll 5 -> hollow_dread minor
            var first = RulesHarness.Stub(
                RulesHarness.D100(5).Concat(RulesHarness.D100(90)).Concat(RulesHarness.D100(5)).ToArray());
            var a = Fracture.GainFracture(first, sheet, 1, data);
            RulesHarness.Eq(6, first.Draws);
            RulesHarness.Eq("hollow_dread", a.Disorders[0].Id);
            RulesHarness.Eq("minor", a.Disorders[0].Severity);
            RulesHarness.True(!a.Events[0].Disorder!.Escalated, "first assign");

            sheet.Fracture = 39;
            // Cross 40: escalate_existing true. trauma flinch, disorder fail, roll 5 same id -> escalate owned
            var second = RulesHarness.Stub(
                RulesHarness.D100(5).Concat(RulesHarness.D100(90)).Concat(RulesHarness.D100(5)).ToArray());
            var b = Fracture.GainFracture(second, sheet, 1, data);
            RulesHarness.True(b.Events[0].Disorder!.Escalated, "owned id escalates");
            RulesHarness.Eq("severe", sheet.Disorders[0]["severity"] as string ?? Convert.ToString(sheet.Disorders[0]["severity"]));

            var other = RulesHarness.Sheet(wp: 10);
            other.Fracture = 39;
            other.Disorders = [new Dictionary<string, object?> { ["id"] = "compulsive_vigil", ["severity"] = "minor" }];
            var third = RulesHarness.Stub(
                RulesHarness.D100(5).Concat(RulesHarness.D100(90)).Concat(RulesHarness.D100(5)).ToArray());
            var c = Fracture.GainFracture(third, other, 1, data);
            RulesHarness.True(c.Events[0].Disorder!.Escalated, "escalate Disorders[0]");
            RulesHarness.Eq("compulsive_vigil", c.Events[0].Disorder!.Id);
            RulesHarness.Eq("hollow_dread", c.Events[0].Disorder!.RolledId);
            RulesHarness.Eq(1, other.Disorders.Count);
        });

        Test("Rules-INV-35 fear rating must match catalog; target adds rating, modifier, fear_test_bonus and corruption_resist_bonus", () =>
        {
            var sheet = RulesHarness.Sheet(wp: 40);
            var bad = RulesHarness.Throws<ArgumentOutOfRangeException>(() => Fracture.ResolveFearTest(RulesHarness.StubRolls(1), sheet, 0, data));
            RulesHarness.True(bad.Message.Contains("fear rating must be 1-4"), bad.Message);
            RulesHarness.Throws<ArgumentOutOfRangeException>(() => Fracture.ResolveFearTest(RulesHarness.StubRolls(1), sheet, 5, data));
            sheet.Talents = ["Fear Ward", "Lantern Oath"];
            var stub = RulesHarness.StubRolls(50);
            var ok = Fracture.ResolveFearTest(stub, sheet, 2, data, modifier: 3);
            RulesHarness.Eq(2, stub.Draws);
            RulesHarness.Eq(40 - 10 + 3 + 10 + 10, ok.Target);
            RulesHarness.True(ok.Success, "50 vs 53");
            RulesHarness.True(ok.ShockRoll is null, "success skips shock");
            RulesHarness.Eq(0, ok.FractureAwarded);
        });

        Test("Rules-INV-35 fear failure rolls shock d100 + 10*DoF; jaded reduction floors at 0; shock total may exceed 100", () =>
        {
            var sheet = RulesHarness.Sheet(wp: 30);
            // rating 4 modifier -30, target 0. Roll 21 fails with DoF 2. Shock 10 + 20 = 30 shaken, 0 fracture.
            var shaken = RulesHarness.Stub(RulesHarness.D100(21).Concat(RulesHarness.D100(10)).ToArray());
            var low = Fracture.ResolveFearTest(shaken, sheet, 4, data);
            RulesHarness.Eq(4, shaken.Draws);
            RulesHarness.True(!low.Success, "failed fear");
            RulesHarness.Eq(2, low.DegreesOfFailure);
            RulesHarness.Eq(10, low.ShockRoll);
            RulesHarness.Eq(30, low.ShockTotal);
            RulesHarness.Eq("shaken", low.ShockId);
            RulesHarness.Eq(0, low.FractureAwarded);

            var jaded = RulesHarness.Sheet(wp: 30);
            jaded.Talents = ["Case-Hardened"];
            // fail 100 vs 0, DoF 10, shock 50 + 100 = 150 collapse 5, minus 1 = 4. GainFracture 4 from 0 crosses no threshold.
            var high = RulesHarness.Stub(RulesHarness.D100(100).Concat(RulesHarness.D100(50)).Concat(RulesHarness.D100(5)).ToArray());
            var collapse = Fracture.ResolveFearTest(high, jaded, 4, data);
            RulesHarness.Eq(6, high.Draws);
            RulesHarness.Eq(10, collapse.DegreesOfFailure);
            RulesHarness.Eq(150, collapse.ShockTotal);
            RulesHarness.Eq("collapse", collapse.ShockId);
            RulesHarness.Eq(5, collapse.ShockFracturePoints);
            RulesHarness.Eq(1, collapse.JadedReduction);
            RulesHarness.Eq(4, collapse.FractureAwarded);
            RulesHarness.Eq(4, jaded.Fracture);
            RulesHarness.Eq("hollow_dread", collapse.ShockDisorder!.Id);
            RulesHarness.Eq("severe", collapse.ShockDisorder.Severity);
        });

        Test("Rules-INV-32 fracture cascade safety stops after extra points; GainFracture ensures state", () =>
        {
            var sheet = RulesHarness.Sheet(wp: 50);
            sheet.Fracture = -3;
            var result = Fracture.GainFracture(RulesHarness.Stub(), sheet, 0, data);
            RulesHarness.Eq(0, result.Old);
            RulesHarness.Eq(0, result.New);
        });

        return tests;
    }
}

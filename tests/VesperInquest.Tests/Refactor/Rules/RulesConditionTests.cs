using VesperInquest.Core;

static class RulesConditionTests
{
    public static List<(string Name, Action Body)> Collect()
    {
        var tests = new List<(string, Action)>();
        void Test(string name, Action body) => tests.Add((name, body));
        var data = RulesHarness.Data;

        Test("Rules-INV-71 EnsureConditionState floors Fatigue at 0 and replaces a null Conditions map", () =>
        {
            var sheet = RulesHarness.Sheet();
            sheet.Fatigue = -4;
            sheet.Conditions = null!;
            var returned = Conditions.EnsureConditionState(sheet);
            RulesHarness.True(ReferenceEquals(sheet, returned), "returns the same snapshot");
            RulesHarness.Eq(0, sheet.Fatigue);
            RulesHarness.Eq(0, sheet.Conditions.Count);
        });

        Test("Rules-INV-21 fatigue threshold is max(1, tgh bonus); unconscious is strict greater-than; fatigue 0 clears fatigued", () =>
        {
            var sheet = RulesHarness.Sheet(tgh: 35);
            RulesHarness.Eq(3, Conditions.FatigueThreshold(sheet, data));
            var at = Conditions.AddFatigue(sheet, 3, data);
            RulesHarness.Eq(3, at.Fatigue);
            RulesHarness.Eq(3, at.Threshold);
            RulesHarness.True(!at.Unconscious, "fatigue == threshold stays conscious");
            RulesHarness.True(sheet.Conditions.ContainsKey("fatigued"), "fatigued applied");
            var over = Conditions.AddFatigue(sheet, 1, data);
            RulesHarness.Eq(4, over.Fatigue);
            RulesHarness.True(over.Unconscious, "fatigue > threshold unconscious");
            RulesHarness.True(sheet.Conditions.ContainsKey("unconscious"), "unconscious condition");
            var rest = Conditions.RestFatigue(sheet, data, 1);
            RulesHarness.Eq(3, rest.Fatigue);
            RulesHarness.True(!rest.Unconscious, "fatigue <= threshold clears unconscious");
            var zero = Conditions.RestFatigue(sheet, data);
            RulesHarness.Eq(0, zero.Fatigue);
            RulesHarness.True(!sheet.Conditions.ContainsKey("fatigued"), "fatigue 0 removes fatigued");
        });

        Test("Rules-INV-22 negative fatigue throws; rest null zeros; rest never goes below 0", () =>
        {
            var sheet = RulesHarness.Sheet();
            RulesHarness.Throws<ArgumentOutOfRangeException>(() => Conditions.AddFatigue(sheet, -1, data));
            Conditions.AddFatigue(sheet, 2, data);
            RulesHarness.Throws<ArgumentOutOfRangeException>(() => Conditions.RestFatigue(sheet, data, -1));
            var rested = Conditions.RestFatigue(sheet, data, 9);
            RulesHarness.Eq(0, rested.Fatigue);
            Conditions.AddFatigue(sheet, 1, data);
            RulesHarness.Eq(0, Conditions.RestFatigue(sheet, data).Fatigue);
        });

        Test("Rules-INV-23 sheet condition damage uses TakeDamage with no armour, Last Wick, or injury table", () =>
        {
            var sheet = RulesHarness.Sheet(wounds: 5, maxWounds: 12);
            sheet.ArmourRating = 8;
            Conditions.ApplyCondition(sheet, "bleeding", data);
            var tick = Conditions.TickConditions(RulesHarness.Stub(), sheet, data);
            RulesHarness.Eq(1, tick.Damage);
            RulesHarness.Eq(4, tick.Wounds);
            RulesHarness.Eq(4, sheet.Wounds);
            RulesHarness.Eq(0, sheet.CriticalDamage);
            RulesHarness.Eq(1, tick.Events.Count);
            RulesHarness.Eq("bleeding", tick.Events[0].Id);
            RulesHarness.Eq("damage", tick.Events[0].Tick);
            RulesHarness.Eq(1, tick.Events[0].Damage);
        });

        Test("Rules-INV-24 TickConditions skips unknown ids with no event; decrement expiry uses remaining <= 0; damage_die draws in key order", () =>
        {
            var sheet = RulesHarness.Sheet(wounds: 12);
            sheet.Conditions["ghost"] = 2;
            sheet.Conditions["stunned"] = 1;
            sheet.Conditions["burning"] = 0;
            var stub = RulesHarness.Stub(6);
            var tick = Conditions.TickConditions(stub, sheet, data);
            RulesHarness.Eq(1, stub.Draws);
            RulesHarness.Eq(2, tick.Events.Count);
            RulesHarness.Eq("stunned", tick.Events[0].Id);
            RulesHarness.True(tick.Events[0].Expired, "stunned expires at remaining 0");
            RulesHarness.Eq("burning", tick.Events[1].Id);
            RulesHarness.Eq(6, tick.Events[1].DamageRoll);
            RulesHarness.Eq(6, tick.Damage);
            RulesHarness.Eq(6, sheet.Wounds);
            RulesHarness.True(!sheet.Conditions.ContainsKey("stunned"), "expired removed");
            RulesHarness.True(sheet.Conditions.ContainsKey("ghost"), "unknown id stays");
            RulesHarness.Seq(new[] { "stunned" }, tick.Expired);
        });

        Test("Rules-INV-24 ApplyCondition overwrites rounds and RemoveCondition reports whether the id existed", () =>
        {
            var sheet = RulesHarness.Sheet();
            var applied = Conditions.ApplyCondition(sheet, "stunned", data, 3);
            RulesHarness.Eq("stunned", (string)applied["id"]);
            RulesHarness.Eq(3, (int)applied["rounds"]);
            Conditions.ApplyCondition(sheet, "stunned", data, 1);
            RulesHarness.Eq(1, sheet.Conditions["stunned"]);
            var removed = Conditions.RemoveCondition(sheet, "stunned");
            RulesHarness.True((bool)removed["removed"], "existed");
            var missing = Conditions.RemoveCondition(sheet, "stunned");
            RulesHarness.True(!(bool)missing["removed"], "already gone");
            RulesHarness.Throws<KeyNotFoundException>(() => Conditions.ApplyCondition(sheet, "not_a_condition", data));
        });

        Test("Rules-INV-20 B24 preserved bug sheet GetConditionTestModifier reads conditions.json, not turn_order tactical ids alone", () =>
        {
            var sheet = RulesHarness.Sheet();
            Conditions.ApplyCondition(sheet, "concussed", data);
            RulesHarness.Eq(-10, Conditions.GetConditionTestModifier(sheet, data));
            var catalog = RulesHarness.TurnCatalog;
            RulesHarness.True(catalog.Rules.TryCondition("stunned", out _), "tactical catalog still has stunned");
            RulesHarness.True(data["conditions"].GetProperty("conditions").EnumerateArray().Any(c => c.GetProperty("id").GetString() == "concussed"),
                "sheet catalog still has concussed");
        });

        return tests;
    }
}

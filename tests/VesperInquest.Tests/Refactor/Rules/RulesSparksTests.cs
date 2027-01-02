using VesperInquest.Core;

static class RulesSparksTests
{
    public static List<(string Name, Action Body)> Collect()
    {
        var tests = new List<(string, Action)>();
        void Test(string name, Action body) => tests.Add((name, body));
        var data = RulesHarness.Data;

        Test("Rules-INV-44 SpendSparks rejects burn_spark, unknown effect path is unused for catalog uses, insufficient sparks returns no_sparks", () =>
        {
            var sheet = RulesHarness.Sheet();
            var burn = RulesHarness.Throws<ArgumentException>(() => Sparks.SpendSparks(RulesHarness.Stub(), sheet, "burn_spark", data));
            RulesHarness.Eq("burn_spark is not a spend use; call BurnSparksToSurvive", burn.Message);
            RulesHarness.Throws<KeyNotFoundException>(() => Sparks.SpendSparks(RulesHarness.Stub(), sheet, "not_a_use", data));
            sheet.SparksCurrent = 0;
            var empty = Sparks.SpendSparks(RulesHarness.Stub(), sheet, "heal_d5_wounds", data);
            RulesHarness.True(!empty.Ok, "no sparks");
            RulesHarness.Eq("no_sparks", empty.Reason);
            RulesHarness.Eq(0, empty.SparksCurrent);
            RulesHarness.Eq(12, sheet.Wounds);
        });

        Test("Rules-INV-45 heal spend rolls heal_die_sides default 5, caps at MaxWounds, healed = Wounds - max(before, 0)", () =>
        {
            var sheet = RulesHarness.Sheet(wounds: 10, maxWounds: 12);
            var stub = RulesHarness.Stub(4);
            var healed = Sparks.SpendSparks(stub, sheet, "heal_d5_wounds", data);
            RulesHarness.Eq(1, stub.Draws);
            RulesHarness.Eq((1, 5, 4), stub.Log[0]);
            RulesHarness.True(healed.Ok, "heal ok");
            RulesHarness.Eq(4, healed.HealRoll);
            RulesHarness.Eq(2, healed.Healed);
            RulesHarness.Eq(12, healed.Wounds);
            RulesHarness.Eq(1, healed.SparksCurrent);

            var down = RulesHarness.Sheet(wounds: -2, maxWounds: 12);
            down.SparksCurrent = 2;
            var fromNeg = Sparks.SpendSparks(RulesHarness.Stub(3), down, "heal_d5_wounds", data);
            RulesHarness.Eq(1, down.Wounds);
            RulesHarness.Eq(1, fromNeg.Healed);
        });

        Test("Rules-INV-46 shrug clears listed conditions and fatigue, including unconscious and fatigued", () =>
        {
            var sheet = RulesHarness.Sheet();
            Conditions.ApplyCondition(sheet, "stunned", data);
            Conditions.AddFatigue(sheet, 5, data);
            RulesHarness.True(sheet.Conditions.ContainsKey("unconscious"), "setup unconscious");
            var shrug = Sparks.SpendSparks(RulesHarness.Stub(), sheet, "shrug_stun_and_fatigue", data);
            RulesHarness.True(shrug.Ok, "shrug ok");
            RulesHarness.Eq(0, sheet.Fatigue);
            RulesHarness.Eq(0, shrug.Fatigue);
            RulesHarness.True(!sheet.Conditions.ContainsKey("stunned"), "stun cleared");
            RulesHarness.True(!sheet.Conditions.ContainsKey("fatigued"), "fatigued cleared");
            RulesHarness.True(!sheet.Conditions.ContainsKey("unconscious"), "unconscious cleared");
            RulesHarness.True(shrug.ClearedConditions.Contains("stunned"), "cleared stunned");
        });

        Test("Rules-INV-44 reroll, bonus_dos, and initiative spends draw no RNG and set their tokens", () =>
        {
            var sheet = RulesHarness.Sheet();
            var reroll = Sparks.SpendSparks(RulesHarness.Stub(), sheet, "reroll_failed_test", data);
            RulesHarness.True(reroll.Reroll, "reroll token");
            RulesHarness.Eq(1, sheet.SparksCurrent);
            var dos = Sparks.SpendSparks(RulesHarness.Stub(), sheet, "add_bonus_dos", data);
            RulesHarness.Eq(1, dos.BonusDos);
            sheet.SparksCurrent = 1;
            var init = Sparks.SpendSparks(RulesHarness.Stub(), sheet, "auto_win_initiative", data);
            RulesHarness.True(init.AutoWinInitiative, "initiative token");
        });

        Test("Rules-INV-47 BurnSparksToSurvive fails when max <= 0, does not require current > 0, clamps current, sets wounds 1, clears fatal crit and listed conditions", () =>
        {
            var empty = RulesHarness.Sheet(sparksMax: 0, sparksCurrent: 0);
            var fail = Sparks.BurnSparksToSurvive(empty, data);
            RulesHarness.True(!fail.Ok, "no max");
            RulesHarness.Eq("no_sparks_max", fail.Reason);

            var sheet = RulesHarness.Sheet(wounds: 0, sparksMax: 2, sparksCurrent: 0);
            sheet.CriticalDamage = 10;
            sheet.MaxCriticalDamage = 10;
            Conditions.ApplyCondition(sheet, "bleeding", data);
            Conditions.ApplyCondition(sheet, "stunned", data);
            var burned = Sparks.BurnSparksToSurvive(sheet, data);
            RulesHarness.True(burned.Ok && burned.Survived, "burned");
            RulesHarness.Eq(1, burned.SparksMax);
            RulesHarness.Eq(0, burned.SparksCurrent);
            RulesHarness.Eq(1, burned.Wounds);
            RulesHarness.Eq(9, burned.CriticalDamage);
            RulesHarness.True(!burned.Dead, "fatal crit cleared below max");
            RulesHarness.True(burned.ClearedConditions.Contains("bleeding"), "bleeding cleared");
            RulesHarness.True(burned.ClearedConditions.Contains("stunned"), "stun cleared");
        });

        Test("Rules-INV-48 EnsureSparksState resets negative max to starting max and clamps current; RefreshSparks fills current", () =>
        {
            var sheet = RulesHarness.Sheet(sparksMax: -3, sparksCurrent: 9);
            Sparks.EnsureSparksState(sheet, data);
            RulesHarness.Eq(2, sheet.SparksMax);
            RulesHarness.Eq(2, sheet.SparksCurrent);
            sheet.SparksCurrent = 0;
            var refreshed = Sparks.RefreshSparks(sheet, data);
            RulesHarness.Eq(2, refreshed.SparksMax);
            RulesHarness.Eq(2, refreshed.SparksCurrent);
        });

        Test("Rules-INV-49 ReadSparks prefers sparks keys, then fate keys, then pool keys, and floors at 0", () =>
        {
            RulesHarness.Eq((2, 2), Sparks.ReadSparks(new Dictionary<string, object?>()));
            RulesHarness.Eq((4, 1), Sparks.ReadSparks(new Dictionary<string, object?> { ["sparks_max"] = 4, ["sparks_current"] = 1 }));
            RulesHarness.Eq((3, 3), Sparks.ReadSparks(new Dictionary<string, object?> { ["fate_max"] = 3, ["fate_current"] = 3 }));
            RulesHarness.Eq((5, 5), Sparks.ReadSparks(new Dictionary<string, object?> { ["fate_points"] = 5 }));
            RulesHarness.Eq((6, 6), Sparks.ReadSparks(new Dictionary<string, object?> { ["sparks_points"] = 6 }));
            RulesHarness.Eq((7, 7), Sparks.ReadSparks(new Dictionary<string, object?> { ["fate"] = 7 }));
            RulesHarness.Eq((0, 0), Sparks.ReadSparks(new Dictionary<string, object?> { ["sparks_max"] = -2, ["sparks_current"] = -1 }));
            RulesHarness.Eq((4, 4), Sparks.ReadSparks(new Dictionary<string, object?> { ["sparks_max"] = 4 }));
        });

        return tests;
    }
}

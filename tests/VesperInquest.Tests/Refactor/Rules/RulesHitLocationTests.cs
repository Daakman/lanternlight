using VesperInquest.Core;

static class RulesHitLocationTests
{
    public static List<(string Name, Action Body)> Collect()
    {
        var tests = new List<(string, Action)>();
        void Test(string name, Action body) => tests.Add((name, body));

        Test("Rules-INV-51 hit location chart covers 1..10; outside throws invalid_roll", () =>
        {
            var expected = new Dictionary<int, string>
            {
                [1] = "head", [2] = "right_arm", [3] = "left_arm",
                [4] = "body", [5] = "body", [6] = "body",
                [7] = "right_leg", [8] = "right_leg", [9] = "left_leg", [10] = "left_leg",
            };
            foreach (var pair in expected)
                RulesHarness.Eq(pair.Value, TacticalLoop.HitLocation(pair.Key), $"d10 {pair.Key}");
            RulesHarness.Seq(TacticalLoop.HitLocations, expected.Values.Distinct());
            RulesHarness.ThrowsCode(() => TacticalLoop.HitLocation(0), "invalid_roll");
            RulesHarness.ThrowsCode(() => TacticalLoop.HitLocation(11), "invalid_roll");
            RulesHarness.ThrowsCode(() => TacticalLoop.HitLocation(100), "invalid_roll");
        });

        Test("Rules-INV-52 ShiftHitLocation moves at most steps toward the chosen index and never overshoots", () =>
        {
            RulesHarness.Eq("left_arm", TacticalLoop.ShiftHitLocation("body", "head"));
            RulesHarness.Eq("right_arm", TacticalLoop.ShiftHitLocation("left_arm", "head"));
            RulesHarness.Eq("right_leg", TacticalLoop.ShiftHitLocation("body", "left_leg"));
            RulesHarness.Eq("head", TacticalLoop.ShiftHitLocation("head", "head"));
            RulesHarness.Eq("body", TacticalLoop.ShiftHitLocation("left_leg", "body", 2));
            RulesHarness.Eq("head", TacticalLoop.ShiftHitLocation("left_leg", "head", 5));
            RulesHarness.Eq("head", TacticalLoop.ShiftHitLocation("left_leg", "head", 9));
            RulesHarness.Eq("body", TacticalLoop.ShiftHitLocation("body", "head", 0));
            RulesHarness.Eq("body", TacticalLoop.ShiftHitLocation("body", "head", -1));
            RulesHarness.Eq("body", TacticalLoop.ShiftHitLocation("body", "arm"));
            RulesHarness.Eq("unknown", TacticalLoop.ShiftHitLocation("unknown", "head"));
        });

        Test("Rules-INV-53 burst tokens keep starting side; hitCount <= 0 is empty; extra hits repeat the last location", () =>
        {
            RulesHarness.Seq(Array.Empty<string>(), TacticalLoop.BurstHitLocations("body", 0));
            RulesHarness.Seq(Array.Empty<string>(), TacticalLoop.BurstHitLocations("head", -2));
            RulesHarness.Seq(new[] { "head", "body", "right_arm" }, TacticalLoop.BurstHitLocations("head", 3));
            RulesHarness.Seq(new[] { "left_arm", "body", "head", "body" }, TacticalLoop.BurstHitLocations("left_arm", 4));
            RulesHarness.Seq(new[] { "right_leg", "body", "right_arm" }, TacticalLoop.BurstHitLocations("right_leg", 3));
            RulesHarness.Seq(new[] { "left_leg", "body", "right_arm" }, TacticalLoop.BurstHitLocations("left_leg", 3));
            var extra = TacticalLoop.BurstHitLocations("body", 8);
            RulesHarness.Eq(8, extra.Count);
            RulesHarness.Eq("body", extra[5]);
            RulesHarness.Eq("body", extra[6]);
            RulesHarness.Eq("body", extra[7]);
            RulesHarness.Seq(new[] { "body", "right_arm", "body", "right_leg", "head", "body" }, TacticalLoop.BurstHitLocations("body", 6));
        });

        Test("Rules-INV-54 jam threshold starts at the firing mode; reliable sets 100; unreliable adds -5; reliable applies first", () =>
        {
            var plain = RulesHarness.Shooter();
            RulesHarness.Eq(96, TacticalLoop.JamThresholdFor(plain, "single"));
            RulesHarness.Eq(94, TacticalLoop.JamThresholdFor(plain, "semi"));
            RulesHarness.Eq(94, TacticalLoop.JamThresholdFor(plain, "full"));
            plain.WeaponTraits = ["reliable"];
            RulesHarness.Eq(100, TacticalLoop.JamThresholdFor(plain, "single"));
            plain.WeaponTraits = ["UNRELIABLE"];
            RulesHarness.Eq(91, TacticalLoop.JamThresholdFor(plain, "single"));
            RulesHarness.Eq(89, TacticalLoop.JamThresholdFor(plain, "semi"));
            plain.WeaponTraits = ["reliable", "unreliable"];
            RulesHarness.Eq(95, TacticalLoop.JamThresholdFor(plain, "single"));
        });

        Test("Rules-INV-75 WeaponRof maps semi/full/else to the matching RoF fields", () =>
        {
            var gun = RulesHarness.Shooter(rofSemi: 3, rofFull: 6);
            gun.WeaponRofSingle = 1;
            RulesHarness.Eq(3, TacticalLoop.WeaponRof(gun, "semi"));
            RulesHarness.Eq(6, TacticalLoop.WeaponRof(gun, "full"));
            RulesHarness.Eq(1, TacticalLoop.WeaponRof(gun, "single"));
            RulesHarness.Eq(1, TacticalLoop.WeaponRof(gun, "called"));
        });

        Test("Rules-INV-76 blank firing mode becomes single; unknown mode uses the single fallback numbers", () =>
        {
            var single = TacticalLoop.FiringModeConfig("");
            RulesHarness.Eq(0, single.Modifier);
            RulesHarness.Eq(0, single.MarginPerExtraHit);
            RulesHarness.Eq(96, single.JamThreshold);
            var semi = TacticalLoop.FiringModeConfig("SEMI");
            RulesHarness.Eq(5, semi.Modifier);
            RulesHarness.Eq(20, semi.MarginPerExtraHit);
            RulesHarness.Eq(94, semi.JamThreshold);
            var full = TacticalLoop.FiringModeConfig("full");
            RulesHarness.Eq(0, full.Modifier);
            RulesHarness.Eq(15, full.MarginPerExtraHit);
            RulesHarness.Eq(94, full.JamThreshold);
            var unknown = TacticalLoop.FiringModeConfig("called");
            RulesHarness.Eq(0, unknown.Modifier);
            RulesHarness.Eq(96, unknown.JamThreshold);
        });

        Test("Rules-INV-59 ArmourFor uses ArmourByLocation when present else Armour; UniformLocationArmour fills all six", () =>
        {
            var unit = RulesHarness.Target(armour: 3, byLocation: new Dictionary<string, int> { ["head"] = 1, ["body"] = 5 });
            RulesHarness.Eq(1, TacticalLoop.ArmourFor(unit, "head"));
            RulesHarness.Eq(5, TacticalLoop.ArmourFor(unit, "body"));
            RulesHarness.Eq(3, TacticalLoop.ArmourFor(unit, "left_leg"));
            var uniform = TacticalLoop.UniformLocationArmour(4);
            RulesHarness.Eq(6, uniform.Count);
            foreach (var location in TacticalLoop.HitLocations)
                RulesHarness.Eq(4, uniform[location], location);
        });

        Test("Rules-INV-51 B40 preserved bug live catalog chart matches the hardcoded fallback bands", () =>
        {
            RulesHarness.Eq("head", TacticalLoop.HitLocation(1));
            RulesHarness.Eq(96, TacticalLoop.FiringModeConfig("single").JamThreshold);
            RulesHarness.Eq(20, TacticalLoop.FiringModeConfig("semi").MarginPerExtraHit);
            RulesHarness.Eq(15, TacticalLoop.FiringModeConfig("full").MarginPerExtraHit);
            RulesHarness.Seq(new[] { "head", "body", "right_arm", "body", "right_leg", "body" }, TacticalLoop.BurstHitLocations("head", 6));
            RulesHarness.Eq(10, TacticalLoop.MaxCriticalDamage());
        });

        Test("Rules-INV-62 LookupCriticalInjury normalizes damage type, blank location to body, clamps severity, open slain band, rider, InstantDeath equals Fatal", () =>
        {
            RulesHarness.Eq("impact", TacticalLoop.NormalizeDamageType(null));
            RulesHarness.Eq("impact", TacticalLoop.NormalizeDamageType("plasma"));
            RulesHarness.Eq("rending", TacticalLoop.NormalizeDamageType(" Rending "));
            RulesHarness.Eq(1, TacticalLoop.ClampCriticalSeverity(0));
            RulesHarness.Eq(10, TacticalLoop.ClampCriticalSeverity(99));
            var head = TacticalLoop.LookupCriticalInjury("impact", "head", 1)!;
            RulesHarness.Eq("staggered", head.Band);
            RulesHarness.Eq(1, head.Effects.StunnedRounds);
            RulesHarness.True(!head.InstantDeath && !head.Fatal, "staggered not fatal");
            var blank = TacticalLoop.LookupCriticalInjury("rending", "", 4)!;
            RulesHarness.Eq("body", blank.Location);
            RulesHarness.Eq("maimed", blank.Band);
            RulesHarness.Eq("bleeding", blank.Rider);
            var slain = TacticalLoop.LookupCriticalInjury("energy", "left_leg", 10)!;
            RulesHarness.Eq("slain", slain.Band);
            RulesHarness.True(slain.InstantDeath && slain.Fatal, "slain");
            RulesHarness.Eq("burning", slain.Rider);
            var over = TacticalLoop.LookupCriticalInjury("explosive", "body", 40)!;
            RulesHarness.Eq(10, over.Severity);
            RulesHarness.Eq("concussed", over.Rider);
        });

        return tests;
    }
}

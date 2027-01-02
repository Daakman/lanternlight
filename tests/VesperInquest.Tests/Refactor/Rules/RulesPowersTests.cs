using VesperInquest.Core;

static class RulesPowersTests
{
    public static List<(string Name, Action Body)> Collect()
    {
        var tests = new List<(string, Action)>();
        void Test(string name, Action body) => tests.Add((name, body));
        var data = RulesHarness.Data;

        Test("Rules-INV-36 AvailableChannelRating is max(0, rating - sustained penalty * count)", () =>
        {
            var sheet = RulesHarness.Channeler(3, "wick_spark");
            RulesHarness.Eq(3, Powers.AvailableChannelRating(sheet, data));
            sheet.SustainedPowers = ["lantern_aegis", "lantern_veil"];
            RulesHarness.Eq(1, Powers.AvailableChannelRating(sheet, data));
            sheet.SustainedPowers = ["a", "b", "c", "d"];
            RulesHarness.Eq(0, Powers.AvailableChannelRating(sheet, data));
        });

        Test("Rules-INV-37 effective rating: channel 0 yields 0; restrained ceil half min 1; overdrive range throws", () =>
        {
            var zero = RulesHarness.Channeler(0);
            RulesHarness.Eq(0, Powers.EffectiveChannelRating(zero, "unrestrained", data));
            var sheet = RulesHarness.Channeler(3);
            RulesHarness.Eq(2, Powers.EffectiveChannelRating(sheet, "restrained", data));
            RulesHarness.Eq(3, Powers.EffectiveChannelRating(sheet, "unrestrained", data));
            RulesHarness.Eq(5, Powers.EffectiveChannelRating(sheet, "overdriven", data, 2));
            var drained = RulesHarness.Channeler(1);
            drained.SustainedPowers = ["lantern_aegis"];
            RulesHarness.Eq(1, Powers.EffectiveChannelRating(drained, "restrained", data));
            RulesHarness.Throws<ArgumentOutOfRangeException>(() => Powers.EffectiveChannelRating(sheet, "overdriven", data, 0));
            RulesHarness.Throws<ArgumentOutOfRangeException>(() => Powers.EffectiveChannelRating(sheet, "overdriven", data, 4));
            RulesHarness.Throws<ArgumentException>(() => Powers.EffectiveChannelRating(sheet, "whispered", data));
        });

        Test("Rules-INV-38 focus target is wp + 5*rating + focus_modifier + modifier; conditions are not added", () =>
        {
            var sheet = RulesHarness.Channeler(2, "wick_spark");
            sheet.Characteristics["wp"] = 40;
            Conditions.ApplyCondition(sheet, "stunned", data);
            var stub = RulesHarness.Stub(RulesHarness.D100(20).Concat([7]).ToArray());
            var result = Powers.FocusPower(stub, sheet, "wick_spark", data);
            RulesHarness.Eq(40 + 10 + 10, result.FocusTarget);
            RulesHarness.Eq(60, result.Test!.Target);
        });

        Test("Rules-INV-39 doubles list is independent of success; 11 and 100 are doubles, 12 is not", () =>
        {
            var sheet = RulesHarness.Channeler(2, "wick_spark");
            var hit = Powers.FocusPower(RulesHarness.Stub(RulesHarness.D100(11).Concat([4]).ToArray()), sheet, "wick_spark", data, "restrained");
            RulesHarness.True(hit.Success && hit.Doubles, "11 succeeds and is doubles");
            var missSheet = RulesHarness.Channeler(1, "wick_spark");
            missSheet.Characteristics["wp"] = 20;
            var miss = Powers.FocusPower(
                RulesHarness.Stub(RulesHarness.D100(100).Concat(RulesHarness.D100(5)).ToArray()),
                missSheet, "wick_spark", data);
            RulesHarness.True(!miss.Success && miss.Doubles, "100 fails and is doubles");
            var plain = Powers.FocusPower(RulesHarness.Stub(RulesHarness.D100(12).Concat([3]).ToArray()), sheet, "wick_spark", data);
            RulesHarness.True(!plain.Doubles, "12 is not doubles");
        });

        Test("Rules-INV-40 Rules-INV-70 hollow ripples clamp total < 1 to 1; escalate only when rolled with escalate true", () =>
        {
            var low = Powers.RollHollowRipples(RulesHarness.StubRolls(1), data, bonus: -5);
            RulesHarness.Eq(1, low.Roll);
            RulesHarness.Eq(-4, low.Total);
            RulesHarness.Eq("lantern_gutter", low.Id);
            RulesHarness.True(!low.EscalateToPerils, "gutter does not escalate");
            var high = Powers.RollHollowRipples(RulesHarness.StubRolls(80), data);
            RulesHarness.Eq("veil_hairline", high.Id);
            RulesHarness.True(high.EscalateToPerils, "ripples escalate flag");
            var backlash = Powers.RollHollowBacklash(RulesHarness.StubRolls(80), data);
            RulesHarness.Eq("catastrophic_backlash", backlash.Id);
            RulesHarness.True(!backlash.EscalateToPerils, "Rules-INV-70 backlash never escalates");
        });

        Test("Rules-INV-41 B07 preserved bug backlash damage uses TakeDamage with raw total and ignores armour; ignore_armour unread", () =>
        {
            var sheet = RulesHarness.Channeler(1, "wick_spark");
            sheet.Characteristics["wp"] = 10;
            sheet.Wounds = 12;
            sheet.ArmourRating = 9;
            sheet.ArmourByLocation["body"] = 9;
            // unrestrained fail on 100, ripples 80 escalate, backlash 5 feedback_burn 1d5
            var stub = RulesHarness.Stub(
                RulesHarness.D100(100)
                    .Concat(RulesHarness.D100(80))
                    .Concat(RulesHarness.D100(5))
                    .Concat([4])
                    .ToArray());
            var result = Powers.FocusPower(stub, sheet, "wick_spark", data);
            RulesHarness.True(result.PerilTriggered, "backlash fired");
            RulesHarness.Eq("feedback_burn", result.Peril!.Id);
            RulesHarness.Eq(4, result.Backlash!.Damage);
            RulesHarness.Eq(8, sheet.Wounds);
            RulesHarness.True(result.Peril.Effects.ContainsKey("ignore_armour"), "flag present on the row");
            RulesHarness.Eq(true, result.Peril.Effects["ignore_armour"]);
        });

        Test("Rules-INV-42 backlash applies damage, stun, fatigue, Hollow-Taint, Fracture, Fear in that order", () =>
        {
            var sheet = RulesHarness.Channeler(1, "wick_spark");
            sheet.Characteristics["wp"] = 50;
            sheet.Wounds = 12;
            // fail 100, ripple 80, backlash 75 catastrophic: 1d10+2, corr 3, fracture 3
            var values = new List<int>();
            values.AddRange(RulesHarness.D100(100));
            values.AddRange(RulesHarness.D100(80));
            values.AddRange(RulesHarness.D100(75));
            values.Add(6); // damage 8
            values.AddRange(RulesHarness.D100(1)); // corruption WP success, no blight
            // fracture 3 from 0 crosses no threshold
            var stub = new RulesStubRng(values);
            var result = Powers.FocusPower(stub, sheet, "wick_spark", data);
            RulesHarness.Eq("catastrophic_backlash", result.Peril!.Id);
            RulesHarness.Eq(8, result.Backlash!.Damage);
            RulesHarness.Eq(4, sheet.Wounds);
            RulesHarness.Eq(3, result.CorruptionGained);
            RulesHarness.Eq(3, sheet.Corruption);
            RulesHarness.Eq(3, result.FractureGained);
            RulesHarness.Eq(3, sheet.Fracture);
            RulesHarness.True(result.Backlash.CorruptionResult is not null, "corruption result");
            RulesHarness.True(result.Backlash.FractureResult is not null, "fracture result");
            RulesHarness.True(result.Backlash.FearResult is null, "no fear on this row");
        });

        Test("Rules-INV-43 LearnPower spends XP only when CanLearnPower is ok; reasons stay in check order", () =>
        {
            var sheet = RulesHarness.Channeler(1);
            sheet.XpTotal = 50;
            sheet.Xp = 50;
            RulesHarness.Eq("unknown power: missing_rite", Powers.CanLearnPower(sheet, "missing_rite", data).Reason);
            var mundane = RulesHarness.Sheet();
            RulesHarness.Eq("not a channeler", Powers.CanLearnPower(mundane, "wick_spark", data).Reason);
            sheet.KnownPowers = ["wick_spark"];
            RulesHarness.Eq("wick_spark is already known", Powers.CanLearnPower(sheet, "wick_spark", data).Reason);
            var low = RulesHarness.Channeler(1);
            RulesHarness.Eq("requires channel rating 3", Powers.CanLearnPower(low, "sunlance_gaze", data).Reason);
            var broke = RulesHarness.Channeler(1);
            broke.XpTotal = 10;
            broke.Xp = 10;
            RulesHarness.Eq("insufficient XP", Powers.CanLearnPower(broke, "wick_spark", data).Reason);
            var buyer = RulesHarness.Channeler(1);
            buyer.XpTotal = 200;
            buyer.Xp = 200;
            var learned = Powers.LearnPower(buyer, "wick_spark", data);
            RulesHarness.True(learned.Ok, learned.Reason);
            RulesHarness.Eq(100, buyer.XpSpent);
            RulesHarness.Seq(new[] { "wick_spark" }, buyer.KnownPowers);
        });

        Test("Rules-INV-69 FocusPower reports Damage and does not apply it to the target", () =>
        {
            var sheet = RulesHarness.Channeler(2, "wick_spark");
            var target = RulesHarness.Sheet(wounds: 12);
            var stub = RulesHarness.Stub(RulesHarness.D100(20).Concat([9]).ToArray());
            var result = Powers.FocusPower(stub, sheet, "wick_spark", data, target: target);
            RulesHarness.Eq(3, stub.Draws);
            RulesHarness.Eq(11, result.Damage);
            RulesHarness.Eq(12, target.Wounds);
            RulesHarness.Eq(12, sheet.Wounds);
        });

        Test("Rules-INV-36 FocusPower fail reasons and default mode unrestrained; healing uses target ?? self", () =>
        {
            var mundane = RulesHarness.Sheet();
            var fail = Powers.FocusPower(RulesHarness.Stub(), mundane, "wick_spark", data);
            RulesHarness.True(!fail.Ok, "not channeler");
            RulesHarness.Eq("not a channeler", fail.Reason);
            RulesHarness.True(fail.Test is null, "no test");
            var unknown = RulesHarness.Channeler(2, "wick_spark");
            RulesHarness.Eq("unknown power: missing_rite", Powers.FocusPower(RulesHarness.Stub(), unknown, "missing_rite", data).Reason);
            RulesHarness.Eq("sunlance_gaze is not known", Powers.FocusPower(RulesHarness.Stub(), unknown, "sunlance_gaze", data).Reason);
            RulesHarness.Eq("unknown casting mode: whispered", Powers.FocusPower(RulesHarness.Stub(), unknown, "wick_spark", data, "whispered").Reason);
            var badPush = Powers.FocusPower(RulesHarness.Stub(), unknown, "wick_spark", data, "overdriven", 9);
            RulesHarness.True(!badPush.Ok, "bad overdrive returns fail");
            RulesHarness.True(badPush.Reason.Contains("overdrive_bonus must be 1-3"), badPush.Reason);

            var healer = RulesHarness.Channeler(2, "knit_flesh");
            healer.Wounds = 4;
            var ally = RulesHarness.Sheet(wounds: 3, maxWounds: 12);
            var heal = Powers.FocusPower(RulesHarness.Stub(RulesHarness.D100(10).Concat([4]).ToArray()), healer, "knit_flesh", data, target: ally);
            RulesHarness.True(heal.Success, "heal focus");
            RulesHarness.Eq(6, heal.Healing);
            RulesHarness.Eq(9, ally.Wounds);
            RulesHarness.Eq(4, healer.Wounds);
        });

        Test("Rules-INV-39 restrained never ripples on doubles; unrestrained ripples on failed doubles; overdriven always ripples with +10 per bonus", () =>
        {
            var restrained = RulesHarness.Channeler(2, "wick_spark");
            var r = Powers.FocusPower(RulesHarness.Stub(RulesHarness.D100(22).Concat([5]).ToArray()), restrained, "wick_spark", data, "restrained");
            RulesHarness.True(r.Doubles && r.Success, "restrained doubles success");
            RulesHarness.True(!r.RippleTriggered, "restrained never ripples");
            RulesHarness.Eq(1, r.EffectiveRating);

            var steady = RulesHarness.Channeler(1, "wick_spark");
            steady.Characteristics["wp"] = 10;
            var s = Powers.FocusPower(
                RulesHarness.Stub(RulesHarness.D100(77).Concat(RulesHarness.D100(5)).ToArray()),
                steady, "wick_spark", data, "unrestrained");
            RulesHarness.True(!s.Success && s.Doubles && s.RippleTriggered, "failed doubles still ripple");
            RulesHarness.Eq(0, s.Ripple!.Bonus);

            var over = RulesHarness.Channeler(2, "wick_spark");
            var o = Powers.FocusPower(
                RulesHarness.Stub(RulesHarness.D100(20).Concat([4]).Concat(RulesHarness.D100(50)).ToArray()),
                over, "wick_spark", data, "overdriven", 2);
            RulesHarness.True(o.RippleTriggered, "overdriven always ripples");
            RulesHarness.Eq(20, o.Ripple!.Bonus);
            RulesHarness.Eq(70, o.Ripple.Total);
            RulesHarness.Eq(4, o.EffectiveRating);
        });

        Test("Rules-INV-80 ReadEffects maps ripple numbers, strings, and bools", () =>
        {
            var gutter = Powers.RollHollowRipples(RulesHarness.StubRolls(3), data);
            RulesHarness.Eq(true, gutter.Effects["light_dims"]);
            var scent = Powers.RollHollowRipples(RulesHarness.StubRolls(50), data);
            RulesHarness.Eq("ozone_and_ash", scent.Effects["scent"]);
            RulesHarness.Eq("hollow_scent", scent.Id);
            var whisper = Powers.RollHollowRipples(RulesHarness.StubRolls(10), data);
            RulesHarness.Eq(10.0, Convert.ToDouble(whisper.Effects["hearing_penalty"]));
        });

        Test("Rules-INV-04 B04 preserved bug FocusPower remains a distinct path and default mode is unrestrained", () =>
        {
            var sheet = RulesHarness.Channeler(2, "wick_spark");
            var result = Powers.FocusPower(RulesHarness.Stub(RulesHarness.D100(15).Concat([3]).ToArray()), sheet, "wick_spark", data);
            RulesHarness.Eq("unrestrained", result.Mode);
            RulesHarness.True(result.Ok && result.Success, "default unrestrained");
        });

        return tests;
    }
}

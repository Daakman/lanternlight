using System.Text.Json;
using VesperInquest.Core;

static class RulesSkillTalentTests
{
    public static List<(string Name, Action Body)> Collect()
    {
        var tests = new List<(string, Action)>();
        void Test(string name, Action body) => tests.Add((name, body));
        var data = RulesHarness.Data;

        Test("Rules-INV-12 Rules-INV-13 trained iff tier>=1 or Skills key; blank skill contributes 0; stored 0 uses trained_bonus", () =>
        {
            var sheet = RulesHarness.Sheet();
            RulesHarness.True(!SkillTests.IsTrained(sheet, "awareness"), "untrained");
            RulesHarness.Eq(-20, SkillTests.SkillContribution(sheet, "awareness", data));
            RulesHarness.Eq(0, SkillTests.SkillContribution(sheet, "", data));
            RulesHarness.Eq(0, SkillTests.SkillContribution(sheet, "   ", data));
            sheet.Skills["awareness"] = 0;
            RulesHarness.True(SkillTests.IsTrained(sheet, "awareness"), "Skills key trains");
            RulesHarness.Eq(10, SkillTests.SkillContribution(sheet, "awareness", data));
            sheet.Skills["awareness"] = 15;
            RulesHarness.Eq(15, SkillTests.SkillContribution(sheet, "awareness", data));
            var tiered = RulesHarness.Sheet();
            tiered.SkillTiers["wits"] = 1;
            RulesHarness.True(SkillTests.IsTrained(tiered, "wits"), "tier trains");
            RulesHarness.Eq(10, SkillTests.SkillContribution(tiered, "wits", data));
            RulesHarness.Eq(-20, SkillTests.UntrainedPenalty(data));
            RulesHarness.Eq(10, SkillTests.TrainedBonus(data));
        });

        Test("Rules-INV-14 gear skill bonuses walk equipped then gear then inventory, count each id once, skip blanks and unknown ids", () =>
        {
            var sheet = RulesHarness.Sheet();
            sheet.EquippedGear = ["hooded_lantern", ""];
            sheet.Gear = ["hooded_lantern", "missing_relic"];
            sheet.Inventory = ["hooded_lantern"];
            RulesHarness.Eq(10, SkillTests.GearSkillBonus(sheet, "awareness", data));
            RulesHarness.Eq(0, SkillTests.GearSkillBonus(sheet, "wits", data));
            RulesHarness.Eq(0, SkillTests.GearSkillBonus(sheet, "", data));
        });

        Test("Rules-INV-15 Rules-INV-68 TalentSkillBonus skips purchased TalentCounts>0 and still adds name-owned starting talents", () =>
        {
            var named = RulesHarness.Sheet();
            named.Talents = ["Sharp Watch"];
            RulesHarness.Eq(10, SkillTests.TalentSkillBonus(named, "awareness", data));
            var purchased = RulesHarness.Sheet();
            purchased.Talents = ["sharp_watch"];
            purchased.TalentCounts["sharp_watch"] = 1;
            RulesHarness.Eq(0, SkillTests.TalentSkillBonus(purchased, "awareness", data));
            RulesHarness.Eq(0, SkillTests.TalentSkillBonus(named, "", data));
        });

        Test("Rules-INV-16 TalentRules.Norm and Corruption.Norm stay distinct", () =>
        {
            RulesHarness.Eq("sharp_watch", TalentRules.Norm(" Sharp-Watch "));
            RulesHarness.Eq("sharpwatch", Corruption.Norm(" Sharp-Watch "));
            RulesHarness.Eq("lantern_gap", TalentRules.Norm("Lantern Gap"));
            RulesHarness.Eq("lanterngap", Corruption.Norm("Lantern Gap"));
        });

        Test("Rules-INV-17 OwnedCount prefers TalentCounts; EffectInt multiplies; CombatEffectInt does not", () =>
        {
            var sheet = RulesHarness.Sheet();
            sheet.Talents = ["Thick Hide"];
            sheet.TalentCounts["thick_hide"] = 3;
            var talent = data["talents"].GetProperty("talents").EnumerateArray().First(t => t.GetProperty("id").GetString() == "thick_hide");
            RulesHarness.Eq(3, TalentRules.OwnedCount(sheet, talent));
            RulesHarness.Eq(3, TalentRules.EffectInt(sheet, data, "max_wounds"));
            RulesHarness.Eq(1, TalentRules.CombatEffectInt(["Thick Hide", "thick_hide"], "max_wounds"));
            var named = RulesHarness.Sheet();
            named.Talents = ["Last Wick"];
            var wick = data["talents"].GetProperty("talents").EnumerateArray().First(t => t.GetProperty("id").GetString() == "last_wick");
            RulesHarness.Eq(1, TalentRules.OwnedCount(named, wick));
            RulesHarness.True(TalentRules.CombatEffectFlag(["last_wick"], "survive_on_zero_wounds"), "id match");
            RulesHarness.True(TalentRules.CombatEffectFlag(["Last Wick"], "survive_on_zero_wounds"), "name match");
            RulesHarness.Eq(2, TalentRules.InitiativeBonus(["Snap Draw"], data));
            RulesHarness.True(TalentRules.Owns(named, data, "last_wick"), "owns by id");
            RulesHarness.True(TalentRules.Owns(named, data, "Last Wick"), "owns by name");
        });

        Test("Rules-INV-18 PresenceBonus is 0 unless characteristic is prs ordinal", () =>
        {
            var sheet = RulesHarness.Sheet();
            sheet.Talents = ["Lanternate Standing"];
            RulesHarness.Eq(10, TalentRules.PresenceBonus(sheet, data, "prs"));
            RulesHarness.Eq(0, TalentRules.PresenceBonus(sheet, data, "PRS"));
            RulesHarness.Eq(0, TalentRules.PresenceBonus(sheet, data, "wp"));
        });

        Test("Rules-INV-19 HeatModifier uses inclusive heat bands; missing bands return 0", () =>
        {
            RulesHarness.Eq(0, SkillTests.HeatModifier(0, data, false));
            RulesHarness.Eq(0, SkillTests.HeatModifier(4, data, true));
            RulesHarness.Eq(0, SkillTests.HeatModifier(5, data, false));
            RulesHarness.Eq(-10, SkillTests.HeatModifier(5, data, true));
            RulesHarness.Eq(-10, SkillTests.HeatModifier(9, data, true));
            RulesHarness.Eq(-10, SkillTests.HeatModifier(10, data, false));
            RulesHarness.Eq(-20, SkillTests.HeatModifier(10, data, true));
            RulesHarness.Eq(-20, SkillTests.HeatModifier(20, data, true));
            RulesHarness.Eq(0, SkillTests.HeatModifier(21, data, true));
        });

        Test("Rules-INV-11 Rules-INV-20 Target sums characteristic, skill, gear, talent, Presence, prepared, Heat, modifier, and condition/fatigue", () =>
        {
            var sheet = RulesHarness.Sheet(per: 40, prs: 40);
            sheet.Skills["awareness"] = 10;
            sheet.EquippedGear = ["hooded_lantern"];
            sheet.Talents = ["Sharp Watch"];
            var baseline = SkillTests.Target(sheet, "per", "awareness", data);
            RulesHarness.Eq(40 + 10 + 10 + 10, baseline);
            RulesHarness.Eq(baseline + 3, SkillTests.Target(sheet, "per", "awareness", data, modifier: 3));
            RulesHarness.Eq(baseline + 5, SkillTests.Target(sheet, "per", "awareness", data, preparedBonus: 5));
            RulesHarness.Eq(baseline - 10, SkillTests.Target(sheet, "per", "awareness", data, heat: 10, covert: false));
            sheet.Talents.Add("Lanternate Standing");
            RulesHarness.Eq(40 + 10, SkillTests.Target(sheet, "prs", "", data));
            sheet.Fatigue = 1;
            RulesHarness.Eq(-10, Conditions.GetConditionTestModifier(sheet, data));
            Conditions.ApplyCondition(sheet, "stunned", data);
            RulesHarness.Eq(-30, Conditions.GetConditionTestModifier(sheet, data));
            sheet.Conditions["unknown_hex"] = 1;
            RulesHarness.Eq(-30, Conditions.GetConditionTestModifier(sheet, data));
            RulesHarness.Eq(0, SkillTests.Target(sheet, "missing", "", data) - SkillTests.Target(sheet, "nope", "", data));
            var missingChar = RulesHarness.Sheet();
            missingChar.Characteristics.Remove("per");
            RulesHarness.Eq(-20, SkillTests.Target(missingChar, "per", "awareness", data));
        });

        Test("Rules-INV-50 ApplyStartingTalentEffects adds max_wounds only when TalentCounts is not > 0 and does not write skill bonuses", () =>
        {
            var sheet = RulesHarness.Sheet(wounds: 10, maxWounds: 10);
            sheet.Talents = ["Thick Hide", "Sharp Watch"];
            TalentRules.ApplyStartingTalentEffects(sheet, data);
            RulesHarness.Eq(11, sheet.MaxWounds);
            RulesHarness.Eq(11, sheet.Wounds);
            RulesHarness.True(!sheet.Skills.ContainsKey("awareness"), "skill bonus stays off the sheet");
            var purchased = RulesHarness.Sheet(wounds: 10, maxWounds: 10);
            purchased.Talents = ["thick_hide"];
            purchased.TalentCounts["thick_hide"] = 2;
            TalentRules.ApplyStartingTalentEffects(purchased, data);
            RulesHarness.Eq(10, purchased.MaxWounds);
            RulesHarness.Eq(10, purchased.Wounds);
        });

        Test("Rules-INV-17 HookedEffectKeys stays the current 19 keys in order", () =>
        {
            RulesHarness.Seq(
            [
                "initiative_bonus", "ranged_called_shot_bonus", "stun_resist_bonus", "max_wounds",
                "skill_bonus", "presence_bonus", "reload_actions", "melee_attack_bonus", "extra_dodge",
                "incoming_ranged_penalty", "survive_on_zero_wounds", "fear_test_bonus", "ranged_defence_bonus",
                "reroll_initiative", "shock_fracture_reduction", "corruption_resist_bonus", "ranged_damage_bonus",
                "critical_survive", "rumour_bonus",
            ], TalentRules.HookedEffectKeys);
        });

        return tests;
    }
}

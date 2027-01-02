using VesperInquest.Core;

namespace VesperInquest.Tests.Refactor.Entities;

static class EntitiesCharGenTests
{
    public static List<(string Name, Action Body)> RunAll()
    {
        var tests = new List<(string, Action)>();
        void Test(string name, Action body) => tests.Add((name, body));
        var catalog = EntitiesKit.Chargen;

        Test("Entities-INV-33 chargen characteristic ids are the nine d100 stats", () =>
        {
            var ids = catalog.Root.GetProperty("characteristic_ids").EnumerateArray().Select(v => v.GetString()!).ToArray();
            EntitiesKit.Seq(["mel", "mrk", "str", "tgh", "agil", "int", "per", "wp", "prs"], ids);
        });

        Test("Entities-INV-34 rolled characteristics need 18 d10 faces in 1..10", () =>
        {
            var faces = Enumerable.Repeat(5, 18).ToArray();
            var rolled = CharGen.RollCharacteristics(catalog, "ash_hab_stacks", dice: faces);
            var chars = (Dictionary<string, int>)rolled["characteristics"]!;
            EntitiesKit.Eq(30, chars["mel"]);
            EntitiesKit.Eq(35, chars["per"]);
            EntitiesKit.Eq(25, chars["tgh"]);
            EntitiesKit.Eq("ash_hab_stacks", rolled["homeworld_id"]);
            EntitiesKit.ThrowsCode<CharGenException>(
                () => CharGen.RollCharacteristics(catalog, "ash_hab_stacks", dice: Enumerable.Repeat(5, 17).ToArray()),
                "invalid_dice");
            EntitiesKit.ThrowsCode<CharGenException>(
                () => CharGen.RollCharacteristics(catalog, "ash_hab_stacks", dice: Enumerable.Repeat(0, 18).ToArray()),
                "invalid_dice");
            EntitiesKit.ThrowsCode<CharGenException>(
                () => CharGen.RollCharacteristics(catalog, "ash_hab_stacks", dice: Enumerable.Repeat(11, 18).ToArray()),
                "invalid_dice");
            EntitiesKit.ThrowsCode<CharGenException>(
                () => CharGen.RollCharacteristics(catalog, "ash_hab_stacks"), "invalid_seed");
        });

        Test("Entities-INV-38 RollCharacteristics seed mix has no FNV; pinned seed 42", () =>
        {
            var rolled = CharGen.RollCharacteristics(catalog, "ash_hab_stacks", seed: 42);
            EntitiesKit.Seq(
                ["3", "1", "6", "3", "4", "1", "5", "2", "9", "10", "9", "5", "7", "9", "6", "1", "2", "10"],
                ((List<int>)rolled["dice"]!).Select(v => v.ToString()));
            var chars = (Dictionary<string, int>)rolled["characteristics"]!;
            EntitiesKit.Eq(24, chars["mel"]);
            EntitiesKit.Eq(29, chars["mrk"]);
            EntitiesKit.Eq(25, chars["str"]);
            EntitiesKit.Eq(22, chars["tgh"]);
            EntitiesKit.Eq(39, chars["agil"]);
            EntitiesKit.Eq(34, chars["int"]);
            EntitiesKit.Eq(41, chars["per"]);
            EntitiesKit.Eq(27, chars["wp"]);
            EntitiesKit.Eq(32, chars["prs"]);
            var named = CharGen.RollCharacteristics(catalog, "ash_hab_stacks", seed: 42);
            EntitiesKit.Eq(24, ((Dictionary<string, int>)named["characteristics"]!)["mel"]);
        });

        Test("Entities-INV-38 reroll lowest re-seeds, skips 18 faces, then draws two; replacement always used", () =>
        {
            var rolled = CharGen.RollCharacteristics(catalog, "ash_hab_stacks", seed: 42, rerollLowest: true);
            EntitiesKit.Eq("mel", rolled["rerolled_characteristic"]);
            EntitiesKit.Seq(["10", "9"], ((List<int>)rolled["reroll_dice"]!).Select(v => v.ToString()));
            EntitiesKit.Eq(19, rolled["reroll_total"]);
            EntitiesKit.Eq(39, ((Dictionary<string, int>)rolled["characteristics"]!)["mel"]);
            var injected = CharGen.RollCharacteristics(
                catalog, "ash_hab_stacks", dice: Enumerable.Repeat(4, 18).ToArray(),
                rerollLowest: true, rerollDice: [1, 1]);
            EntitiesKit.Eq("mel", injected["rerolled_characteristic"]);
            EntitiesKit.Eq(22, ((Dictionary<string, int>)injected["characteristics"]!)["mel"], "replacement used even when lower");
        });

        Test("Entities-INV-35 point-buy spends exactly 60 with 0..15 per stat; raw homeworld id kept", () =>
        {
            var alloc = new Dictionary<string, int>
            {
                ["mel"] = 8, ["mrk"] = 8, ["str"] = 8, ["tgh"] = 8, ["agil"] = 8,
                ["int"] = 8, ["per"] = 8, ["wp"] = 4, ["prs"] = 0,
            };
            var bought = CharGen.AllocatePointBuy(catalog, alloc, "ash_hab_stacks");
            EntitiesKit.Eq("ash_hab_stacks", bought["homeworld_id"]);
            EntitiesKit.Eq(60, bought["points_spent"]);
            var chars = (Dictionary<string, int>)bought["characteristics"]!;
            EntitiesKit.Eq(33, chars["mel"]);
            EntitiesKit.Eq(28, chars["tgh"]);
            EntitiesKit.Eq(38, chars["per"]);
            EntitiesKit.Eq(25, chars["prs"]);
            var raw = CharGen.AllocatePointBuy(catalog, alloc, "ash_hab_stacks");
            EntitiesKit.Eq("ash_hab_stacks", raw["homeworld_id"]);
            var mapped = EntitiesKit.ThrowsCode<CharGenException>(
                () => CharGen.AllocatePointBuy(catalog, alloc, "feral_world"), "unknown_homeworld");
            EntitiesKit.Eq("unknown homeworld: 'bracken_world'", mapped.Message);
            alloc["prs"] = 1;
            EntitiesKit.ThrowsCode<CharGenException>(() => CharGen.AllocatePointBuy(catalog, alloc), "invalid_points");
            alloc["prs"] = 0;
            alloc["mel"] = 16;
            EntitiesKit.ThrowsCode<CharGenException>(() => CharGen.AllocatePointBuy(catalog, alloc), "invalid_allocation");
        });

        Test("Entities-INV-36 INV-37 chargen wounds and sparks; preserved bug B23, fix later", () =>
        {
            var built = CharGen.BuildCharacter(
                catalog, "Acolyte Vale", "ash_hab_stacks", "dock_clerk", "lanternate_watcher", "rolled",
                dice: Enumerable.Repeat(5, 18).ToArray(), talentChoice: "dock_sense", skillChoice: "survey",
                woundsRoll: 3, sparksRoll: 8, omenRoll: 1, loadoutId: "enforcer_kit");
            EntitiesKit.Eq(11, built.Member.MaxWounds);
            EntitiesKit.Eq(11, built.Member.Wounds);
            EntitiesKit.Eq(3, built.Member.SparksMax);
            EntitiesKit.Eq(3, built.Member.SparksCurrent);
            EntitiesKit.Eq(6, EntitiesKit.Data["combat"].GetProperty("starting_wounds").GetProperty("base").GetInt32());
            EntitiesKit.True(built.Member.MaxWounds != 6, "preserved bug B23, fix later: wounds come from chargen.json");
            var lowSparks = CharGen.BuildCharacter(
                catalog, "Acolyte Vale", "ash_hab_stacks", "dock_clerk", "lanternate_watcher", "rolled",
                dice: Enumerable.Repeat(5, 18).ToArray(), talentChoice: "dock_sense", skillChoice: "survey",
                woundsRoll: 1, sparksRoll: 7, omenRoll: 1);
            EntitiesKit.Eq(2, lowSparks.Member.SparksMax);
            EntitiesKit.Eq(9, lowSparks.Member.MaxWounds);
        });

        Test("Entities-INV-38 GenerateRandomAcolyte seed mix uses FNV of the name", () =>
        {
            var vale = CharGen.GenerateRandomAcolyte(catalog, "Acolyte Vale", 42);
            EntitiesKit.Eq("ash_hab_stacks", vale.Member.HomeworldId);
            EntitiesKit.Eq("parish_watch", vale.Summary["background_id"]);
            EntitiesKit.Eq("case_scribe", vale.Member.CareerId);
            EntitiesKit.Eq("snap_draw", vale.Summary["talent_choice"]);
            EntitiesKit.Eq("athletics", vale.Summary["skill_choice"]);
            EntitiesKit.Eq(1, vale.Summary["wounds_roll"]);
            EntitiesKit.Eq(6, vale.Summary["sparks_roll"]);
            EntitiesKit.Eq(99, vale.Summary["omen_roll"]);
            EntitiesKit.Eq("magister_mark", vale.Summary["omen_id"]);
            EntitiesKit.Eq(10, vale.Member.MaxWounds);
            EntitiesKit.Eq(2, vale.Member.SparksMax);
            EntitiesKit.Eq(38, vale.Member.Characteristics["mel"]);
            EntitiesKit.Eq(42, vale.Summary["seed"]);
            EntitiesKit.Seq(
                ["10", "8", "1", "9", "5", "7", "9", "3", "2", "10", "6", "9", "1", "4", "3", "8", "10", "5"],
                ((List<int>)vale.Summary["dice"]!).Select(v => v.ToString()));
            var other = CharGen.GenerateRandomAcolyte(catalog, "Acolyte Bren", 42);
            EntitiesKit.True(other.Member.HomeworldId != vale.Member.HomeworldId || other.Member.CareerId != vale.Member.CareerId
                || other.Summary["omen_roll"] is not 99);
            var bren = CharGen.GenerateRandomAcolyte(catalog, "Acolyte Bren", 45);
            EntitiesKit.Eq("lantern_archive", bren.Member.HomeworldId);
            EntitiesKit.Eq("pyre_warden", bren.Member.CareerId);
            EntitiesKit.Eq("gutter_courier", bren.Summary["background_id"]);
            EntitiesKit.Eq(11, bren.Member.MaxWounds);
            EntitiesKit.Eq(53, bren.Summary["omen_roll"]);
        });

        Test("Entities-INV-36 BuildCharacter summary, gear seeds, and locked defaults", () =>
        {
            var built = CharGen.BuildCharacter(
                catalog, "Acolyte Vale", "ash_hab_stacks", "dock_clerk", "lanternate_watcher", "rolled",
                dice: Enumerable.Repeat(5, 18).ToArray(), talentChoice: "dock_sense", skillChoice: "survey",
                woundsRoll: 3, sparksRoll: 8, omenRoll: 1, loadoutId: "enforcer_kit");
            EntitiesKit.Seq(
            [
                "name", "homeworld_id", "background_id", "career_id", "stat_mode", "talent_choice", "skill_choice",
                "wounds_roll", "sparks_roll", "omen_roll", "omen_id", "omen_name", "starting_seals", "starting_xp",
                "rank_1_title", "reroll_lowest", "rerolled_characteristic", "base_rolls", "point_buy_allocations",
                "characteristics", "seed",
            ], built.Summary.Keys);
            EntitiesKit.Eq(25, built.Member.Sway);
            EntitiesKit.Eq(1, built.Member.CareerRank);
            EntitiesKit.Eq("Wick-Watcher", built.Member.CareerRankTitle);
            EntitiesKit.Eq(400, built.Member.XpTotal);
            EntitiesKit.Eq(10, built.Member.MaxCriticalDamage);
            EntitiesKit.Seq(["Stack-Born", "Dock Clerk"], built.Member.Traits);
            EntitiesKit.Seq(["sharp_watch", "dock_sense"], built.Member.Talents);
            EntitiesKit.Eq(3, built.Member.ConsumableUses["field_apothecary_kit"]);
            EntitiesKit.Eq("enforcer_rifle", built.Member.EquippedWeapon);
            EntitiesKit.Seq(["padded_hab_vest"], built.Member.EquippedArmour);
            EntitiesKit.Eq(2, built.Member.ArmourRating);
            EntitiesKit.ThrowsCode<CharGenException>(() => CharGen.LookupOmen(0, catalog), "invalid_roll");
            EntitiesKit.ThrowsCode<CharGenException>(() => CharGen.LookupOmen(101, catalog), "invalid_roll");
            EntitiesKit.Eq("lantern_holds", CharGen.LookupOmen(1, catalog).GetProperty("id").GetString());
            EntitiesKit.Eq("magister_mark", CharGen.LookupOmen(100, catalog).GetProperty("id").GetString());
        });

        Test("Entities-INV-11 chargen lookup of voidborn reports shipborn", () =>
        {
            var ex = EntitiesKit.ThrowsCode<CharGenException>(
                () => CharGen.RollCharacteristics(catalog, "voidborn", seed: 1), "unknown_homeworld");
            EntitiesKit.Eq("unknown homeworld: 'shipborn'", ex.Message);
        });

        Test("Entities-INV-34 Fnv1a32 and LcgNext match the shared Lcg helpers", () =>
        {
            EntitiesKit.Eq(Lcg.Fnv1a32("Acolyte Vale"), CharGen.Fnv1a32("Acolyte Vale", catalog));
            EntitiesKit.Eq(Lcg.LcgNext(42), CharGen.LcgNext(42, catalog));
            EntitiesKit.Eq(Lcg.Fnv1a32("spire_underworld"), Bestiary.Fnv1a32("spire_underworld", EntitiesKit.BestiaryCatalog));
        });

        return tests;
    }
}

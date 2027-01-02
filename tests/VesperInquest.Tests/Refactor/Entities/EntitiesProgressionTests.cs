using VesperInquest.Core;

namespace VesperInquest.Tests.Refactor.Entities;

static class EntitiesProgressionTests
{
    public static List<(string Name, Action Body)> RunAll()
    {
        var tests = new List<(string, Action)>();
        void Test(string name, Action body) => tests.Add((name, body));
        var data = EntitiesKit.Data;

        MemberSnapshot Hero(int xp = 0)
        {
            var snap = EntitiesKit.Sheet(xpTotal: xp);
            Progression.EnsureProgressionState(snap, data);
            return snap;
        }

        Test("Entities-INV-40 play path adds 5; legacy AdvanceCharacteristic adds 10; preserved bug B13, fix later", () =>
        {
            EntitiesKit.Eq(5, data["progression"].GetProperty("characteristic_advance").GetProperty("bonus_per_advance").GetInt32());
            var legacy = Hero();
            Progression.AwardXp(legacy, 100);
            var before = legacy.Characteristics["mel"];
            EntitiesKit.Eq(true, Progression.AdvanceCharacteristic(data, legacy, "mel"));
            EntitiesKit.Eq(before + 10, legacy.Characteristics["mel"], "preserved bug B13, fix later");
            EntitiesKit.Eq(0, legacy.Xp);
            EntitiesKit.Eq(1, legacy.CharacteristicAdvances["mel"]);

            var play = Hero(400);
            var check = Progression.CanBuyCharacteristicAdvance(play, "mel", data);
            EntitiesKit.Eq(true, check.Ok);
            EntitiesKit.Eq(100, check.Cost);
            EntitiesKit.Eq(5, check.Bonus);
            EntitiesKit.Eq("primary", check.Aptitude);
            EntitiesKit.Eq("simple", check.Tier);
            var playBefore = play.Characteristics["mel"];
            EntitiesKit.Eq(true, Progression.BuyCharacteristicAdvance(play, "mel", data));
            EntitiesKit.Eq(playBefore + 5, play.Characteristics["mel"], "preserved bug B13, fix later");
            EntitiesKit.Eq(100, play.XpSpent);
            EntitiesKit.Eq(300, play.XpAvailable);
        });

        Test("Entities-INV-41 legacy skill advance adds 10; play path sets tier 1 bonus 0 then +10", () =>
        {
            var legacy = Hero();
            Progression.AwardXp(legacy, 100);
            EntitiesKit.Eq(true, Progression.AdvanceSkill(data, legacy, "awareness"));
            EntitiesKit.Eq(20, legacy.Skills["awareness"]);
            EntitiesKit.Throws<KeyNotFoundException>(() => Progression.AdvanceSkill(data, Hero(), "nope"));

            var play = Hero(400);
            var buyNew = Progression.CanBuySkillAdvance(play, "athletics", data);
            EntitiesKit.Eq(true, buyNew.Ok);
            EntitiesKit.Eq(1, buyNew.NextTier);
            EntitiesKit.Eq(true, Progression.BuySkillAdvance(play, "athletics", data));
            EntitiesKit.Eq(0, play.Skills["athletics"]);
            EntitiesKit.Eq(1, play.SkillTiers["athletics"]);
            EntitiesKit.Eq(true, Progression.BuySkillAdvance(play, "athletics", data));
            EntitiesKit.Eq(10, play.Skills["athletics"]);
            EntitiesKit.Eq(2, play.SkillTiers["athletics"]);
            var order = Progression.CanBuySkillAdvance(play, "athletics", data, tier: 1);
            EntitiesKit.Eq(false, order.Ok);
            EntitiesKit.Eq("must buy skill tiers in order (Trained, then +10, then +20)", order.Reason);
            var unknown = Progression.CanBuySkillAdvance(play, "nope", data);
            EntitiesKit.Eq(false, unknown.Ok);
            EntitiesKit.Eq("unknown skill: nope", unknown.Reason);
        });

        Test("Entities-INV-42 SpendSparks is a bare decrement; preserved bug B27, fix later", () =>
        {
            var snap = Hero();
            snap.Wounds = 4;
            snap.Conditions["bleeding"] = 1;
            EntitiesKit.Eq(true, Progression.SpendSparks(snap));
            EntitiesKit.Eq(1, snap.SparksCurrent, "preserved bug B27, fix later");
            EntitiesKit.Eq(4, snap.Wounds);
            EntitiesKit.Eq(1, snap.Conditions["bleeding"]);
            snap.SparksCurrent = 0;
            EntitiesKit.Eq(false, Progression.SpendSparks(snap));
            EntitiesKit.Eq(0, snap.SparksCurrent);
        });

        Test("Entities-INV-43 GainCorruption and GainFracture cap at 100 and return crossed thresholds", () =>
        {
            EntitiesKit.Seq(["10", "20", "30", "40", "50", "60", "70", "80", "90", "100"],
                Progression.CorruptionThresholds.Select(v => v.ToString()));
            EntitiesKit.Seq(Progression.CorruptionThresholds.Select(v => v.ToString()),
                Progression.FractureThresholds.Select(v => v.ToString()));
            var snap = Hero();
            EntitiesKit.Seq(["10"], Progression.GainCorruption(snap, 12).Select(v => v.ToString()));
            EntitiesKit.Eq(12, snap.Corruption);
            EntitiesKit.Seq(["20", "30", "40", "50", "60", "70", "80", "90", "100"],
                Progression.GainCorruption(snap, 200).Select(v => v.ToString()));
            EntitiesKit.Eq(100, snap.Corruption);
            EntitiesKit.Eq(0, Progression.GainFracture(snap, 5).Count);
            EntitiesKit.Eq(5, snap.Fracture);
            EntitiesKit.Throws<ArgumentOutOfRangeException>(() => Progression.GainCorruption(snap, -1));
            EntitiesKit.Throws<ArgumentOutOfRangeException>(() => Progression.GainFracture(snap, -1));
            EntitiesKit.Throws<ArgumentOutOfRangeException>(() => Progression.AwardXp(snap, -1));
        });

        Test("Entities-INV-44 GetCareerRank fallback bands and Rank N title", () =>
        {
            EntitiesKit.Throws<ArgumentOutOfRangeException>(() => Progression.GetCareerRank(-1));
            void Band(int xp, int rank, int min, int? max)
            {
                var info = Progression.GetCareerRank(xp);
                EntitiesKit.Eq(rank, info.Rank, $"xp {xp}");
                EntitiesKit.Eq($"Rank {rank}", info.Title);
                EntitiesKit.Eq(min, info.XpMin);
                EntitiesKit.Eq(max, info.XpMax);
                EntitiesKit.Eq(xp, info.XpTotal);
            }
            Band(0, 1, 0, 499);
            Band(499, 1, 0, 499);
            Band(500, 2, 500, 999);
            Band(999, 2, 500, 999);
            Band(1000, 3, 1000, 1999);
            Band(2000, 4, 2000, 2999);
            Band(3000, 5, 3000, 5999);
            Band(6000, 6, 6000, 7999);
            Band(8000, 7, 8000, 9999);
            Band(10000, 8, 10000, null);
            var titled = Progression.GetCareerRank(0, "lanternate_watcher", data);
            EntitiesKit.Eq(1, titled.Rank);
            EntitiesKit.True(titled.Title.Length > 0);
            EntitiesKit.True(titled.Title != "Rank 1");
        });

        Test("Entities-INV-58 EnsureProgressionState infers skill tiers and does not overwrite", () =>
        {
            var snap = new MemberSnapshot
            {
                Skills = new Dictionary<string, int> { ["zero"] = 0, ["one"] = 1, ["ten"] = 10, ["twenty"] = 20, ["keep"] = 0 },
                SkillTiers = new Dictionary<string, int> { ["keep"] = 2 },
            };
            Progression.EnsureProgressionState(snap);
            EntitiesKit.Eq(1, snap.SkillTiers["zero"]);
            EntitiesKit.Eq(1, snap.SkillTiers["one"]);
            EntitiesKit.Eq(2, snap.SkillTiers["ten"]);
            EntitiesKit.Eq(3, snap.SkillTiers["twenty"]);
            EntitiesKit.Eq(2, snap.SkillTiers["keep"]);
        });

        Test("Entities-INV-59 BuyTalent applies max_wounds to both pools and skill_bonus then re-infers", () =>
        {
            var snap = Hero(400);
            var wounds = snap.Wounds;
            var max = snap.MaxWounds;
            EntitiesKit.Eq(true, Progression.BuyTalent(snap, "thick_hide", data));
            EntitiesKit.Eq(max + 1, snap.MaxWounds);
            EntitiesKit.Eq(wounds + 1, snap.Wounds);
            EntitiesKit.Eq(1, snap.TalentCounts["thick_hide"]);
            EntitiesKit.True(snap.Talents.Contains("thick_hide"));
            EntitiesKit.Eq(true, Progression.BuyTalent(snap, "dock_sense", data));
            EntitiesKit.Eq(10, snap.Skills["wits"]);
            EntitiesKit.Eq(2, snap.SkillTiers["wits"]);
            var owned = Progression.CanBuyTalent(snap, "Dock Sense", data);
            EntitiesKit.Eq(false, owned.Ok);
            EntitiesKit.Eq("dock_sense is already owned", owned.Reason);
        });

        Test("Entities-INV-40 Buy APIs return false when CanBuy is not Ok; insufficient XP still returns Cost", () =>
        {
            var snap = Hero(0);
            EntitiesKit.Eq(false, Progression.BuyCharacteristicAdvance(snap, "mel", data));
            var check = Progression.CanBuyCharacteristicAdvance(snap, "mel", data);
            EntitiesKit.Eq(false, check.Ok);
            EntitiesKit.Eq("insufficient XP", check.Reason);
            EntitiesKit.Eq(100, check.Cost);
            EntitiesKit.Eq(false, Progression.AdvanceCharacteristic(data, snap, "mel"));
            var unknown = Progression.CanBuyCharacteristicAdvance(snap, "nope", data);
            EntitiesKit.Eq("unknown characteristic: nope", unknown.Reason);
        });

        Test("Entities-INV-44 AwardXp raises rank from lifetime total", () =>
        {
            var snap = Hero();
            Progression.AwardXp(snap, 500, data);
            EntitiesKit.Eq(500, snap.XpTotal);
            EntitiesKit.Eq(500, snap.XpAvailable);
            EntitiesKit.Eq(2, snap.CareerRank);
        });

        Test("Entities-INV-59 ListAvailableAdvances exposes career, xp, and row keys", () =>
        {
            var snap = Hero(400);
            var listing = Progression.ListAvailableAdvances(snap, data);
            EntitiesKit.Eq("lanternate_watcher", listing["career_id"]);
            EntitiesKit.Eq(1, listing["career_rank"]);
            EntitiesKit.Eq(400, listing["xp_available"]);
            var chars = (List<Dictionary<string, object?>>)listing["characteristics"];
            EntitiesKit.True(chars.Any(r => (string)r["id"]! == "mel"));
            var mel = chars.Single(r => (string)r["id"]! == "mel");
            EntitiesKit.Eq(true, mel["eligible"]);
            EntitiesKit.Eq(100, mel["cost"]);
            var skills = (List<Dictionary<string, object?>>)listing["skills"];
            EntitiesKit.True(skills.Any(r => (string)r["id"]! == "awareness"));
            var talents = (List<Dictionary<string, object?>>)listing["talents"];
            EntitiesKit.True(talents.Any(r => (string)r["id"]! == "thick_hide"));
        });

        return tests;
    }
}

using VesperInquest.Core;

namespace VesperInquest.Tests.Refactor.Entities;

static class EntitiesSnapshotTests
{
    public static List<(string Name, Action Body)> RunAll()
    {
        var tests = new List<(string, Action)>();
        void Test(string name, Action body) => tests.Add((name, body));

        Test("Entities-INV-01 Dead iff CriticalDamage >= MaxCriticalDamage", () =>
        {
            foreach (var (crit, max, dead) in new[] { (0, 10, false), (9, 10, false), (10, 10, true), (11, 10, true), (0, 0, true) })
            {
                var snap = EntitiesKit.Sheet(critical: crit, maxCritical: max);
                EntitiesKit.Eq(dead, snap.Dead, $"crit {crit}/{max}");
            }
        });

        Test("Entities-INV-02 Incapacitated iff Wounds <= 0 or Dead", () =>
        {
            EntitiesKit.Eq(false, EntitiesKit.Sheet(wounds: 1).Incapacitated);
            EntitiesKit.Eq(true, EntitiesKit.Sheet(wounds: 0).Incapacitated);
            EntitiesKit.Eq(true, EntitiesKit.Sheet(wounds: -1).Incapacitated);
            EntitiesKit.Eq(true, EntitiesKit.Sheet(wounds: 4, critical: 10).Incapacitated);
        });

        Test("Entities-INV-03 LightlyWounded uses hardcoded CriticalDamage < 5; preserved bug B22, fix later", () =>
        {
            var light = EntitiesKit.Sheet(wounds: 9, maxWounds: 10, critical: 4);
            EntitiesKit.Eq(true, light.LightlyWounded);
            var severe = EntitiesKit.Sheet(wounds: 9, maxWounds: 10, critical: 5);
            EntitiesKit.Eq(false, severe.LightlyWounded, "preserved bug B22, fix later: threshold stays 5 even though combat.severe_threshold is unread");
            EntitiesKit.Eq(5, EntitiesKit.Data["combat"].GetProperty("critical_damage").GetProperty("severe_threshold").GetInt32());
            EntitiesKit.Eq(false, EntitiesKit.Sheet(wounds: 10, maxWounds: 10, critical: 0).LightlyWounded);
            EntitiesKit.Eq(false, EntitiesKit.Sheet(wounds: 0, maxWounds: 10, critical: 0).LightlyWounded);
        });

        Test("Entities-INV-04 XpAvailable is Max(0, XpTotal - XpSpent)", () =>
        {
            EntitiesKit.Eq(0, EntitiesKit.Sheet(xpTotal: 0, xpSpent: 0).XpAvailable);
            EntitiesKit.Eq(70, EntitiesKit.Sheet(xpTotal: 100, xpSpent: 30).XpAvailable);
            EntitiesKit.Eq(0, EntitiesKit.Sheet(xpTotal: 10, xpSpent: 40).XpAvailable);
        });

        Test("Entities-INV-05 TakeDamage non-positive is a no-op", () =>
        {
            foreach (var amount in new[] { 0, -1, -20 })
            {
                var snap = EntitiesKit.Sheet(wounds: 6, maxWounds: 10, critical: 2);
                var outcome = snap.TakeDamage(amount);
                EntitiesKit.Eq(0, outcome.WoundsLost);
                EntitiesKit.Eq(0, outcome.CriticalGained);
                EntitiesKit.Eq(2, outcome.CriticalDamage);
                EntitiesKit.Eq(false, outcome.Incapacitated);
                EntitiesKit.Eq(false, outcome.Dead);
                EntitiesKit.Eq(6, snap.Wounds);
                EntitiesKit.Eq(2, snap.CriticalDamage);
            }
        });

        Test("Entities-INV-06 TakeDamage spill, floor, and critical cap", () =>
        {
            var table = new (int Wounds, int Crit, int Amount, int Lost, int Gained, int AfterW, int AfterC, bool Inc, bool Dead)[]
            {
                (5, 0, 3, 3, 0, 2, 0, false, false),
                (5, 0, 5, 5, 0, 0, 0, true, false),
                (5, 0, 7, 5, 2, 0, 2, true, false),
                (0, 8, 5, 0, 2, 0, 10, true, true),
                (1, 9, 4, 1, 1, 0, 10, true, true),
                (4, 0, 1, 1, 0, 3, 0, false, false),
            };
            foreach (var row in table)
            {
                var snap = EntitiesKit.Sheet(wounds: row.Wounds, maxWounds: 10, critical: row.Crit, maxCritical: 10);
                var outcome = snap.TakeDamage(row.Amount);
                EntitiesKit.Eq(row.Lost, outcome.WoundsLost, $"lost amount {row.Amount}");
                EntitiesKit.Eq(row.Gained, outcome.CriticalGained, $"gained amount {row.Amount}");
                EntitiesKit.Eq(row.AfterW, snap.Wounds);
                EntitiesKit.Eq(row.AfterC, snap.CriticalDamage);
                EntitiesKit.Eq(row.Inc, outcome.Incapacitated);
                EntitiesKit.Eq(row.Dead, outcome.Dead);
            }
        });

        Test("Entities-INV-07 TakeDamage writes only wounds and critical pool", () =>
        {
            var snap = EntitiesKit.Sheet(wounds: 8);
            snap.Talents = ["last_wick"];
            snap.ArmourRating = 4;
            snap.ArmourByLocation["body"] = 4;
            snap.Fatigue = 2;
            snap.Conditions["bleeding"] = 1;
            snap.TakeDamage(3);
            EntitiesKit.Seq(["last_wick"], snap.Talents);
            EntitiesKit.Eq(4, snap.ArmourRating);
            EntitiesKit.Eq(4, snap.ArmourByLocation["body"]);
            EntitiesKit.Eq(2, snap.Fatigue);
            EntitiesKit.Eq(1, snap.Conditions["bleeding"]);
            EntitiesKit.Eq(5, snap.Wounds);
        });

        Test("Entities-INV-08 FromDict clamps CriticalDamage into [0, Max(MaxCriticalDamage, 0)]", () =>
        {
            var high = MemberSnapshot.FromDict(new Dictionary<string, object?>
            {
                ["critical_damage"] = 99, ["max_critical_damage"] = 10,
            });
            EntitiesKit.Eq(10, high.CriticalDamage);
            var low = MemberSnapshot.FromDict(new Dictionary<string, object?>
            {
                ["critical_damage"] = -4, ["max_critical_damage"] = 10,
            });
            EntitiesKit.Eq(0, low.CriticalDamage);
            var zeroCap = MemberSnapshot.FromDict(new Dictionary<string, object?>
            {
                ["critical_damage"] = 3, ["max_critical_damage"] = 0,
            });
            EntitiesKit.Eq(0, zeroCap.CriticalDamage);
        });

        Test("Entities-INV-09 FromDict clamps Fatigue to >= 0", () =>
        {
            EntitiesKit.Eq(0, MemberSnapshot.FromDict(new Dictionary<string, object?> { ["fatigue"] = -3 }).Fatigue);
            EntitiesKit.Eq(0, MemberSnapshot.FromDict(new Dictionary<string, object?>()).Fatigue);
            EntitiesKit.Eq(4, MemberSnapshot.FromDict(new Dictionary<string, object?> { ["fatigue"] = 4 }).Fatigue);
        });

        Test("Entities-INV-10 characteristic hydrate maps ws/bs/fel and current keys win", () =>
        {
            var mapped = MemberSnapshot.FromDict(new Dictionary<string, object?>
            {
                ["characteristics"] = new Dictionary<string, object?> { ["ws"] = 31, ["bs"] = 32, ["fel"] = 33, ["str"] = 34 },
            });
            EntitiesKit.Eq(31, mapped.Characteristics["mel"]);
            EntitiesKit.Eq(32, mapped.Characteristics["mrk"]);
            EntitiesKit.Eq(33, mapped.Characteristics["prs"]);
            EntitiesKit.Eq(34, mapped.Characteristics["str"]);
            EntitiesKit.True(!mapped.Characteristics.ContainsKey("ws"));
            var both = MemberSnapshot.FromDict(new Dictionary<string, object?>
            {
                ["characteristics"] = new Dictionary<string, object?> { ["ws"] = 11, ["mel"] = 44 },
            });
            EntitiesKit.Eq(44, both.Characteristics["mel"]);
        });

        Test("Entities-INV-11 homeworld hydrate maps feral_world and voidborn", () =>
        {
            EntitiesKit.Eq("bracken_world", MemberSnapshot.FromDict(new Dictionary<string, object?> { ["homeworld_id"] = "feral_world" }).HomeworldId);
            EntitiesKit.Eq("shipborn", MemberSnapshot.FromDict(new Dictionary<string, object?> { ["homeworld_id"] = "voidborn" }).HomeworldId);
            EntitiesKit.Eq("lantern_archive", MemberSnapshot.FromDict(new Dictionary<string, object?> { ["homeworld_id"] = "lantern_archive" }).HomeworldId);
            var lookup = EntitiesKit.ThrowsCode<CharGenException>(
                () => CharGen.RollCharacteristics(EntitiesKit.Chargen, "feral_world", seed: 1), "unknown_homeworld");
            EntitiesKit.Eq("unknown homeworld: 'bracken_world'", lookup.Message);
        });

        Test("Entities-INV-12 ToDict omits empty optional collections and empty equipped_weapon", () =>
        {
            var payload = new MemberSnapshot().ToDict();
            foreach (var key in new[] { "characteristic_advances", "skill_advances", "skill_tiers", "talent_counts", "armour_by_location", "consumable_uses", "equipped_weapon" })
                EntitiesKit.True(!payload.ContainsKey(key), key);
            var filled = EntitiesKit.Sheet();
            filled.CharacteristicAdvances["mel"] = 1;
            filled.SkillAdvances["awareness"] = 1;
            filled.SkillTiers["awareness"] = 2;
            filled.TalentCounts["sharp_watch"] = 1;
            filled.ArmourByLocation["body"] = 2;
            filled.ConsumableUses["field_apothecary_kit"] = 3;
            filled.EquippedWeapon = "enforcer_rifle";
            var written = filled.ToDict();
            EntitiesKit.True(written.ContainsKey("characteristic_advances"));
            EntitiesKit.True(written.ContainsKey("equipped_weapon"));
            EntitiesKit.Eq("enforcer_rifle", written["equipped_weapon"]);
        });

        Test("Entities-INV-13 ToDict always writes the locked key set including empty collections", () =>
        {
            string[] always =
            [
                "name", "homeworld_id", "career_id", "characteristics", "skills", "talents", "traits", "gear",
                "max_wounds", "wounds", "critical_damage", "max_critical_damage", "corruption", "fracture", "xp",
                "armour_rating", "psychic", "xp_total", "xp_spent", "career_rank", "career_rank_title", "blights",
                "disorders", "lost_to_hollow", "mind_shattered", "channel_rating", "known_powers", "sustained_powers",
                "sparks_max", "sparks_current", "fatigue", "conditions", "inventory", "equipped_armour",
                "equipped_gear", "crowns", "sway",
            ];
            var payload = new MemberSnapshot().ToDict();
            EntitiesKit.Seq(always, payload.Keys);
            EntitiesKit.Eq(1, payload["max_wounds"]);
            EntitiesKit.Eq(1, payload["wounds"]);
            EntitiesKit.Eq(25, payload["sway"]);
            EntitiesKit.Eq(2, payload["sparks_max"]);
            var empty = MemberSnapshot.FromDict(null);
            EntitiesKit.Eq("", empty.Name);
            EntitiesKit.Eq(1, empty.MaxWounds);
            EntitiesKit.Eq(1, empty.Wounds);
            EntitiesKit.Eq(25, empty.Sway);
        });

        Test("Entities-INV-01 Bonus missing key and characteristic below 1", () =>
        {
            var snap = EntitiesKit.Sheet();
            EntitiesKit.Eq(2, snap.Bonus("mel"));
            EntitiesKit.Eq(3, snap.Bonus("per"));
            EntitiesKit.Throws<KeyNotFoundException>(() => snap.Bonus("nope"));
            snap.Characteristics["mel"] = 0;
            EntitiesKit.Throws<ArgumentOutOfRangeException>(() => snap.Bonus("mel"));
        });

        Test("Entities-INV-08 FromDict legacy insanity, influence, and wounds defaults", () =>
        {
            var legacy = MemberSnapshot.FromDict(new Dictionary<string, object?>
            {
                ["insanity"] = 7, ["influence"] = 11, ["max_wounds"] = 9,
            });
            EntitiesKit.Eq(7, legacy.Fracture);
            EntitiesKit.Eq(11, legacy.Sway);
            EntitiesKit.Eq(9, legacy.Wounds, "missing wounds uses max_wounds");
            var presentZero = MemberSnapshot.FromDict(new Dictionary<string, object?>
            {
                ["max_wounds"] = 9, ["wounds"] = null,
            });
            EntitiesKit.Eq(0, presentZero.Wounds, "present wounds uses default 0");
            EntitiesKit.ThrowsCode<SaveLoadException>(
                () => MemberSnapshot.FromDict(new Dictionary<string, object?> { ["wounds"] = "nope" }), "invalid_save");
        });

        return tests;
    }
}

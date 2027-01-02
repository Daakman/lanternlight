using System.Text.Json;
using VesperInquest.Core;

/// <summary>Catalog-INV-07..13, 21..26, 55: GameData validators and shipped field pins.</summary>
static class CatalogRefactorGameDataValidateTests
{
    public static List<(string Name, Action Body)> Collect()
    {
        var tests = new List<(string, Action)>();
        void Test(string name, Action body) => tests.Add((name, body));
        var data = GameData.LoadFromDirectory(CatalogRefactorTemp.DataDir);

        Test("Catalog-INV-07 starting_wounds must be an object and stays unused for chargen", () =>
        {
            CatalogRefactorAssert.Eq(JsonValueKindObject(data, "combat", "starting_wounds"), true);
            CatalogRefactorAssert.Eq(6, data["combat"].GetProperty("starting_wounds").GetProperty("base").GetInt32());
            CatalogRefactorAssert.Eq(1, data["combat"].GetProperty("starting_wounds").GetProperty("per_toughness_bonus").GetInt32());
            CatalogRefactorAssert.Eq(5, data["combat"].GetProperty("starting_wounds").GetProperty("die_sides").GetInt32());
            CatalogRefactorAssert.Eq(1, data["combat"].GetProperty("starting_wounds").GetProperty("die_count").GetInt32());
            CatalogRefactorTemp.WithCopy(tmp =>
            {
                CatalogRefactorTemp.Mutate(tmp, "combat.json", n => n.AsObject().Remove("starting_wounds"));
                CatalogRefactorAssert.Throws<InvalidDataException>(() => GameData.LoadFromDirectory(tmp),
                    "combat.json: needs 'starting_wounds' and 'critical_damage' objects");
            });
            CatalogRefactorTemp.WithCopy(tmp =>
            {
                CatalogRefactorTemp.Mutate(tmp, "combat.json", n => n["starting_wounds"] = 6);
                CatalogRefactorAssert.Throws<InvalidDataException>(() => GameData.LoadFromDirectory(tmp),
                    "combat.json: needs 'starting_wounds' and 'critical_damage' objects");
            });
            var chargen = CharGen.LoadChargenData(Path.Combine(CatalogRefactorTemp.DataDir, "chargen.json"));
            CatalogRefactorAssert.True(chargen.Root.TryGetProperty("rules", out _), "chargen rules");
        });

        Test("Catalog-INV-08 lanterns_wrath and tactical_actions may be missing or altered", () =>
        {
            CatalogRefactorAssert.True(data["combat"].TryGetProperty("tactical_actions", out var actions));
            CatalogRefactorAssert.Eq(10, actions.GetProperty("half_aim").GetProperty("bonus").GetInt32());
            CatalogRefactorAssert.Eq(20, actions.GetProperty("full_aim").GetProperty("bonus").GetInt32());
            CatalogRefactorAssert.True(data["combat"].GetProperty("lanterns_wrath").GetProperty("enabled").GetBoolean());
            CatalogRefactorAssert.Eq(5, data["combat"].GetProperty("lanterns_wrath").GetProperty("max_extra_dice").GetInt32());
            CatalogRefactorTemp.WithCopy(tmp =>
            {
                CatalogRefactorTemp.Mutate(tmp, "combat.json", n => n.AsObject().Remove("lanterns_wrath"));
                CatalogRefactorTemp.Mutate(tmp, "combat.json", n => n.AsObject().Remove("tactical_actions"));
                var loaded = GameData.LoadFromDirectory(tmp);
                CatalogRefactorAssert.True(!loaded["combat"].TryGetProperty("lanterns_wrath", out _));
                CatalogRefactorAssert.True(!loaded["combat"].TryGetProperty("tactical_actions", out _));
            });
            CatalogRefactorTemp.WithCopy(tmp =>
            {
                CatalogRefactorTemp.Mutate(tmp, "combat.json", n => n["lanterns_wrath"]!["enabled"] = false);
                CatalogRefactorTemp.Mutate(tmp, "combat.json", n => n["tactical_actions"]!["half_aim"]!["bonus"] = 99);
                var loaded = GameData.LoadFromDirectory(tmp);
                CatalogRefactorAssert.True(!loaded["combat"].GetProperty("lanterns_wrath").GetProperty("enabled").GetBoolean());
                CatalogRefactorAssert.Eq(99, loaded["combat"].GetProperty("tactical_actions").GetProperty("half_aim").GetProperty("bonus").GetInt32());
            });
        });

        Test("Catalog-INV-09 critical_damage.max must be int32 and severe_threshold is unread", () =>
        {
            CatalogRefactorAssert.Eq(10, data["combat"].GetProperty("critical_damage").GetProperty("max").GetInt32());
            CatalogRefactorAssert.Eq(5, data["combat"].GetProperty("critical_damage").GetProperty("severe_threshold").GetInt32());
            CatalogRefactorTemp.WithCopy(tmp =>
            {
                CatalogRefactorTemp.Mutate(tmp, "combat.json", n => n["critical_damage"]!.AsObject().Remove("severe_threshold"));
                var loaded = GameData.LoadFromDirectory(tmp);
                CatalogRefactorAssert.Eq(10, loaded["combat"].GetProperty("critical_damage").GetProperty("max").GetInt32());
            });
            CatalogRefactorTemp.WithCopy(tmp =>
            {
                CatalogRefactorTemp.Mutate(tmp, "combat.json", n => n["critical_damage"]!["max"] = "10");
                CatalogRefactorAssert.Throws<InvalidDataException>(() => GameData.LoadFromDirectory(tmp),
                    "combat.json: critical_damage.max must be an integer");
            });
        });

        Test("Catalog-INV-10 hit_locations cover 1..10 with all six locations", () =>
        {
            var bands = data["combat"].GetProperty("hit_locations").EnumerateArray().ToArray();
            CatalogRefactorAssert.Eq(6, bands.Length);
            CatalogRefactorAssert.Eq(1, bands[0].GetProperty("min").GetInt32());
            CatalogRefactorAssert.Eq(1, bands[0].GetProperty("max").GetInt32());
            CatalogRefactorAssert.Eq("head", bands[0].GetProperty("location").GetString());
            CatalogRefactorAssert.Eq(4, bands[3].GetProperty("min").GetInt32());
            CatalogRefactorAssert.Eq(6, bands[3].GetProperty("max").GetInt32());
            CatalogRefactorAssert.Eq("body", bands[3].GetProperty("location").GetString());
            CatalogRefactorAssert.Eq(9, bands[5].GetProperty("min").GetInt32());
            CatalogRefactorAssert.Eq(10, bands[5].GetProperty("max").GetInt32());
            CatalogRefactorAssert.Eq("left_leg", bands[5].GetProperty("location").GetString());
            CatalogRefactorTemp.WithCopy(tmp =>
            {
                CatalogRefactorTemp.Mutate(tmp, "combat.json", n => n["hit_locations"] = new System.Text.Json.Nodes.JsonArray());
                CatalogRefactorAssert.Throws<InvalidDataException>(() => GameData.LoadFromDirectory(tmp),
                    "combat.json: hit_locations must be a non-empty list");
            });
            CatalogRefactorTemp.WithCopy(tmp =>
            {
                CatalogRefactorTemp.Mutate(tmp, "combat.json", n => n["hit_locations"]![0]!["max"] = 2);
                CatalogRefactorAssert.Throws<InvalidDataException>(() => GameData.LoadFromDirectory(tmp),
                    "combat.json: hit_locations must cover 1..10 contiguously without gaps or overlaps");
            });
        });

        Test("Catalog-INV-11 weapon damage, type, and damage_type stay locked", () =>
        {
            foreach (var weapon in data["weapons"].GetProperty("weapons").EnumerateArray())
            {
                var type = weapon.GetProperty("type").GetString();
                CatalogRefactorAssert.True(type is "melee" or "ranged", type ?? "");
                var damageType = weapon.GetProperty("damage_type").GetString();
                CatalogRefactorAssert.True(damageType is "impact" or "rending" or "energy" or "explosive", damageType ?? "");
            }
            CatalogRefactorTemp.WithCopy(tmp =>
            {
                CatalogRefactorTemp.Mutate(tmp, "weapons.json", n => n["weapons"]![0]!["damage"] = "banana");
                CatalogRefactorAssert.Throws<InvalidDataException>(() => GameData.LoadFromDirectory(tmp),
                    "weapons.json: 'sunlance_rifle' has bad damage expression 'banana'");
            });
            CatalogRefactorTemp.WithCopy(tmp =>
            {
                CatalogRefactorTemp.Mutate(tmp, "weapons.json", n => n["weapons"]![0]!["type"] = "thrown");
                CatalogRefactorAssert.Throws<InvalidDataException>(() => GameData.LoadFromDirectory(tmp),
                    "weapons.json: 'sunlance_rifle' has unknown type 'thrown'");
            });
            CatalogRefactorTemp.WithCopy(tmp =>
            {
                CatalogRefactorTemp.Mutate(tmp, "weapons.json", n => n["weapons"]![0]!["damage_type"] = "holy");
                CatalogRefactorAssert.Throws<InvalidDataException>(() => GameData.LoadFromDirectory(tmp),
                    "weapons.json: 'sunlance_rifle' has unknown damage_type 'holy'");
            });
        });

        Test("Catalog-INV-12 characteristic ids, abbr, and difficulty stay required", () =>
        {
            CatalogRefactorAssert.Seq(
                ["mel", "mrk", "str", "tgh", "agil", "int", "per", "wp", "prs"],
                data["characteristics"].GetProperty("characteristics").EnumerateArray().Select(c => c.GetProperty("id").GetString()!));
            foreach (var characteristic in data["characteristics"].GetProperty("characteristics").EnumerateArray())
                CatalogRefactorAssert.True(!string.IsNullOrEmpty(characteristic.GetProperty("abbr").GetString()),
                    characteristic.GetProperty("id").GetString() ?? "");
            CatalogRefactorAssert.Eq(4, data["characteristics"].GetProperty("difficulty").EnumerateObject().Count());
            CatalogRefactorTemp.WithCopy(tmp =>
            {
                CatalogRefactorTemp.Mutate(tmp, "characteristics.json", n => n["characteristics"]![0]!.AsObject().Remove("abbr"));
                CatalogRefactorAssert.Throws<InvalidDataException>(() => GameData.LoadFromDirectory(tmp),
                    "characteristics.json: 'mel' has no 'abbr'");
            });
            CatalogRefactorTemp.WithCopy(tmp =>
            {
                CatalogRefactorTemp.Mutate(tmp, "characteristics.json", n => n["difficulty"] = new System.Text.Json.Nodes.JsonObject());
                CatalogRefactorAssert.Throws<InvalidDataException>(() => GameData.LoadFromDirectory(tmp),
                    "characteristics.json: missing or empty 'difficulty'");
            });
        });

        Test("Catalog-INV-13 every skill characteristic is a known id", () =>
        {
            var charIds = data["characteristics"].GetProperty("characteristics").EnumerateArray()
                .Select(c => c.GetProperty("id").GetString()!).ToHashSet(StringComparer.Ordinal);
            foreach (var skill in data["skills"].GetProperty("skills").EnumerateArray())
                CatalogRefactorAssert.True(charIds.Contains(skill.GetProperty("characteristic").GetString()!),
                    skill.GetProperty("id").GetString() ?? "");
            CatalogRefactorAssert.Eq("athletics", data["skills"].GetProperty("skills")[0].GetProperty("id").GetString());
            CatalogRefactorTemp.WithCopy(tmp =>
            {
                CatalogRefactorTemp.Mutate(tmp, "skills.json", n => n["skills"]![0]!["characteristic"] = "nope");
                CatalogRefactorAssert.Throws<InvalidDataException>(() => GameData.LoadFromDirectory(tmp),
                    "skills.json: 'athletics' uses unknown characteristic 'nope'");
            });
        });

        Test("Catalog-INV-21 investigation discretion, clues, and lead statuses stay exact", () =>
        {
            var discretion = data["investigation"].GetProperty("discretion");
            CatalogRefactorAssert.Eq(0, discretion.GetProperty("min").GetInt32());
            CatalogRefactorAssert.Eq(100, discretion.GetProperty("max").GetInt32());
            CatalogRefactorAssert.Eq(50, discretion.GetProperty("default").GetInt32());
            CatalogRefactorAssert.Seq(["compromised", "watched", "unnoticed", "ghost_retinue", "invisible"],
                discretion.GetProperty("bands").EnumerateArray().Select(b => b.GetProperty("id").GetString()!));
            CatalogRefactorAssert.Seq(["physical", "testimony", "ledger", "hollow_trace"],
                data["investigation"].GetProperty("investigation").GetProperty("clue_categories").EnumerateArray().Select(v => v.GetString()!));
            CatalogRefactorAssert.Seq(["uninvestigated", "active", "resolved", "dead_end"],
                data["investigation"].GetProperty("investigation").GetProperty("lead_statuses").EnumerateArray().Select(v => v.GetString()!));
            CatalogRefactorTemp.WithCopy(tmp =>
            {
                CatalogRefactorTemp.Mutate(tmp, "investigation.json", n => n["discretion"]!["default"] = 101);
                CatalogRefactorAssert.Throws<InvalidDataException>(() => GameData.LoadFromDirectory(tmp),
                    "investigation.json: discretion.default must sit inside min-max");
            });
            CatalogRefactorTemp.WithCopy(tmp =>
            {
                CatalogRefactorTemp.Mutate(tmp, "investigation.json", n => n["investigation"]!["clue_categories"] = new System.Text.Json.Nodes.JsonArray("physical"));
                CatalogRefactorAssert.Throws<InvalidDataException>(() => GameData.LoadFromDirectory(tmp),
                    "investigation.json: clue categories must be physical, testimony, ledger, hollow_trace");
            });
        });

        Test("Catalog-INV-22 powers casting modes and over-100 peril tables stay locked", () =>
        {
            CatalogRefactorAssert.Seq(["restrained", "unrestrained", "overdriven"],
                data["perils"].GetProperty("casting_modes").EnumerateObject().Select(p => p.Name));
            var lastRipple = data["perils"].GetProperty("hollow_ripples").EnumerateArray().Last();
            CatalogRefactorAssert.True(lastRipple.GetProperty("max").GetInt32() >= 100);
            CatalogRefactorAssert.Eq(999, data["perils"].GetProperty("hollow_backlash").EnumerateArray().Last().GetProperty("max").GetInt32());
            CatalogRefactorAssert.True(data["perils"].GetProperty("hollow_ripples").EnumerateArray()
                .Any(entry => entry.TryGetProperty("escalate_to_perils", out var flag) && flag.GetBoolean()));
            CatalogRefactorTemp.WithCopy(tmp =>
            {
                CatalogRefactorTemp.Mutate(tmp, "perils.json", n => n["casting_modes"]!["extra"] = new System.Text.Json.Nodes.JsonObject());
                CatalogRefactorAssert.Throws<InvalidDataException>(() => GameData.LoadFromDirectory(tmp),
                    "perils.json: casting_modes must define restrained, unrestrained, and overdriven");
            });
            CatalogRefactorTemp.WithCopy(tmp =>
            {
                CatalogRefactorTemp.Mutate(tmp, "perils.json", n =>
                {
                    foreach (var ripple in n["hollow_ripples"]!.AsArray())
                        ripple!.AsObject().Remove("escalate_to_perils");
                });
                CatalogRefactorAssert.Throws<InvalidDataException>(() => GameData.LoadFromDirectory(tmp),
                    "perils.json: hollow_ripples needs at least one escalating band");
            });
        });

        Test("Catalog-INV-23 Catalog-INV-55 ignore_armour stays on backlash rows and unread by validation", () =>
        {
            var backlash = data["perils"].GetProperty("hollow_backlash").EnumerateArray().ToArray();
            CatalogRefactorAssert.True(backlash[0].GetProperty("effects").GetProperty("ignore_armour").GetBoolean());
            CatalogRefactorAssert.Eq("feedback_burn", backlash[0].GetProperty("id").GetString());
            CatalogRefactorAssert.True(backlash[6].GetProperty("effects").GetProperty("ignore_armour").GetBoolean());
            CatalogRefactorAssert.True(backlash[7].GetProperty("effects").GetProperty("ignore_armour").GetBoolean());
            CatalogRefactorAssert.True(backlash[9].GetProperty("effects").GetProperty("ignore_armour").GetBoolean());
            CatalogRefactorAssert.True(backlash[11].GetProperty("effects").GetProperty("ignore_armour").GetBoolean());
            data.ValidatePowersData();
            CatalogRefactorTemp.WithCopy(tmp =>
            {
                CatalogRefactorTemp.Mutate(tmp, "perils.json", n => n["hollow_backlash"]![1]!["effects"]!["ignore_armour"] = true);
                var loaded = GameData.LoadFromDirectory(tmp);
                CatalogRefactorAssert.True(loaded["perils"].GetProperty("hollow_backlash")[1].GetProperty("effects").GetProperty("ignore_armour").GetBoolean());
            });
        });

        Test("Catalog-INV-24 wound severity, location effects, and damage type riders stay exact", () =>
        {
            var bands = data["criticals"].GetProperty("wound_severity_bands").EnumerateArray().ToArray();
            CatalogRefactorAssert.Eq(4, bands.Length);
            CatalogRefactorAssert.Eq("staggered", bands[0].GetProperty("id").GetString());
            CatalogRefactorAssert.Eq(1, bands[0].GetProperty("min").GetInt32());
            CatalogRefactorAssert.Eq(3, bands[0].GetProperty("max").GetInt32());
            CatalogRefactorAssert.True(!bands[0].GetProperty("instant_death").GetBoolean());
            CatalogRefactorAssert.Eq("slain", bands[3].GetProperty("id").GetString());
            CatalogRefactorAssert.Eq(10, bands[3].GetProperty("min").GetInt32());
            CatalogRefactorAssert.Eq(JsonValueKind.Null, bands[3].GetProperty("max").ValueKind);
            CatalogRefactorAssert.True(bands[3].GetProperty("instant_death").GetBoolean());
            CatalogRefactorAssert.Eq(6, data["criticals"].GetProperty("location_effects").GetArrayLength());
            CatalogRefactorAssert.Eq(JsonValueKind.Null, data["criticals"].GetProperty("damage_type_riders").GetProperty("impact").ValueKind);
            CatalogRefactorAssert.Eq("bleeding", data["criticals"].GetProperty("damage_type_riders").GetProperty("rending").GetString());
            CatalogRefactorAssert.Eq("burning", data["criticals"].GetProperty("damage_type_riders").GetProperty("energy").GetString());
            CatalogRefactorAssert.Eq("concussed", data["criticals"].GetProperty("damage_type_riders").GetProperty("explosive").GetString());
            CatalogRefactorTemp.WithCopy(tmp =>
            {
                CatalogRefactorTemp.Mutate(tmp, "criticals.json", n => n["wound_severity_bands"]![3]!["instant_death"] = false);
                CatalogRefactorAssert.Throws<InvalidDataException>(() => GameData.LoadFromDirectory(tmp),
                    "criticals.json: the top wound severity band must be instant_death");
            });
            CatalogRefactorTemp.WithCopy(tmp =>
            {
                CatalogRefactorTemp.Mutate(tmp, "criticals.json", n => n["damage_type_riders"]!.AsObject().Remove("explosive"));
                CatalogRefactorAssert.Throws<InvalidDataException>(() => GameData.LoadFromDirectory(tmp),
                    "criticals.json: damage_type_riders must name every damage type exactly once");
            });
        });

        Test("Catalog-INV-25 talent categories, tiers, and career ranks stay locked", () =>
        {
            var categories = data["talents"].GetProperty("talents").EnumerateArray()
                .Select(t => t.GetProperty("category").GetString()!).ToHashSet(StringComparer.Ordinal);
            CatalogRefactorAssert.True(categories.SetEquals(["Combat", "Social", "Lore", "Stealth", "Resilience"]));
            foreach (var talent in data["talents"].GetProperty("talents").EnumerateArray())
            {
                var tier = talent.GetProperty("tier").GetInt32();
                CatalogRefactorAssert.True(tier is >= 1 and <= 3, talent.GetProperty("id").GetString() ?? "");
            }
            var ranks = data["progression"].GetProperty("career_ranks").EnumerateArray().ToArray();
            CatalogRefactorAssert.Eq(8, ranks.Length);
            CatalogRefactorAssert.Eq(1, ranks[0].GetProperty("rank").GetInt32());
            CatalogRefactorAssert.Eq(0, ranks[0].GetProperty("xp_min").GetInt32());
            CatalogRefactorAssert.Eq(499, ranks[0].GetProperty("xp_max").GetInt32());
            CatalogRefactorAssert.Eq(8, ranks[7].GetProperty("rank").GetInt32());
            CatalogRefactorAssert.Eq(JsonValueKind.Null, ranks[7].GetProperty("xp_max").ValueKind);
            CatalogRefactorTemp.WithCopy(tmp =>
            {
                CatalogRefactorTemp.Mutate(tmp, "talents.json", n => n["talents"]![0]!["tier"] = 4);
                CatalogRefactorAssert.Throws<InvalidDataException>(() => GameData.LoadFromDirectory(tmp),
                    "talents.json: 'snap_draw' tier must be 1-3");
            });
            CatalogRefactorTemp.WithCopy(tmp =>
            {
                CatalogRefactorTemp.Mutate(tmp, "progression.json", n => n["career_ranks"]![7]!["xp_max"] = 99999);
                CatalogRefactorAssert.Throws<InvalidDataException>(() => GameData.LoadFromDirectory(tmp),
                    "progression.json: the last career rank must leave xp_max open");
            });
        });

        Test("Catalog-INV-26 bonus_per_advance is a required integer and is not applied by Catalog", () =>
        {
            CatalogRefactorAssert.Eq(5, data["progression"].GetProperty("characteristic_advance").GetProperty("bonus_per_advance").GetInt32());
            CatalogRefactorTemp.WithCopy(tmp =>
            {
                CatalogRefactorTemp.Mutate(tmp, "progression.json", n => n["characteristic_advance"]!.AsObject().Remove("bonus_per_advance"));
                CatalogRefactorAssert.Throws<InvalidDataException>(() => GameData.LoadFromDirectory(tmp),
                    "progression.json: bonus_per_advance must be an integer");
            });
            CatalogRefactorTemp.WithCopy(tmp =>
            {
                CatalogRefactorTemp.Mutate(tmp, "progression.json", n => n["characteristic_advance"]!["bonus_per_advance"] = 9);
                var loaded = GameData.LoadFromDirectory(tmp);
                CatalogRefactorAssert.Eq(9, loaded["progression"].GetProperty("characteristic_advance").GetProperty("bonus_per_advance").GetInt32());
            });
        });

        return tests;
    }

    static bool JsonValueKindObject(GameData data, string key, string property) =>
        data[key].GetProperty(property).ValueKind == System.Text.Json.JsonValueKind.Object;
}

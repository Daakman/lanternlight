using System.Text.Json;
using VesperInquest.Core;

static class SparksGearParity
{
    public static List<(string Name, Action Body)> Collect(GameData data)
    {
        var tests = new List<(string, Action)>();
        void Test(string name, Action body) => tests.Add((name, body));

        JsonElement Fixtures()
        {
            return JsonDocument.Parse(File.ReadAllText(Path.Combine(TestPaths.FindTestsDir(), "sparks_gear_parity_fixtures.json"))).RootElement.Clone();
        }

        MemberSnapshot FixtureCharacter(JsonElement spec)
        {
            var fixtures = Fixtures();
            var baseSpec = fixtures.GetProperty("base_character");
            var chars = baseSpec.GetProperty("characteristics").EnumerateObject().ToDictionary(p => p.Name, p => p.Value.GetInt32());
            if (spec.TryGetProperty("characteristics", out var charOver))
                foreach (var p in charOver.EnumerateObject()) chars[p.Name] = p.Value.GetInt32();
            var character = new MemberSnapshot
            {
                Name = baseSpec.GetProperty("name").GetString()!,
                HomeworldId = baseSpec.GetProperty("homeworld_id").GetString()!,
                CareerId = baseSpec.GetProperty("career_id").GetString()!,
                Characteristics = chars,
                Skills = [],
                MaxWounds = spec.TryGetProperty("max_wounds", out var mw) ? mw.GetInt32() : baseSpec.GetProperty("max_wounds").GetInt32(),
                Wounds = spec.TryGetProperty("wounds", out var w) ? w.GetInt32() : baseSpec.GetProperty("wounds").GetInt32(),
                CriticalDamage = spec.TryGetProperty("critical_damage", out var cd) ? cd.GetInt32() : 0,
                SparksMax = spec.TryGetProperty("sparks_max", out var fm) ? fm.GetInt32() : baseSpec.GetProperty("sparks_max").GetInt32(),
                SparksCurrent = spec.TryGetProperty("sparks_current", out var fc) ? fc.GetInt32() : baseSpec.GetProperty("sparks_current").GetInt32(),
                Fatigue = spec.TryGetProperty("fatigue", out var fat) ? fat.GetInt32() : 0,
                Conditions = spec.TryGetProperty("conditions", out var cond) ? IntMap(cond) : [],
                Inventory = spec.TryGetProperty("inventory", out var inv) ? StringList(inv) : [],
                EquippedArmour = spec.TryGetProperty("equipped_armour", out var ea) ? StringList(ea) : [],
                EquippedGear = spec.TryGetProperty("equipped_gear", out var eg) ? StringList(eg) : [],
            };
            Sparks.EnsureSparksState(character, data);
            Conditions.EnsureConditionState(character);
            Equipment.EnsureEquipmentState(character);
            foreach (var gearId in character.Inventory)
            {
                try
                {
                    var gear = GameData.ById(data["gear"].GetProperty("gear"), gearId, "gear");
                    if (JsonHelpers.BoolOr(gear, "consumable", false) && !character.ConsumableUses.ContainsKey(gearId))
                        character.ConsumableUses[gearId] = JsonHelpers.IntOr(gear, "uses", 1);
                }
                catch (KeyNotFoundException) { }
            }
            return character;
        }

        Test("sparks/gear data files load", () =>
        {
            Eq(2, data["sparks"].GetProperty("starting_sparks_max").GetInt32());
            Eq(5, data["sparks"].GetProperty("uses").GetArrayLength());
            Eq(8, data["conditions"].GetProperty("conditions").GetArrayLength());
            Eq(12, data["armour"].GetProperty("armour").GetArrayLength());
            Eq(14, data["gear"].GetProperty("gear").GetArrayLength());
        });
        Test("generated character has survival defaults", () =>
        {
            var character = new MemberSnapshot { Name = "Hero", HomeworldId = "foundry_world", CareerId = "case_scribe" };
            Eq(2, character.SparksMax);
            Eq(2, character.SparksCurrent);
            Eq(0, character.Fatigue);
            Eq(0, character.Conditions.Count);
            Eq(0, character.Inventory.Count);
        });
        Test("legacy saves hydrate empty survival fields", () =>
        {
            var generated = new MemberSnapshot { Name = "Hero", HomeworldId = "spire_city", CareerId = "lanternate_watcher" };
            var payload = generated.ToDict();
            foreach (var key in new[] { "sparks_max", "sparks_current", "fatigue", "conditions", "inventory", "equipped_armour", "equipped_gear", "crowns", "consumable_uses" })
                payload.Remove(key);
            var restored = MemberSnapshot.FromDict(payload);
            Eq(2, restored.SparksMax);
            Eq(2, restored.SparksCurrent);
            Eq(0, restored.Fatigue);
            Eq(0, restored.Conditions.Count);
            Eq(0, restored.Inventory.Count);
        });
        Test("legacy sparks_points hydrates sparks_current and sparks_max", () =>
        {
            var generated = new MemberSnapshot { Name = "Hero", HomeworldId = "spire_city", CareerId = "lanternate_watcher" };
            var payload = generated.ToDict();
            payload.Remove("sparks_max");
            payload.Remove("sparks_current");
            payload["sparks_points"] = 3;
            True(!payload.ContainsKey("sparks_max") && !payload.ContainsKey("sparks_current"));
            var restored = MemberSnapshot.FromDict(payload);
            Eq(3, restored.SparksMax);
            Eq(3, restored.SparksCurrent);
            True(!generated.ToDict().ContainsKey("sparks_points"));
        });
        Test("sparks/gear fixtures: spend fate", () =>
        {
            foreach (var c in Fixtures().GetProperty("spend_sparks").EnumerateArray())
            {
                var character = FixtureCharacter(c);
                var result = Sparks.SpendSparks(new StubRng(Values(c)), character, c.GetProperty("use_id").GetString()!, data);
                var expected = c.GetProperty("expected");
                var id = c.GetProperty("id").GetString() ?? "";
                Eq(expected.GetProperty("ok").GetBoolean(), result.Ok, id);
                Eq(expected.GetProperty("sparks_current").GetInt32(), character.SparksCurrent, id);
                if (expected.TryGetProperty("reason", out var reason)) Eq(reason.GetString(), result.Reason, id);
                if (expected.TryGetProperty("wounds", out var wounds)) Eq(wounds.GetInt32(), character.Wounds, id);
                if (expected.TryGetProperty("heal_roll", out var healRoll)) Eq(healRoll.GetInt32(), result.HealRoll ?? -1, id);
                if (expected.TryGetProperty("healed", out var healed)) Eq(healed.GetInt32(), result.Healed, id);
                if (expected.TryGetProperty("fatigue", out var fatigue)) Eq(fatigue.GetInt32(), character.Fatigue, id);
                if (expected.TryGetProperty("conditions", out var conditions))
                    True(DictEq(character.Conditions, conditions), id);
                if (expected.TryGetProperty("reroll", out var reroll)) Eq(reroll.GetBoolean(), result.Reroll, id);
                if (expected.TryGetProperty("bonus_dos", out var dos)) Eq(dos.GetInt32(), result.BonusDos, id);
                if (expected.TryGetProperty("auto_win_initiative", out var init)) Eq(init.GetBoolean(), result.AutoWinInitiative, id);
            }
        });
        Test("sparks/gear fixtures: burn and refresh", () =>
        {
            foreach (var c in Fixtures().GetProperty("burn_spark").EnumerateArray())
            {
                var character = FixtureCharacter(c);
                var result = Sparks.BurnSparksToSurvive(character, data);
                var expected = c.GetProperty("expected");
                var id = c.GetProperty("id").GetString() ?? "";
                Eq(expected.GetProperty("ok").GetBoolean(), result.Ok, id);
                Eq(expected.GetProperty("sparks_max").GetInt32(), character.SparksMax, id);
                Eq(expected.GetProperty("wounds").GetInt32(), character.Wounds, id);
                if (expected.TryGetProperty("reason", out var reason)) Eq(reason.GetString(), result.Reason, id);
                if (expected.TryGetProperty("sparks_current", out var fc)) Eq(fc.GetInt32(), character.SparksCurrent, id);
                if (expected.TryGetProperty("critical_damage", out var crit)) Eq(crit.GetInt32(), character.CriticalDamage, id);
                if (expected.TryGetProperty("dead", out var dead)) Eq(dead.GetBoolean(), character.Dead, id);
                if (expected.TryGetProperty("conditions", out var conditions))
                    True(DictEq(character.Conditions, conditions), id);
                if (expected.TryGetProperty("survived", out var survived)) Eq(survived.GetBoolean(), result.Survived, id);
            }
            foreach (var c in Fixtures().GetProperty("refresh_sparks").EnumerateArray())
            {
                var character = FixtureCharacter(c);
                var result = Sparks.RefreshSparks(character, data);
                Eq(c.GetProperty("expected").GetProperty("sparks_current").GetInt32(), result.SparksCurrent, c.GetProperty("id").GetString() ?? "");
            }
        });
        Test("sparks/gear fixtures: fatigue", () =>
        {
            foreach (var c in Fixtures().GetProperty("fatigue").EnumerateArray())
            {
                var character = FixtureCharacter(c);
                var result = c.TryGetProperty("add", out var add)
                    ? Conditions.AddFatigue(character, add.GetInt32(), data)
                    : Conditions.RestFatigue(character, data, c.TryGetProperty("rest", out var rest) ? rest.GetInt32() : null);
                var expected = c.GetProperty("expected");
                var id = c.GetProperty("id").GetString() ?? "";
                Eq(expected.GetProperty("fatigue").GetInt32(), result.Fatigue, id);
                Eq(expected.GetProperty("unconscious").GetBoolean(), result.Unconscious, id);
                Eq(expected.GetProperty("test_modifier").GetInt32(), result.TestModifier, id);
                if (expected.TryGetProperty("threshold", out var threshold)) Eq(threshold.GetInt32(), result.Threshold, id);
                if (expected.TryGetProperty("conditions", out var conditions))
                    True(DictEq(character.Conditions, conditions), id);
            }
        });
        Test("sparks/gear fixtures: conditions", () =>
        {
            foreach (var c in Fixtures().GetProperty("conditions").EnumerateArray())
            {
                var character = FixtureCharacter(c);
                if (c.TryGetProperty("apply", out var apply))
                    foreach (var entry in apply.EnumerateArray())
                        Conditions.ApplyCondition(character, entry.GetProperty("id").GetString()!, data,
                            entry.TryGetProperty("rounds", out var rounds) ? rounds.GetInt32() : null);
                ConditionTickResult? last = null;
                var expired = new List<string>();
                if (c.TryGetProperty("ticks", out var ticks))
                {
                    foreach (var tick in ticks.EnumerateArray())
                    {
                        last = Conditions.TickConditions(new StubRng(Values(tick)), character, data);
                        expired.AddRange(last.Expired);
                    }
                }
                var expected = c.GetProperty("expected");
                var id = c.GetProperty("id").GetString() ?? "";
                if (expected.TryGetProperty("wounds", out var wounds)) Eq(wounds.GetInt32(), character.Wounds, id);
                if (expected.TryGetProperty("damage", out var damage)) Eq(damage.GetInt32(), last!.Damage, id);
                if (expected.TryGetProperty("conditions", out var conditions))
                    True(DictEq(character.Conditions, conditions), id);
                if (expected.TryGetProperty("expired", out var exp))
                    True(expired.SequenceEqual(exp.EnumerateArray().Select(v => v.GetString()!)), id);
                if (expected.TryGetProperty("test_modifier", out var mod))
                    Eq(mod.GetInt32(), Conditions.GetConditionTestModifier(character, data), id);
            }
        });
        Test("sparks/gear fixtures: armour", () =>
        {
            foreach (var c in Fixtures().GetProperty("armour").EnumerateArray())
            {
                var character = FixtureCharacter(c);
                ArmourEquipResult? last = null;
                if (c.TryGetProperty("equip", out var equip))
                    foreach (var armourId in equip.EnumerateArray())
                    {
                        var idToEquip = armourId.GetString()!;
                        if (!character.Inventory.Contains(idToEquip))
                            character.Inventory.Add(idToEquip);
                        last = Equipment.EquipArmour(character, idToEquip, data);
                        True(last.Ok, c.GetProperty("id").GetString() ?? "");
                    }
                if (c.TryGetProperty("unequip", out var unequip))
                    foreach (var armourId in unequip.EnumerateArray())
                    {
                        last = Equipment.UnequipArmour(character, armourId.GetString()!, data);
                        True(last.Ok, c.GetProperty("id").GetString() ?? "");
                    }
                if (c.TryGetProperty("equip_fail", out var failId))
                {
                    var failed = failId.GetString()!;
                    if (!character.Inventory.Contains(failed))
                        character.Inventory.Add(failed);
                    last = Equipment.EquipArmour(character, failed, data);
                }
                var expected = c.GetProperty("expected");
                var id = c.GetProperty("id").GetString() ?? "";
                if (expected.TryGetProperty("ok", out var ok)) Eq(ok.GetBoolean(), last!.Ok, id);
                if (expected.TryGetProperty("reason", out var reason)) Eq(reason.GetString(), last!.Reason, id);
                if (expected.TryGetProperty("location", out var location)) Eq(location.GetString(), last!.Location, id);
                True(LocationEq(Equipment.ComputeLocationArmour(character, data), expected.GetProperty("location_armour")), id);
            }
        });
        Test("sparks/gear fixtures: encumbrance and consumables", () =>
        {
            foreach (var c in Fixtures().GetProperty("encumbrance").EnumerateArray())
            {
                var character = FixtureCharacter(c);
                var result = Equipment.ComputeEncumbrance(character, data);
                var expected = c.GetProperty("expected");
                var id = c.GetProperty("id").GetString() ?? "";
                Eq(expected.GetProperty("total_weight_kg").GetDouble(), result.TotalWeightKg, id);
                Eq(expected.GetProperty("carry_limit_kg").GetDouble(), result.CarryLimitKg, id);
                Eq(expected.GetProperty("overencumbered").GetBoolean(), result.Overencumbered, id);
                Eq(expected.GetProperty("agility_penalty").GetInt32(), result.AgilityPenalty, id);
                Eq(expected.GetProperty("movement_penalty").GetInt32(), result.MovementPenalty, id);
            }
            foreach (var c in Fixtures().GetProperty("consumables").EnumerateArray())
            {
                var character = FixtureCharacter(c);
                var result = Equipment.UseConsumableGear(new StubRng(Values(c)), character, c.GetProperty("gear_id").GetString()!, data);
                var expected = c.GetProperty("expected");
                var id = c.GetProperty("id").GetString() ?? "";
                Eq(expected.GetProperty("ok").GetBoolean(), result.Ok, id);
                Eq(expected.GetProperty("uses").GetInt32(), result.Uses, id);
                if (expected.TryGetProperty("healed", out var healed)) Eq(healed.GetInt32(), result.Healed, id);
                if (expected.TryGetProperty("wounds", out var wounds)) Eq(wounds.GetInt32(), character.Wounds, id);
                if (expected.TryGetProperty("fatigue", out var fatigue)) Eq(fatigue.GetInt32(), character.Fatigue, id);
                if (expected.TryGetProperty("conditions", out var conditions))
                    True(DictEq(character.Conditions, conditions), id);
            }
        });
        return tests;
    }

    static void Eq<T>(T expected, T actual, string what = "")
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
            throw new InvalidOperationException($"{what} expected {expected}, got {actual}");
    }
    static void True(bool condition, string what = "")
    {
        if (!condition) throw new InvalidOperationException(what is { Length: > 0 } w ? w : "expected true");
    }
    static Dictionary<string, int> IntMap(JsonElement map) =>
        map.EnumerateObject().ToDictionary(p => p.Name, p => p.Value.GetInt32());
    static List<string> StringList(JsonElement array) =>
        array.EnumerateArray().Select(v => v.GetString()!).ToList();
    static int[] Values(JsonElement spec) =>
        spec.TryGetProperty("values", out var values)
            ? values.EnumerateArray().Select(v => v.GetInt32()).ToArray()
            : [];
    static bool DictEq(Dictionary<string, int> actual, JsonElement expected)
    {
        var map = IntMap(expected);
        return actual.Count == map.Count && map.All(kv => actual.TryGetValue(kv.Key, out var v) && v == kv.Value);
    }
    static bool LocationEq(Dictionary<string, int> actual, JsonElement expected)
    {
        var map = IntMap(expected);
        return actual.Count == map.Count && map.All(kv => actual.TryGetValue(kv.Key, out var v) && v == kv.Value);
    }
}

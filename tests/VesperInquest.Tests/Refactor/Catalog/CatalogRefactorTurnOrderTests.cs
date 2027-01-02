using System.Text.Json;
using System.Text.Json.Nodes;
using VesperInquest.Core;

/// <summary>Catalog-INV-27..34: turn-order parse/validate, maps rewrite, caches, combat catalog defaults.</summary>
static class CatalogRefactorTurnOrderTests
{
    public static List<(string Name, Action Body)> Collect()
    {
        var tests = new List<(string, Action)>();
        void Test(string name, Action body) => tests.Add((name, body));
        var dataDir = CatalogRefactorTemp.DataDir;

        Test("Catalog-INV-27 unknown action and reaction throw current TacticalLoopException codes", () =>
        {
            var rules = TacticalLoop.LoadTurnOrder(Path.Combine(dataDir, "turn_order.json")).Rules;
            CatalogRefactorAssert.Throws<TacticalLoopException>(() => rules.Action("nope"),
                "unknown action nope", "unknown_action");
            CatalogRefactorAssert.Throws<TacticalLoopException>(() => rules.Reaction("nope"),
                "unknown reaction nope", "unknown_reaction");
            CatalogRefactorAssert.True(!rules.TryAction("nope", out _));
            CatalogRefactorAssert.True(!rules.TryReaction("nope", out _));
            CatalogRefactorAssert.Eq("half_move", rules.Action("half_move").Id);
            CatalogRefactorAssert.Eq("dodge", rules.Reaction("dodge").Id);
            CatalogRefactorAssert.True(rules.TryCondition("burning", out var burning));
            CatalogRefactorAssert.Eq("burning", burning.Id);
            CatalogRefactorAssert.True(!rules.TryCondition("nope", out _));
            CatalogRefactorAssert.True(rules.IsPlayerFaction("lanternate"));
            CatalogRefactorAssert.True(!rules.IsPlayerFaction("opposition"));
        });

        Test("Catalog-INV-28 ValidateTurnOrder locks schema, LCG, statuses, die, and tie-break", () =>
        {
            var catalog = TacticalLoop.ValidateTurnOrder(
                JsonDocument.Parse(File.ReadAllText(Path.Combine(dataDir, "turn_order.json"))).RootElement.Clone());
            CatalogRefactorAssert.Eq(1, catalog.Rules.SchemaVersion);
            CatalogRefactorAssert.Eq(1664525, catalog.Rules.Lcg.Multiplier);
            CatalogRefactorAssert.Eq(1013904223, catalog.Rules.Lcg.Increment);
            CatalogRefactorAssert.Eq(4294967295L, catalog.Rules.Lcg.ModulusMask);
            CatalogRefactorAssert.Eq(2166136261L, catalog.Rules.Lcg.FnvOffset);
            CatalogRefactorAssert.Eq(16777619, catalog.Rules.Lcg.FnvPrime);
            CatalogRefactorAssert.Seq(["active", "victory", "defeat", "retreated"], catalog.Rules.Statuses);
            CatalogRefactorAssert.Eq(10, catalog.Rules.Initiative.DieSides);
            CatalogRefactorAssert.Seq(["initiative", "agility", "player_faction_first", "unit_id"], catalog.Rules.Initiative.TieBreak);
            CatalogRefactorTemp.WithCopy(tmp =>
            {
                CatalogRefactorTemp.Mutate(tmp, "turn_order.json", n => n["lcg"]!["multiplier"] = 1);
                CatalogRefactorAssert.Throws<TacticalLoopException>(
                    () => TacticalLoop.LoadTurnOrder(Path.Combine(tmp, "turn_order.json")),
                    "lcg.multiplier must match the shared 32-bit LCG", "invalid_lcg");
            });
            CatalogRefactorTemp.WithCopy(tmp =>
            {
                CatalogRefactorTemp.Mutate(tmp, "turn_order.json", n => n["schema_version"] = 0);
                CatalogRefactorAssert.Throws<TacticalLoopException>(
                    () => TacticalLoop.LoadTurnOrder(Path.Combine(tmp, "turn_order.json")),
                    "schema_version must be 1", "invalid_schema");
            });
            CatalogRefactorTemp.WithCopy(tmp =>
            {
                CatalogRefactorTemp.Mutate(tmp, "turn_order.json", n => n["lcg"]!["fnv_offset"] = "x");
                CatalogRefactorAssert.Throws<TacticalLoopException>(
                    () => TacticalLoop.LoadTurnOrder(Path.Combine(tmp, "turn_order.json")),
                    "lcg.fnv_offset must be an integer", "invalid_lcg");
            });
            CatalogRefactorTemp.WithCopy(tmp =>
            {
                CatalogRefactorTemp.Mutate(tmp, "turn_order.json", n => n["lcg"]!["fnv_offset"] = 1);
                var loaded = TacticalLoop.LoadTurnOrder(Path.Combine(tmp, "turn_order.json"));
                CatalogRefactorAssert.Eq(1L, loaded.Rules.Lcg.FnvOffset);
            });
        });

        Test("Catalog-INV-29 Parse does not enforce ValidateTurnOrder LCG equality", () =>
        {
            CatalogRefactorTemp.WithCopy(tmp =>
            {
                CatalogRefactorTemp.Mutate(tmp, "turn_order.json", n => n["lcg"]!["multiplier"] = 1);
                var payload = JsonDocument.Parse(File.ReadAllText(Path.Combine(tmp, "turn_order.json"))).RootElement.Clone();
                var parsed = TurnOrderRules.Parse(payload);
                CatalogRefactorAssert.Eq(1, parsed.Lcg.Multiplier);
                CatalogRefactorAssert.Eq(1, parsed.SchemaVersion);
                CatalogRefactorAssert.Throws<TacticalLoopException>(() => TacticalLoop.ValidateTurnOrder(payload),
                    "lcg.multiplier must match the shared 32-bit LCG", "invalid_lcg");
            });
            CatalogRefactorTemp.WithCopy(tmp =>
            {
                CatalogRefactorTemp.Mutate(tmp, "turn_order.json", n => n.AsObject().Remove("schema_version"));
                var payload = JsonDocument.Parse(File.ReadAllText(Path.Combine(tmp, "turn_order.json"))).RootElement.Clone();
                CatalogRefactorAssert.Eq(0, TurnOrderRules.Parse(payload).SchemaVersion);
                CatalogRefactorAssert.Throws<TacticalLoopException>(() => TacticalLoop.ValidateTurnOrder(payload),
                    "schema_version must be 1", "invalid_schema");
            });
            CatalogRefactorTemp.WithCopy(tmp =>
            {
                CatalogRefactorTemp.Mutate(tmp, "turn_order.json", n => n["schema_version"] = 2);
                var payload = JsonDocument.Parse(File.ReadAllText(Path.Combine(tmp, "turn_order.json"))).RootElement.Clone();
                CatalogRefactorAssert.Eq(2, TurnOrderRules.Parse(payload).SchemaVersion);
            });
        });

        Test("Catalog-INV-30 LoadTurnOrder(null) writes cache and explicit path does not", () =>
        {
            try
            {
                var first = TacticalLoop.LoadTurnOrder();
                CatalogRefactorAssert.Eq(1, first.Rules.SchemaVersion);
                CatalogRefactorTemp.WithCopy(tmp =>
                {
                    CatalogRefactorTemp.Mutate(tmp, "turn_order.json", n => n["ai"]!["low_health_percent"] = 11);
                    var explicitLoad = TacticalLoop.LoadTurnOrder(Path.Combine(tmp, "turn_order.json"));
                    CatalogRefactorAssert.Eq(11, explicitLoad.Rules.Ai.LowHealthPercent);
                    CatalogRefactorAssert.Eq(25, TacticalLoop.Catalog(null).Rules.Ai.LowHealthPercent);
                    CatalogRefactorAssert.Eq(11, TacticalLoop.Catalog(explicitLoad).Rules.Ai.LowHealthPercent);
                });
                CatalogRefactorAssert.Eq(25, TacticalLoop.Catalog(null).Rules.Ai.LowHealthPercent);
            }
            finally { CatalogRefactorTemp.RestoreProcessCaches(); }
        });

        Test("Catalog-INV-31 LoadTacticalMaps(null) writes cache and explicit path does not", () =>
        {
            try
            {
                var first = TacticalGrid.LoadTacticalMaps();
                var firstId = first.GetProperty("maps")[0].GetProperty("id").GetString();
                CatalogRefactorAssert.Eq("pier_nine_warehouse", firstId);
                CatalogRefactorTemp.WithCopy(tmp =>
                {
                    CatalogRefactorTemp.Mutate(tmp, "tactical_maps.json", n => n["maps"]![0]!["name"] = "Cache Probe Map");
                    var explicitLoad = TacticalGrid.LoadTacticalMaps(Path.Combine(tmp, "tactical_maps.json"));
                    CatalogRefactorAssert.Eq("Cache Probe Map", explicitLoad.GetProperty("maps")[0].GetProperty("name").GetString());
                    CatalogRefactorAssert.True(
                        TacticalGrid.Catalog(null).GetProperty("maps")[0].GetProperty("name").GetString() != "Cache Probe Map",
                        "explicit maps path wrote cache");
                    CatalogRefactorAssert.Eq("Cache Probe Map",
                        TacticalGrid.Catalog(explicitLoad).GetProperty("maps")[0].GetProperty("name").GetString());
                });
            }
            finally { CatalogRefactorTemp.RestoreProcessCaches(); }
        });

        Test("Catalog-INV-32 LoadTacticalMaps returns maps rewritten with _tiles", () =>
        {
            var maps = TacticalGrid.LoadTacticalMaps(Path.Combine(dataDir, "tactical_maps.json"));
            CatalogRefactorAssert.Eq(4, maps.GetProperty("maps").GetArrayLength());
            foreach (var battleMap in maps.GetProperty("maps").EnumerateArray())
            {
                CatalogRefactorAssert.True(battleMap.TryGetProperty("_tiles", out var tiles), battleMap.GetProperty("id").GetString() ?? "");
                CatalogRefactorAssert.Eq(battleMap.GetProperty("height").GetInt32(), tiles.GetArrayLength());
                CatalogRefactorAssert.Eq(battleMap.GetProperty("width").GetInt32(), tiles[0].GetArrayLength());
            }
            CatalogRefactorAssert.Eq("pier_nine_warehouse", maps.GetProperty("maps")[0].GetProperty("id").GetString());
            CatalogRefactorAssert.Eq(12, maps.GetProperty("maps")[0].GetProperty("_tiles").GetArrayLength());
            var disk = JsonDocument.Parse(File.ReadAllText(Path.Combine(dataDir, "tactical_maps.json"))).RootElement;
            CatalogRefactorAssert.True(!disk.GetProperty("maps")[0].TryGetProperty("_tiles", out _), "disk maps gained _tiles");
            var validated = TacticalGrid.ValidateTacticalMaps(disk.Clone());
            CatalogRefactorAssert.Eq(maps.GetRawText(), validated.GetRawText());
        });

        Test("Catalog-INV-33 BindDataDirectory clears combat cache and keeps turn-order cache", () =>
        {
            try
            {
                TacticalLoop.LoadTurnOrder();
                CatalogRefactorAssert.Eq(25, TacticalLoop.Catalog(null).Rules.Ai.LowHealthPercent);
                CatalogRefactorTemp.WithCopy(tmp =>
                {
                    CatalogRefactorTemp.Mutate(tmp, "combat.json", n => n["critical_damage"]!["max"] = 7);
                    TacticalLoop.BindDataDirectory(tmp);
                    var bound = TacticalLoop.CombatCatalog();
                    CatalogRefactorAssert.Eq(7, bound.MaxCriticalDamage);
                    CatalogRefactorAssert.Eq(25, TacticalLoop.Catalog(null).Rules.Ai.LowHealthPercent);
                    TacticalLoop.BindDataDirectory(dataDir);
                    CatalogRefactorAssert.Eq(10, TacticalLoop.CombatCatalog().MaxCriticalDamage);
                    CatalogRefactorAssert.Eq(25, TacticalLoop.Catalog(null).Rules.Ai.LowHealthPercent);
                });
            }
            finally { CatalogRefactorTemp.RestoreProcessCaches(); }
        });

        Test("Catalog-INV-34 TacticalCombatCatalog.Load treats missing files as defaults", () =>
        {
            var empty = Path.Combine(Path.GetTempPath(), "vesper-catalog-empty-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(empty);
            try
            {
                var missing = TacticalCombatCatalog.Load(empty);
                CatalogRefactorAssert.Eq(10, missing.MaxCriticalDamage);
                CatalogRefactorAssert.Eq(0, missing.HitLocations.Count);
                CatalogRefactorAssert.Eq(0, missing.FiringModes.Count);
                CatalogRefactorAssert.Eq(-10, missing.Fatigue.TestModifier);
                CatalogRefactorAssert.Eq(1, missing.Fatigue.ThresholdMinimum);
                CatalogRefactorAssert.Eq("fatigued", missing.Fatigue.FatiguedCondition);
                CatalogRefactorAssert.Eq("unconscious", missing.Fatigue.UnconsciousCondition);
            }
            finally { Directory.Delete(empty, true); }

            var parsed = TacticalCombatCatalog.Parse(default, default, default);
            CatalogRefactorAssert.Eq(10, parsed.MaxCriticalDamage);
            CatalogRefactorAssert.Eq(0, parsed.HitLocations.Count);
            CatalogRefactorAssert.Eq("unconscious", parsed.Fatigue.UnconsciousCondition);

            var shipped = TacticalCombatCatalog.Load(dataDir);
            var combat = JsonDocument.Parse(File.ReadAllText(Path.Combine(dataDir, "combat.json"))).RootElement.Clone();
            var criticals = JsonDocument.Parse(File.ReadAllText(Path.Combine(dataDir, "criticals.json"))).RootElement.Clone();
            var conditions = JsonDocument.Parse(File.ReadAllText(Path.Combine(dataDir, "conditions.json"))).RootElement.Clone();
            var fromParse = TacticalCombatCatalog.Parse(combat, criticals, conditions);
            CatalogRefactorAssert.Eq(shipped.MaxCriticalDamage, fromParse.MaxCriticalDamage);
            CatalogRefactorAssert.Eq(6, shipped.HitLocations.Count);
            CatalogRefactorAssert.Eq(1, shipped.HitLocations[0].Min);
            CatalogRefactorAssert.Eq(1, shipped.HitLocations[0].Max);
            CatalogRefactorAssert.Eq("head", shipped.HitLocations[0].Location);
            CatalogRefactorAssert.Eq(10, shipped.HitLocations[5].Max);
            CatalogRefactorAssert.Eq("left_leg", shipped.HitLocations[5].Location);
            CatalogRefactorAssert.Eq(0, shipped.FiringModes["single"].Modifier);
            CatalogRefactorAssert.Eq(96, shipped.FiringModes["single"].JamThreshold);
            CatalogRefactorAssert.Eq(5, shipped.FiringModes["semi"].Modifier);
            CatalogRefactorAssert.Eq(20, shipped.FiringModes["semi"].MarginPerExtraHit);
            CatalogRefactorAssert.Eq(4, shipped.WoundSeverityBands.Count);
            CatalogRefactorAssert.Eq("slain", shipped.WoundSeverityBands[3].Id);
            CatalogRefactorAssert.True(shipped.WoundSeverityBands[3].InstantDeath);
            CatalogRefactorAssert.True(shipped.DamageTypeRiders["impact"] is null);
            CatalogRefactorAssert.Eq("bleeding", shipped.DamageTypeRiders["rending"]);
            CatalogRefactorAssert.Eq(fromParse.HitLocations.Count, shipped.HitLocations.Count);
            CatalogRefactorAssert.Eq(fromParse.Fatigue.TestModifier, shipped.Fatigue.TestModifier);

            CatalogRefactorTemp.WithCopy(tmp =>
            {
                CatalogRefactorTemp.Mutate(tmp, "combat.json", n => n["critical_damage"]!["max"] = 0);
                CatalogRefactorAssert.Eq(10, TacticalCombatCatalog.Load(tmp).MaxCriticalDamage);
            });
        });

        return tests;
    }
}

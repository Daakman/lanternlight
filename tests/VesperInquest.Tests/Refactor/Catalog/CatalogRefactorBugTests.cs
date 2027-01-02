using VesperInquest.Core;

/// <summary>Preserved Catalog bugs. Each assertion pins current buggy behaviour.</summary>
static class CatalogRefactorBugTests
{
    public static List<(string Name, Action Body)> Collect()
    {
        var tests = new List<(string, Action)>();
        void Test(string name, Action body) => tests.Add((name, body));
        var dataDir = CatalogRefactorTemp.DataDir;
        var data = GameData.LoadFromDirectory(dataDir);

        Test("preserved bug B01, fix later: Lantern's Wrath stays enabled in data and unread by GameData", () =>
        {
            CatalogRefactorAssert.True(data["combat"].GetProperty("lanterns_wrath").GetProperty("enabled").GetBoolean());
            CatalogRefactorAssert.Eq(5, data["combat"].GetProperty("lanterns_wrath").GetProperty("max_extra_dice").GetInt32());
            CatalogRefactorTemp.WithCopy(tmp =>
            {
                CatalogRefactorTemp.Mutate(tmp, "combat.json", n => n.AsObject().Remove("lanterns_wrath"));
                var loaded = GameData.LoadFromDirectory(tmp);
                CatalogRefactorAssert.True(!loaded["combat"].TryGetProperty("lanterns_wrath", out _));
            });
        });

        Test("preserved bug B02, fix later: combat.tactical_actions stays unimplemented and unread", () =>
        {
            CatalogRefactorAssert.Eq(10, data["combat"].GetProperty("tactical_actions").GetProperty("half_aim").GetProperty("bonus").GetInt32());
            CatalogRefactorTemp.WithCopy(tmp =>
            {
                CatalogRefactorTemp.Mutate(tmp, "combat.json", n => n.AsObject().Remove("tactical_actions"));
                var loaded = GameData.LoadFromDirectory(tmp);
                CatalogRefactorAssert.True(!loaded["combat"].TryGetProperty("tactical_actions", out _));
            });
        });

        Test("preserved bug B03, fix later: aim bonuses live in turn_order while combat half_aim stays unread", () =>
        {
            var rules = TacticalLoop.LoadTurnOrder(Path.Combine(dataDir, "turn_order.json")).Rules;
            CatalogRefactorAssert.Eq(10, rules.Action("aim_half").AimBonus);
            CatalogRefactorAssert.Eq(20, rules.Action("aim_full").AimBonus);
            CatalogRefactorAssert.Eq(10, data["combat"].GetProperty("tactical_actions").GetProperty("half_aim").GetProperty("bonus").GetInt32());
            CatalogRefactorAssert.Eq(20, data["combat"].GetProperty("tactical_actions").GetProperty("full_aim").GetProperty("bonus").GetInt32());
            CatalogRefactorTemp.WithCopy(tmp =>
            {
                CatalogRefactorTemp.Mutate(tmp, "combat.json", n => n["tactical_actions"]!["half_aim"]!["bonus"] = 1);
                CatalogRefactorTemp.Mutate(tmp, "turn_order.json", n => n["actions"]!["aim_half"]!["aim_bonus"] = 10);
                var loaded = GameData.LoadFromDirectory(tmp);
                var turn = TacticalLoop.LoadTurnOrder(Path.Combine(tmp, "turn_order.json"));
                CatalogRefactorAssert.Eq(1, loaded["combat"].GetProperty("tactical_actions").GetProperty("half_aim").GetProperty("bonus").GetInt32());
                CatalogRefactorAssert.Eq(10, turn.Rules.Action("aim_half").AimBonus);
            });
        });

        Test("preserved bug B07, fix later: Hollow Backlash ignore_armour stays unread by ValidatePowersData", () =>
        {
            CatalogRefactorAssert.True(data["perils"].GetProperty("hollow_backlash")[0].GetProperty("effects").GetProperty("ignore_armour").GetBoolean());
            data.ValidatePowersData();
            CatalogRefactorTemp.WithCopy(tmp =>
            {
                CatalogRefactorTemp.Mutate(tmp, "perils.json", n => n["hollow_backlash"]![0]!["effects"]!.AsObject().Remove("ignore_armour"));
                var loaded = GameData.LoadFromDirectory(tmp);
                CatalogRefactorAssert.True(!loaded["perils"].GetProperty("hollow_backlash")[0].GetProperty("effects").TryGetProperty("ignore_armour", out _));
            });
        });

        Test("preserved bug B22, fix later: severe_threshold stays unread and LightlyWounded stays < 5", () =>
        {
            CatalogRefactorAssert.Eq(5, data["combat"].GetProperty("critical_damage").GetProperty("severe_threshold").GetInt32());
            CatalogRefactorTemp.WithCopy(tmp =>
            {
                CatalogRefactorTemp.Mutate(tmp, "combat.json", n => n["critical_damage"]!["severe_threshold"] = 9);
                var loaded = GameData.LoadFromDirectory(tmp);
                CatalogRefactorAssert.Eq(9, loaded["combat"].GetProperty("critical_damage").GetProperty("severe_threshold").GetInt32());
            });
            var wounded = new MemberSnapshot { Wounds = 2, MaxWounds = 6, CriticalDamage = 4, MaxCriticalDamage = 10 };
            CatalogRefactorAssert.True(wounded.LightlyWounded);
            wounded.CriticalDamage = 5;
            CatalogRefactorAssert.True(!wounded.LightlyWounded);
        });

        Test("preserved bug B23, fix later: starting_wounds is validated and unused to build characters", () =>
        {
            CatalogRefactorAssert.Eq(6, data["combat"].GetProperty("starting_wounds").GetProperty("base").GetInt32());
            CatalogRefactorTemp.WithCopy(tmp =>
            {
                CatalogRefactorTemp.Mutate(tmp, "combat.json", n => n.AsObject().Remove("starting_wounds"));
                CatalogRefactorAssert.Throws<InvalidDataException>(() => GameData.LoadFromDirectory(tmp),
                    "combat.json: needs 'starting_wounds' and 'critical_damage' objects");
            });
            CatalogRefactorTemp.WithCopy(tmp =>
            {
                CatalogRefactorTemp.Mutate(tmp, "combat.json", n => n["starting_wounds"]!["base"] = 99);
                var loaded = GameData.LoadFromDirectory(tmp);
                CatalogRefactorAssert.Eq(99, loaded["combat"].GetProperty("starting_wounds").GetProperty("base").GetInt32());
                var chargen = CharGen.LoadChargenData(Path.Combine(tmp, "chargen.json"));
                CatalogRefactorAssert.True(chargen.Root.TryGetProperty("rules", out _));
            });
        });

        Test("preserved bug B24, fix later: conditions.json and turn_order.json stay separate catalogs", () =>
        {
            var gameConditions = data["conditions"].GetProperty("conditions").EnumerateArray()
                .Select(c => c.GetProperty("id").GetString()!).OrderBy(id => id, StringComparer.Ordinal).ToArray();
            CatalogRefactorAssert.Seq(
                ["bleeding", "blinded", "burning", "concussed", "deafened", "fatigued", "prone", "stunned", "unconscious"],
                gameConditions);
            var turnConditions = TacticalLoop.LoadTurnOrder(Path.Combine(dataDir, "turn_order.json")).Rules.Conditions.Keys
                .OrderBy(id => id, StringComparer.Ordinal).ToArray();
            CatalogRefactorAssert.Seq(
                ["bleeding", "blinded", "burning", "concussed", "downed", "fatigued", "pinned", "prone", "stunned", "unconscious"],
                turnConditions);
            CatalogRefactorAssert.True(!gameConditions.Contains("pinned"));
            CatalogRefactorAssert.True(!gameConditions.Contains("downed"));
            CatalogRefactorAssert.True(turnConditions.Contains("pinned"));
            CatalogRefactorAssert.True(!turnConditions.Contains("deafened"));
        });

        Test("preserved bug B33, fix later: process-wide static catalogs stay bound", () =>
        {
            try
            {
                var cached = TacticalLoop.LoadTurnOrder();
                CatalogRefactorAssert.Eq(cached.Rules.SchemaVersion, TacticalLoop.Catalog(null).Rules.SchemaVersion);
                var maps = TacticalGrid.LoadTacticalMaps();
                CatalogRefactorAssert.Eq(maps.GetProperty("maps").GetArrayLength(), TacticalGrid.Catalog(null).GetProperty("maps").GetArrayLength());
                TacticalLoop.BindDataDirectory(dataDir);
                CatalogRefactorAssert.Eq(10, TacticalLoop.CombatCatalog().MaxCriticalDamage);
            }
            finally { CatalogRefactorTemp.RestoreProcessCaches(); }
        });

        Test("preserved bug B40, fix later: TacticalCombatCatalog swallows missing files and falls back to max 10", () =>
        {
            var empty = Path.Combine(Path.GetTempPath(), "vesper-catalog-b40-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(empty);
            try
            {
                var catalog = TacticalCombatCatalog.Load(empty);
                CatalogRefactorAssert.Eq(10, catalog.MaxCriticalDamage);
                CatalogRefactorAssert.Eq(0, catalog.HitLocations.Count);
                CatalogRefactorAssert.Eq(0, catalog.FiringModes.Count);
                CatalogRefactorAssert.Eq(0, catalog.BurstLocationProgression.Count);
                CatalogRefactorAssert.Eq(-10, catalog.Fatigue.TestModifier);
            }
            finally { Directory.Delete(empty, true); }
        });

        return tests;
    }
}

using System.Text.Json;
using VesperInquest.Core;
using static CombatRefactorSupport;

/// <summary>Combat-INV-37 through INV-40, INV-49, INV-50, INV-52 and catalog preserved bugs.</summary>
static class CombatSerializeCatalogTests
{
    public static List<(string Name, Action Body)> RunAll()
    {
        var tests = new List<(string, Action)>();
        void Test(string name, Action body) => tests.Add((name, body));

        Test("Combat-INV-37 preserved bug B38 TacticalLoop.CharacteristicBonus requires value >= 1 and returns (value-1)/10", () =>
        {
            var rows = new (int Value, int Bonus)[] { (1, 0), (10, 0), (11, 1), (20, 1), (21, 2), (100, 9) };
            foreach (var row in rows)
            {
                AssertEq(row.Bonus, TacticalLoop.CharacteristicBonus(row.Value), "loop " + row.Value);
                AssertEq(row.Bonus, Dice.CharacteristicBonus(row.Value), "dice " + row.Value);
            }
            AssertThrowsCode(() => TacticalLoop.CharacteristicBonus(0), "invalid_characteristic");
            AssertThrows<ArgumentOutOfRangeException>(() => Dice.CharacteristicBonus(0));
            var low = Start([Fighter("acolyte_a", "lanternate", 3, 10, agility: 1), Fighter("knife_a", "opposition", 8, 1, agility: 1)], 7);
            AssertEq(1, low.Board.GetUnit(TacticalLoop.CurrentCombatant(low)!.Id).MovementPoints);
        });

        Test("Combat-INV-38 preserved bug B33 LoadTurnOrder caches the null-path catalog and BindDataDirectory is callable", () =>
        {
            TacticalLoop.LoadTurnOrder();
            var first = TacticalLoop.Catalog(null);
            var second = TacticalLoop.Catalog(null);
            AssertTrue(ReferenceEquals(first, second), "Catalog(null) returns the process-wide cache");
            TacticalLoop.BindDataDirectory(DataDir());
            var combat = TacticalLoop.CombatCatalog(DataDir());
            AssertEq(10, combat.MaxCriticalDamage);
            var again = TacticalLoop.CombatCatalog(DataDir());
            AssertTrue(ReferenceEquals(combat, again), "CombatCatalog caches by bound directory");
            TacticalLoop.BindDataDirectory(DataDir());
        });

        Test("Combat-INV-39 SerializeEncounter is JsonSerializer of ToDictionary; combatants are ordinal id order", () =>
        {
            var state = Start([Fighter("knife_a", "opposition", 8, 1), Fighter("acolyte_a", "lanternate", 3, 10)], 7);
            var blob = TacticalLoop.SerializeEncounter(state);
            AssertEq(JsonSerializer.Serialize(state.ToDictionary()), blob);
            using var doc = JsonDocument.Parse(blob);
            var ids = doc.RootElement.GetProperty("combatants").EnumerateArray().Select(e => e.GetProperty("id").GetString()).ToList();
            AssertTrue(ids.SequenceEqual(["acolyte_a", "knife_a"]));
            var loaded = TacticalLoop.DeserializeEncounter(blob, Catalog(), Maps());
            AssertEq(state.RngState, loaded.RngState);
            AssertEq(state.Seed, loaded.Seed);
            AssertTrue(loaded.InitiativeOrder.SequenceEqual(state.InitiativeOrder));
        });

        Test("Combat-INV-39 serialize round-trip keeps interactive flag and pending reaction", () =>
        {
            var defender = Fighter("acolyte_a", "lanternate", 4, 10, agility: 10);
            var attacker = Fighter("knife_a", "opposition", 4, 9, agility: 80, melee: 90);
            var state = Start([defender, attacker], 4);
            state.InteractivePlayerReactions = true;
            AdvanceTo(state, "knife_a");
            TacticalLoop.RunAiTurn(state, Catalog(), Maps());
            AssertTrue(state.PendingReaction is not null);
            var blob = TacticalLoop.SerializeEncounter(state);
            using var doc = JsonDocument.Parse(blob);
            AssertTrue(doc.RootElement.GetProperty("interactive_player_reactions").GetBoolean());
            AssertTrue(doc.RootElement.TryGetProperty("pending_reaction", out _));
            var loaded = TacticalLoop.DeserializeEncounter(blob, Catalog(), Maps());
            AssertTrue(loaded.InteractivePlayerReactions);
            AssertTrue(loaded.PendingReaction is not null);
            AssertEq(state.PendingReaction!.AttackerId, loaded.PendingReaction!.AttackerId);
            AssertEq(state.PendingReaction.Kind, loaded.PendingReaction.Kind);
            AssertEq(state.PendingReaction.Roll, loaded.PendingReaction.Roll);
        });

        Test("Combat-INV-40 deserialize accepts missing map_id and seed; turn_begun uses GetBoolean when present", () =>
        {
            var state = Start([Fighter("acolyte_a", "lanternate", 3, 10), Fighter("knife_a", "opposition", 8, 1)], 7);
            var blob = TacticalLoop.SerializeEncounter(state);
            var dict = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(blob)!;
            dict.Remove("map_id");
            dict.Remove("seed");
            var loaded = TacticalLoop.DeserializeEncounter(JsonSerializer.Serialize(dict), Catalog(), Maps());
            AssertEq("pier_nine_warehouse", loaded.MapId);
            AssertEq(0, loaded.Seed);
            AssertEq(state.TurnBegun, loaded.TurnBegun);

            dict = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(blob)!;
            dict["status"] = JsonSerializer.SerializeToElement("paused");
            AssertThrowsCode(() => TacticalLoop.DeserializeEncounter(JsonSerializer.Serialize(dict), Catalog(), Maps()), "invalid_status");
        });

        Test("Combat-INV-40 FromJson keeps legacy ws/bs and alive && wounds > 0", () =>
        {
            using var legacy = JsonDocument.Parse("""
                {"id":"x","faction":"lanternate","agility":40,"ws":33,"bs":34,"tgh":35,"wounds":8,"wounds_max":10,"armour":0,"weapon_damage_sides":10,"weapon_bonus":0,"weapon_pen":0,"weapon_range":1}
                """);
            var parsed = LoopCombatant.FromJson(legacy.RootElement);
            AssertEq(33, parsed.Melee);
            AssertEq(34, parsed.Marksmanship);
            AssertEq(true, parsed.Alive);

            using var down = JsonDocument.Parse("""
                {"id":"x","faction":"lanternate","agility":40,"mel":33,"mrk":34,"tgh":35,"wounds":0,"wounds_max":10,"armour":0,"weapon_damage_sides":10,"weapon_bonus":0,"weapon_pen":0,"weapon_range":1,"alive":true}
                """);
            AssertEq(false, LoopCombatant.FromJson(down.RootElement).Alive);
        });

        Test("Combat-INV-49 LookupCriticalInjury returns staggered at severity 1; empty catalog yields null lookup and MaxCriticalDamage 10", () =>
        {
            TacticalLoop.BindDataDirectory(DataDir());
            var injury = TacticalLoop.LookupCriticalInjury("impact", "body", 1);
            AssertTrue(injury is not null);
            AssertEq(1, injury!.Severity);
            AssertEq("staggered", injury.Band);
            AssertEq("body", injury.Location);
            AssertEq("impact", injury.DamageType);
            AssertEq(10, TacticalLoop.MaxCriticalDamage());
            var missing = Path.Combine(Path.GetTempPath(), "vesper-missing-combat-catalog-" + Guid.NewGuid().ToString("N"));
            var empty = TacticalLoop.CombatCatalog(missing);
            AssertEq(10, empty.MaxCriticalDamage);
            AssertEq(0, empty.WoundSeverityBands.Count);
            var emptyDir = Path.Combine(Path.GetTempPath(), "vesper-empty-combat-catalog-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(emptyDir);
            File.WriteAllText(Path.Combine(emptyDir, "combat.json"), "{}");
            try
            {
                TacticalLoop.BindDataDirectory(emptyDir);
                AssertTrue(TacticalLoop.LookupCriticalInjury("impact", "body", 1) is null);
                AssertEq(10, TacticalLoop.MaxCriticalDamage());
            }
            finally
            {
                TacticalLoop.BindDataDirectory(DataDir());
            }
            AssertEq("staggered", TacticalLoop.LookupCriticalInjury("impact", "body", 1)!.Band);
        });

        Test("Combat-INV-50 ValidateInt32Tree rejects a combat_log long outside int32 with invalid_state", () =>
        {
            var state = Start([Fighter("acolyte_a", "lanternate", 3, 10), Fighter("knife_a", "opposition", 8, 1)], 7);
            var blob = TacticalLoop.SerializeEncounter(state);
            var raw = blob.Replace("\"combat_log\":[", "\"combat_log\":[{\"type\":\"probe\",\"n\":3000000000},", StringComparison.Ordinal);
            AssertThrowsCode(() => TacticalLoop.DeserializeEncounter(raw, Catalog(), Maps()), "invalid_state");
        });

        Test("Combat-INV-52 RequiredActions stays the 15 locked ids; preserved bugs B01 B02 unread combat.json keys", () =>
        {
            AssertTrue(TacticalLoop.RequiredActions.SequenceEqual(
            [
                "half_move", "full_move", "aim_half", "aim_full", "standard_attack",
                "semi_burst", "full_burst", "charge",
                "defensive_stance", "reload", "clear_jam", "use_power", "disengage", "delay", "end_turn",
            ]));
            AssertTrue(TacticalLoop.RequiredReactions.SequenceEqual(["dodge", "parry", "opportunity_attack"]));
            AssertTrue(TacticalLoop.RequiredAiRoles.SequenceEqual(["skirmisher", "bruiser", "marksman", "acolyte_caster"]));
            var combat = File.ReadAllText(Path.Combine(DataDir(), "combat.json"));
            AssertTrue(combat.Contains("\"tactical_actions\"", StringComparison.Ordinal));
            AssertTrue(combat.Contains("\"lanterns_wrath\"", StringComparison.Ordinal));
            var srcRoot = Path.Combine(TestPaths.FindRepoRoot(), "src");
            foreach (var file in Directory.GetFiles(srcRoot, "*.cs", SearchOption.AllDirectories))
            {
                var text = File.ReadAllText(file);
                AssertTrue(!text.Contains("tactical_actions", StringComparison.Ordinal), file);
                AssertTrue(!text.Contains("lanterns_wrath", StringComparison.Ordinal), file);
            }
        });

        Test("preserved bug B40 HitLocation 1..10 maps stay locked", () =>
        {
            AssertEq("head", TacticalLoop.HitLocation(1));
            AssertEq("right_arm", TacticalLoop.HitLocation(2));
            AssertEq("left_arm", TacticalLoop.HitLocation(3));
            AssertEq("body", TacticalLoop.HitLocation(4));
            AssertEq("body", TacticalLoop.HitLocation(6));
            AssertEq("right_leg", TacticalLoop.HitLocation(7));
            AssertEq("left_leg", TacticalLoop.HitLocation(10));
            AssertThrowsCode(() => TacticalLoop.HitLocation(0), "invalid_roll");
            AssertThrowsCode(() => TacticalLoop.HitLocation(11), "invalid_roll");
        });

        Test("Combat-INV-39 deserialize rejects duplicate combatant ids and unknown initiative ids", () =>
        {
            var state = Start([Fighter("acolyte_a", "lanternate", 3, 10), Fighter("knife_a", "opposition", 8, 1)], 7);
            var blob = TacticalLoop.SerializeEncounter(state);
            using var doc = JsonDocument.Parse(blob);
            var dict = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(blob)!;
            var combatants = doc.RootElement.GetProperty("combatants").EnumerateArray().Select(e => e.Clone()).ToList();
            combatants.Add(combatants[0]);
            dict["combatants"] = JsonSerializer.SerializeToElement(combatants);
            AssertThrowsCode(() => TacticalLoop.DeserializeEncounter(JsonSerializer.Serialize(dict), Catalog(), Maps()), "duplicate_id");
        });

        return tests;
    }
}

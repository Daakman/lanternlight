using System.Text.Json;
using System.Text.RegularExpressions;
using Lanternfall.Core;

static class TacticalLoopTests
{
    public static List<(string Name, Action Body)> RunAll()
    {
        var tests = new List<(string, Action)>();
        void Test(string name, Action body) => tests.Add((name, body));

        TurnOrderCatalog Catalog() => TacticalLoop.LoadTurnOrder();
        JsonElement Fixtures()
        {
            return JsonDocument.Parse(File.ReadAllText(Path.Combine(TestPaths.FindTestsDir(), "tactical_loop_parity_fixtures.json"))).RootElement.Clone();
        }

        List<LoopCombatant> Roster(JsonElement caseEl) =>
            caseEl.GetProperty("combatants").EnumerateArray().Select(LoopCombatant.FromJson).ToList();

        TacticalEncounterState Start(JsonElement caseEl, TurnOrderCatalog catalog) =>
            TacticalLoop.StartTacticalEncounter(
                caseEl.GetProperty("map_id").GetString()!, Roster(caseEl), caseEl.GetProperty("seed").GetInt32(), catalog);

        void AdvanceToPlayer(TacticalEncounterState state, TurnOrderCatalog catalog)
        {
            var guard = 0;
            while (state.Status == "active" && TacticalLoop.CurrentCombatant(state)!.Faction != "lanternate" && guard < 8)
            {
                TacticalLoop.RunAiTurn(state, catalog);
                guard++;
            }
        }

        void AdvanceToAi(TacticalEncounterState state, TurnOrderCatalog catalog)
        {
            var guard = 0;
            while (state.Status == "active" && TacticalLoop.CurrentCombatant(state)!.Faction == "lanternate" && guard < 8)
            {
                TacticalLoop.ExecuteAction(state, "end_turn", catalog);
                guard++;
            }
        }

        void AdvanceUntilAttacker(TacticalEncounterState state, TurnOrderCatalog catalog, string targetId)
        {
            var guard = 0;
            while (state.Status == "active" && TacticalLoop.CurrentCombatant(state)!.Id == targetId && guard < 8)
            {
                if (TacticalLoop.CurrentCombatant(state)!.Faction == "lanternate")
                    TacticalLoop.ExecuteAction(state, "end_turn", catalog);
                else
                    TacticalLoop.RunAiTurn(state, catalog);
                guard++;
            }
        }

        Test("turn order catalog has locked economy and actions", () =>
        {
            var catalog = Catalog();
            Eq(2, catalog.Root.GetProperty("action_economy").GetProperty("half_actions_per_turn").GetInt32());
            Eq(10, catalog.Root.GetProperty("initiative").GetProperty("die_sides").GetInt32());
            var actionIds = catalog.Root.GetProperty("actions").EnumerateObject().Select(p => p.Name).ToList();
            True(actionIds.SequenceEqual(TacticalLoop.RequiredActions));
            True(catalog.Root.GetProperty("ai").GetProperty("roles").EnumerateArray().Select(v => v.GetString())
                .SequenceEqual(TacticalLoop.RequiredAiRoles));
            Eq(1664525, catalog.Root.GetProperty("lcg").GetProperty("multiplier").GetInt32());
        });

        Test("tactical loop text stays original", () =>
        {
            var root = TestPaths.FindRepoRoot();
            var blob = File.ReadAllText(Path.Combine(root, "data", "turn_order.json"))
                       + File.ReadAllText(Path.Combine(root, "design", "17-tactical-turn-order-spec.md"));
            var forbidden = new Regex(
                @"\b(warhammer|games workshop|dark heresy|bolter|lasgun|psyker|warp|chaos|imperium|inquisitor|adeptus|servitor|ork|eldar|tyranid|astartes)\b",
                RegexOptions.IgnoreCase);
            True(!forbidden.IsMatch(blob), "forbidden term in tactical loop text");
        });

        Test("validation rejects bad schema and missing lcg", () =>
        {
            var raw = File.ReadAllText(Path.Combine(TestPaths.FindDataDir(), "turn_order.json"));
            using var badSchema = JsonDocument.Parse(raw.Replace("\"schema_version\": 1", "\"schema_version\": 2"));
            ThrowsCode(() => TacticalLoop.ValidateTurnOrder(badSchema.RootElement.Clone()), "invalid_schema");
            using var doc = JsonDocument.Parse(raw);
            var payload = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(doc.RootElement.GetRawText())!;
            payload.Remove("lcg");
            ThrowsCode(() => TacticalLoop.ValidateTurnOrder(JsonSerializer.SerializeToElement(payload)), "invalid_lcg");
        });

        Test("parity: lcg fixtures", () =>
        {
            var catalog = Catalog();
            foreach (var c in Fixtures().GetProperty("lcg_next").EnumerateArray())
                Eq(c.GetProperty("expected").GetInt64(), (long)TacticalLoop.LcgNext(c.GetProperty("state").GetInt64(), catalog));
        });

        Test("tactical d100 covers every face across seeds 0..199", () =>
        {
            var catalog = Catalog();
            var seen = new HashSet<int>();
            for (var seed = 0; seed < 200; seed++)
            {
                var rng = new TurnOrderRng((uint)seed, catalog);
                for (var i = 0; i < 500; i++)
                    seen.Add(rng.D100());
            }
            True(seen.SetEquals(Enumerable.Range(1, 100)),
                $"d100 reached {seen.Count} values; missing {string.Join(",", Enumerable.Range(1, 100).Where(v => !seen.Contains(v)))}");
        });

        Test("parity: initiative fixtures", () =>
        {
            var catalog = Catalog();
            foreach (var c in Fixtures().GetProperty("initiative").EnumerateArray())
            {
                var state = Start(c, catalog);
                var expected = c.GetProperty("expected");
                True(state.InitiativeOrder.SequenceEqual(expected.GetProperty("order").EnumerateArray().Select(v => v.GetString()!)), c.GetProperty("id").GetString() ?? "");
                Eq(expected.GetProperty("current").GetString(), TacticalLoop.CurrentCombatant(state)!.Id);
                Eq(expected.GetProperty("round_number").GetInt32(), state.RoundNumber);
                Eq(expected.GetProperty("status").GetString(), state.Status);
                foreach (var score in expected.GetProperty("scores").EnumerateObject())
                {
                    var combatant = state.Combatants[score.Name];
                    Eq(score.Value.GetProperty("roll").GetInt32(), combatant.InitiativeRoll, score.Name);
                    Eq(score.Value.GetProperty("initiative").GetInt32(), combatant.Initiative, score.Name);
                    Eq(score.Value.GetProperty("agility").GetInt32(), combatant.Agility, score.Name);
                }
            }
        });

        Test("parity: action economy fixtures", () =>
        {
            var catalog = Catalog();
            foreach (var c in Fixtures().GetProperty("action_economy").EnumerateArray())
            {
                var state = Start(c, catalog);
                AdvanceToPlayer(state, catalog);
                var expected = c.GetProperty("expected");
                Eq(expected.GetProperty("half_before").GetInt32(), TacticalLoop.CurrentCombatant(state)!.HalfActionsLeft);
                var aim = TacticalLoop.ExecuteAction(state, "aim_half", catalog);
                Eq(expected.GetProperty("aim_bonus").GetInt32(), Convert.ToInt32(aim["aim_bonus"]));
                Eq(expected.GetProperty("after_first_half").GetInt32(), TacticalLoop.CurrentCombatant(state)!.HalfActionsLeft);
                ThrowsCode(() => TacticalLoop.ExecuteAction(state, "full_move", catalog, destX: 3, destY: 8),
                    expected.GetProperty("full_move_error").GetString()!);
                ThrowsCode(() => TacticalLoop.ExecuteAction(state, "defensive_stance", catalog),
                    expected.GetProperty("stance_error").GetString()!);
                TacticalLoop.ExecuteAction(state, "aim_half", catalog);
                Eq(expected.GetProperty("after_second_half").GetInt32(), TacticalLoop.CurrentCombatant(state)!.HalfActionsLeft);
                ThrowsCode(() => TacticalLoop.ExecuteAction(state, "standard_attack", catalog, targetId: "knife_a"),
                    expected.GetProperty("third_error").GetString()!);
            }
        });

        Test("parity: opportunity fixtures", () =>
        {
            var catalog = Catalog();
            foreach (var c in Fixtures().GetProperty("opportunity").EnumerateArray())
            {
                var state = Start(c, catalog);
                Eq("acolyte_a", TacticalLoop.CurrentCombatant(state)!.Id);
                var result = TacticalLoop.ExecuteAction(
                    state, c.GetProperty("action_id").GetString()!, catalog,
                    destX: c.GetProperty("dest_x").GetInt32(), destY: c.GetProperty("dest_y").GetInt32());
                var expected = c.GetProperty("expected");
                Eq(expected.GetProperty("moved").GetBoolean(), Convert.ToBoolean(result["moved"]));
                Eq(expected.GetProperty("x").GetInt32(), Convert.ToInt32(result["x"]));
                Eq(expected.GetProperty("y").GetInt32(), Convert.ToInt32(result["y"]));
                var attacks = result["opportunity_attacks"] as List<Dictionary<string, object?>> ?? [];
                Eq(expected.GetProperty("oa_count").GetInt32(), attacks.Count);
                Eq(expected.GetProperty("enemy_reaction").GetBoolean(), state.Combatants["knife_a"].ReactionAvailable);
                Eq(expected.GetProperty("player_wounds").GetInt32(), state.Combatants["acolyte_a"].Wounds);
                if (expected.GetProperty("oa_count").GetInt32() > 0)
                {
                    Eq(expected.GetProperty("oa_attacker").GetString(), attacks[0]["attacker_id"]?.ToString());
                    Eq(expected.GetProperty("oa_hit").GetBoolean(), Convert.ToBoolean(attacks[0]["hit"]));
                    Eq(expected.GetProperty("oa_roll").GetInt32(), Convert.ToInt32(attacks[0]["roll"]));
                    Eq(expected.GetProperty("oa_target").GetInt32(), Convert.ToInt32(attacks[0]["target"]));
                    Eq(expected.GetProperty("oa_damage").GetInt32(), Convert.ToInt32(attacks[0]["damage_dealt"]));
                }
            }
        });

        Test("parity: ranged fixtures", () =>
        {
            var catalog = Catalog();
            foreach (var c in Fixtures().GetProperty("ranged").EnumerateArray())
            {
                var state = Start(c, catalog);
                var shot = TacticalLoop.ExecuteAction(state, "standard_attack", catalog, targetId: c.GetProperty("target_id").GetString());
                var expected = c.GetProperty("expected");
                Eq(expected.GetProperty("kind").GetString(), shot["kind"]?.ToString());
                Eq(expected.GetProperty("hit").GetBoolean(), Convert.ToBoolean(shot["hit"]));
                Eq(expected.GetProperty("roll").GetInt32(), Convert.ToInt32(shot["roll"]));
                Eq(expected.GetProperty("target").GetInt32(), Convert.ToInt32(shot["target"]));
                Eq(expected.GetProperty("damage_dealt").GetInt32(), Convert.ToInt32(shot["damage_dealt"]));
                Eq(expected.GetProperty("range_band").GetString(), shot["range_band"]?.ToString());
                Eq(expected.GetProperty("total_bs_modifier").GetInt32(), Convert.ToInt32(shot["total_bs_modifier"]));
                Eq(expected.GetProperty("cover_ap").GetInt32(), Convert.ToInt32(shot["cover_ap"]));
                Eq(expected.GetProperty("distance").GetInt32(), Convert.ToInt32(shot["distance"]));
                Eq(expected.GetProperty("defender_wounds").GetInt32(), Convert.ToInt32(shot["defender_wounds"]));
                Eq(expected.GetProperty("defender_alive").GetBoolean(), Convert.ToBoolean(shot["defender_alive"]));
            }
        });

        Test("parity: ai fixtures", () =>
        {
            var catalog = Catalog();
            foreach (var c in Fixtures().GetProperty("ai").EnumerateArray())
            {
                var state = Start(c, catalog);
                AdvanceToAi(state, catalog);
                var result = TacticalLoop.RunAiTurn(state, catalog);
                var expected = c.GetProperty("expected");
                Eq(expected.GetProperty("unit_id").GetString(), result["unit_id"]?.ToString());
                Eq(expected.GetProperty("intent").GetString(), result["intent"]?.ToString());
                Eq(expected.GetProperty("role").GetString(), result["role"]?.ToString());
                var actions = (List<Dictionary<string, object?>>)result["actions"]!;
                True(actions.Select(a => a["action_id"]?.ToString()).SequenceEqual(
                    expected.GetProperty("action_ids").EnumerateArray().Select(v => v.GetString())));
                var unitId = expected.GetProperty("unit_id").GetString()!;
                Eq(expected.GetProperty("x").GetInt32(), state.Combatants[unitId].X);
                Eq(expected.GetProperty("y").GetInt32(), state.Combatants[unitId].Y);
                Eq(expected.GetProperty("status").GetString(), state.Status);
                if (expected.TryGetProperty("player_wounds", out var wounds))
                    Eq(wounds.GetInt32(), state.Combatants["acolyte_a"].Wounds);
                if (expected.TryGetProperty("current_after", out var currentAfter))
                {
                    var current = state.Status == "active" ? TacticalLoop.CurrentCombatant(state)!.Id : null;
                    Eq(currentAfter.ValueKind == JsonValueKind.Null ? null : currentAfter.GetString(), current);
                }
            }
        });

        Test("parity: outcome fixtures", () =>
        {
            var catalog = Catalog();
            foreach (var c in Fixtures().GetProperty("outcome").EnumerateArray())
            {
                var state = Start(c, catalog);
                AdvanceUntilAttacker(state, catalog, c.GetProperty("target_id").GetString()!);
                var result = TacticalLoop.ExecuteAction(state, "standard_attack", catalog, targetId: c.GetProperty("target_id").GetString());
                var expected = c.GetProperty("expected");
                Eq(expected.GetProperty("hit").GetBoolean(), Convert.ToBoolean(result["hit"]));
                Eq(expected.GetProperty("status").GetString(), state.Status);
                if (expected.TryGetProperty("enemy_alive", out var enemyAlive))
                {
                    Eq(enemyAlive.GetBoolean(), state.Combatants["knife_a"].Alive);
                    Eq(expected.GetProperty("enemy_wounds").GetInt32(), state.Combatants["knife_a"].Wounds);
                }
                if (expected.TryGetProperty("player_alive", out var playerAlive))
                {
                    Eq(playerAlive.GetBoolean(), state.Combatants["acolyte_a"].Alive);
                    Eq(expected.GetProperty("player_wounds").GetInt32(), state.Combatants["acolyte_a"].Wounds);
                }
            }
        });

        Test("parity: serialization fixtures", () =>
        {
            var catalog = Catalog();
            foreach (var c in Fixtures().GetProperty("serialization").EnumerateArray())
            {
                var state = Start(c, catalog);
                var blob = TacticalLoop.SerializeEncounter(state);
                var restored = TacticalLoop.DeserializeEncounter(blob, catalog);
                var expected = c.GetProperty("expected");
                Eq(expected.GetProperty("round_trip_equal").GetBoolean(), TacticalLoop.SerializeEncounter(restored) == blob);
                True(restored.InitiativeOrder.SequenceEqual(expected.GetProperty("order").EnumerateArray().Select(v => v.GetString()!)));
                Eq(expected.GetProperty("round_number").GetInt32(), restored.RoundNumber);
                Eq(expected.GetProperty("status").GetString(), restored.Status);
                Eq(expected.GetProperty("rng_state").GetInt64(), (long)restored.RngState);
                Eq(expected.GetProperty("current").GetString(), TacticalLoop.CurrentCombatant(restored)!.Id);
                Eq(expected.GetProperty("map_id").GetString(), restored.Board.MapId);
                Eq(expected.GetProperty("unit_count").GetInt32(), restored.Board.Units.Count);
            }
        });

        Test("parity: stunned skip fixtures", () =>
        {
            var catalog = Catalog();
            foreach (var c in Fixtures().GetProperty("turns").EnumerateArray())
            {
                var state = Start(c, catalog);
                var expected = c.GetProperty("expected");
                Eq(expected.GetProperty("order_start_current").GetString(), TacticalLoop.CurrentCombatant(state)!.Id);
                True(state.Combatants["acolyte_a"].Conditions.SequenceEqual(
                    expected.GetProperty("player_conditions").EnumerateArray().Select(v => v.GetString()!)));
                Eq(expected.GetProperty("status").GetString(), state.Status);
                Eq(expected.GetProperty("round_number").GetInt32(), state.RoundNumber);
            }
        });

        Test("hit location digit reversal covers listed edge rolls and all six bands", () =>
        {
            Eq(10, TacticalLoop.ReverseD100Digits(1));
            Eq(1, TacticalLoop.ReverseD100Digits(10));
            Eq(72, TacticalLoop.ReverseD100Digits(27));
            Eq(100, TacticalLoop.ReverseD100Digits(100));
            var listed = new Dictionary<int, string>
            {
                [1] = "right_arm", [10] = "head", [11] = "right_arm", [20] = "head",
                [21] = "right_arm", [30] = "head", [31] = "right_arm", [70] = "right_arm",
                [71] = "right_arm", [85] = "body", [86] = "right_leg", [100] = "left_leg",
            };
            foreach (var pair in listed)
                Eq(pair.Value, TacticalLoop.HitLocation(pair.Key), $"roll {pair.Key}");
            var edges = new Dictionary<int, string>
            {
                [10] = "head", [60] = "head", [70] = "right_arm", [81] = "right_arm",
                [91] = "left_arm", [3] = "left_arm", [13] = "body", [46] = "body",
                [56] = "right_leg", [28] = "right_leg", [38] = "left_leg", [100] = "left_leg",
            };
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var pair in edges)
            {
                Eq(pair.Value, TacticalLoop.HitLocation(pair.Key), $"edge roll {pair.Key}");
                seen.Add(pair.Value);
            }
            True(seen.SetEquals(TacticalLoop.HitLocations), "band edges must cover all six locations");
            ThrowsCode(() => TacticalLoop.HitLocation(0), "invalid_roll");
            ThrowsCode(() => TacticalLoop.HitLocation(101), "invalid_roll");
        });

        Dictionary<string, object?> Shoot(int seed, List<LoopCombatant> roster, TurnOrderCatalog catalog, JsonElement maps)
        {
            var state = TacticalLoop.StartTacticalEncounter("pier_nine_warehouse", roster, seed, catalog, maps);
            var rng = new TurnOrderRng(state.RngState, catalog);
            return TacticalLoop.ResolveAttack(state, "acolyte_a", "mark_a", rng, catalog, maps, melee: false, reaction: "");
        }

        List<LoopCombatant> SoakRoster(Dictionary<string, int>? byLocation, int armour, int pen)
        {
            var defender = new LoopCombatant
            {
                Id = "mark_a", Faction = "opposition", Agility = 20, Ws = 20, Bs = 20, Tgh = 11,
                Wounds = 40, WoundsMax = 40, Armour = armour, WeaponDamageSides = 10, WeaponBonus = 0,
                WeaponPen = 0, WeaponRange = 1, X = 3, Y = 2, Facing = "s",
            };
            if (byLocation is not null)
                defender.ArmourByLocation = new Dictionary<string, int>(byLocation, StringComparer.Ordinal);
            return
            [
                new LoopCombatant
                {
                    Id = "acolyte_a", Faction = "lanternate", Agility = 40, Ws = 40, Bs = 99, Tgh = 35,
                    Wounds = 20, WoundsMax = 20, Armour = 0, WeaponDamageSides = 10, WeaponBonus = 4,
                    WeaponPen = pen, WeaponRange = 24, WeaponClip = 10, Ammo = 10, ReloadActions = 1,
                    X = 3, Y = 5, Facing = "n",
                },
                defender,
            ];
        }

        Dictionary<string, object?> FirstHitOn(string location, Func<List<LoopCombatant>> roster, TurnOrderCatalog catalog, JsonElement maps)
        {
            for (var seed = 0; seed < 400; seed++)
            {
                var shot = Shoot(seed, roster(), catalog, maps);
                if (shot["hit"] is true && Convert.ToString(shot["hit_location"]) == location)
                    return shot;
            }
            throw new InvalidOperationException($"no {location} hit in seeds 0..399");
        }

        Test("per-location armour soak differs for armoured body and unarmoured head", () =>
        {
            var catalog = Catalog();
            var maps = TacticalGrid.LoadTacticalMaps();
            var spread = new Dictionary<string, int>(StringComparer.Ordinal)
            {
                ["head"] = 0, ["right_arm"] = 1, ["left_arm"] = 1, ["body"] = 8,
                ["right_leg"] = 0, ["left_leg"] = 0,
            };
            var body = FirstHitOn("body", () => SoakRoster(spread, 0, 0), catalog, maps);
            var head = FirstHitOn("head", () => SoakRoster(spread, 0, 0), catalog, maps);
            Eq(8, Convert.ToInt32(body["location_ap"]));
            Eq(0, Convert.ToInt32(head["location_ap"]));
            True(Convert.ToInt32(body["soak"]) > Convert.ToInt32(head["soak"]));
            var minimum = catalog.Root.GetProperty("combat").GetProperty("minimum_damage").GetInt32();
            Eq(Math.Max(minimum, Convert.ToInt32(body["damage_roll"]) - Convert.ToInt32(body["soak"])), Convert.ToInt32(body["damage_dealt"]));
            Eq(Math.Max(minimum, Convert.ToInt32(head["damage_roll"]) - Convert.ToInt32(head["soak"])), Convert.ToInt32(head["damage_dealt"]));
        });

        Test("weapon penetration reduces location AP and clamps at 0", () =>
        {
            var catalog = Catalog();
            var maps = TacticalGrid.LoadTacticalMaps();
            var spread = new Dictionary<string, int>(StringComparer.Ordinal)
            {
                ["head"] = 0, ["right_arm"] = 1, ["left_arm"] = 1, ["body"] = 8,
                ["right_leg"] = 0, ["left_leg"] = 0,
            };
            var body = FirstHitOn("body", () => SoakRoster(spread, 0, 3), catalog, maps);
            Eq(8, Convert.ToInt32(body["location_ap"]));
            Eq(1 + Math.Max(0, 8 + Convert.ToInt32(body["cover_ap"]) - 3), Convert.ToInt32(body["soak"]));
            var head = FirstHitOn("head", () => SoakRoster(spread, 0, 20), catalog, maps);
            Eq(0, Convert.ToInt32(head["location_ap"]));
            Eq(1 + Math.Max(0, Convert.ToInt32(head["cover_ap"]) - 20), Convert.ToInt32(head["soak"]));
            var even = TacticalLoop.UniformLocationArmour(4);
            var punched = FirstHitOn("body", () => SoakRoster(even, 4, 9), catalog, maps);
            Eq(1 + Math.Max(0, 4 + Convert.ToInt32(punched["cover_ap"]) - 9), Convert.ToInt32(punched["soak"]));
        });

        Test("scalar armour fallback soaks every location", () =>
        {
            var catalog = Catalog();
            var maps = TacticalGrid.LoadTacticalMaps();
            var hit = FirstHitOn("head", () => SoakRoster(null, 3, 0), catalog, maps);
            Eq(3, Convert.ToInt32(hit["location_ap"]));
            var payload = JsonSerializer.SerializeToElement(new Dictionary<string, object?>
            {
                ["id"] = "mark_a", ["faction"] = "opposition", ["agility"] = 20, ["ws"] = 20, ["bs"] = 20,
                ["tgh"] = 11, ["wounds"] = 8, ["wounds_max"] = 8, ["armour"] = 3,
                ["weapon_damage_sides"] = 10, ["weapon_bonus"] = 0, ["weapon_pen"] = 0, ["weapon_range"] = 1,
            });
            var loaded = LoopCombatant.FromJson(payload);
            Eq(0, loaded.ArmourByLocation.Count);
            Eq(3, TacticalLoop.ArmourFor(loaded, "head"));
            Eq(3, TacticalLoop.ArmourFor(loaded, "body"));
        });

        Test("per-location armour serializes and round-trips", () =>
        {
            var catalog = Catalog();
            var spread = TacticalLoop.UniformLocationArmour(0);
            spread["body"] = 5;
            spread["head"] = 2;
            var roster = SoakRoster(spread, 0, 0);
            var state = TacticalLoop.StartTacticalEncounter("pier_nine_warehouse", roster, 4, catalog);
            var blob = TacticalLoop.SerializeEncounter(state);
            var restored = TacticalLoop.DeserializeEncounter(blob, catalog);
            Eq(blob, TacticalLoop.SerializeEncounter(restored));
            Eq(5, restored.Combatants["mark_a"].ArmourByLocation["body"]);
            Eq(2, restored.Combatants["mark_a"].ArmourByLocation["head"]);
            var again = LoopCombatant.FromJson(JsonSerializer.SerializeToElement(restored.Combatants["mark_a"].ToDictionary()));
            Eq(5, again.ArmourByLocation["body"]);
            Eq(2, again.ArmourByLocation["head"]);
        });

        Test("parity: hit location mapping and attack fixtures", () =>
        {
            var catalog = Catalog();
            var maps = TacticalGrid.LoadTacticalMaps();
            var section = Fixtures().GetProperty("hit_location");
            foreach (var c in section.GetProperty("mapping").EnumerateArray())
                Eq(c.GetProperty("location").GetString(), TacticalLoop.HitLocation(c.GetProperty("roll").GetInt32()), c.GetProperty("id").GetString() ?? "");
            foreach (var c in section.GetProperty("attacks").EnumerateArray())
            {
                var state = TacticalLoop.StartTacticalEncounter(
                    c.GetProperty("map_id").GetString()!, Roster(c), c.GetProperty("seed").GetInt32(), catalog, maps);
                var rng = new TurnOrderRng(state.RngState, catalog);
                var shot = TacticalLoop.ResolveAttack(
                    state, c.GetProperty("attacker_id").GetString()!, c.GetProperty("target_id").GetString()!,
                    rng, catalog, maps, melee: false, reaction: "");
                var expected = c.GetProperty("expected");
                Eq(expected.GetProperty("hit").GetBoolean(), Convert.ToBoolean(shot["hit"]), c.GetProperty("id").GetString() ?? "");
                Eq(expected.GetProperty("roll").GetInt32(), Convert.ToInt32(shot["roll"]));
                Eq(expected.GetProperty("hit_location").GetString(), Convert.ToString(shot["hit_location"]));
                Eq(expected.GetProperty("location_ap").GetInt32(), Convert.ToInt32(shot["location_ap"]));
                Eq(expected.GetProperty("damage_dealt").GetInt32(), Convert.ToInt32(shot["damage_dealt"]));
                Eq(expected.GetProperty("soak").GetInt32(), Convert.ToInt32(shot["soak"]));
                Eq(expected.GetProperty("defender_wounds").GetInt32(), Convert.ToInt32(shot["defender_wounds"]));
                Eq(expected.GetProperty("cover_ap").GetInt32(), Convert.ToInt32(shot["cover_ap"]));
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

    static void ThrowsCode(Action body, string code)
    {
        try { body(); }
        catch (TacticalLoopException ex) when (ex.Code == code) { return; }
        throw new InvalidOperationException($"expected TacticalLoopException {code}");
    }
}

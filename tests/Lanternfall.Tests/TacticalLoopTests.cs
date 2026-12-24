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

        List<LoopCombatant> BurstRoster(int ammo = 30, int semi = 3, int full = 10, bool jammed = false, List<string>? traits = null) =>
        [
            new LoopCombatant
            {
                Id = "acolyte_a", Faction = "lanternate", Agility = 40, Ws = 40, Bs = 99, Tgh = 35,
                Wounds = 20, WoundsMax = 20, Armour = 0, WeaponDamageSides = 10, WeaponBonus = 4,
                WeaponPen = 0, WeaponRange = 24, WeaponClip = 30, Ammo = ammo, ReloadActions = 1,
                WeaponRofSingle = 1, WeaponRofSemi = semi, WeaponRofFull = full, Jammed = jammed,
                WeaponTraits = traits ?? [],
                X = 3, Y = 5, Facing = "n",
            },
            new LoopCombatant
            {
                Id = "mark_a", Faction = "opposition", Agility = 20, Ws = 20, Bs = 20, Tgh = 11,
                Wounds = 80, WoundsMax = 80, Armour = 0, WeaponDamageSides = 10, WeaponBonus = 0,
                WeaponPen = 0, WeaponRange = 1, X = 3, Y = 2, Facing = "s",
                ArmourByLocation = new Dictionary<string, int>(StringComparer.Ordinal)
                {
                    ["head"] = 0, ["right_arm"] = 1, ["left_arm"] = 1, ["body"] = 4,
                    ["right_leg"] = 0, ["left_leg"] = 0,
                },
            },
        ];

        Dictionary<string, object?> BurstShot(int seed, List<LoopCombatant> roster, TurnOrderCatalog catalog, JsonElement maps, string fireMode)
        {
            var state = TacticalLoop.StartTacticalEncounter("pier_nine_warehouse", roster, seed, catalog, maps);
            var rng = new TurnOrderRng(state.RngState, catalog);
            return TacticalLoop.ResolveAttack(state, "acolyte_a", "mark_a", rng, catalog, maps, melee: false, reaction: "", fireMode: fireMode);
        }

        Test("semi-auto burst adds BS, spends RoF, and records per-hit details", () =>
        {
            var catalog = Catalog();
            var maps = TacticalGrid.LoadTacticalMaps();
            Dictionary<string, object?>? found = null;
            TacticalEncounterState? foundState = null;
            for (var seed = 0; seed < 200; seed++)
            {
                var state = TacticalLoop.StartTacticalEncounter("pier_nine_warehouse", BurstRoster(), seed, catalog, maps);
                var rng = new TurnOrderRng(state.RngState, catalog);
                var shot = TacticalLoop.ResolveAttack(state, "acolyte_a", "mark_a", rng, catalog, maps, melee: false, reaction: "", fireMode: "semi");
                if (shot["hit"] is true && shot["jammed"] is false)
                {
                    found = shot;
                    foundState = state;
                    break;
                }
            }
            True(found is not null, "expected a successful semi burst");
            Eq("semi", Convert.ToString(found!["fire_mode"]));
            Eq(3, Convert.ToInt32(found["ammo_spent"]));
            Eq(27, foundState!.Combatants["acolyte_a"].Ammo);
            True(Convert.ToInt32(found["target"]) >= 109);
            True(Convert.ToInt32(found["hits"]) is >= 1 and <= 3);
            var locations = (List<string>)found["hit_locations"]!;
            Eq(Convert.ToInt32(found["hits"]), locations.Count);
            Eq(Convert.ToString(found["hit_location"]), locations[0]);
        });

        Test("full-auto burst follows location progression and per-location armour", () =>
        {
            var catalog = Catalog();
            var maps = TacticalGrid.LoadTacticalMaps();
            Dictionary<string, object?>? found = null;
            for (var seed = 0; seed < 300; seed++)
            {
                var shot = BurstShot(seed, BurstRoster(), catalog, maps, "full");
                if (shot["hit"] is true && Convert.ToInt32(shot["hits"]) >= 2 && shot["jammed"] is false)
                {
                    found = shot;
                    break;
                }
            }
            True(found is not null, "expected a multi-hit full burst");
            Eq("full", Convert.ToString(found!["fire_mode"]));
            Eq(10, Convert.ToInt32(found["ammo_spent"]));
            var locations = (List<string>)found["hit_locations"]!;
            True(locations.SequenceEqual(TacticalLoop.BurstHitLocations(Convert.ToString(found["hit_location"])!, Convert.ToInt32(found["hits"]))));
            var details = (List<Dictionary<string, object?>>)found["hit_details"]!;
            var armour = new Dictionary<string, int>(StringComparer.Ordinal)
            {
                ["head"] = 0, ["right_arm"] = 1, ["left_arm"] = 1, ["body"] = 4,
                ["right_leg"] = 0, ["left_leg"] = 0,
            };
            foreach (var detail in details)
            {
                var location = Convert.ToString(detail["location"])!;
                Eq(armour[location], Convert.ToInt32(detail["location_ap"]));
                Eq(Math.Max(catalog.Root.GetProperty("combat").GetProperty("minimum_damage").GetInt32(),
                    Convert.ToInt32(detail["damage_roll"]) - Convert.ToInt32(detail["soak"])), Convert.ToInt32(detail["damage_dealt"]));
            }
        });

        Test("burst is rejected on single-shot weapons and empty clips", () =>
        {
            var catalog = Catalog();
            var maps = TacticalGrid.LoadTacticalMaps();
            var singleOnly = TacticalLoop.StartTacticalEncounter("pier_nine_warehouse", BurstRoster(semi: 0, full: 0), 3, catalog, maps);
            ThrowsCode(() => TacticalLoop.ExecuteAction(singleOnly, "semi_burst", catalog, maps, targetId: "mark_a"), "fire_mode_unavailable");
            var emptyRoster = BurstRoster(ammo: 0);
            emptyRoster[0].WeaponSpent = true;
            var empty = TacticalLoop.StartTacticalEncounter("pier_nine_warehouse", emptyRoster, 3, catalog, maps);
            ThrowsCode(() => TacticalLoop.ExecuteAction(empty, "semi_burst", catalog, maps, targetId: "mark_a"), "weapon_spent");
        });

        Test("partial clip caps burst hits at ammo spent", () =>
        {
            var catalog = Catalog();
            var maps = TacticalGrid.LoadTacticalMaps();
            Dictionary<string, object?>? found = null;
            TacticalEncounterState? foundState = null;
            for (var seed = 0; seed < 200; seed++)
            {
                var state = TacticalLoop.StartTacticalEncounter("pier_nine_warehouse", BurstRoster(ammo: 1), seed, catalog, maps);
                var rng = new TurnOrderRng(state.RngState, catalog);
                var shot = TacticalLoop.ResolveAttack(state, "acolyte_a", "mark_a", rng, catalog, maps, melee: false, reaction: "", fireMode: "semi");
                if (shot["hit"] is true && shot["jammed"] is false)
                {
                    found = shot;
                    foundState = state;
                    break;
                }
            }
            True(found is not null);
            Eq(1, Convert.ToInt32(found!["ammo_spent"]));
            Eq(1, Convert.ToInt32(found["hits"]));
            Eq(0, foundState!.Combatants["acolyte_a"].Ammo);
        });

        Test("weapon jam blocks fire until clear_jam and round-trips jammed", () =>
        {
            var catalog = Catalog();
            var maps = TacticalGrid.LoadTacticalMaps();
            TacticalEncounterState? jammedState = null;
            Dictionary<string, object?>? jam = null;
            for (var seed = 0; seed < 800; seed++)
            {
                var state = TacticalLoop.StartTacticalEncounter("pier_nine_warehouse", BurstRoster(), seed, catalog, maps);
                var rng = new TurnOrderRng(state.RngState, catalog);
                var shot = TacticalLoop.ResolveAttack(state, "acolyte_a", "mark_a", rng, catalog, maps, melee: false, reaction: "", fireMode: "single");
                if (shot["jammed"] is true && Convert.ToInt32(shot["roll"]) > 0)
                {
                    jammedState = state;
                    jam = shot;
                    break;
                }
            }
            True(jammedState is not null, "expected a single-shot jam");
            True(Convert.ToInt32(jam!["roll"]) >= 96);
            True(jammedState!.Combatants["acolyte_a"].Jammed);
            ThrowsCode(() => TacticalLoop.ExecuteAction(jammedState, "standard_attack", catalog, maps, targetId: "mark_a"), "weapon_jammed");
            var cleared = TacticalLoop.ExecuteAction(jammedState, "clear_jam", catalog, maps);
            True(cleared["jammed"] is false);
            True(!jammedState.Combatants["acolyte_a"].Jammed);
            var restored = TacticalLoop.DeserializeEncounter(TacticalLoop.SerializeEncounter(
                TacticalLoop.StartTacticalEncounter("pier_nine_warehouse", BurstRoster(jammed: true), 5, catalog, maps)), catalog);
            True(restored.Combatants["acolyte_a"].Jammed);
            Eq(TacticalLoop.SerializeEncounter(restored), TacticalLoop.SerializeEncounter(
                TacticalLoop.StartTacticalEncounter("pier_nine_warehouse", BurstRoster(jammed: true), 5, catalog, maps)));
        });

        Test("reliable and unreliable traits shift jam thresholds", () =>
        {
            var reliable = BurstRoster(traits: ["reliable"])[0];
            var unreliable = BurstRoster(traits: ["unreliable"])[0];
            Eq(100, TacticalLoop.JamThresholdFor(reliable, "single"));
            Eq(91, TacticalLoop.JamThresholdFor(unreliable, "single"));
            Eq(89, TacticalLoop.JamThresholdFor(unreliable, "semi"));
        });

        List<LoopCombatant> CriticalRoster(string damageType = "impact", int wounds = 4, int critical = 0, int bonus = 8)
        {
            return
            [
                new LoopCombatant
                {
                    Id = "acolyte_a", Faction = "lanternate", Agility = 40, Ws = 40, Bs = 99, Tgh = 35,
                    Wounds = 20, WoundsMax = 20, Armour = 0, WeaponDamageSides = 10, WeaponBonus = bonus,
                    WeaponPen = 0, WeaponRange = 24, WeaponClip = 30, Ammo = 30, ReloadActions = 1,
                    WeaponRofSingle = 1, WeaponRofSemi = 3, WeaponRofFull = 10, WeaponDamageType = damageType,
                    X = 3, Y = 5, Facing = "n",
                },
                new LoopCombatant
                {
                    Id = "mark_a", Faction = "opposition", Agility = 20, Ws = 20, Bs = 20, Tgh = 11,
                    Wounds = wounds, WoundsMax = 12, Armour = 0, WeaponDamageSides = 10, WeaponBonus = 0,
                    WeaponPen = 0, WeaponRange = 1, CriticalDamage = critical, Alive = wounds > 0,
                    X = 3, Y = 2, Facing = "s",
                },
            ];
        }

        Test("critical table covers every damage type, location, and severity", () =>
        {
            foreach (var damageType in TacticalLoop.DamageTypes)
            foreach (var location in TacticalLoop.HitLocations)
            for (var severity = 1; severity <= 10; severity++)
            {
                var entry = TacticalLoop.LookupCriticalInjury(damageType, location, severity);
                True(entry is not null, $"{damageType} {location} {severity}");
                Eq(damageType, Convert.ToString(entry!["damage_type"]));
                Eq(location, Convert.ToString(entry["location"]));
                Eq(severity, Convert.ToInt32(entry["severity"]));
            }
            var high = TacticalLoop.LookupCriticalInjury("rending", "head", 18);
            var ten = TacticalLoop.LookupCriticalInjury("rending", "head", 10);
            Eq(10, Convert.ToInt32(high!["severity"]));
            Eq(Convert.ToString(ten!["description"]), Convert.ToString(high["description"]));
            True(high["instant_death"] is true);
        });

        Test("overflow past zero wounds adds critical damage and records the injury", () =>
        {
            var catalog = Catalog();
            var maps = TacticalGrid.LoadTacticalMaps();
            TacticalEncounterState? foundState = null;
            Dictionary<string, object?>? found = null;
            for (var seed = 0; seed < 400; seed++)
            {
                var state = TacticalLoop.StartTacticalEncounter("pier_nine_warehouse", CriticalRoster(wounds: 2), seed, catalog, maps);
                var rng = new TurnOrderRng(state.RngState, catalog);
                var shot = TacticalLoop.ResolveAttack(state, "acolyte_a", "mark_a", rng, catalog, maps, melee: false, reaction: "");
                if (shot["hit"] is true && shot["jammed"] is false)
                {
                    found = shot;
                    foundState = state;
                    break;
                }
            }
            True(found is not null, "expected a successful overflow hit");
            Eq(0, Convert.ToInt32(found!["defender_wounds"]));
            True(Convert.ToInt32(found["damage_dealt"]) > 2);
            Eq(Convert.ToInt32(found["damage_dealt"]) - 2, Convert.ToInt32(found["critical_gained"]));
            Eq(Convert.ToInt32(found["critical_gained"]), foundState!.Combatants["mark_a"].CriticalDamage);
            var injuries = (List<Dictionary<string, object?>>)found["critical_injuries"]!;
            True(injuries.Count > 0);
            Eq(Convert.ToString(found["hit_location"]), Convert.ToString(injuries[0]["location"]));
            True(!foundState.Combatants["mark_a"].Alive);
            True(!foundState.Combatants["mark_a"].Dead);
            True(foundState.Combatants["mark_a"].Conditions.Contains("downed"));
        });

        Test("a later hit on a downed combatant raises cumulative critical severity", () =>
        {
            var catalog = Catalog();
            var maps = TacticalGrid.LoadTacticalMaps();
            Dictionary<string, object?>? found = null;
            TacticalEncounterState? foundState = null;
            for (var seed = 0; seed < 400; seed++)
            {
                var state = TacticalLoop.StartTacticalEncounter("pier_nine_warehouse", CriticalRoster(wounds: 0, critical: 2), seed, catalog, maps);
                var rng = new TurnOrderRng(state.RngState, catalog);
                var shot = TacticalLoop.ResolveAttack(state, "acolyte_a", "mark_a", rng, catalog, maps, melee: false, reaction: "");
                if (shot["hit"] is true && shot["jammed"] is false)
                {
                    found = shot;
                    foundState = state;
                    break;
                }
            }
            True(found is not null);
            Eq(Convert.ToInt32(found!["damage_dealt"]), Convert.ToInt32(found["critical_gained"]));
            Eq(2 + Convert.ToInt32(found["damage_dealt"]), foundState!.Combatants["mark_a"].CriticalDamage);
            var injuries = (List<Dictionary<string, object?>>)found["critical_injuries"]!;
            Eq(Math.Min(10, foundState.Combatants["mark_a"].CriticalDamage), Convert.ToInt32(injuries[0]["severity"]));
        });

        Test("critical effects apply stun, fatigue, blood loss, and fatal death", () =>
        {
            var catalog = Catalog();
            var maps = TacticalGrid.LoadTacticalMaps();
            TacticalEncounterState? stunned = null;
            Dictionary<string, object?>? stunnedShot = null;
            for (var seed = 0; seed < 500; seed++)
            {
                var state = TacticalLoop.StartTacticalEncounter("pier_nine_warehouse", CriticalRoster("rending", wounds: 0, critical: 3), seed, catalog, maps);
                var rng = new TurnOrderRng(state.RngState, catalog);
                var shot = TacticalLoop.ResolveAttack(state, "acolyte_a", "mark_a", rng, catalog, maps, melee: false, reaction: "");
                if (shot["hit"] is true && Convert.ToString(shot["hit_location"]) == "head")
                {
                    stunned = state;
                    stunnedShot = shot;
                    break;
                }
            }
            True(stunned is not null, "expected a rending head critical");
            var injuries = (List<Dictionary<string, object?>>)stunnedShot!["critical_injuries"]!;
            var effects = injuries[0]["effects"] as Dictionary<string, object?> ?? [];
            var defender = stunned!.Combatants["mark_a"];
            if (Convert.ToInt32(effects.GetValueOrDefault("stunned_rounds") ?? 0) > 0)
                True(defender.Conditions.Contains("stunned"));
            if (effects.GetValueOrDefault("bleeding") is true)
                True(defender.Conditions.Contains("bleeding"));
            if (Convert.ToInt32(effects.GetValueOrDefault("fatigue") ?? 0) > 0)
            {
                True(defender.Fatigue >= Convert.ToInt32(effects["fatigue"]));
                True(defender.Conditions.Contains("fatigued"));
            }

            TacticalEncounterState? killed = null;
            Dictionary<string, object?>? killedShot = null;
            for (var seed = 0; seed < 500; seed++)
            {
                var state = TacticalLoop.StartTacticalEncounter("pier_nine_warehouse", CriticalRoster("impact", wounds: 0, critical: 9), seed, catalog, maps);
                var rng = new TurnOrderRng(state.RngState, catalog);
                var shot = TacticalLoop.ResolveAttack(state, "acolyte_a", "mark_a", rng, catalog, maps, melee: false, reaction: "");
                if (shot["hit"] is true && Convert.ToString(shot["hit_location"]) == "head")
                {
                    killed = state;
                    killedShot = shot;
                    break;
                }
            }
            True(killed is not null, "expected a fatal head critical");
            var fatal = ((List<Dictionary<string, object?>>)killedShot!["critical_injuries"]!)[0];
            True(fatal["fatal"] is true);
            True(killed!.Combatants["mark_a"].Dead);
            Eq(TacticalLoop.MaxCriticalDamage(), killed.Combatants["mark_a"].CriticalDamage);
        });

        Test("critical combatant state round-trips and legacy payloads keep defaults", () =>
        {
            var catalog = Catalog();
            var maps = TacticalGrid.LoadTacticalMaps();
            var roster = CriticalRoster("rending", wounds: 0, critical: 4);
            roster[1].WeaponDamageType = "rending";
            roster[1].Fatigue = 2;
            roster[1].DisabledLimbs = ["right_leg"];
            roster[1].CriticalInjuries =
            [
                new Dictionary<string, object?>
                {
                    ["severity"] = 4, ["location"] = "body", ["damage_type"] = "impact",
                    ["description"] = "recorded", ["fatal"] = false,
                },
            ];
            var state = TacticalLoop.StartTacticalEncounter("pier_nine_warehouse", roster, 4, catalog, maps);
            var blob = TacticalLoop.SerializeEncounter(state);
            var restored = TacticalLoop.DeserializeEncounter(blob, catalog, maps);
            Eq(blob, TacticalLoop.SerializeEncounter(restored));
            Eq(4, restored.Combatants["mark_a"].CriticalDamage);
            Eq(2, restored.Combatants["mark_a"].Fatigue);
            Eq("rending", restored.Combatants["mark_a"].WeaponDamageType);
            True(restored.Combatants["mark_a"].DisabledLimbs.SequenceEqual(["right_leg"]));
            using var legacy = JsonDocument.Parse("""
                {"id":"legacy","faction":"opposition","agility":20,"ws":20,"bs":20,"tgh":20,"wounds":8,"wounds_max":8,"armour":0,"weapon_damage_sides":10,"weapon_bonus":0,"weapon_pen":0,"weapon_range":1}
                """);
            var loaded = LoopCombatant.FromJson(legacy.RootElement);
            Eq("impact", loaded.WeaponDamageType);
            Eq(0, loaded.CriticalDamage);
            Eq(0, loaded.Fatigue);
            Eq(0, loaded.CriticalInjuries.Count);
            True(!loaded.Dead);
        });

        Test("parity: critical injury fixtures", () =>
        {
            var catalog = Catalog();
            var maps = TacticalGrid.LoadTacticalMaps();
            if (!Fixtures().TryGetProperty("critical_injuries", out var section)) return;
            foreach (var c in section.GetProperty("attacks").EnumerateArray())
            {
                var state = TacticalLoop.StartTacticalEncounter(
                    c.GetProperty("map_id").GetString()!, Roster(c), c.GetProperty("seed").GetInt32(), catalog, maps);
                var rng = new TurnOrderRng(state.RngState, catalog);
                var shot = TacticalLoop.ResolveAttack(
                    state, c.GetProperty("attacker_id").GetString()!, c.GetProperty("target_id").GetString()!,
                    rng, catalog, maps, melee: false, reaction: "", fireMode: c.GetProperty("fire_mode").GetString() ?? "single");
                var expected = c.GetProperty("expected");
                var id = c.GetProperty("id").GetString() ?? "";
                Eq(expected.GetProperty("hit").GetBoolean(), Convert.ToBoolean(shot["hit"]), id);
                Eq(expected.GetProperty("roll").GetInt32(), Convert.ToInt32(shot["roll"]), id);
                Eq(expected.GetProperty("hit_location").GetString(), Convert.ToString(shot["hit_location"]), id);
                Eq(expected.GetProperty("damage_dealt").GetInt32(), Convert.ToInt32(shot["damage_dealt"]), id);
                Eq(expected.GetProperty("defender_wounds").GetInt32(), Convert.ToInt32(shot["defender_wounds"]), id);
                Eq(expected.GetProperty("critical_gained").GetInt32(), Convert.ToInt32(shot["critical_gained"]), id);
                Eq(expected.GetProperty("critical_damage").GetInt32(), Convert.ToInt32(shot["critical_damage"]), id);
                Eq(expected.GetProperty("defender_dead").GetBoolean(), Convert.ToBoolean(shot["defender_dead"]), id);
                var injuries = (List<Dictionary<string, object?>>)shot["critical_injuries"]!;
                True(injuries.Select(item => Convert.ToInt32(item["severity"]))
                    .SequenceEqual(expected.GetProperty("injury_severities").EnumerateArray().Select(v => v.GetInt32())), id);
                True(injuries.Select(item => Convert.ToString(item["damage_type"]))
                    .SequenceEqual(expected.GetProperty("injury_damage_types").EnumerateArray().Select(v => v.GetString())), id);
            }
        });

        Test("parity: burst and jam fixtures", () =>
        {
            var catalog = Catalog();
            var maps = TacticalGrid.LoadTacticalMaps();
            if (!Fixtures().TryGetProperty("burst_jam", out var section)) return;
            foreach (var c in section.GetProperty("attacks").EnumerateArray())
            {
                var state = TacticalLoop.StartTacticalEncounter(
                    c.GetProperty("map_id").GetString()!, Roster(c), c.GetProperty("seed").GetInt32(), catalog, maps);
                var rng = new TurnOrderRng(state.RngState, catalog);
                var shot = TacticalLoop.ResolveAttack(
                    state, c.GetProperty("attacker_id").GetString()!, c.GetProperty("target_id").GetString()!,
                    rng, catalog, maps, melee: false, reaction: "", fireMode: c.GetProperty("fire_mode").GetString() ?? "single");
                var expected = c.GetProperty("expected");
                Eq(expected.GetProperty("hit").GetBoolean(), Convert.ToBoolean(shot["hit"]), c.GetProperty("id").GetString() ?? "");
                Eq(expected.GetProperty("roll").GetInt32(), Convert.ToInt32(shot["roll"]));
                Eq(expected.GetProperty("target").GetInt32(), Convert.ToInt32(shot["target"]));
                Eq(expected.GetProperty("hits").GetInt32(), Convert.ToInt32(shot["hits"]));
                Eq(expected.GetProperty("ammo_spent").GetInt32(), Convert.ToInt32(shot["ammo_spent"]));
                Eq(expected.GetProperty("jammed").GetBoolean(), Convert.ToBoolean(shot["jammed"]));
                Eq(expected.GetProperty("fire_mode").GetString(), Convert.ToString(shot["fire_mode"]));
                Eq(expected.GetProperty("hit_location").GetString(), Convert.ToString(shot["hit_location"]));
                Eq(expected.GetProperty("damage_dealt").GetInt32(), Convert.ToInt32(shot["damage_dealt"]));
                Eq(expected.GetProperty("defender_wounds").GetInt32(), Convert.ToInt32(shot["defender_wounds"]));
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

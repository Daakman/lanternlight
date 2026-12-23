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
            var root = Path.GetDirectoryName(FindDataDir())!;
            return JsonDocument.Parse(File.ReadAllText(Path.Combine(root, "tests", "tactical_loop_parity_fixtures.json"))).RootElement.Clone();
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
            var root = Path.GetDirectoryName(FindDataDir())!;
            var blob = File.ReadAllText(Path.Combine(root, "data", "turn_order.json"))
                       + File.ReadAllText(Path.Combine(root, "design", "17-tactical-turn-order-spec.md"));
            var forbidden = new Regex(
                @"\b(warhammer|games workshop|dark heresy|bolter|lasgun|psyker|warp|chaos|imperium|inquisitor|adeptus|servitor|ork|eldar|tyranid|astartes)\b",
                RegexOptions.IgnoreCase);
            True(!forbidden.IsMatch(blob), "forbidden term in tactical loop text");
        });

        Test("validation rejects bad schema and missing lcg", () =>
        {
            var raw = File.ReadAllText(Path.Combine(FindDataDir(), "turn_order.json"));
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

    static string FindDataDir()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "data", "characteristics.json")))
                return Path.Combine(dir.FullName, "data");
            dir = dir.Parent;
        }
        throw new FileNotFoundException("could not locate data/characteristics.json from " + AppContext.BaseDirectory);
    }
}

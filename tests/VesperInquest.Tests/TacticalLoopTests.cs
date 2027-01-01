using System.Text.Json;
using VesperInquest.Core;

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
            Eq(2, catalog.Rules.ActionEconomy.HalfActionsPerTurn);
            Eq(10, catalog.Rules.Initiative.DieSides);
            var actionIds = catalog.Rules.Actions.Keys.ToList();
            True(actionIds.SequenceEqual(TacticalLoop.RequiredActions));
            True(catalog.Rules.Ai.Roles.SequenceEqual(TacticalLoop.RequiredAiRoles));
            Eq(1664525, catalog.Rules.Lcg.Multiplier);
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
                Eq(expected.GetProperty("aim_bonus").GetInt32(), aim.AimBonus ?? 0);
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
                Eq(expected.GetProperty("moved").GetBoolean(), result.Moved ?? false);
                Eq(expected.GetProperty("x").GetInt32(), result.X ?? 0);
                Eq(expected.GetProperty("y").GetInt32(), result.Y ?? 0);
                var attacks = result.OpportunityAttacks ?? [];
                Eq(expected.GetProperty("oa_count").GetInt32(), attacks.Count);
                Eq(expected.GetProperty("enemy_reaction").GetBoolean(), state.Combatants["knife_a"].ReactionAvailable);
                Eq(expected.GetProperty("player_wounds").GetInt32(), state.Combatants["acolyte_a"].Wounds);
                if (expected.GetProperty("oa_count").GetInt32() > 0)
                {
                    Eq(expected.GetProperty("oa_attacker").GetString(), attacks[0].AttackerId);
                    Eq(expected.GetProperty("oa_hit").GetBoolean(), attacks[0].Hit);
                    Eq(expected.GetProperty("oa_roll").GetInt32(), attacks[0].Roll);
                    Eq(expected.GetProperty("oa_target").GetInt32(), attacks[0].Target);
                    Eq(expected.GetProperty("oa_damage").GetInt32(), attacks[0].DamageDealt);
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
                Eq(expected.GetProperty("kind").GetString(), shot.Shot!.Kind);
                Eq(expected.GetProperty("hit").GetBoolean(), shot.Shot.Hit);
                Eq(expected.GetProperty("roll").GetInt32(), shot.Shot.Roll);
                Eq(expected.GetProperty("target").GetInt32(), shot.Shot.Target);
                Eq(expected.GetProperty("damage_dealt").GetInt32(), shot.Shot.DamageDealt);
                Eq(expected.GetProperty("range_band").GetString(), shot.Shot.RangeBand);
                Eq(expected.GetProperty("total_mrk_modifier").GetInt32(), shot.Shot.TotalMarksmanshipModifier);
                Eq(expected.GetProperty("cover_ap").GetInt32(), shot.Shot.CoverAp);
                Eq(expected.GetProperty("distance").GetInt32(), shot.Shot.Distance);
                Eq(expected.GetProperty("defender_wounds").GetInt32(), shot.Shot.DefenderWounds);
                Eq(expected.GetProperty("defender_alive").GetBoolean(), shot.Shot.DefenderAlive);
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
                Eq(expected.GetProperty("unit_id").GetString(), result.UnitId);
                Eq(expected.GetProperty("intent").GetString(), result.Intent);
                Eq(expected.GetProperty("role").GetString(), result.Role);
                True(result.Actions.Select(a => a.ActionId).SequenceEqual(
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
                Eq(expected.GetProperty("hit").GetBoolean(), result.Shot!.Hit);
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

        Test("d10 hit location chart covers 1..10 with all six locations", () =>
        {
            var expected = new Dictionary<int, string>
            {
                [1] = "head", [2] = "right_arm", [3] = "left_arm",
                [4] = "body", [5] = "body", [6] = "body",
                [7] = "right_leg", [8] = "right_leg",
                [9] = "left_leg", [10] = "left_leg",
            };
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var pair in expected)
            {
                Eq(pair.Value, TacticalLoop.HitLocation(pair.Key), $"d10 roll {pair.Key}");
                seen.Add(pair.Value);
            }
            True(seen.SetEquals(TacticalLoop.HitLocations), "chart must cover all six locations");
            ThrowsCode(() => TacticalLoop.HitLocation(0), "invalid_roll");
            ThrowsCode(() => TacticalLoop.HitLocation(11), "invalid_roll");
            ThrowsCode(() => TacticalLoop.HitLocation(100), "invalid_roll");
            var combat = TacticalCombatCatalog.Load(TestPaths.FindDataDir());
            True(combat.HitLocations.SelectMany(b => Enumerable.Range(b.Min, b.Max - b.Min + 1)).SequenceEqual(Enumerable.Range(1, 10)),
                "data chart bands must cover 1..10 contiguously");
            True(combat.HitLocations.Select(b => b.Location).SequenceEqual(TacticalLoop.HitLocations),
                "data chart must list the six locations in chart order");
        });

        Test("hit location comes from a separate d10 roll on the seeded RNG stream", () =>
        {
            var catalog = Catalog();
            var maps = TacticalGrid.LoadTacticalMaps();
            AttackResult? found = null;
            int foundSeed = -1;
            for (var seed = 0; seed < 400 && found is null; seed++)
            {
                var state = TacticalLoop.StartTacticalEncounter("pier_nine_warehouse", SoakRoster(null, 0, 0), seed, catalog, maps);
                var rng = new TurnOrderRng(state.RngState, catalog);
                var shot = TacticalLoop.ResolveAttack(state, "acolyte_a", "mark_a", rng, catalog, maps, melee: false, reaction: "");
                if (shot.Hit) { found = shot; foundSeed = seed; }
            }
            True(found is not null, "expected a hit in seeds 0..399");
            // Replay the same stream: the attack d100 is consumed first, then the
            // separate d10 location die, independently of the attack roll's digits.
            var replay = TacticalLoop.StartTacticalEncounter("pier_nine_warehouse", SoakRoster(null, 0, 0), foundSeed, catalog, maps);
            var replayRng = new TurnOrderRng(replay.RngState, catalog);
            Eq(found!.Roll, replayRng.D100(), "attack roll must be the first draw");
            Eq(found.HitLocation, TacticalLoop.HitLocation(replayRng.D10()), "hit location must follow the separate d10 draw");
            // Deterministic for a given seed, and not a function of the attack roll alone:
            var again = Shoot(foundSeed, SoakRoster(null, 0, 0), catalog, maps);
            Eq(found.Roll, again.Roll);
            Eq(found.HitLocation, again.HitLocation);
            Eq(found.DamageDealt, again.DamageDealt);
        });

        Test("aimed attack shifts the rolled location one step toward the chosen location", () =>
        {
            var catalog = Catalog();
            var maps = TacticalGrid.LoadTacticalMaps();
            // Aimed at the head with no explicit location: one step toward head.
            AttackResult? found = null;
            int foundSeed = -1;
            for (var seed = 0; seed < 400 && found is null; seed++)
            {
                var state = TacticalLoop.StartTacticalEncounter("pier_nine_warehouse", SoakRoster(null, 0, 0), seed, catalog, maps);
                state.Combatants["acolyte_a"].AimBonus = 10;
                var rng = new TurnOrderRng(state.RngState, catalog);
                var shot = TacticalLoop.ResolveAttack(state, "acolyte_a", "mark_a", rng, catalog, maps, melee: false, reaction: "");
                if (shot.Hit) { found = shot; foundSeed = seed; }
            }
            True(found is not null, "expected an aimed hit in seeds 0..399");
            var replay = TacticalLoop.StartTacticalEncounter("pier_nine_warehouse", SoakRoster(null, 0, 0), foundSeed, catalog, maps);
            var replayRng = new TurnOrderRng(replay.RngState, catalog);
            Eq(found!.Roll, replayRng.D100(), "attack roll must be the first draw");
            var rolled = TacticalLoop.HitLocation(replayRng.D10());
            Eq(TacticalLoop.ShiftHitLocation(rolled, "head", 1), found.HitLocation, "aimed hit must shift one step toward head");
            // Explicit aimed location is honoured, one step only.
            var explicitState = TacticalLoop.StartTacticalEncounter("pier_nine_warehouse", SoakRoster(null, 0, 0), foundSeed, catalog, maps);
            explicitState.Combatants["acolyte_a"].AimBonus = 10;
            var explicitRng = new TurnOrderRng(explicitState.RngState, catalog);
            var explicitShot = TacticalLoop.ResolveAttack(explicitState, "acolyte_a", "mark_a", explicitRng, catalog, maps,
                melee: false, reaction: "", aimedLocation: "left_leg");
            Eq(TacticalLoop.ShiftHitLocation(rolled, "left_leg", 1), explicitShot.HitLocation, "explicit aimed location must shift one step");
            // Aimed-shot talent (lantern_gap / ranged_called_shot_bonus) defaults to the head.
            var talentState = TacticalLoop.StartTacticalEncounter("pier_nine_warehouse", SoakRoster(null, 0, 0), foundSeed, catalog, maps);
            talentState.Combatants["acolyte_a"].AimBonus = 10;
            talentState.Combatants["acolyte_a"].Talents = ["lantern_gap"];
            var talentRng = new TurnOrderRng(talentState.RngState, catalog);
            var talentShot = TacticalLoop.ResolveAttack(talentState, "acolyte_a", "mark_a", talentRng, catalog, maps, melee: false, reaction: "");
            Eq(TacticalLoop.ShiftHitLocation(rolled, "head", 1), talentShot.HitLocation, "aimed-shot talent must shift one step toward head");
        });

        Test("ShiftHitLocation steps along the chart and never overshoots", () =>
        {
            Eq("left_arm", TacticalLoop.ShiftHitLocation("body", "head"));
            Eq("right_arm", TacticalLoop.ShiftHitLocation("left_arm", "head"));
            Eq("right_leg", TacticalLoop.ShiftHitLocation("body", "left_leg"));
            Eq("head", TacticalLoop.ShiftHitLocation("head", "head"));
            Eq("left_leg", TacticalLoop.ShiftHitLocation("left_leg", "left_leg"));
            Eq("body", TacticalLoop.ShiftHitLocation("left_leg", "body", 2));
            Eq("right_arm", TacticalLoop.ShiftHitLocation("left_leg", "head", 4));
            Eq("head", TacticalLoop.ShiftHitLocation("left_leg", "head", 5));
            Eq("body", TacticalLoop.ShiftHitLocation("body", "head", 0));
            Eq("body", TacticalLoop.ShiftHitLocation("body", "arm"));
            Eq("unknown", TacticalLoop.ShiftHitLocation("unknown", "head"));
        });

        AttackResult Shoot(int seed, List<LoopCombatant> roster, TurnOrderCatalog catalog, JsonElement maps)
        {
            var state = TacticalLoop.StartTacticalEncounter("pier_nine_warehouse", roster, seed, catalog, maps);
            var rng = new TurnOrderRng(state.RngState, catalog);
            return TacticalLoop.ResolveAttack(state, "acolyte_a", "mark_a", rng, catalog, maps, melee: false, reaction: "");
        }

        List<LoopCombatant> SoakRoster(Dictionary<string, int>? byLocation, int armour, int pen)
        {
            var defender = new LoopCombatant
            {
                Id = "mark_a", Faction = "opposition", Agility = 20, Melee = 20, Marksmanship = 20, Tgh = 11,
                Wounds = 40, WoundsMax = 40, Armour = armour, WeaponDamageSides = 10, WeaponBonus = 0,
                WeaponPen = 0, WeaponRange = 1, X = 3, Y = 2, Facing = "s",
            };
            if (byLocation is not null)
                defender.ArmourByLocation = new Dictionary<string, int>(byLocation, StringComparer.Ordinal);
            return
            [
                new LoopCombatant
                {
                    Id = "acolyte_a", Faction = "lanternate", Agility = 40, Melee = 40, Marksmanship = 99, Tgh = 35,
                    Wounds = 20, WoundsMax = 20, Armour = 0, WeaponDamageSides = 10, WeaponBonus = 4,
                    WeaponPen = pen, WeaponRange = 24, WeaponClip = 10, Ammo = 10, ReloadActions = 1,
                    X = 3, Y = 5, Facing = "n",
                },
                defender,
            ];
        }

        AttackResult FirstHitOn(string location, Func<List<LoopCombatant>> roster, TurnOrderCatalog catalog, JsonElement maps)
        {
            for (var seed = 0; seed < 400; seed++)
            {
                var shot = Shoot(seed, roster(), catalog, maps);
                if (shot.Hit && shot.HitLocation == location)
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
            Eq(8, body.LocationAp);
            Eq(0, head.LocationAp);
            True(body.Soak > head.Soak);
            var minimum = catalog.Rules.Combat.MinimumDamage;
            Eq(Math.Max(minimum, body.DamageRoll - body.Soak), body.DamageDealt);
            Eq(Math.Max(minimum, head.DamageRoll - head.Soak), head.DamageDealt);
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
            Eq(8, body.LocationAp);
            Eq(1 + Math.Max(0, 8 + body.CoverAp - 3), body.Soak);
            var head = FirstHitOn("head", () => SoakRoster(spread, 0, 20), catalog, maps);
            Eq(0, head.LocationAp);
            Eq(1 + Math.Max(0, head.CoverAp - 20), head.Soak);
            var even = TacticalLoop.UniformLocationArmour(4);
            var punched = FirstHitOn("body", () => SoakRoster(even, 4, 9), catalog, maps);
            Eq(1 + Math.Max(0, 4 + punched.CoverAp - 9), punched.Soak);
        });

        Test("scalar armour fallback soaks every location", () =>
        {
            var catalog = Catalog();
            var maps = TacticalGrid.LoadTacticalMaps();
            var hit = FirstHitOn("head", () => SoakRoster(null, 3, 0), catalog, maps);
            Eq(3, hit.LocationAp);
            var payload = JsonSerializer.SerializeToElement(new Dictionary<string, object?>
            {
                ["id"] = "mark_a", ["faction"] = "opposition", ["agility"] = 20, ["mel"] = 20, ["mrk"] = 20,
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
                Eq(expected.GetProperty("hit").GetBoolean(), shot.Hit, c.GetProperty("id").GetString() ?? "");
                Eq(expected.GetProperty("roll").GetInt32(), shot.Roll);
                Eq(expected.GetProperty("hit_location").GetString(), shot.HitLocation);
                Eq(expected.GetProperty("location_ap").GetInt32(), shot.LocationAp);
                Eq(expected.GetProperty("damage_dealt").GetInt32(), shot.DamageDealt);
                Eq(expected.GetProperty("soak").GetInt32(), shot.Soak);
                Eq(expected.GetProperty("defender_wounds").GetInt32(), shot.DefenderWounds);
                Eq(expected.GetProperty("cover_ap").GetInt32(), shot.CoverAp);
            }
        });

        List<LoopCombatant> BurstRoster(int ammo = 30, int semi = 3, int full = 10, bool jammed = false, List<string>? traits = null) =>
        [
            new LoopCombatant
            {
                Id = "acolyte_a", Faction = "lanternate", Agility = 40, Melee = 40, Marksmanship = 99, Tgh = 35,
                Wounds = 20, WoundsMax = 20, Armour = 0, WeaponDamageSides = 10, WeaponBonus = 4,
                WeaponPen = 0, WeaponRange = 24, WeaponClip = 30, Ammo = ammo, ReloadActions = 1,
                WeaponRofSingle = 1, WeaponRofSemi = semi, WeaponRofFull = full, Jammed = jammed,
                WeaponTraits = traits ?? [],
                X = 3, Y = 5, Facing = "n",
            },
            new LoopCombatant
            {
                Id = "mark_a", Faction = "opposition", Agility = 20, Melee = 20, Marksmanship = 20, Tgh = 11,
                Wounds = 80, WoundsMax = 80, Armour = 0, WeaponDamageSides = 10, WeaponBonus = 0,
                WeaponPen = 0, WeaponRange = 1, X = 3, Y = 2, Facing = "s",
                ArmourByLocation = new Dictionary<string, int>(StringComparer.Ordinal)
                {
                    ["head"] = 0, ["right_arm"] = 1, ["left_arm"] = 1, ["body"] = 4,
                    ["right_leg"] = 0, ["left_leg"] = 0,
                },
            },
        ];

        AttackResult BurstShot(int seed, List<LoopCombatant> roster, TurnOrderCatalog catalog, JsonElement maps, string fireMode)
        {
            var state = TacticalLoop.StartTacticalEncounter("pier_nine_warehouse", roster, seed, catalog, maps);
            var rng = new TurnOrderRng(state.RngState, catalog);
            return TacticalLoop.ResolveAttack(state, "acolyte_a", "mark_a", rng, catalog, maps, melee: false, reaction: "", fireMode: fireMode);
        }

        Test("volley adds MRK, spends RoF, and records per-hit details", () =>
        {
            var catalog = Catalog();
            var maps = TacticalGrid.LoadTacticalMaps();
            AttackResult? found = null;
            TacticalEncounterState? foundState = null;
            for (var seed = 0; seed < 200; seed++)
            {
                var state = TacticalLoop.StartTacticalEncounter("pier_nine_warehouse", BurstRoster(), seed, catalog, maps);
                var rng = new TurnOrderRng(state.RngState, catalog);
                var shot = TacticalLoop.ResolveAttack(state, "acolyte_a", "mark_a", rng, catalog, maps, melee: false, reaction: "", fireMode: "semi");
                if (shot.Hit && !shot.Jammed)
                {
                    found = shot;
                    foundState = state;
                    break;
                }
            }
            True(found is not null, "expected a successful volley");
            Eq("semi", found!.FireMode);
            Eq(3, found.AmmoSpent);
            Eq(27, foundState!.Combatants["acolyte_a"].Ammo);
            True(found.Target >= 104);
            True(found.HitTargetIds.All(id => id == "mark_a"), "volley hits only the primary target");
            True(found.Hits is >= 1 and <= 3);
            var locations = found.HitLocations;
            Eq(found.Hits, locations.Count);
            Eq(found.HitLocation, locations[0]);
        });

        Test("sweep follows location progression and per-location armour when alone", () =>
        {
            var catalog = Catalog();
            var maps = TacticalGrid.LoadTacticalMaps();
            AttackResult? found = null;
            for (var seed = 0; seed < 300; seed++)
            {
                var shot = BurstShot(seed, BurstRoster(), catalog, maps, "full");
                if (shot.Hit && shot.Hits >= 2 && !shot.Jammed)
                {
                    found = shot;
                    break;
                }
            }
            True(found is not null, "expected a multi-hit sweep");
            Eq("full", found!.FireMode);
            Eq(10, found.AmmoSpent);
            True(found.HitTargetIds.All(id => id == "mark_a"), "sweep with no adjacent hostiles hits only the primary target");
            var locations = found.HitLocations;
            True(locations.SequenceEqual(TacticalLoop.BurstHitLocations(found.HitLocation, found.Hits)));
            var details = found.HitDetails;
            var armour = new Dictionary<string, int>(StringComparer.Ordinal)
            {
                ["head"] = 0, ["right_arm"] = 1, ["left_arm"] = 1, ["body"] = 4,
                ["right_leg"] = 0, ["left_leg"] = 0,
            };
            foreach (var detail in details)
            {
                Eq(armour[detail.Location], detail.LocationAp);
                Eq(Math.Max(catalog.Rules.Combat.MinimumDamage, detail.DamageRoll - detail.Soak), detail.DamageDealt);
            }
        });

        AttackResult? FindByMargin(string fireMode, int margin, Func<List<LoopCombatant>> makeRoster, TurnOrderCatalog catalog, JsonElement maps)
        {
            for (var seed = 0; seed < 5000; seed++)
            {
                var shot = BurstShot(seed, makeRoster(), catalog, maps, fireMode);
                if (shot.Hit && !shot.Jammed && shot.Margin == margin)
                    return shot;
            }
            return null;
        }

        Test("volley grants +5 and one extra hit per full 20 margin, capped at RoF and ammo", () =>
        {
            var catalog = Catalog();
            var maps = TacticalGrid.LoadTacticalMaps();
            var margin19 = FindByMargin("semi", 19, () => BurstRoster(), catalog, maps);
            True(margin19 is not null, "expected a volley at margin 19");
            Eq(104, margin19!.Target);
            Eq(1, margin19.Hits);
            Eq(3, margin19.AmmoSpent);
            var margin20 = FindByMargin("semi", 20, () => BurstRoster(), catalog, maps);
            True(margin20 is not null, "expected a volley at margin 20");
            Eq(2, margin20!.Hits);
            var margin40 = FindByMargin("semi", 40, () => BurstRoster(), catalog, maps);
            True(margin40 is not null, "expected a volley at margin 40");
            Eq(3, margin40!.Hits);
            var margin60 = FindByMargin("semi", 60, () => BurstRoster(), catalog, maps);
            True(margin60 is not null, "expected a volley at margin 60");
            Eq(3, margin60!.Hits, "volley hits capped at semi RoF 3");
            var partial = FindByMargin("semi", 60, () => BurstRoster(ammo: 1), catalog, maps);
            True(partial is not null, "expected a partial-clip volley at margin 60");
            Eq(1, partial!.Hits, "volley hits capped at ammo spent");
            Eq(1, partial.AmmoSpent);
        });

        Test("sweep grants no bonus and one extra hit per full 15 margin, capped at RoF and ammo", () =>
        {
            var catalog = Catalog();
            var maps = TacticalGrid.LoadTacticalMaps();
            var margin14 = FindByMargin("full", 14, () => BurstRoster(), catalog, maps);
            True(margin14 is not null, "expected a sweep at margin 14");
            Eq(99, margin14!.Target);
            Eq(1, margin14.Hits);
            Eq(10, margin14.AmmoSpent);
            var margin15 = FindByMargin("full", 15, () => BurstRoster(), catalog, maps);
            True(margin15 is not null, "expected a sweep at margin 15");
            Eq(2, margin15!.Hits);
            var margin30 = FindByMargin("full", 30, () => BurstRoster(), catalog, maps);
            True(margin30 is not null, "expected a sweep at margin 30");
            Eq(3, margin30!.Hits);
            AttackResult? capped = null;
            for (var seed = 0; seed < 5000 && capped is null; seed++)
            {
                var shot = BurstShot(seed, BurstRoster(full: 3), catalog, maps, "full");
                if (shot.Hit && !shot.Jammed && shot.Margin >= 45) capped = shot;
            }
            True(capped is not null, "expected a sweep at margin 45+ with full RoF 3");
            Eq(3, capped!.Hits, "sweep hits capped at full RoF 3");
            Eq(3, capped.AmmoSpent);
            var partial = FindByMargin("full", 30, () => BurstRoster(ammo: 2), catalog, maps);
            True(partial is not null, "expected a partial-clip sweep at margin 30");
            Eq(2, partial!.Hits, "sweep hits capped at ammo spent");
            Eq(2, partial.AmmoSpent);
        });

        List<LoopCombatant> SweepSpillRoster(int primaryWounds = 80)
        {
            var roster = BurstRoster();
            roster[1].Wounds = primaryWounds;
            roster.Add(new LoopCombatant
            {
                Id = "mark_b", Faction = "opposition", Agility = 20, Melee = 20, Marksmanship = 20, Tgh = 11,
                Wounds = 80, WoundsMax = 80, Armour = 0, WeaponDamageSides = 10, WeaponBonus = 0,
                WeaponPen = 0, WeaponRange = 1, X = 4, Y = 2, Facing = "s",
            });
            return roster;
        }

        Test("sweep spills extra hits onto adjacent hostiles round-robin, primary first", () =>
        {
            var catalog = Catalog();
            var maps = TacticalGrid.LoadTacticalMaps();
            AttackResult? found = null;
            TacticalEncounterState? foundState = null;
            for (var seed = 0; seed < 2000 && found is null; seed++)
            {
                var state = TacticalLoop.StartTacticalEncounter("pier_nine_warehouse", SweepSpillRoster(), seed, catalog, maps);
                var rng = new TurnOrderRng(state.RngState, catalog);
                var shot = TacticalLoop.ResolveAttack(state, "acolyte_a", "mark_a", rng, catalog, maps, melee: false, reaction: "", fireMode: "full");
                if (shot.Hit && !shot.Jammed && shot.Hits >= 3)
                {
                    found = shot;
                    foundState = state;
                }
            }
            True(found is not null, "expected a multi-hit sweep with an adjacent hostile");
            Eq("mark_a", found!.HitTargetIds[0], "sweep hit #1 strikes the primary target");
            Eq("mark_b", found.HitTargetIds[1], "first extra hit spills to the adjacent hostile");
            True(found.HitTargetIds.Contains("mark_a") && found.HitTargetIds.Contains("mark_b"), "sweep did not spread across targets");
            Eq(found.Hits, found.HitDetails.Count);
            True(found.HitDetails.All(d => d.TargetId is "mark_a" or "mark_b"), "hit detail target not recorded");
            True(foundState!.Combatants["mark_a"].Wounds < 80, "primary target took no damage");
            True(foundState.Combatants["mark_b"].Wounds < 80, "adjacent hostile took no damage");
            var logEntry = foundState.CombatLog.Last(e => Convert.ToString(e.GetValueOrDefault("type")) == "attack");
            True(logEntry.GetValueOrDefault("hit_target_ids") is List<string> logged && logged.Contains("mark_a") && logged.Contains("mark_b"),
                "combat log does not record sweep targets");
        });

        Test("sweep keeps extra hits on adjacent hostiles once the primary is downed", () =>
        {
            var catalog = Catalog();
            var maps = TacticalGrid.LoadTacticalMaps();
            AttackResult? found = null;
            TacticalEncounterState? foundState = null;
            for (var seed = 0; seed < 5000 && found is null; seed++)
            {
                var state = TacticalLoop.StartTacticalEncounter("pier_nine_warehouse", SweepSpillRoster(primaryWounds: 1), seed, catalog, maps);
                var rng = new TurnOrderRng(state.RngState, catalog);
                var shot = TacticalLoop.ResolveAttack(state, "acolyte_a", "mark_a", rng, catalog, maps, melee: false, reaction: "", fireMode: "full");
                if (shot.Hit && !shot.Jammed && shot.Hits >= 2
                    && state.Combatants["mark_a"].Wounds <= 0
                    && state.Combatants["mark_b"].Wounds < 80)
                {
                    found = shot;
                    foundState = state;
                }
            }
            True(found is not null, "expected a sweep downing the primary and spilling to the adjacent hostile");
            Eq("mark_a", found!.HitTargetIds[0]);
            True(found.HitTargetIds.Skip(1).All(id => id == "mark_b"), "extra hits should stay on the adjacent hostile once the primary is down");
            True(foundState!.Combatants["mark_b"].Wounds < 80, "adjacent hostile took no damage after primary downed");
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
            AttackResult? found = null;
            TacticalEncounterState? foundState = null;
            for (var seed = 0; seed < 200; seed++)
            {
                var state = TacticalLoop.StartTacticalEncounter("pier_nine_warehouse", BurstRoster(ammo: 1), seed, catalog, maps);
                var rng = new TurnOrderRng(state.RngState, catalog);
                var shot = TacticalLoop.ResolveAttack(state, "acolyte_a", "mark_a", rng, catalog, maps, melee: false, reaction: "", fireMode: "semi");
                if (shot.Hit && !shot.Jammed)
                {
                    found = shot;
                    foundState = state;
                    break;
                }
            }
            True(found is not null);
            Eq(1, found!.AmmoSpent);
            Eq(1, found.Hits);
            Eq(0, foundState!.Combatants["acolyte_a"].Ammo);
        });

        Test("weapon jam blocks fire until clear_jam and round-trips jammed", () =>
        {
            var catalog = Catalog();
            var maps = TacticalGrid.LoadTacticalMaps();
            TacticalEncounterState? jammedState = null;
            AttackResult? jam = null;
            for (var seed = 0; seed < 800; seed++)
            {
                var state = TacticalLoop.StartTacticalEncounter("pier_nine_warehouse", BurstRoster(), seed, catalog, maps);
                var rng = new TurnOrderRng(state.RngState, catalog);
                var shot = TacticalLoop.ResolveAttack(state, "acolyte_a", "mark_a", rng, catalog, maps, melee: false, reaction: "", fireMode: "single");
                if (shot.Jammed && shot.Roll > 0)
                {
                    jammedState = state;
                    jam = shot;
                    break;
                }
            }
            True(jammedState is not null, "expected a single-shot jam");
            True(jam!.Roll >= 96);
            True(jammedState!.Combatants["acolyte_a"].Jammed);
            ThrowsCode(() => TacticalLoop.ExecuteAction(jammedState, "standard_attack", catalog, maps, targetId: "mark_a"), "weapon_jammed");
            var cleared = TacticalLoop.ExecuteAction(jammedState, "clear_jam", catalog, maps);
            True(cleared.Jammed is false);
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
                    Id = "acolyte_a", Faction = "lanternate", Agility = 40, Melee = 40, Marksmanship = 99, Tgh = 35,
                    Wounds = 20, WoundsMax = 20, Armour = 0, WeaponDamageSides = 10, WeaponBonus = bonus,
                    WeaponPen = 0, WeaponRange = 24, WeaponClip = 30, Ammo = 30, ReloadActions = 1,
                    WeaponRofSingle = 1, WeaponRofSemi = 3, WeaponRofFull = 10, WeaponDamageType = damageType,
                    X = 3, Y = 5, Facing = "n",
                },
                new LoopCombatant
                {
                    Id = "mark_a", Faction = "opposition", Agility = 20, Melee = 20, Marksmanship = 20, Tgh = 11,
                    Wounds = wounds, WoundsMax = 12, Armour = 0, WeaponDamageSides = 10, WeaponBonus = 0,
                    WeaponPen = 0, WeaponRange = 1, CriticalDamage = critical, Alive = wounds > 0,
                    X = 3, Y = 2, Facing = "s",
                },
            ];
        }

        Test("wound severity bands cover every location and severity with location-only effects and one rider", () =>
        {
            string[] expectedBands = ["staggered", "maimed", "critical", "slain"];
            string[] expectedLabels = ["Staggered", "Maimed", "Critical", "Slain"];
            foreach (var location in TacticalLoop.HitLocations)
            for (var severity = 1; severity <= 10; severity++)
            {
                var bandIndex = severity <= 3 ? 0 : severity <= 6 ? 1 : severity <= 9 ? 2 : 3;
                var impact = TacticalLoop.LookupCriticalInjury("impact", location, severity);
                True(impact is not null, $"{location} {severity}");
                Eq("impact", impact!.DamageType);
                Eq(location, impact.Location);
                Eq(severity, impact.Severity);
                Eq(expectedBands[bandIndex], impact.Band);
                Eq(expectedLabels[bandIndex], impact.BandLabel);
                True(impact.Rider is null, "impact has no rider");
                True(impact.InstantDeath == (bandIndex == 3));
                // Effects are keyed by location only: every damage type at the
                // same location and severity yields the same effects.
                foreach (var damageType in TacticalLoop.DamageTypes)
                {
                    var other = TacticalLoop.LookupCriticalInjury(damageType, location, severity)!;
                    True(impact.Effects.ToDictionary().Count == other.Effects.ToDictionary().Count
                        && impact.Effects.ToDictionary().All(kv => other.Effects.Get(kv.Key) is var v && Equals(v, kv.Value)),
                        $"{damageType} {location} {severity} effects differ from impact");
                }
            }
            // Riders: at most one per damage type.
            Eq("burning", TacticalLoop.LookupCriticalInjury("energy", "body", 1)!.Rider);
            Eq("bleeding", TacticalLoop.LookupCriticalInjury("rending", "body", 1)!.Rider);
            Eq("concussed", TacticalLoop.LookupCriticalInjury("explosive", "body", 1)!.Rider);
            True(TacticalLoop.LookupCriticalInjury("impact", "body", 1)!.Rider is null);
            var high = TacticalLoop.LookupCriticalInjury("rending", "head", 18);
            var ten = TacticalLoop.LookupCriticalInjury("rending", "head", 10);
            Eq(10, high!.Severity);
            Eq("slain", high.Band);
            Eq(ten!.Description, high.Description);
            True(high.InstantDeath);
        });

        Test("wound severity location effects scale by band", () =>
        {
            var headLight = TacticalLoop.LookupCriticalInjury("impact", "head", 1)!;
            Eq(1, headLight.Effects.StunnedRounds);
            Eq(0, headLight.Effects.Fatigue);
            var headHeavy = TacticalLoop.LookupCriticalInjury("impact", "head", 8)!;
            Eq(3, headHeavy.Effects.StunnedRounds);
            Eq(2, headHeavy.Effects.Fatigue);
            var armLight = TacticalLoop.LookupCriticalInjury("impact", "right_arm", 2)!;
            True(!armLight.Effects.LimbDisabled);
            Eq(1, armLight.Effects.Fatigue);
            var armHeavy = TacticalLoop.LookupCriticalInjury("impact", "left_arm", 5)!;
            True(armHeavy.Effects.LimbDisabled);
            var body = TacticalLoop.LookupCriticalInjury("impact", "body", 1)!;
            True(body.Effects.Bleeding);
            var legLight = TacticalLoop.LookupCriticalInjury("impact", "right_leg", 1)!;
            True(!legLight.Effects.Prone && !legLight.Effects.LimbDisabled);
            var legHeavy = TacticalLoop.LookupCriticalInjury("impact", "left_leg", 8)!;
            True(legHeavy.Effects.Prone && legHeavy.Effects.LimbDisabled);
        });

        Test("overflow past zero wounds adds critical damage and records the injury", () =>
        {
            var catalog = Catalog();
            var maps = TacticalGrid.LoadTacticalMaps();
            TacticalEncounterState? foundState = null;
            AttackResult? found = null;
            for (var seed = 0; seed < 400; seed++)
            {
                var state = TacticalLoop.StartTacticalEncounter("pier_nine_warehouse", CriticalRoster(wounds: 2), seed, catalog, maps);
                var rng = new TurnOrderRng(state.RngState, catalog);
                var shot = TacticalLoop.ResolveAttack(state, "acolyte_a", "mark_a", rng, catalog, maps, melee: false, reaction: "");
                if (shot.Hit && !shot.Jammed && !state.Combatants["mark_a"].Dead)
                {
                    found = shot;
                    foundState = state;
                    break;
                }
            }
            True(found is not null, "expected a successful overflow hit");
            Eq(0, found!.DefenderWounds);
            True(found.DamageDealt > 2);
            // Critical damage is capped at the combatant's maximum.
            Eq(Math.Min(found.DamageDealt - 2, foundState!.Combatants["mark_a"].MaxCriticalDamage), found.CriticalGained);
            Eq(found.CriticalGained, foundState!.Combatants["mark_a"].CriticalDamage);
            var injuries = found.CriticalInjuries;
            True(injuries.Count > 0);
            Eq(found.HitLocation, injuries[0].Location);
            True(!foundState.Combatants["mark_a"].Alive);
            True(!foundState.Combatants["mark_a"].Dead);
            True(foundState.Combatants["mark_a"].Conditions.Contains("downed"));
        });

        Test("a later hit on a downed combatant raises cumulative critical severity", () =>
        {
            var catalog = Catalog();
            var maps = TacticalGrid.LoadTacticalMaps();
            AttackResult? found = null;
            TacticalEncounterState? foundState = null;
            for (var seed = 0; seed < 400; seed++)
            {
                var state = TacticalLoop.StartTacticalEncounter("pier_nine_warehouse", CriticalRoster(wounds: 0, critical: 2), seed, catalog, maps);
                var rng = new TurnOrderRng(state.RngState, catalog);
                var shot = TacticalLoop.ResolveAttack(state, "acolyte_a", "mark_a", rng, catalog, maps, melee: false, reaction: "");
                if (shot.Hit && !shot.Jammed)
                {
                    found = shot;
                    foundState = state;
                    break;
                }
            }
            True(found is not null);
            // Critical damage is capped at the combatant's maximum.
            var capped = Math.Min(10, 2 + found!.DamageDealt);
            Eq(capped - 2, found.CriticalGained);
            Eq(capped, foundState!.Combatants["mark_a"].CriticalDamage);
            var injuries = found.CriticalInjuries;
            Eq(Math.Min(10, foundState.Combatants["mark_a"].CriticalDamage), injuries[0].Severity);
        });

        Test("critical effects apply stun, fatigue, blood loss, and fatal death", () =>
        {
            var catalog = Catalog();
            var maps = TacticalGrid.LoadTacticalMaps();
            TacticalEncounterState? stunned = null;
            AttackResult? stunnedShot = null;
            for (var seed = 0; seed < 500; seed++)
            {
                var state = TacticalLoop.StartTacticalEncounter("pier_nine_warehouse", CriticalRoster("rending", wounds: 0, critical: 3), seed, catalog, maps);
                var rng = new TurnOrderRng(state.RngState, catalog);
                var shot = TacticalLoop.ResolveAttack(state, "acolyte_a", "mark_a", rng, catalog, maps, melee: false, reaction: "");
                if (shot.Hit && shot.HitLocation == "head")
                {
                    stunned = state;
                    stunnedShot = shot;
                    break;
                }
            }
            True(stunned is not null, "expected a rending head critical");
            var injuries = stunnedShot!.CriticalInjuries;
            var effects = injuries[0].Effects;
            var defender = stunned!.Combatants["mark_a"];
            if (effects.StunnedRounds > 0)
                True(defender.Conditions.Contains("stunned"));
            if (effects.Bleeding)
                True(defender.Conditions.Contains("bleeding"));
            if (effects.Fatigue > 0)
            {
                True(defender.Fatigue >= effects.Fatigue);
                True(defender.Conditions.Contains("fatigued"));
            }

            TacticalEncounterState? killed = null;
            AttackResult? killedShot = null;
            for (var seed = 0; seed < 500; seed++)
            {
                var state = TacticalLoop.StartTacticalEncounter("pier_nine_warehouse", CriticalRoster("impact", wounds: 0, critical: 9), seed, catalog, maps);
                var rng = new TurnOrderRng(state.RngState, catalog);
                var shot = TacticalLoop.ResolveAttack(state, "acolyte_a", "mark_a", rng, catalog, maps, melee: false, reaction: "");
                if (shot.Hit && shot.HitLocation == "head")
                {
                    killed = state;
                    killedShot = shot;
                    break;
                }
            }
            True(killed is not null, "expected a fatal head critical");
            var fatal = killedShot!.CriticalInjuries[0];
            True(fatal.Fatal);
            True(killed!.Combatants["mark_a"].Dead);
            Eq(TacticalLoop.MaxCriticalDamage(), killed.Combatants["mark_a"].CriticalDamage);
        });

        Test("wound severity overflow applies location-only effects in combat", () =>
        {
            var catalog = Catalog();
            var maps = TacticalGrid.LoadTacticalMaps();
            TacticalEncounterState? foundState = null;
            AttackResult? found = null;
            for (var seed = 0; seed < 600; seed++)
            {
                var state = TacticalLoop.StartTacticalEncounter("pier_nine_warehouse", CriticalRoster("impact", wounds: 0, critical: 0, bonus: 0), seed, catalog, maps);
                var rng = new TurnOrderRng(state.RngState, catalog);
                var shot = TacticalLoop.ResolveAttack(state, "acolyte_a", "mark_a", rng, catalog, maps, melee: false, reaction: "");
                if (shot.Hit && !shot.Jammed && shot.CriticalInjuries.Count > 0 && !state.Combatants["mark_a"].Dead)
                {
                    found = shot;
                    foundState = state;
                    break;
                }
            }
            True(found is not null, "expected a non-fatal overflow hit");
            var injury = found!.CriticalInjuries[0];
            var defender = foundState!.Combatants["mark_a"];
            True(injury.Band is "staggered" or "maimed" or "critical");
            Eq(found.CriticalDamage, defender.CriticalDamage);
            Eq(found.CriticalDamage, injury.Severity);
            switch (injury.Location)
            {
                case "head":
                    if (injury.Effects.StunnedRounds > 0) True(defender.Conditions.Contains("stunned"));
                    break;
                case "right_arm":
                case "left_arm":
                    if (injury.Effects.LimbDisabled) True(defender.DisabledLimbs.Contains(injury.Location));
                    if (injury.Effects.Fatigue > 0) True(defender.Fatigue >= injury.Effects.Fatigue);
                    break;
                case "body":
                    True(defender.Conditions.Contains("bleeding"));
                    break;
                case "right_leg":
                case "left_leg":
                    if (injury.Effects.Prone) True(defender.Conditions.Contains("prone"));
                    if (injury.Effects.LimbDisabled) True(defender.DisabledLimbs.Contains(injury.Location));
                    break;
            }
        });

        Test("damage type riders apply exactly one rider condition on overflow", () =>
        {
            var catalog = Catalog();
            var maps = TacticalGrid.LoadTacticalMaps();
            (string DamageType, string? Rider)[] cases =
                [("energy", "burning"), ("rending", "bleeding"), ("explosive", "concussed"), ("impact", null)];
            foreach (var (damageType, rider) in cases)
            {
                TacticalEncounterState? foundState = null;
                AttackResult? found = null;
                for (var seed = 0; seed < 600; seed++)
                {
                    var state = TacticalLoop.StartTacticalEncounter("pier_nine_warehouse", CriticalRoster(damageType, wounds: 0, critical: 0, bonus: 0), seed, catalog, maps);
                    var rng = new TurnOrderRng(state.RngState, catalog);
                    var shot = TacticalLoop.ResolveAttack(state, "acolyte_a", "mark_a", rng, catalog, maps, melee: false, reaction: "");
                    if (shot.Hit && !shot.Jammed && shot.CriticalInjuries.Count > 0 && !state.Combatants["mark_a"].Dead)
                    {
                        found = shot;
                        foundState = state;
                        break;
                    }
                }
                True(found is not null, $"expected an overflow hit for {damageType}");
                Eq(rider, found!.CriticalInjuries[0].Rider);
                var defender = foundState!.Combatants["mark_a"];
                if (rider is not null)
                    True(defender.Conditions.Contains(rider), $"{damageType} should apply {rider}");
                else
                    True(!defender.Conditions.Contains("burning") && !defender.Conditions.Contains("concussed"),
                        "impact should apply no rider");
                if (rider == "concussed")
                    Eq(1, defender.ConditionRounds.GetValueOrDefault("concussed"));
            }
        });

        Test("critical_survive keeps a combatant alive at the cap minus one", () =>
        {
            var catalog = Catalog();
            var maps = TacticalGrid.LoadTacticalMaps();
            TacticalEncounterState? foundState = null;
            for (var seed = 0; seed < 400; seed++)
            {
                var roster = CriticalRoster("impact", wounds: 0, critical: 9);
                roster[1].Tgh = 99;
                roster[1].Talents = ["refuse_the_warrant"];
                var state = TacticalLoop.StartTacticalEncounter("pier_nine_warehouse", roster, seed, catalog, maps);
                var rng = new TurnOrderRng(state.RngState, catalog);
                var shot = TacticalLoop.ResolveAttack(state, "acolyte_a", "mark_a", rng, catalog, maps, melee: false, reaction: "");
                if (shot.Hit && !shot.Jammed && !state.Combatants["mark_a"].Dead)
                {
                    foundState = state;
                    break;
                }
            }
            True(foundState is not null, "expected critical_survive to save a combatant");
            var defender = foundState!.Combatants["mark_a"];
            Eq(TacticalLoop.MaxCriticalDamage() - 1, defender.CriticalDamage);
            True(defender.WarrantRefused);
            True(!defender.Dead);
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
                    ["band"] = "maimed", ["band_label"] = "Maimed", ["rider"] = null,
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
                {"id":"legacy","faction":"opposition","agility":20,"mel":20,"mrk":20,"tgh":20,"wounds":8,"wounds_max":8,"armour":0,"weapon_damage_sides":10,"weapon_bonus":0,"weapon_pen":0,"weapon_range":1}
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
                Eq(expected.GetProperty("hit").GetBoolean(), shot.Hit, id);
                Eq(expected.GetProperty("roll").GetInt32(), shot.Roll, id);
                Eq(expected.GetProperty("hit_location").GetString(), shot.HitLocation, id);
                Eq(expected.GetProperty("damage_dealt").GetInt32(), shot.DamageDealt, id);
                Eq(expected.GetProperty("defender_wounds").GetInt32(), shot.DefenderWounds, id);
                Eq(expected.GetProperty("critical_gained").GetInt32(), shot.CriticalGained, id);
                Eq(expected.GetProperty("critical_damage").GetInt32(), shot.CriticalDamage, id);
                Eq(expected.GetProperty("defender_dead").GetBoolean(), shot.DefenderDead, id);
                var injuries = shot.CriticalInjuries;
                True(injuries.Select(item => item.Severity)
                    .SequenceEqual(expected.GetProperty("injury_severities").EnumerateArray().Select(v => v.GetInt32())), id);
                True(injuries.Select(item => item.DamageType)
                    .SequenceEqual(expected.GetProperty("injury_damage_types").EnumerateArray().Select(v => v.GetString())), id);
                if (expected.TryGetProperty("injury_bands", out var bandsEl))
                    True(injuries.Select(item => item.Band)
                        .SequenceEqual(bandsEl.EnumerateArray().Select(v => v.GetString())), id);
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
                Eq(expected.GetProperty("hit").GetBoolean(), shot.Hit, c.GetProperty("id").GetString() ?? "");
                Eq(expected.GetProperty("roll").GetInt32(), shot.Roll);
                Eq(expected.GetProperty("target").GetInt32(), shot.Target);
                Eq(expected.GetProperty("hits").GetInt32(), shot.Hits);
                Eq(expected.GetProperty("ammo_spent").GetInt32(), shot.AmmoSpent);
                Eq(expected.GetProperty("jammed").GetBoolean(), shot.Jammed);
                Eq(expected.GetProperty("fire_mode").GetString(), shot.FireMode);
                Eq(expected.GetProperty("hit_location").GetString(), shot.HitLocation);
                Eq(expected.GetProperty("damage_dealt").GetInt32(), shot.DamageDealt);
                Eq(expected.GetProperty("defender_wounds").GetInt32(), shot.DefenderWounds);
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

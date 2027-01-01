using System.Text.Json;
using VesperInquest.Core;

/// <summary>
/// Task 11: typed turn-order catalog parsing and result-record ToDictionary
/// parity at the log/save/test boundary.
/// </summary>
static class TurnOrderRulesTests
{
    public static List<(string Name, Action Body)> RunAll()
    {
        var tests = new List<(string, Action)>();
        void Test(string name, Action body) => tests.Add((name, body));

        Test("TurnOrderRules parses every turn_order.json section", () =>
        {
            var catalog = TacticalLoop.LoadTurnOrder();
            var rules = catalog.Rules;
            Eq(1, rules.SchemaVersion);
            Eq(1664525, rules.Lcg.Multiplier);
            Eq(1013904223, rules.Lcg.Increment);
            Eq(4294967295L, rules.Lcg.ModulusMask);
            True(rules.PlayerFactions.SequenceEqual(["lanternate"]));
            True(rules.Statuses.SequenceEqual(TacticalLoop.Statuses));
            Eq(10, rules.Initiative.DieSides);
            True(rules.Initiative.UseAgilityBonus);
            Eq(-10, rules.Initiative.SurpriseModifier);
            Eq(3, rules.Initiative.TalentModifiers["wick_reflex"]);
            Eq(2, rules.Initiative.TalentModifiers["snap_draw"]);
            True(rules.Initiative.TieBreak.SequenceEqual(["initiative", "agility", "player_faction_first", "unit_id"]));
            Eq(2, rules.ActionEconomy.HalfActionsPerTurn);
            Eq(2, rules.ActionEconomy.FullActionHalfCost);
            Eq(1, rules.ActionEconomy.ReactionsPerRound);
            Eq(1, rules.Movement.MinimumPoints);
            Eq(2, rules.Movement.FullMoveMultiplier);
            Eq(2, rules.Movement.ChargeMultiplier);
            True(rules.Actions.Keys.SequenceEqual(TacticalLoop.RequiredActions));
            Eq(10, rules.Action("aim_half").AimBonus);
            Eq(20, rules.Action("aim_full").AimBonus);
            Eq("semi", rules.Action("semi_burst").FireMode);
            Eq("full", rules.Action("full_burst").FireMode);
            Eq(20, rules.Action("charge").MeleeBonus);
            Eq(-20, rules.Action("defensive_stance").IncomingModifier);
            True(rules.Action("standard_attack").ConsumesAim);
            True(rules.Action("disengage").AvoidsOpportunity);
            Eq("wp", rules.Action("use_power").Characteristic);
            Eq(10, rules.Action("use_power").DamageSides);
            Eq("agil", rules.Reaction("dodge").Characteristic);
            Eq(-20, rules.Reaction("dodge").Modifier);
            Eq("melee", rules.Reaction("parry").Vs);
            Eq(1, rules.Combat.MeleeRange);
            True(rules.Combat.CoverAddsArmour);
            Eq(0, rules.Combat.MinimumDamage);
            True(rules.Combat.AiAutoReact);
            True(rules.TryCondition("burning", out var burning));
            Eq("damage_die", burning.Tick);
            Eq(10, burning.DamageSides);
            True(rules.TryCondition("stunned", out var stunned));
            True(stunned.SkipTurn);
            Eq(1, stunned.DefaultRounds);
            True(rules.TryCondition("blinded", out var blinded));
            Eq(-20, blinded.AttackModifier);
            True(rules.TryCondition("concussed", out var concussed));
            Eq("decrement", concussed.Tick);
            Eq(1, concussed.DefaultRounds);
            True(concussed.CanAct && concussed.CanMove && !concussed.SkipTurn);
            Eq(-10, concussed.AttackModifier);
            True(rules.Hazards.ApplyOnTurnStart);
            True(rules.Hazards.ApplyCondition);
            True(!rules.Hazards.SoakWithToughness);
            True(rules.Ai.Roles.SequenceEqual(TacticalLoop.RequiredAiRoles));
            Eq("marksman", rules.Ai.BestiaryRoleMap["sniper"]);
            Eq(1, rules.Ai.DistanceBands["engaged"].Min);
            Eq(99, rules.Ai.DistanceBands["long"].Max);
            True(rules.Ai.PreferCoverTerrain.SequenceEqual(["low_cover"]));
            Eq("hold_and_suppress", rules.Ai.Intents["marksman"]["short"]);
            Eq("fallback_and_regroup", rules.Ai.FallbackIntent);
            Eq(25, rules.Ai.LowHealthPercent);
            True(rules.IsPlayerFaction("lanternate"));
            True(!rules.IsPlayerFaction("opposition"));
        });

        Test("TurnOrderRules rejects malformed and missing fields", () =>
        {
            var raw = File.ReadAllText(Path.Combine(TestPaths.FindDataDir(), "turn_order.json"));
            using var missingLcg = JsonDocument.Parse(raw);
            var payload = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(missingLcg.RootElement.GetRawText())!;
            payload.Remove("lcg");
            ThrowsCode(() => TurnOrderRules.Parse(JsonSerializer.SerializeToElement(payload)), "invalid_lcg");

            using var missingActions = JsonDocument.Parse(raw);
            var noActions = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(missingActions.RootElement.GetRawText())!;
            noActions.Remove("actions");
            ThrowsCode(() => TurnOrderRules.Parse(JsonSerializer.SerializeToElement(noActions)), "invalid_actions");

            ThrowsCode(() => TurnOrderRules.Parse(JsonSerializer.SerializeToElement("not-an-object")), "invalid_payload");

            using var badSchema = JsonDocument.Parse(raw.Replace("\"schema_version\": 1", "\"schema_version\": 2"));
            ThrowsCode(() => TacticalLoop.ValidateTurnOrder(badSchema.RootElement.Clone()), "invalid_schema");

            using var missingCombat = JsonDocument.Parse(raw);
            var noCombat = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(missingCombat.RootElement.GetRawText())!;
            noCombat.Remove("combat");
            ThrowsCode(() => TurnOrderRules.Parse(JsonSerializer.SerializeToElement(noCombat)), "invalid_combat");
        });

        Test("typed combat catalog loads hit locations, firing modes, and criticals", () =>
        {
            var combat = TacticalCombatCatalog.Load(TestPaths.FindDataDir());
            Eq(10, combat.MaxCriticalDamage);
            True(combat.HitLocations.Count >= 6);
            Eq("head", combat.HitLocations[0].Location);
            Eq(0, combat.FiringModes["single"].Modifier);
            Eq(0, combat.FiringModes["single"].MarginPerExtraHit);
            Eq(96, combat.FiringModes["single"].JamThreshold);
            Eq(5, combat.FiringModes["semi"].Modifier);
            Eq(20, combat.FiringModes["semi"].MarginPerExtraHit);
            Eq(94, combat.FiringModes["semi"].JamThreshold);
            Eq(0, combat.FiringModes["full"].Modifier);
            Eq(15, combat.FiringModes["full"].MarginPerExtraHit);
            Eq(94, combat.FiringModes["full"].JamThreshold);
            Eq(100, combat.WeaponQualities["reliable"].JamThreshold);
            Eq(-5, combat.WeaponQualities["unreliable"].JamThresholdModifier);
            True(combat.BurstLocationProgression["body"].SequenceEqual(["body", "arm", "body", "leg", "head", "body"]));
            Eq(4, combat.WoundSeverityBands.Count);
            Eq("staggered", combat.WoundSeverityBands[0].Id);
            Eq("maimed", combat.WoundSeverityBands[1].Id);
            Eq("critical", combat.WoundSeverityBands[2].Id);
            Eq("slain", combat.WoundSeverityBands[3].Id);
            True(!combat.WoundSeverityBands[3].Max.HasValue);
            True(combat.WoundSeverityBands[3].InstantDeath);
            True(combat.LocationEffects.Count == 6);
            Eq("burning", combat.DamageTypeRiders["energy"]);
            Eq("bleeding", combat.DamageTypeRiders["rending"]);
            Eq("concussed", combat.DamageTypeRiders["explosive"]);
            True(combat.DamageTypeRiders["impact"] is null);
            Eq(-10, combat.Fatigue.TestModifier);
            Eq("fatigued", combat.Fatigue.FatiguedCondition);
        });

        Test("attack, jam, and critical result ToDictionary keeps the parity boundary", () =>
        {
            var catalog = TacticalLoop.LoadTurnOrder();
            var maps = TacticalGrid.LoadTacticalMaps();
            var roster = new List<LoopCombatant>
            {
                new()
                {
                    Id = "acolyte_a", Faction = "lanternate", Agility = 40, Melee = 40, Marksmanship = 99, Tgh = 35,
                    Wounds = 20, WoundsMax = 20, Armour = 0, WeaponDamageSides = 10, WeaponBonus = 4,
                    WeaponPen = 0, WeaponRange = 24, WeaponClip = 30, Ammo = 30, ReloadActions = 1,
                    WeaponRofSingle = 1, WeaponRofSemi = 3, WeaponRofFull = 10,
                    X = 3, Y = 5, Facing = "n",
                },
                new()
                {
                    Id = "mark_a", Faction = "opposition", Agility = 20, Melee = 20, Marksmanship = 20, Tgh = 11,
                    Wounds = 80, WoundsMax = 80, Armour = 0, WeaponDamageSides = 10, WeaponBonus = 0,
                    WeaponPen = 0, WeaponRange = 1, X = 3, Y = 2, Facing = "s",
                },
            };
            var state = TacticalLoop.StartTacticalEncounter("pier_nine_warehouse", roster, 4, catalog, maps);
            var rng = new TurnOrderRng(state.RngState, catalog);
            var shot = TacticalLoop.ResolveAttack(state, "acolyte_a", "mark_a", rng, catalog, maps, melee: false, reaction: "", fireMode: "semi");
            var dict = shot.ToDictionary();
            Eq(shot.Hit, dict["hit"] is true);
            Eq(shot.Roll, Convert.ToInt32(dict["roll"]));
            Eq(shot.Target, Convert.ToInt32(dict["target"]));
            Eq(shot.FireMode, Convert.ToString(dict["fire_mode"]));
            Eq(shot.Hits, Convert.ToInt32(dict["hits"]));
            Eq(shot.AmmoSpent, Convert.ToInt32(dict["ammo_spent"]));
            Eq(shot.Jammed, dict["jammed"] is true);
            Eq(shot.HitLocation, Convert.ToString(dict["hit_location"]));
            True(dict["hit_details"] is List<Dictionary<string, object?>>);
            True(dict["critical_injuries"] is List<Dictionary<string, object?>>);

            var injury = TacticalLoop.LookupCriticalInjury("impact", "body", 1)!;
            var injuryDict = injury.ToDictionary();
            Eq(1, Convert.ToInt32(injuryDict["severity"]));
            Eq("body", Convert.ToString(injuryDict["location"]));
            Eq("impact", Convert.ToString(injuryDict["damage_type"]));
            True(injuryDict["effects"] is Dictionary<string, object?>);
            var restored = CriticalInjuryResult.FromDictionary(injuryDict)!;
            Eq(injury.Description, restored.Description);
            Eq(injury.Fatal, restored.Fatal);
        });

        Test("action and pending-reaction ToDictionary round-trips save keys", () =>
        {
            var catalog = TacticalLoop.LoadTurnOrder();
            var maps = TacticalGrid.LoadTacticalMaps();
            var roster = new List<LoopCombatant>
            {
                new()
                {
                    Id = "acolyte_a", Faction = "lanternate", Agility = 40, Melee = 40, Marksmanship = 50, Tgh = 35,
                    Wounds = 12, WoundsMax = 12, Armour = 2, WeaponDamageSides = 10, WeaponBonus = 3,
                    WeaponPen = 0, WeaponRange = 24, WeaponClip = 10, Ammo = 10, ReloadActions = 1,
                    X = 3, Y = 8, Facing = "n",
                },
                new()
                {
                    Id = "knife_a", Faction = "opposition", Agility = 30, Melee = 35, Marksmanship = 20, Tgh = 30,
                    Wounds = 10, WoundsMax = 10, Armour = 0, WeaponDamageSides = 10, WeaponBonus = 1,
                    WeaponPen = 0, WeaponRange = 1, X = 3, Y = 7, Facing = "s",
                },
            };
            var state = TacticalLoop.StartTacticalEncounter("pier_nine_warehouse", roster, 1, catalog, maps);
            while (state.Status == "active" && TacticalLoop.CurrentCombatant(state)!.Faction != "lanternate")
                TacticalLoop.RunAiTurn(state, catalog, maps);
            var aim = TacticalLoop.ExecuteAction(state, "aim_half", catalog, maps);
            var aimDict = aim.ToDictionary();
            Eq(true, aimDict["ok"] is true);
            Eq("aim_half", Convert.ToString(aimDict["action_id"]));
            Eq(10, Convert.ToInt32(aimDict["aim_bonus"]));
            Eq(aim.HalfActionsLeft, Convert.ToInt32(aimDict["half_actions_left"]));

            var pending = new PendingReactionState
            {
                AttackerId = "knife_a",
                DefenderId = "acolyte_a",
                Kind = "melee",
                Melee = true,
                Roll = 22,
                Target = 40,
                Distance = 1,
                FireMode = "single",
                Hits = 1,
            };
            var pendingDict = pending.ToDictionary();
            var restored = PendingReactionState.FromDictionary(pendingDict);
            Eq("knife_a", restored.AttackerId);
            Eq("acolyte_a", restored.DefenderId);
            Eq("melee", restored.Kind);
            Eq(22, restored.Roll);
            state.PendingReaction = pending;
            var blob = TacticalLoop.SerializeEncounter(state);
            var loaded = TacticalLoop.DeserializeEncounter(blob, catalog, maps);
            True(loaded.PendingReaction is not null);
            Eq("knife_a", loaded.PendingReaction!.AttackerId);
            Eq(blob, TacticalLoop.SerializeEncounter(loaded));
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

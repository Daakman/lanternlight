using System.Diagnostics;
using System.Text.Json;
using VesperInquest.Core;
using static CombatRefactorSupport;

/// <summary>Headless multi-thousand-turn Combat fuzzer: termination, legal state, deterministic replay.</summary>
static class CombatFuzzerTests
{
    const int EncounterCount = 2000;
    const int StepBound = 120;

    static readonly string[] MapsIds =
    [
        "pier_nine_warehouse",
        "shrine_under_pier",
        "st_vael_cloister",
        "sealed_lantern_vault",
    ];

    public static List<(string Name, Action Body)> RunAll()
    {
        var tests = new List<(string, Action)>();
        void Test(string name, Action body) => tests.Add((name, body));

        Test("Combat fuzzer: 2000 seeded encounters terminate, stay legal, and replay to the same hash", () =>
        {
            var catalog = Catalog();
            var maps = Maps();
            var watch = Stopwatch.StartNew();
            var hashes = new string[EncounterCount];
            for (var i = 0; i < EncounterCount; i++)
            {
                var mapId = MapsIds[i % MapsIds.Length];
                var seed = 1 + (i / MapsIds.Length);
                hashes[i] = RunEncounter(mapId, seed, catalog, maps, i);
            }
            watch.Stop();
            Console.WriteLine($"Combat fuzzer: {EncounterCount} encounters in {watch.ElapsedMilliseconds} ms");

            var replayWatch = Stopwatch.StartNew();
            for (var i = 0; i < EncounterCount; i++)
            {
                var mapId = MapsIds[i % MapsIds.Length];
                var seed = 1 + (i / MapsIds.Length);
                var again = RunEncounter(mapId, seed, catalog, maps, i);
                AssertEq(hashes[i], again, $"replay hash encounter {i} seed {seed} map {mapId}");
            }
            replayWatch.Stop();
            Console.WriteLine($"Combat fuzzer replay: {EncounterCount} encounters in {replayWatch.ElapsedMilliseconds} ms");
            AssertTrue(watch.ElapsedMilliseconds + replayWatch.ElapsedMilliseconds < 120_000,
                "fuzzer exceeded 120s budget");
        });

        Test("Combat fuzzer: seeded transcript of one pier_nine fight is exact", () =>
        {
            var catalog = Catalog();
            var maps = Maps();
            var hash = RunEncounter("pier_nine_warehouse", 7, catalog, maps, 0);
            AssertEq(hash, RunEncounter("pier_nine_warehouse", 7, catalog, maps, 0));
            AssertTrue(hash.Length == 64, hash);
        });

        return tests;
    }

    static string RunEncounter(string mapId, int seed, TurnOrderCatalog catalog, JsonElement maps, int index)
    {
        var map = TacticalGrid.GetMap(mapId, maps);
        var playerSpawns = map.GetProperty("spawns").GetProperty("lanternate").EnumerateArray().ToList();
        var foeSpawns = map.GetProperty("spawns").GetProperty("opposition").EnumerateArray().ToList();
        var roster = new List<LoopCombatant>
        {
            Fighter(playerSpawns[0].GetProperty("id").GetString()!, "lanternate",
                playerSpawns[0].GetProperty("x").GetInt32(), playerSpawns[0].GetProperty("y").GetInt32(),
                melee: 80, marksmanship: 80, wounds: 6, range: 24, agility: 35 + (seed % 10)),
            Fighter(foeSpawns[0].GetProperty("id").GetString()!, "opposition",
                foeSpawns[0].GetProperty("x").GetInt32(), foeSpawns[0].GetProperty("y").GetInt32(),
                melee: 60, marksmanship: 60, wounds: 6, range: 24,
                role: seed % 3 == 0 ? "marksman" : "bruiser"),
        };
        roster[0].WeaponBonus = 8;
        roster[1].WeaponBonus = 6;
        if (playerSpawns.Count > 1 && seed % 5 == 0)
        {
            roster.Add(Fighter(playerSpawns[1].GetProperty("id").GetString()!, "lanternate",
                playerSpawns[1].GetProperty("x").GetInt32(), playerSpawns[1].GetProperty("y").GetInt32(),
                melee: 80, marksmanship: 80, wounds: 6, range: 24));
        }
        if (foeSpawns.Count > 1 && seed % 7 == 0)
        {
            roster.Add(Fighter(foeSpawns[1].GetProperty("id").GetString()!, "opposition",
                foeSpawns[1].GetProperty("x").GetInt32(), foeSpawns[1].GetProperty("y").GetInt32(),
                melee: 60, marksmanship: 60, wounds: 6, range: 24, role: "skirmisher"));
        }

        var state = TacticalLoop.StartTacticalEncounter(mapId, roster, seed, catalog, maps);
        AssertLegalState(state, $"start {index}");
        var steps = 0;
        while (state.Status == "active" && steps++ < StepBound)
        {
            if (state.PendingReaction is not null)
            {
                TacticalLoop.ResolvePendingReaction(state, "take_hit", catalog);
                continue;
            }
            var current = TacticalLoop.CurrentCombatant(state);
            AssertTrue(current is not null, $"no actor encounter {index}");
            if (!current!.Alive || current.Wounds <= 0)
            {
                TacticalLoop.AdvanceIfCurrentDown(state, catalog, maps);
                continue;
            }
            AssertTrue(!current.Dead, $"dead combatant acting {current.Id}");
            if (TacticalLoop.IsPlayerFaction(current.Faction, catalog))
                PlayPlayer(state, current, catalog, maps);
            else
                TacticalLoop.RunAiTurn(state, catalog, maps);
        }
        AssertTrue(state.Status != "active", $"softlock encounter {index} seed {seed} map {mapId} status {state.Status} steps {steps}");
        AssertTrue(state.Status is "victory" or "defeat" or "retreated", state.Status);
        AssertLegalState(state, $"end {index}");
        foreach (var combatant in state.Combatants.Values)
            AssertTrue(combatant.Wounds >= 0, "negative wounds at end");
        return CompactHash(state);
    }

    static string CompactHash(TacticalEncounterState state)
    {
        var parts = new List<string>
        {
            state.Status,
            state.RoundNumber.ToString(),
            state.TurnIndex.ToString(),
            state.RngState.ToString(),
            state.Seed.ToString(),
            state.MapId,
            string.Join(",", state.InitiativeOrder),
        };
        foreach (var id in state.Combatants.Keys.OrderBy(k => k, StringComparer.Ordinal))
        {
            var c = state.Combatants[id];
            parts.Add($"{id}:{c.Wounds}:{c.X}:{c.Y}:{c.Alive}:{c.Dead}:{c.Ammo}:{c.HalfActionsLeft}:{c.CriticalDamage}");
        }
        var bytes = System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(string.Join("|", parts)));
        return Convert.ToHexString(bytes);
    }

    static void PlayPlayer(TacticalEncounterState state, LoopCombatant current, TurnOrderCatalog catalog, JsonElement maps)
    {
        var foes = state.Combatants.Values
            .Where(c => c.Faction != current.Faction && c.Alive && c.Wounds > 0 && !c.Dead)
            .OrderBy(c => c.Id, StringComparer.Ordinal)
            .ToList();
        if (foes.Count == 0)
        {
            TacticalLoop.ExecuteAction(state, "end_turn", catalog, maps);
            return;
        }
        var target = foes[0];
        var origin = state.Board.GetUnit(current.Id);
        var destUnit = state.Board.GetUnit(target.Id);
        var dist = TacticalGrid.ChebyshevDistance(origin.X, origin.Y, destUnit.X, destUnit.Y);
        var canShoot = current.WeaponRange > 1 && dist <= current.WeaponRange && !current.Jammed && !current.WeaponSpent
            && (dist <= 1 || TacticalGrid.HasLineOfSight(state.Board, origin.X, origin.Y, destUnit.X, destUnit.Y, maps));
        var canMelee = dist <= 1;
        if (current.HalfActionsLeft >= 1 && (canMelee || canShoot))
        {
            TacticalLoop.ExecuteAction(state, "standard_attack", catalog, maps, targetId: target.Id, reaction: "");
            if (state.Status == "active" && state.PendingReaction is null
                && TacticalLoop.CurrentCombatant(state)?.Id == current.Id
                && current.HalfActionsLeft >= 1 && current.Alive && current.Wounds > 0
                && target.Alive && target.Wounds > 0 && !target.Dead
                && (current.WeaponRange <= 1 || (!current.Jammed && !current.WeaponSpent)))
                TacticalLoop.ExecuteAction(state, "standard_attack", catalog, maps, targetId: target.Id, reaction: "");
        }
        else if (current.HalfActionsLeft >= 1)
        {
            var dest = StepToward(state, current, target, maps);
            if (dest is { } tile)
                TacticalLoop.ExecuteAction(state, "half_move", catalog, maps, destX: tile.X, destY: tile.Y);
        }
        if (state.Status == "active"
            && state.PendingReaction is null
            && TacticalLoop.CurrentCombatant(state)?.Id == current.Id)
            TacticalLoop.ExecuteAction(state, "end_turn", catalog, maps);
    }

    static (int X, int Y)? StepToward(TacticalEncounterState state, LoopCombatant current, LoopCombatant target, JsonElement maps)
    {
        var goal = state.Board.GetUnit(target.Id);
        var tiles = TacticalGrid.ReachableTiles(state.Board, current.Id, maps);
        (int X, int Y)? best = null;
        (int Dist, int Y, int X)? bestKey = null;
        var origin = state.Board.GetUnit(current.Id);
        foreach (var tile in tiles)
        {
            if (tile.X == origin.X && tile.Y == origin.Y) continue;
            var dist = TacticalGrid.ChebyshevDistance(tile.X, tile.Y, goal.X, goal.Y);
            var key = (dist, tile.Y, tile.X);
            if (bestKey is null || key.CompareTo(bestKey.Value) < 0)
            {
                bestKey = key;
                best = (tile.X, tile.Y);
            }
        }
        return best;
    }
}

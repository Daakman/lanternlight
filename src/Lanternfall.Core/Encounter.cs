using System.Text.Json;

namespace Lanternfall.Core;

/// <summary>State handed to a combat decider (GUI dialog / CLI prompts).
/// Mirrors the state dict in prototype.main.run_party_encounter.</summary>
public sealed class EncounterState
{
    public required Character Actor { get; init; }
    public required IReadOnlyList<Character> Players { get; init; }
    public required IReadOnlyList<Character> Enemies { get; init; }
    public required int Round { get; init; }
    public required List<JsonElement> Weapons { get; init; }
    public required IReadOnlyList<Character> LivingEnemies { get; init; }
    public required IReadOnlyList<Character> Allies { get; init; }
    public required HashSet<string> Dodging { get; init; }
    public required HashSet<string> Braced { get; init; }
}

/// <summary>A single combat decision: action is "attack", "brace", "dodge",
/// "feint", "chirurgy", or "fallback".</summary>
public sealed class CombatDecision
{
    public string Action { get; init; } = "attack";
    public string? WeaponId { get; init; }
    public Character? Target { get; init; }
    public bool Aim { get; init; }
    public Character? Ally { get; init; }
    public string FireMode { get; init; } = "single";
}

/// <summary>Result of a party encounter. Outcome is "won" (all hostiles
/// down), "lost" (all allies incapacitated), or "retreated" (every
/// standing ally withdrew while hostiles remained) — a retreat is not a
/// win, even though survivors walk away.</summary>
public sealed record EncounterOutcome(int Rounds, string Outcome);

/// <summary>Turn-based tactical combat. With a decider, every player action
/// is chosen by the caller (attack/weapon/target/aim, brace, dodge, feint,
/// chirurgy, fall back). Without one the fight is a scripted auto-fight
/// (first weapon, first target, +20 to hit) so demos stay reproducible.
/// Enemies pick the weakest living, non-withdrawn ally. Ported from
/// prototype.main.run_party_encounter.</summary>
public static class EncounterRunner
{
    public static List<JsonElement> PlayerWeapons(GameData data, Character character)
    {
        var weapons = data["weapons"].GetProperty("weapons");
        return weapons.EnumerateArray()
            .Where(w => character.Gear.Contains(w.GetProperty("id").GetString()!)).ToList();
    }

    public static string PickWeapon(Character character, GameData data)
    {
        var ids = new HashSet<string>(data["weapons"].GetProperty("weapons").EnumerateArray()
            .Select(w => w.GetProperty("id").GetString()!));
        foreach (var item in character.Gear)
            if (ids.Contains(item)) return item;
        return data["weapons"].GetProperty("weapons")[0].GetProperty("id").GetString()!;
    }

    private static string EnemyWeaponId(GameData data, Character actor)
    {
        var ids = new HashSet<string>(data["weapons"].GetProperty("weapons").EnumerateArray()
            .Select(w => w.GetProperty("id").GetString()!));
        return actor.Gear.FirstOrDefault(w => ids.Contains(w)) ?? "combat_stick";
    }

    private static CombatState CombatStateFor(Dictionary<Character, CombatState> states, Character actor)
    {
        if (!states.TryGetValue(actor, out var state))
        {
            state = new CombatState();
            states[actor] = state;
        }
        return state;
    }

    /// <summary>Live adventure combat: melee uses MeleeAttack; ranged uses
    /// RangedAttack so firing modes, ammo and jams apply. A jammed weapon
    /// is cleared instead of firing; an empty clip is reloaded instead of
    /// firing. Status is "attack", "cleared_jam", or "reloaded".</summary>
    public static (AttackResult? Result, string Status) ResolveLiveAttack(
        GameData data, IRng rng, Character attacker, Character defender, string weaponId,
        CombatState attackerState, CombatState? defenderState = null, int modifiers = 0,
        bool defenderDodges = false, int defenderModifier = 0, bool defenderBraced = false,
        string fireMode = "single")
    {
        var weapon = GameData.ById(data["weapons"].GetProperty("weapons"), weaponId, "weapon");
        if (weapon.GetProperty("type").GetString() == "ranged")
        {
            if (attackerState.IsJammed(weaponId))
            {
                Combat.ClearJam(attackerState, weaponId);
                return (null, "cleared_jam");
            }
            var capacity = Combat.WeaponClip(weapon);
            if (capacity > 0 && attackerState.AmmoInClip(weaponId, capacity) <= 0)
            {
                Combat.Reload(data, attackerState, weaponId);
                return (null, "reloaded");
            }
            return (Combat.RangedAttack(data, rng, attacker, defender, weaponId,
                attackerState, defenderState, fireMode, modifiers + defenderModifier,
                defenderDodges, defenderBraced), "attack");
        }
        return (Combat.MeleeAttack(data, rng, attacker, defender, weaponId,
            attackerState, defenderState, modifiers + defenderModifier,
            defenderDodges, defenderBraced), "attack");
    }

    private static string? LiveAttackStatusText(string status, string actorName, string targetName, string weaponId)
        => status switch
        {
            "cleared_jam" => $"  {actorName} clears a jam on {weaponId} instead of attacking {targetName}.",
            "reloaded" => $"  {actorName} reloads {weaponId} instead of attacking {targetName}.",
            _ => null,
        };

    private static string LiveAttackOutcome(AttackResult res)
        => res.Jammed ? "JAMMED" : res.EmptyClip ? "EMPTY" : res.Dodged ? "DODGED" : res.Hit ? "HIT" : "miss";

    public static EncounterOutcome RunPartyEncounter(GameData data, IRng rng,
        IReadOnlyList<Character> players, IReadOnlyList<Character> enemies,
        Func<EncounterState, CombatDecision?>? decider = null,
        bool surpriseFirstRound = false, Action<string>? report = null)
    {
        var manual = decider is not null;
        decider ??= state => new CombatDecision
        {
            Action = "attack", WeaponId = PickWeapon(state.Actor, data),
            Target = state.LivingEnemies[0], Aim = false,
        };
        report ??= Console.WriteLine;

        var dodging = new HashSet<string>();
        var braced = new HashSet<string>();
        var withdrawn = new HashSet<string>();
        var intimidated = new HashSet<string>();
        var combatStates = new Dictionary<Character, CombatState>();

        report("Facing: " + string.Join("; ", enemies.Select(e =>
            $"{e.Name} ({EnemyWeaponId(data, e)}, Wounds {e.MaxWounds})")) + ".");
        report("Your retinue: " + string.Join("; ", players.Select(pl => $"{pl.Name} (Wounds {pl.MaxWounds})")) + ".");

        var roundNo = 0;
        while (players.Any(pl => !pl.Incapacitated && !withdrawn.Contains(pl.Name))
            && enemies.Any(e => !e.Incapacitated))
        {
            roundNo++;
            intimidated.Clear(); // feints only last for the rest of the round
            var order = Combat.ResolveInitiative(rng, players.Concat(enemies));
            report($"\n-- Round {roundNo} -- initiative: {string.Join(", ", order.Select(c => c.Name))}"
                + (surpriseFirstRound && roundNo == 1 ? " (SURPRISE: hostiles miss this round)" : ""));

            foreach (var actor in order)
            {
                if (actor.Incapacitated || withdrawn.Contains(actor.Name)) continue;
                Combat.StartTurn(CombatStateFor(combatStates, actor));
                if (players.Contains(actor))
                {
                    braced.Remove(actor.Name); // a brace protects only until your next turn
                    var living = enemies.Where(e => !e.Incapacitated).ToList();
                    if (living.Count == 0) break;
                    var state = new EncounterState
                    {
                        Actor = actor, Players = players, Enemies = enemies, Round = roundNo,
                        Weapons = PlayerWeapons(data, actor), LivingEnemies = living,
                        Allies = players.Where(pl => !pl.Incapacitated && !withdrawn.Contains(pl.Name)).ToList(),
                        Dodging = new HashSet<string>(dodging), Braced = new HashSet<string>(braced),
                    };
                    CombatDecision decision;
                    try { decision = decider(state) ?? new CombatDecision(); }
                    catch { decision = new CombatDecision(); }
                    switch (decision.Action)
                    {
                        case "attack":
                        {
                            var target = decision.Target is not null && living.Contains(decision.Target) ? decision.Target : living[0];
                            var weaponId = decision.WeaponId;
                            if (weaponId is null || state.Weapons.All(w => w.GetProperty("id").GetString() != weaponId))
                                weaponId = PickWeapon(actor, data);
                            var (res, status) = ResolveLiveAttack(data, rng, actor, target, weaponId,
                                CombatStateFor(combatStates, actor),
                                CombatStateFor(combatStates, target),
                                modifiers: (manual ? 0 : 20) + (decision.Aim ? 10 : 0),
                                defenderDodges: !decision.Aim,
                                defenderBraced: braced.Contains(target.Name),
                                fireMode: decision.FireMode);
                            var skip = LiveAttackStatusText(status, actor.Name, target.Name, weaponId);
                            if (skip is not null)
                                report(skip);
                            else
                                report($"  {actor.Name} attacks {target.Name} [{weaponId}{(decision.Aim ? ", aimed" : "")}]" +
                                    $": roll {res!.TestRoll} vs {res.TestTarget} -> {LiveAttackOutcome(res)}" +
                                    (res.Hit ? $" damage {res.DamageDealt} (wounds {res.WoundsLost}, crit +{res.CriticalGained}, {target.Name} now {Math.Max(target.Wounds, 0)}/{target.MaxWounds} wounds)" : ""));
                            break;
                        }
                        case "brace":
                            braced.Add(actor.Name);
                            report($"  {actor.Name} braces: damage taken is halved until their next turn.");
                            break;
                        case "dodge":
                            dodging.Add(actor.Name);
                            report($"  {actor.Name} drops into a dodge stance: the next attack against them may be dodged.");
                            break;
                        case "feint":
                        {
                            var test = actor.SkillTest(data, rng, "intimidation", "hard");
                            report($"  {actor.Name} feints and shouts (Intimidation, hard): roll {test.Roll} vs {test.Target} -> " +
                                (test.Success ? "SUCCESS: hostiles hesitate (-10 to hit) for the rest of the round" : "FAILURE: no one is fooled"));
                            if (test.Success)
                                foreach (var e in enemies.Where(e => !e.Incapacitated)) intimidated.Add(e.Name);
                            break;
                        }
                        case "chirurgy":
                        {
                            var ally = decision.Ally is not null && state.Allies.Contains(decision.Ally) ? decision.Ally : state.Allies[0];
                            var test = actor.SkillTest(data, rng, "chirurgy", "hard");
                            if (test.Success && ally.Wounds < ally.MaxWounds)
                            {
                                ally.Wounds = Math.Min(ally.MaxWounds, ally.Wounds + 2);
                                report($"  {actor.Name} patches up {ally.Name} (Chirurgy, hard: roll {test.Roll} vs {test.Target}): +2 wounds (now {ally.Wounds}/{ally.MaxWounds}).");
                            }
                            else
                            {
                                report($"  {actor.Name} tries Chirurgy on {ally.Name} (hard: roll {test.Roll} vs {test.Target}) -> no effect.");
                            }
                            break;
                        }
                        case "fallback":
                            withdrawn.Add(actor.Name);
                            report($"  {actor.Name} falls back and withdraws from the fight.");
                            break;
                        default:
                            report($"  {actor.Name} hesitates and does nothing.");
                            break;
                    }
                }
                else
                {
                    if (surpriseFirstRound && roundNo == 1)
                    {
                        report($"  {actor.Name} is caught flat-footed and misses the surprise round.");
                        continue;
                    }
                    var livingPlayers = players.Where(pl => !pl.Incapacitated && !withdrawn.Contains(pl.Name)).ToList();
                    if (livingPlayers.Count == 0) break;
                    var target = livingPlayers.OrderBy(pl => pl.Wounds).First(); // weakest ally
                    var wasDodging = dodging.Contains(target.Name);
                    dodging.Remove(target.Name); // a dodge stance is spent on one attack
                    var enemyWeapon = EnemyWeaponId(data, actor);
                    var (res, status) = ResolveLiveAttack(data, rng, actor, target, enemyWeapon,
                        CombatStateFor(combatStates, actor),
                        CombatStateFor(combatStates, target),
                        defenderDodges: wasDodging,
                        defenderModifier: intimidated.Contains(actor.Name) ? -10 : 0,
                        defenderBraced: braced.Contains(target.Name));
                    if (braced.Contains(target.Name)) braced.Remove(target.Name);
                    var skip = LiveAttackStatusText(status, actor.Name, target.Name, enemyWeapon);
                    if (skip is not null)
                        report(skip);
                    else
                        report($"  {actor.Name} attacks {target.Name} (weakest ally): roll {res!.TestRoll} vs {res.TestTarget} " +
                            $"-> {LiveAttackOutcome(res)}" +
                            (res.Hit ? $" damage {res.DamageDealt} (wounds {res.WoundsLost}, crit +{res.CriticalGained}, {target.Name} now {Math.Max(target.Wounds, 0)}/{target.MaxWounds} wounds)" : ""));
                }
            }
        }
        var outcome = enemies.All(e => e.Incapacitated) ? "won"
            : players.All(pl => pl.Incapacitated) ? "lost"
            : "retreated"; // every standing ally withdrew; hostiles remain
        report("\nOutcome: " + (outcome == "won" ? "All hostiles down."
            : outcome == "lost" ? "All allies down." : "The retinue falls back."));
        return new EncounterOutcome(roundNo, outcome);
    }
}

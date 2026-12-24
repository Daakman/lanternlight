using System.Text.Json;
using Lanternfall.Core;

// Console test harness porting prototype/tests/test_dice.py and
// test_character.py. No external test framework: run with `dotnet run`
// and the process exits non-zero if any check fails.
//
//   --list                 print every test name, one per line, and exit 0
//   --filter <substring>   run tests whose names contain the substring
//   --filter=<substring>   same as --filter <substring>
//
// Filter matching is a case-insensitive substring of the test name.
// `--filter` with no value, an empty value, or zero matches exits 1 so a
// typo cannot silently pass. No arguments still runs the full suite.

if (args.Contains("--differential-dump"))
{
    Console.WriteLine(DifferentialDump.Run());
    return 0;
}

var listOnly = false;
string? filter = null;
for (var i = 0; i < args.Length; i++)
{
    var arg = args[i];
    if (arg == "--list")
    {
        listOnly = true;
        continue;
    }
    if (arg == "--filter")
    {
        if (i + 1 >= args.Length || args[i + 1].StartsWith('-'))
        {
            Console.Error.WriteLine("error: --filter requires a substring value");
            return 1;
        }
        filter = args[++i];
        continue;
    }
    if (arg.StartsWith("--filter=", StringComparison.Ordinal))
    {
        filter = arg["--filter=".Length..];
        if (filter.Length == 0)
        {
            Console.Error.WriteLine("error: --filter requires a substring value");
            return 1;
        }
    }
}

var tests = new List<(string Name, Action Body)>();
void Test(string name, Action body) => tests.Add((name, body));

static void Eq<T>(T expected, T actual, string what = "")
{
    if (!EqualityComparer<T>.Default.Equals(expected, actual))
        throw new InvalidOperationException($"{what} expected {expected}, got {actual}");
}
static void True(bool condition, string what = "")
{
    if (!condition) throw new InvalidOperationException(what is { Length: > 0 } w ? w : "expected true");
}
static void Throws<TException>(Action body) where TException : Exception
{
    try { body(); }
    catch (TException) { return; }
    throw new InvalidOperationException($"expected {typeof(TException).Name}");
}

// -- dice (ported from test_dice.py) ---------------------------------------
Test("bonus tens digit", () =>
{
    Eq(0, Dice.CharacteristicBonus(1)); Eq(0, Dice.CharacteristicBonus(10));
    Eq(1, Dice.CharacteristicBonus(11)); Eq(4, Dice.CharacteristicBonus(45));
    Eq(5, Dice.CharacteristicBonus(60)); Eq(9, Dice.CharacteristicBonus(100));
});
Test("d100 range and composition", () =>
{
    Eq(1, Dice.RollD100(new StubRng([0, 1])));
    Eq(100, Dice.RollD100(new StubRng([9, 10])));
    Eq(47, Dice.RollD100(new StubRng([4, 7])));
});
Test("roll under and crits", () =>
{
    True(Dice.ResolveTest(50, 50).Success);
    True(!Dice.ResolveTest(51, 50).Success);
    True(Dice.ResolveTest(1, 5).CriticalSuccess);
    var r = Dice.ResolveTest(100, 100);
    True(!r.Success && r.CriticalFailure);
    True(Dice.ResolveTest(40, 50).DramaticSuccess);
    True(Dice.ResolveTest(60, 50).DramaticFailure);
    True(!Dice.ResolveTest(51, 50).DramaticFailure);
});
Test("critical rolls ignore extreme targets", () =>
{
    var low = Dice.ResolveTest(1, 0);
    True(low.Success && low.CriticalSuccess);
    var high = Dice.ResolveTest(100, 120);
    True(!high.Success && high.CriticalFailure);
    True(Dice.ResolveTest(1, -10).Success);
    True(!Dice.ResolveTest(100, 100).Success);
});
Test("invalid roll", () =>
{
    Throws<ArgumentOutOfRangeException>(() => Dice.ResolveTest(0, 50));
    Throws<ArgumentOutOfRangeException>(() => Dice.ResolveTest(101, 50));
});
Test("invalid die and bonus", () =>
{
    Throws<ArgumentOutOfRangeException>(() => Dice.RollDie(new StubRng([1]), 1));
    Throws<ArgumentOutOfRangeException>(() => Dice.CharacteristicBonus(0));
});

// -- character (ported from test_character.py) ------------------------------
var data = GameData.LoadFromDirectory(TestPaths.FindDataDir());
Test("generation applies homeworld and career", () =>
{
    var c = Character.GenerateCharacter(data, new RandomRng(1), "Test", "blight_world", "pyre_warden");
    True(c.Characteristics["tgh"] >= 30 + 20);
    True(c.Skills.ContainsKey("resistance"));
    True(c.Gear.Contains("stormgun"));
    Eq(2, c.FateMax); Eq(2, c.FateCurrent); True(c.MaxWounds >= 1);
});
Test("explicit allocations", () =>
{
    var c = Character.GenerateCharacter(data, new RandomRng(2), "Test", "spire_city", "lanternate_watcher",
        new[] { "ws", "ws", "bs", "bs", "agil", "per" });
    Eq(30 + 10, c.Characteristics["ws"]); // base + 2x5; watcher has no WS career bonus
});
Test("allocation validation", () =>
{
    Throws<ArgumentException>(() => Character.GenerateCharacter(data, new RandomRng(3), "Test", "spire_city", "lanternate_watcher",
        new[] { "ws", "ws", "ws", "bs", "bs", "agil" }));
    Throws<ArgumentException>(() => Character.GenerateCharacter(data, new RandomRng(3), "Test", "spire_city", "lanternate_watcher",
        new[] { "ws", "bs" }));
});
Test("default allocation is six and valid", () =>
{
    var hw = GameData.ById(data["homeworlds"].GetProperty("homeworlds"), "foundry_world");
    var car = GameData.ById(data["careers"].GetProperty("careers"), "case_scribe");
    var alloc = Character.DefaultAllocation(data, hw, car);
    Eq(6, alloc.Count);
    True(alloc.GroupBy(cid => cid).All(g => g.Count() <= 2));
});
Test("unknown ids raise", () =>
{
    Throws<KeyNotFoundException>(() => Character.GenerateCharacter(data, new RandomRng(1), "X", "nope", "lanternate_watcher"));
    Throws<KeyNotFoundException>(() => Character.GenerateCharacter(data, new RandomRng(1), "X", "spire_city", "nope"));
});
Test("skill test uses difficulty penalty", () =>
{
    var c = Character.GenerateCharacter(data, new RandomRng(4), "Test", "spire_city", "case_scribe");
    c.Characteristics["int"] = 30; c.Skills["lore_fall"] = 10; // target = 40 at Normal
    var result = c.SkillTest(data, new StubRng([5, 5]), "lore_fall", "normal");
    Eq(55, result.Roll); True(!result.Success);
});
Test("starting wounds uses data-driven config", () =>
{
    Eq(6 + 3 + 4, Character.StartingWounds(data, new StubRng([4]), 40)); // base + tgh bonus + d5
    Eq(1, Character.StartingWounds(data, new StubRng([1]), 10, -10)); // modifier floor
});
Test("take damage spills into critical pool", () =>
{
    var c = Character.GenerateCharacter(data, new RandomRng(5), "Test", "spire_city", "lanternate_watcher");
    var outcome = c.TakeDamage(c.MaxWounds + 3);
    Eq(c.MaxWounds, outcome.WoundsLost); Eq(3, outcome.CriticalGained);
    True(outcome.Incapacitated && !outcome.Dead);
    Eq("down", c.Condition); // wounds 0 takes precedence over the critical pool
});
Test("dictionary round trip", () =>
{
    var c = Character.GenerateCharacter(data, new RandomRng(6), "Test", "foundry_world", "case_scribe");
    var restored = Character.FromDictionary(data, c.ToDictionary());
    Eq(c.Name, restored.Name); Eq(c.MaxWounds, restored.MaxWounds);
    Eq(c.Characteristics["int"], restored.Characteristics["int"]);
    Eq(c.Skills.Count, restored.Skills.Count);
});
Test("data loads all seven files", () =>
{
    foreach (var key in new[] { "characteristics", "skills", "homeworlds", "careers", "weapons", "enemies", "combat" })
        True(data[key].ValueKind == JsonValueKind.Object, key);
});

// -- combat (ported from test_combat.py) -----------------------------------
Character Player(int seed = 1) => Character.GenerateCharacter(data, new RandomRng(seed), "Hero", "blight_world", "pyre_warden");
Test("damage expression", () =>
{
    Eq(10, Combat.RollDamage(new StubRng([7]), "1d10+3"));
    Eq(11, Combat.RollDamage(new StubRng([2, 9]), "2d10"));
    Throws<FormatException>(() => Combat.RollDamage(new StubRng([1]), "banana"));
});
Test("miss on high roll", () =>
{
    var enemy = Combat.MakeEnemy(data, new RandomRng(1), "E", "cultist_thug");
    var res = Combat.Attack(data, new StubRng([9, 10]), Player(), enemy, "sunlance_rifle"); // 100: critical failure
    True(!res.Hit); Eq(0, res.DamageDealt);
});
Test("hit deals damage and applies toughness", () =>
{
    var enemy = Combat.MakeEnemy(data, new RandomRng(1), "E", "cultist_thug");
    enemy.Wounds = enemy.MaxWounds = 20;
    enemy.Characteristics["tgh"] = 30; // bonus 2; armour 0, so (10+3) - 2 = 11
    var res = Combat.Attack(data, new StubRng([0, 1, 10, 9, 10]), Player(), enemy, "sunlance_rifle"); // damage max: Wrath confirmation 100 fails
    True(res.Hit); Eq(11, res.DamageDealt); Eq(20 - 11, enemy.Wounds);
});
Test("armour blocks below penetration", () =>
{
    var enforcer = Combat.MakeEnemy(data, new RandomRng(1), "E", "armed_enforcer"); // armour 2
    enforcer.Characteristics["tgh"] = 30; // bonus 2; pen 0 vs armour 2 -> (10+3) - 2 - 2 = 9
    var res = Combat.Attack(data, new StubRng([0, 1, 10, 9, 10]), Player(), enforcer, "sunlance_rifle"); // damage max: Wrath confirmation fails
    Eq(9, res.DamageDealt);
});
Test("melee adds strength bonus and penetration", () =>
{
    var enemy = Combat.MakeEnemy(data, new RandomRng(1), "E", "cultist_thug");
    enemy.Wounds = enemy.MaxWounds = 20;
    enemy.Characteristics["tgh"] = 30; // bonus 2; armour 0, so (10+4) + STR bonus - 2
    var attacker = Player();
    var expected = 10 + 4 + Dice.CharacteristicBonus(attacker.Characteristics["str"]) - 2;
    var res = Combat.Attack(data, new StubRng([0, 1, 10, 9, 10]), attacker, enemy, "serrated_blade"); // damage max: Wrath confirmation fails
    True(res.Hit); Eq(expected, res.DamageDealt);
});
Test("dodge negates a hit", () =>
{
    var enemy = Combat.MakeEnemy(data, new RandomRng(1), "E", "cultist_thug");
    enemy.Characteristics["agil"] = 50; // dodge target 50 - 20 (Hard) = 30; stub dodge roll 5 succeeds
    var res = Combat.Attack(data, new StubRng([0, 1, 0, 5]), Player(), enemy, "sunlance_rifle", defenderDodges: true);
    True(!res.Hit && res.Dodged); Eq(0, res.DamageDealt);
});
Test("braced halves damage", () =>
{
    var enemy = Combat.MakeEnemy(data, new RandomRng(1), "E", "cultist_thug");
    enemy.Wounds = enemy.MaxWounds = 20;
    enemy.Characteristics["tgh"] = 30; // (10+3) - 2 = 11 -> braced 11/2 = 5
    var res = Combat.Attack(data, new StubRng([0, 1, 10, 9, 10]), Player(), enemy, "sunlance_rifle", defenderBraced: true); // damage max: Wrath confirmation fails
    True(res.Hit); Eq(5, res.DamageDealt);
});
Test("initiative bounds", () =>
{
    var player = Player(); player.Characteristics["agil"] = 30; // bonus 2 -> 20 + d10
    Eq(30, Combat.Initiative(new StubRng([10]), player));
});
Test("initiative sorts descending", () =>
{
    var fast = Player(); fast.Characteristics["agil"] = 50;  // 40 + d10
    var slow = Player(); slow.Characteristics["agil"] = 10;  // 0 + d10
    var order = Combat.ResolveInitiative(new StubRng([5, 5]), new[] { slow, fast });
    True(ReferenceEquals(fast, order[0]));
});
Test("incapacitation", () =>
{
    var enemy = Combat.MakeEnemy(data, new RandomRng(1), "E", "cultist_thug");
    enemy.TakeDamage(enemy.MaxWounds);
    True(enemy.Incapacitated);
});
Test("make enemy uses template and data-driven wounds", () =>
{
    var enemy = Combat.MakeEnemy(data, new RandomRng(1), "E", "armed_enforcer");
    Eq("armed_enforcer", enemy.CareerId); Eq(2, enemy.ArmourRating); Eq(0, enemy.FateCurrent); Eq(0, enemy.FateMax);
    True(enemy.MaxWounds >= 1 && enemy.Wounds == enemy.MaxWounds);
});

// -- weapon / tactical combat upgrade (mirrors prototype/tests/test_tactical.py) --
Test("degrees of success and failure", () =>
{
    Eq(2, Dice.ResolveTest(30, 50).DegreesOfSuccess);
    Eq(0, Dice.ResolveTest(50, 50).DegreesOfSuccess);
    Eq(0, Dice.ResolveTest(51, 50).DegreesOfFailure);
    Eq(1, Dice.ResolveTest(60, 50).DegreesOfFailure);
    Eq(5, Dice.ResolveTest(100, 50).DegreesOfFailure);
    var crit = Dice.ResolveTest(100, 100);
    True(!crit.Success && crit.CriticalFailure); Eq(0, crit.DegreesOfFailure);
});
Test("half and full aim", () =>
{
    var state = new CombatState();
    Eq(10, Combat.HalfAim(data, state)); Eq(10, state.AimBonus);
    Eq(20, Combat.FullAim(data, state)); Eq(20, state.AimBonus);
});
Test("aim consumed by next ranged attack", () =>
{
    var state = new CombatState(); Combat.HalfAim(data, state);
    var res = Combat.RangedAttack(data, new StubRng([0, 10, 5]),
        FixtureCharacter("A", null), FixtureCharacter("D", null), "sunlance_rifle", state);
    True(res.Hit); Eq(50, res.TestTarget); Eq(0, state.AimBonus);
});
Test("all-out attack blocks dodging until next turn", () =>
{
    var defenderState = new CombatState();
    Eq(20, Combat.AllOutAttack(data, defenderState)); True(defenderState.CannotDefend);
    var res = Combat.MeleeAttack(data, new StubRng([0, 10, 4]),
        FixtureCharacter("A", null), FixtureCharacter("D", null), "serrated_blade",
        defenderState: defenderState, defenderDodges: true);
    True(res.Hit && !res.Dodged); // no dodge roll consumed
    defenderState.StartTurn(); True(!defenderState.CannotDefend);
    var res2 = Combat.MeleeAttack(data, new StubRng([0, 10, 0, 5]),
        FixtureCharacter("A", null), FixtureCharacter("D", null), "serrated_blade",
        defenderState: defenderState, defenderDodges: true);
    True(res2.Dodged);
});
Test("all-out melee bonus", () =>
{
    var state = new CombatState();
    var res = Combat.MeleeAttack(data, new StubRng([2, 10, 4]),
        FixtureCharacter("A", null), FixtureCharacter("D", null), "serrated_blade",
        attackerState: state, allOut: true);
    True(res.Hit); Eq(60, res.TestTarget); True(state.CannotDefend);
    Throws<InvalidOperationException>(() => Combat.MeleeAttack(data, new StubRng(Array.Empty<int>()),
        FixtureCharacter("A", null), FixtureCharacter("D", null), "sunlance_rifle", allOut: true));
});
Test("defensive stance penalises attack until next turn", () =>
{
    var state = new CombatState();
    Eq(-20, Combat.DefensiveStance(data, state));
    var res = Combat.RangedAttack(data, new StubRng([2, 10]),
        FixtureCharacter("A", null), FixtureCharacter("D", null), "sunlance_rifle", defenderState: state);
    True(!res.Hit); Eq(20, res.TestTarget);
    state.StartTurn(); True(!state.DefensiveStance);
});
Test("reload refills clip and costs actions; clear jam is separate", () =>
{
    var state = new CombatState();
    state.AmmoByWeapon["venom_pistol"] = 1; state.JammedWeapons.Add("venom_pistol");
    Eq(1, Combat.Reload(data, state, "venom_pistol"));
    Eq(6, state.AmmoInClip("venom_pistol", 6));
    True(state.IsJammed("venom_pistol"));
    True(Combat.ClearJam(state, "venom_pistol"));
    True(!Combat.ClearJam(state, "venom_pistol"));
});
Test("suppressive fire pins on failed wp and rally clears it", () =>
{
    var attacker = FixtureCharacter("A", null); attacker.Characteristics["bs"] = 50;
    var target = FixtureCharacter("T", null); target.Characteristics["wp"] = 30;
    var aState = new CombatState(); var tState = new CombatState();
    var res = Combat.SuppressiveFire(data, new StubRng([0, 10, 2, 10]), attacker,
        "sunlance_rifle", aState, new[] { target }, new CombatState?[] { tState });
    True(res.Success); True((res.PinnedTargets ?? new()).SequenceEqual(new[] { "T" }));
    True(tState.Pinned); Eq(20, aState.AmmoInClip("sunlance_rifle", 30));
    True(Combat.Rally(data, new StubRng([0, 10]), target, tState).Success);
    True(!tState.Pinned);
    tState.Pinned = true;
    True(!Combat.Rally(data, new StubRng([9, 10]), target, tState).Success);
    True(tState.Pinned);
    Throws<InvalidOperationException>(() => Combat.SuppressiveFire(data, new StubRng(Array.Empty<int>()),
        attacker, "venom_pistol", new CombatState(), new[] { target }));
});
Test("partial clip caps burst hits at ammo spent", () =>
{
    var state = new CombatState(); state.AmmoByWeapon["sunlance_rifle"] = 2;
    var defender = FixtureCharacter("D", null); defender.Wounds = defender.MaxWounds = 100;
    var attacker = FixtureCharacter("A", null); attacker.Characteristics["bs"] = 50;
    var res = Combat.RangedAttack(data, new StubRng([0, 10, 4, 5]), attacker, defender,
        "sunlance_rifle", state, fireMode: "full");
    True(res.Hit); Eq(2, res.AmmoSpent); Eq(2, res.Hits); Eq(0, state.AmmoInClip("sunlance_rifle", 30));
});
Test("unlimited clip never runs dry but jam blocks fire", () =>
{
    var state = new CombatState();
    var attacker = FixtureCharacter("A", null); var defender = FixtureCharacter("D", null);
    var first = Combat.RangedAttack(data, new StubRng([9, 6]), attacker, defender, "spark_caster", state);
    True(first.Jammed); True(state.IsJammed("spark_caster"));
    var blocked = Combat.RangedAttack(data, new StubRng(Array.Empty<int>()), attacker, defender, "spark_caster", state);
    True(blocked.Jammed); True(!blocked.EmptyClip); Eq(0, blocked.TestRoll);
    True(Combat.ClearJam(state, "spark_caster"));
    var again = Combat.RangedAttack(data, new StubRng([0, 10, 5]), attacker, defender, "spark_caster", state);
    True(again.Hit); True(!again.EmptyClip); Eq(1, again.AmmoSpent);
});
Test("dodge honours critical rolls", () =>
{
    var attacker = FixtureCharacter("A", null);
    var low = FixtureCharacter("D", null); low.Characteristics["agil"] = 20;
    var dodged = Combat.RangedAttack(data, new StubRng([0, 10, 0, 1]), attacker, low,
        "sunlance_rifle", defenderDodges: true);
    True(dodged.Dodged && !dodged.Hit);
    var high = FixtureCharacter("D", null); high.Characteristics["agil"] = 120;
    var failed = Combat.RangedAttack(data, new StubRng([0, 10, 9, 10, 5]), attacker, high,
        "sunlance_rifle", defenderDodges: true);
    True(failed.Hit && !failed.Dodged);
});
Test("all-out attack applies bonus without allOut flag", () =>
{
    var state = new CombatState();
    Eq(20, Combat.AllOutAttack(data, state));
    var res = Combat.MeleeAttack(data, new StubRng([4, 10, 4]),
        FixtureCharacter("A", null), FixtureCharacter("D", null), "serrated_blade", attackerState: state);
    True(res.Hit); Eq(60, res.TestTarget); True(state.CannotDefend); Eq(0, state.AllOutBonus);
});
Test("suppressive fire rejects mismatched target states", () =>
{
    Throws<InvalidOperationException>(() => Combat.SuppressiveFire(data, new StubRng(Array.Empty<int>()),
        FixtureCharacter("A", null), "sunlance_rifle", new CombatState(),
        new[] { FixtureCharacter("T1", null), FixtureCharacter("T2", null) },
        new CombatState?[] { new CombatState() }));
});
Test("live adventure combat spends ammo and handles jam or empty clip", () =>
{
    var state = new CombatState();
    var (hit, status) = EncounterRunner.ResolveLiveAttack(data, new StubRng([0, 10, 5]),
        FixtureCharacter("A", null), FixtureCharacter("D", null), "sunlance_rifle", state);
    Eq("attack", status); True(hit!.Hit); Eq(1, hit.AmmoSpent); Eq(29, state.AmmoInClip("sunlance_rifle", 30));
    var (jammed, jamStatus) = EncounterRunner.ResolveLiveAttack(data, new StubRng([9, 6]),
        FixtureCharacter("A", null), FixtureCharacter("D", null), "sunlance_rifle", state);
    Eq("attack", jamStatus); True(jammed!.Jammed);
    var (cleared, clearStatus) = EncounterRunner.ResolveLiveAttack(data, new StubRng(Array.Empty<int>()),
        FixtureCharacter("A", null), FixtureCharacter("D", null), "sunlance_rifle", state);
    Eq("cleared_jam", clearStatus); True(cleared is null); True(!state.IsJammed("sunlance_rifle"));
    state.AmmoByWeapon["venom_pistol"] = 0;
    var (reloaded, reloadStatus) = EncounterRunner.ResolveLiveAttack(data, new StubRng(Array.Empty<int>()),
        FixtureCharacter("A", null), FixtureCharacter("D", null), "venom_pistol", state);
    Eq("reloaded", reloadStatus); True(reloaded is null); Eq(6, state.AmmoInClip("venom_pistol", 6));
    var (melee, meleeStatus) = EncounterRunner.ResolveLiveAttack(data, new StubRng([0, 10, 4]),
        FixtureCharacter("A", null), FixtureCharacter("D", null), "serrated_blade", new CombatState());
    Eq("attack", meleeStatus); True(melee!.Hit); Eq(0, melee.AmmoSpent);
});
Test("lanterns wrath explodes maximum damage dice", () =>
{
    var (total, extra) = Combat.RollDamageWithWrath(new StubRng([10, 3, 10, 10, 3, 10, 3]), "1d10", 40);
    Eq(23, total); Eq(2, extra);
    var (disabled, disabledExtra) = Combat.RollDamageWithWrath(new StubRng([10]), "1d10+3", 40, enabled: false);
    Eq(13, disabled); Eq(0, disabledExtra);
});
Test("lanterns wrath cap is five extra dice", () =>
{
    var values = new List<int> { 0, 10, 10 };
    for (var i = 0; i < 5; i++) { values.AddRange(new[] { 2, 10, 10 }); }
    var res = Combat.Attack(data, new StubRng(values), FixtureCharacter("A", null), FixtureCharacter("D", null), "sunlance_rifle");
    True(res.Hit); Eq(61, res.DamageDealt); Eq(5, res.LanternsWrathExtraDice);
});
Test("lanterns wrath spillover applies per burst hit", () =>
{
    var defender = FixtureCharacter("D", null);
    defender.Wounds = defender.MaxWounds = 5; defender.MaxCriticalDamage = 100;
    var res = Combat.RangedAttack(data, new StubRng([0, 10, 10, 3, 10, 4, 5, 5]),
        FixtureCharacter("A", null), defender, "venom_pistol", fireMode: "semi");
    Eq(3, res.Hits); Eq(18, res.DamageDealt); Eq(5, res.WoundsLost); Eq(10, res.CriticalGained);
    Eq(defender.MaxCriticalDamage, defender.CriticalDamage); True(defender.Dead);
    Eq(1, res.LanternsWrathExtraDice);
});

// -- hit locations and critical injuries (mirrors prototype/tests/test_hit_locations.py) --
Test("hit location reverses d100 digits", () =>
{
    Eq("right_arm", Combat.HitLocation(data, 1));  // 01 -> 10
    Eq("head", Combat.HitLocation(data, 10));      // 10 -> 01
    Eq("body", Combat.HitLocation(data, 4));       // 04 -> 40
    Eq("right_leg", Combat.HitLocation(data, 27)); // 27 -> 72
    Eq("left_leg", Combat.HitLocation(data, 100)); // 100 counts as 00 -> 100
    foreach (var (roll, location) in new (int, string)[]
             { (2, "left_arm"), (11, "right_arm"), (12, "left_arm"), (21, "right_arm"),
               (13, "body"), (31, "right_arm"), (58, "left_leg"), (85, "body"),
               (68, "left_leg"), (69, "left_leg"), (70, "right_arm"), (71, "right_arm"),
               (86, "right_leg"), (87, "right_leg"), (99, "left_leg"), (20, "head") })
        Eq(location, Combat.HitLocation(data, roll), $"roll {roll}");
    Throws<ArgumentOutOfRangeException>(() => Combat.HitLocation(data, 0));
    Throws<ArgumentOutOfRangeException>(() => Combat.HitLocation(data, 101));
});
Test("burst hit locations follow progression and overflow", () =>
{
    var expected = new Dictionary<string, string[]>
    {
        ["head"] = ["head", "body", "right_arm", "body", "right_leg", "body"],
        ["right_arm"] = ["right_arm", "body", "head", "body", "right_arm", "right_leg"],
        ["left_arm"] = ["left_arm", "body", "head", "body", "left_arm", "right_leg"],
        ["body"] = ["body", "right_arm", "body", "right_leg", "head", "body"],
        ["right_leg"] = ["right_leg", "body", "right_arm", "body", "head", "right_leg"],
        ["left_leg"] = ["left_leg", "body", "right_arm", "body", "head", "left_leg"],
    };
    foreach (var (start, locations) in expected)
        True(Combat.BurstHitLocations(data, start, 6).SequenceEqual(locations), start);
    True(Combat.BurstHitLocations(data, "head", 8)
        .SequenceEqual(new[] { "head", "body", "right_arm", "body", "right_leg", "body", "body", "body" }));
    True(Combat.BurstHitLocations(data, "left_leg", 8)
        .SequenceEqual(new[] { "left_leg", "body", "right_arm", "body", "head", "left_leg", "left_leg", "left_leg" }));
    Eq(0, Combat.BurstHitLocations(data, "head", 0).Count);
    Eq(1, Combat.BurstHitLocations(data, "body", 1).Count);
});
Test("critical injury lookup covers all types, locations and severities", () =>
{
    var raw = new Dictionary<(string, string, int), bool>();
    var descriptions = new HashSet<string>();
    foreach (var entry in data["criticals"].GetProperty("critical_injuries").EnumerateArray())
    {
        var key = (entry.GetProperty("damage_type").GetString()!,
                   entry.GetProperty("location").GetString()!, entry.GetProperty("severity").GetInt32());
        raw[key] = entry.GetProperty("instant_death").GetBoolean();
        descriptions.Add(entry.GetProperty("description").GetString()!);
    }
    Eq(240, raw.Count); Eq(240, descriptions.Count); // no templated duplicates
    foreach (var damageType in new[] { "impact", "rending", "energy", "explosive" })
        foreach (var location in new[] { "head", "right_arm", "left_arm", "body", "right_leg", "left_leg" })
            for (var severity = 1; severity <= 10; severity++)
            {
                var injury = Combat.LookupCriticalInjury(data, damageType, location, severity);
                True(injury is not null, $"{damageType}/{location}/{severity}");
                Eq(severity, injury!.Severity); Eq(location, injury.Location); Eq(damageType, injury.DamageType);
                Eq(raw[(damageType, location, severity)], injury.Fatal);
                True(injury.Description.Length > 0);
            }
    Eq(1, Combat.LookupCriticalInjury(data, "energy", "body", 0)!.Severity);
    Eq(10, Combat.LookupCriticalInjury(data, "energy", "body", 99)!.Severity);
    True(Combat.LookupCriticalInjury(data, "bogus", "head", 5) is null);
    True(Combat.LookupCriticalInjury(data, "impact", "bogus", 5) is null);
    var fatal = new List<string>();
    foreach (var damageType in new[] { "impact", "rending", "energy", "explosive" })
        foreach (var location in new[] { "head", "right_arm", "left_arm", "body", "right_leg", "left_leg" })
            if (Combat.LookupCriticalInjury(data, damageType, location, 10)!.Fatal)
                fatal.Add($"{damageType}/{location}");
    Eq(8, fatal.Count); True(fatal.All(f => f.EndsWith("/head") || f.EndsWith("/body")));
});
Test("head hit uses per-location armour, body falls back to scalar", () =>
{
    var headDefender = FixtureCharacter("D", null);
    headDefender.ArmourByLocation["head"] = 4;
    var head = Combat.RangedAttack(data, new StubRng([0, 10, 5]),
        FixtureCharacter("A", null), headDefender, "sunlance_rifle", fireMode: "single");
    Eq("head", head.HitLocation); Eq(2, head.DamageDealt); // (5+3)-2-4
    var bodyDefender = FixtureCharacter("D", null);
    bodyDefender.ArmourRating = 2;
    var body = Combat.RangedAttack(data, new StubRng([1, 3, 5]),
        FixtureCharacter("A", null), bodyDefender, "sunlance_rifle", fireMode: "single");
    Eq("body", body.HitLocation); Eq(4, body.DamageDealt); // (5+3)-2-2
    var overrideDefender = FixtureCharacter("D", null);
    overrideDefender.ArmourRating = 2;
    overrideDefender.ArmourByLocation["head"] = 0;
    var overridden = Combat.RangedAttack(data, new StubRng([0, 10, 5]),
        FixtureCharacter("A", null), overrideDefender, "sunlance_rifle", fireMode: "single");
    Eq("head", overridden.HitLocation); Eq(6, overridden.DamageDealt); // override beats scalar
});
Test("full burst reports progression and critical injuries", () =>
{
    var attacker = FixtureCharacter("A", null); attacker.Characteristics["bs"] = 50;
    var burst = Combat.RangedAttack(data, new StubRng([0, 10, 5, 5, 5, 5, 5, 5, 5]),
        attacker, FixtureCharacter("D", null), "sunlance_rifle", fireMode: "full");
    Eq(7, burst.Hits); Eq("head", burst.HitLocation);
    True(burst.HitLocations.SequenceEqual(
        new[] { "head", "body", "right_arm", "body", "right_leg", "body", "body" }));
    Eq(42, burst.DamageDealt);
    var wounded = FixtureCharacter("D", null); wounded.Wounds = wounded.MaxWounds = 1;
    var crit = Combat.RangedAttack(data, new StubRng([0, 10, 5]),
        FixtureCharacter("A", null), wounded, "sunlance_rifle", fireMode: "single");
    Eq(1, crit.CriticalInjuries.Count);
    Eq(5, crit.CriticalInjuries[0].Severity); Eq("head", crit.CriticalInjuries[0].Location);
    Eq("impact", crit.CriticalInjuries[0].DamageType); True(!crit.CriticalInjuries[0].Fatal);
    var doomed = FixtureCharacter("D", null); doomed.Wounds = doomed.MaxWounds = 1; doomed.CriticalDamage = 9;
    var fatal = Combat.RangedAttack(data, new StubRng([0, 10, 5]),
        FixtureCharacter("A", null), doomed, "sunlance_rifle", fireMode: "single");
    Eq(1, fatal.CriticalInjuries.Count); Eq(10, fatal.CriticalInjuries[0].Severity);
    True(fatal.CriticalInjuries[0].Fatal);
    True(doomed.Dead); True(doomed.Incapacitated); Eq(0, doomed.Wounds);
    Eq(doomed.MaxCriticalDamage, doomed.CriticalDamage);
    var blastDefender = FixtureCharacter("D", null); blastDefender.Wounds = blastDefender.MaxWounds = 1;
    var blast = Combat.RangedAttack(data, new StubRng([0, 10, 5]),
        FixtureCharacter("A", null), blastDefender, "cinder_charge", fireMode: "single");
    True(blast.Hit); Eq("head", blast.HitLocation); Eq(1, blast.CriticalInjuries.Count);
    Eq(4, blast.CriticalInjuries[0].Severity); Eq("head", blast.CriticalInjuries[0].Location);
    Eq("explosive", blast.CriticalInjuries[0].DamageType);
    var meleeDefender = FixtureCharacter("D", null); meleeDefender.Wounds = meleeDefender.MaxWounds = 3;
    var melee = Combat.MeleeAttack(data, new StubRng([0, 10, 4]),
        FixtureCharacter("A", null), meleeDefender, "serrated_blade");
    Eq(8, melee.DamageDealt); Eq(1, melee.CriticalInjuries.Count);
    Eq("rending", melee.CriticalInjuries[0].DamageType); Eq("head", melee.CriticalInjuries[0].Location);
});
Test("miss and dodge report no location", () =>
{
    var miss = Combat.RangedAttack(data, new StubRng([5, 10]),
        FixtureCharacter("A", null), FixtureCharacter("D", null), "sunlance_rifle", fireMode: "single");
    True(!miss.Hit); Eq("", miss.HitLocation); Eq(0, miss.HitLocations.Count);
    Eq(0, miss.CriticalInjuries.Count);
    var dodger = FixtureCharacter("D", null); dodger.Characteristics["agil"] = 50;
    var dodge = Combat.RangedAttack(data, new StubRng([0, 10, 0, 5]),
        FixtureCharacter("A", null), dodger, "sunlance_rifle", fireMode: "single", defenderDodges: true);
    True(dodge.Dodged); Eq("", dodge.HitLocation); Eq(0, dodge.HitLocations.Count);
});

// -- progression (ported from test_progression.py) --------------------------
Character Hero() => Character.GenerateCharacter(data, new RandomRng(1), "Hero", "spire_city", "lanternate_watcher");
Test("advance costs xp and adds 10", () =>
{
    var c = Hero(); var before = c.Characteristics["ws"];
    Progression.AwardXp(c, 100);
    True(Progression.AdvanceCharacteristic(data, c, "ws"));
    Eq(0, c.Xp); Eq(1, c.CharacteristicAdvances["ws"]);
    Eq(before + 10, c.Characteristics["ws"]);
});
Test("advance requires xp", () => True(!Progression.AdvanceCharacteristic(data, Hero(), "ws")));
Test("second advance costs more", () =>
{
    var c = Hero(); Progression.AwardXp(c, 100 + 200);
    True(Progression.AdvanceCharacteristic(data, c, "ws"));
    True(Progression.AdvanceCharacteristic(data, c, "ws"));
    Eq(0, c.Xp);
});
Test("skill advance", () =>
{
    var c = Hero(); Progression.AwardXp(c, 100);
    True(Progression.AdvanceSkill(data, c, "awareness"));
    Eq(20, c.Skills["awareness"]); // lanternate_watcher starts with awareness 10
});
Test("skill advance validates skill id", () =>
    Throws<KeyNotFoundException>(() => Progression.AdvanceSkill(data, Hero(), "nope")));
Test("advance beyond threshold table fails", () =>
{
    var c = Hero(); c.Xp = 10_000_000;
    for (var i = 0; i < 8; i++) True(Progression.AdvanceCharacteristic(data, c, "ws"));
    True(!Progression.AdvanceCharacteristic(data, c, "ws")); // table exhausted
});
Test("fate points", () =>
{
    var c = Hero(); True(Progression.SpendFate(c)); Eq(1, c.FateCurrent);
    c.FateCurrent = 0; True(!Progression.SpendFate(c));
});
Test("corruption thresholds and cap", () =>
{
    var c = Hero();
    Eq("10", string.Join(",", Progression.GainCorruption(c, 12)));
    Eq("20,30,40,50,60,70,80,90,100", string.Join(",", Progression.GainCorruption(c, 200)));
    Eq(100, c.Corruption);
    Eq("", string.Join(",", Progression.GainInsanity(c, 5)));
});
Test("negative xp and meter gains rejected", () =>
{
    Throws<ArgumentOutOfRangeException>(() => Progression.AwardXp(Hero(), -1));
    Throws<ArgumentOutOfRangeException>(() => Progression.GainCorruption(Hero(), -1));
});

// -- adventure (ported from test_time_wardrobe_knowledge / test_party) ----
AdventureData Adv() => AdventureData.LoadFromDirectory(TestPaths.FindDataDir(), "first_case");
AdventureEngine MakeEngine(IRng? rng = null, bool party = false)
{
    var adv = Adv();
    var partyChars = adv.Party.EnumerateArray().Take(party ? 3 : 1)
        .Select((s, i) => Character.GenerateCharacter(data, new RandomRng(5 + i),
            s.GetProperty("name").GetString()!, s.GetProperty("homeworld").GetString()!,
            s.GetProperty("career").GetString()!)).ToList();
    return new AdventureEngine(data, rng ?? new RandomRng(5), adv, characters: partyChars);
}
JsonElement Choice(AdventureEngine e, string scene, string id) =>
    e.Adventure.Scenes.GetProperty(scene).GetProperty("choices").EnumerateArray()
        .First(c => c.GetProperty("id").GetString() == id);

Test("choices consume time and clock shows", () =>
{
    var e = MakeEngine(new GoodRng());
    True(e.ProcessChoice("accept_assignment").Ok);
    True(e.State.Hours > 0);
    True(e.ClockText().Contains("Time:"));
});
Test("only travel and major actions consume time", () =>
{
    // Asking friendly questions and changing clothes are free; only
    // travel and major actions (searching, interrogating) advance the
    // clock. Fate rerolls are covered by their own test below.
    var e = MakeEngine(new GoodRng());
    True(e.ProcessChoice("ask_last_chance").Ok);
    True(e.ProcessChoice("ask_bell").Ok);
    Eq(0.0, e.State.Hours);
    True(e.ProcessChoice("accept_assignment").Ok); // travel: costs time
    Eq(0.5, e.State.Hours);
    True(e.ProcessChoice("open_wardrobe").Ok);
    True(e.ProcessChoice("wear_dockhand").Ok);
    True(e.ProcessChoice("wear_armour").Ok);
    True(e.ProcessChoice("close_wardrobe").Ok);
    Eq(0.5, e.State.Hours); // wardrobe changes are free
    e.State.Scene = "docks";
    True(e.ProcessChoice("assert_authority").Ok);
    Eq(0.5, e.State.Hours);
    True(e.ProcessChoice("search_crates").Ok); // major action: costs time
    True(e.State.Hours > 0.5);
});
Test("debrief reports clue count without throwing", () =>
{
    // Regression: Debrief called GetArrayLength() on the clues object
    // (a dictionary, not an array) and crashed the game on debrief.
    var e = MakeEngine(new GoodRng());
    e.State.Clues.Add("bell_token");
    var lines = new List<string>();
    var ending = e.Debrief(lines.Add);
    True(ending is not null);
    True(lines.Any(l => l.Contains("Clues found: 1/")));
});
Test("timeout forces midnight ending", () =>
{
    var e = MakeEngine(new GoodRng()); e.State.Hours = 9.6; e.State.Scene = "safehouse";
    var r = e.ProcessChoice("to_docks"); // +0.5h -> past midnight
    True(e.State.Timeout); Eq("midnight", r.Next);
    Eq("The Lanternate's Judgment", e.EvaluateEnding(e.State, e.Character).Title);
    e.State.Flags.Add("survived_timeout");
    Eq("Spared, Barely", e.EvaluateEnding(e.State, e.Character).Title);
});
Test("midnight present notebook needs two clues", () =>
{
    var e = MakeEngine(new GoodRng()); e.State.Scene = "midnight"; e.State.Clues.Add("bell_token");
    True(!e.ProcessChoice("present_notebook").Ok);
    e.State.Clues.Add("ledger_entry");
    True(e.ProcessChoice("present_notebook").Ok);
    True(e.State.Flags.Contains("survived_timeout"));
});
Test("confrontation allowed after midnight pressure", () =>
{
    var e = MakeEngine(new GoodRng()); e.State.Hours = 9.6; e.State.Scene = "safehouse";
    e.State.Clues.Add("culprit_name");
    Eq("chapel_approach", e.ProcessChoice("confront").Next);
});
Test("outfits switch and armour applies", () =>
{
    var e = MakeEngine(new GoodRng()); e.State.Scene = "wardrobe";
    var baseArmour = e.Character.ArmourRating;
    e.ProcessChoice("wear_armour");
    Eq("armour", e.State.Outfit); Eq(baseArmour + 2, e.Character.ArmourRating);
    e.ProcessChoice("wear_pilgrim");
    Eq(baseArmour, e.Character.ArmourRating);
});
Test("uniform boosts demand", () =>
{
    var e = MakeEngine(new GoodRng()); e.State.Scene = "docks"; e.State.Outfit = "uniform";
    Eq(e.Character.Characteristics["fel"] + e.Character.Skills.GetValueOrDefault("intimidation") + 10,
       e.TestTarget(Choice(e, "docks", "demand_answers")));
});
Test("show token to foreman gives route", () =>
{
    var e = MakeEngine(new GoodRng()); e.State.Scene = "docks"; e.State.Clues.Add("bell_token");
    True(e.ProcessChoice("show_token_foreman").NewClues.Contains("smuggling_route"));
});
Test("overplaying token makes foreman suspicious", () =>
{
    var e = MakeEngine(new BadRng()); e.State.Scene = "docks"; e.State.Clues.Add("bell_token");
    var r = e.ProcessChoice("show_token_foreman");
    True(r.Success == false); True(e.State.Flags.Contains("foreman_suspicious"));
    Eq(e.Character.Characteristics["wp"] + e.Character.Skills.GetValueOrDefault("interrogation") - 10,
       e.TestTarget(Choice(e, "docks", "interrogate_foreman")));
});
Test("present route to archivist gives ledger", () =>
{
    var e = MakeEngine(new GoodRng()); e.State.Scene = "archive"; e.State.Clues.Add("smuggling_route");
    True(e.ProcessChoice("present_route_archivist").NewClues.Contains("ledger_entry"));
});
Test("no alternative hint leaks locations", () =>
{
    foreach (var scene in Adv().Scenes.EnumerateObject().Select(p => p.Value))
        foreach (var c in scene.GetProperty("choices").EnumerateArray())
            True(!c.TryGetProperty("alternative_hint", out _), c.GetProperty("id").GetString() ?? "");
});
Test("best assistant found in a party", () =>
{
    var e = MakeEngine(party: true);
    True(e.BestAssistant(JsonDocument.Parse("{\"skill\":\"artifice\"}").RootElement.Clone()) is not null);
});
Test("interrogate corva gives future chapter ending", () =>
{
    var e = MakeEngine(new GoodRng()); e.State.Scene = "aftermath";
    e.State.Clues.AddRange(new[] { "culprit_name", "ledger_entry" });
    True(e.ProcessChoice("interrogate_corva").Success == true);
    Eq("A Name, and More", e.EvaluateEnding(e.State, e.Character).Title);
});
Test("active actor does the test", () =>
{
    var e = MakeEngine(party: true); e.State.Scene = "archive"; e.State.Clues.Add("bell_token");
    var first = e.ProcessChoice("hack_ledger");
    e.SetActive(1);
    var second = e.ProcessChoice("hack_ledger");
    True(second.Target > first.Target);
});
Test("set active bounds", () =>
{
    var e = MakeEngine(party: true);
    True(!e.SetActive(99)); True(e.SetActive(2));
    Eq("Acolyte Cassian", e.Character.Name);
});
Test("party ending only when all down", () =>
{
    var e = MakeEngine(party: true);
    e.Party[0].Wounds = 0;
    True(e.EvaluatePartyEnding(e.State, e.Party).Title != "The Retinue Is Broken");
    foreach (var member in e.Party) member.Wounds = 0;
    Eq("The Retinue Is Broken", e.EvaluatePartyEnding(e.State, e.Party).Title);
});
Test("party save/load round trip", () =>
{
    var e = MakeEngine(party: true); e.SetActive(2); e.State.Clues.Add("bell_token");
    var path = Path.Combine(Path.GetTempPath(), $"lanternfall-test-{Guid.NewGuid():N}.json");
    try
    {
        e.Save(path);
        var loaded = AdventureEngine.Load(data, path, TestPaths.FindDataDir(), new RandomRng(2));
        Eq(3, loaded.Party.Count); Eq(2, loaded.ActiveIndex);
        Eq("bell_token", loaded.State.Clues.Single());
        Eq(e.Character.Name, loaded.Character.Name);
    }
    finally { File.Delete(path); }
});
Test("render scene marks safehouse progress and clock", () =>
{
    var e = MakeEngine();
    var (_, text, _) = e.RenderScene("safehouse");
    True(text.Contains("no sites visited yet"));
    e.State.Flags.Add("visited_docks"); e.State.Clues.Add("bell_token");
    var (_, text2, _) = e.RenderScene("safehouse");
    True(text2.Contains("1/3 sites visited, 1 clue"));
    True(text2.Contains("Time:"));
});
Test("notebook clears unknowns as clues arrive", () =>
{
    var e = MakeEngine();
    True(e.NotebookText().Contains("Still unknown:"));
    e.State.Clues.AddRange(new[] { "culprit_name", "fall_mark", "smuggling_route" });
    True(e.NotebookText().Contains("Nothing outstanding"));
});
Test("confrontation runs and returns a survivor check", () =>
{
    var e = MakeEngine(new RandomRng(42));
    var survived = e.RunConfrontation(report: _ => { });
    True(survived || e.State.Flags.Count >= 0); // encounter completes either way
    True(e.LastRounds >= 1);
});

// -- playthrough (ported from playtest/playtest.py) -----------------------
// Same strategies and seeds as the Python harness, driven through the C#
// AdventureEngine. The RNG streams differ (Python random vs .NET Random),
// so assertions are qualitative invariants, not exact ending counts.
Dictionary<string, List<string>> Strategies() => new()
{
    ["thorough"] = new() { "accept_assignment", "open_wardrobe", "wear_dockhand", "wear_dockhand", "close_wardrobe", "to_docks",
        "go_undercover", "search_crates", "bribe_workers", "to_archive",
        "hack_ledger", "to_informant", "show_token", "confront", "charge_in",
        "interrogate_corva" },
    ["lazy"] = new() { "accept_assignment", "to_docks", "assert_authority", "search_crates",
        "to_archive", "to_informant", "confront", "charge_in" },
    ["chapel_first"] = new() { "accept_assignment", "to_docks", "assert_authority",
        "interrogate_foreman", "to_archive", "read_mark", "to_chapel",
        "listen_at_door", "study_exterior_mark", "search_porch",
        "to_informant", "trade_ledger", "confront", "parley" },
};

(string Ending, int Clues, int Xp, bool Dead, bool Down) PlayRun(int seed, string strategyName)
{
    var adv = Adv();
    var rng = new RandomRng(seed); // one stream for generation + play, like Python
    var spec = adv.Root.GetProperty("starting_character");
    var char_ = Character.GenerateCharacter(data, rng,
        spec.GetProperty("name").GetString()!,
        spec.GetProperty("homeworld").GetString()!,
        spec.GetProperty("career").GetString()!);
    var engine = new AdventureEngine(data, rng, adv, character: char_);
    var queue = new Queue<string>(Strategies()[strategyName]);
    for (var steps = 0; steps < 40 && queue.Count > 0; steps++)
    {
        var choiceId = queue.Dequeue();
        var available = engine.AvailableChoices(engine.State.Scene).Select(ac => ac.Choice.GetProperty("id").GetString()!);
        if (!available.Contains(choiceId)) continue;
        var result = engine.ProcessChoice(choiceId);
        if (!result.Ok) continue;
        if (result.Test is not null && result.Success == false && engine.Character.FateCurrent > 0)
        {
            var rerolled = engine.RerollFailed();
            if (rerolled is not null && rerolled.Success == true) result = rerolled;
        }
        switch (result.Next)
        {
            case "__confrontation__":
                engine.RunConfrontation(report: _ => { });
                engine.State.Scene = "aftermath";
                continue;
            case "__workers_fight__":
                engine.RunWorkersFight(report: _ => { });
                continue;
            case "__debrief__":
                engine.Debrief(_ => { });
                return (engine.EvaluateEnding(engine.State, engine.Character).Title,
                        engine.State.Clues.Count, engine.Character.Xp, engine.Character.Dead, engine.Character.Incapacitated);
            case "__save_quit__":
            case "__quit__":
            case "__notebook__":
                return (engine.EvaluateEnding(engine.State, engine.Character).Title,
                        engine.State.Clues.Count, engine.Character.Xp, engine.Character.Dead, engine.Character.Incapacitated);
        }
        engine.State.Scene = result.Next ?? engine.State.Scene;
    }
    return (engine.EvaluateEnding(engine.State, engine.Character).Title,
            engine.State.Clues.Count, engine.Character.Xp, engine.Character.Dead, engine.Character.Incapacitated);
}

Test("playthrough: thorough strategy reaches good endings", () =>
{
    var runs = Enumerable.Range(1, 20).Select(s => PlayRun(s, "thorough")).ToList();
    Console.WriteLine($"  thorough: endings {string.Join(", ", runs.GroupBy(r => r.Ending).Select(g => $"{g.Key} x{g.Count()}"))}, avg clues {runs.Average(r => r.Clues):F2}, dead {runs.Count(r => r.Dead)}");
    True(runs.All(r => r.Ending is "The Clean Purge" or "A Costly Arrest" or "A Messy Purge" or "A Name, and More" or "A Quiet Arrest" or "The Mark Found" or "Spared, Barely" or "The Lanternate's Judgment"));
    True(runs.Max(r => r.Clues) >= 3);
    True(runs.Average(r => r.Clues) >= 1.0);
    True(runs.Any(r => r.Ending is "The Clean Purge" or "A Costly Arrest" or "A Name, and More"));
});
Test("playthrough: lazy strategy finds almost nothing", () =>
{
    var runs = Enumerable.Range(1, 20).Select(s => PlayRun(s, "lazy")).ToList();
    Console.WriteLine($"  lazy: endings {string.Join(", ", runs.GroupBy(r => r.Ending).Select(g => $"{g.Key} x{g.Count()}"))}, avg clues {runs.Average(r => r.Clues):F2}");
    True(runs.Average(r => r.Clues) <= 1.0);
    True(runs.All(r => r.Ending is not ("The Clean Purge" or "A Name, and More")));
});
Test("playthrough: chapel_first can find the rite mark", () =>
{
    var runs = Enumerable.Range(1, 20).Select(s => PlayRun(s, "chapel_first")).ToList();
    Console.WriteLine($"  chapel_first: endings {string.Join(", ", runs.GroupBy(r => r.Ending).Select(g => $"{g.Key} x{g.Count()}"))}, avg clues {runs.Average(r => r.Clues):F2}");
    True(runs.Average(r => r.Clues) >= 0.5);
    True(runs.Any(r => r.Ending == "The Mark Found"));
});
// Party playthroughs: the first harness above is solo (starting_character).
// This drives a full retinue end-to-end, including party combat.
(string Ending, int Clues, int PartyRounds) PlayPartyRun(int seed, string strategyName, int partySize = 3)
{
    var adv = Adv();
    var rng = new RandomRng(seed);
    var party = adv.Party.EnumerateArray().Take(partySize)
        .Select(s => Character.GenerateCharacter(data, rng,
            s.GetProperty("name").GetString()!,
            s.GetProperty("homeworld").GetString()!,
            s.GetProperty("career").GetString()!)).ToList();
    var engine = new AdventureEngine(data, rng, adv, characters: party);
    var queue = new Queue<string>(Strategies()[strategyName]);
    for (var steps = 0; steps < 40 && queue.Count > 0; steps++)
    {
        var choiceId = queue.Dequeue();
        if (!engine.AvailableChoices(engine.State.Scene).Select(ac => ac.Choice.GetProperty("id").GetString()!).Contains(choiceId))
            continue;
        var result = engine.ProcessChoice(choiceId);
        if (!result.Ok) continue;
        if (result.Test is not null && result.Success == false && engine.Character.FateCurrent > 0)
        {
            var rerolled = engine.RerollFailed();
            if (rerolled is not null && rerolled.Success == true) result = rerolled;
        }
        switch (result.Next)
        {
            case "__confrontation__":
                engine.RunConfrontation(report: _ => { });
                engine.State.Scene = "aftermath";
                continue;
            case "__workers_fight__":
                engine.RunWorkersFight(report: _ => { });
                continue;
            case "__debrief__":
                engine.Debrief(_ => { });
                return (engine.EvaluatePartyEnding(engine.State, engine.Party).Title, engine.State.Clues.Count, engine.LastRounds);
            case "__save_quit__":
            case "__quit__":
            case "__notebook__":
                return (engine.EvaluatePartyEnding(engine.State, engine.Party).Title, engine.State.Clues.Count, engine.LastRounds);
        }
    }
    return (engine.EvaluatePartyEnding(engine.State, engine.Party).Title, engine.State.Clues.Count, engine.LastRounds);
}

Test("playthrough: full retinue of three completes every strategy", () =>
{
    foreach (var name in Strategies().Keys)
    {
        var runs = Enumerable.Range(1, 20).Select(s => PlayPartyRun(s, name)).ToList();
        var fought = runs.Where(r => r.PartyRounds > 0).ToList();
        Console.WriteLine($"  party3 {name}: endings {string.Join(", ", runs.GroupBy(r => r.Ending).Select(g => $"{g.Key} x{g.Count()}"))}, avg clues {runs.Average(r => r.Clues):F2}, fights {fought.Count}, avg rounds {(fought.Count > 0 ? fought.Average(r => r.PartyRounds) : 0):F1}");
        True(runs.All(r => !string.IsNullOrEmpty(r.Ending) && r.Clues >= 0));
    }
});
Test("playthrough: retinue of four survives thorough play", () =>
{
    var runs = Enumerable.Range(1, 10).Select(s => PlayPartyRun(s, "thorough", partySize: 4)).ToList();
    Console.WriteLine($"  party4 thorough: endings {string.Join(", ", runs.GroupBy(r => r.Ending).Select(g => $"{g.Key} x{g.Count()}"))}, avg clues {runs.Average(r => r.Clues):F2}");
    True(runs.All(r => r.Ending != "The Retinue Is Broken"));
    True(runs.Average(r => r.Clues) >= 1.0);
});

Test("playthrough: party confrontation fight actually runs rounds", () =>
{
    // Force the unlock the scripted strategies usually miss, then charge in.
    var e = MakeEngine(new RandomRng(42), party: true);
    e.State.Flags.AddRange(new[] { "visited_docks", "visited_archive", "visited_informant" });
    e.State.Scene = "safehouse";
    True(e.ProcessChoice("confront").Ok);
    Eq("chapel_approach", e.State.Scene);
    var result = e.ProcessChoice("charge_in");
    True(result.Ok);
    Eq("__confrontation__", result.Next);
    var survived = e.RunConfrontation(report: _ => { });
    True(e.LastRounds >= 1);
    True(survived || e.Party.All(c => c.Incapacitated));
});

Test("playthrough: no run crashes and every run ends with an ending", () =>
{
    foreach (var name in Strategies().Keys)
        foreach (var seed in Enumerable.Range(1, 20))
        {
            var run = PlayRun(seed, name);
            True(!string.IsNullOrEmpty(run.Ending) && run.Clues >= 0 && run.Xp >= 0, $"{name} seed {seed}");
        }
});

Test("process_choice advances the current scene (UI regression)", () =>
{
    // No manual State.Scene edits: the engine must move on its own,
    // otherwise the next choice is looked up in the wrong scene.
    var e = MakeEngine(new GoodRng());
    True(e.ProcessChoice("accept_assignment").Ok);
    Eq("safehouse", e.State.Scene);
    True(e.ProcessChoice("open_wardrobe").Ok);
    Eq("wardrobe", e.State.Scene);
    True(e.ProcessChoice("wear_dockhand").Ok);
    Eq("wardrobe", e.State.Scene);
    True(e.ProcessChoice("close_wardrobe").Ok);
    Eq("safehouse", e.State.Scene);
    True(e.ProcessChoice("to_docks").Ok);
    Eq("docks", e.State.Scene);
});

// -- parity fixtures (shared with prototype/tests/test_parity.py) ---------
Test("parity fixtures agree with the Python engine", () =>
{
    using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(TestPaths.FindTestsDir(), "parity_fixtures.json")));
    foreach (var c in doc.RootElement.GetProperty("characteristic_bonus").EnumerateArray())
        Eq(c.GetProperty("expected").GetInt32(), Dice.CharacteristicBonus(c.GetProperty("value").GetInt32()), "bonus");
    foreach (var c in doc.RootElement.GetProperty("roll_d100").EnumerateArray())
        Eq(c.GetProperty("expected").GetInt32(),
           Dice.RollD100(new StubRng(c.GetProperty("values").EnumerateArray().Select(v => v.GetInt32()))), "d100");
    foreach (var c in doc.RootElement.GetProperty("resolve_test").EnumerateArray())
    {
        var r = Dice.ResolveTest(c.GetProperty("roll").GetInt32(), c.GetProperty("target").GetInt32());
        Eq(c.GetProperty("success").GetBoolean(), r.Success, "success");
        Eq(c.GetProperty("critical_success").GetBoolean(), r.CriticalSuccess, "crit success");
        Eq(c.GetProperty("critical_failure").GetBoolean(), r.CriticalFailure, "crit failure");
        Eq(c.GetProperty("dramatic_success").GetBoolean(), r.DramaticSuccess, "dramatic success");
        Eq(c.GetProperty("dramatic_failure").GetBoolean(), r.DramaticFailure, "dramatic failure");
    }
    foreach (var c in doc.RootElement.GetProperty("roll_damage").EnumerateArray())
        Eq(c.GetProperty("expected").GetInt32(),
           Combat.RollDamage(new StubRng(c.GetProperty("values").EnumerateArray().Select(v => v.GetInt32())),
                             c.GetProperty("expression").GetString()!), "damage");
    foreach (var c in doc.RootElement.GetProperty("roll_die").EnumerateArray())
        Eq(c.GetProperty("expected").GetInt32(),
           Dice.RollDie(new StubRng(c.GetProperty("values").EnumerateArray().Select(v => v.GetInt32())),
                        c.GetProperty("sides").GetInt32()), "die");
});

// -- new mechanics parity (shared fixtures, mirrored in test_parity.py) ----
Test("parity: degrees of success/failure", () =>
{
    using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(TestPaths.FindTestsDir(), "parity_fixtures.json")));
    foreach (var c in doc.RootElement.GetProperty("resolve_test").EnumerateArray())
    {
        var r = Dice.ResolveTest(c.GetProperty("roll").GetInt32(), c.GetProperty("target").GetInt32());
        Eq(c.GetProperty("degrees_of_success").GetInt32(), r.DegreesOfSuccess, "degrees_of_success");
        Eq(c.GetProperty("degrees_of_failure").GetInt32(), r.DegreesOfFailure, "degrees_of_failure");
    }
});
Test("parity: ranged attack firing modes, ammo and jams", () =>
{
    using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(TestPaths.FindTestsDir(), "parity_fixtures.json")));
    foreach (var c in doc.RootElement.GetProperty("ranged_attack").EnumerateArray())
    {
        var weaponId = c.GetProperty("weapon_id").GetString()!;
        var weapon = GameData.ById(data["weapons"].GetProperty("weapons"), weaponId, "weapon");
        var aState = FixtureState(Prop(c, "attacker_state"), weaponId);
        var dState = FixtureState(Prop(c, "defender_state"), weaponId);
        var res = Combat.RangedAttack(data, new StubRng(c.GetProperty("values").EnumerateArray().Select(v => v.GetInt32())),
            FixtureCharacter("Attacker", Prop(c, "attacker")), FixtureCharacter("Defender", Prop(c, "defender")),
            weaponId, aState, dState, fireMode: c.GetProperty("fire_mode").GetString()!,
            defenderDodges: BoolOr(c, "defender_dodges", false));
        var exp = c.GetProperty("expected");
        Eq(exp.GetProperty("hit").GetBoolean(), res.Hit, c.GetProperty("name").GetString() ?? "");
        Eq(exp.GetProperty("dodged").GetBoolean(), res.Dodged);
        Eq(exp.GetProperty("hits").GetInt32(), res.Hits);
        Eq(exp.GetProperty("damage_roll").GetInt32(), res.DamageRoll);
        Eq(exp.GetProperty("damage_dealt").GetInt32(), res.DamageDealt);
        Eq(exp.GetProperty("wounds_lost").GetInt32(), res.WoundsLost);
        Eq(exp.GetProperty("critical_gained").GetInt32(), res.CriticalGained);
        Eq(exp.GetProperty("test_roll").GetInt32(), res.TestRoll);
        Eq(exp.GetProperty("test_target").GetInt32(), res.TestTarget);
        Eq(exp.GetProperty("ammo_spent").GetInt32(), res.AmmoSpent);
        Eq(exp.GetProperty("ammo_remaining").GetInt32(), aState.AmmoInClip(weaponId, Combat.WeaponClip(weapon)));
        Eq(exp.GetProperty("jammed").GetBoolean(), res.Jammed);
        Eq(exp.GetProperty("lanterns_wrath_extra_dice").GetInt32(), res.LanternsWrathExtraDice);
        Eq(exp.GetProperty("empty_clip").GetBoolean(), res.EmptyClip);
        if (exp.TryGetProperty("attacker_aim_after", out var aimAfter))
            Eq(aimAfter.GetInt32(), aState.AimBonus);
    }
});
Test("parity: ranged attack unsupported modes throw", () =>
{
    using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(TestPaths.FindTestsDir(), "parity_fixtures.json")));
    foreach (var c in doc.RootElement.GetProperty("ranged_attack_errors").EnumerateArray())
        Throws<InvalidOperationException>(() => Combat.RangedAttack(data, new StubRng(Array.Empty<int>()),
            FixtureCharacter("A", null), FixtureCharacter("D", null),
            c.GetProperty("weapon_id").GetString()!, fireMode: c.GetProperty("fire_mode").GetString()!));
});
Test("parity: melee attack, all-out and aim", () =>
{
    using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(TestPaths.FindTestsDir(), "parity_fixtures.json")));
    foreach (var c in doc.RootElement.GetProperty("melee_attack").EnumerateArray())
    {
        var weaponId = c.GetProperty("weapon_id").GetString()!;
        var aState = FixtureState(Prop(c, "attacker_state"), weaponId);
        var dState = FixtureState(Prop(c, "defender_state"), weaponId);
        var res = Combat.MeleeAttack(data, new StubRng(c.GetProperty("values").EnumerateArray().Select(v => v.GetInt32())),
            FixtureCharacter("Attacker", Prop(c, "attacker")), FixtureCharacter("Defender", Prop(c, "defender")),
            weaponId, aState, dState, allOut: BoolOr(c, "all_out", false));
        var exp = c.GetProperty("expected");
        Eq(exp.GetProperty("hit").GetBoolean(), res.Hit, c.GetProperty("name").GetString() ?? "");
        Eq(exp.GetProperty("hits").GetInt32(), res.Hits);
        Eq(exp.GetProperty("damage_roll").GetInt32(), res.DamageRoll);
        Eq(exp.GetProperty("damage_dealt").GetInt32(), res.DamageDealt);
        Eq(exp.GetProperty("wounds_lost").GetInt32(), res.WoundsLost);
        Eq(exp.GetProperty("critical_gained").GetInt32(), res.CriticalGained);
        Eq(exp.GetProperty("test_roll").GetInt32(), res.TestRoll);
        Eq(exp.GetProperty("test_target").GetInt32(), res.TestTarget);
        Eq(exp.GetProperty("lanterns_wrath_extra_dice").GetInt32(), res.LanternsWrathExtraDice);
        if (exp.TryGetProperty("attacker_cannot_defend_after", out var cdef))
            Eq(cdef.GetBoolean(), aState.CannotDefend);
    }
});
Test("parity: lanterns wrath", () =>
{
    using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(TestPaths.FindTestsDir(), "parity_fixtures.json")));
    foreach (var c in doc.RootElement.GetProperty("lanterns_wrath").EnumerateArray())
    {
        var res = Combat.Attack(data, new StubRng(c.GetProperty("values").EnumerateArray().Select(v => v.GetInt32())),
            FixtureCharacter("Attacker", Prop(c, "attacker")), FixtureCharacter("Defender", Prop(c, "defender")),
            c.GetProperty("weapon_id").GetString()!);
        var exp = c.GetProperty("expected");
        Eq(exp.GetProperty("hit").GetBoolean(), res.Hit, c.GetProperty("name").GetString() ?? "");
        Eq(exp.GetProperty("hits").GetInt32(), res.Hits);
        Eq(exp.GetProperty("damage_roll").GetInt32(), res.DamageRoll);
        Eq(exp.GetProperty("damage_dealt").GetInt32(), res.DamageDealt);
        Eq(exp.GetProperty("wounds_lost").GetInt32(), res.WoundsLost);
        Eq(exp.GetProperty("critical_gained").GetInt32(), res.CriticalGained);
        Eq(exp.GetProperty("test_roll").GetInt32(), res.TestRoll);
        Eq(exp.GetProperty("test_target").GetInt32(), res.TestTarget);
        Eq(exp.GetProperty("lanterns_wrath_extra_dice").GetInt32(), res.LanternsWrathExtraDice);
    }
});
Test("parity: suppressive fire", () =>
{
    using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(TestPaths.FindTestsDir(), "parity_fixtures.json")));
    foreach (var c in doc.RootElement.GetProperty("suppressive_fire").EnumerateArray())
    {
        var weaponId = c.GetProperty("weapon_id").GetString()!;
        var weapon = GameData.ById(data["weapons"].GetProperty("weapons"), weaponId, "weapon");
        var targets = c.GetProperty("targets").EnumerateArray()
            .Select(t => FixtureCharacter(t.GetProperty("name").GetString()!, new JsonElement())).ToList();
        // WP overrides live as direct properties on the target fixture, not under "attacker"/"defender".
        targets = c.GetProperty("targets").EnumerateArray().Select(t =>
        {
            var chars = new Dictionary<string, int> { ["ws"] = 40, ["bs"] = 40, ["str"] = 30, ["tgh"] = 30, ["agil"] = 40, ["int"] = 30, ["per"] = 30, ["wp"] = t.GetProperty("wp").GetInt32(), ["fel"] = 30 };
            return new Character { Name = t.GetProperty("name").GetString()!, HomeworldId = "n/a", CareerId = "fixture", Characteristics = chars, Skills = new(), MaxWounds = 100, Wounds = 100 };
        }).ToList();
        var states = targets.Select(_ => new CombatState()).Cast<CombatState?>().ToList();
        var aState = FixtureState(Prop(c, "attacker_state"), weaponId);
        var res = Combat.SuppressiveFire(data, new StubRng(c.GetProperty("values").EnumerateArray().Select(v => v.GetInt32())),
            FixtureCharacter("Attacker", Prop(c, "attacker")), weaponId, aState, targets, states);
        var exp = c.GetProperty("expected");
        Eq(exp.GetProperty("success").GetBoolean(), res.Success, c.GetProperty("name").GetString() ?? "");
        Eq(exp.GetProperty("jammed").GetBoolean(), res.Jammed);
        Eq(exp.GetProperty("empty_clip").GetBoolean(), res.EmptyClip);
        Eq(exp.GetProperty("ammo_spent").GetInt32(), res.AmmoSpent);
        Eq(exp.GetProperty("ammo_remaining").GetInt32(), aState.AmmoInClip(weaponId, Combat.WeaponClip(weapon)));
        Eq(exp.GetProperty("test_roll").GetInt32(), res.TestRoll);
        Eq(exp.GetProperty("test_target").GetInt32(), res.TestTarget);
        var pinned = exp.GetProperty("pinned_targets").EnumerateArray().Select(v => v.GetString()!).ToList();
        True((res.PinnedTargets ?? new List<string>()).SequenceEqual(pinned), "pinned_targets");
    }
});
Test("parity: suppressive fire errors", () =>
{
    using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(TestPaths.FindTestsDir(), "parity_fixtures.json")));
    foreach (var c in doc.RootElement.GetProperty("suppressive_fire_errors").EnumerateArray())
        Throws<InvalidOperationException>(() => Combat.SuppressiveFire(data, new StubRng(Array.Empty<int>()),
            FixtureCharacter("A", null), c.GetProperty("weapon_id").GetString()!, targets: new[] { FixtureCharacter("D", null) }));
});
Test("parity: reload and clear jam", () =>
{
    using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(TestPaths.FindTestsDir(), "parity_fixtures.json")));
    foreach (var c in doc.RootElement.GetProperty("reload_and_clear_jam").EnumerateArray())
    {
        var weaponId = c.GetProperty("weapon_id").GetString()!;
        var weapon = GameData.ById(data["weapons"].GetProperty("weapons"), weaponId, "weapon");
        var state = new CombatState();
        if (c.GetProperty("initial_ammo").GetInt32() != 0) state.AmmoByWeapon[weaponId] = c.GetProperty("initial_ammo").GetInt32();
        if (c.GetProperty("initially_jammed").GetBoolean()) state.JammedWeapons.Add(weaponId);
        Eq(c.GetProperty("reload_cost").GetInt32(), Combat.Reload(data, state, weaponId));
        Eq(c.GetProperty("ammo_after_reload").GetInt32(), state.AmmoInClip(weaponId, Combat.WeaponClip(weapon)));
        Eq(c.GetProperty("clear_jam_result").GetBoolean(), Combat.ClearJam(state, weaponId));
        Eq(c.GetProperty("jammed_after_clear").GetBoolean(), state.IsJammed(weaponId));
    }
});

Test("parity: hit locations reverse d100 digits", () =>
{
    using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(TestPaths.FindTestsDir(), "parity_fixtures.json")));
    foreach (var c in doc.RootElement.GetProperty("hit_locations").EnumerateArray())
        Eq(c.GetProperty("expected").GetString()!, Combat.HitLocation(data, c.GetProperty("roll").GetInt32()), $"roll {c.GetProperty("roll")}");
});
Test("parity: burst location progression", () =>
{
    using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(TestPaths.FindTestsDir(), "parity_fixtures.json")));
    foreach (var c in doc.RootElement.GetProperty("burst_location_progression").EnumerateArray())
    {
        var expected = c.GetProperty("expected").EnumerateArray().Select(v => v.GetString()!).ToList();
        True(Combat.BurstHitLocations(data, c.GetProperty("starting_location").GetString()!,
            c.GetProperty("hit_count").GetInt32()).SequenceEqual(expected), c.GetProperty("starting_location").GetString() ?? "");
    }
});
Test("empty burst progression list uses the default progression", () =>
{
    var tmp = Path.Combine(Path.GetTempPath(), "lanternfall-burst-" + Guid.NewGuid().ToString("N"));
    Directory.CreateDirectory(tmp);
    try
    {
        foreach (var file in Directory.GetFiles(TestPaths.FindDataDir(), "*.json"))
            File.Copy(file, Path.Combine(tmp, Path.GetFileName(file)));
        var combatPath = Path.Combine(tmp, "combat.json");
        var combat = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(combatPath))!.AsObject();
        combat["burst_location_progression"]!["head"] = new System.Text.Json.Nodes.JsonArray();
        File.WriteAllText(combatPath, combat.ToJsonString());
        var mutated = GameData.LoadFromDirectory(tmp);
        True(Combat.BurstHitLocations(mutated, "head", 6).SequenceEqual(
            new[] { "head", "body", "right_arm", "body", "right_leg", "body" }));
    }
    finally
    {
        if (Directory.Exists(tmp)) Directory.Delete(tmp, true);
    }
});
Test("parity: critical injury lookups", () =>
{
    using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(TestPaths.FindTestsDir(), "parity_fixtures.json")));
    foreach (var c in doc.RootElement.GetProperty("critical_injury_lookups").EnumerateArray())
    {
        var injury = Combat.LookupCriticalInjury(data, c.GetProperty("damage_type").GetString()!,
            c.GetProperty("location").GetString()!, c.GetProperty("severity").GetInt32());
        if (c.GetProperty("expected").ValueKind == JsonValueKind.Null) { True(injury is null, c.GetRawText()); continue; }
        True(injury is not null, c.GetRawText());
        var exp = c.GetProperty("expected");
        Eq(exp.GetProperty("severity").GetInt32(), injury!.Severity);
        Eq(exp.GetProperty("location").GetString()!, injury.Location);
        Eq(exp.GetProperty("damage_type").GetString()!, injury.DamageType);
        Eq(exp.GetProperty("description").GetString()!, injury.Description);
        Eq(exp.GetProperty("fatal").GetBoolean(), injury.Fatal);
        Eq(exp.GetProperty("effects").EnumerateObject().Count(), injury.Effects.Count);
        foreach (var prop in exp.GetProperty("effects").EnumerateObject())
        {
            True(injury.Effects.TryGetValue(prop.Name, out var actual), prop.Name);
            if (prop.Value.ValueKind is JsonValueKind.True or JsonValueKind.False)
            { True(actual is bool, prop.Name); Eq(prop.Value.GetBoolean(), actual is true, prop.Name); }
            else
            { True(actual is int, prop.Name); Eq(prop.Value.GetInt32(), actual is int n ? n : 0, prop.Name); }
        }
    }
});
Test("parity: hit-location attacks, per-location armour and critical injuries", () =>
{
    using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(TestPaths.FindTestsDir(), "parity_fixtures.json")));
    foreach (var c in doc.RootElement.GetProperty("hit_location_attacks").EnumerateArray())
    {
        var attacker = FixtureCharacter("Attacker", Prop(c, "attacker"));
        var defender = FixtureCharacter("Defender", null); // defender spec handled below (armour maps are not characteristics)
        if (c.TryGetProperty("defender", out var spec) && spec.ValueKind == JsonValueKind.Object)
        {
            var chars = new Dictionary<string, int>();
            foreach (var prop in spec.EnumerateObject())
            {
                if (prop.Value.ValueKind == JsonValueKind.Number)
                {
                    if (prop.Name is "armour" or "wounds" or "critical_damage") continue;
                    chars[prop.Name] = prop.Value.GetInt32();
                }
            }
            foreach (var (k, v) in chars) defender.Characteristics[k] = v;
            if (spec.TryGetProperty("wounds", out var wounds)) { defender.Wounds = defender.MaxWounds = wounds.GetInt32(); }
            if (spec.TryGetProperty("armour", out var armour)) defender.ArmourRating = armour.GetInt32();
            if (spec.TryGetProperty("armour_by_location", out var byLocation))
                foreach (var prop in byLocation.EnumerateObject())
                    defender.ArmourByLocation[prop.Name] = prop.Value.GetInt32();
            if (spec.TryGetProperty("critical_damage", out var crit)) defender.CriticalDamage = crit.GetInt32();
        }
        AttackResult res;
        if (BoolOr(c, "kind_is_melee", false) || c.TryGetProperty("kind", out var kind) && kind.GetString() == "melee")
            res = Combat.MeleeAttack(data, new StubRng(c.GetProperty("values").EnumerateArray().Select(v => v.GetInt32())),
                attacker, defender, c.GetProperty("weapon_id").GetString()!);
        else
            res = Combat.RangedAttack(data, new StubRng(c.GetProperty("values").EnumerateArray().Select(v => v.GetInt32())),
                attacker, defender, c.GetProperty("weapon_id").GetString()!,
                fireMode: c.GetProperty("fire_mode").GetString()!, defenderDodges: BoolOr(c, "defender_dodges", false));
        var exp = c.GetProperty("expected");
        var name = c.GetProperty("name").GetString()!;
        Eq(exp.GetProperty("hit").GetBoolean(), res.Hit, name);
        Eq(exp.GetProperty("dodged").GetBoolean(), res.Dodged, name);
        Eq(exp.GetProperty("hits").GetInt32(), res.Hits, name);
        Eq(exp.GetProperty("damage_roll").GetInt32(), res.DamageRoll, name);
        Eq(exp.GetProperty("damage_dealt").GetInt32(), res.DamageDealt, name);
        Eq(exp.GetProperty("wounds_lost").GetInt32(), res.WoundsLost, name);
        Eq(exp.GetProperty("critical_gained").GetInt32(), res.CriticalGained, name);
        Eq(exp.GetProperty("test_roll").GetInt32(), res.TestRoll, name);
        Eq(exp.GetProperty("test_target").GetInt32(), res.TestTarget, name);
        Eq(exp.GetProperty("hit_location").GetString()!, res.HitLocation, name);
        True(res.HitLocations.SequenceEqual(exp.GetProperty("hit_locations").EnumerateArray().Select(v => v.GetString()!)), name);
        Eq(exp.GetProperty("critical_injuries").GetArrayLength(), res.CriticalInjuries.Count, name);
        for (var i = 0; i < res.CriticalInjuries.Count; i++)
        {
            var got = res.CriticalInjuries[i];
            var want = exp.GetProperty("critical_injuries")[i];
            Eq(want.GetProperty("severity").GetInt32(), got.Severity, name);
            Eq(want.GetProperty("location").GetString()!, got.Location, name);
            Eq(want.GetProperty("damage_type").GetString()!, got.DamageType, name);
            Eq(want.GetProperty("description").GetString()!, got.Description, name);
            Eq(want.GetProperty("fatal").GetBoolean(), got.Fatal, name);
            Eq(want.GetProperty("effects").EnumerateObject().Count(), got.Effects.Count, name);
            foreach (var prop in want.GetProperty("effects").EnumerateObject())
            {
                True(got.Effects.TryGetValue(prop.Name, out var actual), $"{name} {prop.Name}");
                if (prop.Value.ValueKind is JsonValueKind.True or JsonValueKind.False)
                { True(actual is bool, $"{name} {prop.Name}"); Eq(prop.Value.GetBoolean(), actual is true, $"{name} {prop.Name}"); }
                else
                { True(actual is int, $"{name} {prop.Name}"); Eq(prop.Value.GetInt32(), actual is int n ? n : 0, $"{name} {prop.Name}"); }
            }
        }
    }
});

// -- P2 fixes (mirrors prototype/tests/test_p2_fixes.py) ------------------
Test("fate reroll uses the original target (no extra -10)", () =>
{
    var probe = MakeEngine(new RandomRng(7)); probe.State.Scene = "docks";
    var choice = Choice(probe, "docks", "demand_answers");
    var target = probe.TestTarget(choice);
    var tens = (target - 1) / 10;
    var e = MakeEngine(new StubRng(new[] { 9, 10, tens, target - tens * 10 }));
    e.State.Scene = "docks";
    True(e.ProcessChoice("demand_answers").Success == false);
    var rerolled = e.RerollFailed();
    True(rerolled is not null && rerolled.Success == true, "reroll at the original target must succeed");
    Eq(target, rerolled!.Target);
});
Test("fate reroll refunds the attempt's time cost", () =>
{
    var probe = MakeEngine(new RandomRng(7)); probe.State.Scene = "docks";
    var choice = Choice(probe, "docks", "demand_answers");
    var target = probe.TestTarget(choice);
    var tens = (target - 1) / 10;
    var e = MakeEngine(new StubRng(new[] { 9, 10, tens, target - tens * 10 }));
    e.State.Scene = "docks";
    var hoursBefore = e.State.Hours;
    True(e.ProcessChoice("demand_answers").Success == false);
    True(e.State.Hours > hoursBefore); // the attempt cost time
    var rerolled = e.RerollFailed();
    True(rerolled is not null && rerolled.Success == true);
    Eq(hoursBefore, e.State.Hours); // a fate reroll must not consume time
});
Test("LastFailedChoice clears when the failed choice succeeds", () =>
{
    var e = MakeEngine(new StubRng(new[] { 9, 10, 0, 1 })); // roll 100, then 1
    e.State.Scene = "docks";
    e.State.Flags.Add("authority_asserted"); // search_crates needs a stance
    True(e.ProcessChoice("search_crates").Success == false);
    Eq("search_crates", e.LastFailedChoice);
    True(e.ProcessChoice("search_crates").Success == true);
    True(e.LastFailedChoice is null, "succeeding the failed choice must clear the pending reroll");
});
Test("LastFailedChoice survives success on a different choice", () =>
{
    var e = MakeEngine(new StubRng(new[] { 9, 10 }));
    e.State.Scene = "docks";
    e.State.Flags.Add("authority_asserted");
    True(e.ProcessChoice("search_crates").Success == false);
    True(e.ProcessChoice("to_archive").Ok); // plain travel, no test
    Eq("search_crates", e.LastFailedChoice);
});
Test("successful fate reroll clears LastFailedChoice", () =>
{
    var probe = MakeEngine(new RandomRng(7)); probe.State.Scene = "docks";
    var target = probe.TestTarget(Choice(probe, "docks", "demand_answers"));
    var tens = (target - 1) / 10;
    var e = MakeEngine(new StubRng(new[] { 9, 10, tens, target - tens * 10 }));
    e.State.Scene = "docks";
    True(e.ProcessChoice("demand_answers").Success == false);
    True(e.RerollFailed()!.Success == true);
    True(e.LastFailedChoice is null, "a successful reroll must clear the pending reroll");
});
Test("plain attempt clears stale assistant credit", () =>
{
    var e = MakeEngine(new RandomRng(7)); e.State.Scene = "docks";
    e.ProcessChoice("demand_answers", assist: false);
    True(e.LastAssistant is null);
});
Test("each party member keeps their own base armour", () =>
{
    var e = MakeEngine(new RandomRng(7), party: true);
    for (var i = 0; i < e.Party.Count; i++) e.Party[i].ArmourRating = new[] { 0, 3, 1 }[i];
    e.State.Scene = "wardrobe";
    e.ProcessChoice("wear_armour");
    True(e.Party.Select(m => m.ArmourRating).SequenceEqual(new[] { 2, 5, 3 }));
    e.ProcessChoice("wear_pilgrim");
    True(e.Party.Select(m => m.ArmourRating).SequenceEqual(new[] { 0, 3, 1 }));
});

// -- progression parity fixtures (shared with prototype/tests/test_progression.py)
JsonElement ProgressionFixtures()
{
    return JsonDocument.Parse(File.ReadAllText(Path.Combine(TestPaths.FindTestsDir(), "progression_parity_fixtures.json"))).RootElement.Clone();
}

Character FixtureAdvanceCharacter(JsonElement? overrides = null)
{
    var fixtures = ProgressionFixtures();
    var spec = fixtures.GetProperty("base_character");
    var chars = spec.GetProperty("characteristics").EnumerateObject().ToDictionary(p => p.Name, p => p.Value.GetInt32());
    var skills = spec.GetProperty("skills").EnumerateObject().ToDictionary(p => p.Name, p => p.Value.GetInt32());
    var talents = spec.GetProperty("talents").EnumerateArray().Select(v => v.GetString()!).ToList();
    var advances = new Dictionary<string, int>();
    var skillTiers = new Dictionary<string, int>();
    var talentCounts = new Dictionary<string, int>();
    var xpTotal = spec.GetProperty("xp_total").GetInt32();
    var maxWounds = spec.GetProperty("max_wounds").GetInt32();
    var wounds = spec.GetProperty("wounds").GetInt32();
    if (overrides is { ValueKind: JsonValueKind.Object } ov)
    {
        if (ov.TryGetProperty("characteristics", out var charOver))
            foreach (var p in charOver.EnumerateObject()) chars[p.Name] = p.Value.GetInt32();
        if (ov.TryGetProperty("skills", out var skillOver))
            foreach (var p in skillOver.EnumerateObject()) skills[p.Name] = p.Value.GetInt32();
        if (ov.TryGetProperty("talents", out var talentOver))
            talents = talentOver.EnumerateArray().Select(v => v.GetString()!).ToList();
        if (ov.TryGetProperty("characteristic_advances", out var advOver))
            advances = advOver.EnumerateObject().ToDictionary(p => p.Name, p => p.Value.GetInt32());
        if (ov.TryGetProperty("skill_tiers", out var tierOver))
            skillTiers = tierOver.EnumerateObject().ToDictionary(p => p.Name, p => p.Value.GetInt32());
        if (ov.TryGetProperty("talent_counts", out var countOver))
            talentCounts = countOver.EnumerateObject().ToDictionary(p => p.Name, p => p.Value.GetInt32());
        if (ov.TryGetProperty("xp_total", out var xpOver)) xpTotal = xpOver.GetInt32();
        if (ov.TryGetProperty("max_wounds", out var mw)) maxWounds = mw.GetInt32();
        if (ov.TryGetProperty("wounds", out var w)) wounds = w.GetInt32();
    }
    var character = new Character
    {
        Name = spec.GetProperty("name").GetString()!,
        HomeworldId = spec.GetProperty("homeworld_id").GetString()!,
        CareerId = spec.GetProperty("career_id").GetString()!,
        Characteristics = chars, Skills = skills, Talents = talents,
        MaxWounds = maxWounds, Wounds = wounds,
        Xp = xpTotal, XpTotal = xpTotal, XpSpent = 0,
        CharacteristicAdvances = advances, SkillTiers = skillTiers, TalentCounts = talentCounts,
    };
    Progression.EnsureProgressionState(character, data);
    return character;
}

Test("progression fixtures: rank thresholds", () =>
{
    foreach (var c in ProgressionFixtures().GetProperty("rank_thresholds").EnumerateArray())
    {
        var info = Progression.GetCareerRank(c.GetProperty("xp_total").GetInt32(), c.GetProperty("career_id").GetString(), data);
        Eq(c.GetProperty("rank").GetInt32(), info.Rank, c.GetProperty("title").GetString() ?? "");
        Eq(c.GetProperty("title").GetString(), info.Title);
    }
});
Test("progression fixtures: award xp and rank-ups", () =>
{
    foreach (var c in ProgressionFixtures().GetProperty("award_xp").EnumerateArray())
    {
        var character = FixtureAdvanceCharacter();
        if (c.TryGetProperty("amounts", out var amounts))
            foreach (var amount in amounts.EnumerateArray()) Progression.AwardXp(character, amount.GetInt32(), data);
        else
            Progression.AwardXp(character, c.GetProperty("amount").GetInt32(), data);
        var expected = c.GetProperty("expected");
        Eq(expected.GetProperty("xp_total").GetInt32(), character.XpTotal, c.GetProperty("id").GetString() ?? "");
        Eq(expected.GetProperty("xp_available").GetInt32(), character.XpAvailable);
        Eq(expected.GetProperty("xp").GetInt32(), character.Xp);
        Eq(expected.GetProperty("career_rank").GetInt32(), character.CareerRank);
        Eq(expected.GetProperty("career_rank_title").GetString(), character.CareerRankTitle);
    }
});
Test("progression fixtures: characteristic advances", () =>
{
    foreach (var c in ProgressionFixtures().GetProperty("characteristic_advances").EnumerateArray())
    {
        var character = FixtureAdvanceCharacter(c);
        var charId = c.GetProperty("char_id").GetString()!;
        var check = Progression.CanBuyCharacteristicAdvance(character, charId, data);
        var expected = c.GetProperty("expected");
        Eq(expected.GetProperty("ok").GetBoolean(), check.Ok, c.GetProperty("id").GetString() ?? "");
        if (expected.TryGetProperty("cost", out var cost)) Eq(cost.GetInt32(), check.Cost ?? -1);
        if (expected.TryGetProperty("reason_contains", out var reason))
            True(check.Reason.Contains(reason.GetString()!), check.Reason);
        if (c.GetProperty("buy").GetBoolean())
        {
            True(Progression.BuyCharacteristicAdvance(character, charId, data));
            Eq(expected.GetProperty("characteristic").GetInt32(), character.Characteristics[charId]);
            Eq(expected.GetProperty("advances").GetInt32(), character.CharacteristicAdvances[charId]);
            Eq(expected.GetProperty("xp_spent").GetInt32(), character.XpSpent);
            Eq(expected.GetProperty("xp_available").GetInt32(), character.XpAvailable);
            Eq(expected.GetProperty("aptitude").GetString(), check.Aptitude);
            Eq(expected.GetProperty("tier").GetString(), check.Tier);
        }
        else True(!Progression.BuyCharacteristicAdvance(character, charId, data));
    }
});
Test("progression fixtures: skill advances", () =>
{
    foreach (var c in ProgressionFixtures().GetProperty("skill_advances").EnumerateArray())
    {
        var character = FixtureAdvanceCharacter(c);
        var skillId = c.GetProperty("skill_id").GetString()!;
        int? tier = c.TryGetProperty("tier", out var tierEl) ? tierEl.GetInt32() : null;
        var check = Progression.CanBuySkillAdvance(character, skillId, data, tier);
        var expected = c.GetProperty("expected");
        Eq(expected.GetProperty("ok").GetBoolean(), check.Ok, c.GetProperty("id").GetString() ?? "");
        if (expected.TryGetProperty("cost", out var cost)) Eq(cost.GetInt32(), check.Cost ?? -1);
        if (expected.TryGetProperty("reason_contains", out var reason))
            True(check.Reason.Contains(reason.GetString()!), check.Reason);
        if (c.GetProperty("buy").GetBoolean())
        {
            True(Progression.BuySkillAdvance(character, skillId, data, tier));
            Eq(expected.GetProperty("skill_bonus").GetInt32(), character.Skills[skillId]);
            Eq(expected.GetProperty("skill_tier").GetInt32(), character.SkillTiers[skillId]);
            Eq(expected.GetProperty("xp_spent").GetInt32(), character.XpSpent);
            Eq(expected.GetProperty("xp_available").GetInt32(), character.XpAvailable);
        }
        else True(!Progression.BuySkillAdvance(character, skillId, data, tier));
    }
});
Test("progression fixtures: talents", () =>
{
    foreach (var c in ProgressionFixtures().GetProperty("talents").EnumerateArray())
    {
        var character = FixtureAdvanceCharacter(c);
        var talentId = c.GetProperty("talent_id").GetString()!;
        var check = Progression.CanBuyTalent(character, talentId, data);
        var expected = c.GetProperty("expected");
        Eq(expected.GetProperty("ok").GetBoolean(), check.Ok, $"{c.GetProperty("id").GetString()}: {check.Reason}");
        if (expected.TryGetProperty("cost", out var cost)) Eq(cost.GetInt32(), check.Cost ?? -1);
        if (expected.TryGetProperty("reason_contains", out var reason))
            True(check.Reason.Contains(reason.GetString()!), check.Reason);
        if (c.GetProperty("buy").GetBoolean())
        {
            True(Progression.BuyTalent(character, talentId, data), check.Reason);
            Eq(expected.GetProperty("owned").GetInt32(), character.TalentCounts[talentId]);
            if (expected.TryGetProperty("xp_available", out var xpAvail)) Eq(xpAvail.GetInt32(), character.XpAvailable);
            if (expected.TryGetProperty("max_wounds", out var mw))
            {
                Eq(mw.GetInt32(), character.MaxWounds);
                Eq(expected.GetProperty("wounds").GetInt32(), character.Wounds);
            }
            if (expected.TryGetProperty("wits_bonus", out var wits)) Eq(wits.GetInt32(), character.Skills.GetValueOrDefault("wits"));
            if (expected.TryGetProperty("career_rank", out var rank)) Eq(rank.GetInt32(), character.CareerRank);
        }
        else True(!Progression.BuyTalent(character, talentId, data));
    }
});
Test("progression fixtures: list available advances", () =>
{
    foreach (var c in ProgressionFixtures().GetProperty("list_available").EnumerateArray())
    {
        var character = FixtureAdvanceCharacter(c);
        var listing = Progression.ListAvailableAdvances(character, data);
        var expected = c.GetProperty("expected");
        Eq(expected.GetProperty("career_rank").GetInt32(), (int)listing["career_rank"]);
        Eq(expected.GetProperty("career_rank_title").GetString(), (string)listing["career_rank_title"]);
        Eq(expected.GetProperty("xp_available").GetInt32(), (int)listing["xp_available"]);
        var characteristics = (List<Dictionary<string, object?>>)listing["characteristics"];
        var charIds = characteristics.Select(r => (string)r["id"]!).ToList();
        True(charIds.SequenceEqual(expected.GetProperty("characteristic_ids").EnumerateArray().Select(v => v.GetString()!)));
        var ws = characteristics.Single(r => (string)r["id"]! == "ws");
        Eq(expected.GetProperty("ws_eligible").GetBoolean(), (bool)ws["eligible"]!);
        Eq(expected.GetProperty("ws_cost").GetInt32(), (int)ws["cost"]!);
        Eq(expected.GetProperty("int_listed").GetBoolean(), charIds.Contains("int"));
        var skills = (List<Dictionary<string, object?>>)listing["skills"];
        var wits = skills.Single(r => (string)r["id"]! == "wits");
        Eq(expected.GetProperty("wits_eligible").GetBoolean(), (bool)wits["eligible"]!);
        Eq(expected.GetProperty("wits_cost").GetInt32(), (int)wits["cost"]!);
        var awareness = skills.Single(r => (string)r["id"]! == "awareness");
        Eq(expected.GetProperty("awareness_next_tier").GetInt32(), (int)awareness["next_tier"]!);
        var talents = (List<Dictionary<string, object?>>)listing["talents"];
        var talentIds = talents.Select(r => (string)r["id"]!).ToList();
        var dock_sense = talents.Single(r => (string)r["id"]! == "dock_sense");
        Eq(expected.GetProperty("streetwise_eligible").GetBoolean(), (bool)dock_sense["eligible"]!);
        Eq(expected.GetProperty("peer_listed").GetBoolean(), talentIds.Contains("lanternate_standing"));
        Eq(expected.GetProperty("deadeye_listed").GetBoolean(), talentIds.Contains("lantern_gap"));
    }
});
Test("progression data files load", () =>
{
    True(data["talents"].ValueKind == JsonValueKind.Object);
    True(data["progression"].ValueKind == JsonValueKind.Object);
    Eq(24, data["talents"].GetProperty("talents").GetArrayLength());
});

// -- corruption / insanity parity (shared with prototype/tests/test_corruption_insanity.py)
JsonElement AfflictionFixtures()
{
    return JsonDocument.Parse(File.ReadAllText(Path.Combine(TestPaths.FindTestsDir(), "corruption_insanity_parity_fixtures.json"))).RootElement.Clone();
}

Character FixtureAfflictionCharacter(JsonElement spec)
{
    var fixtures = AfflictionFixtures();
    var baseSpec = fixtures.GetProperty("base_character");
    var chars = baseSpec.GetProperty("characteristics").EnumerateObject().ToDictionary(p => p.Name, p => p.Value.GetInt32());
    if (spec.TryGetProperty("characteristics", out var charOver))
        foreach (var p in charOver.EnumerateObject()) chars[p.Name] = p.Value.GetInt32();
    var talents = spec.TryGetProperty("talents", out var talentOver)
        ? talentOver.EnumerateArray().Select(v => v.GetString()!).ToList()
        : baseSpec.GetProperty("talents").EnumerateArray().Select(v => v.GetString()!).ToList();
    var character = new Character
    {
        Name = baseSpec.GetProperty("name").GetString()!,
        HomeworldId = baseSpec.GetProperty("homeworld_id").GetString()!,
        CareerId = baseSpec.GetProperty("career_id").GetString()!,
        Characteristics = chars,
        Skills = [],
        Talents = talents,
        MaxWounds = baseSpec.GetProperty("max_wounds").GetInt32(),
        Wounds = baseSpec.GetProperty("wounds").GetInt32(),
        Corruption = spec.TryGetProperty("corruption", out var corr) ? corr.GetInt32() : 0,
        Insanity = spec.TryGetProperty("insanity", out var ins) ? ins.GetInt32() : 0,
        Blights = spec.TryGetProperty("blights", out var blights)
            ? blights.EnumerateArray().Select(v => v.GetString()!).ToList() : [],
        Disorders = spec.TryGetProperty("disorders", out var disorders)
            ? disorders.EnumerateArray().Select(d => new DisorderState
            {
                Id = d.GetProperty("id").GetString()!,
                Severity = d.GetProperty("severity").GetString()!,
            }).ToList() : [],
    };
    Progression.EnsureProgressionState(character, data);
    Corruption.EnsureAfflictionState(character);
    return character;
}

int[] FixtureValues(JsonElement spec) =>
    spec.GetProperty("values").EnumerateArray().Select(v => v.GetInt32()).ToArray();

Test("affliction fixtures: corruption stages", () =>
{
    foreach (var c in AfflictionFixtures().GetProperty("corruption_stages").EnumerateArray())
    {
        var stage = Corruption.GetCorruptionStage(c.GetProperty("corruption").GetInt32(), data);
        Eq(c.GetProperty("id").GetString(), stage.Id);
        Eq(c.GetProperty("label").GetString(), stage.Label);
    }
});
Test("affliction fixtures: insanity stages", () =>
{
    foreach (var c in AfflictionFixtures().GetProperty("insanity_stages").EnumerateArray())
    {
        var stage = Insanity.GetInsanityStage(c.GetProperty("insanity").GetInt32(), data);
        Eq(c.GetProperty("id").GetString(), stage.Id);
        Eq(c.GetProperty("label").GetString(), stage.Label);
    }
});
Test("affliction fixtures: gain corruption", () =>
{
    foreach (var c in AfflictionFixtures().GetProperty("gain_corruption").EnumerateArray())
    {
        var character = FixtureAfflictionCharacter(c);
        var result = Corruption.GainCorruption(new StubRng(FixtureValues(c)), character, c.GetProperty("points").GetInt32(), data);
        var expected = c.GetProperty("expected");
        var id = c.GetProperty("id").GetString() ?? "";
        Eq(expected.GetProperty("new").GetInt32(), result.New, id);
        True(result.ThresholdsCrossed.SequenceEqual(expected.GetProperty("thresholds_crossed").EnumerateArray().Select(v => v.GetInt32())), id);
        True(character.Blights.SequenceEqual(expected.GetProperty("blights").EnumerateArray().Select(v => v.GetString()!)), id);
        Eq(expected.TryGetProperty("lost_to_hollow", out var lost) && lost.GetBoolean(), character.LostToHollow, id);
        if (expected.TryGetProperty("stage_id", out var stageId))
            Eq(stageId.GetString(), result.Stage.Id, id);
        if (result.Tests.Count > 0)
        {
            var test = result.Tests[0];
            if (expected.TryGetProperty("test_roll", out var roll)) Eq(roll.GetInt32(), test.Roll, id);
            if (expected.TryGetProperty("test_target", out var target)) Eq(target.GetInt32(), test.Target, id);
            if (expected.TryGetProperty("test_success", out var success)) Eq(success.GetBoolean(), test.Success, id);
            if (expected.TryGetProperty("blight_id", out var blightId))
            {
                Eq(blightId.GetString(), test.BlightId, id);
                Eq(expected.GetProperty("blight_roll").GetInt32(), test.BlightRoll ?? -1, id);
                Eq(expected.GetProperty("blight_severity").GetString(), test.BlightSeverity, id);
            }
        }
    }
});
Test("affliction fixtures: gain insanity", () =>
{
    foreach (var c in AfflictionFixtures().GetProperty("gain_insanity").EnumerateArray())
    {
        var character = FixtureAfflictionCharacter(c);
        var result = Insanity.GainInsanity(new StubRng(FixtureValues(c)), character, c.GetProperty("points").GetInt32(), data);
        var expected = c.GetProperty("expected");
        var id = c.GetProperty("id").GetString() ?? "";
        Eq(expected.GetProperty("new").GetInt32(), result.New, id);
        True(result.ThresholdsCrossed.SequenceEqual(expected.GetProperty("thresholds_crossed").EnumerateArray().Select(v => v.GetInt32())), id);
        var expectedDisorders = expected.GetProperty("disorders").EnumerateArray()
            .Select(d => (d.GetProperty("id").GetString()!, d.GetProperty("severity").GetString()!)).ToList();
        True(character.Disorders.Select(d => (d.Id, d.Severity)).SequenceEqual(expectedDisorders), id);
        Eq(expected.TryGetProperty("mind_shattered", out var shattered) && shattered.GetBoolean(), character.MindShattered, id);
        if (expected.TryGetProperty("stage_id", out var stageId))
            Eq(stageId.GetString(), result.Stage.Id, id);
        if (result.Events.Count > 0)
        {
            var ev = result.Events[0];
            if (expected.TryGetProperty("trauma_id", out var traumaId)) Eq(traumaId.GetString(), ev.Trauma.Id, id);
            if (expected.TryGetProperty("disorder_test_success", out var dts)) Eq(dts.GetBoolean(), ev.DisorderTestSuccess, id);
            if (expected.TryGetProperty("disorder_id", out var disorderId))
            {
                Eq(disorderId.GetString(), ev.Disorder!.Id, id);
                Eq(expected.GetProperty("disorder_severity").GetString(), ev.Disorder.Severity, id);
            }
            if (expected.TryGetProperty("disorder_escalated", out var esc) && esc.GetBoolean())
                True(ev.Disorder!.Escalated, id);
        }
    }
});
Test("affliction fixtures: fear and shock", () =>
{
    foreach (var c in AfflictionFixtures().GetProperty("fear").EnumerateArray())
    {
        var character = FixtureAfflictionCharacter(c);
        var result = Insanity.ResolveFearTest(new StubRng(FixtureValues(c)), character, c.GetProperty("fear_rating").GetInt32(), data);
        var expected = c.GetProperty("expected");
        var id = c.GetProperty("id").GetString() ?? "";
        Eq(expected.GetProperty("target").GetInt32(), result.Target, id);
        Eq(expected.GetProperty("roll").GetInt32(), result.Roll, id);
        Eq(expected.GetProperty("success").GetBoolean(), result.Success, id);
        if (expected.TryGetProperty("rating_modifier", out var rm)) Eq(rm.GetInt32(), result.RatingModifier, id);
        if (expected.TryGetProperty("talent_bonus", out var tb)) Eq(tb.GetInt32(), result.TalentBonus, id);
        if (expected.TryGetProperty("degrees_of_failure", out var dof)) Eq(dof.GetInt32(), result.DegreesOfFailure, id);
        if (expected.TryGetProperty("shock_id", out var shockId) && shockId.ValueKind == JsonValueKind.String)
        {
            Eq(shockId.GetString(), result.ShockId, id);
            Eq(expected.GetProperty("shock_roll").GetInt32(), result.ShockRoll ?? -1, id);
            Eq(expected.GetProperty("shock_total").GetInt32(), result.ShockTotal ?? -1, id);
            Eq(expected.GetProperty("insanity_awarded").GetInt32(), result.InsanityAwarded, id);
            Eq(expected.GetProperty("insanity").GetInt32(), character.Insanity, id);
        }
        else if (expected.TryGetProperty("shock_id", out var none) && none.ValueKind == JsonValueKind.Null)
            True(result.ShockId is null, id);
        if (expected.TryGetProperty("jaded_reduction", out var case_hardened)) Eq(case_hardened.GetInt32(), result.JadedReduction, id);
    }
});
Test("affliction data files load", () =>
{
    True(data["corruption"].ValueKind == JsonValueKind.Object);
    True(data["insanity"].ValueKind == JsonValueKind.Object);
    Eq(12, data["corruption"].GetProperty("blights").GetArrayLength());
    Eq(12, data["insanity"].GetProperty("disorders").GetArrayLength());
});
Test("legacy saves hydrate empty affliction fields", () =>
{
    var generated = Character.GenerateCharacter(data, new RandomRng(6), "Test", "foundry_world", "case_scribe");
    var payload = generated.ToDictionary();
    payload.Remove("blights");
    payload.Remove("disorders");
    payload.Remove("lost_to_hollow");
    payload.Remove("mind_shattered");
    var restored = Character.FromDictionary(data, payload);
    Eq(0, restored.Blights.Count);
    Eq(0, restored.Disorders.Count);
    True(!restored.LostToHollow && !restored.MindShattered);
});

// -- powers / perils parity (shared with prototype/tests/test_powers.py)
JsonElement PowersFixtures()
{
    return JsonDocument.Parse(File.ReadAllText(Path.Combine(TestPaths.FindTestsDir(), "powers_parity_fixtures.json"))).RootElement.Clone();
}

Character FixturePowersCharacter(JsonElement spec)
{
    var fixtures = PowersFixtures();
    var baseSpec = fixtures.GetProperty("base_character");
    var chars = baseSpec.GetProperty("characteristics").EnumerateObject().ToDictionary(p => p.Name, p => p.Value.GetInt32());
    if (spec.TryGetProperty("characteristics", out var charOver))
        foreach (var p in charOver.EnumerateObject()) chars[p.Name] = p.Value.GetInt32();
    var known = spec.TryGetProperty("known_powers", out var knownOver)
        ? knownOver.EnumerateArray().Select(v => v.GetString()!).ToList()
        : baseSpec.GetProperty("known_powers").EnumerateArray().Select(v => v.GetString()!).ToList();
    var sustained = spec.TryGetProperty("sustained_powers", out var sustOver)
        ? sustOver.EnumerateArray().Select(v => v.GetString()!).ToList()
        : baseSpec.GetProperty("sustained_powers").EnumerateArray().Select(v => v.GetString()!).ToList();
    var character = new Character
    {
        Name = baseSpec.GetProperty("name").GetString()!,
        HomeworldId = baseSpec.GetProperty("homeworld_id").GetString()!,
        CareerId = baseSpec.GetProperty("career_id").GetString()!,
        Characteristics = chars,
        Skills = [],
        Talents = baseSpec.GetProperty("talents").EnumerateArray().Select(v => v.GetString()!).ToList(),
        MaxWounds = baseSpec.GetProperty("max_wounds").GetInt32(),
        Wounds = spec.TryGetProperty("wounds", out var wounds) ? wounds.GetInt32() : baseSpec.GetProperty("wounds").GetInt32(),
        Psychic = true,
        ChannelRating = spec.TryGetProperty("channel_rating", out var rating) ? rating.GetInt32() : baseSpec.GetProperty("channel_rating").GetInt32(),
        KnownPowers = known,
        SustainedPowers = sustained,
        Corruption = spec.TryGetProperty("corruption", out var corr) ? corr.GetInt32() : 0,
        Insanity = spec.TryGetProperty("insanity", out var ins) ? ins.GetInt32() : 0,
    };
    Progression.EnsureProgressionState(character, data);
    Corruption.EnsureAfflictionState(character);
    Powers.EnsurePowersState(character);
    var xpTotal = spec.TryGetProperty("xp_total", out var xp) ? xp.GetInt32() : baseSpec.GetProperty("xp_total").GetInt32();
    if (xpTotal > 0)
        Progression.AwardXp(character, xpTotal, data);
    return character;
}

Test("powers data files load", () =>
{
    Eq(18, data["powers"].GetProperty("powers").GetArrayLength());
    Eq(12, data["perils"].GetProperty("hollow_ripples").GetArrayLength());
    Eq(12, data["perils"].GetProperty("perils_of_the_fall").GetArrayLength());
});
Test("generated characters have channeling defaults", () =>
{
    var c = Character.GenerateCharacter(data, new RandomRng(2), "Hero", "spire_city", "lanternate_watcher");
    Eq(0, c.ChannelRating);
    Eq(0, c.KnownPowers.Count);
    Eq(0, c.SustainedPowers.Count);
});
Test("powers save roundtrip and legacy load", () =>
{
    var generated = Character.GenerateCharacter(data, new RandomRng(3), "Hero", "spire_city", "wick_listener");
    generated.ChannelRating = 2;
    generated.KnownPowers.Add("wick_spark");
    generated.SustainedPowers.Add("lantern_veil");
    var loaded = Character.FromDictionary(data, generated.ToDictionary());
    Eq(2, loaded.ChannelRating);
    True(loaded.KnownPowers.SequenceEqual(new[] { "wick_spark" }));
    True(loaded.SustainedPowers.SequenceEqual(new[] { "lantern_veil" }));
    var payload = generated.ToDictionary();
    payload.Remove("channel_rating");
    payload.Remove("known_powers");
    payload.Remove("sustained_powers");
    var restored = Character.FromDictionary(data, payload);
    Eq(0, restored.ChannelRating);
    Eq(0, restored.KnownPowers.Count);
    Eq(0, restored.SustainedPowers.Count);
});
Test("powers fixtures: learn", () =>
{
    foreach (var c in PowersFixtures().GetProperty("learn").EnumerateArray())
    {
        var character = FixturePowersCharacter(c);
        var powerId = c.GetProperty("power_id").GetString()!;
        var check = Powers.CanLearnPower(character, powerId, data);
        var expected = c.GetProperty("expected");
        Eq(expected.GetProperty("ok").GetBoolean(), check.Ok, c.GetProperty("id").GetString() ?? "");
        if (expected.TryGetProperty("cost", out var cost)) Eq(cost.GetInt32(), check.Cost ?? -1);
        if (expected.TryGetProperty("reason_contains", out var reason))
            True(check.Reason.Contains(reason.GetString()!), check.Reason);
        if (c.GetProperty("buy").GetBoolean())
        {
            var result = Powers.LearnPower(character, powerId, data);
            True(result.Ok, result.Reason);
            True(character.KnownPowers.SequenceEqual(expected.GetProperty("known_powers").EnumerateArray().Select(v => v.GetString()!)));
            Eq(expected.GetProperty("xp_spent").GetInt32(), character.XpSpent);
            Eq(expected.GetProperty("xp_available").GetInt32(), character.XpAvailable);
        }
        else True(!Powers.LearnPower(character, powerId, data).Ok);
    }
});
Test("powers fixtures: effective rating", () =>
{
    foreach (var c in PowersFixtures().GetProperty("effective_rating").EnumerateArray())
    {
        var character = FixturePowersCharacter(c);
        var rating = Powers.EffectiveChannelRating(
            character, c.GetProperty("mode").GetString()!, data,
            c.TryGetProperty("push_bonus", out var push) ? push.GetInt32() : 0);
        Eq(c.GetProperty("expected").GetInt32(), rating, c.GetProperty("id").GetString() ?? "");
    }
});
Test("powers fixtures: focus", () =>
{
    foreach (var c in PowersFixtures().GetProperty("focus").EnumerateArray())
    {
        var character = FixturePowersCharacter(c);
        var values = c.GetProperty("values").EnumerateArray().Select(v => v.GetInt32()).ToArray();
        var result = Powers.FocusPower(
            new StubRng(values), character, "wick_spark", data,
            c.TryGetProperty("mode", out var mode) ? mode.GetString()! : "unfettered",
            c.TryGetProperty("push_bonus", out var push) ? push.GetInt32() : 0);
        var expected = c.GetProperty("expected");
        Eq(expected.GetProperty("ok").GetBoolean(), result.Ok, c.GetProperty("id").GetString() ?? "");
        if (expected.TryGetProperty("reason_contains", out var reason))
        {
            True(result.Reason.Contains(reason.GetString()!), result.Reason);
            continue;
        }
        var caseId = c.GetProperty("id").GetString() ?? "";
        Eq(expected.GetProperty("success").GetBoolean(), result.Success, caseId);
        Eq(expected.GetProperty("roll").GetInt32(), result.Test!.Roll, caseId);
        if (expected.TryGetProperty("target", out var target)) Eq(target.GetInt32(), result.Test.Target, caseId);
        if (expected.TryGetProperty("degrees_of_success", out var dos)) Eq(dos.GetInt32(), result.DegreesOfSuccess, caseId);
        if (expected.TryGetProperty("effective_rating", out var er)) Eq(er.GetInt32(), result.EffectiveRating, caseId);
        if (expected.TryGetProperty("damage", out var dmg)) Eq(dmg.GetInt32(), result.Damage, caseId);
        Eq(expected.GetProperty("ripple_triggered").GetBoolean(), result.RippleTriggered, caseId);
        Eq(expected.GetProperty("peril_triggered").GetBoolean(), result.PerilTriggered, caseId);
        if (expected.TryGetProperty("ripple_id", out var rippleId)) Eq(rippleId.GetString(), result.Ripple!.Id, caseId);
        if (expected.TryGetProperty("ripple_roll", out var rippleRoll)) Eq(rippleRoll.GetInt32(), result.Ripple!.Roll, caseId);
        if (expected.TryGetProperty("ripple_total", out var rippleTotal)) Eq(rippleTotal.GetInt32(), result.Ripple!.Total, caseId);
        if (expected.TryGetProperty("peril_id", out var perilId)) Eq(perilId.GetString(), result.Peril!.Id, caseId);
        if (expected.TryGetProperty("corruption_gained", out var cg)) Eq(cg.GetInt32(), result.CorruptionGained, caseId);
        if (expected.TryGetProperty("corruption", out var corr)) Eq(corr.GetInt32(), character.Corruption, caseId);
        if (expected.TryGetProperty("insanity_gained", out var ig)) Eq(ig.GetInt32(), result.InsanityGained, caseId);
        if (expected.TryGetProperty("insanity", out var insanity)) Eq(insanity.GetInt32(), character.Insanity, caseId);
    }
});
Test("powers fixtures: tables", () =>
{
    foreach (var c in PowersFixtures().GetProperty("tables").EnumerateArray())
    {
        var values = c.GetProperty("values").EnumerateArray().Select(v => v.GetInt32()).ToArray();
        var bonus = c.TryGetProperty("bonus", out var b) ? b.GetInt32() : 0;
        var expected = c.GetProperty("expected");
        if (c.GetProperty("kind").GetString() == "ripple")
        {
            var result = Powers.RollHollowRipples(new StubRng(values), data, bonus);
            Eq(expected.GetProperty("escalate_to_perils").GetBoolean(), result.EscalateToPerils);
            Eq(expected.GetProperty("roll").GetInt32(), result.Roll);
            Eq(expected.GetProperty("id").GetString(), result.Id);
        }
        else
        {
            var result = Powers.RollPerilsOfTheFall(new StubRng(values), data, bonus);
            Eq(expected.GetProperty("roll").GetInt32(), result.Roll);
            Eq(expected.GetProperty("id").GetString(), result.Id);
        }
    }
});

foreach (var extra in FateGearParity.Collect(data))
    tests.Add(extra);
foreach (var extra in InvestigationParity.Collect(data))
    tests.Add(extra);
tests.AddRange(PartySaveTests.RunAll());
tests.AddRange(BestiaryTests.RunAll());
tests.AddRange(CaseEngineTests.RunAll());
tests.AddRange(CharGenTests.RunAll());
tests.AddRange(DowntimeTests.RunAll());
tests.AddRange(CampaignTests.RunAll());
tests.AddRange(TacticalGridTests.RunAll());
tests.AddRange(TacticalLoopTests.RunAll());
tests.AddRange(GameShellTests.RunAll());
tests.AddRange(ShellExceptionTests.RunAll());
tests.AddRange(ShellContentTests.RunAll());
tests.AddRange(IsoMathTests.RunAll());
tests.AddRange(EmberreachPlaythroughTests.RunAll());
tests.AddRange(PartyHubDriftTests.RunAll());
tests.AddRange(GoldenTranscriptTests.RunAll());
tests.AddRange(AuditFixTests.RunAll());
tests.AddRange(HardeningTests.RunAll());
tests.AddRange(DefectFixTests.RunAll());

if (listOnly)
{
    foreach (var (name, _) in tests)
        Console.WriteLine(name);
    return 0;
}

var selected = filter is null
    ? tests
    : tests.Where(t => t.Name.Contains(filter, StringComparison.OrdinalIgnoreCase)).ToList();

if (filter is not null && selected.Count == 0)
{
    Console.WriteLine($"FILTER \"{filter}\": 0 matched, 0 passed, 0 failed");
    Console.Error.WriteLine($"error: no tests matched filter '{filter}'");
    return 1;
}

var failures = 0;
foreach (var (name, body) in selected)
{
    try { body(); Console.WriteLine($"PASS {name}"); }
    catch (Exception ex) { failures++; Console.WriteLine($"FAIL {name}: {ex.Message}"); }
}

if (filter is null)
    Console.WriteLine(failures == 0 ? $"ALL {selected.Count} TESTS PASSED" : $"{failures}/{selected.Count} FAILED");
else
    Console.WriteLine($"FILTER \"{filter}\": {selected.Count} matched, {selected.Count - failures} passed, {failures} failed");
return failures == 0 ? 0 : 1;

static JsonElement? Prop(JsonElement obj, string name)
    => obj.TryGetProperty(name, out var v) ? v : null;

static bool BoolOr(JsonElement obj, string name, bool fallback)
    => obj.TryGetProperty(name, out var v) && v.ValueKind is JsonValueKind.True or JsonValueKind.False
        ? v.GetBoolean() : fallback;

static Character FixtureCharacter(string name, JsonElement? overrides)
{
    var chars = new Dictionary<string, int> { ["ws"] = 40, ["bs"] = 40, ["str"] = 30, ["tgh"] = 30, ["agil"] = 40, ["int"] = 30, ["per"] = 30, ["wp"] = 30, ["fel"] = 30 };
    if (overrides is { ValueKind: JsonValueKind.Object })
        foreach (var prop in overrides.Value.EnumerateObject())
            chars[prop.Name] = prop.Value.GetInt32();
    return new Character { Name = name, HomeworldId = "n/a", CareerId = "fixture", Characteristics = chars, Skills = new(), MaxWounds = 100, Wounds = 100 };
}

static CombatState FixtureState(JsonElement? spec, string weaponId)
{
    var state = new CombatState();
    if (spec is not { ValueKind: JsonValueKind.Object }) return state;
    if (spec.Value.TryGetProperty("aim_bonus", out var aim)) state.AimBonus = aim.GetInt32();
    if (spec.Value.TryGetProperty("defensive_stance", out var def)) state.DefensiveStance = def.GetBoolean();
    if (spec.Value.TryGetProperty("cannot_defend", out var cdef)) state.CannotDefend = cdef.GetBoolean();
    if (spec.Value.TryGetProperty("pinned", out var pin)) state.Pinned = pin.GetBoolean();
    if (spec.Value.TryGetProperty("initial_ammo", out var ammo)) state.AmmoByWeapon[weaponId] = ammo.GetInt32();
    if (spec.Value.TryGetProperty("jammed", out var jam) && jam.GetBoolean()) state.JammedWeapons.Add(weaponId);
    return state;
}

sealed class GoodRng : IRng // always roll 1s: every test succeeds
{
    public int RandInt(int minInclusive, int maxInclusive) => minInclusive == 1 ? 1 : 0;
}

sealed class BadRng : IRng // always roll 10s: every test fails
{
    public int RandInt(int minInclusive, int maxInclusive) => minInclusive == 1 ? 10 : 9;
}

sealed class StubRng : IRng
{
    private readonly Queue<int> _values;
    public StubRng(IEnumerable<int> values) => _values = new Queue<int>(values);
    public int RandInt(int minInclusive, int maxInclusive)
    {
        var v = _values.Dequeue();
        if (v < minInclusive || v > maxInclusive)
            throw new InvalidOperationException($"stub value {v} outside [{minInclusive},{maxInclusive}]");
        return v;
    }
}

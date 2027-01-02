using System.Text.Json;
using VesperInquest.Core;

/// <summary>Shared fixtures, stubs, and assertions for the Rules Stage 4 suite.
/// Tests call surviving public APIs only.</summary>
static class RulesHarness
{
    public static GameData Data { get; } = GameData.LoadFromDirectory(TestPaths.FindDataDir());
    public static TurnOrderCatalog TurnCatalog { get; } = TacticalLoop.LoadTurnOrder();
    public static JsonElement Maps { get; } = TacticalGrid.LoadTacticalMaps();

    public static void Eq<T>(T expected, T actual, string what = "")
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
            throw new InvalidOperationException($"{what} expected {expected}, got {actual}");
    }

    public static void Seq<T>(IEnumerable<T> expected, IEnumerable<T> actual, string what = "")
    {
        var left = expected.ToList();
        var right = actual.ToList();
        if (!left.SequenceEqual(right))
            throw new InvalidOperationException($"{what} expected [{string.Join(",", left)}], got [{string.Join(",", right)}]");
    }

    public static void True(bool condition, string what)
    {
        if (!condition) throw new InvalidOperationException(what);
    }

    public static TException Throws<TException>(Action body, string what = "") where TException : Exception
    {
        try { body(); }
        catch (TException ex) { return ex; }
        throw new InvalidOperationException($"{what} expected {typeof(TException).Name}");
    }

    public static TacticalLoopException ThrowsCode(Action body, string code)
    {
        var ex = Throws<TacticalLoopException>(body, code);
        Eq(code, ex.Code, "exception code");
        return ex;
    }

    public static int[] D100(int roll)
    {
        if (roll is < 1 or > 100)
            throw new ArgumentOutOfRangeException(nameof(roll));
        if (roll == 100) return [9, 10];
        if (roll % 10 == 0) return [(roll / 10) - 1, 10];
        return [roll / 10, roll % 10];
    }

    public static RulesStubRng Stub(params int[] values) => new(values);

    public static RulesStubRng StubRolls(params int[] rolls)
    {
        var values = new List<int>();
        foreach (var roll in rolls) values.AddRange(D100(roll));
        return new RulesStubRng(values);
    }

    public static MemberSnapshot Sheet(
        int wp = 40, int tgh = 35, int prs = 40, int per = 40,
        int wounds = 12, int maxWounds = 12, int sparksMax = 2, int sparksCurrent = 2)
    {
        return new MemberSnapshot
        {
            Name = "Watcher",
            HomeworldId = "spire_city",
            CareerId = "lanternate_watcher",
            Characteristics = new Dictionary<string, int>
            {
                ["mel"] = 30, ["mrk"] = 30, ["str"] = 30, ["tgh"] = tgh, ["agil"] = 30,
                ["int"] = 30, ["per"] = per, ["wp"] = wp, ["prs"] = prs,
            },
            Skills = [],
            Talents = [],
            MaxWounds = maxWounds,
            Wounds = wounds,
            SparksMax = sparksMax,
            SparksCurrent = sparksCurrent,
            ChannelRating = 0,
        };
    }

    public static MemberSnapshot Channeler(int rating = 2, params string[] known)
    {
        var sheet = Sheet();
        sheet.Psychic = true;
        sheet.ChannelRating = rating;
        sheet.KnownPowers = [.. known];
        Powers.EnsurePowersState(sheet);
        Corruption.EnsureAfflictionState(sheet);
        return sheet;
    }

    public static LoopCombatant Shooter(
        string id = "acolyte_a", int x = 3, int y = 5, int mrk = 99, int bonus = 4, int pen = 0,
        int sides = 10, int count = 1, int clip = 12, int rofSemi = 3, int rofFull = 4)
    {
        return new LoopCombatant
        {
            Id = id, Faction = "lanternate", Agility = 40, Melee = 40, Marksmanship = mrk, Tgh = 35,
            Wounds = 20, WoundsMax = 20, Armour = 0, WeaponDamageCount = count, WeaponDamageSides = sides,
            WeaponBonus = bonus, WeaponPen = pen, WeaponRange = 24, WeaponClip = clip, Ammo = clip,
            ReloadActions = 1, WeaponRofSingle = 1, WeaponRofSemi = rofSemi, WeaponRofFull = rofFull,
            X = x, Y = y, Facing = "n",
        };
    }

    public static LoopCombatant Target(
        string id = "mark_a", int x = 3, int y = 2, int wounds = 40, int tgh = 11, int armour = 0,
        Dictionary<string, int>? byLocation = null, string faction = "opposition")
    {
        var unit = new LoopCombatant
        {
            Id = id, Faction = faction, Agility = 20, Melee = 20, Marksmanship = 20, Tgh = tgh,
            Wounds = wounds, WoundsMax = wounds, Armour = armour, WeaponDamageSides = 10, WeaponBonus = 0,
            WeaponPen = 0, WeaponRange = 1, X = x, Y = y, Facing = "s",
        };
        if (byLocation is not null)
            unit.ArmourByLocation = new Dictionary<string, int>(byLocation, StringComparer.Ordinal);
        return unit;
    }

    public static LoopCombatant Knife(string id, string faction, int x, int y, int melee = 50, int wounds = 20)
    {
        return new LoopCombatant
        {
            Id = id, Faction = faction, Agility = 30, Melee = melee, Marksmanship = 20, Tgh = 30,
            Wounds = wounds, WoundsMax = wounds, Armour = 0, WeaponDamageSides = 10, WeaponBonus = 1,
            WeaponPen = 0, WeaponRange = 1, X = x, Y = y, Facing = "n",
        };
    }

    public static TacticalEncounterState Encounter(int seed, params LoopCombatant[] roster) =>
        TacticalLoop.StartTacticalEncounter("pier_nine_warehouse", roster, seed, TurnCatalog, Maps);

    public static AttackResult Shoot(
        TacticalEncounterState state, TurnOrderRng rng, string fireMode = "single",
        string? aimedLocation = null, bool melee = false, string attacker = "acolyte_a", string defender = "mark_a")
    {
        return TacticalLoop.ResolveAttack(
            state, attacker, defender, rng, TurnCatalog, Maps,
            melee: melee, reaction: "", fireMode: fireMode, aimedLocation: aimedLocation);
    }

    public static int FindSeed(Func<int, bool> predicate, int limit = 800)
    {
        for (var seed = 0; seed < limit; seed++)
            if (predicate(seed)) return seed;
        throw new InvalidOperationException($"no matching seed in 0..{limit - 1}");
    }

    public static string CopyDataDir()
    {
        var dest = Path.Combine(Path.GetTempPath(), "vi-rules-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dest);
        foreach (var file in Directory.GetFiles(TestPaths.FindDataDir()))
            File.Copy(file, Path.Combine(dest, Path.GetFileName(file)));
        foreach (var dir in Directory.GetDirectories(TestPaths.FindDataDir()))
        {
            var name = Path.GetFileName(dir);
            var target = Path.Combine(dest, name);
            Directory.CreateDirectory(target);
            foreach (var file in Directory.GetFiles(dir))
                File.Copy(file, Path.Combine(target, Path.GetFileName(file)));
        }
        return dest;
    }
}

sealed class RulesStubRng : IRng
{
    private readonly Queue<int> _values;
    public int Draws { get; private set; }
    public List<(int Min, int Max, int Value)> Log { get; } = [];

    public RulesStubRng(IEnumerable<int> values) => _values = new Queue<int>(values);

    public int Remaining => _values.Count;

    public int RandInt(int minInclusive, int maxInclusive)
    {
        if (_values.Count == 0)
            throw new InvalidOperationException($"stub exhausted after {Draws} draws; needed [{minInclusive},{maxInclusive}]");
        var value = _values.Dequeue();
        if (value < minInclusive || value > maxInclusive)
            throw new InvalidOperationException($"stub value {value} outside [{minInclusive},{maxInclusive}]");
        Draws++;
        Log.Add((minInclusive, maxInclusive, value));
        return value;
    }
}

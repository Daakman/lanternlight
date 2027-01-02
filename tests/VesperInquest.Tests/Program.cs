using System.Text.Json;
using VesperInquest.Core;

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

var data = GameData.LoadFromDirectory(TestPaths.FindDataDir());

// -- damage expressions (shared dice helper) -------------------------------
Test("damage expressions", () =>
{
    Eq(10, Dice.RollDamage(new StubRng([7]), "1d10+3"));
    Eq(11, Dice.RollDamage(new StubRng([2, 9]), "2d10"));
    Throws<FormatException>(() => Dice.RollDamage(new StubRng([1]), "banana"));
});

// -- progression (ported from test_progression.py) --------------------------
MemberSnapshot Hero()
{
    var snap = new MemberSnapshot
    {
        Name = "Hero",
        HomeworldId = "spire_city",
        CareerId = "lanternate_watcher",
        Characteristics = new Dictionary<string, int>
        {
            ["mel"] = 30, ["mrk"] = 30, ["str"] = 30, ["tgh"] = 30, ["agil"] = 30,
            ["int"] = 30, ["per"] = 40, ["wp"] = 35, ["prs"] = 40,
        },
        Skills = new Dictionary<string, int> { ["awareness"] = 10, ["interrogation"] = 10, ["intimidation"] = 10 },
        Talents = ["Sharp Watch"],
        MaxWounds = 12,
        Wounds = 12,
        SparksMax = 2,
        SparksCurrent = 2,
    };
    Progression.EnsureProgressionState(snap, data);
    return snap;
}
Test("advance costs xp and adds 10", () =>
{
    var c = Hero(); var before = c.Characteristics["mel"];
    Progression.AwardXp(c, 100);
    True(Progression.AdvanceCharacteristic(data, c, "mel"));
    Eq(0, c.Xp); Eq(1, c.CharacteristicAdvances["mel"]);
    Eq(before + 10, c.Characteristics["mel"]);
});
Test("advance requires xp", () => True(!Progression.AdvanceCharacteristic(data, Hero(), "mel")));
Test("second advance costs more", () =>
{
    var c = Hero(); Progression.AwardXp(c, 100 + 200);
    True(Progression.AdvanceCharacteristic(data, c, "mel"));
    True(Progression.AdvanceCharacteristic(data, c, "mel"));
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
    for (var i = 0; i < 8; i++) True(Progression.AdvanceCharacteristic(data, c, "mel"));
    True(!Progression.AdvanceCharacteristic(data, c, "mel")); // table exhausted
});
Test("sparks points", () =>
{
    var c = Hero(); True(Progression.SpendSparks(c)); Eq(1, c.SparksCurrent);
    c.SparksCurrent = 0; True(!Progression.SpendSparks(c));
});
Test("corruption thresholds and cap", () =>
{
    var c = Hero();
    Eq("10", string.Join(",", Progression.GainCorruption(c, 12)));
    Eq("20,30,40,50,60,70,80,90,100", string.Join(",", Progression.GainCorruption(c, 200)));
    Eq(100, c.Corruption);
    Eq("", string.Join(",", Progression.GainFracture(c, 5)));
});
Test("negative xp and meter gains rejected", () =>
{
    Throws<ArgumentOutOfRangeException>(() => Progression.AwardXp(Hero(), -1));
    Throws<ArgumentOutOfRangeException>(() => Progression.GainCorruption(Hero(), -1));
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
           Dice.RollDamage(new StubRng(c.GetProperty("values").EnumerateArray().Select(v => v.GetInt32())),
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

// -- progression parity fixtures (shared with prototype/tests/test_progression.py)
JsonElement ProgressionFixtures()
{
    return JsonDocument.Parse(File.ReadAllText(Path.Combine(TestPaths.FindTestsDir(), "progression_parity_fixtures.json"))).RootElement.Clone();
}

MemberSnapshot FixtureAdvanceCharacter(JsonElement? overrides = null)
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
    var character = new MemberSnapshot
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
        var mel = characteristics.Single(r => (string)r["id"]! == "mel");
        Eq(expected.GetProperty("mel_eligible").GetBoolean(), (bool)mel["eligible"]!);
        Eq(expected.GetProperty("mel_cost").GetInt32(), (int)mel["cost"]!);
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

// -- corruption / fracture parity (shared with prototype/tests/test_corruption_insanity.py)
JsonElement AfflictionFixtures()
{
    return JsonDocument.Parse(File.ReadAllText(Path.Combine(TestPaths.FindTestsDir(), "corruption_fracture_parity_fixtures.json"))).RootElement.Clone();
}

MemberSnapshot FixtureAfflictionCharacter(JsonElement spec)
{
    var fixtures = AfflictionFixtures();
    var baseSpec = fixtures.GetProperty("base_character");
    var chars = baseSpec.GetProperty("characteristics").EnumerateObject().ToDictionary(p => p.Name, p => p.Value.GetInt32());
    if (spec.TryGetProperty("characteristics", out var charOver))
        foreach (var p in charOver.EnumerateObject()) chars[p.Name] = p.Value.GetInt32();
    var talents = spec.TryGetProperty("talents", out var talentOver)
        ? talentOver.EnumerateArray().Select(v => v.GetString()!).ToList()
        : baseSpec.GetProperty("talents").EnumerateArray().Select(v => v.GetString()!).ToList();
    var character = new MemberSnapshot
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
        Fracture = spec.TryGetProperty("fracture", out var ins) ? ins.GetInt32() : 0,
        Blights = spec.TryGetProperty("blights", out var blights)
            ? blights.EnumerateArray().Select(v => v.GetString()!).ToList() : [],
        Disorders = spec.TryGetProperty("disorders", out var disorders)
            ? disorders.EnumerateArray().Select(d => new Dictionary<string, object?>
            {
                ["id"] = d.GetProperty("id").GetString()!,
                ["severity"] = d.GetProperty("severity").GetString()!,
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
Test("affliction fixtures: fracture stages", () =>
{
    foreach (var c in AfflictionFixtures().GetProperty("fracture_stages").EnumerateArray())
    {
        var stage = Fracture.GetFractureStage(c.GetProperty("fracture").GetInt32(), data);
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
Test("affliction fixtures: gain fracture", () =>
{
    foreach (var c in AfflictionFixtures().GetProperty("gain_fracture").EnumerateArray())
    {
        var character = FixtureAfflictionCharacter(c);
        var result = Fracture.GainFracture(new StubRng(FixtureValues(c)), character, c.GetProperty("points").GetInt32(), data);
        var expected = c.GetProperty("expected");
        var id = c.GetProperty("id").GetString() ?? "";
        Eq(expected.GetProperty("new").GetInt32(), result.New, id);
        True(result.ThresholdsCrossed.SequenceEqual(expected.GetProperty("thresholds_crossed").EnumerateArray().Select(v => v.GetInt32())), id);
        var expectedDisorders = expected.GetProperty("disorders").EnumerateArray()
            .Select(d => (d.GetProperty("id").GetString()!, d.GetProperty("severity").GetString()!)).ToList();
        True(character.Disorders.Select(d => (Convert.ToString(d.GetValueOrDefault("id")) ?? "", Convert.ToString(d.GetValueOrDefault("severity")) ?? "")).SequenceEqual(expectedDisorders), id);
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
        var result = Fracture.ResolveFearTest(new StubRng(FixtureValues(c)), character, c.GetProperty("fear_rating").GetInt32(), data);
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
            Eq(expected.GetProperty("fracture_awarded").GetInt32(), result.FractureAwarded, id);
            Eq(expected.GetProperty("fracture").GetInt32(), character.Fracture, id);
        }
        else if (expected.TryGetProperty("shock_id", out var none) && none.ValueKind == JsonValueKind.Null)
            True(result.ShockId is null, id);
        if (expected.TryGetProperty("jaded_reduction", out var case_hardened)) Eq(case_hardened.GetInt32(), result.JadedReduction, id);
    }
});
Test("affliction data files load", () =>
{
    True(data["corruption"].ValueKind == JsonValueKind.Object);
    True(data["fracture"].ValueKind == JsonValueKind.Object);
    Eq(12, data["corruption"].GetProperty("blights").GetArrayLength());
    Eq(12, data["fracture"].GetProperty("disorders").GetArrayLength());
});
Test("legacy saves hydrate empty affliction fields", () =>
{
    var generated = new MemberSnapshot { Name = "Test", HomeworldId = "foundry_world", CareerId = "case_scribe" };
    var payload = generated.ToDict();
    payload.Remove("blights");
    payload.Remove("disorders");
    payload.Remove("lost_to_hollow");
    payload.Remove("mind_shattered");
    var restored = MemberSnapshot.FromDict(payload);
    Eq(0, restored.Blights.Count);
    Eq(0, restored.Disorders.Count);
    True(!restored.LostToHollow && !restored.MindShattered);
});

// -- powers / perils parity (shared with prototype/tests/test_powers.py)
JsonElement PowersFixtures()
{
    return JsonDocument.Parse(File.ReadAllText(Path.Combine(TestPaths.FindTestsDir(), "powers_parity_fixtures.json"))).RootElement.Clone();
}

MemberSnapshot FixturePowersCharacter(JsonElement spec)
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
    var character = new MemberSnapshot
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
        Fracture = spec.TryGetProperty("fracture", out var ins) ? ins.GetInt32() : 0,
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
    Eq(12, data["perils"].GetProperty("hollow_backlash").GetArrayLength());
});
Test("generated characters have channeling defaults", () =>
{
    var c = new MemberSnapshot { Name = "Hero", HomeworldId = "spire_city", CareerId = "lanternate_watcher" };
    Eq(0, c.ChannelRating);
    Eq(0, c.KnownPowers.Count);
    Eq(0, c.SustainedPowers.Count);
});
Test("powers save roundtrip and legacy load", () =>
{
    var generated = new MemberSnapshot { Name = "Hero", HomeworldId = "spire_city", CareerId = "wick_listener" };
    generated.ChannelRating = 2;
    generated.KnownPowers.Add("wick_spark");
    generated.SustainedPowers.Add("lantern_veil");
    var loaded = MemberSnapshot.FromDict(generated.ToDict());
    Eq(2, loaded.ChannelRating);
    True(loaded.KnownPowers.SequenceEqual(new[] { "wick_spark" }));
    True(loaded.SustainedPowers.SequenceEqual(new[] { "lantern_veil" }));
    var payload = generated.ToDict();
    payload.Remove("channel_rating");
    payload.Remove("known_powers");
    payload.Remove("sustained_powers");
    var restored = MemberSnapshot.FromDict(payload);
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
            c.TryGetProperty("overdrive_bonus", out var push) ? push.GetInt32() : 0);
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
            c.TryGetProperty("mode", out var mode) ? mode.GetString()! : "unrestrained",
            c.TryGetProperty("overdrive_bonus", out var push) ? push.GetInt32() : 0);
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
        if (expected.TryGetProperty("fracture_gained", out var ig)) Eq(ig.GetInt32(), result.FractureGained, caseId);
        if (expected.TryGetProperty("fracture", out var fracture)) Eq(fracture.GetInt32(), character.Fracture, caseId);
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
            var result = Powers.RollHollowBacklash(new StubRng(values), data, bonus);
            Eq(expected.GetProperty("roll").GetInt32(), result.Roll);
            Eq(expected.GetProperty("id").GetString(), result.Id);
        }
    }
});

foreach (var extra in SparksGearParity.Collect(data))
    tests.Add(extra);
foreach (var extra in InvestigationParity.Collect(data))
    tests.Add(extra);
tests.AddRange(PartySaveTests.RunAll());
tests.AddRange(LegacySaveMigrationTests.RunAll());
tests.AddRange(LegacySaveDirectoryMigrationTests.RunAll());
tests.AddRange(BestiaryTests.RunAll());
tests.AddRange(CaseEngineTests.RunAll());
tests.AddRange(CharGenTests.RunAll());
tests.AddRange(DowntimeTests.RunAll());
tests.AddRange(CampaignTests.RunAll());
tests.AddRange(TacticalGridTests.RunAll());
tests.AddRange(TacticalLoopTests.RunAll());
tests.AddRange(TurnOrderRulesTests.RunAll());
tests.AddRange(GameShellTests.RunAll());
tests.AddRange(ShellExceptionTests.RunAll());
tests.AddRange(ShellContentTests.RunAll());
tests.AddRange(ContentLintTests.RunAll());
tests.AddRange(IsoMathTests.RunAll());
tests.AddRange(AmmoDisplayLayoutTests.RunAll());
tests.AddRange(IsoRoomLayoutTests.RunAll());
tests.AddRange(EmberreachPlaythroughTests.RunAll());
tests.AddRange(PartyHubDriftTests.RunAll());
tests.AddRange(EmberreachMeterTests.RunAll());
tests.AddRange(GoldenTranscriptTests.RunAll());
tests.AddRange(AuditFixTests.RunAll());
tests.AddRange(HardeningTests.RunAll());
tests.AddRange(DefectFixTests.RunAll());
tests.AddRange(AuditRegressionTests.RunAll());
tests.AddRange(PlaytestFixTests.RunAll());
tests.AddRange(Audit3FixTests.RunAll());
tests.AddRange(WalkFixTests.RunAll());
tests.AddRange(ClickCleanupTests.RunAll());
tests.AddRange(ExplorePickDecisionTests.RunAll());
tests.AddRange(NpcDialogueMenuTests.RunAll());
tests.AddRange(NpcTokenColorTests.RunAll());
tests.AddRange(WipeRecoveryTests.RunAll());
tests.AddRange(TransitionGuardTests.RunAll());
tests.AddRange(QaPlaytestFixTests.RunAll());
tests.AddRange(FuzzHardeningTests.RunAll());
tests.AddRange(FuzzGameBugTests.RunAll());
tests.AddRange(AuditBatchFixTests.RunAll());
tests.AddRange(CombatAuditFixTests.RunAll());
tests.AddRange(UiActionGuardTests.RunAll());
tests.AddRange(DialogueCharacterStateTests.RunAll());
tests.AddRange(WiredSystemsTests.RunAll());
tests.AddRange(ForbiddenTermsTests.RunAll());
tests.AddRange(EnvVarRenameTests.RunAll());
tests.AddRange(ArrivalPersistenceTests.RunAll());
tests.AddRange(CatalogRefactorTests.RunAll());
tests.AddRange(RngRefactorTests.RunAll());
tests.AddRange(RulesRefactorTests.Collect());
tests.AddRange(GridStage4Tests.RunAll());
tests.AddRange(VesperInquest.Tests.Refactor.Entities.EntitiesRefactorSuite.RunAll());
tests.AddRange(CombatRefactorTests.RunAll());
tests.AddRange(CampaignRefactorSuite.RunAll());
tests.AddRange(PersistenceRefactorTests.RunAll());
tests.AddRange(SessionSuite.RunAll());
tests.AddRange(HudStage4Suite.RunAll());
tests.AddRange(RefactorInputTests.RunAll());
tests.AddRange(RendererRefactorTests.RunAll());
tests.AddRange(HarnessRefactorTests.RunAll());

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

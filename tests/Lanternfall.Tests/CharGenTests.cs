using System.Text.Json;
using System.Text.RegularExpressions;
using Lanternfall.Core;

static class CharGenTests
{
    static readonly string[] MemberKeys =
    [
        "name", "homeworld_id", "career_id", "characteristics", "skills", "talents", "traits", "gear",
        "max_wounds", "wounds", "corruption", "insanity", "fate_points", "xp", "psychic", "xp_total",
        "xp_spent", "career_rank", "career_rank_title", "channel_rating", "fate_max", "fate_current",
        "inventory", "equipped_gear", "influence",
    ];

    public static List<(string Name, Action Body)> RunAll()
    {
        var tests = new List<(string, Action)>();
        void Test(string name, Action body) => tests.Add((name, body));

        JsonElement Fixtures()
        {
            var root = Path.GetDirectoryName(FindDataDir())!;
            return JsonDocument.Parse(File.ReadAllText(Path.Combine(root, "tests", "chargen_parity_fixtures.json"))).RootElement.Clone();
        }

        Test("chargen loads six homeworlds, backgrounds, careers, and ten omens", () =>
        {
            var catalog = CharGen.LoadChargenData();
            Eq(6, catalog.Root.GetProperty("homeworlds").GetArrayLength());
            Eq(6, catalog.Root.GetProperty("backgrounds").GetArrayLength());
            Eq(6, catalog.Root.GetProperty("careers").GetArrayLength());
            Eq(10, catalog.Root.GetProperty("omens").GetArrayLength());
            Eq(6, catalog.Root.GetProperty("homeworlds").EnumerateArray().Select(e => e.GetProperty("id").GetString()).Distinct().Count());
            foreach (var homeworld in catalog.Root.GetProperty("homeworlds").EnumerateArray())
            {
                var mods = homeworld.GetProperty("characteristic_modifiers").EnumerateObject().Select(p => p.Value.GetInt32()).OrderBy(v => v).ToArray();
                True(mods.SequenceEqual(new[] { -5, 5 }), homeworld.GetProperty("id").GetString() ?? "");
                True(homeworld.GetProperty("wounds_base").GetInt32() >= 0);
                True(homeworld.GetProperty("sparks_base").GetInt32() >= 0);
            }
            foreach (var career in catalog.Root.GetProperty("careers").EnumerateArray())
            {
                Eq(400, career.GetProperty("starting_xp").GetInt32());
                True(!string.IsNullOrWhiteSpace(career.GetProperty("rank_1_title").GetString()));
                Eq(3, career.GetProperty("aptitudes").GetArrayLength());
            }
        });

        Test("chargen text stays original", () =>
        {
            var root = Path.GetDirectoryName(FindDataDir())!;
            var blob = File.ReadAllText(Path.Combine(root, "data", "chargen.json"))
                       + File.ReadAllText(Path.Combine(root, "design", "13-character-creation-spec.md"));
            var forbidden = new Regex(
                @"\b(bolter|lasgun|psyker|warp|chaos|imperium|inquisitor|adeptus|servitor|ork|eldar|tyranid|astartes|" + "auto" + "gun|" + "data" + "slate|" + "tech" + "-use|" + "medi" + @"cae)\b",
                RegexOptions.IgnoreCase);
            True(!forbidden.IsMatch(blob), "forbidden term in chargen text");
        });

        Test("chargen validation rejects duplicate ids and broken omen ranges", () =>
        {
            var path = Path.Combine(FindDataDir(), "chargen.json");
            var node = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(path))!.AsObject();
            var homeworlds = node["homeworlds"]!.AsArray();
            homeworlds[1]!["id"] = homeworlds[0]!["id"]!.GetValue<string>();
            ThrowsCode(() => CharGen.ValidateChargenData(JsonDocument.Parse(node.ToJsonString()).RootElement.Clone()), "duplicate_id");

            node = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(path))!.AsObject();
            node["omens"]!.AsArray()[1]!["min"] = 12;
            ThrowsCode(() => CharGen.ValidateChargenData(JsonDocument.Parse(node.ToJsonString()).RootElement.Clone()), "invalid_omen_ranges");
        });

        Test("rolled characteristics include an even 2d10 total across seeds 0..999", () =>
        {
            var catalog = CharGen.LoadChargenData();
            var foundEven = false;
            for (var seed = 0; seed < 1000 && !foundEven; seed++)
            {
                var rolled = CharGen.RollCharacteristics(catalog, "ash_hab_stacks", seed: seed);
                var totals = (Dictionary<string, int>)rolled["base_rolls"]!;
                foundEven = totals.Values.Any(total => total % 2 == 0);
            }
            True(foundEven, "rolled 2d10 totals were all odd across seeds 0..999");
        });

        Test("chargen rolled fixtures", () =>
        {
            var catalog = CharGen.LoadChargenData();
            foreach (var c in Fixtures().GetProperty("rolled").EnumerateArray())
            {
                var got = CharGen.RollCharacteristics(
                    catalog, c.GetProperty("homeworld_id").GetString()!,
                    dice: IntList(c.GetProperty("dice")),
                    rerollLowest: c.GetProperty("reroll_lowest").GetBoolean());
                AssertMap(c.GetProperty("expected").GetProperty("base_rolls"), (Dictionary<string, int>)got["base_rolls"]!, c.GetProperty("id").GetString()!);
                AssertMap(c.GetProperty("expected").GetProperty("characteristics"), (Dictionary<string, int>)got["characteristics"]!, c.GetProperty("id").GetString()!);
            }
        });

        Test("chargen reroll-lowest fixtures", () =>
        {
            var catalog = CharGen.LoadChargenData();
            foreach (var c in Fixtures().GetProperty("reroll_lowest").EnumerateArray())
            {
                var got = CharGen.RollCharacteristics(
                    catalog, c.GetProperty("homeworld_id").GetString()!,
                    dice: IntList(c.GetProperty("dice")), rerollLowest: true,
                    rerollDice: IntList(c.GetProperty("reroll_dice")));
                Eq(c.GetProperty("expected").GetProperty("rerolled_characteristic").GetString(), (string?)got["rerolled_characteristic"]);
                AssertMap(c.GetProperty("expected").GetProperty("base_rolls"), (Dictionary<string, int>)got["base_rolls"]!, c.GetProperty("id").GetString()!);
                AssertMap(c.GetProperty("expected").GetProperty("characteristics"), (Dictionary<string, int>)got["characteristics"]!, c.GetProperty("id").GetString()!);
            }
        });

        Test("chargen point-buy fixtures", () =>
        {
            var catalog = CharGen.LoadChargenData();
            foreach (var c in Fixtures().GetProperty("point_buy").EnumerateArray())
            {
                var got = CharGen.AllocatePointBuy(catalog, IntMap(c.GetProperty("allocations")), c.GetProperty("homeworld_id").GetString());
                AssertMap(c.GetProperty("expected").GetProperty("characteristics"), (Dictionary<string, int>)got["characteristics"]!, c.GetProperty("id").GetString()!);
                Eq(60, (int)got["points_spent"]!);
            }
        });

        Test("chargen point-buy errors", () =>
        {
            var catalog = CharGen.LoadChargenData();
            foreach (var c in Fixtures().GetProperty("point_buy_errors").EnumerateArray())
                ThrowsCode(() => CharGen.AllocatePointBuy(catalog, IntMap(c.GetProperty("allocations"))), c.GetProperty("code").GetString()!);
        });

        Test("chargen omen fixtures", () =>
        {
            var catalog = CharGen.LoadChargenData();
            foreach (var c in Fixtures().GetProperty("omens").EnumerateArray())
                Eq(c.GetProperty("expected_id").GetString(), CharGen.LookupOmen(c.GetProperty("roll").GetInt32(), catalog).GetProperty("id").GetString());
            ThrowsCode(() => CharGen.LookupOmen(0, catalog), "invalid_roll");
        });

        Test("chargen build_character fixtures", () =>
        {
            var catalog = CharGen.LoadChargenData();
            foreach (var c in Fixtures().GetProperty("build_character").EnumerateArray())
            {
                var spec = c.GetProperty("input");
                var got = CharGen.BuildCharacter(
                    catalog,
                    spec.GetProperty("name").GetString()!,
                    spec.GetProperty("homeworld_id").GetString()!,
                    spec.GetProperty("background_id").GetString()!,
                    spec.GetProperty("career_id").GetString()!,
                    spec.GetProperty("stat_mode").GetString()!,
                    allocations: spec.TryGetProperty("allocations", out var alloc) ? IntMap(alloc) : null,
                    dice: spec.TryGetProperty("dice", out var dice) ? IntList(dice) : null,
                    rerollLowest: spec.TryGetProperty("reroll_lowest", out var rr) && rr.GetBoolean(),
                    rerollDice: spec.TryGetProperty("reroll_dice", out var rd) ? IntList(rd) : null,
                    talentChoice: spec.GetProperty("talent_choice").GetString(),
                    skillChoice: spec.GetProperty("skill_choice").GetString(),
                    woundsRoll: spec.GetProperty("wounds_roll").GetInt32(),
                    sparksRoll: spec.GetProperty("sparks_roll").GetInt32(),
                    omenRoll: spec.GetProperty("omen_roll").GetInt32());
                AssertMember(c.GetProperty("expected_member"), got.Member, c.GetProperty("id").GetString()!);
                AssertSummary(c.GetProperty("expected_summary"), got.Summary, c.GetProperty("id").GetString()!);
                var restored = MemberSnapshot.FromDict(got.Member.ToDict());
                Eq(spec.GetProperty("name").GetString(), restored.Name);
            }
        });

        Test("chargen generate_random_acolyte fixtures", () =>
        {
            var catalog = CharGen.LoadChargenData();
            foreach (var c in Fixtures().GetProperty("generate_random_acolyte").EnumerateArray())
            {
                var got = CharGen.GenerateRandomAcolyte(catalog, c.GetProperty("name").GetString()!, c.GetProperty("seed").GetInt32());
                AssertMember(c.GetProperty("expected_member"), got.Member, c.GetProperty("seed").GetInt32().ToString());
                AssertSummary(c.GetProperty("expected_summary"), got.Summary, c.GetProperty("seed").GetInt32().ToString());
                var again = CharGen.GenerateRandomAcolyte(catalog, c.GetProperty("name").GetString()!, c.GetProperty("seed").GetInt32());
                Eq(got.Member.CareerId, again.Member.CareerId);
                True(got.Member.Characteristics.OrderBy(p => p.Key).SequenceEqual(again.Member.Characteristics.OrderBy(p => p.Key)));
            }
        });

        Test("chargen build rejects bad choices", () =>
        {
            var catalog = CharGen.LoadChargenData();
            ThrowsCode(() => CharGen.BuildCharacter(
                catalog, "Mira Venn", "ash_hab_stacks", "dock_clerk", "case_scribe", "rolled",
                dice: [1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 1, 2, 3, 4, 5, 6, 7, 8],
                talentChoice: "roof_landing", skillChoice: "survey",
                woundsRoll: 3, sparksRoll: 8, omenRoll: 25), "invalid_talent_choice");
            ThrowsCode(() => CharGen.BuildCharacter(
                catalog, "Mira Venn", "ash_hab_stacks", "dock_clerk", "case_scribe", "mystery",
                talentChoice: "dock_sense", skillChoice: "survey",
                woundsRoll: 3, sparksRoll: 8, omenRoll: 25), "invalid_stat_mode");
        });

        return tests;
    }

    static List<int> IntList(JsonElement element) =>
        element.EnumerateArray().Select(v => v.GetInt32()).ToList();

    static Dictionary<string, int> IntMap(JsonElement element) =>
        element.EnumerateObject().ToDictionary(p => p.Name, p => p.Value.GetInt32());

    static void AssertMap(JsonElement expected, Dictionary<string, int> actual, string id)
    {
        foreach (var prop in expected.EnumerateObject())
            Eq(prop.Value.GetInt32(), actual[prop.Name], $"{id}:{prop.Name}");
        Eq(expected.EnumerateObject().Count(), actual.Count, id);
    }

    static void AssertMember(JsonElement expected, MemberSnapshot member, string id)
    {
        var actual = member.ToDict();
        foreach (var key in MemberKeys)
        {
            True(expected.TryGetProperty(key, out var exp), $"{id} missing {key}");
            AssertValue(exp, actual[key], $"{id}.{key}");
        }
    }

    static void AssertSummary(JsonElement expected, Dictionary<string, object?> actual, string id)
    {
        foreach (var prop in expected.EnumerateObject())
        {
            True(actual.ContainsKey(prop.Name), $"{id} missing summary {prop.Name}");
            AssertValue(prop.Value, actual[prop.Name], $"{id}.{prop.Name}");
        }
    }

    static void AssertValue(JsonElement expected, object? actual, string what)
    {
        switch (expected.ValueKind)
        {
            case JsonValueKind.Null:
                True(actual is null, what);
                break;
            case JsonValueKind.True:
            case JsonValueKind.False:
                Eq(expected.GetBoolean(), Convert.ToBoolean(actual), what);
                break;
            case JsonValueKind.Number:
                Eq(expected.GetInt32(), Convert.ToInt32(actual), what);
                break;
            case JsonValueKind.String:
                Eq(expected.GetString(), Convert.ToString(actual), what);
                break;
            case JsonValueKind.Array:
                var expList = expected.EnumerateArray().Select(v => v.ValueKind == JsonValueKind.Number ? (object)v.GetInt32() : v.GetString()!).ToList();
                var actList = ((System.Collections.IEnumerable)actual!).Cast<object>().Select(v => v is int or long ? Convert.ToInt32(v) : v).ToList();
                Eq(expList.Count, actList.Count, what);
                for (var i = 0; i < expList.Count; i++)
                {
                    if (expList[i] is int ei)
                        Eq(ei, Convert.ToInt32(actList[i]), $"{what}[{i}]");
                    else
                        Eq(Convert.ToString(expList[i]), Convert.ToString(actList[i]), $"{what}[{i}]");
                }
                break;
            case JsonValueKind.Object:
                var dict = actual as Dictionary<string, int> ?? ((Dictionary<string, object?>)actual!).ToDictionary(p => p.Key, p => Convert.ToInt32(p.Value));
                AssertMap(expected, dict, what);
                break;
            default:
                throw new InvalidOperationException($"unsupported json kind for {what}");
        }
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
        catch (CharGenException ex) when (ex.Code == code) { return; }
        throw new InvalidOperationException($"expected CharGenException {code}");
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

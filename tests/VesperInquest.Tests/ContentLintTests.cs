using System.Text.Json;
using System.Text.Json.Nodes;
using VesperInquest.Core;

/// <summary>
/// Content lint: shipped balance numbers and catalog windows.
/// Loaders keep structural checks. These tests pin the current data/*.json
/// balance so a later data-only PR can change a number without editing engines.
/// </summary>
static class ContentLintTests
{
    public static List<(string Name, Action Body)> RunAll()
    {
        var tests = new List<(string, Action)>();
        void Test(string name, Action body) => tests.Add((name, body));
        var data = GameData.LoadFromDirectory(TestPaths.FindDataDir());

        Test("content lint investigation balance defaults", () =>
        {
            var payload = data["investigation"];
            Eq(0, payload.GetProperty("discretion").GetProperty("min").GetInt32());
            Eq(100, payload.GetProperty("discretion").GetProperty("max").GetInt32());
            Eq(50, payload.GetProperty("discretion").GetProperty("default").GetInt32());
            True(payload.GetProperty("discretion").GetProperty("bands").EnumerateArray()
                .Select(band => band.GetProperty("id").GetString())
                .SequenceEqual(new[] { "compromised", "watched", "unnoticed", "ghost_retinue", "invisible" }));
            var expectedMods = new Dictionary<string, int>
            {
                ["compromised"] = -20, ["watched"] = -10, ["unnoticed"] = 0, ["ghost_retinue"] = 10, ["invisible"] = 20,
            };
            foreach (var band in payload.GetProperty("discretion").GetProperty("bands").EnumerateArray())
                Eq(expectedMods[band.GetProperty("id").GetString()!], band.GetProperty("covert_modifier").GetInt32());
            var eventIds = payload.GetProperty("discretion").GetProperty("events").EnumerateArray()
                .Select(ev => ev.GetProperty("id").GetString()!).ToHashSet();
            foreach (var required in new[] { "loud_firefight", "flash_lanternate_seal", "quiet_bribe", "clean_extraction", "burn_cover", "false_identity_check_pass" })
                True(eventIds.Contains(required), required);
            var expectedAvail = new Dictionary<string, int>
            {
                ["everyday"] = 30, ["common"] = 20, ["stocked"] = 10, ["standard"] = 0, ["uncommon"] = -10,
                ["scarce"] = -20, ["rare"] = -30, ["hoarded"] = -40, ["fabled"] = -60,
            };
            foreach (var (key, value) in expectedAvail)
                Eq(value, payload.GetProperty("availability_modifiers").GetProperty(key).GetInt32());
            Eq(-10, payload.GetProperty("requisition").GetProperty("seal_trade").GetProperty("discretion_delta").GetInt32());
            Eq(10, payload.GetProperty("requisition").GetProperty("seal_trade").GetProperty("sway_bonus").GetInt32());
            Eq(25, payload.GetProperty("sway").GetProperty("default").GetInt32());
        });

        Test("content lint affliction thresholds and table windows", () =>
        {
            True(data["corruption"].GetProperty("thresholds").EnumerateArray().Select(v => v.GetInt32()).SequenceEqual(new[] { 30, 60, 90 }));
            Eq(100, data["corruption"].GetProperty("lost_at").GetInt32());
            True(data["corruption"].GetProperty("stages").EnumerateArray().Select(s => s.GetProperty("id").GetString())
                .SequenceEqual(new[] { "untouched", "tainted", "deeply_blighted", "hollow_touched", "lost_to_hollow" }));
            var blightCount = data["corruption"].GetProperty("blights").GetArrayLength();
            True(blightCount is >= 10 and <= 12);
            Eq(12, blightCount);
            True(data["fracture"].GetProperty("thresholds").EnumerateArray().Select(v => v.GetInt32()).SequenceEqual(new[] { 10, 40, 60, 80 }));
            Eq(100, data["fracture"].GetProperty("shattered_at").GetInt32());
            True(data["fracture"].GetProperty("stages").EnumerateArray().Select(s => s.GetProperty("id").GetString())
                .SequenceEqual(new[] { "steady", "unsettled", "disturbed", "unhinged", "deranged", "shattered_mind" }));
            var disorderCount = data["fracture"].GetProperty("disorders").GetArrayLength();
            True(disorderCount is >= 10 and <= 12);
            Eq(12, disorderCount);
            var ratings = data["fracture"].GetProperty("fear_ratings").EnumerateArray().ToList();
            True(ratings.Select(r => r.GetProperty("rating").GetInt32()).SequenceEqual(new[] { 1, 2, 3, 4 }));
            True(ratings.Select(r => r.GetProperty("modifier").GetInt32()).SequenceEqual(new[] { 0, -10, -20, -30 }));
        });

        Test("content lint catalog count windows", () =>
        {
            var talentCount = data["talents"].GetProperty("talents").GetArrayLength();
            True(talentCount is >= 18 and <= 24);
            Eq(24, talentCount);
            var armourCount = data["armour"].GetProperty("armour").GetArrayLength();
            True(armourCount is >= 10 and <= 12);
            Eq(12, armourCount);
            var gearCount = data["gear"].GetProperty("gear").GetArrayLength();
            True(gearCount is >= 12 and <= 15);
            Eq(14, gearCount);
            var powerCount = data["powers"].GetProperty("powers").GetArrayLength();
            True(powerCount is >= 15 and <= 20);
            Eq(18, powerCount);
            True(data["powers"].GetProperty("disciplines").EnumerateArray().Select(d => d.GetProperty("id").GetString()!)
                .ToHashSet().SetEquals(new[] { "luminance", "resonance", "mending", "veilcraft", "read_the_room" }));
            var rippleCount = data["perils"].GetProperty("hollow_ripples").GetArrayLength();
            True(rippleCount is >= 10 and <= 12);
            Eq(12, rippleCount);
            var perilCount = data["perils"].GetProperty("hollow_backlash").GetArrayLength();
            True(perilCount is >= 10 and <= 12);
            Eq(12, perilCount);
        });

        Test("content lint progression and fate defaults", () =>
        {
            Eq(8, data["progression"].GetProperty("career_ranks").GetArrayLength());
            Eq(4, data["progression"].GetProperty("characteristic_advance").GetProperty("max_advances").GetInt32());
            Eq(5, data["progression"].GetProperty("characteristic_advance").GetProperty("bonus_per_advance").GetInt32());
            Eq(3, data["progression"].GetProperty("skill_training").GetProperty("max_tier").GetInt32());
            Eq(2, data["sparks"].GetProperty("starting_sparks_max").GetInt32());
            True(data["sparks"].GetProperty("uses").EnumerateArray().Select(u => u.GetProperty("id").GetString()!)
                .ToHashSet().SetEquals(new[] { "reroll_failed_test", "add_bonus_dos", "heal_d5_wounds", "shrug_stun_and_fatigue", "auto_win_initiative" }));
            Eq("burn_spark", data["sparks"].GetProperty("burn").GetProperty("id").GetString());
            True(data["conditions"].GetProperty("conditions").EnumerateArray().Select(c => c.GetProperty("id").GetString()!)
                .ToHashSet().SetEquals(new[] { "stunned", "concussed", "bleeding", "blinded", "prone", "deafened", "burning", "fatigued", "unconscious" }));
        });

        Test("content lint perils mode balance", () =>
        {
            var modes = data["perils"].GetProperty("casting_modes");
            True(!modes.GetProperty("restrained").GetProperty("triggers_ripples_on_doubles").GetBoolean());
            True(modes.GetProperty("unrestrained").GetProperty("triggers_ripples_on_doubles").GetBoolean());
            True(modes.GetProperty("overdriven").GetProperty("always_triggers_ripples").GetBoolean());
            Eq(75, modes.GetProperty("overdriven").GetProperty("overdriven_perils_at").GetInt32());
            True(data["perils"].GetProperty("doubles").EnumerateArray().Select(v => v.GetInt32())
                .SequenceEqual(new[] { 11, 22, 33, 44, 55, 66, 77, 88, 99, 100 }));
        });

        Test("content lint loader accepts balance changes outside old pins", () =>
        {
            WithCopiedData(tmp =>
            {
                Mutate(tmp, "investigation.json", node =>
                {
                    node["discretion"]!["default"] = 40;
                    node["sway"]!["default"] = 30;
                });
                Mutate(tmp, "armour.json", node =>
                {
                    var armour = node["armour"]!.AsArray();
                    var extra = armour[^1]!.DeepClone().AsObject();
                    extra["id"] = "lint_extra_mail";
                    extra["name"] = "Lint Extra Mail";
                    armour.Add(extra);
                });
                Mutate(tmp, "talents.json", node =>
                {
                    var talents = node["talents"]!.AsArray();
                    var extra = talents[^1]!.DeepClone().AsObject();
                    extra["id"] = "lint_extra_talent";
                    extra["name"] = "Lint Extra Talent";
                    extra["prerequisites"] = new JsonObject();
                    talents.Add(extra);
                });
                Mutate(tmp, "corruption.json", node =>
                {
                    node["thresholds"] = new JsonArray(25, 55, 85);
                });
                var loaded = GameData.LoadFromDirectory(tmp);
                Eq(40, loaded["investigation"].GetProperty("discretion").GetProperty("default").GetInt32());
                Eq(13, loaded["armour"].GetProperty("armour").GetArrayLength());
                Eq(25, loaded["talents"].GetProperty("talents").GetArrayLength());
                True(loaded["corruption"].GetProperty("thresholds").EnumerateArray().Select(v => v.GetInt32()).SequenceEqual(new[] { 25, 55, 85 }));
            });
        });

        Test("content lint loader still rejects missing required field", () =>
        {
            AssertLoaderFails(tmp => Mutate(tmp, "talents.json", node => node["talents"]![0]!.AsObject().Remove("description")), "description");
        });

        Test("content lint loader still rejects duplicate id", () =>
        {
            AssertLoaderFails(tmp => Mutate(tmp, "talents.json", node =>
            {
                var talents = node["talents"]!.AsArray();
                talents.Add(talents[0]!.DeepClone());
            }), "duplicate id");
        });

        Test("content lint loader still rejects broken cross-reference", () =>
        {
            AssertLoaderFails(tmp => Mutate(tmp, "skills.json", node =>
            {
                node["skills"]![0]!["characteristic"] = "not_a_stat";
            }), "unknown characteristic");
        });

        return tests;
    }

    static void AssertLoaderFails(Action<string> mutate, string expected)
    {
        WithCopiedData(tmp =>
        {
            mutate(tmp);
            try
            {
                GameData.LoadFromDirectory(tmp);
                throw new InvalidOperationException("expected loader validation to fail");
            }
            catch (InvalidDataException ex)
            {
                True(ex.Message.Contains(expected, StringComparison.OrdinalIgnoreCase), ex.Message);
            }
        });
    }

    static void Mutate(string dataDir, string filename, Action<JsonNode> mutate)
    {
        var path = Path.Combine(dataDir, filename);
        var node = JsonNode.Parse(File.ReadAllText(path))!;
        mutate(node);
        File.WriteAllText(path, node.ToJsonString());
    }

    static void WithCopiedData(Action<string> body)
    {
        var tmp = Path.Combine(Path.GetTempPath(), "vesperinquest-content-lint-" + Guid.NewGuid().ToString("N"));
        CopyDirectory(TestPaths.FindDataDir(), tmp);
        try { body(tmp); }
        finally
        {
            if (Directory.Exists(tmp)) Directory.Delete(tmp, true);
        }
    }

    static void CopyDirectory(string source, string dest)
    {
        Directory.CreateDirectory(dest);
        foreach (var dir in Directory.GetDirectories(source, "*", SearchOption.AllDirectories))
            Directory.CreateDirectory(dir.Replace(source, dest));
        foreach (var file in Directory.GetFiles(source, "*", SearchOption.AllDirectories))
            File.Copy(file, file.Replace(source, dest), overwrite: true);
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
}

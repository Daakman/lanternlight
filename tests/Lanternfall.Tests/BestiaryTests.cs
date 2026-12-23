using System.Text.Json;
using System.Text.RegularExpressions;
using Lanternfall.Core;

static class BestiaryTests
{
    public static List<(string Name, Action Body)> RunAll()
    {
        var tests = new List<(string, Action)>();
        void Test(string name, Action body) => tests.Add((name, body));

        JsonElement Fixtures()
        {
            var root = Path.GetDirectoryName(FindDataDir())!;
            return JsonDocument.Parse(File.ReadAllText(Path.Combine(root, "tests", "bestiary_parity_fixtures.json"))).RootElement.Clone();
        }

        Test("bestiary loads twenty adversaries, five per faction", () =>
        {
            var catalog = Bestiary.LoadBestiary();
            Eq(20, catalog.Adversaries.Count);
            var counts = catalog.Adversaries.GroupBy(a => a.Faction).ToDictionary(g => g.Key, g => g.Count());
            Eq(5, counts["spire_underworld"]);
            Eq(5, counts["hollow_cult"]);
            Eq(5, counts["unlight_horrors"]);
            Eq(5, counts["rogue_mechanisms"]);
            Eq(20, catalog.Adversaries.Select(a => a.Id).Distinct().Count());
            foreach (var entry in catalog.Adversaries)
            {
                True(catalog.CharacteristicIds.All(entry.Characteristics.ContainsKey), entry.Id);
                True(catalog.ArmourLocations.All(entry.ArmourByLocation.ContainsKey), entry.Id);
                True(entry.Wounds > 0 && entry.ThreatRating > 0 && entry.Weapons.Count > 0, entry.Id);
            }
        });

        Test("bestiary text stays original", () =>
        {
            var root = Path.GetDirectoryName(FindDataDir())!;
            var blob = File.ReadAllText(Path.Combine(root, "data", "bestiary.json"))
                       + File.ReadAllText(Path.Combine(root, "design", "11-bestiary-and-encounters-spec.md"));
            var forbidden = new Regex(
                @"\b(bolter|lasgun|psyker|warp|chaos|imperium|inquisitor|adeptus|servitor|ork|eldar|tyranid|astartes|" + "auto" + "gun|" + "data" + "slate|" + "tech" + "-use|" + "medi" + @"cae)\b",
                RegexOptions.IgnoreCase);
            True(!forbidden.IsMatch(blob), "forbidden term in bestiary text");
        });

        Test("get and filter adversaries", () =>
        {
            var catalog = Bestiary.LoadBestiary();
            Eq("Gutter-Knife Pack", Bestiary.GetAdversary("gutter_knife_pack", catalog).Name);
            ThrowsCode(() => Bestiary.GetAdversary("nope", catalog), "unknown_adversary");
            True(Bestiary.FilterAdversaries(catalog, faction: "spire_underworld", tier: "minion")
                .Select(a => a.Id).SequenceEqual(new[] { "gutter_knife_pack" }));
            True(Bestiary.FilterAdversaries(catalog, maxThreat: 20).Select(a => a.Id)
                .SequenceEqual(new[] { "gutter_knife_pack", "unlight_initiate", "wisp_stalker", "feral_lumen_drone" }));
            True(Bestiary.FilterAdversaries(catalog, aiRole: "sniper").Select(a => a.Id)
                .SequenceEqual(new[] { "chem_needle_adept" }));
        });

        Test("validation rejects duplicate ids and unknown factions", () =>
        {
            var path = Path.Combine(FindDataDir(), "bestiary.json");
            using var doc = JsonDocument.Parse(File.ReadAllText(path));
            var adversaries = JsonSerializer.Deserialize<List<Dictionary<string, JsonElement>>>(
                doc.RootElement.GetProperty("adversaries").GetRawText())!;
            adversaries[1]["id"] = adversaries[0]["id"];
            var rebuilt = Rebuild(doc.RootElement, adversaries);
            ThrowsCode(() => Bestiary.ValidateBestiary(rebuilt), "duplicate_id");

            adversaries = JsonSerializer.Deserialize<List<Dictionary<string, JsonElement>>>(
                doc.RootElement.GetProperty("adversaries").GetRawText())!;
            adversaries[0]["faction"] = JsonDocument.Parse("\"not_a_faction\"").RootElement.Clone();
            rebuilt = Rebuild(doc.RootElement, adversaries);
            ThrowsCode(() => Bestiary.ValidateBestiary(rebuilt), "invalid_faction");
        });

        Test("encounter budget fixtures", () =>
        {
            var catalog = Bestiary.LoadBestiary();
            foreach (var c in Fixtures().GetProperty("budgets").EnumerateArray())
            {
                Eq(c.GetProperty("expected").GetInt32(),
                    Bestiary.CalculateEncounterBudget(
                        c.GetProperty("party_size").GetInt32(),
                        c.GetProperty("average_rank").GetInt32(),
                        c.GetProperty("difficulty").GetString()!,
                        catalog),
                    c.GetProperty("id").GetString() ?? "");
            }
            ThrowsCode(() => Bestiary.CalculateEncounterBudget(0, 1, "standard", catalog), "invalid_party_size");
            ThrowsCode(() => Bestiary.CalculateEncounterBudget(4, 9, "standard", catalog), "invalid_rank");
            ThrowsCode(() => Bestiary.CalculateEncounterBudget(4, 1, "impossible", catalog), "invalid_difficulty");
        });

        Test("evaluate encounter fixtures", () =>
        {
            var catalog = Bestiary.LoadBestiary();
            foreach (var c in Fixtures().GetProperty("evaluate").EnumerateArray())
            {
                var ids = c.GetProperty("adversary_ids").EnumerateArray().Select(v => v.GetString()!).ToList();
                var got = Bestiary.EvaluateEncounter(catalog, ids, c.GetProperty("party_size").GetInt32(), c.GetProperty("average_rank").GetInt32());
                var expected = c.GetProperty("expected");
                var id = c.GetProperty("id").GetString() ?? "";
                Eq(expected.GetProperty("total_threat").GetInt32(), got.TotalThreat, id);
                Eq(expected.GetProperty("budget_ratio_milli").GetInt32(), got.BudgetRatioMilli, id);
                Eq(expected.GetProperty("budget_ratio").GetDouble(), got.BudgetRatio, id);
                Eq(expected.GetProperty("difficulty_band").GetString(), got.DifficultyBand, id);
                Eq(expected.GetProperty("max_fear_rating").GetInt32(), got.MaxFearRating, id);
                Eq(expected.GetProperty("has_swarm").GetBoolean(), got.HasSwarm, id);
                Eq(expected.GetProperty("standard_budget").GetInt32(), got.StandardBudget, id);
                foreach (var role in expected.GetProperty("role_counts").EnumerateObject())
                    Eq(role.Value.GetInt32(), got.RoleCounts[role.Name], id + " " + role.Name);
            }
        });

        Test("build encounter fixtures are deterministic", () =>
        {
            var catalog = Bestiary.LoadBestiary();
            foreach (var c in Fixtures().GetProperty("build_encounter").EnumerateArray())
            {
                var faction = c.GetProperty("faction").GetString()!;
                var budget = c.GetProperty("budget").GetInt32();
                var seed = c.GetProperty("seed").GetInt32();
                var first = Bestiary.BuildEncounter(catalog, faction, budget, seed);
                var second = Bestiary.BuildEncounter(catalog, faction, budget, seed);
                True(first.AdversaryIds.SequenceEqual(second.AdversaryIds));
                True(first.AdversaryIds.SequenceEqual(c.GetProperty("adversary_ids").EnumerateArray().Select(v => v.GetString()!)));
                Eq(c.GetProperty("total_threat").GetInt32(), first.TotalThreat);
                Eq(c.GetProperty("remaining_budget").GetInt32(), first.RemainingBudget);
                True(first.TotalThreat <= budget);
            }
        });

        Test("spawn copies template state", () =>
        {
            var catalog = Bestiary.LoadBestiary();
            var template = Bestiary.GetAdversary("cinder_pit_boss", catalog);
            var inst = Bestiary.SpawnAdversary(template, "boss-1");
            Eq("boss-1", inst.InstanceId);
            Eq(template.Wounds, inst.CurrentWounds);
            Eq(template.Wounds, inst.MaxWounds);
            True(inst.CurrentMagnitude is null);
            Eq(0, inst.Fatigue);
            True(!inst.Broken);
            var swarm = Bestiary.SpawnAdversary(Bestiary.GetAdversary("wisp_stalker", catalog), "wisp-1");
            Eq(12, swarm.StartingMagnitude);
            Eq(12, swarm.CurrentMagnitude);
        });

        Test("swarm damage fixtures", () =>
        {
            var catalog = Bestiary.LoadBestiary();
            foreach (var c in Fixtures().GetProperty("swarm_damage").EnumerateArray())
            {
                var inst = Bestiary.SpawnAdversary(Bestiary.GetAdversary(c.GetProperty("template_id").GetString()!, catalog), c.GetProperty("id").GetString()!);
                SwarmDamageResult? result = null;
                foreach (var hit in c.GetProperty("hits").EnumerateArray())
                    result = Bestiary.ApplySwarmDamage(inst, hit.GetProperty("raw_damage").GetInt32(), hit.GetProperty("is_blast_or_flame").GetBoolean(), catalog);
                var expected = c.GetProperty("expected");
                var id = c.GetProperty("id").GetString() ?? "";
                Eq(expected.GetProperty("magnitude").GetInt32(), result!.Magnitude, id);
                Eq(expected.GetProperty("magnitude_lost").GetInt32(), result.MagnitudeLost, id);
                Eq(expected.GetProperty("size_tier").GetString(), result.SizeTier, id);
                Eq(expected.GetProperty("bonus_damage").GetInt32(), result.BonusDamage, id);
                Eq(expected.GetProperty("health_percent").GetInt32(), result.HealthPercent, id);
                Eq(expected.GetProperty("broken").GetBoolean(), result.Broken, id);
                Eq(expected.GetProperty("dispersed").GetBoolean(), result.Dispersed, id);
                Eq(expected.GetProperty("broken").GetBoolean(), inst.Broken, id);
            }
            var boss = Bestiary.SpawnAdversary(Bestiary.GetAdversary("cinder_pit_boss", catalog), "boss-1");
            ThrowsCode(() => Bestiary.ApplySwarmDamage(boss, 3, false, catalog), "not_swarm");
        });

        Test("tactical intent fixtures", () =>
        {
            var catalog = Bestiary.LoadBestiary();
            foreach (var c in Fixtures().GetProperty("intents").EnumerateArray())
            {
                var inst = Bestiary.SpawnAdversary(Bestiary.GetAdversary(c.GetProperty("template_id").GetString()!, catalog), c.GetProperty("id").GetString()!);
                if (c.TryGetProperty("current_wounds", out var wounds))
                    inst.CurrentWounds = wounds.GetInt32();
                Eq(c.GetProperty("expected").GetString(),
                    Bestiary.ChooseTacticalIntent(inst, c.GetProperty("distance_band").GetString()!, c.GetProperty("allies_alive").GetInt32(), catalog),
                    c.GetProperty("id").GetString() ?? "");
            }
            var hound = Bestiary.SpawnAdversary(Bestiary.GetAdversary("wire_hound", catalog), "hound-1");
            ThrowsCode(() => Bestiary.ChooseTacticalIntent(hound, "orbit", 1, catalog), "invalid_distance");
        });

        return tests;
    }

    static JsonElement Rebuild(JsonElement root, List<Dictionary<string, JsonElement>> adversaries)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
        {
            writer.WriteStartObject();
            foreach (var prop in root.EnumerateObject())
            {
                if (prop.Name == "adversaries")
                {
                    writer.WritePropertyName("adversaries");
                    writer.WriteStartArray();
                    foreach (var entry in adversaries)
                    {
                        writer.WriteStartObject();
                        foreach (var field in entry)
                        {
                            writer.WritePropertyName(field.Key);
                            field.Value.WriteTo(writer);
                        }
                        writer.WriteEndObject();
                    }
                    writer.WriteEndArray();
                }
                else
                {
                    prop.WriteTo(writer);
                }
            }
            writer.WriteEndObject();
        }
        return JsonDocument.Parse(stream.ToArray()).RootElement.Clone();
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
        catch (BestiaryException ex) when (ex.Code == code) { return; }
        throw new InvalidOperationException($"expected BestiaryException {code}");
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

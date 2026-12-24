using System.Text.Json;
using System.Text.RegularExpressions;
using Lanternfall.Core;

static class DowntimeTests
{
    public static List<(string Name, Action Body)> RunAll()
    {
        var tests = new List<(string, Action)>();
        void Test(string name, Action body) => tests.Add((name, body));

        JsonElement Fixtures()
        {
            return JsonDocument.Parse(File.ReadAllText(Path.Combine(TestPaths.FindTestsDir(), "downtime_parity_fixtures.json"))).RootElement.Clone();
        }

        Dictionary<string, object?> Obj(JsonElement element) =>
            (Dictionary<string, object?>)SaveLoad.FromJsonElement(element)!;

        CellParty PartyFromFixture()
        {
            var party = Party.NewParty();
            foreach (var entry in Fixtures().GetProperty("party_members").EnumerateArray())
                Party.AddMember(party, PartyMember.FromDict(Obj(entry)));
            return party;
        }

        (CellParty Party, CampaignHubState Hub) HubFromSetup(JsonElement setup)
        {
            var party = PartyFromFixture();
            var investigation = setup.TryGetProperty("investigation_state", out var inv) ? Obj(inv) : null;
            var hub = Downtime.CreateHub(
                party,
                investigation,
                setup.GetProperty("campaign_id").GetString()!,
                setup.GetProperty("seed").GetInt32(),
                setup.GetProperty("influence").GetInt32());
            if (setup.TryGetProperty("upgrade_to", out var upgradeTo))
                Downtime.UpgradeSafehouse(hub, upgradeTo.GetString()!);
            if (setup.TryGetProperty("install", out var install))
                foreach (var upgradeId in install.EnumerateArray())
                    Downtime.InstallUpgrade(hub, upgradeId.GetString()!);
            if (setup.TryGetProperty("damaged_gear", out var damaged))
            {
                hub.DamagedGear = [];
                foreach (var pair in damaged.EnumerateObject())
                    hub.DamagedGear[pair.Name] = pair.Value.EnumerateArray().Select(v => v.GetString()!).ToList();
            }
            if (setup.TryGetProperty("assignments", out var assignments))
            {
                foreach (var assignment in assignments.EnumerateArray())
                {
                    Downtime.AssignDowntimeAction(
                        hub,
                        assignment.GetProperty("member_id").GetString()!,
                        assignment.GetProperty("action_id").GetString()!,
                        assignment.TryGetProperty("faction_id", out var faction) ? faction.GetString() : null,
                        assignment.TryGetProperty("skill_id", out var skill) ? skill.GetString() : null);
                }
            }
            return (party, hub);
        }

        Test("downtime loads four tiers, six upgrades, eight actions, five factions", () =>
        {
            var catalog = Downtime.LoadDowntime();
            Eq(4, catalog.Root.GetProperty("safehouse_tiers").GetArrayLength());
            Eq(6, catalog.Root.GetProperty("upgrades").GetArrayLength());
            Eq(8, catalog.Root.GetProperty("actions").GetArrayLength());
            Eq(5, catalog.Root.GetProperty("factions").GetArrayLength());
            True(catalog.Root.GetProperty("safehouse_tiers").EnumerateArray().Select(t => t.GetProperty("id").GetString())
                .SequenceEqual(new[] { "cellar_bolt_hole", "dockside_loft", "parish_crypt", "sanctified_manor" }));
        });

        Test("downtime text stays original", () =>
        {
            var root = TestPaths.FindRepoRoot();
            var blob = File.ReadAllText(Path.Combine(root, "data", "downtime.json"))
                       + File.ReadAllText(Path.Combine(root, "design", "14-downtime-and-safehouse-spec.md"));
            var forbidden = new Regex(
                @"\b(warhammer|dark heresy|games workshop|bolter|lasgun|psyker|warp|chaos|imperium|inquisitor|adeptus|servitor|ork|eldar|tyranid|astartes|" + "auto" + "gun|" + "data" + "slate|" + "tech" + "-use|" + "medi" + @"cae)\b",
                RegexOptions.IgnoreCase);
            True(!forbidden.IsMatch(blob), "forbidden term in downtime text");
        });

        Test("validation rejects missing lcg and duplicate factions", () =>
        {
            var path = Path.Combine(TestPaths.FindDataDir(), "downtime.json");
            using var doc = JsonDocument.Parse(File.ReadAllText(path));
            var missing = RebuildWithout(doc.RootElement, "lcg");
            ThrowsCode(() => Downtime.ValidateDowntime(missing), "invalid_lcg");

            var factions = JsonSerializer.Deserialize<List<Dictionary<string, JsonElement>>>(
                doc.RootElement.GetProperty("factions").GetRawText())!;
            factions[1]["id"] = factions[0]["id"];
            var rebuilt = RebuildFactions(doc.RootElement, factions);
            ThrowsCode(() => Downtime.ValidateDowntime(rebuilt), "duplicate_faction");
        });

        Test("lcg and faction tier fixtures", () =>
        {
            var catalog = Downtime.LoadDowntime();
            foreach (var c in Fixtures().GetProperty("lcg_next").EnumerateArray())
                Eq(c.GetProperty("expected").GetInt32(), Downtime.LcgNext(c.GetProperty("state").GetInt32(), catalog));
            foreach (var c in Fixtures().GetProperty("faction_tiers").EnumerateArray())
                Eq(c.GetProperty("id").GetString(), (string)Downtime.GetFactionTier(c.GetProperty("standing").GetInt32(), catalog)["id"]!);
        });

        Test("create hub from party fixture", () =>
        {
            var spec = Fixtures().GetProperty("create_hub");
            var hub = Downtime.CreateHub(
                PartyFromFixture(),
                Obj(spec.GetProperty("investigation_state")),
                spec.GetProperty("campaign_id").GetString()!,
                spec.GetProperty("seed").GetInt32(),
                spec.GetProperty("influence").GetInt32());
            var expected = spec.GetProperty("expected");
            Eq(expected.GetProperty("safehouse_tier").GetString(), hub.SafehouseTier);
            Eq(expected.GetProperty("subtlety").GetInt32(), hub.Subtlety);
            Eq(expected.GetProperty("heat").GetInt32(), hub.Heat);
            Eq(expected.GetProperty("influence").GetInt32(), hub.Influence);
            True(hub.ListMembers().Select(m => SaveLoad.Str(m, "id")).SequenceEqual(
                expected.GetProperty("member_ids").EnumerateArray().Select(v => v.GetString()!)));
        });

        Test("hub member accessors list, lookup, and write the roster", () =>
        {
            var hub = Downtime.CreateHub(PartyFromFixture());
            True(hub.ListMembers().Select(m => SaveLoad.Str(m, "id")).SequenceEqual(
                PartyFromFixture().Members.Select(m => m.Id)));
            Eq("vess", SaveLoad.Str(hub.MemberById("vess")!, "id"));
            True(hub.MemberById("missing") is null);
            var rewritten = hub.ListMembers().Select(member => new Dictionary<string, object?>(member)).ToList();
            rewritten[0]["name"] = "Accessor Lead";
            hub.WriteMembers(rewritten);
            Eq("Accessor Lead", SaveLoad.Str(hub.MemberById(SaveLoad.Str(rewritten[0], "id"))!, "name"));
            Eq(rewritten.Count, hub.ListMembers().Count);
        });

        Test("upgrade and install fixture", () =>
        {
            var spec = Fixtures().GetProperty("upgrade_and_install");
            var hub = Downtime.CreateHub(PartyFromFixture(), influence: spec.GetProperty("influence_start").GetInt32());
            Downtime.UpgradeSafehouse(hub, spec.GetProperty("upgrade_to").GetString()!);
            foreach (var upgradeId in spec.GetProperty("install").EnumerateArray())
                Downtime.InstallUpgrade(hub, upgradeId.GetString()!);
            Eq(spec.GetProperty("expected_influence").GetInt32(), hub.Influence);
            Eq(spec.GetProperty("expected_tier").GetString(), hub.SafehouseTier);
            True(hub.Upgrades.SequenceEqual(spec.GetProperty("expected_upgrades").EnumerateArray().Select(v => v.GetString()!)));
            ThrowsCode(() => Downtime.UpgradeSafehouse(hub, "sanctified_manor"), "invalid_upgrade_path");
            ThrowsCode(() => Downtime.InstallUpgrade(hub, "apothecary_bench"), "duplicate_upgrade");
        });

        Test("standing adjust fixtures", () =>
        {
            var hub = Downtime.CreateHub(PartyFromFixture());
            foreach (var c in Fixtures().GetProperty("standing_adjust").EnumerateArray())
            {
                hub.FactionStanding[c.GetProperty("faction_id").GetString()!] = c.GetProperty("start").GetInt32();
                var result = Downtime.AdjustFactionStanding(hub, c.GetProperty("faction_id").GetString()!, c.GetProperty("delta").GetInt32());
                Eq(c.GetProperty("standing").GetInt32(), (int)result["standing"]!);
                Eq(c.GetProperty("tier").GetString(), (string)result["tier"]!);
            }
        });

        Test("assign contacts requires a faction", () =>
        {
            var hub = Downtime.CreateHub(PartyFromFixture());
            ThrowsCode(() => Downtime.AssignDowntimeAction(hub, "vess", "cultivate_contacts"), "invalid_faction");
            var assigned = Downtime.AssignDowntimeAction(hub, "vess", "cultivate_contacts", factionId: "ash_brokers");
            var assignment = (Dictionary<string, object?>)assigned["assignment"]!;
            Eq("ash_brokers", (string)assignment["faction_id"]!);
        });

        Test("downtime cycle fixtures", () =>
        {
            foreach (var c in Fixtures().GetProperty("cycles").EnumerateArray())
            {
                var (_, hub) = HubFromSetup(c.GetProperty("setup"));
                var result = Downtime.ResolveDowntimeCycle(hub);
                var expected = c.GetProperty("expected");
                var label = c.GetProperty("id").GetString() ?? "";
                Eq(expected.GetProperty("cycle").GetInt32(), (int)result["cycle"]!, label);
                Eq(expected.GetProperty("upkeep_paid").GetInt32(), (int)result["upkeep_paid"]!, label);
                if (expected.TryGetProperty("upkeep_unpaid", out var unpaid))
                    Eq(unpaid.GetBoolean(), (bool)result["upkeep_unpaid"]!, label);
                Eq(expected.GetProperty("heat").GetInt32(), (int)result["heat"]!, label);
                if (expected.TryGetProperty("subtlety", out var subtlety))
                    Eq(subtlety.GetInt32(), (int)result["subtlety"]!, label);
                Eq(expected.GetProperty("influence").GetInt32(), (int)result["influence"]!, label);
                var members = ((List<object?>)result["members"]!).Cast<Dictionary<string, object?>>()
                    .ToDictionary(entry => (string)entry["member_id"]!);
                if (expected.TryGetProperty("vess_roll", out var vessRoll))
                {
                    var test = (Dictionary<string, object?>)members["vess"]["test"]!;
                    Eq(vessRoll.GetInt32(), (int)test["roll"]!, label);
                    Eq(expected.GetProperty("vess_target").GetInt32(), (int)test["target"]!, label);
                }
                if (expected.TryGetProperty("vess_success", out var vessSuccess))
                    Eq(vessSuccess.GetBoolean(), (bool)members["vess"]["success"]!, label);
                if (expected.TryGetProperty("vess_wounds", out var wounds))
                {
                    Eq(wounds.GetInt32(), (int)members["vess"]["wounds"]!, label);
                    Eq(expected.GetProperty("vess_fatigue").GetInt32(), (int)members["vess"]["fatigue"]!, label);
                    Eq(expected.GetProperty("vess_healed").GetInt32(), (int)members["vess"]["healed"]!, label);
                }
                if (expected.TryGetProperty("anael_roll", out var anaelRoll))
                    Eq(anaelRoll.GetInt32(), (int)((Dictionary<string, object?>)members["anael"]["test"]!)["roll"]!, label);
                if (expected.TryGetProperty("anael_target", out var anaelTarget))
                    Eq(anaelTarget.GetInt32(), (int)((Dictionary<string, object?>)members["anael"]["test"]!)["target"]!, label);
                if (expected.TryGetProperty("anael_success", out var anaelSuccess))
                    Eq(anaelSuccess.GetBoolean(), (bool)members["anael"]["success"]!, label);
                if (expected.TryGetProperty("rumor_id", out var rumorId))
                {
                    var lead = (Dictionary<string, object?>)((List<object?>)result["leads"]!)[0]!;
                    Eq(rumorId.GetString(), (string)lead["rumor_id"]!, label);
                    Eq(expected.GetProperty("lead_id").GetString(), (string)lead["id"]!, label);
                    Eq(expected.GetProperty("cinder_standing").GetInt32(), hub.FactionStanding["cinder_parishes"], label);
                }
                if (expected.TryGetProperty("vess_corruption", out var corruption))
                {
                    Eq(corruption.GetInt32(), (int)members["vess"]["corruption"]!, label);
                    Eq(expected.GetProperty("vess_reduced").GetInt32(), (int)members["vess"]["reduced"]!, label);
                }
                if (expected.TryGetProperty("dock_standing", out var dock))
                {
                    Eq(dock.GetInt32(), hub.FactionStanding["dock_guilds"], label);
                    Eq(expected.GetProperty("anael_tier").GetString(), (string)members["anael"]["tier"]!, label);
                }
                if (expected.TryGetProperty("anael_insanity", out var insanity))
                    Eq(insanity.GetInt32(), (int)members["anael"]["insanity"]!, label);
                if (expected.TryGetProperty("vess_xp", out var xp))
                {
                    Eq(xp.GetInt32(), (int)members["vess"]["xp"]!, label);
                    Eq(expected.GetProperty("vess_xp_gained").GetInt32(), (int)members["vess"]["xp_gained"]!, label);
                    var prepared = (Dictionary<string, object?>)members["vess"]["prepared_bonus"]!;
                    Eq(expected.GetProperty("prepared_skill").GetString(), (string)prepared["skill_id"]!, label);
                    Eq(expected.GetProperty("prepared_bonus").GetInt32(), (int)prepared["bonus"]!, label);
                }
                if (expected.TryGetProperty("repaired", out var repaired))
                {
                    True(((List<object?>)members["anael"]["repaired"]!).Select(v => (string)v!).SequenceEqual(
                        repaired.EnumerateArray().Select(v => v.GetString()!)), label);
                    True(((List<object?>)members["anael"]["restocked"]!).Select(v => (string)v!).SequenceEqual(
                        expected.GetProperty("restocked").EnumerateArray().Select(v => v.GetString()!)), label);
                }
                Eq(0, hub.Assignments.Count, label);
            }
        });

        Test("missing assignment is rejected", () =>
        {
            var hub = Downtime.CreateHub(PartyFromFixture(), influence: 40);
            Downtime.AssignDowntimeAction(hub, "vess", "recuperate");
            ThrowsCode(() => Downtime.ResolveDowntimeCycle(hub), "missing_assignment");
        });

        Test("json round trip and party/save adapters", () =>
        {
            var spec = Fixtures().GetProperty("save_adapter");
            var party = PartyFromFixture();
            var hub = Downtime.CreateHub(party, Obj(spec.GetProperty("investigation_state")),
                spec.GetProperty("campaign_id").GetString()!, spec.GetProperty("seed").GetInt32(), 40);
            Downtime.UpgradeSafehouse(hub, "dockside_loft");
            var restored = Downtime.DeserializeHub(SaveLoad.CanonicalJson(Downtime.SerializeHub(hub)));
            Eq(SaveLoad.CanonicalJson(Downtime.SerializeHub(hub)), SaveLoad.CanonicalJson(Downtime.SerializeHub(restored)));

            var save = SaveLoad.SerializeSave(
                spec.GetProperty("campaign_id").GetString()!,
                spec.GetProperty("slot_name").GetString()!,
                spec.GetProperty("saved_at_utc").GetString()!,
                party: party,
                investigationState: Obj(spec.GetProperty("investigation_state")));
            var fromSave = Downtime.HubFromSave(save, spec.GetProperty("seed").GetInt32());
            True(fromSave.ListMembers().Select(m => SaveLoad.Str(m, "id")).SequenceEqual(
                spec.GetProperty("expected_member_ids").EnumerateArray().Select(v => v.GetString()!)));
            Eq(spec.GetProperty("expected_subtlety").GetInt32(), fromSave.Subtlety);
            Eq(spec.GetProperty("expected_heat").GetInt32(), fromSave.Heat);
            Eq(spec.GetProperty("expected_subtlety").GetInt32(), (int)Downtime.InvestigationPatch(fromSave)["subtlety"]!);

            Downtime.AssignDowntimeAction(hub, "vess", "recuperate");
            Downtime.AssignDowntimeAction(hub, "anael", "lay_low");
            Downtime.ResolveDowntimeCycle(hub);
            Eq(SaveLoad.Int((Dictionary<string, object?>)hub.MemberById("vess")!["snapshot"]!, "wounds"),
                party.MemberById("vess")!.Snapshot.Wounds);
            True(ReferenceEquals(hub.Party, party), "hub must keep the creating CellParty as the member store");
        });

        return tests;
    }

    static JsonElement RebuildWithout(JsonElement root, string omit)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
        {
            writer.WriteStartObject();
            foreach (var prop in root.EnumerateObject())
            {
                if (prop.Name == omit) continue;
                prop.WriteTo(writer);
            }
            writer.WriteEndObject();
        }
        return JsonDocument.Parse(stream.ToArray()).RootElement.Clone();
    }

    static JsonElement RebuildFactions(JsonElement root, List<Dictionary<string, JsonElement>> factions)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
        {
            writer.WriteStartObject();
            foreach (var prop in root.EnumerateObject())
            {
                if (prop.Name == "factions")
                {
                    writer.WritePropertyName("factions");
                    writer.WriteStartArray();
                    foreach (var entry in factions)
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
                else prop.WriteTo(writer);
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
        catch (DowntimeException ex) when (ex.Code == code) { return; }
        throw new InvalidOperationException($"expected DowntimeException {code}");
    }
}

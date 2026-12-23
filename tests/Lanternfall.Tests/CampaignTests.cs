using System.Text.Json;
using System.Text.RegularExpressions;
using Lanternfall.Core;

static class CampaignTests
{
    public static List<(string Name, Action Body)> RunAll()
    {
        var tests = new List<(string, Action)>();
        void Test(string name, Action body) => tests.Add((name, body));

        JsonElement Fixtures()
        {
            var root = Path.GetDirectoryName(FindDataDir())!;
            return JsonDocument.Parse(File.ReadAllText(Path.Combine(root, "tests", "campaign_parity_fixtures.json"))).RootElement.Clone();
        }

        string RepoRoot() => Path.GetDirectoryName(FindDataDir())!;

        List<string> Strings(JsonElement element) =>
            element.EnumerateArray().Select(v => v.GetString()!).ToList();

        List<object?> PartyMembers()
        {
            var members = new List<object?>();
            foreach (var entry in Fixtures().GetProperty("party_members").EnumerateArray())
                members.Add(SaveLoad.FromJsonElement(entry));
            return members;
        }

        CampaignHubState HubFromFixture(JsonElement setup)
        {
            var hub = Downtime.CreateHub(
                PartyMembers(),
                new Dictionary<string, object?> { ["subtlety"] = setup.GetProperty("subtlety").GetInt32(), ["heat"] = 0 },
                "emberreach_arc",
                setup.GetProperty("seed").GetInt32(),
                setup.GetProperty("influence").GetInt32());
            if (setup.TryGetProperty("tainted", out var tainted) && tainted.GetBoolean())
            {
                foreach (var member in hub.Members)
                {
                    var snapshot = (Dictionary<string, object?>)member["snapshot"]!;
                    snapshot["corruption"] = 55;
                }
            }
            return hub;
        }

        void ApplyCaseSteps(JsonElement caseDef, CaseRunState state, JsonElement steps)
        {
            foreach (var step in steps.EnumerateArray())
            {
                if (state.PendingEncounter is not null)
                    CaseEngine.ResolvePendingEncounter(state, "victory");
                int? roll = step.TryGetProperty("roll", out var rollEl) ? rollEl.GetInt32() : null;
                int? target = step.TryGetProperty("target", out var targetEl) ? targetEl.GetInt32() : null;
                var assistants = step.TryGetProperty("qualified_assistants", out var assistEl) ? assistEl.GetInt32() : 0;
                CaseEngine.ApplyChoice(caseDef, state, step.GetProperty("choice_id").GetString()!, roll, target, assistants);
            }
        }

        (CampaignCatalog Campaign, CampaignRunState State, List<int> Cycles) RunCampaign(JsonElement play)
        {
            var campaign = Campaign.LoadCampaign();
            var hub = HubFromFixture(play);
            var state = Campaign.StartCampaign(campaign, hub, play.GetProperty("subtlety").GetInt32(),
                play.GetProperty("seals").GetInt32(), play.GetProperty("seed").GetInt32(), play.GetProperty("influence").GetInt32());
            var cycles = new List<int>();
            foreach (var steps in play.GetProperty("cases").EnumerateArray())
            {
                foreach (var step in steps.EnumerateArray())
                {
                    if (state.CaseState?.PendingEncounter is not null)
                        CaseEngine.ResolvePendingEncounter(state.CaseState, "victory");
                    int? roll = step.TryGetProperty("roll", out var rollEl) ? rollEl.GetInt32() : null;
                    int? target = step.TryGetProperty("target", out var targetEl) ? targetEl.GetInt32() : null;
                    var assistants = step.TryGetProperty("qualified_assistants", out var assistEl) ? assistEl.GetInt32() : 0;
                    Campaign.ApplyCampaignChoice(campaign, state, step.GetProperty("choice_id").GetString()!, roll, target, assistants);
                }
                if (state.Phase == "downtime")
                {
                    foreach (var assignment in Fixtures().GetProperty("downtime_assignments").EnumerateArray())
                    {
                        Campaign.AssignCampaignDowntime(
                            state,
                            assignment.GetProperty("member_id").GetString()!,
                            assignment.GetProperty("action_id").GetString()!,
                            assignment.TryGetProperty("faction_id", out var faction) ? faction.GetString() : null,
                            assignment.TryGetProperty("skill_id", out var skill) ? skill.GetString() : null);
                    }
                    var result = Campaign.ResolveCampaignDowntime(campaign, state);
                    cycles.Add(Convert.ToInt32(result["cycle"]));
                }
            }
            return (campaign, state, cycles);
        }

        void AssertCampaignExpected(CampaignRunState state, JsonElement expected, List<int> cycles, string label)
        {
            Eq(expected.GetProperty("phase").GetString(), state.Phase, label);
            Eq(expected.GetProperty("chapter_index").GetInt32(), state.ChapterIndex, label);
            Eq(expected.GetProperty("completed").GetBoolean(), state.Completed, label);
            True(state.CampaignFlags.SequenceEqual(Strings(expected.GetProperty("campaign_flags"))), label);
            var endings = expected.GetProperty("completed_endings").EnumerateArray()
                .Select(entry => (entry.GetProperty("case_id").GetString()!, entry.GetProperty("ending_id").GetString()!, entry.GetProperty("ending_tier").GetString()!))
                .ToList();
            True(state.CompletedEndings.Select(entry => (
                Convert.ToString(entry["case_id"])!,
                Convert.ToString(entry["ending_id"])!,
                Convert.ToString(entry["ending_tier"])!)).SequenceEqual(endings), label);
            Eq(expected.GetProperty("subtlety").GetInt32(), state.Hub.Subtlety, label);
            Eq(expected.GetProperty("influence").GetInt32(), state.Hub.Influence, label);
            Eq(expected.GetProperty("heat").GetInt32(), state.Hub.Heat, label);
            Eq(expected.GetProperty("cycle").GetInt32(), state.Hub.Cycle, label);
            Eq(expected.GetProperty("seals").GetInt32(), state.Seals, label);
            Eq(expected.GetProperty("corruption_total").GetInt32(), state.CorruptionTotal, label);
            Eq(expected.GetProperty("insanity_total").GetInt32(), state.InsanityTotal, label);
            foreach (var pair in expected.GetProperty("faction_standing").EnumerateObject())
                Eq(pair.Value.GetInt32(), state.Hub.FactionStanding[pair.Name], label + " " + pair.Name);
            foreach (var pair in expected.GetProperty("faction_standing_deltas").EnumerateObject())
                Eq(pair.Value.GetInt32(), state.FactionStandingDeltas[pair.Name], label + " delta " + pair.Name);
            Eq(expected.GetProperty("epilogue_id").GetString(), Convert.ToString(state.Epilogue!["id"]), label);
            Eq(expected.GetProperty("epilogue_title").GetString(), Convert.ToString(state.Epilogue["title"]), label);
            Eq(expected.GetProperty("step_count").GetInt32(), state.StepLog.Count, label);
            True(cycles.SequenceEqual(expected.GetProperty("downtime_cycles").EnumerateArray().Select(v => v.GetInt32())), label);
        }

        Test("new cases load and validate against the bestiary", () =>
        {
            foreach (var pair in Fixtures().GetProperty("load_cases").EnumerateObject())
            {
                var expected = pair.Value;
                var caseDef = CaseEngine.LoadCase(Path.Combine(FindDataDir(), "cases", pair.Name + ".json"));
                CaseEngine.ValidateCaseAgainstBestiary(caseDef, Bestiary.LoadBestiary());
                Eq(expected.GetProperty("id").GetString(), caseDef.GetProperty("id").GetString());
                Eq(expected.GetProperty("title").GetString(), caseDef.GetProperty("title").GetString());
                Eq(expected.GetProperty("start_scene").GetString(), caseDef.GetProperty("start_scene").GetString());
                Eq(expected.GetProperty("scene_count").GetInt32(), caseDef.GetProperty("scenes").EnumerateObject().Count());
                var endings = caseDef.GetProperty("scenes").EnumerateObject()
                    .Where(scene => scene.Value.TryGetProperty("ending", out var ending) && ending.GetBoolean())
                    .Select(scene => scene.Name).ToList();
                True(endings.SequenceEqual(Strings(expected.GetProperty("ending_ids"))));
                True(caseDef.GetProperty("scenes").EnumerateObject().Count() >= 9);
                Eq(3, endings.Count);
            }
        });

        Test("new cases use required gates and encounters", () =>
        {
            foreach (var caseId in new[] { "cinder_choir", "lantern_vault" })
            {
                var caseDef = CaseEngine.LoadCase(Path.Combine(FindDataDir(), "cases", caseId + ".json"));
                var keys = new HashSet<string>();
                var encounters = 0;
                var checks = 0;
                foreach (var scene in caseDef.GetProperty("scenes").EnumerateObject())
                {
                    if (!scene.Value.TryGetProperty("choices", out var choices)) continue;
                    foreach (var choice in choices.EnumerateArray())
                    {
                        foreach (var prop in choice.EnumerateObject()) keys.Add(prop.Name);
                        if (choice.TryGetProperty("skill_check", out _)) checks++;
                        foreach (var blobName in new[] { "effects", "on_success", "on_failure" })
                        {
                            if (choice.TryGetProperty(blobName, out var blob) && blob.ValueKind == JsonValueKind.Object
                                && blob.TryGetProperty("encounter", out _))
                                encounters++;
                        }
                    }
                }
                foreach (var required in new[] { "requires_flags", "forbids_flags", "requires_clues", "min_subtlety", "min_seals", "skill_check" })
                    True(keys.Contains(required), caseId + " missing " + required);
                True(checks >= 8, caseId);
                True(encounters >= 3, caseId);
            }
        });

        Test("case playthrough fixtures", () =>
        {
            foreach (var play in Fixtures().GetProperty("case_playthroughs").EnumerateArray())
            {
                var caseDef = CaseEngine.LoadCase(Path.Combine(RepoRoot(), play.GetProperty("path").GetString()!));
                var state = CaseEngine.StartCase(caseDef, play.GetProperty("subtlety").GetInt32(), play.GetProperty("seals").GetInt32());
                if (play.TryGetProperty("flags", out var flags))
                    foreach (var flag in flags.EnumerateArray())
                        if (!state.Flags.Contains(flag.GetString()!)) state.Flags.Add(flag.GetString()!);
                ApplyCaseSteps(caseDef, state, play.GetProperty("steps"));
                AssertCaseExpected(state, play.GetProperty("expected"), play.GetProperty("id").GetString() ?? "");
            }
        });

        Test("campaign and case text stays original", () =>
        {
            var blob = File.ReadAllText(Path.Combine(FindDataDir(), "cases", "cinder_choir.json"))
                       + File.ReadAllText(Path.Combine(FindDataDir(), "cases", "lantern_vault.json"))
                       + File.ReadAllText(Path.Combine(FindDataDir(), "campaigns", "emberreach_arc.json"))
                       + File.ReadAllText(Path.Combine(RepoRoot(), "design", "15-campaign-arc-spec.md"))
                       + File.ReadAllText(Path.Combine(RepoRoot(), "src", "Lanternfall.Core", "Campaign.cs"));
            var forbidden = new Regex(
                @"\b(warhammer|dark heresy|games workshop|bolter|lasgun|psyker|warp|chaos|imperium|inquisitor|adeptus|servitor|ork|eldar|tyranid|astartes|" + "auto" + "gun|" + "data" + "slate|" + "tech" + "-use|" + "medi" + @"cae)\b",
                RegexOptions.IgnoreCase);
            True(!forbidden.IsMatch(blob), "forbidden term in campaign text");
        });

        Test("campaign loads and validates referenced cases", () =>
        {
            var campaign = Campaign.LoadCampaign();
            var expected = Fixtures().GetProperty("load_campaign");
            Eq(expected.GetProperty("id").GetString(), campaign.Root.GetProperty("id").GetString());
            Eq(expected.GetProperty("title").GetString(), campaign.Root.GetProperty("title").GetString());
            True(campaign.Root.GetProperty("chapters").EnumerateArray().Select(c => c.GetProperty("id").GetString()!)
                .SequenceEqual(Strings(expected.GetProperty("chapter_ids"))));
            True(campaign.Root.GetProperty("chapters").EnumerateArray().Select(c => c.GetProperty("type").GetString()!)
                .SequenceEqual(Strings(expected.GetProperty("chapter_types"))));
            True(campaign.Root.GetProperty("epilogue_tiers").GetArrayLength() >= 4);
            Eq(expected.GetProperty("epilogue_count").GetInt32(), campaign.Root.GetProperty("epilogue_tiers").GetArrayLength());
        });

        Test("campaign validation rejects bad chapter order and missing case", () =>
        {
            var payload = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(Path.Combine(FindDataDir(), "campaigns", "emberreach_arc.json")))!.AsObject();
            payload["chapters"]![0]!["type"] = "downtime";
            ThrowsCode(() => Campaign.ValidateCampaign(JsonDocument.Parse(payload.ToJsonString()).RootElement.Clone()), "invalid_chapter_order");
            payload = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(Path.Combine(FindDataDir(), "campaigns", "emberreach_arc.json")))!.AsObject();
            payload["chapters"]![2]!["case_path"] = "cases/missing_case.json";
            ThrowsCode(() => Campaign.ValidateCampaign(JsonDocument.Parse(payload.ToJsonString()).RootElement.Clone()), "missing_case_file");
        });

        Test("campaign start and entry modifiers", () =>
        {
            var campaign = Campaign.LoadCampaign();
            var play = Fixtures().GetProperty("campaign_playthroughs")[0];
            var hub = HubFromFixture(play);
            var state = Campaign.StartCampaign(campaign, hub, play.GetProperty("subtlety").GetInt32(),
                play.GetProperty("seals").GetInt32(), play.GetProperty("seed").GetInt32(), play.GetProperty("influence").GetInt32());
            var expected = Fixtures().GetProperty("campaign_start").GetProperty("expected");
            Eq(expected.GetProperty("phase").GetString(), state.Phase);
            Eq(expected.GetProperty("chapter_index").GetInt32(), state.ChapterIndex);
            Eq(expected.GetProperty("current_case_id").GetString(), state.CurrentCaseId);
            Eq(expected.GetProperty("scene").GetString(), state.CaseState!.CurrentSceneId);
            foreach (var step in play.GetProperty("cases")[0].EnumerateArray())
            {
                if (state.CaseState?.PendingEncounter is not null)
                    CaseEngine.ResolvePendingEncounter(state.CaseState, "victory");
                int? roll = step.TryGetProperty("roll", out var rollEl) ? rollEl.GetInt32() : null;
                int? target = step.TryGetProperty("target", out var targetEl) ? targetEl.GetInt32() : null;
                var assistants = step.TryGetProperty("qualified_assistants", out var assistEl) ? assistEl.GetInt32() : 0;
                Campaign.ApplyCampaignChoice(campaign, state, step.GetProperty("choice_id").GetString()!, roll, target, assistants);
            }
            var after = Fixtures().GetProperty("after_case1_clean");
            Eq(after.GetProperty("phase").GetString(), state.Phase);
            True(state.CampaignFlags.SequenceEqual(Strings(after.GetProperty("campaign_flags"))));
            Eq(after.GetProperty("subtlety").GetInt32(), state.Hub.Subtlety);
            Eq(after.GetProperty("influence").GetInt32(), state.Hub.Influence);
            foreach (var assignment in Fixtures().GetProperty("downtime_assignments").EnumerateArray())
                Campaign.AssignCampaignDowntime(state, assignment.GetProperty("member_id").GetString()!, assignment.GetProperty("action_id").GetString()!);
            Campaign.ResolveCampaignDowntime(campaign, state);
            var opened = Fixtures().GetProperty("after_downtime1_clean");
            Eq(opened.GetProperty("current_case_id").GetString(), state.CurrentCaseId);
            True(state.CaseState!.CluesFound.SequenceEqual(Strings(opened.GetProperty("case_clues"))));
            True(state.CaseState.Flags.SequenceEqual(Strings(opened.GetProperty("case_flags"))));
            Eq(opened.GetProperty("case_subtlety").GetInt32(), state.CaseState.Subtlety);
            var choir = CaseEngine.LoadCase(Path.Combine(FindDataDir(), "cases", "cinder_choir.json"));
            True(CaseEngine.GetAvailableChoices(choir, state.CaseState).Any(choice => choice.GetProperty("id").GetString() == "use_pier_nine_mark"));
        });

        Test("campaign playthrough fixtures", () =>
        {
            foreach (var play in Fixtures().GetProperty("campaign_playthroughs").EnumerateArray())
            {
                var (_, state, cycles) = RunCampaign(play);
                AssertCampaignExpected(state, play.GetProperty("expected"), cycles, play.GetProperty("id").GetString() ?? "");
            }
        });

        Test("wrong phase actions raise", () =>
        {
            var campaign = Campaign.LoadCampaign();
            var state = Campaign.StartCampaign(campaign, seals: 1);
            ThrowsCode(() => Campaign.ResolveCampaignDowntime(campaign, state), "not_downtime_chapter");
            Campaign.ApplyCampaignChoice(campaign, state, "depart_for_pier_nine");
            Campaign.ApplyCampaignChoice(campaign, state, "demand_escort");
            Campaign.ApplyCampaignChoice(campaign, state, "abandon_case");
            ThrowsCode(() => Campaign.ApplyCampaignChoice(campaign, state, "quiet_purge"), "not_case_chapter");
        });

        Test("campaign export import round trip", () =>
        {
            var campaign = Campaign.LoadCampaign();
            var play = Fixtures().GetProperty("campaign_playthroughs")[0];
            var hub = HubFromFixture(play);
            var state = Campaign.StartCampaign(campaign, hub, play.GetProperty("subtlety").GetInt32(),
                play.GetProperty("seals").GetInt32(), play.GetProperty("seed").GetInt32(), play.GetProperty("influence").GetInt32());
            foreach (var step in play.GetProperty("cases")[0].EnumerateArray())
            {
                if (state.CaseState?.PendingEncounter is not null)
                    CaseEngine.ResolvePendingEncounter(state.CaseState, "victory");
                int? roll = step.TryGetProperty("roll", out var rollEl) ? rollEl.GetInt32() : null;
                int? target = step.TryGetProperty("target", out var targetEl) ? targetEl.GetInt32() : null;
                var assistants = step.TryGetProperty("qualified_assistants", out var assistEl) ? assistEl.GetInt32() : 0;
                Campaign.ApplyCampaignChoice(campaign, state, step.GetProperty("choice_id").GetString()!, roll, target, assistants);
            }
            var exported = Campaign.ExportCampaignProgressJson(state);
            var restored = Campaign.ImportCampaignProgressJson(exported);
            Eq(exported, Campaign.ExportCampaignProgressJson(restored));
            var expected = Fixtures().GetProperty("export_import").GetProperty("expected");
            Eq(expected.GetProperty("campaign_id").GetString(), restored.CampaignId);
            Eq(expected.GetProperty("chapter_index").GetInt32(), restored.ChapterIndex);
            Eq(expected.GetProperty("phase").GetString(), restored.Phase);
            True(restored.CampaignFlags.SequenceEqual(Strings(expected.GetProperty("campaign_flags"))));
            True(restored.CompletedEndings.Select(entry => Convert.ToString(entry["ending_id"])!)
                .SequenceEqual(Strings(expected.GetProperty("completed_ending_ids"))));
            Eq(expected.GetProperty("hub_subtlety").GetInt32(), restored.Hub.Subtlety);
            Eq(expected.GetProperty("hub_influence").GetInt32(), restored.Hub.Influence);
            Eq(expected.GetProperty("step_count").GetInt32(), restored.StepLog.Count);
        });

        Test("epilogue requires three completed cases", () =>
        {
            var campaign = Campaign.LoadCampaign();
            var state = Campaign.StartCampaign(campaign);
            ThrowsCode(() => Campaign.EvaluateEpilogue(campaign, state), "epilogue_locked");
            True(Campaign.BeginCurrentCase(campaign, state) is not null);
        });

        return tests;
    }

    static void AssertCaseExpected(CaseRunState state, JsonElement expected, string id)
    {
        Eq(expected.GetProperty("current_scene_id").GetString(), state.CurrentSceneId, id);
        True(state.VisitedScenes.SequenceEqual(expected.GetProperty("visited_scenes").EnumerateArray().Select(v => v.GetString()!)), id);
        True(state.Flags.SequenceEqual(expected.GetProperty("flags").EnumerateArray().Select(v => v.GetString()!)), id);
        True(state.CluesFound.SequenceEqual(expected.GetProperty("clues_found").EnumerateArray().Select(v => v.GetString()!)), id);
        Eq(expected.GetProperty("subtlety").GetInt32(), state.Subtlety, id);
        Eq(expected.GetProperty("seals").GetInt32(), state.Seals, id);
        Eq(expected.GetProperty("influence_delta").GetInt32(), state.InfluenceDelta, id);
        Eq(expected.GetProperty("corruption_delta").GetInt32(), state.CorruptionDelta, id);
        Eq(expected.GetProperty("insanity_delta").GetInt32(), state.InsanityDelta, id);
        Eq(expected.GetProperty("completed").GetBoolean(), state.Completed, id);
        Eq(expected.GetProperty("ending_id").GetString(), state.EndingId, id);
        Eq(expected.GetProperty("step_count").GetInt32(), state.StepLog.Count, id);
        var debrief = expected.GetProperty("debrief");
        Eq(debrief.GetProperty("xp_reward").GetInt32(), state.Debrief!.XpReward, id);
        Eq(debrief.GetProperty("influence_reward").GetInt32(), state.Debrief.InfluenceReward, id);
        Eq(debrief.GetProperty("ending_tier").GetString(), state.Debrief.EndingTier, id);
        Eq(debrief.GetProperty("summary").GetString(), state.Debrief.Summary, id);
        if (expected.GetProperty("pending_encounter").ValueKind == JsonValueKind.Null)
            True(state.PendingEncounter is null, id);
        else
        {
            var pending = expected.GetProperty("pending_encounter");
            Eq(pending.GetProperty("encounter_id").GetString(), state.PendingEncounter!.EncounterId, id);
            True(state.PendingEncounter.AdversaryIds.SequenceEqual(pending.GetProperty("adversary_ids").EnumerateArray().Select(v => v.GetString()!)), id);
            Eq(pending.GetProperty("difficulty").GetString(), state.PendingEncounter.Difficulty, id);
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
        catch (CampaignException ex) when (ex.Code == code) { return; }
        throw new InvalidOperationException($"expected CampaignException {code}");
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

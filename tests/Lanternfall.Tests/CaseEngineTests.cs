using System.Text.Json;
using System.Text.RegularExpressions;
using Lanternfall.Core;

static class CaseEngineTests
{
    public static List<(string Name, Action Body)> RunAll()
    {
        var tests = new List<(string, Action)>();
        void Test(string name, Action body) => tests.Add((name, body));

        JsonElement Fixtures()
        {
            var root = Path.GetDirectoryName(FindDataDir())!;
            return JsonDocument.Parse(File.ReadAllText(Path.Combine(root, "tests", "case_engine_parity_fixtures.json"))).RootElement.Clone();
        }

        JsonElement CaseDef() => CaseEngine.LoadCase();

        void ApplySteps(JsonElement caseDef, CaseRunState state, JsonElement steps)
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

        List<string> ChoiceIds(JsonElement caseDef, CaseRunState state) =>
            CaseEngine.GetAvailableChoices(caseDef, state).Select(choice => choice.GetProperty("id").GetString()!).ToList();

        Test("ash ledger loads nine scenes and three endings", () =>
        {
            var caseDef = CaseDef();
            var expected = Fixtures().GetProperty("load_case");
            Eq(expected.GetProperty("id").GetString(), caseDef.GetProperty("id").GetString());
            Eq(expected.GetProperty("title").GetString(), caseDef.GetProperty("title").GetString());
            Eq(expected.GetProperty("start_scene").GetString(), caseDef.GetProperty("start_scene").GetString());
            Eq(expected.GetProperty("scene_count").GetInt32(), caseDef.GetProperty("scenes").EnumerateObject().Count());
            var endings = caseDef.GetProperty("scenes").EnumerateObject()
                .Where(scene => scene.Value.TryGetProperty("ending", out var ending) && ending.GetBoolean())
                .Select(scene => scene.Name).ToList();
            True(endings.SequenceEqual(expected.GetProperty("ending_ids").EnumerateArray().Select(v => v.GetString()!)));
            foreach (var endingId in endings)
            {
                var debrief = caseDef.GetProperty("scenes").GetProperty(endingId).GetProperty("debrief");
                True(debrief.TryGetProperty("xp_reward", out _));
                True(debrief.TryGetProperty("influence_reward", out _));
                True(debrief.TryGetProperty("ending_tier", out _));
                True(debrief.TryGetProperty("summary", out _));
            }
        });

        Test("case encounters reference bestiary adversaries", () =>
        {
            CaseEngine.ValidateCaseAgainstBestiary(CaseDef(), Bestiary.LoadBestiary());
        });

        Test("apply choice returns outcome narrative", () =>
        {
            var caseDef = CaseDef();
            var state = CaseEngine.StartCase(caseDef);
            CaseEngine.ApplyChoice(caseDef, state, "depart_for_pier_nine");
            var quiet = CaseEngine.ApplyChoice(caseDef, state, "take_quiet_brief");
            True(quiet.Narrative.Length > 40, quiet.Narrative);
            var search = CaseEngine.ApplyChoice(caseDef, state, "search_pilings", roll: 1, target: 40);
            True(search.Success == true);
            True(search.Narrative.Length > 40, search.Narrative);
            True(!search.Narrative.Contains("target", StringComparison.OrdinalIgnoreCase));
        });

        Test("case text stays original", () =>
        {
            var root = Path.GetDirectoryName(FindDataDir())!;
            var blob = File.ReadAllText(Path.Combine(root, "data", "cases", "ash_ledger.json"))
                       + File.ReadAllText(Path.Combine(root, "design", "12-narrative-case-engine-spec.md"));
            var forbidden = new Regex(
                @"\b(bolter|lasgun|psyker|warp|chaos|imperium|inquisitor|adeptus|servitor|ork|eldar|tyranid|astartes|" + "auto" + "gun|" + "data" + "slate|" + "tech" + "-use|" + "medi" + @"cae)\b",
                RegexOptions.IgnoreCase);
            True(!forbidden.IsMatch(blob), "forbidden term in case text");
        });

        Test("validation rejects unknown start and next scenes", () =>
        {
            var payload = JsonNodeClone(CaseDef());
            payload["start_scene"] = "missing_scene";
            ThrowsCode(() => CaseEngine.ValidateCase(ToElement(payload)), "unknown_start_scene");

            payload = JsonNodeClone(CaseDef());
            payload["scenes"]!["magister_briefing"]!["choices"]![0]!["next_scene"] = "nowhere";
            ThrowsCode(() => CaseEngine.ValidateCase(ToElement(payload)), "unknown_next_scene");
        });

        Test("validation rejects duplicate choices and missing endings", () =>
        {
            var payload = JsonNodeClone(CaseDef());
            var first = payload["scenes"]!["pier_nine"]!["choices"]![0]!["id"]!.GetValue<string>();
            payload["scenes"]!["pier_nine"]!["choices"]![1]!["id"] = first;
            ThrowsCode(() => CaseEngine.ValidateCase(ToElement(payload)), "duplicate_choice");

            payload = JsonNodeClone(CaseDef());
            foreach (var scene in payload["scenes"]!.AsObject())
            {
                scene.Value!["ending"] = false;
                if (scene.Value["choices"] is null || scene.Value["choices"]!.AsArray().Count == 0)
                {
                    scene.Value["choices"] = JsonSerializer.SerializeToNode(new[]
                    {
                        new Dictionary<string, string>
                        {
                            ["id"] = "leave_" + scene.Key,
                            ["label"] = "Leave",
                            ["next_scene"] = "magister_briefing",
                        }
                    });
                }
            }
            ThrowsCode(() => CaseEngine.ValidateCase(ToElement(payload)), "no_ending");
        });

        Test("bestiary validation rejects unknown adversaries", () =>
        {
            var payload = JsonNodeClone(CaseDef());
            payload["scenes"]!["cinder_warehouse"]!["choices"]![1]!["effects"]!["encounter"]!["adversary_ids"] =
                JsonSerializer.SerializeToNode(new[] { "not_a_foe" });
            ThrowsCode(() => CaseEngine.ValidateCaseAgainstBestiary(ToElement(payload), Bestiary.LoadBestiary()), "unknown_adversary");
        });

        Test("unavailable and completed choices raise", () =>
        {
            var caseDef = CaseDef();
            var state = CaseEngine.StartCase(caseDef, seals: 0);
            CaseEngine.ApplyChoice(caseDef, state, "depart_for_pier_nine");
            ThrowsCode(() => CaseEngine.ApplyChoice(caseDef, state, "flash_authority"), "choice_unavailable");
            CaseEngine.ApplyChoice(caseDef, state, "demand_escort");
            CaseEngine.ApplyChoice(caseDef, state, "abandon_case");
            True(state.Completed);
            ThrowsCode(() => CaseEngine.ApplyChoice(caseDef, state, "quiet_purge"), "case_completed");
        });

        Test("skill checks require roll and target", () =>
        {
            var caseDef = CaseDef();
            var state = CaseEngine.StartCase(caseDef);
            CaseEngine.ApplyChoice(caseDef, state, "depart_for_pier_nine");
            CaseEngine.ApplyChoice(caseDef, state, "take_quiet_brief");
            ThrowsCode(() => CaseEngine.ApplyChoice(caseDef, state, "search_pilings", target: 40), "missing_roll");
            ThrowsCode(() => CaseEngine.ApplyChoice(caseDef, state, "search_pilings", roll: 20), "missing_target");
        });

        Test("subtlety and seals clamp", () =>
        {
            var caseDef = CaseDef();
            var state = CaseEngine.StartCase(caseDef, subtlety: 98, seals: 0);
            CaseEngine.ApplyChoice(caseDef, state, "depart_for_pier_nine");
            CaseEngine.ApplyChoice(caseDef, state, "take_quiet_brief");
            Eq(100, state.Subtlety);
            state = CaseEngine.StartCase(caseDef, subtlety: 4, seals: 1);
            CaseEngine.ApplyChoice(caseDef, state, "depart_for_pier_nine");
            CaseEngine.ApplyChoice(caseDef, state, "flash_authority");
            Eq(0, state.Seals);
            Eq(0, state.Subtlety);
        });

        Test("export import round trip", () =>
        {
            var spec = Fixtures().GetProperty("export_import");
            var caseDef = CaseDef();
            var state = CaseEngine.StartCase(caseDef, spec.GetProperty("subtlety").GetInt32(), spec.GetProperty("seals").GetInt32());
            ApplySteps(caseDef, state, spec.GetProperty("steps"));
            var exported = CaseEngine.ExportCaseProgressJson(state);
            var restored = CaseEngine.ImportCaseProgressJson(exported);
            Eq(exported, CaseEngine.ExportCaseProgressJson(restored));
            var expected = spec.GetProperty("expected");
            Eq(expected.GetProperty("current_scene_id").GetString(), restored.CurrentSceneId);
            True(restored.CluesFound.SequenceEqual(expected.GetProperty("clues_found").EnumerateArray().Select(v => v.GetString()!)));
            Eq(expected.GetProperty("step_count").GetInt32(), restored.StepLog.Count);
            True(restored.ResolvedChoices.ContainsKey("pier_nine"));
        });

        CaseRunState AtTallyOffice(JsonElement caseDef)
        {
            var state = CaseEngine.StartCase(caseDef);
            CaseEngine.ApplyChoice(caseDef, state, "depart_for_pier_nine");
            CaseEngine.ApplyChoice(caseDef, state, "take_quiet_brief");
            CaseEngine.ApplyChoice(caseDef, state, "search_pilings", 20, 50);
            CaseEngine.ApplyChoice(caseDef, state, "follow_ash_stain");
            return state;
        }

        Test("succeeded choice disappears and cannot be repeated", () =>
        {
            var caseDef = CaseDef();
            var state = AtTallyOffice(caseDef);
            CaseEngine.ApplyChoice(caseDef, state, "decode_ash_ledger", 20, 50);
            True(state.CluesFound.Contains("ash_ledger_page"));
            True(!ChoiceIds(caseDef, state).Contains("decode_ash_ledger"));
            ThrowsCode(() => CaseEngine.ApplyChoice(caseDef, state, "decode_ash_ledger", 20, 50), "choice_unavailable");
            True(ChoiceIds(caseDef, state).Contains("tally_to_warehouse"));
            True(ChoiceIds(caseDef, state).Contains("tally_to_pier"));
        });

        Test("failed test with sparks offers one reroll that spends a spark", () =>
        {
            var caseDef = CaseDef();
            var state = AtTallyOffice(caseDef);
            var result = CaseEngine.ApplyChoice(caseDef, state, "decode_ash_ledger", 90, 40, lanternSparks: 2);
            True(result.Success == false);
            True(result.PendingReroll);
            Eq(0, state.InsanityDelta);
            True(!ChoiceIds(caseDef, state).Contains("decode_ash_ledger"));
            var pending = CaseEngine.GetPendingReroll(state);
            Eq("decode_ash_ledger", pending!.ChoiceId);
            var rerolled = CaseEngine.RerollChoice(caseDef, state, 10, 40, lanternSparks: 2);
            Eq(1, rerolled.SparksSpent);
            True(rerolled.Success == true);
            True(state.CluesFound.Contains("ash_ledger_page"));
            True(state.PendingReroll is null);
            True(!ChoiceIds(caseDef, state).Contains("decode_ash_ledger"));
            True(state.RerolledChoices.Contains("decode_ash_ledger"));
        });

        Test("failed test with zero sparks disappears without soft-locking navigation", () =>
        {
            var caseDef = CaseDef();
            var state = AtTallyOffice(caseDef);
            var result = CaseEngine.ApplyChoice(caseDef, state, "decode_ash_ledger", 90, 40, lanternSparks: 0);
            True(result.Success == false);
            True(!result.PendingReroll);
            Eq(1, state.InsanityDelta);
            var available = ChoiceIds(caseDef, state);
            True(!available.Contains("decode_ash_ledger"));
            True(available.Contains("tally_to_warehouse"));
            True(available.Contains("tally_to_pier"));
            CaseEngine.ApplyChoice(caseDef, state, "tally_to_pier");
            Eq("pier_nine", state.CurrentSceneId);
            CaseEngine.ApplyChoice(caseDef, state, "follow_ash_stain");
            Eq("tally_office", state.CurrentSceneId);
            True(ChoiceIds(caseDef, state).Contains("tally_to_warehouse"));
            True(!ChoiceIds(caseDef, state).Contains("decode_ash_ledger"));
        });

        Test("resolved choices survive save and load", () =>
        {
            var caseDef = CaseDef();
            var state = AtTallyOffice(caseDef);
            CaseEngine.ApplyChoice(caseDef, state, "decode_ash_ledger", 20, 50);
            var restored = CaseEngine.ImportCaseProgressJson(CaseEngine.ExportCaseProgressJson(state));
            True(!ChoiceIds(caseDef, restored).Contains("decode_ash_ledger"));
            True(ChoiceIds(caseDef, restored).Contains("tally_to_pier"));
        });

        Test("assist and resolve fixtures", () =>
        {
            foreach (var c in Fixtures().GetProperty("assist").EnumerateArray())
                Eq(c.GetProperty("bonus").GetInt32(), CaseEngine.AssistBonus(c.GetProperty("qualified_assistants").GetInt32()));
            foreach (var c in Fixtures().GetProperty("resolve_case_test").EnumerateArray())
            {
                var result = CaseEngine.ResolveCaseTest(c.GetProperty("roll").GetInt32(), c.GetProperty("target").GetInt32());
                Eq(c.GetProperty("success").GetBoolean(), result.Success);
                Eq(c.GetProperty("critical_success").GetBoolean(), result.CriticalSuccess);
                Eq(c.GetProperty("critical_failure").GetBoolean(), result.CriticalFailure);
            }
        });

        Test("gating fixtures", () =>
        {
            var caseDef = CaseDef();
            foreach (var c in Fixtures().GetProperty("gating").EnumerateArray())
            {
                var state = CaseEngine.StartCase(caseDef, c.GetProperty("subtlety").GetInt32(), c.GetProperty("seals").GetInt32());
                ApplySteps(caseDef, state, c.GetProperty("steps"));
                True(ChoiceIds(caseDef, state).SequenceEqual(c.GetProperty("expected_choice_ids").EnumerateArray().Select(v => v.GetString()!)),
                    c.GetProperty("id").GetString() ?? "");
            }
        });

        Test("skill check fixtures", () =>
        {
            var caseDef = CaseDef();
            foreach (var c in Fixtures().GetProperty("skill_checks").EnumerateArray())
            {
                var state = CaseEngine.StartCase(caseDef);
                ApplySteps(caseDef, state, c.GetProperty("steps"));
                var result = CaseEngine.ApplyChoice(caseDef, state, c.GetProperty("choice_id").GetString()!,
                    c.GetProperty("roll").GetInt32(), c.GetProperty("target").GetInt32(),
                    c.GetProperty("qualified_assistants").GetInt32());
                var expected = c.GetProperty("expected");
                var id = c.GetProperty("id").GetString() ?? "";
                Eq(expected.GetProperty("success").GetBoolean(), result.Success ?? false, id);
                Eq(expected.GetProperty("final_target").GetInt32(), result.Test!.Target, id);
                Eq(expected.GetProperty("assist_bonus").GetInt32(), result.Test.AssistBonus, id);
                True(state.CluesFound.SequenceEqual(expected.GetProperty("clues_found").EnumerateArray().Select(v => v.GetString()!)), id);
                if (expected.TryGetProperty("insanity_delta", out var insanity))
                    Eq(insanity.GetInt32(), state.InsanityDelta, id);
                if (expected.TryGetProperty("subtlety", out var subtlety))
                    Eq(subtlety.GetInt32(), state.Subtlety, id);
            }
        });

        Test("playthrough fixtures", () =>
        {
            var caseDef = CaseDef();
            foreach (var c in Fixtures().GetProperty("playthroughs").EnumerateArray())
            {
                var state = CaseEngine.StartCase(caseDef, c.GetProperty("subtlety").GetInt32(), c.GetProperty("seals").GetInt32());
                ApplySteps(caseDef, state, c.GetProperty("steps"));
                AssertExpected(state, c.GetProperty("expected"), c.GetProperty("id").GetString() ?? "");
            }
        });

        return tests;
    }

    static void AssertExpected(CaseRunState state, JsonElement expected, string id)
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

    static System.Text.Json.Nodes.JsonObject JsonNodeClone(JsonElement element) =>
        System.Text.Json.Nodes.JsonNode.Parse(element.GetRawText())!.AsObject();

    static JsonElement ToElement(System.Text.Json.Nodes.JsonObject obj) =>
        JsonDocument.Parse(obj.ToJsonString()).RootElement.Clone();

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
        catch (CaseEngineException ex) when (ex.Code == code) { return; }
        throw new InvalidOperationException($"expected CaseEngineException {code}");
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

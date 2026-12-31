using System.Text.Json;

namespace VesperInquest.Core;

public sealed class CaseEngineException : InvalidOperationException
{
    public string Code { get; }
    public CaseEngineException(string code, string message) : base(message) => Code = code;
}

public sealed class CaseEncounter
{
    public string EncounterId { get; set; } = "";
    public List<string> AdversaryIds { get; set; } = [];
    public string Difficulty { get; set; } = "standard";
    public string ConflictId { get; set; } = "";
    public string MapId { get; set; } = "";
}

public sealed class CaseDebrief
{
    public int XpReward { get; set; }
    public int SwayReward { get; set; }
    public string EndingTier { get; set; } = "";
    public string Summary { get; set; } = "";
}

public sealed class CaseStepLogEntry
{
    public string ChoiceId { get; set; } = "";
    public string FromScene { get; set; } = "";
    public string NextScene { get; set; } = "";
    public bool? Success { get; set; }
    public int? Roll { get; set; }
    public int? Target { get; set; }
    public int AssistBonus { get; set; }
    public CaseEncounter? PendingEncounter { get; set; }
    public bool Completed { get; set; }
    public string? EndingId { get; set; }
    public bool Rerolled { get; set; }
}

public sealed class CasePendingReroll
{
    public string SceneId { get; set; } = "";
    public string ChoiceId { get; set; } = "";
    public string Label { get; set; } = "";
    public int Roll { get; set; }
    public int Target { get; set; }
    public int LeadTarget { get; set; }
    public int QualifiedAssistants { get; set; }
    public CaseTestResult? Test { get; set; }
}

public sealed class CaseRunState
{
    public string CaseId { get; set; } = "";
    public string CurrentSceneId { get; set; } = "";
    public List<string> VisitedScenes { get; set; } = [];
    public List<string> Flags { get; set; } = [];
    public List<string> CluesFound { get; set; } = [];
    public int Discretion { get; set; } = 50;
    public int Heat { get; set; }
    public int Seals { get; set; }
    public int SwayDelta { get; set; }
    public int CorruptionDelta { get; set; }
    public int FractureDelta { get; set; }
    public CaseEncounter? PendingEncounter { get; set; }
    public bool Completed { get; set; }
    public string? EndingId { get; set; }
    public CaseDebrief? Debrief { get; set; }
    public List<CaseStepLogEntry> StepLog { get; set; } = [];
    public Dictionary<string, List<string>> ResolvedChoices { get; set; } = new(StringComparer.Ordinal);
    public CasePendingReroll? PendingReroll { get; set; }
    public List<string> RerolledChoices { get; set; } = [];
    public List<string> ResolvedEncounters { get; set; } = [];
    public List<string> ResolvedConflicts { get; set; } = [];
}

public sealed class CaseTestResult
{
    public int Roll { get; set; }
    public int Target { get; set; }
    public bool Success { get; set; }
    public bool CriticalSuccess { get; set; }
    public bool CriticalFailure { get; set; }
    public int DegreesOfSuccess { get; set; }
    public int DegreesOfFailure { get; set; }
    public int LeadTarget { get; set; }
    public int Modifier { get; set; }
    public int AssistBonus { get; set; }
    public int AssistantsCounted { get; set; }
}

public sealed class CaseChoiceResult
{
    public bool Ok { get; set; } = true;
    public string ChoiceId { get; set; } = "";
    public string FromScene { get; set; } = "";
    public string NextScene { get; set; } = "";
    public bool? Success { get; set; }
    public CaseTestResult? Test { get; set; }
    public string Narrative { get; set; } = "";
    public CaseRunState State { get; set; } = new();
    public bool PendingReroll { get; set; }
    public int SparksSpent { get; set; }
}

/// <summary>Narrative case / mission engine. Ported from prototype/case_engine.py.
/// Loads case JSON on its own so it does not depend on GameData.cs.</summary>
public static class CaseEngine
{
    public const int AssistBonusPer = 10;
    public const int AssistCap = 2;
    public const int AssistBonusMax = 20;
    public const int DiscretionMin = 0;
    public const int DiscretionMax = 100;
    public const int DiscretionDefault = 50;
    public const int SealsMin = 0;
    static readonly HashSet<string> Difficulties = ["routine", "standard", "perilous", "deadly"];

    public static string DefaultDataDir()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            var candidate = Path.Combine(dir.FullName, "data", "cases", "ash_ledger.json");
            if (File.Exists(candidate))
                return Path.Combine(dir.FullName, "data");
            dir = dir.Parent;
        }
        throw new FileNotFoundException("could not locate data/cases/ash_ledger.json from " + AppContext.BaseDirectory);
    }

    static void Require(bool condition, string code, string message)
    {
        if (!condition) throw new CaseEngineException(code, message);
    }

    static int AsInt(JsonElement value, string code, string message)
    {
        Require(value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out _), code, message);
        return value.GetInt32();
    }

    static string AsStr(JsonElement? value, string code, string message)
    {
        Require(value is { ValueKind: JsonValueKind.String } && !string.IsNullOrWhiteSpace(value.Value.GetString()), code, message);
        return value!.Value.GetString()!;
    }

    static List<string> AsStrList(JsonElement obj, string key, string code, string message)
    {
        if (!obj.TryGetProperty(key, out var value) || value.ValueKind == JsonValueKind.Null)
            return [];
        Require(value.ValueKind == JsonValueKind.Array, code, message);
        var list = new List<string>();
        foreach (var item in value.EnumerateArray())
        {
            Require(item.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(item.GetString()), code, message);
            list.Add(item.GetString()!);
        }
        return list;
    }

    static int Clamp(int value, int lo, int hi) => Math.Max(lo, Math.Min(hi, value));

    public static int AssistBonus(int qualifiedAssistants)
    {
        var counted = Math.Min(AssistCap, Math.Max(0, qualifiedAssistants));
        return Math.Min(AssistBonusMax, counted * AssistBonusPer);
    }

    public static CaseTestResult ResolveCaseTest(int roll, int target)
    {
        Require(roll is >= 1 and <= 100, "invalid_roll", "roll must be 1..100");
        if (roll == 1)
        {
            return new CaseTestResult
            {
                Roll = 1,
                Target = target,
                Success = true,
                CriticalSuccess = true,
                DegreesOfSuccess = target >= 1 ? Math.Max(0, (target - 1) / 10) : 0,
            };
        }
        if (roll == 100)
        {
            return new CaseTestResult
            {
                Roll = 100,
                Target = target,
                Success = false,
                CriticalFailure = true,
                DegreesOfFailure = target < 100 ? Math.Max(0, (100 - target) / 10) : 0,
            };
        }
        var resolved = Dice.ResolveTest(roll, target);
        return new CaseTestResult
        {
            Roll = resolved.Roll,
            Target = resolved.Target,
            Success = resolved.Success,
            CriticalSuccess = resolved.CriticalSuccess,
            CriticalFailure = resolved.CriticalFailure,
            DegreesOfSuccess = resolved.DegreesOfSuccess,
            DegreesOfFailure = resolved.DegreesOfFailure,
        };
    }

    static IEnumerable<string> ChoiceTargets(JsonElement choice)
    {
        if (choice.TryGetProperty("next_scene", out var next) && next.ValueKind == JsonValueKind.String)
            yield return next.GetString()!;
        foreach (var branchName in new[] { "on_success", "on_failure" })
        {
            if (choice.TryGetProperty(branchName, out var branch) && branch.ValueKind == JsonValueKind.Object
                && branch.TryGetProperty("next_scene", out var branchNext) && branchNext.ValueKind == JsonValueKind.String)
                yield return branchNext.GetString()!;
        }
    }

    static void ValidateOptionalText(JsonElement blob, string key, string path)
    {
        if (!blob.TryGetProperty(key, out var value) || value.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined)
            return;
        AsStr(value, "invalid_narrative", $"{path} must be a non-empty string");
    }

    public static string ChoiceNarrative(JsonElement choice, bool? success)
    {
        if (choice.TryGetProperty("skill_check", out var skill) && skill.ValueKind == JsonValueKind.Object)
        {
            var branchName = success == true ? "on_success" : "on_failure";
            if (choice.TryGetProperty(branchName, out var branch) && branch.ValueKind == JsonValueKind.Object
                && branch.TryGetProperty("text", out var branchText) && branchText.ValueKind == JsonValueKind.String)
                return (branchText.GetString() ?? "").Trim();
            return "";
        }
        if (choice.TryGetProperty("outcome_text", out var outcome) && outcome.ValueKind == JsonValueKind.String)
            return (outcome.GetString() ?? "").Trim();
        if (choice.TryGetProperty("effects", out var effects) && effects.ValueKind == JsonValueKind.Object
            && effects.TryGetProperty("text", out var nested) && nested.ValueKind == JsonValueKind.String)
            return (nested.GetString() ?? "").Trim();
        return "";
    }

    static void ValidateEffects(JsonElement? effects, HashSet<string> sceneIds, string path)
    {
        if (effects is null || effects.Value.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined)
            return;
        var blob = effects.Value;
        Require(blob.ValueKind == JsonValueKind.Object, "invalid_effects", $"{path} effects must be an object");
        foreach (var key in new[] { "add_flags", "remove_flags", "add_clues" })
            AsStrList(blob, key, "invalid_effects", $"{path}.{key} must be a string list");
        foreach (var key in new[] { "discretion_delta", "seals_delta", "sway_delta", "corruption_delta", "fracture_delta" })
        {
            if (blob.TryGetProperty(key, out var delta))
                AsInt(delta, "invalid_effects", $"{path}.{key} must be an integer");
        }
        if (blob.TryGetProperty("next_scene", out var next) && next.ValueKind != JsonValueKind.Null)
        {
            var nxt = AsStr(next, "invalid_next_scene", $"{path}.next_scene must be a scene id");
            Require(sceneIds.Contains(nxt), "unknown_next_scene", $"{path} points to unknown scene '{nxt}'");
        }
        if (blob.TryGetProperty("encounter", out var encounter) && encounter.ValueKind != JsonValueKind.Null)
        {
            Require(encounter.ValueKind == JsonValueKind.Object, "invalid_encounter", $"{path}.encounter must be an object");
            AsStr(encounter.TryGetProperty("encounter_id", out var eid) ? eid : default, "invalid_encounter", $"{path}.encounter needs encounter_id");
            var ids = AsStrList(encounter, "adversary_ids", "invalid_encounter", $"{path}.encounter.adversary_ids must be a string list");
            Require(ids.Count > 0, "invalid_encounter", $"{path}.encounter needs adversary_ids");
            var difficulty = encounter.TryGetProperty("difficulty", out var diff) && diff.ValueKind == JsonValueKind.String
                ? diff.GetString()! : "standard";
            Require(Difficulties.Contains(difficulty), "invalid_encounter", $"{path}.encounter.difficulty must be a known difficulty");
        }
    }

    static void ValidateChoice(JsonElement choice, HashSet<string> sceneIds, HashSet<string> seenChoices, string path)
    {
        Require(choice.ValueKind == JsonValueKind.Object, "invalid_choice", $"{path} must be an object");
        var choiceId = AsStr(choice.TryGetProperty("id", out var idEl) ? idEl : default, "missing_choice_id", $"{path} needs an id");
        Require(seenChoices.Add(choiceId), "duplicate_choice", $"duplicate choice id '{choiceId}'");
        AsStr(choice.TryGetProperty("label", out var labelEl) ? labelEl : default, "missing_choice_label", $"choice '{choiceId}' needs a label");
        foreach (var key in new[] { "requires_flags", "forbids_flags", "requires_clues", "forbids_clues" })
            AsStrList(choice, key, "invalid_gating", $"choice '{choiceId}'.{key} must be a string list");
        foreach (var key in new[] { "min_discretion", "min_seals" })
        {
            if (choice.TryGetProperty(key, out var gate))
            {
                var value = AsInt(gate, "invalid_gating", $"choice '{choiceId}'.{key} must be an integer");
                Require(value >= 0, "invalid_gating", $"choice '{choiceId}'.{key} must be >= 0");
            }
        }
        if (choice.TryGetProperty("skill_check", out var skill) && skill.ValueKind != JsonValueKind.Null)
        {
            Require(skill.ValueKind == JsonValueKind.Object, "invalid_skill_check", $"choice '{choiceId}' skill_check must be an object");
            AsStr(skill.TryGetProperty("skill", out var skillId) ? skillId : default, "invalid_skill_check", $"choice '{choiceId}' skill_check needs skill");
            if (skill.TryGetProperty("modifier", out var modifier))
                AsInt(modifier, "invalid_skill_check", $"choice '{choiceId}' modifier must be an integer");
            Require(choice.TryGetProperty("on_success", out var success) && success.ValueKind == JsonValueKind.Object,
                "missing_branch", $"choice '{choiceId}' needs on_success");
            Require(choice.TryGetProperty("on_failure", out var failure) && failure.ValueKind == JsonValueKind.Object,
                "missing_branch", $"choice '{choiceId}' needs on_failure");
            AsStr(success.TryGetProperty("next_scene", out var sNext) ? sNext : default, "missing_next_scene",
                $"choice '{choiceId}' on_success needs next_scene");
            AsStr(failure.TryGetProperty("next_scene", out var fNext) ? fNext : default, "missing_next_scene",
                $"choice '{choiceId}' on_failure needs next_scene");
            ValidateEffects(success, sceneIds, $"choice '{choiceId}'.on_success");
            ValidateEffects(failure, sceneIds, $"choice '{choiceId}'.on_failure");
            ValidateOptionalText(success, "text", $"choice '{choiceId}'.on_success.text");
            ValidateOptionalText(failure, "text", $"choice '{choiceId}'.on_failure.text");
        }
        else
        {
            var nxt = AsStr(choice.TryGetProperty("next_scene", out var nextEl) ? nextEl : default, "missing_next_scene",
                $"choice '{choiceId}' needs next_scene");
            Require(sceneIds.Contains(nxt), "unknown_next_scene", $"choice '{choiceId}' points to unknown scene '{nxt}'");
            if (choice.TryGetProperty("effects", out var effects))
                ValidateEffects(effects, sceneIds, $"choice '{choiceId}'");
            ValidateOptionalText(choice, "outcome_text", $"choice '{choiceId}'.outcome_text");
        }
        foreach (var nxt in ChoiceTargets(choice))
            Require(sceneIds.Contains(nxt), "unknown_next_scene", $"choice '{choiceId}' points to unknown scene '{nxt}'");
    }

    public static JsonElement ValidateCase(JsonElement payload)
    {
        Require(payload.ValueKind == JsonValueKind.Object, "invalid_payload", "case file must be an object");
        AsStr(payload.TryGetProperty("id", out var idEl) ? idEl : default, "missing_id", "case needs an id");
        AsStr(payload.TryGetProperty("title", out var titleEl) ? titleEl : default, "missing_title", "case needs a title");
        var start = AsStr(payload.TryGetProperty("start_scene", out var startEl) ? startEl : default, "missing_start_scene", "case needs start_scene");
        Require(payload.TryGetProperty("scenes", out var scenes) && scenes.ValueKind == JsonValueKind.Object && scenes.EnumerateObject().Any(),
            "invalid_scenes", "scenes must be a non-empty object");
        var sceneIds = new HashSet<string>();
        foreach (var sceneProp in scenes.EnumerateObject())
        {
            Require(!string.IsNullOrWhiteSpace(sceneProp.Name), "invalid_scene", "scene keys must be ids");
            Require(sceneProp.Value.ValueKind == JsonValueKind.Object, "invalid_scene", $"scene '{sceneProp.Name}' must be an object");
            var sceneId = sceneProp.Value.TryGetProperty("id", out var sid) && sid.ValueKind == JsonValueKind.String
                ? sid.GetString()! : sceneProp.Name;
            Require(sceneId == sceneProp.Name, "scene_id_mismatch", $"scene key '{sceneProp.Name}' must match id '{sceneId}'");
            Require(sceneIds.Add(sceneId), "duplicate_scene", $"duplicate scene id '{sceneId}'");
        }
        Require(sceneIds.Contains(start), "unknown_start_scene", $"start_scene '{start}' does not exist");
        if (payload.TryGetProperty("clues", out var clues))
        {
            Require(clues.ValueKind == JsonValueKind.Object, "invalid_clues", "clues must be an object");
            foreach (var clue in clues.EnumerateObject())
            {
                Require(!string.IsNullOrWhiteSpace(clue.Name), "invalid_clue", "clue ids must be strings");
                Require(clue.Value.ValueKind == JsonValueKind.Object, "invalid_clue", $"clue '{clue.Name}' must be an object");
            }
        }

        var seenChoices = new HashSet<string>();
        var endings = new List<string>();
        foreach (var sceneProp in scenes.EnumerateObject())
        {
            var scene = sceneProp.Value;
            var sceneId = sceneProp.Name;
            AsStr(scene.TryGetProperty("title", out var st) ? st : default, "missing_scene_title", $"scene '{sceneId}' needs a title");
            AsStr(scene.TryGetProperty("text", out var sx) ? sx : default, "missing_scene_text", $"scene '{sceneId}' needs text");
            var ending = scene.TryGetProperty("ending", out var endingEl) && endingEl.ValueKind == JsonValueKind.True;
            var choices = scene.TryGetProperty("choices", out var choiceEl) ? choiceEl : default;
            if (choiceEl.ValueKind is not JsonValueKind.Undefined and not JsonValueKind.Null)
                Require(choiceEl.ValueKind == JsonValueKind.Array, "invalid_choices", $"scene '{sceneId}' choices must be a list");
            var choiceCount = choiceEl.ValueKind == JsonValueKind.Array ? choiceEl.GetArrayLength() : 0;
            if (ending)
            {
                endings.Add(sceneId);
                Require(scene.TryGetProperty("debrief", out var debrief) && debrief.ValueKind == JsonValueKind.Object,
                    "invalid_debrief", $"ending '{sceneId}' needs a debrief");
                AsInt(debrief.GetProperty("xp_reward"), "invalid_debrief", $"ending '{sceneId}' needs xp_reward");
                AsInt(debrief.GetProperty("sway_reward"), "invalid_debrief", $"ending '{sceneId}' needs sway_reward");
                AsStr(debrief.TryGetProperty("ending_tier", out var tier) ? tier : default, "invalid_debrief", $"ending '{sceneId}' needs ending_tier");
                AsStr(debrief.TryGetProperty("summary", out var summary) ? summary : default, "invalid_debrief", $"ending '{sceneId}' needs summary");
                Require(choiceCount == 0, "ending_has_choices", $"ending '{sceneId}' must not offer choices");
            }
            else
            {
                Require(choiceCount > 0, "scene_without_choices", $"scene '{sceneId}' needs at least one choice");
                var index = 0;
                foreach (var choice in choiceEl.EnumerateArray())
                    ValidateChoice(choice, sceneIds, seenChoices, $"scene '{sceneId}' choice {index++}");
            }
        }
        Require(endings.Count > 0, "no_ending", "case needs at least one terminal ending");
        return payload;
    }

    public static JsonElement LoadCase(string? path = null)
    {
        var target = path ?? Path.Combine(DefaultDataDir(), "cases", "ash_ledger.json");
        using var doc = JsonDocument.Parse(File.ReadAllText(target));
        return ValidateCase(doc.RootElement.Clone());
    }

    static HashSet<string> BestiaryIds(BestiaryCatalog? bestiary)
    {
        var catalog = bestiary ?? Bestiary.LoadBestiary();
        return catalog.Adversaries.Select(entry => entry.Id).ToHashSet();
    }

    static IEnumerable<(string ChoiceId, JsonElement Encounter)> IterEncounters(JsonElement caseDef)
    {
        foreach (var scene in caseDef.GetProperty("scenes").EnumerateObject())
        {
            if (!scene.Value.TryGetProperty("choices", out var choices) || choices.ValueKind != JsonValueKind.Array)
                continue;
            foreach (var choice in choices.EnumerateArray())
            {
                var choiceId = choice.GetProperty("id").GetString() ?? "";
                foreach (var key in new[] { "effects", "on_success", "on_failure" })
                {
                    if (choice.TryGetProperty(key, out var blob) && blob.ValueKind == JsonValueKind.Object
                        && blob.TryGetProperty("encounter", out var encounter) && encounter.ValueKind == JsonValueKind.Object)
                        yield return (choiceId, encounter);
                }
            }
        }
    }

    public static JsonElement ValidateCaseAgainstBestiary(JsonElement caseDef, BestiaryCatalog? bestiary = null)
    {
        caseDef = ValidateCase(caseDef);
        var known = BestiaryIds(bestiary);
        foreach (var (choiceId, encounter) in IterEncounters(caseDef))
        {
            foreach (var adversaryId in AsStrList(encounter, "adversary_ids", "invalid_encounter", "adversary_ids must be a string list"))
                Require(known.Contains(adversaryId), "unknown_adversary", $"choice '{choiceId}' references unknown adversary '{adversaryId}'");
        }
        return caseDef;
    }

    public static CaseRunState StartCase(JsonElement caseDef, int discretion = DiscretionDefault, int seals = 0, int heat = 0)
    {
        caseDef = ValidateCase(caseDef);
        discretion = Clamp(discretion, DiscretionMin, DiscretionMax);
        seals = Math.Max(SealsMin, seals);
        var start = caseDef.GetProperty("start_scene").GetString()!;
        return new CaseRunState
        {
            CaseId = caseDef.GetProperty("id").GetString()!,
            CurrentSceneId = start,
            VisitedScenes = [start],
            Discretion = discretion,
            Heat = Math.Max(0, heat),
            Seals = seals,
        };
    }

    static JsonElement Scene(JsonElement caseDef, string sceneId)
    {
        Require(caseDef.GetProperty("scenes").TryGetProperty(sceneId, out var scene), "unknown_scene", $"unknown scene '{sceneId}'");
        return scene;
    }

    public static string SceneText(JsonElement scene, CaseRunState state)
    {
        var flags = state.Flags.ToHashSet();
        var clues = state.CluesFound.ToHashSet();
        if (scene.TryGetProperty("text_variants", out var variants) && variants.ValueKind == JsonValueKind.Array)
        {
            foreach (var variant in variants.EnumerateArray())
            {
                if (variant.ValueKind != JsonValueKind.Object) continue;
                if (!AsStrList(variant, "requires_flags", "invalid_gating", "requires_flags").All(flags.Contains))
                    continue;
                if (AsStrList(variant, "forbids_flags", "invalid_gating", "forbids_flags").Any(flags.Contains))
                    continue;
                if (!AsStrList(variant, "requires_clues", "invalid_gating", "requires_clues").All(clues.Contains))
                    continue;
                if (variant.TryGetProperty("text", out var text) && text.ValueKind == JsonValueKind.String)
                    return text.GetString() ?? "";
            }
        }
        return scene.TryGetProperty("text", out var baseText) ? baseText.GetString() ?? "" : "";
    }

    static bool ChoiceAvailable(JsonElement choice, CaseRunState state)
    {
        var flags = state.Flags.ToHashSet();
        var clues = state.CluesFound.ToHashSet();
        if (!AsStrList(choice, "requires_flags", "invalid_gating", "requires_flags").All(flags.Contains))
            return false;
        if (AsStrList(choice, "forbids_flags", "invalid_gating", "forbids_flags").Any(flags.Contains))
            return false;
        if (!AsStrList(choice, "requires_clues", "invalid_gating", "requires_clues").All(clues.Contains))
            return false;
        if (AsStrList(choice, "forbids_clues", "invalid_gating", "forbids_clues").Any(clues.Contains))
            return false;
        var minDiscretion = choice.TryGetProperty("min_discretion", out var ms) ? ms.GetInt32() : 0;
        var minSeals = choice.TryGetProperty("min_seals", out var mse) ? mse.GetInt32() : 0;
        if (state.Discretion < minDiscretion || state.Seals < minSeals)
            return false;
        if (choice.TryGetProperty("min_heat", out var minHeat) && state.Heat < minHeat.GetInt32())
            return false;
        if (choice.TryGetProperty("max_heat", out var maxHeat) && state.Heat > maxHeat.GetInt32())
            return false;
        return true;
    }

    static HashSet<string> ResolvedIds(CaseRunState state, string sceneId) =>
        state.ResolvedChoices.TryGetValue(sceneId, out var stored)
            ? stored.ToHashSet(StringComparer.Ordinal)
            : [];

    static void MarkResolved(CaseRunState state, string sceneId, string choiceId)
    {
        if (!state.ResolvedChoices.TryGetValue(sceneId, out var bucket))
        {
            bucket = [];
            state.ResolvedChoices[sceneId] = bucket;
        }
        if (!bucket.Contains(choiceId))
            bucket.Add(choiceId);
    }

    static bool IsNavigationChoice(JsonElement choice, string sceneId) =>
        ChoiceTargets(choice).Any(target => target != sceneId);

    public static CasePendingReroll? GetPendingReroll(CaseRunState state) =>
        state.PendingReroll is null ? null : ClonePending(state.PendingReroll);

    public static List<JsonElement> GetAvailableChoices(JsonElement caseDef, CaseRunState state)
    {
        if (state.Completed) return [];
        if (state.PendingEncounter is not null) return [];
        var scene = Scene(caseDef, state.CurrentSceneId);
        if (scene.TryGetProperty("ending", out var ending) && ending.ValueKind == JsonValueKind.True)
            return [];
        var available = new List<JsonElement>();
        if (!scene.TryGetProperty("choices", out var choices) || choices.ValueKind != JsonValueKind.Array)
            return available;
        var resolved = ResolvedIds(state, state.CurrentSceneId);
        var pendingId = state.PendingReroll is { } pending && pending.SceneId == state.CurrentSceneId
            ? pending.ChoiceId : null;
        foreach (var choice in choices.EnumerateArray())
        {
            if (!ChoiceAvailable(choice, state))
                continue;
            var choiceId = choice.GetProperty("id").GetString() ?? "";
            if (choiceId == pendingId)
                continue;
            if (resolved.Contains(choiceId) && !IsNavigationChoice(choice, state.CurrentSceneId))
                continue;
            if (ChoiceStartsResolvedFight(choice, state))
                continue;
            available.Add(choice);
        }
        return available;
    }

    public static Dictionary<string, object?> ResolvePendingEncounter(CaseRunState state, string outcome = "victory")
    {
        Require(state.PendingEncounter is not null, "no_pending_encounter", "no encounter is pending");
        Require(outcome is "victory" or "defeat" or "retreated", "invalid_outcome",
            "outcome must be victory, defeat, or retreated");
        if (outcome == "victory")
        {
            var pending = state.PendingEncounter;
            if (pending is not null)
            {
                if (!string.IsNullOrEmpty(pending.EncounterId) && !state.ResolvedEncounters.Contains(pending.EncounterId))
                    state.ResolvedEncounters.Add(pending.EncounterId);
                var conflictId = string.IsNullOrEmpty(pending.ConflictId) ? pending.EncounterId : pending.ConflictId;
                if (!string.IsNullOrEmpty(conflictId) && !state.ResolvedConflicts.Contains(conflictId))
                    state.ResolvedConflicts.Add(conflictId);
            }
            state.PendingEncounter = null;
        }
        return new Dictionary<string, object?>
        {
            ["ok"] = true,
            ["outcome"] = outcome,
            ["pending_encounter"] = EncounterDict(state.PendingEncounter),
            ["resolved_encounters"] = state.ResolvedEncounters.ToList(),
            ["resolved_conflicts"] = state.ResolvedConflicts.ToList(),
        };
    }

    static JsonElement FindChoice(JsonElement caseDef, CaseRunState state, string choiceId)
    {
        var scene = Scene(caseDef, state.CurrentSceneId);
        if (scene.TryGetProperty("choices", out var choices) && choices.ValueKind == JsonValueKind.Array)
        {
            foreach (var choice in choices.EnumerateArray())
                if (choice.GetProperty("id").GetString() == choiceId)
                    return choice;
        }
        throw new CaseEngineException("unknown_choice", $"choice '{choiceId}' is not in scene '{state.CurrentSceneId}'");
    }

    static void AddUnique(List<string> items, IEnumerable<string> values)
    {
        foreach (var value in values)
            if (!items.Contains(value))
                items.Add(value);
    }

    static CaseEncounter? ReadEncounter(JsonElement blob)
    {
        if (!blob.TryGetProperty("encounter", out var encounter) || encounter.ValueKind != JsonValueKind.Object)
            return null;
        return new CaseEncounter
        {
            EncounterId = encounter.GetProperty("encounter_id").GetString()!,
            AdversaryIds = AsStrList(encounter, "adversary_ids", "invalid_encounter", "adversary_ids"),
            Difficulty = encounter.TryGetProperty("difficulty", out var diff) && diff.ValueKind == JsonValueKind.String
                ? diff.GetString()! : "standard",
            ConflictId = encounter.TryGetProperty("conflict_id", out var conflict) && conflict.ValueKind == JsonValueKind.String
                ? conflict.GetString()! : encounter.GetProperty("encounter_id").GetString()!,
            MapId = encounter.TryGetProperty("map_id", out var mapId) && mapId.ValueKind == JsonValueKind.String
                ? mapId.GetString() ?? "" : "",
        };
    }

    static bool EncounterResolved(CaseRunState state, CaseEncounter? encounter)
    {
        if (encounter is null) return false;
        var conflictId = string.IsNullOrEmpty(encounter.ConflictId) ? encounter.EncounterId : encounter.ConflictId;
        return state.ResolvedEncounters.Contains(encounter.EncounterId) || state.ResolvedConflicts.Contains(conflictId);
    }

    static bool ChoiceStartsResolvedFight(JsonElement choice, CaseRunState state)
    {
        if (choice.TryGetProperty("skill_check", out var skill) && skill.ValueKind == JsonValueKind.Object)
            return false;
        if (!choice.TryGetProperty("effects", out var effects) || effects.ValueKind != JsonValueKind.Object)
            return false;
        return EncounterResolved(state, ReadEncounter(effects));
    }

    static void ApplyEffects(CaseRunState state, JsonElement? effects)
    {
        if (effects is null || effects.Value.ValueKind != JsonValueKind.Object)
            return;
        var blob = effects.Value;
        AddUnique(state.Flags, AsStrList(blob, "add_flags", "invalid_effects", "add_flags"));
        var remove = AsStrList(blob, "remove_flags", "invalid_effects", "remove_flags").ToHashSet();
        if (remove.Count > 0)
            state.Flags = state.Flags.Where(flag => !remove.Contains(flag)).ToList();
        AddUnique(state.CluesFound, AsStrList(blob, "add_clues", "invalid_effects", "add_clues"));
        if (blob.TryGetProperty("discretion_delta", out var sd))
            state.Discretion = Clamp(state.Discretion + sd.GetInt32(), DiscretionMin, DiscretionMax);
        if (blob.TryGetProperty("seals_delta", out var seals))
            state.Seals = Math.Max(SealsMin, state.Seals + seals.GetInt32());
        if (blob.TryGetProperty("sway_delta", out var inf))
            state.SwayDelta += inf.GetInt32();
        if (blob.TryGetProperty("corruption_delta", out var corr))
            state.CorruptionDelta += corr.GetInt32();
        if (blob.TryGetProperty("fracture_delta", out var ins))
            state.FractureDelta += ins.GetInt32();
        var encounter = ReadEncounter(blob);
        if (encounter is not null && !EncounterResolved(state, encounter))
            state.PendingEncounter = encounter;
    }

    static void EnterScene(JsonElement caseDef, CaseRunState state, string sceneId)
    {
        state.CurrentSceneId = sceneId;
        if (!state.VisitedScenes.Contains(sceneId))
            state.VisitedScenes.Add(sceneId);
        var scene = Scene(caseDef, sceneId);
        if (scene.TryGetProperty("ending", out var ending) && ending.ValueKind == JsonValueKind.True)
        {
            state.Completed = true;
            state.EndingId = sceneId;
            var debrief = scene.GetProperty("debrief");
            state.Debrief = new CaseDebrief
            {
                XpReward = debrief.GetProperty("xp_reward").GetInt32(),
                SwayReward = debrief.GetProperty("sway_reward").GetInt32(),
                EndingTier = debrief.GetProperty("ending_tier").GetString()!,
                Summary = debrief.GetProperty("summary").GetString()!,
            };
        }
    }

    static CaseEncounter? CloneEncounter(CaseEncounter? encounter) =>
        encounter is null ? null : new CaseEncounter
        {
            EncounterId = encounter.EncounterId,
            AdversaryIds = [.. encounter.AdversaryIds],
            Difficulty = encounter.Difficulty,
            ConflictId = encounter.ConflictId,
            MapId = encounter.MapId,
        };

    static CaseTestResult ResolveSkillTest(JsonElement choice, string choiceId, int? roll, int? target, int qualifiedAssistants)
    {
        Require(roll is not null, "missing_roll", $"choice '{choiceId}' needs a d100 roll");
        Require(target is not null, "missing_target", $"choice '{choiceId}' needs a target");
        var skill = choice.GetProperty("skill_check");
        var modifier = skill.TryGetProperty("modifier", out var mod) ? mod.GetInt32() : 0;
        var bonus = AssistBonus(qualifiedAssistants);
        var finalTarget = target!.Value + modifier + bonus;
        var test = ResolveCaseTest(roll!.Value, finalTarget);
        test.LeadTarget = target.Value;
        test.Modifier = modifier;
        test.AssistBonus = bonus;
        test.AssistantsCounted = Math.Min(AssistCap, Math.Max(0, qualifiedAssistants));
        return test;
    }

    static CaseTestResult CloneTest(CaseTestResult test) => new()
    {
        Roll = test.Roll,
        Target = test.Target,
        Success = test.Success,
        CriticalSuccess = test.CriticalSuccess,
        CriticalFailure = test.CriticalFailure,
        DegreesOfSuccess = test.DegreesOfSuccess,
        DegreesOfFailure = test.DegreesOfFailure,
        LeadTarget = test.LeadTarget,
        Modifier = test.Modifier,
        AssistBonus = test.AssistBonus,
        AssistantsCounted = test.AssistantsCounted,
    };

    static CasePendingReroll ClonePending(CasePendingReroll pending) => new()
    {
        SceneId = pending.SceneId,
        ChoiceId = pending.ChoiceId,
        Label = pending.Label,
        Roll = pending.Roll,
        Target = pending.Target,
        LeadTarget = pending.LeadTarget,
        QualifiedAssistants = pending.QualifiedAssistants,
        Test = pending.Test is null ? null : CloneTest(pending.Test),
    };

    static CaseChoiceResult CommitChoice(JsonElement caseDef, CaseRunState state, JsonElement choice, string choiceId,
        string fromScene, bool? success, CaseTestResult? test, int sparksSpent = 0)
    {
        string nextScene;
        if (choice.TryGetProperty("skill_check", out var skill) && skill.ValueKind == JsonValueKind.Object)
        {
            var branch = success == true ? choice.GetProperty("on_success") : choice.GetProperty("on_failure");
            nextScene = branch.GetProperty("next_scene").GetString()!;
            ApplyEffects(state, branch);
        }
        else
        {
            nextScene = choice.GetProperty("next_scene").GetString()!;
            if (choice.TryGetProperty("effects", out var effects))
                ApplyEffects(state, effects);
        }

        var narrative = ChoiceNarrative(choice, success);
        if (nextScene == fromScene && !IsNavigationChoice(choice, fromScene))
            MarkResolved(state, fromScene, choiceId);

        EnterScene(caseDef, state, nextScene);
        state.StepLog.Add(new CaseStepLogEntry
        {
            ChoiceId = choiceId,
            FromScene = fromScene,
            NextScene = nextScene,
            Success = success,
            Roll = test?.Roll,
            Target = test?.Target,
            AssistBonus = test?.AssistBonus ?? 0,
            PendingEncounter = CloneEncounter(state.PendingEncounter),
            Completed = state.Completed,
            EndingId = state.EndingId,
            Rerolled = sparksSpent > 0,
        });
        return new CaseChoiceResult
        {
            ChoiceId = choiceId,
            FromScene = fromScene,
            NextScene = nextScene,
            Success = success,
            Test = test,
            Narrative = narrative,
            State = state,
            SparksSpent = sparksSpent,
        };
    }

    public static CaseChoiceResult DeclineReroll(JsonElement caseDef, CaseRunState state)
    {
        var pending = state.PendingReroll;
        Require(pending is not null, "no_pending_reroll", "no failed test is waiting for a reroll");
        var choiceId = pending!.ChoiceId;
        var fromScene = pending.SceneId;
        Require(state.CurrentSceneId == fromScene, "choice_unavailable",
            $"pending reroll '{choiceId}' is not in scene '{state.CurrentSceneId}'");
        var choice = FindChoice(caseDef, state, choiceId);
        var test = pending.Test;
        state.PendingReroll = null;
        return CommitChoice(caseDef, state, choice, choiceId, fromScene, false, test);
    }

    public static CaseChoiceResult RerollChoice(JsonElement caseDef, CaseRunState state, int? roll = null, int? target = null,
        int qualifiedAssistants = 0, int lanternSparks = 0)
    {
        var pending = state.PendingReroll;
        Require(pending is not null, "no_pending_reroll", "no failed test is waiting for a reroll");
        Require(lanternSparks >= 1, "no_lantern_sparks", "a Lantern-Spark reroll needs at least 1 Spark");
        var choiceId = pending!.ChoiceId;
        var fromScene = pending.SceneId;
        Require(!state.RerolledChoices.Contains(choiceId), "reroll_spent",
            $"choice '{choiceId}' already spent a Lantern-Spark reroll");
        Require(state.CurrentSceneId == fromScene, "choice_unavailable",
            $"pending reroll '{choiceId}' is not in scene '{state.CurrentSceneId}'");
        var choice = FindChoice(caseDef, state, choiceId);
        var test = ResolveSkillTest(choice, choiceId, roll, target ?? pending.LeadTarget, qualifiedAssistants);
        state.PendingReroll = null;
        if (!state.RerolledChoices.Contains(choiceId))
            state.RerolledChoices.Add(choiceId);
        return CommitChoice(caseDef, state, choice, choiceId, fromScene, test.Success, test, sparksSpent: 1);
    }

    public static CaseChoiceResult ApplyChoice(JsonElement caseDef, CaseRunState state, string choiceId,
        int? roll = null, int? target = null, int qualifiedAssistants = 0, int lanternSparks = 0)
    {
        Require(!state.Completed, "case_completed", "case is already completed");
        if (state.PendingReroll is { } pending)
        {
            Require(choiceId != pending.ChoiceId, "choice_unavailable",
                $"choice '{choiceId}' is waiting for a Lantern-Spark reroll");
            DeclineReroll(caseDef, state);
            Require(!state.Completed, "case_completed", "case is already completed");
        }

        var choice = FindChoice(caseDef, state, choiceId);
        var available = GetAvailableChoices(caseDef, state).Select(entry => entry.GetProperty("id").GetString()).ToHashSet();
        Require(available.Contains(choiceId), "choice_unavailable",
            $"choice '{choiceId}' is not available in scene '{state.CurrentSceneId}'");

        var fromScene = state.CurrentSceneId;
        if (choice.TryGetProperty("skill_check", out var skill) && skill.ValueKind == JsonValueKind.Object)
        {
            var test = ResolveSkillTest(choice, choiceId, roll, target, qualifiedAssistants);
            var canReroll = !test.Success && lanternSparks >= 1 && !state.RerolledChoices.Contains(choiceId);
            if (canReroll)
            {
                state.PendingReroll = new CasePendingReroll
                {
                    SceneId = fromScene,
                    ChoiceId = choiceId,
                    Label = choice.GetProperty("label").GetString() ?? choiceId,
                    Roll = test.Roll,
                    Target = test.Target,
                    LeadTarget = test.LeadTarget,
                    QualifiedAssistants = Math.Max(0, qualifiedAssistants),
                    Test = CloneTest(test),
                };
                return new CaseChoiceResult
                {
                    ChoiceId = choiceId,
                    FromScene = fromScene,
                    NextScene = fromScene,
                    Success = false,
                    Test = test,
                    Narrative = ChoiceNarrative(choice, false),
                    State = state,
                    PendingReroll = true,
                };
            }
            return CommitChoice(caseDef, state, choice, choiceId, fromScene, test.Success, test);
        }

        return CommitChoice(caseDef, state, choice, choiceId, fromScene, null, null);
    }

    public static Dictionary<string, object?> ExportCaseProgress(CaseRunState state)
    {
        return new Dictionary<string, object?>
        {
            ["case_id"] = state.CaseId,
            ["current_scene_id"] = state.CurrentSceneId,
            ["visited_scenes"] = state.VisitedScenes.ToList(),
            ["flags"] = state.Flags.ToList(),
            ["clues_found"] = state.CluesFound.ToList(),
            ["discretion"] = state.Discretion,
            ["heat"] = state.Heat,
            ["seals"] = state.Seals,
            ["sway_delta"] = state.SwayDelta,
            ["corruption_delta"] = state.CorruptionDelta,
            ["fracture_delta"] = state.FractureDelta,
            ["pending_encounter"] = EncounterDict(state.PendingEncounter),
            ["completed"] = state.Completed,
            ["ending_id"] = state.EndingId,
            ["debrief"] = DebriefDict(state.Debrief),
            ["step_log"] = state.StepLog.Select(StepDict).ToList(),
            ["resolved_choices"] = state.ResolvedChoices.ToDictionary(
                pair => pair.Key, pair => (object?)pair.Value.ToList(), StringComparer.Ordinal),
            ["pending_reroll"] = PendingDict(state.PendingReroll),
            ["rerolled_choices"] = state.RerolledChoices.ToList(),
            ["resolved_encounters"] = state.ResolvedEncounters.ToList(),
            ["resolved_conflicts"] = state.ResolvedConflicts.ToList(),
        };
    }

    static Dictionary<string, object?>? EncounterDict(CaseEncounter? encounter)
    {
        if (encounter is null) return null;
        var dict = new Dictionary<string, object?>
        {
            ["encounter_id"] = encounter.EncounterId,
            ["adversary_ids"] = encounter.AdversaryIds.ToList(),
            ["difficulty"] = encounter.Difficulty,
            ["conflict_id"] = string.IsNullOrEmpty(encounter.ConflictId) ? encounter.EncounterId : encounter.ConflictId,
        };
        if (!string.IsNullOrEmpty(encounter.MapId))
            dict["map_id"] = encounter.MapId;
        return dict;
    }

    static Dictionary<string, object?>? DebriefDict(CaseDebrief? debrief) =>
        debrief is null ? null : new Dictionary<string, object?>
        {
            ["xp_reward"] = debrief.XpReward,
            ["sway_reward"] = debrief.SwayReward,
            ["ending_tier"] = debrief.EndingTier,
            ["summary"] = debrief.Summary,
        };

    static Dictionary<string, object?> StepDict(CaseStepLogEntry entry) => new()
    {
        ["choice_id"] = entry.ChoiceId,
        ["from_scene"] = entry.FromScene,
        ["next_scene"] = entry.NextScene,
        ["success"] = entry.Success,
        ["roll"] = entry.Roll,
        ["target"] = entry.Target,
        ["assist_bonus"] = entry.AssistBonus,
        ["pending_encounter"] = EncounterDict(entry.PendingEncounter),
        ["completed"] = entry.Completed,
        ["ending_id"] = entry.EndingId,
        ["rerolled"] = entry.Rerolled,
    };

    static Dictionary<string, object?>? TestDict(CaseTestResult? test) =>
        test is null ? null : new Dictionary<string, object?>
        {
            ["roll"] = test.Roll,
            ["target"] = test.Target,
            ["success"] = test.Success,
            ["critical_success"] = test.CriticalSuccess,
            ["critical_failure"] = test.CriticalFailure,
            ["degrees_of_success"] = test.DegreesOfSuccess,
            ["degrees_of_failure"] = test.DegreesOfFailure,
            ["lead_target"] = test.LeadTarget,
            ["modifier"] = test.Modifier,
            ["assist_bonus"] = test.AssistBonus,
            ["assistants_counted"] = test.AssistantsCounted,
        };

    static Dictionary<string, object?>? PendingDict(CasePendingReroll? pending) =>
        pending is null ? null : new Dictionary<string, object?>
        {
            ["scene_id"] = pending.SceneId,
            ["choice_id"] = pending.ChoiceId,
            ["label"] = pending.Label,
            ["roll"] = pending.Roll,
            ["target"] = pending.Target,
            ["lead_target"] = pending.LeadTarget,
            ["qualified_assistants"] = pending.QualifiedAssistants,
            ["test"] = TestDict(pending.Test),
        };

    static CaseTestResult? ReadTest(JsonElement data)
    {
        if (data.ValueKind != JsonValueKind.Object)
            return null;
        return new CaseTestResult
        {
            Roll = data.TryGetProperty("roll", out var roll) && roll.ValueKind == JsonValueKind.Number ? roll.GetInt32() : 0,
            Target = data.TryGetProperty("target", out var target) && target.ValueKind == JsonValueKind.Number ? target.GetInt32() : 0,
            Success = data.TryGetProperty("success", out var success) && success.ValueKind == JsonValueKind.True,
            CriticalSuccess = data.TryGetProperty("critical_success", out var cs) && cs.ValueKind == JsonValueKind.True,
            CriticalFailure = data.TryGetProperty("critical_failure", out var cf) && cf.ValueKind == JsonValueKind.True,
            DegreesOfSuccess = data.TryGetProperty("degrees_of_success", out var dos) && dos.ValueKind == JsonValueKind.Number ? dos.GetInt32() : 0,
            DegreesOfFailure = data.TryGetProperty("degrees_of_failure", out var dof) && dof.ValueKind == JsonValueKind.Number ? dof.GetInt32() : 0,
            LeadTarget = data.TryGetProperty("lead_target", out var lead) && lead.ValueKind == JsonValueKind.Number ? lead.GetInt32() : 0,
            Modifier = data.TryGetProperty("modifier", out var modifier) && modifier.ValueKind == JsonValueKind.Number ? modifier.GetInt32() : 0,
            AssistBonus = data.TryGetProperty("assist_bonus", out var bonus) && bonus.ValueKind == JsonValueKind.Number ? bonus.GetInt32() : 0,
            AssistantsCounted = data.TryGetProperty("assistants_counted", out var counted) && counted.ValueKind == JsonValueKind.Number ? counted.GetInt32() : 0,
        };
    }

    public static string ExportCaseProgressJson(CaseRunState state) =>
        JsonSerializer.Serialize(ExportCaseProgress(state));

    public static CaseRunState ImportCaseProgress(JsonElement data)
    {
        Require(data.ValueKind == JsonValueKind.Object, "invalid_progress", "progress payload must be an object");
        var caseId = AsStr(data.TryGetProperty("case_id", out var cid) ? cid : default, "invalid_progress", "progress needs case_id");
        var sceneId = SaveLoad.NormalizeLegacyId(AsStr(data.TryGetProperty("current_scene_id", out var sid) ? sid : default, "invalid_progress", "progress needs current_scene_id"));
        var discretion = Clamp(data.TryGetProperty("discretion", out var sub) ? AsInt(sub, "invalid_progress", "discretion must be an integer") : DiscretionDefault,
            DiscretionMin, DiscretionMax);
        var seals = Math.Max(SealsMin, data.TryGetProperty("seals", out var sealsEl) ? AsInt(sealsEl, "invalid_progress", "seals must be an integer") : 0);
        CaseEncounter? pending = null;
        if (data.TryGetProperty("pending_encounter", out var pendingEl) && pendingEl.ValueKind == JsonValueKind.Object)
        {
            pending = new CaseEncounter
            {
                EncounterId = SaveLoad.NormalizeLegacyId(pendingEl.GetProperty("encounter_id").GetString()!),
                AdversaryIds = AsStrList(pendingEl, "adversary_ids", "invalid_progress", "adversary_ids"),
                Difficulty = pendingEl.TryGetProperty("difficulty", out var diff) ? diff.GetString() ?? "standard" : "standard",
                ConflictId = SaveLoad.NormalizeLegacyId(pendingEl.TryGetProperty("conflict_id", out var conflict) && conflict.ValueKind == JsonValueKind.String
                    ? conflict.GetString() ?? "" : pendingEl.GetProperty("encounter_id").GetString() ?? ""),
                MapId = pendingEl.TryGetProperty("map_id", out var pendingMap) && pendingMap.ValueKind == JsonValueKind.String
                    ? pendingMap.GetString() ?? "" : "",
            };
        }
        CaseDebrief? debrief = null;
        if (data.TryGetProperty("debrief", out var debriefEl) && debriefEl.ValueKind == JsonValueKind.Object)
        {
            debrief = new CaseDebrief
            {
                XpReward = debriefEl.GetProperty("xp_reward").GetInt32(),
                SwayReward = debriefEl.GetProperty("sway_reward").GetInt32(),
                EndingTier = debriefEl.GetProperty("ending_tier").GetString()!,
                Summary = debriefEl.GetProperty("summary").GetString()!,
            };
        }
        var stepLog = new List<CaseStepLogEntry>();
        if (data.TryGetProperty("step_log", out var logEl) && logEl.ValueKind == JsonValueKind.Array)
        {
            foreach (var entry in logEl.EnumerateArray())
            {
                CaseEncounter? stepEncounter = null;
                if (entry.TryGetProperty("pending_encounter", out var pe) && pe.ValueKind == JsonValueKind.Object)
                {
                    stepEncounter = new CaseEncounter
                    {
                        EncounterId = SaveLoad.NormalizeLegacyId(pe.GetProperty("encounter_id").GetString()!),
                        AdversaryIds = AsStrList(pe, "adversary_ids", "invalid_progress", "adversary_ids"),
                        Difficulty = pe.TryGetProperty("difficulty", out var d) ? d.GetString() ?? "standard" : "standard",
                        ConflictId = SaveLoad.NormalizeLegacyId(pe.TryGetProperty("conflict_id", out var stepConflict) && stepConflict.ValueKind == JsonValueKind.String
                            ? stepConflict.GetString() ?? "" : pe.GetProperty("encounter_id").GetString() ?? ""),
                        MapId = pe.TryGetProperty("map_id", out var stepMap) && stepMap.ValueKind == JsonValueKind.String
                            ? stepMap.GetString() ?? "" : "",
                    };
                }
                stepLog.Add(new CaseStepLogEntry
                {
                    ChoiceId = SaveLoad.NormalizeLegacyId(entry.GetProperty("choice_id").GetString()!),
                    FromScene = SaveLoad.NormalizeLegacyId(entry.GetProperty("from_scene").GetString()!),
                    NextScene = SaveLoad.NormalizeLegacyId(entry.GetProperty("next_scene").GetString()!),
                    Success = entry.TryGetProperty("success", out var success) && success.ValueKind is JsonValueKind.True or JsonValueKind.False
                        ? success.GetBoolean() : null,
                    Roll = entry.TryGetProperty("roll", out var roll) && roll.ValueKind == JsonValueKind.Number ? roll.GetInt32() : null,
                    Target = entry.TryGetProperty("target", out var target) && target.ValueKind == JsonValueKind.Number ? target.GetInt32() : null,
                    AssistBonus = entry.TryGetProperty("assist_bonus", out var bonus) && bonus.ValueKind == JsonValueKind.Number ? bonus.GetInt32() : 0,
                    PendingEncounter = stepEncounter,
                    Completed = entry.TryGetProperty("completed", out var completed) && completed.ValueKind == JsonValueKind.True,
                    EndingId = entry.TryGetProperty("ending_id", out var endingId) && endingId.ValueKind == JsonValueKind.String
                        ? SaveLoad.NormalizeLegacyId(endingId.GetString() ?? "") : null,
                    Rerolled = entry.TryGetProperty("rerolled", out var rerolled) && rerolled.ValueKind == JsonValueKind.True,
                });
            }
        }
        var resolved = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        if (data.TryGetProperty("resolved_choices", out var resolvedEl) && resolvedEl.ValueKind == JsonValueKind.Object)
        {
            foreach (var pair in resolvedEl.EnumerateObject())
            {
                if (pair.Value.ValueKind != JsonValueKind.Array) continue;
                resolved[SaveLoad.NormalizeLegacyId(pair.Name)] = pair.Value.EnumerateArray()
                    .Select(item => SaveLoad.NormalizeLegacyId(item.GetString() ?? ""))
                    .Where(id => id.Length > 0).ToList();
            }
        }
        CasePendingReroll? pendingReroll = null;
        if (data.TryGetProperty("pending_reroll", out var pendingRerollEl) && pendingRerollEl.ValueKind == JsonValueKind.Object)
        {
            pendingReroll = new CasePendingReroll
            {
                SceneId = SaveLoad.NormalizeLegacyId(pendingRerollEl.TryGetProperty("scene_id", out var ps) ? ps.GetString() ?? "" : ""),
                ChoiceId = SaveLoad.NormalizeLegacyId(pendingRerollEl.TryGetProperty("choice_id", out var pc) ? pc.GetString() ?? "" : ""),
                Label = pendingRerollEl.TryGetProperty("label", out var pl) ? pl.GetString() ?? "" : "",
                Roll = pendingRerollEl.TryGetProperty("roll", out var pr) && pr.ValueKind == JsonValueKind.Number ? pr.GetInt32() : 0,
                Target = pendingRerollEl.TryGetProperty("target", out var pt) && pt.ValueKind == JsonValueKind.Number ? pt.GetInt32() : 0,
                LeadTarget = pendingRerollEl.TryGetProperty("lead_target", out var plt) && plt.ValueKind == JsonValueKind.Number ? plt.GetInt32() : 0,
                QualifiedAssistants = pendingRerollEl.TryGetProperty("qualified_assistants", out var pa) && pa.ValueKind == JsonValueKind.Number ? pa.GetInt32() : 0,
                Test = pendingRerollEl.TryGetProperty("test", out var ptest) ? ReadTest(ptest) : null,
            };
        }
        return new CaseRunState
        {
            CaseId = caseId,
            CurrentSceneId = sceneId,
            VisitedScenes = SaveLoad.NormalizeLegacyIds(ReadStringArray(data, "visited_scenes")),
            Flags = SaveLoad.NormalizeLegacyIds(ReadStringArray(data, "flags")),
            CluesFound = ReadStringArray(data, "clues_found"),
            Discretion = discretion,
            Heat = data.TryGetProperty("heat", out var heatEl) ? Math.Max(0, AsInt(heatEl, "invalid_progress", "heat must be an integer")) : 0,
            Seals = seals,
            SwayDelta = data.TryGetProperty("sway_delta", out var inf) ? inf.GetInt32() : 0,
            CorruptionDelta = data.TryGetProperty("corruption_delta", out var corr) ? corr.GetInt32() : 0,
            FractureDelta = data.TryGetProperty("fracture_delta", out var ins) ? ins.GetInt32() : 0,
            PendingEncounter = pending,
            Completed = data.TryGetProperty("completed", out var done) && done.ValueKind == JsonValueKind.True,
            EndingId = data.TryGetProperty("ending_id", out var eid) && eid.ValueKind == JsonValueKind.String ? SaveLoad.NormalizeLegacyId(eid.GetString() ?? "") : null,
            Debrief = debrief,
            StepLog = stepLog,
            ResolvedChoices = resolved,
            PendingReroll = pendingReroll,
            RerolledChoices = SaveLoad.NormalizeLegacyIds(ReadStringArray(data, "rerolled_choices")),
            ResolvedEncounters = SaveLoad.NormalizeLegacyIds(ReadStringArray(data, "resolved_encounters")),
            ResolvedConflicts = SaveLoad.NormalizeLegacyIds(ReadStringArray(data, "resolved_conflicts")),
        };
    }

    public static CaseRunState ImportCaseProgressJson(string json)
    {
        using var doc = JsonDocument.Parse(json);
        return ImportCaseProgress(doc.RootElement.Clone());
    }

    static List<string> ReadStringArray(JsonElement data, string key)
    {
        if (!data.TryGetProperty(key, out var value) || value.ValueKind != JsonValueKind.Array)
            return [];
        return value.EnumerateArray().Select(item => item.GetString()!).ToList();
    }
}

using System.Text.Json;

namespace VesperInquest.Core;

public sealed class CampaignException : InvalidOperationException
{
    public string Code { get; }
    public CampaignException(string code, string message) : base(message) => Code = code;
}

public sealed class CampaignCatalog
{
    public JsonElement Root { get; }
    public Dictionary<string, JsonElement> Cases { get; }
    public string DataDir { get; }
    public CampaignCatalog(JsonElement root, Dictionary<string, JsonElement> cases, string? dataDir = null)
    {
        Root = root;
        Cases = cases;
        DataDir = string.IsNullOrWhiteSpace(dataDir) ? Campaign.DefaultDataDir() : dataDir;
    }
}

public sealed class CampaignRunState
{
    public string CampaignId { get; set; } = "";
    public int ChapterIndex { get; set; }
    public string Phase { get; set; } = "case";
    public string? CurrentCaseId { get; set; }
    public CaseRunState? CaseState { get; set; }
    public List<Dictionary<string, object?>> CompletedEndings { get; set; } = [];
    public List<string> CampaignFlags { get; set; } = [];
    public Dictionary<string, int> FactionStandingDeltas { get; set; } = [];
    public CampaignHubState Hub { get; set; } = new();
    public int CorruptionTotal { get; set; }
    public int FractureTotal { get; set; }
    public int Seals { get; set; }
    public Dictionary<string, object?>? Epilogue { get; set; }
    public bool Completed { get; set; }
    public List<Dictionary<string, object?>> StepLog { get; set; } = [];
}

/// <summary>Three-case campaign arc runner. Ported from prototype/campaign.py.
/// Loads campaign JSON on its own. Case graphs stay in CaseEngine; hubs stay in Downtime.</summary>
public static class Campaign
{
    static readonly string[] ChapterTypes = ["case", "downtime", "epilogue"];
    static readonly string[] Phases = ["case", "downtime", "epilogue", "complete"];
    static readonly string[] ExpectedChapterTypes = ["case", "downtime", "case", "downtime", "case", "epilogue"];
    static readonly string[] FactionIds =
    [
        "lanternate_curia", "dock_guilds", "cinder_parishes", "ash_brokers", "hollow_watchers",
    ];
    public const int DiscretionMin = 0;
    public const int DiscretionMax = 100;
    public const int SwayMin = 0;
    public const int SwayMax = 100;
    public const int HeatMin = 0;
    public const int HeatMax = 20;
    public const int MeterMin = 0;
    public const int MeterMax = 100;
    public const int SealsMin = 0;

    public static string DefaultDataDir() => CaseEngine.DefaultDataDir();

    static void Require(bool condition, string code, string message)
    {
        if (!condition) throw new CampaignException(code, message);
    }

    static int AsInt(JsonElement value, string code, string message)
    {
        Require(value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out _), code, message);
        return value.GetInt32();
    }

    static string AsStr(JsonElement value, string code, string message)
    {
        Require(value.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(value.GetString()), code, message);
        return value.GetString()!;
    }

    static List<string> AsStrList(JsonElement parent, string key, string code, string message)
    {
        if (!parent.TryGetProperty(key, out var value) || value.ValueKind == JsonValueKind.Null)
            return [];
        Require(value.ValueKind == JsonValueKind.Array, code, message);
        var outList = new List<string>();
        foreach (var item in value.EnumerateArray())
        {
            Require(item.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(item.GetString()), code, message);
            outList.Add(item.GetString()!);
        }
        return outList;
    }

    static int Clamp(int value, int lo, int hi) => Math.Max(lo, Math.Min(hi, value));

    static void AddUnique(List<string> items, IEnumerable<string>? values)
    {
        foreach (var value in values ?? [])
            if (!items.Contains(value)) items.Add(value);
    }

    static List<string> EndingIds(JsonElement caseDef)
    {
        var endings = new List<string>();
        foreach (var scene in caseDef.GetProperty("scenes").EnumerateObject())
            if (scene.Value.TryGetProperty("ending", out var ending) && ending.ValueKind == JsonValueKind.True)
                endings.Add(scene.Name);
        return endings;
    }

    static string CasePath(string dataDir, string casePath) =>
        Path.IsPathRooted(casePath) ? casePath : Path.Combine(dataDir, casePath);

    static void ValidateModifiers(JsonElement modifiers, HashSet<string> caseIds, string path)
    {
        Require(modifiers.ValueKind == JsonValueKind.Object, "invalid_modifiers", $"{path} must be an object");
        foreach (var next in modifiers.EnumerateObject())
        {
            Require(caseIds.Contains(next.Name), "invalid_modifiers", $"{path} names unknown case '{next.Name}'");
            Require(next.Value.ValueKind == JsonValueKind.Object, "invalid_modifiers", $"{path}.{next.Name} must be an object");
            AsStrList(next.Value, "bonus_clues", "invalid_modifiers", $"{path}.{next.Name}.bonus_clues must be a string list");
            AsStrList(next.Value, "add_flags", "invalid_modifiers", $"{path}.{next.Name}.add_flags must be a string list");
            if (next.Value.TryGetProperty("discretion_shift", out var shift))
                AsInt(shift, "invalid_modifiers", $"{path}.{next.Name}.discretion_shift must be an integer");
            if (next.Value.TryGetProperty("sway_stipend", out var stipendEl))
            {
                var stipend = AsInt(stipendEl, "invalid_modifiers", $"{path}.{next.Name}.sway_stipend must be an integer");
                Require(stipend >= 0, "invalid_modifiers", $"{path}.{next.Name}.sway_stipend must be >= 0");
            }
        }
    }

    static void ValidateRequires(JsonElement requires, Dictionary<string, List<string>> caseEndings, string path)
    {
        Require(requires.ValueKind == JsonValueKind.Object, "invalid_epilogue", $"{path} must be an object");
        if (requires.TryGetProperty("endings", out var endings))
        {
            Require(endings.ValueKind == JsonValueKind.Object, "invalid_epilogue", $"{path}.endings must be an object");
            foreach (var pair in endings.EnumerateObject())
            {
                Require(caseEndings.ContainsKey(pair.Name), "invalid_epilogue", $"{path} names unknown case '{pair.Name}'");
                var endingId = AsStr(pair.Value, "invalid_epilogue", $"{path} ending must be a string");
                Require(caseEndings[pair.Name].Contains(endingId), "invalid_epilogue", $"{path} names unknown ending '{endingId}'");
            }
        }
        if (requires.TryGetProperty("forbid_endings", out var forbid))
        {
            Require(forbid.ValueKind == JsonValueKind.Object, "invalid_epilogue", $"{path}.forbid_endings must be an object");
            foreach (var pair in forbid.EnumerateObject())
            {
                Require(caseEndings.ContainsKey(pair.Name), "invalid_epilogue", $"{path} names unknown case '{pair.Name}'");
                var endingId = AsStr(pair.Value, "invalid_epilogue", $"{path} ending must be a string");
                Require(caseEndings[pair.Name].Contains(endingId), "invalid_epilogue", $"{path} names unknown ending '{endingId}'");
            }
        }
        if (requires.TryGetProperty("min_standing", out var standing))
        {
            Require(standing.ValueKind == JsonValueKind.Object, "invalid_epilogue", $"{path}.min_standing must be an object");
            foreach (var pair in standing.EnumerateObject())
            {
                Require(FactionIds.Contains(pair.Name), "invalid_epilogue", $"{path} names unknown faction '{pair.Name}'");
                AsInt(pair.Value, "invalid_epilogue", $"{path}.min_standing.{pair.Name} must be an integer");
            }
        }
        foreach (var key in new[]
                 {
                     "min_discretion", "max_discretion", "min_retinue_corruption", "max_retinue_corruption",
                     "min_retinue_fracture", "max_retinue_fracture",
                 })
        {
            if (requires.TryGetProperty(key, out var value))
                AsInt(value, "invalid_epilogue", $"{path}.{key} must be an integer");
        }
    }

    public static CampaignCatalog ValidateCampaign(JsonElement payload, string? dataDir = null, BestiaryCatalog? bestiary = null)
    {
        Require(payload.ValueKind == JsonValueKind.Object, "invalid_payload", "campaign file must be an object");
        AsStr(payload.TryGetProperty("id", out var idEl) ? idEl : default, "missing_id", "campaign needs an id");
        AsStr(payload.TryGetProperty("title", out var titleEl) ? titleEl : default, "missing_title", "campaign needs a title");
        Require(payload.TryGetProperty("chapters", out var chapters) && chapters.ValueKind == JsonValueKind.Array && chapters.GetArrayLength() > 0,
            "invalid_chapters", "chapters must be a non-empty list");
        Require(chapters.GetArrayLength() == ExpectedChapterTypes.Length, "invalid_chapters",
            "campaign must chain case, downtime, case, downtime, case, epilogue");
        var root = dataDir ?? DefaultDataDir();
        var catalog = bestiary ?? Bestiary.LoadBestiary(Path.Combine(root, "bestiary.json"));
        var seenChapters = new HashSet<string>();
        var caseIds = new List<string>();
        var caseEndings = new Dictionary<string, List<string>>();
        var loaded = new Dictionary<string, JsonElement>();
        var index = 0;
        foreach (var chapter in chapters.EnumerateArray())
        {
            Require(chapter.ValueKind == JsonValueKind.Object, "invalid_chapter", $"chapter {index} must be an object");
            var chapterId = AsStr(chapter.TryGetProperty("id", out var cid) ? cid : default, "missing_chapter_id", $"chapter {index} needs an id");
            Require(seenChapters.Add(chapterId), "duplicate_chapter", $"duplicate chapter id '{chapterId}'");
            var chapterType = AsStr(chapter.TryGetProperty("type", out var typeEl) ? typeEl : default, "missing_chapter_type", $"chapter '{chapterId}' needs a type");
            Require(ChapterTypes.Contains(chapterType), "invalid_chapter_type", $"chapter '{chapterId}' type must be one of case, downtime, epilogue");
            Require(chapterType == ExpectedChapterTypes[index], "invalid_chapter_order", $"chapter {index} must be {ExpectedChapterTypes[index]}");
            if (chapterType == "case")
            {
                var caseId = AsStr(chapter.TryGetProperty("case_id", out var caseIdEl) ? caseIdEl : default, "missing_case_id", $"chapter '{chapterId}' needs case_id");
                var casePath = AsStr(chapter.TryGetProperty("case_path", out var casePathEl) ? casePathEl : default, "missing_case_path", $"chapter '{chapterId}' needs case_path");
                var target = CasePath(root, casePath);
                Require(File.Exists(target), "missing_case_file", $"case file '{casePath}' does not exist");
                var caseDef = CaseEngine.LoadCase(target);
                Require(caseDef.GetProperty("id").GetString() == caseId, "case_id_mismatch",
                    $"chapter '{chapterId}' case_id '{caseId}' does not match file id '{caseDef.GetProperty("id").GetString()}'");
                CaseEngine.ValidateCaseAgainstBestiary(caseDef, catalog);
                var endings = EndingIds(caseDef);
                Require(endings.Count >= 3, "invalid_case_endings", $"case '{caseId}' needs at least three endings");
                Require(caseDef.GetProperty("scenes").EnumerateObject().Count() >= 9, "invalid_case_scenes", $"case '{caseId}' needs at least nine scenes");
                caseIds.Add(caseId);
                caseEndings[caseId] = endings;
                loaded[caseId] = caseDef;
            }
            index++;
        }
        Require(caseIds.Count == caseIds.Distinct().Count(), "duplicate_case", "campaign case ids must be unique");

        Require(payload.TryGetProperty("ending_outcomes", out var outcomes) && outcomes.ValueKind == JsonValueKind.Object,
            "invalid_outcomes", "ending_outcomes must be an object");
        var caseIdSet = caseIds.ToHashSet();
        foreach (var caseId in caseIds)
        {
            Require(outcomes.TryGetProperty(caseId, out var caseOutcomes) && caseOutcomes.ValueKind == JsonValueKind.Object,
                "missing_outcomes", $"ending_outcomes needs case '{caseId}'");
            foreach (var endingId in caseEndings[caseId])
            {
                Require(caseOutcomes.TryGetProperty(endingId, out var blob) && blob.ValueKind == JsonValueKind.Object,
                    "missing_ending_outcome", $"ending_outcomes.{caseId} needs ending '{endingId}'");
                AsStrList(blob, "flags", "invalid_outcomes", $"ending_outcomes.{caseId}.{endingId}.flags must be a string list");
                if (blob.TryGetProperty("heat_delta", out var heat))
                    AsInt(heat, "invalid_outcomes", $"ending_outcomes.{caseId}.{endingId}.heat_delta must be an integer");
                if (blob.TryGetProperty("faction_deltas", out var deltas))
                {
                    Require(deltas.ValueKind == JsonValueKind.Object, "invalid_outcomes",
                        $"ending_outcomes.{caseId}.{endingId}.faction_deltas must be an object");
                    foreach (var pair in deltas.EnumerateObject())
                    {
                        Require(FactionIds.Contains(pair.Name), "invalid_outcomes",
                            $"ending_outcomes.{caseId}.{endingId} names unknown faction '{pair.Name}'");
                        AsInt(pair.Value, "invalid_outcomes", $"ending_outcomes.{caseId}.{endingId}.{pair.Name} must be an integer");
                    }
                }
                if (blob.TryGetProperty("next_case_modifiers", out var modifiers) && modifiers.ValueKind != JsonValueKind.Null)
                    ValidateModifiers(modifiers, caseIdSet, $"ending_outcomes.{caseId}.{endingId}.next_case_modifiers");
            }
        }

        Require(payload.TryGetProperty("epilogue_tiers", out var tiers) && tiers.ValueKind == JsonValueKind.Array && tiers.GetArrayLength() >= 4,
            "invalid_epilogue", "epilogue_tiers needs at least four outcomes");
        var seenTiers = new HashSet<string>();
        var fallbacks = 0;
        var titles = new HashSet<string>();
        var tierIndex = 0;
        foreach (var tier in tiers.EnumerateArray())
        {
            Require(tier.ValueKind == JsonValueKind.Object, "invalid_epilogue", $"epilogue tier {tierIndex} must be an object");
            var tierId = AsStr(tier.TryGetProperty("id", out var tid) ? tid : default, "invalid_epilogue", $"epilogue tier {tierIndex} needs an id");
            Require(seenTiers.Add(tierId), "duplicate_epilogue", $"duplicate epilogue tier '{tierId}'");
            AsInt(tier.TryGetProperty("priority", out var pri) ? pri : default, "invalid_epilogue", $"epilogue '{tierId}' needs an integer priority");
            titles.Add(AsStr(tier.TryGetProperty("title", out var title) ? title : default, "invalid_epilogue", $"epilogue '{tierId}' needs a title"));
            AsStr(tier.TryGetProperty("summary", out var summary) ? summary : default, "invalid_epilogue", $"epilogue '{tierId}' needs a summary");
            if (tier.TryGetProperty("fallback", out var fallback) && fallback.ValueKind == JsonValueKind.True)
                fallbacks++;
            var requires = tier.TryGetProperty("requires", out var req) ? req : JsonDocument.Parse("{}").RootElement.Clone();
            ValidateRequires(requires, caseEndings, $"epilogue '{tierId}'.requires");
            tierIndex++;
        }
        Require(fallbacks == 1, "invalid_epilogue", "epilogue_tiers needs exactly one fallback");
        Require(titles.Count >= 4, "invalid_epilogue", "epilogue_tiers needs at least four distinct titles");
        return new CampaignCatalog(payload.Clone(), loaded, root);
    }

    public static CampaignCatalog LoadCampaign(string? path = null, string? dataDir = null, BestiaryCatalog? bestiary = null)
    {
        var root = dataDir ?? DefaultDataDir();
        var target = path ?? Path.Combine(root, "campaigns", "emberreach_arc.json");
        using var doc = JsonDocument.Parse(File.ReadAllText(target));
        return ValidateCampaign(doc.RootElement.Clone(), root, bestiary);
    }

    public static JsonElement CurrentChapter(CampaignCatalog campaign, CampaignRunState state)
    {
        var chapters = campaign.Root.GetProperty("chapters");
        Require(state.ChapterIndex >= 0 && state.ChapterIndex < chapters.GetArrayLength(), "invalid_chapter", "chapter index is out of range");
        return chapters[state.ChapterIndex];
    }

    static JsonElement EntryModifiers(CampaignCatalog campaign, CampaignRunState state, string nextCaseId)
    {
        if (state.CompletedEndings.Count == 0)
            return JsonDocument.Parse("{}").RootElement.Clone();
        var previous = state.CompletedEndings[^1];
        var caseId = Convert.ToString(previous["case_id"]) ?? "";
        var endingId = Convert.ToString(previous["ending_id"]) ?? "";
        var outcome = campaign.Root.GetProperty("ending_outcomes").GetProperty(caseId).GetProperty(endingId);
        if (!outcome.TryGetProperty("next_case_modifiers", out var modifiers) || modifiers.ValueKind != JsonValueKind.Object)
            return JsonDocument.Parse("{}").RootElement.Clone();
        if (!modifiers.TryGetProperty(nextCaseId, out var blob) || blob.ValueKind != JsonValueKind.Object)
            return JsonDocument.Parse("{}").RootElement.Clone();
        return blob;
    }

    static void ApplySway(CampaignHubState hub, int amount) =>
        hub.Sway = Clamp(hub.Sway + amount, SwayMin, SwayMax);

    static void ApplyHeat(CampaignHubState hub, int amount) =>
        hub.Heat = Clamp(hub.Heat + amount, HeatMin, HeatMax);

    static void AwardCaseXp(CampaignHubState hub, int amount, string? dataDir = null)
    {
        if (amount <= 0) return;
        var data = GameData.LoadFromDirectory(dataDir ?? DefaultDataDir());
        var roster = hub.ListMembers().ToList();
        foreach (var member in roster)
        {
            var snapshot = MemberSnapshot.FromDict(member["snapshot"] as Dictionary<string, object?> ?? []);
            Progression.AwardXp(snapshot, amount, data);
            member["snapshot"] = snapshot.ToDict();
        }
        hub.WriteMembers(roster);
    }

    /// <summary>Apply case Hollow-Taint and Mental Fracture deltas through the
    /// Corruption and Fracture modules so thresholds, Blights, and Disorders fire.</summary>
    public static Dictionary<string, object?> ApplyCaseMeters(CampaignHubState hub, int corruptionDelta, int fractureDelta,
        string? dataDir = null)
    {
        var root = dataDir ?? DefaultDataDir();
        var data = GameData.LoadFromDirectory(root);
        var seed = MeterSeed(hub, "case_meters");
        var rng = new MeterLcg(seed);
        var events = new List<object?>();
        var roster = hub.ListMembers().ToList();
        foreach (var member in roster)
        {
            var snapshot = MemberSnapshot.FromDict(member["snapshot"] as Dictionary<string, object?> ?? []);
            var memberId = SaveLoad.Str(member, "id");
            var name = SaveLoad.Str(member, "name", snapshot.Name);
            Dictionary<string, object?>? corruption = null;
            Dictionary<string, object?>? fracture = null;
            if (corruptionDelta > 0)
                corruption = CorruptionEvent(Corruption.GainCorruption(rng, snapshot, corruptionDelta, data));
            else if (corruptionDelta < 0)
                corruption = Corruption.ReduceCorruption(snapshot, -corruptionDelta);
            if (fractureDelta > 0)
                fracture = FractureEvent(Fracture.GainFracture(rng, snapshot, fractureDelta, data));
            else if (fractureDelta < 0)
                fracture = Fracture.ReduceFracture(snapshot, -fractureDelta);
            member["snapshot"] = snapshot.ToDict();
            events.Add(new Dictionary<string, object?>
            {
                ["member_id"] = memberId,
                ["name"] = name,
                ["corruption"] = snapshot.Corruption,
                ["fracture"] = snapshot.Fracture,
                ["lost_to_hollow"] = snapshot.LostToHollow,
                ["mind_shattered"] = snapshot.MindShattered,
                ["blights"] = snapshot.Blights.Cast<object?>().ToList(),
                ["disorders"] = snapshot.Disorders.Select(d => (object?)new Dictionary<string, object?>(d)).ToList(),
                ["corruption_event"] = corruption,
                ["fracture_event"] = fracture,
                ["summary"] = MeterSummary(name, corruption, fracture),
            });
        }
        hub.WriteMembers(roster);
        return new Dictionary<string, object?>
        {
            ["corruption_delta"] = corruptionDelta,
            ["fracture_delta"] = fractureDelta,
            ["members"] = events,
            ["summary"] = string.Join(" ", events.Select(entry => Convert.ToString(((Dictionary<string, object?>)entry!)["summary"]) ?? "")
                .Where(text => text.Length > 0)),
        };
    }

    static uint MeterSeed(CampaignHubState hub, string tag) =>
        ((uint)hub.Seed) ^ Lcg.Fnv1a32($"{hub.CampaignId}:{hub.Cycle}:{tag}");

    static Dictionary<string, object?> CorruptionEvent(CorruptionResult result) => new()
    {
        ["old"] = result.Old,
        ["new"] = result.New,
        ["gained"] = result.Gained,
        ["thresholds_crossed"] = result.ThresholdsCrossed.Cast<object?>().ToList(),
        ["blights_gained"] = result.BlightsGained.Cast<object?>().ToList(),
        ["lost_to_hollow"] = result.LostToHollow,
        ["tests"] = result.Tests.Select(test => (object?)new Dictionary<string, object?>
        {
            ["threshold"] = test.Threshold,
            ["stage_id"] = test.StageId,
            ["blight_severity"] = test.BlightSeverity,
            ["target"] = test.Target,
            ["roll"] = test.Roll,
            ["success"] = test.Success,
            ["blight_id"] = test.BlightId,
            ["blight_roll"] = test.BlightRoll,
            ["duplicate_resolved"] = test.DuplicateResolved,
        }).ToList(),
    };

    static Dictionary<string, object?> FractureEvent(FractureResult result) => new()
    {
        ["old"] = result.Old,
        ["new"] = result.New,
        ["gained"] = result.Gained,
        ["requested"] = result.Requested,
        ["thresholds_crossed"] = result.ThresholdsCrossed.Cast<object?>().ToList(),
        ["mind_shattered"] = result.MindShattered,
        ["disorders"] = result.Disorders.Select(d => (object?)new Dictionary<string, object?>
        {
            ["id"] = d.Id, ["severity"] = d.Severity,
        }).ToList(),
        ["events"] = result.Events.Select(evt => (object?)new Dictionary<string, object?>
        {
            ["threshold"] = evt.Threshold,
            ["stage_id"] = evt.StageId,
            ["trauma_id"] = evt.Trauma.Id,
            ["trauma_name"] = evt.Trauma.Name,
            ["disorder_id"] = evt.Disorder?.Id,
            ["disorder_severity"] = evt.Disorder?.Severity,
            ["disorder_escalated"] = evt.Disorder?.Escalated ?? false,
        }).ToList(),
    };

    static string MeterSummary(string name, Dictionary<string, object?>? corruption, Dictionary<string, object?>? fracture)
    {
        var bits = new List<string>();
        if (corruption is not null)
        {
            if (corruption.TryGetValue("thresholds_crossed", out var crossed) && crossed is List<object?> thresholds && thresholds.Count > 0)
                bits.Add($"{name} crossed Hollow-Taint {string.Join(", ", thresholds)}");
            if (corruption.TryGetValue("blights_gained", out var gained) && gained is List<object?> blights && blights.Count > 0)
                bits.Add($"{name} gained Blight {string.Join(", ", blights)}");
            if (corruption.TryGetValue("lost_to_hollow", out var lost) && lost is true)
                bits.Add($"{name} is Lost-to-Hollow");
        }
        if (fracture is not null)
        {
            if (fracture.TryGetValue("thresholds_crossed", out var crossed) && crossed is List<object?> thresholds && thresholds.Count > 0)
                bits.Add($"{name} crossed Mental Fracture {string.Join(", ", thresholds)}");
            if (fracture.TryGetValue("events", out var events) && events is List<object?> rows)
            {
                foreach (var row in rows.OfType<Dictionary<string, object?>>())
                {
                    if (row.GetValueOrDefault("trauma_name") is string trauma && trauma.Length > 0)
                        bits.Add($"{name} suffered Trauma {trauma}");
                    if (row.GetValueOrDefault("disorder_id") is string disorder && disorder.Length > 0)
                        bits.Add($"{name} gained Disorder {disorder}");
                }
            }
            if (fracture.TryGetValue("mind_shattered", out var shattered) && shattered is true)
                bits.Add($"{name} is mind-shattered");
        }
        return string.Join(". ", bits);
    }

    sealed class MeterLcg : IRng
    {
        public uint State { get; set; }
        public MeterLcg(uint seed) => State = seed;
        public int RandInt(int minInclusive, int maxInclusive)
        {
            if (maxInclusive < minInclusive)
                throw new CampaignException("invalid_rng", "randint bounds are inverted");
            State = Lcg.LcgNext(State);
            return Lcg.RangeInclusive(State, minInclusive, maxInclusive);
        }
    }

    public static Dictionary<string, object?> CellMeters(CampaignRunState state)
    {
        var corruption = state.CorruptionTotal;
        var fracture = state.FractureTotal;
        var lost = false;
        var shattered = false;
        foreach (var member in state.Hub.ListMembers())
        {
            var snapshot = member["snapshot"] as Dictionary<string, object?> ?? [];
            corruption = Math.Max(corruption, SaveLoad.Int(snapshot, "corruption"));
            fracture = Math.Max(fracture, SaveLoad.Int(snapshot, "fracture"));
            lost = lost || SaveLoad.Bool(snapshot, "lost_to_hollow");
            shattered = shattered || SaveLoad.Bool(snapshot, "mind_shattered");
        }
        return new Dictionary<string, object?>
        {
            ["corruption"] = corruption,
            ["fracture"] = fracture,
            ["lost_to_hollow"] = lost,
            ["mind_shattered"] = shattered,
        };
    }

    public static CaseRunState BeginCurrentCase(CampaignCatalog campaign, CampaignRunState state)
    {
        Require(!state.Completed, "campaign_completed", "campaign is already completed");
        var chapter = CurrentChapter(campaign, state);
        Require(chapter.GetProperty("type").GetString() == "case", "not_case_chapter", "current chapter is not a case");
        if (state.CaseState is not null && !state.CaseState.Completed)
            return state.CaseState;
        var caseId = chapter.GetProperty("case_id").GetString()!;
        var caseDef = campaign.Cases[caseId];
        var modifiers = EntryModifiers(campaign, state, caseId);
        var shift = modifiers.TryGetProperty("discretion_shift", out var shiftEl) ? shiftEl.GetInt32() : 0;
        var discretion = Clamp(state.Hub.Discretion + shift, DiscretionMin, DiscretionMax);
        var caseState = CaseEngine.StartCase(caseDef, discretion, state.Seals, state.Hub.Heat);
        AddUnique(caseState.Flags, state.CampaignFlags);
        AddUnique(caseState.Flags, AsStrList(modifiers, "add_flags", "invalid_modifiers", "add_flags"));
        AddUnique(caseState.CluesFound, AsStrList(modifiers, "bonus_clues", "invalid_modifiers", "bonus_clues"));
        var stipend = modifiers.TryGetProperty("sway_stipend", out var stipendEl) ? stipendEl.GetInt32() : 0;
        if (stipend != 0) ApplySway(state.Hub, stipend);
        state.CurrentCaseId = caseId;
        state.CaseState = caseState;
        state.Phase = "case";
        state.Hub.Discretion = caseState.Discretion;
        return caseState;
    }

    public static CampaignRunState StartCampaign(CampaignCatalog campaign, CampaignHubState? hub = null, int discretion = 50,
        int seals = 0, int seed = 1, int? sway = null, object? party = null, string? campaignId = null,
        string? dataDir = null)
    {
        var root = dataDir ?? campaign.DataDir ?? DefaultDataDir();
        var catalog = Bestiary.LoadBestiary(Path.Combine(root, "bestiary.json"));
        campaign = ValidateCampaign(campaign.Root, root, catalog);
        var downtime = Downtime.LoadDowntime(Path.Combine(root, "downtime.json"));
        seals = Math.Max(SealsMin, seals);
        discretion = Clamp(discretion, DiscretionMin, DiscretionMax);
        CampaignHubState resolved;
        if (hub is null)
        {
            resolved = Downtime.CreateHub(party, new Dictionary<string, object?> { ["discretion"] = discretion, ["heat"] = 0 },
                campaignId ?? campaign.Root.GetProperty("id").GetString()!, seed, sway, downtime);
        }
        else
        {
            resolved = Downtime.DeserializeHub(Downtime.SerializeHub(hub), downtime);
        }
        if (party is RetinueParty retinue)
            resolved.AttachParty(retinue);
        else if (party is Dictionary<string, object?> partyDict)
            resolved.AttachParty(RetinueParty.FromDict(partyDict));
        resolved.Discretion = discretion;
        foreach (var factionId in FactionIds)
            resolved.FactionStanding.TryAdd(factionId, 0);
        var state = new CampaignRunState
        {
            CampaignId = campaign.Root.GetProperty("id").GetString()!,
            ChapterIndex = 0,
            Phase = "case",
            Hub = resolved,
            Seals = seals,
            FactionStandingDeltas = FactionIds.ToDictionary(id => id, _ => 0),
        };
        BeginCurrentCase(campaign, state);
        return state;
    }

    static void AdvanceChapter(CampaignCatalog campaign, CampaignRunState state)
    {
        state.ChapterIndex += 1;
        state.CaseState = null;
        state.CurrentCaseId = null;
        if (state.ChapterIndex >= campaign.Root.GetProperty("chapters").GetArrayLength())
        {
            state.Phase = "complete";
            state.Completed = true;
            return;
        }
        var chapter = CurrentChapter(campaign, state);
        state.Phase = chapter.GetProperty("type").GetString()!;
        if (state.Phase == "case") BeginCurrentCase(campaign, state);
        else if (state.Phase == "epilogue") EvaluateEpilogue(campaign, state);
    }

    public static Dictionary<string, object?> SettleCompletedCase(CampaignCatalog campaign, CampaignRunState state)
    {
        Require(state.CaseState is not null, "no_active_case", "no case is active");
        Require(state.CaseState!.Completed, "case_incomplete", "case is not completed");
        var caseState = state.CaseState;
        var endingId = caseState.EndingId!;
        var caseId = caseState.CaseId;
        var outcome = campaign.Root.GetProperty("ending_outcomes").GetProperty(caseId).GetProperty(endingId);
        var debrief = caseState.Debrief!;
        var record = new Dictionary<string, object?>
        {
            ["case_id"] = caseId,
            ["ending_id"] = endingId,
            ["ending_tier"] = debrief.EndingTier,
            ["xp_reward"] = debrief.XpReward,
            ["sway_reward"] = debrief.SwayReward,
            ["summary"] = debrief.Summary,
            ["discretion"] = caseState.Discretion,
            ["seals"] = caseState.Seals,
            ["sway_delta"] = caseState.SwayDelta,
            ["corruption_delta"] = caseState.CorruptionDelta,
            ["fracture_delta"] = caseState.FractureDelta,
            ["clues_found"] = caseState.CluesFound.Cast<object?>().ToList(),
            ["flags"] = caseState.Flags.Cast<object?>().ToList(),
        };
        state.CompletedEndings.Add(record);
        AddUnique(state.CampaignFlags, AsStrList(outcome, "flags", "invalid_outcomes", "flags"));
        state.Hub.Discretion = Clamp(caseState.Discretion, DiscretionMin, DiscretionMax);
        ApplySway(state.Hub, debrief.SwayReward + caseState.SwayDelta);
        ApplyHeat(state.Hub, outcome.TryGetProperty("heat_delta", out var heat) ? heat.GetInt32() : 0);
        if (outcome.TryGetProperty("faction_deltas", out var deltas) && deltas.ValueKind == JsonValueKind.Object)
        {
            foreach (var pair in deltas.EnumerateObject())
            {
                var result = Downtime.AdjustFactionStanding(state.Hub, pair.Name, pair.Value.GetInt32(), dataDir: campaign.DataDir);
                state.FactionStandingDeltas[pair.Name] = state.FactionStandingDeltas.GetValueOrDefault(pair.Name) + Convert.ToInt32(result["delta"]);
            }
        }
        state.CorruptionTotal += caseState.CorruptionDelta;
        state.FractureTotal += caseState.FractureDelta;
        var meters = ApplyCaseMeters(state.Hub, caseState.CorruptionDelta, caseState.FractureDelta, campaign.DataDir);
        record["meter_events"] = meters["members"];
        record["meter_summary"] = meters["summary"];
        AwardCaseXp(state.Hub, debrief.XpReward, campaign.DataDir);
        state.Seals = caseState.Seals;
        state.StepLog.Add(new Dictionary<string, object?>
        {
            ["event"] = "case_settled",
            ["case_id"] = caseId,
            ["ending_id"] = endingId,
            ["chapter_index"] = state.ChapterIndex,
            ["meter_events"] = meters["members"],
            ["meter_summary"] = meters["summary"],
        });
        AdvanceChapter(campaign, state);
        return record;
    }

    public static Dictionary<string, object?> ApplyCampaignChoice(CampaignCatalog campaign, CampaignRunState state, string choiceId,
        int? roll = null, int? target = null, int qualifiedAssistants = 0, int lanternSparks = 0, bool settleOnComplete = true)
    {
        Require(!state.Completed, "campaign_completed", "campaign is already completed");
        Require(state.Phase == "case", "not_case_chapter", "current chapter is not a case");
        Require(state.CaseState is not null, "no_active_case", "no case is active");
        var caseDef = campaign.Cases[state.CurrentCaseId!];
        var result = CaseEngine.ApplyChoice(caseDef, state.CaseState!, choiceId, roll, target, qualifiedAssistants, lanternSparks);
        state.Hub.Discretion = state.CaseState!.Discretion;
        state.CaseState.Heat = state.Hub.Heat;
        state.Seals = state.CaseState.Seals;
        Dictionary<string, object?>? settled = null;
        if (settleOnComplete && state.CaseState.Completed)
            settled = SettleCompletedCase(campaign, state);
        return new Dictionary<string, object?>
        {
            ["ok"] = true,
            ["choice_id"] = choiceId,
            ["narrative"] = result.Narrative,
            ["settled"] = settled,
            ["pending_reroll"] = result.PendingReroll,
            ["state"] = state,
        };
    }

    public static Dictionary<string, object?> DeclineCampaignReroll(CampaignCatalog campaign, CampaignRunState state, bool settleOnComplete = true)
    {
        Require(!state.Completed, "campaign_completed", "campaign is already completed");
        Require(state.Phase == "case", "not_case_chapter", "current chapter is not a case");
        Require(state.CaseState is not null, "no_active_case", "no case is active");
        var caseDef = campaign.Cases[state.CurrentCaseId!];
        var result = CaseEngine.DeclineReroll(caseDef, state.CaseState!);
        state.Hub.Discretion = state.CaseState!.Discretion;
        state.Seals = state.CaseState.Seals;
        Dictionary<string, object?>? settled = null;
        if (settleOnComplete && state.CaseState.Completed)
            settled = SettleCompletedCase(campaign, state);
        return new Dictionary<string, object?>
        {
            ["ok"] = true,
            ["choice_id"] = result.ChoiceId,
            ["narrative"] = result.Narrative,
            ["settled"] = settled,
            ["state"] = state,
        };
    }

    public static Dictionary<string, object?> RerollCampaignChoice(CampaignCatalog campaign, CampaignRunState state,
        int? roll = null, int? target = null, int qualifiedAssistants = 0, int lanternSparks = 0, bool settleOnComplete = true)
    {
        Require(!state.Completed, "campaign_completed", "campaign is already completed");
        Require(state.Phase == "case", "not_case_chapter", "current chapter is not a case");
        Require(state.CaseState is not null, "no_active_case", "no case is active");
        var caseDef = campaign.Cases[state.CurrentCaseId!];
        var result = CaseEngine.RerollChoice(caseDef, state.CaseState!, roll, target, qualifiedAssistants, lanternSparks);
        state.Hub.Discretion = state.CaseState!.Discretion;
        state.Seals = state.CaseState.Seals;
        Dictionary<string, object?>? settled = null;
        if (settleOnComplete && state.CaseState.Completed)
            settled = SettleCompletedCase(campaign, state);
        return new Dictionary<string, object?>
        {
            ["ok"] = true,
            ["choice_id"] = result.ChoiceId,
            ["narrative"] = result.Narrative,
            ["settled"] = settled,
            ["sparks_spent"] = result.SparksSpent,
            ["state"] = state,
        };
    }

    public static Dictionary<string, object?> AssignCampaignDowntime(CampaignRunState state, string memberId, string actionId,
        string? factionId = null, string? skillId = null, string? dataDir = null)
    {
        Require(!state.Completed, "campaign_completed", "campaign is already completed");
        Require(state.Phase == "downtime", "not_downtime_chapter", "current chapter is not downtime");
        return Downtime.AssignDowntimeAction(state.Hub, memberId, actionId, factionId, skillId, dataDir: dataDir);
    }

    public static Dictionary<string, object?> ResolveCampaignDowntime(CampaignCatalog campaign, CampaignRunState state)
    {
        Require(!state.Completed, "campaign_completed", "campaign is already completed");
        Require(state.Phase == "downtime", "not_downtime_chapter", "current chapter is not downtime");
        var result = Downtime.ResolveDowntimeCycle(state.Hub, dataDir: campaign.DataDir);
        state.StepLog.Add(new Dictionary<string, object?>
        {
            ["event"] = "downtime_resolved",
            ["cycle"] = result.GetValueOrDefault("cycle"),
            ["chapter_index"] = state.ChapterIndex,
        });
        AdvanceChapter(campaign, state);
        return result;
    }

    static Dictionary<string, string> EndingMap(CampaignRunState state)
    {
        var map = new Dictionary<string, string>();
        foreach (var record in state.CompletedEndings)
            map[Convert.ToString(record["case_id"]) ?? ""] = Convert.ToString(record["ending_id"]) ?? "";
        return map;
    }

    static bool TierMatches(JsonElement tier, CampaignRunState state)
    {
        if (tier.TryGetProperty("fallback", out var fallback) && fallback.ValueKind == JsonValueKind.True)
            return true;
        var requires = tier.TryGetProperty("requires", out var req) && req.ValueKind == JsonValueKind.Object
            ? req : JsonDocument.Parse("{}").RootElement.Clone();
        var endings = EndingMap(state);
        if (requires.TryGetProperty("endings", out var needed) && needed.ValueKind == JsonValueKind.Object)
        {
            foreach (var pair in needed.EnumerateObject())
                if (!endings.TryGetValue(pair.Name, out var ending) || ending != pair.Value.GetString())
                    return false;
        }
        if (requires.TryGetProperty("forbid_endings", out var forbid) && forbid.ValueKind == JsonValueKind.Object)
        {
            foreach (var pair in forbid.EnumerateObject())
                if (endings.TryGetValue(pair.Name, out var ending) && ending == pair.Value.GetString())
                    return false;
        }
        var discretion = state.Hub.Discretion;
        if (requires.TryGetProperty("min_discretion", out var minSub) && discretion < minSub.GetInt32()) return false;
        if (requires.TryGetProperty("max_discretion", out var maxSub) && discretion > maxSub.GetInt32()) return false;
        var meters = CellMeters(state);
        if ((bool)meters["lost_to_hollow"]! || (bool)meters["mind_shattered"]!) return false;
        var corruption = Convert.ToInt32(meters["corruption"]);
        var fracture = Convert.ToInt32(meters["fracture"]);
        if (requires.TryGetProperty("min_retinue_corruption", out var minCorr) && corruption < minCorr.GetInt32()) return false;
        if (requires.TryGetProperty("max_retinue_corruption", out var maxCorr) && corruption > maxCorr.GetInt32()) return false;
        if (requires.TryGetProperty("min_retinue_fracture", out var minIns) && fracture < minIns.GetInt32()) return false;
        if (requires.TryGetProperty("max_retinue_fracture", out var maxIns) && fracture > maxIns.GetInt32()) return false;
        if (requires.TryGetProperty("min_standing", out var standing) && standing.ValueKind == JsonValueKind.Object)
        {
            foreach (var pair in standing.EnumerateObject())
                if (state.Hub.FactionStanding.GetValueOrDefault(pair.Name) < pair.Value.GetInt32())
                    return false;
        }
        return true;
    }

    public static Dictionary<string, object?> EvaluateEpilogue(CampaignCatalog campaign, CampaignRunState state)
    {
        Require(state.CompletedEndings.Count >= 3, "epilogue_locked", "epilogue needs three completed cases");
        var meters = CellMeters(state);
        var corruption = Convert.ToInt32(meters["corruption"]);
        var fracture = Convert.ToInt32(meters["fracture"]);
        var lost = (bool)meters["lost_to_hollow"]!;
        var shattered = (bool)meters["mind_shattered"]!;
        Dictionary<string, object?> chosen;
        if (lost || shattered || corruption >= 50 || fracture >= 50)
        {
            var chosenId = corruption >= 50 || lost ? "hollow_collapse" : "hollow_collapse_fracture";
            JsonElement? forced = null;
            foreach (var tier in campaign.Root.GetProperty("epilogue_tiers").EnumerateArray())
            {
                if (tier.GetProperty("id").GetString() == chosenId)
                {
                    forced = tier;
                    break;
                }
            }
            var forcedEl = forced ?? campaign.Root.GetProperty("epilogue_tiers")[0];
            chosen = new Dictionary<string, object?>
            {
                ["id"] = chosenId,
                ["title"] = forcedEl.GetProperty("title").GetString(),
                ["summary"] = forcedEl.GetProperty("summary").GetString(),
                ["priority"] = forcedEl.GetProperty("priority").GetInt32(),
            };
        }
        else
        {
            var ranked = campaign.Root.GetProperty("epilogue_tiers").EnumerateArray()
                .OrderByDescending(tier => tier.GetProperty("priority").GetInt32())
                .ThenBy(tier => tier.GetProperty("id").GetString(), StringComparer.Ordinal)
                .ToList();
            JsonElement? chosenTier = null;
            foreach (var tier in ranked)
            {
                if (TierMatches(tier, state))
                {
                    chosenTier = tier;
                    break;
                }
            }
            Require(chosenTier is not null, "epilogue_unresolved", "no epilogue tier matched");
            chosen = new Dictionary<string, object?>
            {
                ["id"] = chosenTier!.Value.GetProperty("id").GetString(),
                ["title"] = chosenTier.Value.GetProperty("title").GetString(),
                ["summary"] = chosenTier.Value.GetProperty("summary").GetString(),
                ["priority"] = chosenTier.Value.GetProperty("priority").GetInt32(),
            };
        }
        chosen["discretion"] = state.Hub.Discretion;
        chosen["sway"] = state.Hub.Sway;
        chosen["heat"] = state.Hub.Heat;
        chosen["retinue_corruption"] = corruption;
        chosen["retinue_fracture"] = fracture;
        chosen["faction_standing"] = state.Hub.FactionStanding.ToDictionary(p => p.Key, p => (object?)p.Value);
        chosen["endings"] = EndingMap(state).ToDictionary(p => p.Key, p => (object?)p.Value);
        state.Epilogue = chosen;
        state.Phase = "complete";
        state.Completed = true;
        state.StepLog.Add(new Dictionary<string, object?>
        {
            ["event"] = "epilogue",
            ["epilogue_id"] = chosen["id"],
            ["chapter_index"] = state.ChapterIndex,
        });
        return chosen;
    }

    public static Dictionary<string, object?> ExportCampaignProgress(CampaignRunState state)
    {
        return new Dictionary<string, object?>
        {
            ["campaign_id"] = state.CampaignId,
            ["chapter_index"] = state.ChapterIndex,
            ["phase"] = state.Phase,
            ["current_case_id"] = state.CurrentCaseId,
            ["case_progress"] = state.CaseState is null ? null : CaseEngine.ExportCaseProgress(state.CaseState),
            ["completed_endings"] = state.CompletedEndings.Select(record => (object?)new Dictionary<string, object?>(record)).ToList(),
            ["campaign_flags"] = state.CampaignFlags.Cast<object?>().ToList(),
            ["faction_standing_deltas"] = state.FactionStandingDeltas.ToDictionary(p => p.Key, p => (object?)p.Value),
            ["hub"] = Downtime.SerializeHub(state.Hub),
            ["corruption_total"] = state.CorruptionTotal,
            ["fracture_total"] = state.FractureTotal,
            ["seals"] = state.Seals,
            ["epilogue"] = state.Epilogue is null ? null : new Dictionary<string, object?>(state.Epilogue),
            ["completed"] = state.Completed,
            ["step_log"] = state.StepLog.Select(entry => (object?)new Dictionary<string, object?>(entry)).ToList(),
        };
    }

    public static string ExportCampaignProgressJson(CampaignRunState state) =>
        SaveLoad.CanonicalJson(ExportCampaignProgress(state));

    public static CampaignRunState ImportCampaignProgress(JsonElement data, string? dataDir = null)
    {
        Require(data.ValueKind == JsonValueKind.Object, "invalid_progress", "progress payload must be an object");
        var campaignId = AsStr(data.TryGetProperty("campaign_id", out var cid) ? cid : default, "invalid_progress", "progress needs campaign_id");
        var phase = AsStr(data.TryGetProperty("phase", out var phaseEl) ? phaseEl : default, "invalid_progress", "progress needs phase");
        Require(Phases.Contains(phase), "invalid_progress", $"unknown phase '{phase}'");
        var chapterIndex = AsInt(data.TryGetProperty("chapter_index", out var chapterEl) ? chapterEl : default, "invalid_progress", "chapter_index must be an integer");
        Require(chapterIndex >= 0, "invalid_progress", "chapter_index must be >= 0");
        CaseRunState? caseState = null;
        if (data.TryGetProperty("case_progress", out var progress) && progress.ValueKind == JsonValueKind.Object)
            caseState = CaseEngine.ImportCaseProgress(progress);
        var downtimePath = dataDir is null ? null : Path.Combine(dataDir, "downtime.json");
        var hubPayload = data.TryGetProperty("hub", out var hubEl) ? SaveLoad.FromJsonElement(hubEl) : new Dictionary<string, object?>();
        var hub = Downtime.DeserializeHub(hubPayload!, downtimePath is null ? null : Downtime.LoadDowntime(downtimePath));
        var endings = new List<Dictionary<string, object?>>();
        if (data.TryGetProperty("completed_endings", out var endingEl) && endingEl.ValueKind == JsonValueKind.Array)
        {
            foreach (var record in endingEl.EnumerateArray())
            {
                Require(record.ValueKind == JsonValueKind.Object, "invalid_progress", "completed_endings entries must be objects");
                endings.Add(SaveLoad.RenameLegacyKeys((Dictionary<string, object?>)SaveLoad.FromJsonElement(record)!));
            }
        }
        Dictionary<string, object?>? epilogue = null;
        if (data.TryGetProperty("epilogue", out var epi) && epi.ValueKind == JsonValueKind.Object)
            epilogue = SaveLoad.RenameLegacyKeys((Dictionary<string, object?>)SaveLoad.FromJsonElement(epi)!);
        var deltas = FactionIds.ToDictionary(id => id, _ => 0);
        if (data.TryGetProperty("faction_standing_deltas", out var deltaEl) && deltaEl.ValueKind == JsonValueKind.Object)
            foreach (var pair in deltaEl.EnumerateObject())
                deltas[pair.Name] = AsInt(pair.Value, "invalid_progress", "faction_standing_deltas values must be integers");
        var flags = new List<string>();
        if (data.TryGetProperty("campaign_flags", out var flagsEl))
        {
            Require(flagsEl.ValueKind == JsonValueKind.Array, "invalid_progress", "campaign_flags must be a list of strings");
            foreach (var item in flagsEl.EnumerateArray())
            {
                Require(item.ValueKind == JsonValueKind.String, "invalid_progress", "campaign_flags must be a list of strings");
                flags.Add(SaveLoad.NormalizeLegacyId(item.GetString() ?? ""));
            }
        }
        var stepLog = new List<Dictionary<string, object?>>();
        if (data.TryGetProperty("step_log", out var logEl) && logEl.ValueKind == JsonValueKind.Array)
            foreach (var entry in logEl.EnumerateArray())
                stepLog.Add(SaveLoad.RenameLegacyKeys((Dictionary<string, object?>)SaveLoad.FromJsonElement(entry)!));
        var corruptionTotal = 0;
        if (data.TryGetProperty("corruption_total", out var corr))
            corruptionTotal = AsInt(corr, "invalid_progress", "corruption_total must be an integer");
        var fractureTotal = 0;
        if (data.TryGetProperty("fracture_total", out var ins))
            fractureTotal = AsInt(ins, "invalid_progress", "fracture_total must be an integer");
        var seals = SealsMin;
        if (data.TryGetProperty("seals", out var sealsEl))
            seals = Math.Max(SealsMin, AsInt(sealsEl, "invalid_progress", "seals must be an integer"));
        return new CampaignRunState
        {
            CampaignId = campaignId,
            ChapterIndex = chapterIndex,
            Phase = phase,
            CurrentCaseId = ReadCurrentCaseId(data),
            CaseState = caseState,
            CompletedEndings = endings,
            CampaignFlags = flags,
            FactionStandingDeltas = deltas,
            Hub = hub,
            CorruptionTotal = corruptionTotal,
            FractureTotal = fractureTotal,
            Seals = seals,
            Epilogue = epilogue,
            Completed = data.TryGetProperty("completed", out var done) && done.ValueKind == JsonValueKind.True,
            StepLog = stepLog,
        };
    }

    static string? ReadCurrentCaseId(JsonElement data)
    {
        if (!data.TryGetProperty("current_case_id", out var current) || current.ValueKind == JsonValueKind.Null)
            return null;
        Require(current.ValueKind == JsonValueKind.String, "invalid_progress", "current_case_id must be a string");
        return current.GetString();
    }

    public static CampaignRunState ImportCampaignProgressJson(string json, string? dataDir = null)
    {
        using var doc = JsonDocument.Parse(json);
        return ImportCampaignProgress(doc.RootElement.Clone(), dataDir);
    }
}

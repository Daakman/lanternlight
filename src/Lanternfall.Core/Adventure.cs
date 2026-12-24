using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Lanternfall.Core;

/// <summary>Mutable adventure run state (the JSON "state" blob in saves).</summary>
public sealed class AdventureState
{
    public string Scene { get; set; } = "intro";
    public List<string> Clues { get; set; } = [];
    public List<string> Flags { get; set; } = [];
    public bool XpAwarded { get; set; }
    public Dictionary<string, int> FailedAttempts { get; set; } = [];
    public List<string> SeenScenes { get; set; } = [];
    public List<string> Completed { get; set; } = [];
    public double Hours { get; set; }
    public string? Outfit { get; set; }
    public int? BaseArmour { get; set; } // legacy single-base (pre per-member saves)
    public Dictionary<string, int> BaseArmourByName { get; set; } = [];
    public bool Timeout { get; set; }
    public bool ConfrontationSurprise { get; set; }
}

/// <summary>Result of processing one choice (the Python result dict).</summary>
public sealed class ChoiceResult
{
    public bool Ok { get; set; } = true;
    public string? Error { get; set; }
    public string? Choice { get; set; }
    public bool? Success { get; set; }
    public TestResult? Test { get; set; }
    public int? Roll { get; set; }
    public int? Target { get; set; }
    public string? ResultText { get; set; }
    public string? FailText { get; set; }
    public string? EscalationText { get; set; }
    public bool Exhausted { get; set; }
    public string? AlternativeHint { get; set; }
    public string? AssistedBy { get; set; }
    public List<string> NewClues { get; set; } = [];
    public string? Next { get; set; }
    public string? TimeoutText { get; set; }
    public bool Rerolled { get; set; }
}

/// <summary>Scene-driven investigation + confrontation. Content lives in
/// data/adventures/*.json; this class only interprets it. Ported from
/// prototype/adventure.py.</summary>
public sealed class AdventureEngine
{
    /// <summary>choice id -> visited flag, from the adventure's `site_visits`.</summary>
    private Dictionary<string, string> SiteVisits()
    {
        var result = new Dictionary<string, string>();
        if (Adventure.Root.TryGetProperty("site_visits", out var el) && el.ValueKind == JsonValueKind.Object)
            foreach (var prop in el.EnumerateObject())
                result[prop.Name] = prop.Value.GetString()!;
        return result;
    }

    public AdventureEngine(GameData data, IRng rng, AdventureData adventure,
        IReadOnlyList<Character>? characters = null, Character? character = null,
        AdventureState? state = null, int activeIndex = 0, string savePath = "savegame.json")
    {
        Data = data; Rng = rng; Adventure = adventure; SavePath = savePath;
        Party = characters is not null ? characters.ToList() : [character ?? throw new ArgumentNullException(nameof(character))];
        ActiveIndex = Math.Clamp(activeIndex, 0, Party.Count - 1);
        State = state ?? new AdventureState();
    }

    public GameData Data { get; }
    public IRng Rng { get; }
    public AdventureData Adventure { get; }
    public List<Character> Party { get; }
    public int ActiveIndex { get; private set; }
    public AdventureState State { get; }
    public string SavePath { get; }
    public string? LastAssistant { get; private set; }
    public string? LastFailedChoice { get; private set; }
    // Clock around the last failed attempt, so a fate reroll can refund
    // its time cost (a reroll is a do-over, not a fresh attempt).
    private double? _lastFailedHoursBefore;
    private double? _lastFailedHoursAfter;
    public int LastRounds { get; private set; }

    /// <summary>The active acolyte — the one who attempts skill tests.</summary>
    public Character Character => Party[ActiveIndex];

    public bool SetActive(int index)
    {
        if (index < 0 || index >= Party.Count) return false;
        ActiveIndex = index;
        return true;
    }

    public bool AnyAlive() => Party.Any(c => !c.Incapacitated);

    public (string Title, string Text, string Hint) RenderScene(string sceneId)
    {
        var scene = Adventure.Scenes.GetProperty(sceneId);
        var seen = State.SeenScenes.Contains(sceneId);
        string text, hint;
        if (seen && scene.TryGetProperty("revisit_text", out var rt))
        {
            text = rt.GetString()!;
            hint = scene.StringOr("revisit_hint", "");
        }
        else
        {
            text = scene.GetProperty("text").GetString()!;
            hint = scene.StringOr("hint", "");
        }
        if (sceneId == "safehouse")
        {
            var visits = SiteVisits();
            var visited = visits.Values.Count(f => State.Flags.Contains(f));
            var n = State.Clues.Count;
            text += visited > 0 || n > 0
                ? $"\n\nProgress: {visited}/{visits.Count} sites visited, {n} clue{(n == 1 ? "" : "s")} in your notebook."
                : "\n\nProgress: no sites visited yet, notebook empty except your orders.";
        }
        if (sceneId != "intro")
            text += "\n\n" + ClockText();
        if (!State.SeenScenes.Contains(sceneId))
            State.SeenScenes.Add(sceneId);
        return (scene.GetProperty("title").GetString()!, text, hint);
    }

    public string NotebookText()
    {
        // All wording lives in the adventure's `notebook` block.
        var clues = new HashSet<string>(State.Clues);
        if (!Adventure.Root.TryGetProperty("notebook", out var nb) || nb.ValueKind != JsonValueKind.Object)
            return "You open your notebook. (No notebook data for this adventure.)";
        var lines = new List<string> { nb.StringOr("intro", "You open your notebook.") };
        lines.AddRange(nb.StringList("orders").Select(o => $"  * {o}"));
        lines.Add("");
        lines.Add("What I know:");
        if (nb.TryGetProperty("knowledge", out var knowledge) && knowledge.ValueKind == JsonValueKind.Object)
            foreach (var kv in knowledge.EnumerateObject())
                if (clues.Contains(kv.Name)) lines.Add($"  * {kv.Value.GetString()}");
        var deductions = new List<string>();
        if (nb.TryGetProperty("deductions", out var deds) && deds.ValueKind == JsonValueKind.Array)
            foreach (var d in deds.EnumerateArray())
                if (d.StringList("requires").All(c => clues.Contains(c)))
                    deductions.Add(d.StringOr("text"));
        lines.AddRange(deductions.Count > 0 ? deductions : new[] { $"  * {nb.StringOr("no_deductions", "(Nothing yet.)")}" });
        lines.Add("");
        lines.Add("Still unknown:");
        var unknowns = new List<string>();
        if (nb.TryGetProperty("unknowns", out var unk) && unk.ValueKind == JsonValueKind.Array)
            foreach (var u in unk.EnumerateArray())
            {
                var req = u.GetString("requires_not");
                if (req is null || !clues.Contains(req)) unknowns.Add($"  * {u.StringOr("text")}");
            }
        lines.AddRange(unknowns.Count > 0 ? unknowns : new[] { $"  * {nb.StringOr("no_unknowns", "(Nothing outstanding.)")}" });
        lines.Add("");
        lines.Add("Clues found:");
        lines.AddRange(State.Clues.Select(cid =>
            $"  * {Adventure.Clues.GetProperty(cid).GetProperty("name").GetString()}: {Adventure.Clues.GetProperty(cid).GetProperty("description").GetString()}"));
        if (State.Clues.Count == 0) lines.Add("  * (Nothing yet.)");
        return string.Join("\n", lines);
    }

    public (string Label, string Detail) ChoiceDisplay(JsonElement choice)
    {
        var label = choice.GetProperty("label").GetString()!;
        var detail = choice.StringOr("detail", "");
        if (State.Completed.Contains(choice.GetProperty("id").GetString()!))
            label += " (done)";
        var flag = SiteVisits().GetValueOrDefault(choice.GetProperty("id").GetString()!);
        if (flag is not null && State.Flags.Contains(flag))
        {
            label += " (visited)";
            detail = detail.Length > 0 ? detail + " Revisit to try a different approach." : "Revisit to try a different approach.";
        }
        return (label, detail);
    }

    public string? ChoiceLocked(JsonElement choice)
    {
        var id = choice.GetProperty("id").GetString()!;
        if (choice.BoolOr("once") && State.Completed.Contains(id))
            return choice.StringOr("done_hint", "(already done)");
        if (choice.TryGetProperty("skill", out _))
            if (TestTarget(choice) <= 0)
                return $"(exhausted — target {TestTarget(choice)}: further attempts are pointless)";
        if (choice.GetString("requires_outfit") is { } outfit && State.Outfit != outfit)
            return choice.StringOr("locked_hint", $"(need to be wearing: {outfit})");
        if (choice.Has("requires_clue_count") && State.Clues.Count < choice.IntOr("requires_clue_count"))
            return choice.StringOr("locked_hint", $"(need at least {choice.IntOr("requires_clue_count")} clues)");
        if (choice.GetString("requires_flag") is { } reqFlag && !State.Flags.Contains(reqFlag))
            return $"(needs flag: {reqFlag})";
        if (choice.TryGetProperty("stance", out _) && State.Flags.Any(f => f is "authority_asserted" or "undercover" or "workers_hostile"))
            return "(stance already chosen — a first impression cannot be taken back)";
        if (choice.StringListOrNull("requires_any_flag") is { } anyFlags && !anyFlags.Any(f => State.Flags.Contains(f)))
            return choice.StringOr("locked_hint", "(choose a stance first)");
        if (choice.GetString("requires_not_flag") is { } notFlag && State.Flags.Contains(notFlag))
            return choice.StringOr("locked_hint", "(no longer possible)");
        if (choice.GetString("requires_clue") is { } reqClue && !State.Clues.Contains(reqClue))
            return choice.StringOr("locked_hint", $"(needs clue: {reqClue})");
        if (choice.StringListOrNull("requires_clue_any_of") is { } anyClues && !anyClues.Any(c => State.Clues.Contains(c)))
            return choice.StringOr("locked_hint", $"(needs one of: {string.Join(", ", anyClues)})");
        if (choice.BoolOr("requires_clue_any") && State.Clues.Count == 0)
            return choice.StringOr("locked_hint", "(needs at least one clue)");
        if (choice.TryGetProperty("unlock", out var unlock))
        {
            var hasClue = unlock.TryGetProperty("clue_any", out var ca) && ca.GetBoolean() && State.Clues.Count > 0;
            var hasProof = unlock.ArrayOrEmpty("any_of").EnumerateArray().Any(combo => combo.EnumerateArray().All(
                c => State.Clues.Contains(c.GetString()!)));
            var hasAll = unlock.StringList("all_flags").All(f => State.Flags.Contains(f));
            if (!hasClue && !hasProof && !hasAll)
                return choice.StringOr("locked_hint", "(not ready yet)");
        }
        return null;
    }

    public List<(JsonElement Choice, string? Lock)> AvailableChoices(string sceneId)
        => Adventure.Scenes.GetProperty(sceneId).GetProperty("choices").EnumerateArray()
            .Select(c => (Choice: c, Lock: ChoiceLocked(c))).ToList();

    public void ApplyEffects(JsonElement? effects)
    {
        if (effects is null) return;
        foreach (var prop in effects.Value.EnumerateObject())
        {
            var amount = prop.Value.GetInt32();
            switch (prop.Name)
            {
                case "xp": Progression.AwardXp(Character, amount, Data); break;
                case "corruption": Progression.GainCorruption(Character, amount); break;
                case "insanity": Progression.GainInsanity(Character, amount); break;
                case "fate":
                    Character.FateCurrent = Math.Max(0, Character.FateCurrent + amount);
                    if (Character.FateCurrent > Character.FateMax)
                        Character.FateMax = Character.FateCurrent;
                    break;
            }
        }
    }

    private ChoiceResult Grant(JsonElement choice, ChoiceResult result)
    {
        foreach (var clue in choice.StringList("gives_clues"))
            if (!State.Clues.Contains(clue))
            {
                State.Clues.Add(clue);
                result.NewClues.Add(clue);
            }
        foreach (var flag in choice.StringList("gives_flags"))
            if (!State.Flags.Contains(flag))
                State.Flags.Add(flag);
        if (choice.TryGetProperty("effects", out var effects))
            ApplyEffects(effects);
        if (choice.GetString("sets_outfit") is { } outfit)
        {
            var previousOutfit = State.Outfit;
            State.Outfit = outfit;
            foreach (var f in new[] { "outfit_dockhand", "outfit_uniform", "outfit_armour", "outfit_pilgrim" })
                State.Flags.Remove(f);
            State.Flags.Add($"outfit_{outfit}");
            // Armour is a property of the outfit, not a permanent bonus.
            // Remember each member's own base: party members start with
            // different armour, so one shared base overwrote them.
            var currentBonus = previousOutfit == "armour" ? 2 : 0;
            foreach (var member in Party)
            {
                if (!State.BaseArmourByName.TryGetValue(member.Name, out var baseArmour))
                    State.BaseArmourByName[member.Name] = member.ArmourRating - currentBonus;
                member.ArmourRating = State.BaseArmourByName[member.Name] + (outfit == "armour" ? 2 : 0);
            }
        }
        if (choice.BoolOr("surprise"))
            State.ConfrontationSurprise = true;
        if (choice.BoolOr("once") && !State.Completed.Contains(choice.GetProperty("id").GetString()!))
            State.Completed.Add(choice.GetProperty("id").GetString()!);
        result.Next = choice.GetProperty("next").GetString()!;
        return result;
    }

    private double TimeCost(JsonElement choice)
    {
        // Time only advances for major things: moving between locations
        // and major actions (searching, interrogating, ...). Questions,
        // changing clothes, fate rerolls and other minor actions are free:
        // a choice costs time only when it says so explicitly.
        return choice.TryGetProperty("time_cost", out var tc) ? tc.GetDouble() : 0.0;
    }

    private double AdvanceTime(JsonElement choice)
    {
        State.Hours = Math.Round(State.Hours + TimeCost(choice), 2);
        return State.Hours;
    }

    public double TimeBudget() => Adventure.TimeBudgetHours;

    public string ClockText()
    {
        var startHour = Adventure.StartHour;
        var t = startHour + State.Hours;
        var hh = ((int)t) % 24;
        var mm = (int)Math.Round((t - (int)t) * 60);
        var remaining = Math.Max(0.0, TimeBudget() - State.Hours);
        return $"Time: {hh:00}:{mm:00} — {remaining.ToString("G", CultureInfo.InvariantCulture)} hour{(remaining == 1 ? "" : "s")} until midnight, when the transfer goes through the chapel store-room.";
    }

    private int Penalty(JsonElement choice)
    {
        var id = choice.GetProperty("id").GetString()!;
        var pen = 0;
        if (id == "search_crates" && State.Flags.Contains("undercover")
            && !State.Flags.Contains("undercover_prepared") && State.Outfit != "dockhand")
            pen -= 10;
        if (id == "interrogate_foreman" && State.Flags.Contains("foreman_suspicious"))
            pen -= 10;
        if (id is "bribe_workers" or "search_crates" && State.Flags.Contains("workers_suspicious"))
            pen -= 10;
        if (State.Outfit == "uniform" && id == "demand_answers")
            pen += 10;
        if (State.Outfit == "pilgrim" && choice.GetString("skill") is { } sk && sk is "lore_fall" or "diplomacy")
            pen += 10;
        return pen;
    }

    public int TestTarget(JsonElement choice)
    {
        var skill = GameData.ById(Data["skills"].GetProperty("skills"), choice.GetProperty("skill").GetString()!, "skill");
        var failed = choice.BoolOr("no_escalation") ? 0 : State.FailedAttempts.GetValueOrDefault(choice.GetProperty("id").GetString()!);
        var target = Character.Characteristics[skill.GetProperty("characteristic").GetString()!]
                   + Character.Skills.GetValueOrDefault(choice.GetProperty("skill").GetString()!)
                   - Data.DifficultyPenalty(choice.StringOr("difficulty", "normal"))
                   - 10 * failed;
        return target + Penalty(choice);
    }

    public Character? BestAssistant(JsonElement choice)
    {
        var skillId = choice.GetString("skill") ?? "";
        return Party.Where(m => !ReferenceEquals(m, Character) && !m.Incapacitated && m.Skills.GetValueOrDefault(skillId) > 0)
            .OrderByDescending(m => m.Skills.GetValueOrDefault(skillId)).FirstOrDefault();
    }

    private TestResult DoTest(JsonElement choice, bool assist = false, bool reroll = false)
    {
        LastAssistant = null; // only an assist on *this* test may set it
        var id = choice.GetProperty("id").GetString()!;
        // A fate reroll re-rolls at the original target: no extra -10 for
        // the attempt that just failed.
        var failed = (reroll || choice.BoolOr("no_escalation")) ? 0 : State.FailedAttempts.GetValueOrDefault(id);
        var modifier = -10 * failed + Penalty(choice);
        if (assist && BestAssistant(choice) is { } assistant)
        {
            modifier += 10;
            LastAssistant = assistant.Name;
        }
        return Character.SkillTest(Data, Rng, choice.GetProperty("skill").GetString()!,
            choice.StringOr("difficulty", "normal"), modifiers: modifier);
    }

    private bool ApplyTimeout(ChoiceResult result)
    {
        if (State.Hours >= TimeBudget() && result.Next is not ("__confrontation__" or "__debrief__" or "__save_quit__" or "__quit__" or "__notebook__" or "__workers_fight__" or "chapel_approach"))
        {
            State.Timeout = true;
            result.TimeoutText = Adventure.Root.StringOr("timeout_text", "Midnight. The transfer has gone through.");
            result.Next = "midnight";
            return true;
        }
        return false;
    }

    private void FailureFeedback(JsonElement choice, ChoiceResult result)
    {
        result.EscalationText = choice.StringOr("escalation_text",
            "Your repeated attempts are drawing notice. People are watching you more closely.");
        if (TestTarget(choice) <= 0)
            result.Exhausted = true;
    }

    private JsonElement? FindChoice(string choiceId)
    {
        var scenes = Adventure.Scenes;
        if (!scenes.TryGetProperty(State.Scene, out var scene)) return null;
        foreach (var c in scene.GetProperty("choices").EnumerateArray())
            if (c.GetProperty("id").GetString() == choiceId) return c;
        return null;
    }

    // Reroll fallback: a failed attempt may have advanced State.Scene to
    // the choice's on_fail_next (e.g. demand_answers -> crew_confrontation),
    // so the failed choice may no longer be in the current scene. ProcessChoice
    // deliberately does NOT use this -- it must stay scene-strict.
    private JsonElement? FindChoiceAnywhere(string choiceId)
    {
        foreach (var scene in Adventure.Scenes.EnumerateObject())
            foreach (var c in scene.Value.GetProperty("choices").EnumerateArray())
                if (c.GetProperty("id").GetString() == choiceId) return c;
        return null;
    }

    public ChoiceResult ProcessChoice(string choiceId, int? actorIndex = null, bool assist = false)
    {
        if (actorIndex is { } idx) SetActive(idx);
        var found = FindChoice(choiceId);
        if (found is null)
            return new ChoiceResult { Ok = false, Error = $"no choice '{choiceId}' in '{State.Scene}'" };
        var choice = found.Value;
        if (ChoiceLocked(choice) is { } lockReason)
            return new ChoiceResult { Ok = false, Error = $"locked: {lockReason}" };

        var result = new ChoiceResult { Choice = choiceId };
        var hoursBefore = State.Hours;
        AdvanceTime(choice);
        var hoursAfter = State.Hours;
        if (choice.TryGetProperty("skill", out _))
        {
            var test = DoTest(choice, assist: assist);
            if (assist && LastAssistant is not null) result.AssistedBy = LastAssistant;
            result.Test = test; result.Success = test.Success; result.Roll = test.Roll; result.Target = test.Target;
            if (!test.Success)
            {
                State.FailedAttempts[choiceId] = State.FailedAttempts.GetValueOrDefault(choiceId) + 1;
                LastFailedChoice = choiceId;
                _lastFailedHoursBefore = hoursBefore;
                _lastFailedHoursAfter = hoursAfter;
                foreach (var flag in choice.StringList("on_fail_flags"))
                    if (!State.Flags.Contains(flag)) State.Flags.Add(flag);
                if (choice.TryGetProperty("fail_text", out var ft)) result.FailText = ft.GetString();
                FailureFeedback(choice, result);
                if (choice.GetString("alternative_hint") is { } alt) result.AlternativeHint = alt;
                result.Next = choice.StringOr("on_fail_next", State.Scene);
                ApplyTimeout(result);
                State.Scene = result.Next!;
                return result;
            }
        }
        Grant(choice, result);
        ApplyTimeout(result);
        if (choice.TryGetProperty("result_text", out var rt)) result.ResultText = rt.GetString();
        // This choice has now succeeded, so it is no longer a
        // rerollable failure. (A pending failure on a *different*
        // choice stays available for a fate reroll.)
        if (LastFailedChoice == choiceId) LastFailedChoice = null;
        State.Scene = result.Next!;
        return result;
    }

    public ChoiceResult? RerollFailed(string? choiceId = null)
    {
        choiceId ??= LastFailedChoice;
        if (choiceId is null || Character.FateCurrent <= 0) return null;
        var found = FindChoice(choiceId) ?? FindChoiceAnywhere(choiceId);
        if (found is null || !found.Value.TryGetProperty("skill", out _)) return null;
        var choice = found.Value;
        Character.FateCurrent--;
        // A fate reroll does not consume time: refund the failed attempt's
        // cost, but only if nothing time-consuming has happened since.
        if (_lastFailedHoursBefore is { } before && _lastFailedHoursAfter is { } after)
        {
            _lastFailedHoursBefore = null; _lastFailedHoursAfter = null;
            if (State.Hours == after && !State.Timeout) State.Hours = before;
        }
        var test = DoTest(choice, reroll: true);
        var result = new ChoiceResult { Choice = choiceId, Rerolled = true, Test = test, Success = test.Success, Roll = test.Roll, Target = test.Target };
        if (!test.Success)
        {
            State.FailedAttempts[choiceId] = State.FailedAttempts.GetValueOrDefault(choiceId) + 1;
            FailureFeedback(choice, result);
            result.Next = choice.StringOr("on_fail_next", State.Scene);
            State.Scene = result.Next!;
            return result;
        }
        Grant(choice, result);
        if (choice.TryGetProperty("result_text", out var rt)) result.ResultText = rt.GetString();
        LastFailedChoice = null;
        State.Scene = result.Next!;
        return result;
    }

    public bool RunSpecialScene(string key, Func<EncounterState, CombatDecision?>? decider = null, Action<string>? report = null)
    {
        // Data-driven special scene (adv['special_scenes'][key]): spawn
        // enemies from templates, apply on_win/on_lose scenes and flags.
        if (!Adventure.Root.TryGetProperty("special_scenes", out var specials)
            || !specials.TryGetProperty(key, out var spec))
            throw new KeyNotFoundException($"special scene '{key}' is not defined");
        if (spec.StringOr("type", "combat") != "combat")
            throw new InvalidOperationException($"unsupported special scene type: {spec.StringOr("type")}");
        var emit = report ?? Console.WriteLine;
        emit($"\n{spec.StringOr("intro")}");
        var enemies = new List<Character>();
        if (spec.TryGetProperty("enemies", out var groups) && groups.ValueKind == JsonValueKind.Array)
            foreach (var group in groups.EnumerateArray())
            {
                var template = GameData.ById(Data["enemies"].GetProperty("enemies"), group.StringOr("template"), "enemy template");
                var prefix = group.StringOr("name_prefix");
                if (prefix.Length == 0) prefix = template.StringOr("name");
                for (var i = 1; i <= group.IntOr("count", 1); i++)
                    enemies.Add(Combat.MakeEnemy(Data, Rng, $"{prefix} {i}", group.StringOr("template")));
            }
        var outcome = EncounterRunner.RunPartyEncounter(Data, Rng, Party, enemies, decider: decider, report: report);
        LastRounds = outcome.Rounds;
        var branch = outcome.Outcome == "won"
            ? (spec.TryGetProperty("on_win", out var w) ? w : default)
            : (spec.TryGetProperty("on_lose", out var l) ? l : default);
        if (branch.ValueKind == JsonValueKind.Object)
        {
            foreach (var flag in branch.StringList("flags"))
                if (!State.Flags.Contains(flag)) State.Flags.Add(flag);
            if (branch.GetString("scene") is { } scene) State.Scene = scene;
        }
        return outcome.Outcome == "won";
    }

    public bool RunWorkersFight(Func<EncounterState, CombatDecision?>? decider = null, Action<string>? report = null)
        // Phase 2.3: defined in data (special_scenes.workers_fight).
        => RunSpecialScene("workers_fight", decider, report);

    public bool RunConfrontation(Func<EncounterState, CombatDecision?>? decider = null, Action<string>? report = null)
    {
        var conf = Adventure.Confrontation;
        var emit = report ?? Console.WriteLine;
        emit("\n" + conf.GetProperty("intro").GetString()!);
        var surprise = State.ConfrontationSurprise;
        State.ConfrontationSurprise = false;
        var templates = new HashSet<string>(conf.StringList("enemy_templates"));
        var enemies = Data["enemies"].GetProperty("enemies").EnumerateArray()
            .Where(t => templates.Contains(t.GetProperty("id").GetString()!))
            .Select(t => Combat.MakeEnemy(Data, Rng, t.GetProperty("name").GetString()!, t.GetProperty("id").GetString()!))
            .ToList();
        var outcome = EncounterRunner.RunPartyEncounter(Data, Rng, Party, enemies,
            decider: decider, surpriseFirstRound: surprise, report: report);
        LastRounds = outcome.Rounds;
        // Only a won fight reaches the aftermath; a retreat is a defeat.
        return outcome.Outcome == "won";
    }

    public (string Title, string Text)? Debrief(Action<string>? report = null)
    {
        if (State.XpAwarded) return null;
        State.XpAwarded = true;
        report ??= Console.WriteLine;
        var payout = Adventure.Root.TryGetProperty("debrief", out var d) ? d : default;
        var baseXp = payout.ValueKind == JsonValueKind.Object ? payout.IntOr("base_xp", 100) : 100;
        var perClue = payout.ValueKind == JsonValueKind.Object ? payout.IntOr("per_clue_xp", 20) : 20;
        var bonus = perClue * State.Clues.Count;
        foreach (var member in Party) Progression.AwardXp(member, baseXp + bonus, Data);
        var (title, text) = EvaluatePartyEnding(State, Party);
        report($"\n=== Debrief: {title} ===");
        report(text);
        report($"Clues found: {State.Clues.Count}/{Adventure.Clues.EnumerateObject().Count()}  XP +{baseXp + bonus} each");
        foreach (var member in Party) report($"  {member}");
        return (title, text);
    }

    /// <summary>All conditions present in `condition` must hold; the first
    /// matching ending in the adventure's ordered `endings` list wins.</summary>
    private static bool EndingMatches(JsonElement cond, AdventureState state, Character character, bool allDown)
    {
        if (cond.ValueKind != JsonValueKind.Object) return true;
        if (cond.BoolOr("all_down") && !allDown) return false;
        if (cond.BoolOr("character_down") && !(character.Dead || character.Incapacitated)) return false;
        if (cond.BoolOr("timeout") && !state.Timeout) return false;
        if (!cond.StringList("flags_all").All(f => state.Flags.Contains(f))) return false;
        if (!cond.StringList("clues_all").All(c => state.Clues.Contains(c))) return false;
        if (cond.StringListOrNull("clues_any") is { } any && !any.Any(c => state.Clues.Contains(c))) return false;
        return true;
    }

    public (string Title, string Text) EvaluateEnding(AdventureState state, Character character)
    {
        if (Adventure.Root.TryGetProperty("endings", out var endings))
            foreach (var ending in endings.EnumerateArray())
            {
                var cond = ending.TryGetProperty("condition", out var c) ? c : default;
                if (EndingMatches(cond, state, character, allDown: false))
                    return (ending.StringOr("title"), ending.StringOr("text"));
            }
        return ("A Messy Purge", "You emptied the store-room and left. Whatever moved through Dock 9 will find another route, and another name.");
    }

    public (string Title, string Text) EvaluatePartyEnding(AdventureState state, IReadOnlyList<Character> party)
    {
        if (party.Count > 0 && party.All(c => c.Incapacitated)
            && Adventure.Root.TryGetProperty("endings", out var endings))
            foreach (var ending in endings.EnumerateArray())
                if (ending.TryGetProperty("condition", out var c) && c.BoolOr("all_down"))
                    return (ending.StringOr("title"), ending.StringOr("text"));
        return EvaluateEnding(state, party.First(c => !c.Incapacitated));
    }

    // -- save / load ---------------------------------------------------
    private JsonNode StateToNode() => JsonSerializer.SerializeToNode(new Dictionary<string, object?>
    {
        ["scene"] = State.Scene,
        ["clues"] = State.Clues.ToList(),
        ["flags"] = State.Flags.ToList(),
        ["xp_awarded"] = State.XpAwarded,
        ["failed_attempts"] = new Dictionary<string, int>(State.FailedAttempts),
        ["seen_scenes"] = State.SeenScenes.ToList(),
        ["completed"] = State.Completed.ToList(),
        ["hours"] = State.Hours,
        ["timeout"] = State.Timeout,
        ["confrontation_surprise"] = State.ConfrontationSurprise,
        ["outfit"] = State.Outfit,
        ["base_armour"] = State.BaseArmour, // legacy, kept for older readers
        ["base_armour_by_name"] = new Dictionary<string, int>(State.BaseArmourByName),
    })!;

    private static AdventureState StateFromElement(JsonElement el) => new()
    {
        Scene = el.StringOr("scene", "intro"),
        Clues = el.StringList("clues"),
        Flags = el.StringList("flags"),
        XpAwarded = el.BoolOr("xp_awarded"),
        FailedAttempts = el.TryGetProperty("failed_attempts", out var fa) && fa.ValueKind == JsonValueKind.Object
            ? fa.EnumerateObject().ToDictionary(p => p.Name, p => p.Value.GetInt32()) : [],
        SeenScenes = el.StringList("seen_scenes"),
        Completed = el.StringList("completed"),
        Hours = el.TryGetProperty("hours", out var h) && h.ValueKind == JsonValueKind.Number ? h.GetDouble() : 0.0,
        Timeout = el.BoolOr("timeout"),
        ConfrontationSurprise = el.BoolOr("confrontation_surprise"),
        Outfit = el.GetString("outfit"),
        BaseArmour = el.TryGetProperty("base_armour", out var ba) && ba.ValueKind == JsonValueKind.Number ? ba.GetInt32() : null,
        BaseArmourByName = el.TryGetProperty("base_armour_by_name", out var ban) && ban.ValueKind == JsonValueKind.Object
            ? ban.EnumerateObject().ToDictionary(p => p.Name, p => p.Value.GetInt32()) : new Dictionary<string, int>(),
    };

    public void Save(string? path = null)
    {
        path ??= SavePath;
        var root = new JsonObject
        {
            ["party"] = JsonSerializer.SerializeToNode(Party.Select(c => c.ToDictionary()).ToList()),
            ["active_index"] = ActiveIndex,
            ["character"] = JsonSerializer.SerializeToNode(Character.ToDictionary()), // legacy convenience
            ["state"] = StateToNode(),
        };
        File.WriteAllText(path, root.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
        Console.WriteLine($"Saved to {path}");
    }

    public static AdventureEngine Load(GameData data, string path, string dataDir, IRng? rng = null)
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(path));
        var payload = doc.RootElement;
        var state = StateFromElement(payload.GetProperty("state"));
        if (payload.TryGetProperty("party", out var partyEl))
        {
            var party = partyEl.EnumerateArray().Select(c => Character.FromJsonElement(data, c)).ToList();
            return new AdventureEngine(data, rng ?? new RandomRng(), AdventureData.LoadFromDirectory(dataDir, "first_case"),
                characters: party, state: state, activeIndex: payload.IntOr("active_index", 0), savePath: path);
        }
        return new AdventureEngine(data, rng ?? new RandomRng(), AdventureData.LoadFromDirectory(dataDir, "first_case"),
            character: Character.FromJsonElement(data, payload.GetProperty("character")), state: state, savePath: path);
    }
}

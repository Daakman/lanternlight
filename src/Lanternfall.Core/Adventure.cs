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
    public int? BaseArmour { get; set; }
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
    private static readonly Dictionary<string, string> SiteVisits = new()
    {
        ["to_docks"] = "visited_docks",
        ["to_archive"] = "visited_archive",
        ["to_informant"] = "visited_informant",
    };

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
            var visited = new[] { "visited_docks", "visited_archive", "visited_informant" }
                .Count(f => State.Flags.Contains(f));
            var n = State.Clues.Count;
            text += visited > 0 || n > 0
                ? $"\n\nProgress: {visited}/3 sites visited, {n} clue{(n == 1 ? "" : "s")} in your notebook."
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
        var clues = new HashSet<string>(State.Clues);
        var known = new Dictionary<string, string>
        {
            ["bell_token"] = "Dock workers are paid in bell-shaped tokens for silence.",
            ["smuggling_route"] = "Crates move through the chapel store-room at midnight.",
            ["ledger_entry"] = "One name hides under false cargo headings in the ledger.",
            ["fall_mark"] = "A renegade rite mark — this is the Fall, not smuggling.",
            ["culprit_name"] = "Sister Corva, keeper of the chapel, pays for the silence.",
        };
        var deductions = new List<string>();
        if (clues.Contains("bell_token") && clues.Contains("ledger_entry"))
            deductions.Add("Deduction: the token trade and the ledger are the same operation.");
        if (clues.Contains("smuggling_route") && clues.Contains("fall_mark"))
            deductions.Add("Deduction: the chapel store-room is both warehouse and shrine.");
        if (clues.Contains("culprit_name") && clues.Contains("ledger_entry"))
            deductions.Add("Deduction: the ledger name and the chapel keeper are one person.");
        var lines = new List<string>
        {
            "You open your notebook. The first page is Ostrane's orders:",
            "  * The NAME behind the manifest-less shipments.",
            "  * PROOF a renegade rite is behind them.",
            "  * The ROUTE the crates take.",
            "",
            "What I know:",
        };
        lines.AddRange(known.Where(kv => clues.Contains(kv.Key)).Select(kv => $"  * {kv.Value}"));
        lines.AddRange(deductions.Count > 0 ? deductions : new[] { "  * (Nothing yet — the sites are waiting.)" });
        lines.Add("");
        lines.Add("Still unknown:");
        var unknowns = new List<string>();
        if (!clues.Contains("culprit_name")) unknowns.Add("  * Who is paying for the silence?");
        if (!clues.Contains("fall_mark")) unknowns.Add("  * Is a renegade rite involved?");
        if (!clues.Contains("smuggling_route")) unknowns.Add("  * How do the crates move?");
        lines.AddRange(unknowns.Count > 0 ? unknowns : new[] { "  * (Nothing outstanding — you know name, rite, and route.)" });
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
        var flag = SiteVisits.GetValueOrDefault(choice.GetProperty("id").GetString()!);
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
                case "xp": Progression.AwardXp(Character, amount); break;
                case "corruption": Progression.GainCorruption(Character, amount); break;
                case "insanity": Progression.GainInsanity(Character, amount); break;
                case "fate": Character.FatePoints = Math.Max(0, Character.FatePoints + amount); break;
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
            State.Outfit = outfit;
            foreach (var f in new[] { "outfit_dockhand", "outfit_uniform", "outfit_armour", "outfit_pilgrim" })
                State.Flags.Remove(f);
            State.Flags.Add($"outfit_{outfit}");
            // Armour is a property of the outfit, not a permanent bonus.
            State.BaseArmour ??= Character.ArmourRating;
            foreach (var member in Party)
                member.ArmourRating = State.BaseArmour.Value + (outfit == "armour" ? 2 : 0);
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
        if (choice.TryGetProperty("time_cost", out var tc)) return tc.GetDouble();
        return choice.TryGetProperty("skill", out _) ? 1.0 : 0.5;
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

    private TestResult DoTest(JsonElement choice, bool assist = false)
    {
        var id = choice.GetProperty("id").GetString()!;
        var failed = choice.BoolOr("no_escalation") ? 0 : State.FailedAttempts.GetValueOrDefault(id);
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
            result.TimeoutText = "Midnight. The transfer has gone through the chapel store-room — crates out on the tide, store-room empty — and Ostrane is already at the safehouse door, as promised.";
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
        AdvanceTime(choice);
        if (choice.TryGetProperty("skill", out _))
        {
            var test = DoTest(choice, assist: assist);
            if (assist && LastAssistant is not null) result.AssistedBy = LastAssistant;
            result.Test = test; result.Success = test.Success; result.Roll = test.Roll; result.Target = test.Target;
            if (!test.Success)
            {
                State.FailedAttempts[choiceId] = State.FailedAttempts.GetValueOrDefault(choiceId) + 1;
                LastFailedChoice = choiceId;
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
        State.Scene = result.Next!;
        return result;
    }

    public ChoiceResult? RerollFailed(string? choiceId = null)
    {
        choiceId ??= LastFailedChoice;
        if (choiceId is null || Character.FatePoints <= 0) return null;
        var found = FindChoice(choiceId);
        if (found is null || !found.Value.TryGetProperty("skill", out _)) return null;
        var choice = found.Value;
        Character.FatePoints--;
        var test = DoTest(choice);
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
        State.Scene = result.Next!;
        return result;
    }

    public bool RunWorkersFight(Func<EncounterState, CombatDecision?>? decider = null, Action<string>? report = null)
    {
        (report ?? Console.WriteLine)("\nThe crew fall on you with crate poles. Fight or be driven off.");
        var enemies = Enumerable.Range(1, 2)
            .Select(i => Combat.MakeEnemy(Data, Rng, $"Dock Worker {i}", "dock_worker")).ToList();
        LastRounds = EncounterRunner.RunPartyEncounter(Data, Rng, Party, enemies, decider: decider, report: report);
        if (AnyAlive())
        {
            foreach (var flag in new[] { "workers_scattered", "foreman_gone" })
                if (!State.Flags.Contains(flag)) State.Flags.Add(flag);
            State.Scene = "docks";
        }
        else State.Scene = "safehouse";
        return AnyAlive();
    }

    public bool RunConfrontation(Func<EncounterState, CombatDecision?>? decider = null, Action<string>? report = null)
    {
        var conf = Adventure.Confrontation;
        (report ?? Console.WriteLine)("\n" + conf.GetProperty("intro").GetString()!);
        var surprise = State.ConfrontationSurprise;
        State.ConfrontationSurprise = false;
        var templates = new HashSet<string>(conf.StringList("enemy_templates"));
        var enemies = Data["enemies"].GetProperty("enemies").EnumerateArray()
            .Where(t => templates.Contains(t.GetProperty("id").GetString()!))
            .Select(t => Combat.MakeEnemy(Data, Rng, t.GetProperty("name").GetString()!, t.GetProperty("id").GetString()!))
            .ToList();
        LastRounds = EncounterRunner.RunPartyEncounter(Data, Rng, Party, enemies,
            decider: decider, surpriseFirstRound: surprise, report: report);
        return AnyAlive();
    }

    public (string Title, string Text)? Debrief(Action<string>? report = null)
    {
        if (State.XpAwarded) return null;
        State.XpAwarded = true;
        report ??= Console.WriteLine;
        var bonus = 20 * State.Clues.Count;
        foreach (var member in Party) Progression.AwardXp(member, 100 + bonus);
        var (title, text) = EvaluatePartyEnding(State, Party);
        report($"\n=== Debrief: {title} ===");
        report(text);
        report($"Clues found: {State.Clues.Count}/{Adventure.Clues.GetArrayLength()}  XP +{100 + bonus} each");
        foreach (var member in Party) report($"  {member}");
        return (title, text);
    }

    public static (string Title, string Text) EvaluateEnding(AdventureState state, Character character)
    {
        var clues = new HashSet<string>(state.Clues);
        var flags = new HashSet<string>(state.Flags);
        if (character.Dead || character.Incapacitated)
            return ("The Retinue Is Broken", "You fall in the store-room. The bell tolls once, and the port forgets your name.");
        if (state.Timeout && flags.Contains("survived_timeout"))
            return ("Spared, Barely", "You survive the Questioning — just. Ostrane disbands the retinue, replaces all three of you on Dock 9, and keeps you under watch for what you saw. The investigation continues, but not with you. That is the Lanternate's mercy, and it is thin.");
        if (state.Timeout)
            return ("The Lanternate's Judgment", "The three of you are taken for the Questioning and break, one by one, under the humming device. A retinue that returns empty-handed is presumed compromised — and a compromised retinue is discarded. Dock 9 gets a new retinue. You do not get a second night. That is what failure costs in the Lanternate.");
        if (flags.Contains("corva_interrogated"))
            return ("A Name, and More", "Sister Corva talks, slowly, under Ostrane's eye. She names the route, the ledger hand, and one person above her — and then stops, as if the next name would cost her life. The retinue is ordered to hold position: this case is now chapter one of a longer hunt.");
        if (flags.Contains("negotiated_surrender"))
            return ("A Quiet Arrest", "Sister Corva yields without a drop of blood. The store-room is sealed, the bell is rung once for the record, and no one has to explain a brawl to Ostrane.");
        if (clues.Contains("culprit_name") && clues.Contains("ledger_entry"))
            return ("The Clean Purge", "Name and ledger in hand, Magister Ostrane takes Sister Corva into custody where she stands. The crates are sealed, the silence ends, and no one has to guess what was inside.");
        if (clues.Contains("culprit_name"))
            return ("A Costly Arrest", "You know the name, but without proof the arrest is ugly and public. The rest of the network watches and learns.");
        if (clues.Contains("fall_mark"))
            return ("The Mark Found", "You know the rite was real, but you cannot name its keeper. Ostrane burns the chapel store-room and calls it thorough.");
        return ("A Messy Purge", "You emptied the store-room and left. Whatever moved through Dock 9 will find another route, and another name.");
    }

    public static (string Title, string Text) EvaluatePartyEnding(AdventureState state, IReadOnlyList<Character> party)
    {
        if (party.All(c => c.Incapacitated))
            return ("The Retinue Is Broken", "The whole retinue falls in the store-room. The bell tolls once, and the port forgets all of your names.");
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
        ["base_armour"] = State.BaseArmour,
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

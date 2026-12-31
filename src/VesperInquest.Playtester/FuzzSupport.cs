using VesperInquest.Core;
using System.Diagnostics;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;

// Shared, Godot-free fuzz support used by the C# blind playtester and by the
// Godot real-input suite. Linked into the playtester, tests, and Godot project.
namespace VesperInquest.TestSupport;

/// <summary>
/// Reads renamed environment variables. Callers pass the bare suffix; the
/// VESPER_ name wins, and when it is unset or empty the pre-rename prefix
/// is tried as a fallback so existing scripts and CI settings keep
/// working. All renamed-variable reads in the shared code go through here.
/// The getter overload lets Godot pass OS.GetEnvironment and tests inject
/// a dictionary instead of touching the real environment.
/// </summary>
public static class VesperEnvironment
{
    const string NewPrefix = "VESPER_";

    // Fallback only: the pre-rename prefix, kept so settings written
    // before the rename still take effect when the new name is absent.
    const string LegacyPrefix = "LANTERNFALL_";

    public static string? Get(string suffix, Func<string, string?>? read = null)
    {
        read ??= static name => Environment.GetEnvironmentVariable(name);
        var value = read(NewPrefix + suffix);
        if (!string.IsNullOrEmpty(value)) return value;
        var legacy = read(LegacyPrefix + suffix);
        return string.IsNullOrEmpty(legacy) ? null : legacy;
    }

    public static string Get(string suffix, string fallback, Func<string, string?>? read = null) =>
        Get(suffix, read) ?? fallback;

    public static int GetInt(string suffix, int fallback, Func<string, string?>? read = null)
    {
        var raw = Get(suffix, read);
        return int.TryParse(raw, out var parsed) ? parsed : fallback;
    }
}

public sealed class FuzzHarnessException : InvalidOperationException
{
    public FuzzHarnessException(string message) : base(message) { }
}

public sealed class FuzzGameException : InvalidOperationException
{
    public FuzzGameException(string message, Exception? inner = null) : base(message, inner) { }
}

/// <summary>Interrupts a fuzz action whose target became invalid before input was sent.</summary>
public sealed class FuzzSkipSignal : Exception
{
    public FuzzSkipSignal(string message) : base(message) { }
}

public enum FuzzErrorKind { Harness, Game }

public static class FuzzErrorClassifier
{
    static readonly HashSet<string> TesterTypes =
    [
        "Game2DRealInputHarness", "Game2DRealInputSuite", "Program",
    ];

    public static FuzzErrorKind Classify(Exception exception)
    {
        if (exception is FuzzHarnessException) return FuzzErrorKind.Harness;
        if (exception is FuzzGameException) return FuzzErrorKind.Game;
        if (exception.Message.StartsWith("GAME2D REAL INPUT FAIL: ", StringComparison.Ordinal))
            return FuzzErrorKind.Game;

        var sawTester = false;
        var gameCore = typeof(GameShell).Assembly;
        var self = typeof(FuzzErrorClassifier).Assembly;
        foreach (var frame in new StackTrace(exception, false).GetFrames())
        {
            var type = frame.GetMethod()?.DeclaringType;
            if (type is null) continue;
            while (type.DeclaringType is not null) type = type.DeclaringType;
            var ns = type.Namespace ?? "";
            if (type.Assembly == gameCore) return FuzzErrorKind.Game;
            if (ns is "VesperInquest.TestSupport" or "VesperInquest.Playtester" || TesterTypes.Contains(type.Name))
            {
                sawTester = true;
                continue;
            }
            if (type.Assembly == self)
            {
                // Other types in the Godot project are game UI.
                if (self.GetName().Name == "VesperInquest") return FuzzErrorKind.Game;
                sawTester = true;
                continue;
            }
            if (ns == "Godot" && frame.GetMethod()?.Name is "PushInput" or "PushUnhandledInput" or "ParseInputEvent")
                return FuzzErrorKind.Game;
        }
        return sawTester ? FuzzErrorKind.Harness : FuzzErrorKind.Game;
    }
}

public sealed record FuzzSkip(int Step, int Seed, string Screen, string Target, string Reason);
public sealed record FuzzStepError(int Step, int Seed, string Screen, FuzzErrorKind Kind,
    string ExceptionType, string Message, string StackTrace);
public sealed record FuzzStuckReport(int Seed, int Step, string Scene, string Screen, int BattleCount,
    int StepsInScene, string Reason, List<string> RecentActions);
public sealed record FuzzProbeResult(string Name, bool Passed, string Detail, bool KnownIssue = false, bool SetupError = false)
{
    public bool IsUnexpected => !Passed && !KnownIssue;
    public string Category => Passed ? (KnownIssue ? "FIXED KNOWN ISSUE" : "ok")
        : SetupError ? "HARNESS ERROR" : KnownIssue ? "KNOWN GAME BUG" : "GAME ERROR";
}

public sealed class FuzzReportData
{
    public List<FuzzSkip> Skips { get; } = [];
    public List<FuzzStepError> HarnessErrors { get; } = [];
    public List<FuzzStepError> GameErrors { get; } = [];
    public List<FuzzStuckReport> StuckReports { get; } = [];
    public List<FuzzProbeResult> Probes { get; } = [];
    public int HarnessErrorCount => HarnessErrors.Count;
    public int GameErrorCount => GameErrors.Count;
    public bool HasFailures => GameErrors.Count > 0 || HarnessErrors.Count > 0
        || StuckReports.Count > 0 || Probes.Any(InvalidActionProbes.FailsRun);

    public void RecordSkip(int step, int seed, string screen, string target, string reason) =>
        Skips.Add(new FuzzSkip(step, seed, screen, target, reason));

    public FuzzStepError RecordError(Exception exception, int step, int seed, string screen, FuzzErrorKind? kind = null)
    {
        var entry = new FuzzStepError(step, seed, screen, kind ?? FuzzErrorClassifier.Classify(exception),
            exception.GetType().FullName ?? exception.GetType().Name, exception.Message, exception.StackTrace ?? "");
        if (entry.Kind == FuzzErrorKind.Harness) HarnessErrors.Add(entry);
        else GameErrors.Add(entry);
        return entry;
    }
}

/// <summary>Detects repeated battles or many steps with no campaign progress.
/// Battles, hubs, and menus inside a case keep the same campaign scene.
/// Menu wandering and ordinary long fights change screen, round, wounds, or
/// position, so they do not count as stuck.</summary>
public sealed class StuckDetector
{
    static readonly HashSet<ShellScreen> MenuScreens =
    [
        ShellScreen.Loadout, ShellScreen.Save, ShellScreen.Load, ShellScreen.SpendXp,
    ];

    readonly int _maxBattles;
    readonly int _maxStepsInScene;
    readonly int _maxRecoveries;
    readonly Queue<string> _recent = new();
    readonly Queue<string> _screens = new();
    string? _scene;
    string? _progress;
    string? _cycleState;
    object? _encounter;
    bool _inBattle;
    ShellScreen _lastScreen;
    int _stepsInScene;
    int _battlesInScene;
    int _recoveriesInScene;
    bool _reportedBattles;
    bool _reportedSteps;
    bool _reportedCycle;
    bool _reportedRecoveries;
    bool _awaitingRecovery;
    string? _caseProgress;
    int _stepsWithoutCaseProgress;
    bool _watchCaseProgress;
    bool _reportedCaseStall;

    public StuckDetector(int maxBattles = 8, int maxStepsInScene = 60, int maxRecoveries = 4)
    {
        _maxBattles = maxBattles;
        _maxStepsInScene = maxStepsInScene;
        _maxRecoveries = maxRecoveries;
    }

    public static string SceneKey(GameShell shell)
    {
        var state = shell.CampaignState;
        if (state is null)
            return shell.Encounter is not null && shell.Screen == ShellScreen.Battle ? "skirmish" : shell.Screen.ToString();
        if (state.Phase == "case" && state.CaseState is not null)
            return $"case:{state.CurrentCaseId}/{state.CaseState.CurrentSceneId}";
        return $"campaign:{state.Phase}:{state.CurrentCaseId}";
    }

    public static string CaseProgressKey(GameShell shell)
    {
        var scene = SceneKey(shell);
        if (shell.CampaignState?.CaseState is { } caseState)
            return $"{scene}|done{caseState.Completed}|pend{caseState.PendingEncounter?.EncounterId}|flags{caseState.Flags.Count}|clues{caseState.CluesFound.Count}|battle{shell.Screen == ShellScreen.Battle}";
        return $"{scene}|{shell.Screen}|{shell.CampaignState?.Phase}";
    }

    public static string ProgressKey(GameShell shell)
    {
        var scene = SceneKey(shell);
        if (shell.Screen == ShellScreen.Battle && shell.Encounter is { } encounter)
        {
            var living = 0;
            var wounds = 0;
            var positions = 0;
            foreach (var unit in encounter.Combatants.Values)
            {
                if (unit.Alive) living++;
                wounds += unit.Wounds;
                positions = unchecked(positions * 31 + unit.X * 17 + unit.Y);
            }
            var current = TacticalLoop.CurrentCombatant(encounter)?.Id ?? "";
            return $"{scene}|Battle|r{encounter.RoundNumber}|{current}|live{living}|w{wounds}|p{positions}|{encounter.Status}|react{encounter.PendingReaction is not null}";
        }
        if (shell.CampaignState?.CaseState is { } caseState)
            return $"{scene}|{shell.Screen}|{caseState.CurrentSceneId}|done{caseState.Completed}|pend{caseState.PendingEncounter?.EncounterId}|flags{caseState.Flags.Count}|clues{caseState.CluesFound.Count}";
        if (shell.Screen == ShellScreen.CharGen)
            return $"{scene}|CharGen|{shell.CharGenScreen().Step}|{shell.CharGenScreen().Recruits.Count}";
        return $"{scene}|{shell.Screen}|{shell.CampaignState?.Phase}";
    }

    public void Initialize(GameShell shell)
    {
        _scene = SceneKey(shell);
        _progress = ProgressKey(shell);
        _inBattle = shell.Screen == ShellScreen.Battle;
        _lastScreen = shell.Screen;
        _encounter = shell.Encounter;
        _battlesInScene = _inBattle ? 1 : 0;
        _recoveriesInScene = 0;
        _reportedRecoveries = false;
        _awaitingRecovery = false;
        _cycleState = CycleState(shell);
        _screens.Clear();
    }

    public static string CycleState(GameShell shell)
    {
        var scene = SceneKey(shell);
        if (shell.CampaignState?.CaseState is { } caseState)
            return $"{scene}|done{caseState.Completed}|pend{caseState.PendingEncounter?.EncounterId}|flags{caseState.Flags.Count}|clues{caseState.CluesFound.Count}|phase{shell.CampaignState.Phase}";
        return $"{scene}|{shell.CampaignState?.Phase}|party{shell.Party?.Members.Count ?? 0}";
    }

    public void NoteFailedForward()
    {
        _watchCaseProgress = true;
    }

    public FuzzStuckReport? Observe(GameShell shell, int step, int seed, string action)
    {
        var inBattle = shell.Screen == ShellScreen.Battle;
        var encounter = shell.Encounter;
        // Opening and closing a menu during a battle does not start another battle.
        var returnedFromMenu = MenuScreens.Contains(_lastScreen);
        var entered = inBattle && (!ReferenceEquals(encounter, _encounter) || (!_inBattle && !returnedFromMenu));
        if (inBattle)
        {
            _inBattle = true;
            _encounter = encounter;
        }
        else if (!MenuScreens.Contains(shell.Screen))
            _inBattle = false;
        _lastScreen = shell.Screen;
        if (shell.Encounter is { Status: "defeat" } || PartyWiped(shell))
            _awaitingRecovery = true;
        var recovered = _awaitingRecovery && PartyStanding(shell)
            && shell.CampaignState?.CaseState?.PendingEncounter is not null
            && shell.Screen != ShellScreen.Battle;
        if (recovered)
        {
            // Recovery is real, but it is not scene progress. Keep the battle
            // and step counters so a defeat/recover/retry loop still flags.
            _awaitingRecovery = false;
            _recoveriesInScene++;
        }
        var caseProgress = CaseProgressKey(shell);
        if (_caseProgress is null || caseProgress != _caseProgress)
        {
            _caseProgress = caseProgress;
            _stepsWithoutCaseProgress = 0;
            _reportedCaseStall = false;
            if (shell.Screen == ShellScreen.Battle)
                _watchCaseProgress = false;
        }
        else if (_watchCaseProgress)
            _stepsWithoutCaseProgress++;
        var report = Observe(step, seed, SceneKey(shell), shell.Screen.ToString(), action, entered, ProgressKey(shell), CycleState(shell));
        if (report is null && _watchCaseProgress && !_reportedCaseStall && _stepsWithoutCaseProgress >= 24)
        {
            _reportedCaseStall = true;
            report = new FuzzStuckReport(seed, step, SceneKey(shell), shell.Screen.ToString(),
                _battlesInScene, _stepsWithoutCaseProgress,
                "case state did not progress after defeat while menus stayed available",
                _recent.ToList());
        }
        if (report is null && !_reportedRecoveries && _recoveriesInScene > _maxRecoveries)
        {
            _reportedRecoveries = true;
            report = new FuzzStuckReport(seed, step, SceneKey(shell), shell.Screen.ToString(),
                _battlesInScene, _stepsInScene,
                $"{_recoveriesInScene} wipe recoveries without leaving the scene",
                _recent.ToList());
        }
        return report;
    }

    static bool PartyWiped(GameShell shell)
    {
        if (shell.Party is null) return false;
        var active = shell.Party.Members.Where(member => member.Active && !member.Snapshot.Dead).ToList();
        return active.Count > 0 && active.All(member => member.Snapshot.Incapacitated);
    }

    static bool PartyStanding(GameShell shell)
    {
        if (shell.Party is null) return false;
        return shell.Party.Members.Any(member => member.Active && !member.Snapshot.Dead && !member.Snapshot.Incapacitated);
    }

    public FuzzStuckReport? Observe(int step, int seed, string scene, string screen, string action, bool battleEntry) =>
        Observe(step, seed, scene, screen, action, battleEntry, progress: null, cycleState: null);

    FuzzStuckReport? Observe(int step, int seed, string scene, string screen, string action, bool battleEntry, string? progress, string? cycleState = null)
    {
        if (scene != _scene)
        {
            _scene = scene;
            _stepsInScene = 0;
            _battlesInScene = 0;
            _recoveriesInScene = 0;
            _reportedBattles = false;
            _reportedSteps = false;
            _reportedCycle = false;
            _reportedRecoveries = false;
            _awaitingRecovery = false;
            _recent.Clear();
            _screens.Clear();
            _progress = progress;
            _cycleState = cycleState;
        }
        if (progress is not null && progress != _progress)
        {
            _progress = progress;
            _stepsInScene = 0;
            _reportedSteps = false;
        }
        if (cycleState is not null && cycleState != _cycleState)
        {
            _cycleState = cycleState;
            _screens.Clear();
            _reportedCycle = false;
        }
        _stepsInScene++;
        if (battleEntry) _battlesInScene++;
        _recent.Enqueue(action);
        while (_recent.Count > 12) _recent.Dequeue();
        _screens.Enqueue(screen);
        while (_screens.Count > 16) _screens.Dequeue();

        string? reason = null;
        if (!_reportedBattles && _battlesInScene >= _maxBattles)
        {
            _reportedBattles = true;
            reason = $"{_battlesInScene} battles without leaving the scene";
        }
        if (!_reportedSteps && _stepsInScene >= _maxStepsInScene)
        {
            _reportedSteps = true;
            var steps = $"{_stepsInScene} steps without leaving the scene";
            reason = reason is null ? steps : reason + "; " + steps;
        }
        if (!_reportedCycle && IsScreenCycle(_screens))
        {
            _reportedCycle = true;
            var cycle = "screen cycling with no other state change";
            reason = reason is null ? cycle : reason + "; " + cycle;
        }
        return reason is null ? null
            : new FuzzStuckReport(seed, step, scene, screen, _battlesInScene, _stepsInScene, reason, _recent.ToList());
    }

    static bool IsScreenCycle(Queue<string> screens)
    {
        if (screens.Count < 16) return false;
        var window = screens.ToArray();
        var a = window[0];
        var b = window[1];
        if (a == b) return false;
        for (var i = 0; i < window.Length; i++)
        {
            if (window[i] != (i % 2 == 0 ? a : b))
                return false;
        }
        return true;
    }

    public static string Describe(FuzzStuckReport report) =>
        $"seed {report.Seed} step {report.Step} scene {report.Scene} screen {report.Screen}: {report.Reason}; " +
        $"battles {report.BattleCount}, steps {report.StepsInScene}; recent: {string.Join(" | ", report.RecentActions)}";
}

/// <summary>Headless chargen walk used by probes and fuzz setups. Uses the
/// shell's own first skill/talent so it does not hard-code data ids beyond
/// the fixed wizard choices the shipped content provides.</summary>
public static class HeadlessWizard
{
    public static void Finish(GameShell shell)
    {
        shell.StartNewCampaign();
        shell.SetCharGenName("Acolyte Vale");
        if (!shell.AdvanceCharGen()) throw new FuzzGameException("wizard: name step did not advance");
        shell.SelectHomeworld("lantern_archive");
        if (!shell.AdvanceCharGen()) throw new FuzzGameException("wizard: homeworld step did not advance");
        shell.SelectBackground("archive_copyist");
        if (!shell.AdvanceCharGen()) throw new FuzzGameException("wizard: background step did not advance");
        shell.SelectCareer("case_scribe");
        if (!shell.AdvanceCharGen()) throw new FuzzGameException("wizard: career step did not advance");
        shell.SetStatMode("rolled");
        shell.RollCharacteristics();
        if (!shell.AdvanceCharGen()) throw new FuzzGameException("wizard: characteristics step did not advance");
        var gen = shell.CharGenScreen();
        shell.SelectSkill(gen.Skills[0].Id);
        shell.SelectTalent(gen.Talents[0].Id);
        if (!shell.AdvanceCharGen()) throw new FuzzGameException("wizard: skill/talent step did not advance");
        shell.RollOmenPackage();
        if (!shell.AdvanceCharGen()) throw new FuzzGameException("wizard: omen step did not advance");
        shell.SelectLoadout("enforcer_kit");
        if (!shell.AdvanceCharGen()) throw new FuzzGameException("wizard: kit step did not advance");
        if (!shell.FinishCharGen()) throw new FuzzGameException("wizard: FinishCharGen failed: " + shell.LastError);
        if (!shell.ChooseCase("take_bren_along")) throw new FuzzGameException("wizard: take_bren_along rejected: " + shell.LastError);
    }
}


/// <summary>Full state comparison for invalid actions. Rejection messages
/// (LastError and LastMessage) are excluded because a graceful rejection sets them.</summary>
public static class GameShellStateSnapshot
{
    static readonly JsonSerializerOptions Options = new()
    {
        IncludeFields = true,
        ReferenceHandler = ReferenceHandler.IgnoreCycles,
    };

    static object? Field(GameShell shell, string name)
    {
        var field = typeof(GameShell).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)
            ?? throw new FuzzHarnessException("snapshot field missing: " + name);
        return field.GetValue(shell);
    }

    public static string Capture(GameShell shell)
    {
        var rng = Field(shell, "_rng");
        var calls = rng?.GetType().GetProperty("Calls")?.GetValue(rng);
        var state = rng?.GetType().GetProperty("State")?.GetValue(rng);
        return JsonSerializer.Serialize(new
        {
            Screen = shell.Screen.ToString(),
            shell.CampaignState,
            shell.Party,
            shell.Encounter,
            shell.ForcedRoll,
            shell.ForcedTarget,
            shell.SelectedTargetId,
            Dialogue = Field(shell, "_openDialogueNpc"),
            DialogueScene = Field(shell, "_dialogueSceneId"),
            BrenDuty = shell.BrenDutyDecided,
            RandomCalls = calls,
            RandomState = state,
        }, Options);
    }
}

/// <summary>Sends invalid and wrong-screen actions directly to the game,
/// bypassing tester validation. Each probe uses an isolated shell.</summary>
public static class InvalidActionProbes
{
    const string Accepted = "invalid call was accepted (returned true)";

    // Known game bugs still open on this build. They remain in every report.
    // Any other violation, or a changed or fixed known violation, fails the
    // run. Set VESPER_FUZZ_STRICT=1 to fail on known bugs too. Remove an
    // entry when the matching game bug is fixed.
    static readonly Dictionary<string, string> KnownIssues = new(StringComparer.Ordinal);

    public static bool FailsRun(FuzzProbeResult result) =>
        result.KnownIssue
            ? result.Passed || VesperEnvironment.Get("FUZZ_STRICT") == "1"
            : !result.Passed;

    public static List<FuzzProbeResult> RunIsolated(string dataDir)
    {
        var dirs = new List<string>();
        var index = 0;
        try
        {
            return RunAll(() =>
            {
                var dir = Path.Combine(Path.GetTempPath(), "vesperinquest-probes-" + Guid.NewGuid().ToString("N"));
                dirs.Add(dir);
                return new GameShell(dataDir, 9000 + index++, dir);
            });
        }
        finally
        {
            foreach (var dir in dirs)
            {
                try { Directory.Delete(dir, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            }
        }
    }

    public static string Describe(FuzzProbeResult result) =>
        $"{result.Name}: {result.Category} {result.Detail.Split('\n')[0]}";

    public static List<FuzzProbeResult> RunAll(Func<GameShell> shellFactory)
    {
        var results = new List<FuzzProbeResult>();

        void Probe(string name, Func<GameShell, bool> attempt, Action<GameShell>? setup = null)
        {
            var shell = shellFactory();
            try
            {
                HeadlessWizard.Finish(shell);
                setup?.Invoke(shell);
                var before = GameShellStateSnapshot.Capture(shell);
                FuzzProbeResult result;
                try
                {
                    var accepted = attempt(shell);
                    var after = GameShellStateSnapshot.Capture(shell);
                    if (accepted)
                        result = new(name, false, Accepted);
                    else if (before != after)
                        result = new(name, false, $"rejected but state changed\n  before: {before}\n  after:  {after}");
                    else
                        result = new(name, true, "rejected gracefully; state unchanged");
                }
                catch (Exception ex)
                {
                    var kind = ex is FuzzHarnessException ? FuzzErrorKind.Harness : FuzzErrorKind.Game;
                    result = new(name, false, $"unhandled {ex.GetType().Name}: {ex.Message}", SetupError: kind == FuzzErrorKind.Harness);
                }
                if (KnownIssues.TryGetValue(name, out var known) && !result.SetupError)
                {
                    if (result.Passed)
                        result = result with { KnownIssue = true, Detail = "known issue no longer reproduces; remove it from KnownIssues" };
                    else if (result.Detail == known)
                        result = result with { KnownIssue = true };
                }
                results.Add(result);
            }
            catch (Exception ex)
            {
                var kind = FuzzErrorClassifier.Classify(ex);
                results.Add(new FuzzProbeResult(name, false,
                    $"PROBE SETUP {(kind == FuzzErrorKind.Harness ? "(harness)" : "(game)")} {ex.GetType().Name}: {ex.Message}",
                    SetupError: kind == FuzzErrorKind.Harness));
            }
        }

        static void CampaignBattle(GameShell shell)
        {
            foreach (var id in new[] { "depart_for_pier_nine", "demand_escort", "go_warehouse_loud", "force_warehouse" })
            {
                shell.ForcedRoll = 1;
                if (!shell.ChooseCase(id))
                    throw new FuzzGameException($"probe setup: {id} rejected: {shell.LastError}");
            }
            shell.ForcedRoll = null;
            if (shell.Screen != ShellScreen.Battle)
                throw new FuzzGameException("probe setup: campaign battle did not start");
        }

        Probe("unknown_choice_id", shell => shell.ChooseCase("zz_no_such_choice"));
        Probe("empty_choice_id", shell => shell.ChooseCase(""));
        Probe("null_choice_id", shell => shell.ChooseCase(null!));
        Probe("unknown_travel_choice", shell => shell.ChooseCase("travel:zz_no_such_room"));
        Probe("unknown_npc_dialogue", shell => shell.ChooseCase("dialogue:open:Zz Unknown Person"));
        Probe("unknown_npc_on_hub", shell => shell.ChooseCase("dialogue:open:Zz Unknown Person"), shell => shell.OpenHub());
        Probe("unknown_npc_in_battle", shell => shell.ChooseCase("dialogue:open:Zz Unknown Person"), CampaignBattle);
        Probe("close_dialogue_in_battle", shell => shell.ChooseCase("dialogue:close"), CampaignBattle);
        Probe("unknown_reroll", shell => shell.ChooseCase("reroll:zz_no_such_choice"));
        Probe("stale_choice_after_scene_change", shell => shell.ChooseCase("ask_why_pier_nine"),
            shell =>
            {
                if (!shell.ChooseCase("dialogue:open:Magister Ivelle")
                    || !shell.Case().Choices.Any(choice => choice.Id == "ask_why_pier_nine"))
                    throw new FuzzGameException("probe setup: original dialogue choice was not offered");
                if (!shell.ChooseCase("depart_for_pier_nine"))
                    throw new FuzzGameException("probe setup: travel to Pier Nine rejected: " + shell.LastError);
                if (shell.Case().SceneId != "pier_nine")
                    throw new FuzzGameException("probe setup: scene did not change to Pier Nine");
            });
        Probe("case_choice_on_hub", shell => shell.ChooseCase("depart_for_pier_nine"), shell => shell.OpenHub());
        Probe("case_choice_on_loadout", shell => shell.ChooseCase("depart_for_pier_nine"), shell => shell.OpenLoadout());
        Probe("case_choice_in_battle", shell => shell.ChooseCase("infiltrate_stacks"), CampaignBattle);
        Probe("case_choice_in_skirmish", shell => shell.ChooseCase("depart_for_pier_nine"), shell => shell.QuickSkirmish());
        Probe("board_click_on_case", shell => shell.ClickTile(0, 0));
        Probe("board_select_on_case", shell => shell.SelectTarget("zz_no_such_unit"));
        Probe("board_attack_on_case", shell => shell.Attack("zz_no_such_unit"));
        Probe("battle_action_on_case", shell => shell.EndTurn());
        Probe("board_click_on_hub", shell => shell.ClickTile(0, 0), shell => shell.OpenHub());
        Probe("battle_action_on_hub", shell => shell.EndTurn(), shell => shell.OpenHub());
        Probe("unknown_target_in_battle", shell => shell.SelectTarget("zz_no_such_unit"), CampaignBattle);
        Probe("unknown_attack_target_in_battle", shell => shell.Attack("zz_no_such_unit"), CampaignBattle);
        Probe("unknown_weapon", shell => shell.EquipWeapon(LeadId(shell), "zz_no_such_weapon"), shell => shell.OpenLoadout());
        Probe("unknown_consumable", shell => shell.UseConsumable(LeadId(shell), "zz_no_such_item"), shell => shell.OpenLoadout());
        Probe("unknown_armour", shell => shell.EquipArmourPiece(LeadId(shell), "zz_no_such_armour"), shell => shell.OpenLoadout());
        Probe("unknown_member", shell => shell.EquipWeapon("zz_no_such_member", "enforcer_rifle"), shell => shell.OpenLoadout());
        return results;
    }

    /// <summary>Sends one unknown action to the shell currently being fuzzed.
    /// Only checks that are known to be safe use this path; known game bugs
    /// are exercised on isolated shells.</summary>
    public static void ProbeLive(GameShell shell, FuzzReportData report, int step, int seed)
    {
        var leader = shell.Party?.Members.FirstOrDefault()?.Id;
        var probes = new List<(string Name, Func<bool> Act)>
        {
            ("unknown_choice_id", () => shell.ChooseCase("zz_fuzz_unknown_choice")),
            ("unknown_travel_choice", () => shell.ChooseCase("travel:zz_no_such_room")),
        };
        if (leader is not null)
            probes.Add(("unknown_weapon", () => shell.EquipWeapon(leader, "zz_no_such_weapon")));
        if (shell.Screen == ShellScreen.Battle)
            probes.Add(("unknown_target", () => shell.SelectTarget("zz_no_such_unit")));

        var (name, act) = probes[(step / 10) % probes.Count];
        string before;
        try { before = GameShellStateSnapshot.Capture(shell); }
        catch (Exception ex)
        {
            report.RecordError(ex, step, seed, shell.Screen.ToString(), FuzzErrorKind.Harness);
            return;
        }
        try
        {
            var accepted = act();
            var after = GameShellStateSnapshot.Capture(shell);
            if (accepted || before != after)
                report.RecordError(new FuzzGameException(
                    $"invalid probe {name}: " + (accepted ? "accepted" : "changed game state")),
                    step, seed, shell.Screen.ToString(), FuzzErrorKind.Game);
        }
        catch (Exception ex)
        {
            report.RecordError(ex, step, seed, shell.Screen.ToString(), FuzzErrorKind.Game);
        }
    }

    static string LeadId(GameShell shell) =>
        shell.Party?.Members.FirstOrDefault()?.Id
        ?? throw new FuzzHarnessException("probe setup: no retinue after chargen");
}

/// <summary>Validated ID-based actions for fuzzing. Invalid targets are
/// logged and skipped before anything is sent to the game.</summary>
public sealed class ValidatedActions
{
    readonly GameShell _shell;
    readonly Action<string, string> _skip;

    public ValidatedActions(GameShell shell, Action<string, string> skip)
    {
        _shell = shell;
        _skip = skip;
    }

    bool Skip(string target, string reason)
    {
        _skip(target, reason);
        return false;
    }

    public bool Choose(string? choiceId, string? expectedScene = null)
    {
        var target = $"choice '{choiceId}'";
        if (_shell.Screen != ShellScreen.Case) return Skip(target, $"wrong screen: {_shell.Screen}");
        var view = _shell.Case();
        if (expectedScene is not null && expectedScene != view.SceneId)
            return Skip(target, $"stale: chosen for scene {expectedScene}, now in {view.SceneId}");
        var choice = view.Choices.FirstOrDefault(c => c.Id == choiceId);
        if (choice is null) return Skip(target, $"not available in scene {view.SceneId}");
        if (!choice.Enabled) return Skip(target, "choice is disabled");
        return _shell.ChooseCase(choice.Id);
    }

    public bool OpenNpc(string? npcId, IEnumerable<(string Id, string Name)> npcs)
    {
        var target = $"NPC '{npcId}'";
        if (_shell.Screen != ShellScreen.Case) return Skip(target, $"wrong screen: {_shell.Screen}");
        var matches = npcs.Where(n => n.Id == npcId).ToList();
        if (matches.Count == 0) return Skip(target, "NPC is not present in the current scene");
        return _shell.ChooseCase("dialogue:open:" + matches[0].Name);
    }

    public bool Travel(string? roomId, string? expectedScene = null)
    {
        var target = $"room '{roomId}'";
        if (_shell.Screen != ShellScreen.Case) return Skip(target, $"wrong screen: {_shell.Screen}");
        var view = _shell.Case();
        if (expectedScene is not null && expectedScene != view.SceneId)
            return Skip(target, $"stale: travel chosen for scene {expectedScene}, now in {view.SceneId}");
        var choice = view.Choices.FirstOrDefault(c => c.Travels && c.Destination == roomId && c.Enabled);
        if (choice is null) return Skip(target, $"no available route from scene {view.SceneId}");
        return _shell.ChooseCase(choice.Id);
    }

    public bool UseItem(string? memberId, string? itemId)
    {
        var target = $"item '{itemId}'";
        if (_shell.Screen != ShellScreen.Loadout) return Skip(target, $"wrong screen: {_shell.Screen}");
        var member = memberId is null ? null : _shell.Party?.MemberById(memberId);
        if (member is null) return Skip(target, $"unknown retinue member '{memberId}'");
        var usable = _shell.Loadout();
        if (usable.MemberId != member.Id) return Skip(target, "loadout now shows another retinue member");
        if (!usable.Consumables.Any(c => c.Id == itemId && c.Enabled))
            return Skip(target, "item is not an available consumable");
        return _shell.UseConsumable(member.Id, itemId!);
    }

    public bool SelectBattleTarget(string? unitId)
    {
        var target = $"battle target '{unitId}'";
        if (_shell.Screen != ShellScreen.Battle) return Skip(target, $"wrong screen: {_shell.Screen}");
        if (unitId is null || !_shell.Battle().Roster.Any(r => r.UnitId == unitId && r.Alive))
            return Skip(target, "unit is not alive in the current battle");
        return _shell.SelectTarget(unitId);
    }
}

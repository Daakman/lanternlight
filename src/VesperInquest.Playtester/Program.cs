using System.Text;
using VesperInquest.Core;
using VesperInquest.Playtester;

var seed = 42;
var auto = false;
var checkGolden = false;
var writeGolden = false;
var fuzz = false;
var fuzzSteps = 200;
var fuzzSeeds = 1;
var caseLimit = 1;
for (var i = 0; i < args.Length; i++)
{
    switch (args[i])
    {
        case "--auto-transcript":
            auto = true;
            break;
        case "--check-golden":
            checkGolden = true;
            break;
        case "--write-golden":
            writeGolden = true;
            break;
        case "--fuzz":
            fuzz = true;
            break;
        case "--fuzz-seeds":
            if (i + 1 >= args.Length || !int.TryParse(args[++i], out var seedCount) || seedCount < 1)
            {
                Console.Error.WriteLine("error: --fuzz-seeds requires a positive integer");
                return 1;
            }
            fuzzSeeds = seedCount;
            break;
        case "--steps":
            if (i + 1 >= args.Length || !int.TryParse(args[++i], out var stepCount) || stepCount < 1)
            {
                Console.Error.WriteLine("error: --steps requires a positive integer");
                return 1;
            }
            fuzzSteps = stepCount;
            break;
        case "--seed" when i + 1 < args.Length && int.TryParse(args[++i], out var parsed):
            seed = parsed;
            break;
        case "--cases":
            if (i + 1 >= args.Length || !int.TryParse(args[++i], out var cases))
            {
                Console.Error.WriteLine("error: --cases requires an integer from 1 to 3");
                return 1;
            }
            caseLimit = Math.Clamp(cases, 1, 3);
            break;
        case "--help":
        case "-h":
            PrintHelp();
            return 0;
    }
}

var dataDir = FindDataDir();
if (fuzz)
{
    if (auto || checkGolden || writeGolden)
    {
        Console.Error.WriteLine("error: --fuzz cannot be combined with transcript modes");
        return 1;
    }
    return FuzzRunner.Run(dataDir, seed, fuzzSteps, fuzzSeeds);
}
var saveDir = Path.Combine(Path.GetTempPath(), "vesperinquest-playtester-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(saveDir);
try
{
    // The golden transcript is always the seed 42 walk, whatever --seed says.
    if (checkGolden || writeGolden) seed = 42;
    var shell = new GameShell(dataDir, seed, saveDir);
    if (checkGolden) return RunGoldenCheck(shell);
    if (writeGolden) return RunWriteGolden(shell);
    return auto ? RunAutoTranscript(shell, seed, caseLimit) : RunInteractive(shell);
}
finally
{
    try { Directory.Delete(saveDir, true); } catch { /* temp dir */ }
}

static int RunInteractive(GameShell shell)
{
    var report = new VesperInquest.TestSupport.FuzzReportData();
    var step = 0;
    while (true)
    {
        string screen;
        List<PlayerScreen.ActionItem> actions;
        try
        {
            screen = PlayerScreen.Render(shell, out actions);
        }
        catch (Exception ex)
        {
            var error = report.RecordError(ex, step, shell.Seed, shell.Screen.ToString());
            var label = error.Kind == VesperInquest.TestSupport.FuzzErrorKind.Harness ? "HARNESS ERROR" : "GAME ERROR";
            Console.Error.WriteLine($"{label} step {step} seed {shell.Seed} screen {shell.Screen} {error.ExceptionType}: {error.Message}");
            return 1;
        }
        Console.Write(screen);
        if (actions.Count == 0)
        {
            Console.WriteLine("No actions remain.");
            return 0;
        }
        Console.Write("Choose a number (or q to quit): ");
        var line = Console.ReadLine();
        if (line is null || line.Trim().Equals("q", StringComparison.OrdinalIgnoreCase))
            return 0;
        if (!int.TryParse(line.Trim(), out var index) || index < 1 || index > actions.Count)
        {
            Console.WriteLine("Enter one of the numbered actions.");
            continue;
        }
        var skipsBefore = report.Skips.Count;
        var errorsBefore = report.HarnessErrors.Count + report.GameErrors.Count;
        ActionGuard.Apply(shell, actions[index - 1], report, step++, seed: shell.Seed);
        if (report.Skips.Count > skipsBefore)
            Console.WriteLine("Skipped: " + report.Skips[^1].Reason);
        if (report.HarnessErrors.Count + report.GameErrors.Count > errorsBefore)
        {
            var harnessErrors = report.HarnessErrors.Where(e => e.Step == step - 1).ToList();
            var gameErrors = report.GameErrors.Where(e => e.Step == step - 1).ToList();
            foreach (var error in harnessErrors)
                Console.Error.WriteLine($"HARNESS ERROR step {error.Step} seed {error.Seed} screen {error.Screen} {error.ExceptionType}: {error.Message}");
            foreach (var error in gameErrors)
                Console.Error.WriteLine($"GAME ERROR step {error.Step} seed {error.Seed} screen {error.Screen} {error.ExceptionType}: {error.Message}");
            return 1;
        }
        Console.WriteLine();
    }
}

static int RunAutoTranscript(GameShell shell, int seed, int caseLimit)
{
    string transcript;
    try
    {
        transcript = BuildAutoTranscript(shell, seed, caseLimit);
    }
    catch (Exception ex)
    {
        var label = VesperInquest.TestSupport.FuzzErrorClassifier.Classify(ex) == VesperInquest.TestSupport.FuzzErrorKind.Harness
            ? "HARNESS ERROR" : "GAME ERROR";
        Console.Error.WriteLine($"{label} auto-transcript seed {seed} screen {shell.Screen} {ex.GetType().Name}: {ex.Message}");
        Console.Error.WriteLine(ex.StackTrace);
        return 1;
    }
    WriteTranscript(transcript);
    return 0;
}

static int RunGoldenCheck(GameShell shell)
{
    // The golden transcript is always the seed 42, three-case walk.
    var actual = TranscriptBytes(BuildAutoTranscript(shell, 42, 3));
    if (actual.Contains((byte)'\r'))
    {
        Console.Error.WriteLine("playtester transcript is not LF-only");
        return 1;
    }
    var goldenPath = GoldenPath();
    if (!File.Exists(goldenPath))
    {
        Console.Error.WriteLine("missing golden transcript: tests/golden/emberreach_seed42_cases3.txt");
        return 1;
    }
    var expected = File.ReadAllBytes(goldenPath);
    if (expected.Contains((byte)'\r'))
    {
        Console.Error.WriteLine("golden transcript contains CR bytes; expected LF-only file");
        return 1;
    }
    if (expected.SequenceEqual(actual))
    {
        Console.WriteLine("golden transcript ok");
        return 0;
    }
    Console.Error.WriteLine("golden transcript mismatch");
    ReportLineDiff(expected, actual);
    Console.Error.WriteLine("Update tests/golden/emberreach_seed42_cases3.txt only for deliberate gameplay changes, never during a refactor.");
    return 1;
}

static int RunWriteGolden(GameShell shell)
{
    // The golden transcript is always the seed 42, three-case walk.
    var actual = TranscriptBytes(BuildAutoTranscript(shell, 42, 3));
    if (actual.Contains((byte)'\r'))
    {
        Console.Error.WriteLine("playtester transcript is not LF-only");
        return 1;
    }
    var goldenPath = GoldenPath();
    Directory.CreateDirectory(Path.GetDirectoryName(goldenPath)!);
    File.WriteAllBytes(goldenPath, actual);
    Console.WriteLine($"wrote tests/golden/emberreach_seed42_cases3.txt ({actual.Length} bytes)");
    return 0;
}

static string GoldenPath() =>
    Path.Combine(FindRepoRoot(), "tests", "golden", "emberreach_seed42_cases3.txt");

static void ReportLineDiff(byte[] expectedBytes, byte[] actualBytes)
{
    var expected = SplitLines(Encoding.UTF8.GetString(expectedBytes));
    var actual = SplitLines(Encoding.UTF8.GetString(actualBytes));
    var prefix = 0;
    while (prefix < expected.Count && prefix < actual.Count && expected[prefix] == actual[prefix]) prefix++;
    var suffix = 0;
    while (suffix < expected.Count - prefix && suffix < actual.Count - prefix
           && expected[expected.Count - 1 - suffix] == actual[actual.Count - 1 - suffix]) suffix++;
    var context = 3;
    var start = Math.Max(0, prefix - context);
    var expectedEnd = Math.Min(expected.Count, expected.Count - suffix + context);
    var actualEnd = Math.Min(actual.Count, actual.Count - suffix + context);
    Console.Error.WriteLine("--- tests/golden/emberreach_seed42_cases3.txt");
    Console.Error.WriteLine("+++ playtester transcript");
    Console.Error.WriteLine($"@@ -{start + 1},{expectedEnd - start} +{start + 1},{actualEnd - start} @@");
    for (var i = start; i < prefix; i++) Console.Error.WriteLine(" " + expected[i]);
    for (var i = prefix; i < expected.Count - suffix; i++) Console.Error.WriteLine("-" + expected[i]);
    for (var i = prefix; i < actual.Count - suffix; i++) Console.Error.WriteLine("+" + actual[i]);
    for (var i = expected.Count - suffix; i < expectedEnd; i++) Console.Error.WriteLine(" " + expected[i]);
    if (prefix == expected.Count && prefix == actual.Count)
        Console.Error.WriteLine("(transcripts differ only in line endings or trailing newline)");
}

static List<string> SplitLines(string text)
{
    var lines = text.Split('\n').ToList();
    if (lines.Count > 0 && lines[^1].Length == 0) lines.RemoveAt(lines.Count - 1);
    return lines;
}

static string BuildAutoTranscript(GameShell shell, int seed, int caseLimit)
{
    // Golden transcripts must be byte-identical on Linux and Windows:
    // UTF-8 without BOM, LF line endings, and no machine-specific paths.
    var transcript = new StringWriter { NewLine = "\n" };
    transcript.WriteLine("# Vesper Inquest blind playtest transcript");
    transcript.WriteLine();
    transcript.WriteLine($"Seed: {seed}");
    transcript.WriteLine($"Cases: {caseLimit}");
    transcript.WriteLine();

    void Dump(string heading)
    {
        var screen = Lf(PlayerScreen.Render(shell, out _));
        transcript.WriteLine("## " + heading);
        transcript.WriteLine();
        transcript.WriteLine("```");
        transcript.Write(screen);
        transcript.WriteLine("```");
        transcript.WriteLine();
    }

    bool Pick(string heading, Func<PlayerScreen.ActionItem, bool> match, string fallbackContains = "")
    {
        Dump(heading);
        PlayerScreen.Render(shell, out var actions);
        var chosen = actions.FirstOrDefault(action => match(action))
                     ?? actions.FirstOrDefault(action => fallbackContains.Length > 0 && action.Label.Contains(fallbackContains, StringComparison.OrdinalIgnoreCase));
        if (chosen is null)
            throw new InvalidOperationException($"auto-transcript could not find an action on {heading}. Available: {string.Join(" | ", actions.Select(a => a.Label))}");
        transcript.WriteLine($"Chosen: {chosen.Label}");
        transcript.WriteLine();
        ActionGuard.ApplyStrict(shell, chosen);
        return true;
    }

    Dump("Title");
    Pick("Title — start campaign", action => action.Label.Contains("Start New Emberreach"));
    Pick("Character Creation — name", action => action.Label.Contains("Acolyte Vale"));
    Pick("Character Creation — homeworld", action => action.Label.Contains("Lantern Archive"));
    Pick("Character Creation — background", action => action.Label.Contains("Archive Copyist"));
    Pick("Character Creation — career", action => action.Label.Contains("Case-Scribe"));
    Pick("Character Creation — characteristics", action => action.Label.Contains("Roll characteristics"));
    Pick("Character Creation — skill and talent", action => action.Label.Contains(" and "));
    Pick("Character Creation — omen", action => action.Label.Contains("Roll wounds"));
    Pick("Character Creation — starting equipment", action => action.Label.Contains("Enforcer kit"));
    Pick("Character Creation — retinue", action => action.Label.Contains("Begin the Emberreach"));

    Dump("Magister's Study");
    Pick("Magister's Study — speak", action => action.Label.Contains("Speak with Magister Ivelle"));
    Pick("Dialogue — ask a question", action => action.Label.StartsWith("Ask "));
    Dump("Dialogue — Ivelle's answer");
    Pick("Dialogue — step back", action => action.Label.Contains("Step back"));
    Pick("Magister's Study — Acolyte Bren", action => action.Label.Contains("come with you"), "Acolyte Bren");

    Pick("Case — open Safe House", action => action.Label == "Safe House");
    Dump("Safe House");
    Pick("Safe House — inspect loadout", action => action.Label == "Inspect Loadout");
    Dump("Loadout from Safe House");
    Pick("Loadout — return", action => action.Label.Contains("Return"));
    Pick("Safe House — spend experience", action => action.Label == "Spend Experience");
    Dump("Spend Experience");
    Pick("Spend Experience — return", action => action.Label.Contains("Return"));
    Pick("Safe House — leave", action => action.Label.Contains("Leave the Safe House"));
    Dump("Returned to the Magister's Study");

    Pick("Case — inspect loadout", action => action.Label == "Inspect Loadout");
    Dump("Loadout from Case");
    Pick("Loadout — return to case", action => action.Label.Contains("Return"));

    WalkCase(shell, transcript, Dump, Pick, fight: true);
    if (shell.Screen == ShellScreen.Hub && caseLimit >= 2)
    {
        Dump("Downtime after case 1");
        Pick("Safe House — assign recuperate", action => action.Label.Contains("Assign remaining"));
        Pick("Safe House — resolve cycle", action => action.Label.Contains("Resolve Cycle"));
        WalkCase(shell, transcript, Dump, Pick, fight: false);
    }
    if (shell.Screen == ShellScreen.Hub && caseLimit >= 3)
    {
        Dump("Downtime after case 2");
        Pick("Safe House — assign recuperate", action => action.Label.Contains("Assign remaining"));
        Pick("Safe House — resolve cycle", action => action.Label.Contains("Resolve Cycle"));
        WalkCase(shell, transcript, Dump, Pick, fight: false);
    }

    Dump("Final screen");
    return Lf(transcript.ToString());
}

static string Lf(string text) => text.Replace("\r\n", "\n").Replace('\r', '\n');

static void WriteTranscript(string text)
{
    var bytes = TranscriptBytes(text);
    using var stdout = Console.OpenStandardOutput();
    stdout.Write(bytes, 0, bytes.Length);
    stdout.Flush();
}

static byte[] TranscriptBytes(string text) =>
    new UTF8Encoding(encoderShouldEmitUTF8Identifier: false).GetBytes(Lf(text));

static void WalkCase(GameShell shell, StringWriter transcript, Action<string> dump, Func<string, Func<PlayerScreen.ActionItem, bool>, string, bool> pick, bool fight)
{
    var guard = 0;
    var fought = false;
    while (shell.Screen is ShellScreen.Case or ShellScreen.Battle or ShellScreen.Loadout && guard++ < 160)
    {
        if (shell.Screen == ShellScreen.Battle)
        {
            dump("Tactical Grid");
            if (shell.Battle().PendingReaction)
            {
                pick("Tactical Grid — reaction", action => action.Label.StartsWith("Dodge") || action.Label.StartsWith("Take the Hit"), "Take the Hit");
                dump("Tactical Grid — after reaction");
            }
            if (shell.Battle().Status == "active" && shell.Battle().PlayerTurn && !shell.Battle().PendingReaction)
            {
                var foe = shell.Battle().Roster.FirstOrDefault(row => row.IsFoe && row.Alive);
                if (foe is not null)
                {
                    shell.SelectTarget(foe.UnitId);
                    transcript.WriteLine("Chosen: Attack [Half]");
                    transcript.WriteLine();
                    shell.Attack(foe.UnitId);
                    dump("Tactical Grid — after attack");
                }
            }
            if (shell.Encounter is { Status: "active" })
            {
                transcript.WriteLine("Chosen: fight through to a decision");
                transcript.WriteLine();
                shell.AutoFight();
            }
            dump("Tactical Grid — battle decided");
            if (shell.Screen == ShellScreen.Battle)
            {
                pick("Tactical Grid — return", action => action.Label.Contains("Return"), "Return");
                fought = true;
            }
            continue;
        }

        if (shell.Screen != ShellScreen.Case) break;
        if (shell.CampaignState?.Phase != "case") break;
        var view = shell.Case();
        dump("Case — " + view.SceneTitle);
        if (view.PendingReroll)
        {
            pick("Case — lantern-spark reroll", action => action.Label.Contains("Lantern-Spark"), "reroll");
            continue;
        }
        if (view.PendingEncounter)
        {
            if (!shell.EnterPendingEncounter())
            {
                dump("Case — confrontation blocked");
                break;
            }
            continue;
        }
        if (view.InDialogue)
        {
            PlayerScreen.Render(shell, out var dialogueActions);
            var question = dialogueActions.FirstOrDefault(action =>
                !action.Label.Contains("Step back")
                && action.Label is not "Inspect Loadout" and not "Safe House" and not "Save Game");
            if (question is null)
            {
                pick("Dialogue — step back", action => action.Label.Contains("Step back"), "Step back");
            }
            else
            {
                shell.ForcedRoll = 1;
                pick("Dialogue — ask", action => action.Label == question.Label, question.Label);
            }
            continue;
        }
        if (view.Completed)
        {
            pick("Case ending — continue", action => action.Label.Contains("Continue to the Safe House"), "Continue");
            break;
        }

        PlayerScreen.Render(shell, out var actions);
        static bool Meta(PlayerScreen.ActionItem action) =>
            action.Label is "Inspect Loadout" or "Safe House" or "Save Game"
            || action.Label.Contains("Speak with")
            || action.Label.Contains("Acolyte Bren")
            || action.Label.Contains("Step back");
        static bool Returning(PlayerScreen.ActionItem action) =>
            action.Label.Contains("Return to") || action.Label.Contains("Climb back") || action.Label.Contains("Withdraw");
        var story = actions.Where(action => !Meta(action)).ToList();
        PlayerScreen.ActionItem? next = null;
        if (fight && !fought)
        {
            next = story.FirstOrDefault(action =>
                action.Label.Contains("Kick the warehouse") || action.Label.Contains("Break the hymn") || action.Label.Contains("Break the circle"));
        }
        next ??= story.FirstOrDefault(action =>
            !action.Label.Contains("[Travel →") && !Returning(action)
            && !action.Label.Contains("Storm the barge")
            && !action.Label.Contains("by force")
            && (fight || !IsFightChoice(action.Label)));
        next ??= story.FirstOrDefault(action =>
            !action.Label.Contains("[Travel →") && !Returning(action)
            && (fight || !IsFightChoice(action.Label)));
        next ??= story.FirstOrDefault(action => action.Label.Contains("[Travel →") && !Returning(action));
        next ??= story.FirstOrDefault(action => fight || !IsFightChoice(action.Label));
        next ??= story.FirstOrDefault();
        if (next is null) break;
        transcript.WriteLine("Chosen: " + next.Label);
        transcript.WriteLine();
        shell.ForcedRoll = 1;
        ActionGuard.ApplyStrict(shell, next);
        if (shell.Screen == ShellScreen.Hub) break;
        if (shell.Screen == ShellScreen.Epilogue) break;
    }
}

static bool IsFightChoice(string label) =>
    label.Contains("Kick the warehouse")
    || label.Contains("Kick the ossuary")
    || label.Contains("Kick the exchange")
    || label.Contains("Break the hymn")
    || label.Contains("Break the circle")
    || label.Contains("Break the choir-master")
    || label.Contains("Break the outer door")
    || label.Contains("Break the vault watch")
    || label.Contains("Put down the husks")
    || label.Contains("Storm the barge")
    || label.Contains("Storm the loft")
    || label.Contains("Storm the vault")
    || label.Contains("by force")
    || label.Contains("take the floor");

static void PrintHelp()
{
    Console.WriteLine("Vesper Inquest blind playtester");
    Console.WriteLine("  dotnet run --project src/VesperInquest.Playtester");
    Console.WriteLine("  dotnet run --project src/VesperInquest.Playtester -- --auto-transcript --seed 42");
    Console.WriteLine("  dotnet run --project src/VesperInquest.Playtester -- --auto-transcript --seed 42 --cases 3");
    Console.WriteLine("  dotnet run --project src/VesperInquest.Playtester -- --check-golden");
    Console.WriteLine("  dotnet run --project src/VesperInquest.Playtester -- --write-golden");
    Console.WriteLine("  dotnet run --project src/VesperInquest.Playtester -- --fuzz --seed 42 --fuzz-seeds 8 --steps 200");
    Console.WriteLine("Interactive mode prints only the player-facing screen and numbered actions.");
    Console.WriteLine("Auto-transcript walks chargen, the Magister's Study, Safe House, Loadout, and up to three Emberreach cases.");
    Console.WriteLine("--fuzz runs random valid actions plus deliberate invalid and wrong-screen probes, reporting skips, harness errors, game errors, and stuck runs; it exits nonzero on harness errors, game errors, or stuck runs.");
    Console.WriteLine("--steps N sets the number of fuzz steps per seed (default 200). --fuzz-seeds N sets the number of seeds (default 1). Known game bugs are reported; LANTERNFALL_FUZZ_STRICT=1 makes them fail too.");
    Console.WriteLine("--cases N selects how many cases to walk (clamped to 1–3). Default is 1.");
    Console.WriteLine("--check-golden compares the seed 42, three-case transcript byte for byte with tests/golden/emberreach_seed42_cases3.txt.");
    Console.WriteLine("--write-golden overwrites that golden file with the current transcript (deliberate gameplay changes only).");
}

static string FindRepoRoot()
{
    var dir = new DirectoryInfo(AppContext.BaseDirectory);
    while (dir is not null)
    {
        if (File.Exists(Path.Combine(dir.FullName, "data", "characteristics.json")))
            return dir.FullName;
        dir = dir.Parent;
    }
    var cwd = new DirectoryInfo(Directory.GetCurrentDirectory());
    while (cwd is not null)
    {
        if (File.Exists(Path.Combine(cwd.FullName, "data", "characteristics.json")))
            return cwd.FullName;
        cwd = cwd.Parent;
    }
    throw new FileNotFoundException("could not locate data/characteristics.json");
}

static string FindDataDir() => Path.Combine(FindRepoRoot(), "data");

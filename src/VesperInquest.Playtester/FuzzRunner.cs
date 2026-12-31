using VesperInquest.Core;
using VesperInquest.TestSupport;

namespace VesperInquest.Playtester;

/// <summary>Headless fuzz mode. Existing transcript and golden modes do not use this runner.</summary>
static class FuzzRunner
{
    public static int Run(string dataDir, int seed, int steps, int seedCount)
    {
        var report = new FuzzReportData();
        try
        {
            foreach (var probe in InvalidActionProbes.RunIsolated(dataDir))
            {
                report.Probes.Add(probe);
                Console.WriteLine("PROBE " + InvalidActionProbes.Describe(probe));
            }
            for (var i = 0; i < seedCount; i++)
                RunWalk(dataDir, unchecked(seed + 17 * i), steps, report);
        }
        catch (Exception ex)
        {
            report.RecordError(ex, 0, seed, "startup");
        }

        foreach (var skip in report.Skips)
            Console.WriteLine($"SKIP step {skip.Step} seed {skip.Seed} screen {skip.Screen}: {skip.Target} ({skip.Reason})");
        foreach (var error in report.HarnessErrors)
            Console.WriteLine($"HARNESS ERROR step {error.Step} seed {error.Seed} screen {error.Screen} {error.ExceptionType}: {error.Message}");
        foreach (var error in report.GameErrors)
            Console.WriteLine($"GAME ERROR step {error.Step} seed {error.Seed} screen {error.Screen} {error.ExceptionType}: {error.Message}\n{error.StackTrace}");
        foreach (var stuck in report.StuckReports)
            Console.WriteLine("STUCK " + StuckDetector.Describe(stuck));
        Console.WriteLine($"fuzz summary: seeds {seedCount}, steps per seed {steps}, skips {report.Skips.Count}, " +
            $"harness errors {report.HarnessErrorCount}, game errors {report.GameErrorCount}, " +
            $"stuck reports {report.StuckReports.Count}, probes {report.Probes.Count(p => p.Passed)}/{report.Probes.Count} passed, " +
            $"known game bugs {report.Probes.Count(p => p.KnownIssue && !p.Passed)}");
        return report.HasFailures ? 1 : 0;
    }

    static void RunWalk(string dataDir, int seed, int steps, FuzzReportData report)
    {
        var saveDir = Path.Combine(Path.GetTempPath(), "vesperinquest-playtester-fuzz-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(saveDir);
        try
        {
            var shell = new GameShell(dataDir, seed, saveDir);
            var rng = new Random(seed);
            var detector = new StuckDetector();
            detector.Initialize(shell);
            var consecutiveHarnessErrors = 0;
            var consecutiveDefeats = 0;
            var sawDefeat = false;
            var failedForward = 0;
            var progressScene = StuckDetector.SceneKey(shell);

            for (var step = 0; step < steps; step++)
            {
                var start = shell.Screen;
                var description = "no action";
                try
                {
                    PlayerScreen.Render(shell, out var actions);
                    if (actions.Count == 0)
                    {
                        Console.WriteLine($"fuzz seed {seed} step {step}: no actions remain on {shell.Screen}");
                        break;
                    }

                    if (step % 7 == 3)
                        InvalidActionProbes.ProbeLive(shell, report, step, seed);
                    if (report.GameErrors.Count > 0 && IsCurrent(report, step, seed)) break;

                    if (step % 13 == 5)
                    {
                        ActionGuard.ApplyRequested(shell, actions, "zz_no_such_action", report, step, seed);
                        var validated = new ValidatedActions(shell,
                            (target, reason) => report.RecordSkip(step, seed, shell.Screen.ToString(), target, reason));
                        switch ((step / 13) % 3)
                        {
                            case 0: validated.Choose("zz_no_such_choice"); break;
                            case 1: validated.Travel("zz_no_such_room"); break;
                            default: validated.UseItem(shell.Party?.Members.FirstOrDefault()?.Id, "zz_no_such_item"); break;
                        }
                    }

                    var chosen = PickAction(shell, actions, rng, consecutiveDefeats, step);
                    description = $"step {step} {start}: {chosen.Label}";
                    var applied = ActionGuard.Apply(shell, chosen, report, step, seed);
                    if (chosen.Label == "Enter the confrontation")
                    {
                        var standing = shell.Party?.Members.Any(member => member.Active && !member.Snapshot.Dead && !member.Snapshot.Incapacitated) == true;
                        if (shell.Screen == ShellScreen.Battle)
                            failedForward = 0;
                        else if (standing && (!applied || shell.CampaignState?.CaseState?.PendingEncounter is not null))
                        {
                            failedForward++;
                            detector.NoteFailedForward();
                        }
                    }

                    // Reuse the same action after the game changed context.
                    // Only send a stale action to the guard, never repeat a still-valid action.
                    if (ActionGuard.SkipReason(shell, chosen) is not null && step % 5 == 0)
                        ActionGuard.Apply(shell, chosen, report, step, seed);

                    consecutiveHarnessErrors = 0;
                }
                catch (Exception ex)
                {
                    var entry = report.RecordError(ex, step, seed, start.ToString());
                    if (entry.Kind == FuzzErrorKind.Harness) consecutiveHarnessErrors++;
                }

                if (report.GameErrors.Any(e => e.Seed == seed && e.Step == step)) break;
                if (consecutiveHarnessErrors >= 5)
                {
                    Console.Error.WriteLine($"HARNESS ERROR seed {seed} step {step}: five consecutive harness errors; stopping this seed");
                    break;
                }

                if (shell.Encounter is { Status: "defeat" })
                    sawDefeat = true;
                else if (shell.Encounter is { Status: "victory" })
                {
                    consecutiveDefeats = 0;
                    sawDefeat = false;
                }
                if (sawDefeat && shell.Screen != ShellScreen.Battle
                    && shell.Party?.Members.Any(member => member.Active && !member.Snapshot.Dead && !member.Snapshot.Incapacitated) == true)
                {
                    consecutiveDefeats++;
                    sawDefeat = false;
                }
                var sceneNow = StuckDetector.SceneKey(shell);
                if (sceneNow != progressScene)
                {
                    consecutiveDefeats = 0;
                    failedForward = 0;
                    progressScene = sceneNow;
                }

                if (failedForward >= 3)
                {
                    report.StuckReports.Add(new FuzzStuckReport(seed, step, sceneNow, shell.Screen.ToString(), 0, failedForward,
                        "forward action failed repeatedly with no progress", [description]));
                    break;
                }

                if (detector.Observe(shell, step, seed, description) is { } stuck)
                    report.StuckReports.Add(stuck);
            }
        }
        finally
        {
            try { Directory.Delete(saveDir, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }

    static bool IsCurrent(FuzzReportData report, int step, int seed) =>
        report.GameErrors.Any(e => e.Seed == seed && e.Step == step);

    static PlayerScreen.ActionItem PickAction(GameShell shell, List<PlayerScreen.ActionItem> actions, Random rng, int consecutiveDefeats = 0, int step = 0)
    {
        if (shell.Screen == ShellScreen.Title)
        {
            var start = actions.FirstOrDefault(action => action.Label.Contains("Start New Emberreach"));
            if (start is not null) return start;
        }
        var available = actions.Where(action => !action.Unavailable).ToList();
        if (available.Count == 0) return actions[rng.Next(actions.Count)];

        // After repeated wipe recoveries, leave the retry loop, but still try
        // the forward action every fourth step so a broken retry is exercised.
        if (consecutiveDefeats >= 3 && step % 16 != 0)
        {
            var diversify = available.Where(action =>
                action.Label != "Enter the confrontation"
                && !action.Label.StartsWith("Attack", StringComparison.Ordinal)
                && action.Label is not "End Turn").ToList();
            if (diversify.Count > 0) return diversify[rng.Next(diversify.Count)];
        }

        // Mostly follow story and combat actions so random walks reach more scenes.
        if (rng.Next(4) != 0)
        {
            string[] menus = ["Inspect Loadout", "Safe House", "Save Game", "Return to Title", "Spend Experience"];
            var story = available.Where(action => !menus.Contains(action.Label)).ToList();
            if (shell.Screen == ShellScreen.Hub)
            {
                var leave = shell.Hub().LeaveLabel;
                var hub = available.Where(action => action.Label == leave
                    || action.Label.StartsWith("Assign remaining", StringComparison.Ordinal)
                    || action.Label == "Resolve Cycle").ToList();
                if (hub.Count > 0) story = hub;
            }
            if (story.Count > 0) return story[rng.Next(story.Count)];
        }
        return available[rng.Next(available.Count)];
    }
}

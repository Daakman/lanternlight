using Lanternfall.Core;
using Lanternfall.TestSupport;

namespace Lanternfall.Playtester;

/// <summary>Checks that a rendered action still belongs to the current screen
/// and scene before sending it to the game.</summary>
static class ActionGuard
{
    public static string Context(GameShell shell)
    {
        var state = shell.CampaignState;
        return $"{shell.Screen}|{StuckDetector.SceneKey(shell)}|{state?.Phase}";
    }

    public static string? SkipReason(GameShell shell, PlayerScreen.ActionItem? action)
    {
        if (action is null) return "unknown action";
        if (action.ScreenAtRender != shell.Screen)
            return $"stale: rendered on {action.ScreenAtRender}, now on {shell.Screen}";
        if (action.ContextAtRender is not null && action.ContextAtRender != Context(shell))
            return $"stale: rendered in {action.ContextAtRender}, now in {Context(shell)}";
        if (action.Unavailable) return "action is unavailable";
        return null;
    }

    /// <summary>Returns true only when the game action was applied without throwing.</summary>
    public static bool Apply(GameShell shell, PlayerScreen.ActionItem? action, FuzzReportData report, int step, int seed)
    {
        var reason = SkipReason(shell, action);
        if (reason is not null)
        {
            report.RecordSkip(step, seed, shell.Screen.ToString(), action?.Label ?? "?", reason);
            return false;
        }
        try
        {
            action!.Apply();
            return true;
        }
        catch (Exception ex)
        {
            report.RecordError(ex, step, seed, shell.Screen.ToString(), FuzzErrorClassifier.Classify(ex));
            return false;
        }
    }

    /// <summary>Apply one of the current screen's actions by its number or exact label.</summary>
    public static bool ApplyRequested(GameShell shell, IReadOnlyList<PlayerScreen.ActionItem> actions,
        string request, FuzzReportData report, int step, int seed)
    {
        PlayerScreen.ActionItem? action = null;
        if (int.TryParse(request, out var index))
        {
            if (index >= 1 && index <= actions.Count) action = actions[index - 1];
        }
        else
            action = actions.FirstOrDefault(a => a.Label.Equals(request, StringComparison.Ordinal));
        if (action is null)
        {
            report.RecordSkip(step, seed, shell.Screen.ToString(), request, "unknown action for the current screen");
            return false;
        }
        return Apply(shell, action, report, step, seed);
    }

    /// <summary>Strict variant for deterministic walks: a stale action fails loudly.</summary>
    public static void ApplyStrict(GameShell shell, PlayerScreen.ActionItem action)
    {
        var reason = SkipReason(shell, action);
        // Preserve the deterministic walk's existing handling of unavailable battle actions.
        if (reason == "action is unavailable") reason = null;
        if (reason is not null)
            throw new FuzzHarnessException($"stale action '{action.Label}': {reason}");
        action.Apply();
    }
}

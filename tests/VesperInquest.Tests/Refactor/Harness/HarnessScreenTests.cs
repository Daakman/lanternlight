using System.Text.RegularExpressions;
using VesperInquest.Core;
using VesperInquest.Playtester;
using VesperInquest.TestSupport;

/// <summary>Playtester PlayerScreen contracts. INV-10/11/12/22 and preserved bug B16.</summary>
static class HarnessScreenTests
{
    static readonly Regex OddsLeak = new(@"target\s+\d|\b\d+\s*%|\bodds\b|difficulty\s*[+\-−]?\d", RegexOptions.IgnoreCase);

    public static List<(string Name, Action Body)> RunAll()
    {
        var tests = new List<(string, Action)>();
        void Test(string name, Action body) => tests.Add((name, body));

        Test("Harness-INV-10 B16 pending encounter adds Enter the confrontation and Safe House chrome", () =>
        {
            // preserved bug B16, fix later
            var dir = HarnessSupport.TempDir("vesperinquest-harness-pending-");
            try
            {
                var shell = HarnessSupport.Fresh(dir);
                HarnessSupport.FinishWizard(shell);
                HarnessSupport.WalkWarehouseFight(shell);
                HarnessSupport.ForceDefeatAndLeave(shell);
                HarnessSupport.Eq(ShellScreen.Case, shell.Screen);
                HarnessSupport.True(shell.Case().PendingEncounter, "pending encounter missing after defeat");
                HarnessSupport.Eq(0, shell.Case().Choices.Count, "pending encounter must clear choices");
                var text = PlayerScreen.Render(shell, out var actions);
                var labels = actions.Select(a => a.Label).ToList();
                HarnessSupport.True(labels.Contains("Enter the confrontation"), string.Join(" | ", labels));
                HarnessSupport.True(labels.Contains("Inspect Loadout"), string.Join(" | ", labels));
                HarnessSupport.True(labels.Contains("Safe House"), string.Join(" | ", labels));
                HarnessSupport.True(labels.Contains("Save Game"), string.Join(" | ", labels));
                HarnessSupport.True(!labels.Contains("Continue"), "Continue must stay hidden while a confrontation is pending");
                HarnessSupport.True(text.Contains("A confrontation is waiting on the grid.", StringComparison.Ordinal), text);
                HarnessSupport.True(!OddsLeak.IsMatch(text), "pending case leaked odds");
            }
            finally { HarnessSupport.TryDelete(dir); }
        });

        Test("Harness-INV-10 Continue is added only when choices are empty and no encounter is pending", () =>
        {
            var dir = HarnessSupport.TempDir("vesperinquest-harness-continue-");
            try
            {
                var shell = HarnessSupport.Fresh(dir);
                HarnessSupport.FinishWizard(shell);
                PlayerScreen.Render(shell, out var open);
                HarnessSupport.True(open.Count > 0, "study should offer choices");
                HarnessSupport.True(!open.Any(a => a.Label == "Continue"), "Continue offered while choices remain");
                HarnessSupport.True(open.Any(a => a.Label == "Inspect Loadout"));
                HarnessSupport.True(open.Any(a => a.Label == "Safe House"));
                HarnessSupport.True(open.Any(a => a.Label == "Save Game"));
            }
            finally { HarnessSupport.TryDelete(dir); }
        });

        Test("Harness-INV-11 Hub render offers the Acolyte Bren come-or-stay action", () =>
        {
            var dir = HarnessSupport.TempDir("vesperinquest-harness-bren-");
            try
            {
                var shell = HarnessSupport.Fresh(dir);
                HarnessSupport.FinishWizardWithoutBren(shell);
                HarnessSupport.True(!shell.BrenDutyDecided, "Bren duty already decided");
                shell.OpenHub();
                HarnessSupport.Eq(ShellScreen.Hub, shell.Screen);
                var text = PlayerScreen.Render(shell, out var actions);
                var labels = actions.Select(a => a.Label).ToList();
                HarnessSupport.True(
                    labels.Contains("Take Acolyte Bren with the retinue")
                    || labels.Contains("Leave Acolyte Bren at the Safe House"),
                    string.Join(" | ", labels));
                HarnessSupport.True(text.Contains("Retinue", StringComparison.Ordinal), text);
                HarnessSupport.True(!OddsLeak.IsMatch(text), "hub leaked odds");
            }
            finally { HarnessSupport.TryDelete(dir); }
        });

        Test("Harness-INV-12 ApplyStrict allows unavailable and throws on any other stale reason", () =>
        {
            var dir = HarnessSupport.TempDir("vesperinquest-harness-guard-");
            try
            {
                var shell = HarnessSupport.Fresh(dir);
                PlayerScreen.Render(shell, out var titleActions);
                var start = titleActions.First(a => a.Label.Contains("Start New Emberreach", StringComparison.Ordinal));
                var unavailable = new PlayerScreen.ActionItem
                {
                    Label = "unavailable walk",
                    Apply = () => true,
                    Unavailable = true,
                    ScreenAtRender = shell.Screen,
                    ContextAtRender = ActionGuard.Context(shell),
                };
                ActionGuard.ApplyStrict(shell, unavailable);

                TrueStartMoves(shell, start);
                HarnessSupport.Throws<FuzzHarnessException>(
                    () => ActionGuard.ApplyStrict(shell, start),
                    "stale action");
                var unknown = ActionGuard.SkipReason(shell, null);
                HarnessSupport.Eq("unknown action", unknown);
            }
            finally { HarnessSupport.TryDelete(dir); }
        });

        Test("Harness-INV-13 PlayerScreen title lists numbered actions without hidden targets", () =>
        {
            var dir = HarnessSupport.TempDir("vesperinquest-harness-title-");
            try
            {
                var shell = HarnessSupport.Fresh(dir);
                var text = PlayerScreen.Render(shell, out var actions);
                HarnessSupport.Eq(3, actions.Count);
                HarnessSupport.Eq("Start New Emberreach Campaign", actions[0].Label);
                HarnessSupport.Eq("Load Saved Game", actions[1].Label);
                HarnessSupport.Eq("Quick Tactical Skirmish", actions[2].Label);
                HarnessSupport.True(text.Contains("1. Start New Emberreach Campaign", StringComparison.Ordinal), text);
                HarnessSupport.True(!OddsLeak.IsMatch(text), text);
                HarnessSupport.True(text.EndsWith(Environment.NewLine, StringComparison.Ordinal), "interactive render uses Environment.NewLine");
            }
            finally { HarnessSupport.TryDelete(dir); }
        });

        Test("Harness-INV-22 RenderBattle auto-steps AI with guard 32 until the player can act", () =>
        {
            var dir = HarnessSupport.TempDir("vesperinquest-harness-battle-");
            try
            {
                var shell = HarnessSupport.Fresh(dir);
                shell.QuickSkirmish();
                HarnessSupport.True(shell.Encounter is not null, shell.LastError);
                var text = PlayerScreen.Render(shell, out var actions);
                var view = shell.Battle();
                HarnessSupport.True(view.PlayerTurn || view.PendingReaction || view.Status != "active",
                    $"RenderBattle left AI turn active: player={view.PlayerTurn} reaction={view.PendingReaction} status={view.Status}");
                HarnessSupport.True(text.Contains("Tactical Grid", StringComparison.Ordinal), text);
                HarnessSupport.True(actions.Count > 0, "battle actions missing");
                HarnessSupport.True(HarnessSupport.AnySourceContains("src/VesperInquest.Playtester", "guard++ < 32"),
                    "RenderBattle AI guard 32 missing");
            }
            finally { HarnessSupport.TryDelete(dir); }
        });

        return tests;
    }

    static void TrueStartMoves(GameShell shell, PlayerScreen.ActionItem start)
    {
        HarnessSupport.True(start.Apply(), "start campaign");
        HarnessSupport.Eq(ShellScreen.CharGen, shell.Screen);
    }
}

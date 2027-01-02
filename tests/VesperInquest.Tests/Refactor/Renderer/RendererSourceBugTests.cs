/// <summary>Preserved Renderer bugs and Game2D vs Shell literals that
/// must stay in the Godot front-end sources after a move or split.</summary>
static class RendererSourceBugTests
{
    public static List<(string Name, Action Body)> RunAll()
    {
        var tests = new List<(string, Action)>();
        void Test(string name, Action body) => tests.Add((name, body));
        var game2d = RendererTestSupport.ReadTypeSource("Game2D");
        var shell = RendererTestSupport.ReadTypeSource("Shell");

        Test("Renderer-INV-12 B12 titles Tactical Board vs Tactical Grid stay in sources", () =>
        {
            RendererTestSupport.True(game2d.Contains("\"Tactical Board\"", StringComparison.Ordinal), "Game2D battle title");
            RendererTestSupport.True(shell.Contains("\"Tactical Grid\"", StringComparison.Ordinal), "Shell battle title");
            RendererTestSupport.True(game2d.Contains("\"Vesper Inquest  ·  The Emberreach Arc\"", StringComparison.Ordinal), "Game2D title status");
            RendererTestSupport.True(shell.Contains("\"Vesper Inquest  ·  The Emberreach Arc\"", StringComparison.Ordinal), "Shell title status");
        });

        Test("Renderer preserved bug B29, fix later: Shell InvokeBattleAction omits use_power", () =>
        {
            RendererTestSupport.True(shell.Contains("case \"end_turn\":", StringComparison.Ordinal), "Shell end_turn");
            RendererTestSupport.True(!shell.Contains("case \"use_power\":", StringComparison.Ordinal), "Shell must not handle use_power");
            RendererTestSupport.True(!shell.Contains("case \"focus_power\":", StringComparison.Ordinal), "Shell must not handle focus_power");
            RendererTestSupport.True(game2d.Contains("case \"focus_power\":", StringComparison.Ordinal), "Game2D focus_power");
            RendererTestSupport.True(game2d.Contains("case \"use_power\":", StringComparison.Ordinal), "Game2D use_power");
        });

        Test("Renderer preserved bug B31, fix later: Shell tile buttons always ClickTile; Game2D interprets clicks", () =>
        {
            RendererTestSupport.True(shell.Contains("_shell.ClickTile(x, y);", StringComparison.Ordinal), "Shell ClickTile");
            RendererTestSupport.True(game2d.Contains("ClickTarget(foe);", StringComparison.Ordinal), "Game2D foe ClickTarget");
            RendererTestSupport.True(game2d.Contains("_shell.TryMoveTo(x, y);", StringComparison.Ordinal), "Game2D TryMoveTo");
            RendererTestSupport.True(game2d.Contains("battle.PendingAction is \"attack\" or \"semi_burst\" or \"full_burst\"", StringComparison.Ordinal), "Game2D pending attack guard");
        });

        Test("Renderer preserved bug B32, fix later: Game2D RenderCase exists and Render does not call it", () =>
        {
            RendererTestSupport.True(game2d.Contains("void RenderCase()", StringComparison.Ordinal), "dead RenderCase missing");
            RendererTestSupport.True(game2d.Contains("RenderExploration();", StringComparison.Ordinal), "Case uses exploration");
            var renderIdx = game2d.IndexOf("void Render()", StringComparison.Ordinal);
            RendererTestSupport.True(renderIdx >= 0, "Render missing");
            var renderBody = game2d[renderIdx..];
            var next = renderBody.IndexOf("static bool IsExplorationScreen", StringComparison.Ordinal);
            if (next > 0) renderBody = renderBody[..next];
            RendererTestSupport.True(!renderBody.Contains("RenderCase()", StringComparison.Ordinal), "Render calls RenderCase");
        });

        Test("Renderer preserved bug B41, fix later: Process AI step and RenderBattle guard 32", () =>
        {
            RendererTestSupport.True(game2d.Contains("_shell.StepAiUntilPlayer();", StringComparison.Ordinal), "Game2D StepAiUntilPlayer");
            RendererTestSupport.True(game2d.Contains("guard++ < 32", StringComparison.Ordinal), "Game2D AI guard 32");
            RendererTestSupport.True(shell.Contains("guard++ < 32", StringComparison.Ordinal), "Shell AI guard 32");
        });

        Test("Renderer preserved bug B42, fix later: transition visible makes tile clicks a no-op", () =>
        {
            RendererTestSupport.True(game2d.Contains("if (_hud.TransitionVisible) return;", StringComparison.Ordinal), "OnBoardTile transition guard");
        });

        Test("Renderer preserved bug B43, fix later: explore walk speed is delta * 6f", () =>
        {
            RendererTestSupport.True(game2d.Contains("_walkT += delta * 6f;", StringComparison.Ordinal), "walk speed 6");
        });

        Test("Renderer preserved bug B44, fix later: UnitStatus hardcoded labels and join order", () =>
        {
            RendererTestSupport.True(game2d.Contains("bits.Add(\"Stunned\");", StringComparison.Ordinal), "Stunned");
            RendererTestSupport.True(game2d.Contains("bits.Add(\"Fatigue\");", StringComparison.Ordinal), "Fatigue");
            RendererTestSupport.True(game2d.Contains("bits.Add(\"Blood Loss\");", StringComparison.Ordinal), "Blood Loss");
            RendererTestSupport.True(game2d.Contains("bits.Add(\"Prone\");", StringComparison.Ordinal), "Prone");
            RendererTestSupport.True(game2d.Contains("bits.Add(\"Downed\");", StringComparison.Ordinal), "Downed");
            RendererTestSupport.True(game2d.Contains("bits.Add(\"Jammed\");", StringComparison.Ordinal), "Jammed");
            RendererTestSupport.True(game2d.Contains("string.Join(\", \", bits)", StringComparison.Ordinal), "join");
        });

        Test("Renderer-INV-06 INV-07 seed formulas stay in Game2D and Shell sources", () =>
        {
            RendererTestSupport.True(game2d.Contains("var seed = SeedOverride;", StringComparison.Ordinal), "Game2D SeedOverride");
            RendererTestSupport.True(game2d.Contains("if (seed == 0) seed = 1;", StringComparison.Ordinal), "Game2D clamp 1");
            RendererTestSupport.True(!game2d.Contains("ForcedSeed", StringComparison.Ordinal), "Game2D must not read ForcedSeed");
            RendererTestSupport.True(shell.Contains("ForcedSeed is int forced", StringComparison.Ordinal), "Shell ForcedSeed");
            RendererTestSupport.True(shell.Contains("if (seed == 0) seed = 1;", StringComparison.Ordinal), "Shell clamp 1");
        });

        Test("Renderer-INV-47 Game2D hub resource line uses non-breaking hyphen; Shell does not", () =>
        {
            RendererTestSupport.True(game2d.Contains("Lantern\\u2011Sparks", StringComparison.Ordinal) || game2d.Contains("Lantern\u2011Sparks", StringComparison.Ordinal), "Game2D nb hyphen");
            RendererTestSupport.True(!shell.Contains("Lantern\\u2011Sparks", StringComparison.Ordinal) && !shell.Contains("Lantern\u2011Sparks", StringComparison.Ordinal), "Shell plain hyphen");
        });

        Test("Renderer-INV-48 Game2D title Quit; Shell secondary-shell line and no Quit", () =>
        {
            RendererTestSupport.True(game2d.Contains("MakeButton(\"Quit\"", StringComparison.Ordinal), "Game2D Quit");
            RendererTestSupport.True(shell.Contains("This is the secondary text-shell. The default game is res://Game2D.tscn.", StringComparison.Ordinal), "Shell secondary line");
            RendererTestSupport.True(!shell.Contains("MakeButton(\"Quit\"", StringComparison.Ordinal), "Shell has Quit");
        });

        Test("Renderer preserved bug B14, fix later: confrontation label when no fieldable acolyte", () =>
        {
            RendererTestSupport.True(game2d.Contains("\"Retinue down: recover at the Safe House\"", StringComparison.Ordinal), "Game2D down label");
            RendererTestSupport.True(game2d.Contains("\"Enter the confrontation\"", StringComparison.Ordinal), "Game2D enter label");
            RendererTestSupport.True(shell.Contains("MakeButton(\"Enter the confrontation\"", StringComparison.Ordinal), "Shell always enter");
        });

        Test("Renderer-INV-08 both front ends migrate saves and use saves subdirectory", () =>
        {
            RendererTestSupport.True(game2d.Contains("LegacySaveDirectoryMigration.Migrate(userDataDir);", StringComparison.Ordinal), "Game2D migrate");
            RendererTestSupport.True(shell.Contains("LegacySaveDirectoryMigration.Migrate(userDataDir);", StringComparison.Ordinal), "Shell migrate");
            RendererTestSupport.True(game2d.Contains("Path.Combine(userDataDir, \"saves\")", StringComparison.Ordinal), "Game2D saves");
            RendererTestSupport.True(shell.Contains("Path.Combine(userDataDir, \"saves\")", StringComparison.Ordinal), "Shell saves");
        });

        Test("Renderer-INV-33 outcome key is SceneId|outcome|PendingReroll and key change clears dismissal", () =>
        {
            RendererTestSupport.True(game2d.Contains("caseView.SceneId + \"|\" + outcome + \"|\" + caseView.PendingReroll", StringComparison.Ordinal), "outcome key");
            RendererTestSupport.True(game2d.Contains("_outcomeDismissed = false;", StringComparison.Ordinal), "key change clears dismissal");
        });

        Test("Renderer-INV-34 outcome drawer hidden during dialogue or pending encounter; recover chip gated", () =>
        {
            RendererTestSupport.True(game2d.Contains("var showOutcome = !inDialogue && !confrontationUp && !string.IsNullOrEmpty(outcome) && !_outcomeDismissed;", StringComparison.Ordinal), "drawer gate");
            RendererTestSupport.True(game2d.Contains("_outcomeDismissed", StringComparison.Ordinal) && game2d.Contains("PendingReroll", StringComparison.Ordinal) && game2d.Contains("IsReroll", StringComparison.Ordinal), "recover chip gate");
        });

        Test("Renderer-INV-35 empty case choices inject continue_from_case Continue", () =>
        {
            RendererTestSupport.True(game2d.Contains("Id = \"continue_from_case\"", StringComparison.Ordinal), "continue id");
            RendererTestSupport.True(game2d.Contains("Label = \"Continue\"", StringComparison.Ordinal), "continue label");
            RendererTestSupport.True(game2d.Contains("if (id == \"continue_from_case\") _shell.ContinueFromCase();", StringComparison.Ordinal), "ContinueFromCase");
        });

        Test("Renderer-INV-45 Game2D and Shell buttons catch Exception into the error label", () =>
        {
            RendererTestSupport.True(game2d.Contains("catch (Exception ex) { _error.Text = ex.Message; }", StringComparison.Ordinal), "Game2D button catch");
            RendererTestSupport.True(shell.Contains("catch (Exception ex) { _error.Text = ex.Message; }", StringComparison.Ordinal), "Shell button catch");
        });

        Test("Renderer-INV-59 ActionsForPick groups by label with ordinal comparer", () =>
        {
            RendererTestSupport.True(game2d.Contains(".GroupBy(row => row.Label, StringComparer.Ordinal)", StringComparison.Ordinal), "ordinal group");
            RendererTestSupport.True(game2d.Contains(".Select(group => group.First())", StringComparison.Ordinal), "keeps first");
        });

        Test("Renderer-INV-60 Bren popup offers take_bren_along leave_bren_at_safehouse dialogue:open:Acolyte Bren", () =>
        {
            RendererTestSupport.True(game2d.Contains("choice.Id is \"take_bren_along\" or \"leave_bren_at_safehouse\" or \"dialogue:open:Acolyte Bren\"", StringComparison.Ordinal), "Bren duty ids");
        });

        Test("Renderer-INV-38 lantern wash and tactical Y-sort literals stay", () =>
        {
            var board = RendererTestSupport.ReadTypeSource("TacticalBoard2D");
            RendererTestSupport.True(board.Contains("DrawCircle(centre, 220f, Lantern);", StringComparison.Ordinal), "lantern radius 220");
            RendererTestSupport.True(board.Contains("\"e0a02022\"", StringComparison.Ordinal), "lantern colour");
            RendererTestSupport.True(board.Contains("YSortEnabled = true", StringComparison.Ordinal), "sorted Y-sort");
            RendererTestSupport.True(board.Contains("YSortEnabled = false", StringComparison.Ordinal), "board not Y-sorted");
        });

        return tests;
    }
}

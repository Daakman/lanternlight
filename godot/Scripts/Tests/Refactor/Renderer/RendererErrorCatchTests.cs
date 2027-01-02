using Godot;
using VesperInquest.Core;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;

/// <summary>Renderer-INV-45 button catch versus uncaught hotbar/tile paths.</summary>
static class RendererErrorCatchTests
{
    public static async Task Game2DButtonCatch(RendererHarness h)
    {
        RendererHarness.FinishWizard(h.Shell);
        h.Shell.OpenLoadout();
        h.Ui.Refresh();
        await h.Frames(2);
        RendererAssert.Eq(ShellScreen.Loadout, h.Shell.Screen, "loadout screen");
        typeof(GameShell).GetProperty(nameof(GameShell.Party))!.SetValue(h.Shell, null);
        var member = h.FindButton("Acolyte Vale") ?? h.FindButton("Equip");
        RendererAssert.True(member is not null, "loadout button missing");
        member!.EmitSignal(Button.SignalName.Pressed);
        await h.Frames(2);
        RendererAssert.Eq("no retinue", h.Ui.ErrorText, "Renderer-INV-45 Game2D button writes exception text");
    }

    public static async Task Game2DHotbarUsesLastError(RendererHarness h)
    {
        h.Shell.QuickSkirmish();
        h.Ui.Refresh();
        await h.Frames(2);
        await h.ConfirmIntro();
        h.Ui.ClickTarget("missing_unit");
        await h.Frames(1);
        RendererAssert.True(h.Shell.LastError.Length > 0, "missing target sets LastError");
        RendererAssert.Eq(h.Shell.LastError, h.Ui.ErrorText,
            "Renderer-INV-45 hotbar/tile path surfaces LastError on the next Render");
        var source = System.IO.File.ReadAllText(FindGame2DCombat());
        var hotbar = Slice(source, "public void PressHotbar", "public void ResolveBoardReaction");
        RendererAssert.True(!hotbar.Contains("try", StringComparison.Ordinal),
            "Renderer-INV-45 PressHotbar does not wrap Session calls in try/catch");
        var tile = Slice(source, "void OnBoardTile", "void ShowCombatTransition");
        RendererAssert.True(!tile.Contains("try", StringComparison.Ordinal),
            "Renderer-INV-45 OnBoardTile does not wrap Session calls in try/catch");
    }

    public static async Task ShellButtonCatch(Node parent)
    {
        Shell.ForcedSeed = 42;
        var shellUi = GD.Load<PackedScene>("res://Shell.tscn").Instantiate<Shell>();
        parent.AddChild(shellUi);
        await Frames(parent, 4);
        Press(shellUi, "Start New Emberreach Campaign");
        await Frames(parent, 2);
        FinishShellCharGen(shellUi);
        await Frames(parent, 2);
        Press(shellUi, "Tell Acolyte Bren to come with you");
        await Frames(parent, 2);
        Press(shellUi, "Inspect Loadout");
        await Frames(parent, 2);
        var shell = ShellOf(shellUi);
        RendererAssert.Eq(ShellScreen.Loadout, shell.Screen, "Shell loadout");
        typeof(GameShell).GetProperty(nameof(GameShell.Party))!.SetValue(shell, null);
        var member = shellUi.FindChildren("*", "Button", true, false).OfType<Button>()
            .First(button => button.Text.Contains("Acolyte Vale") || button.Text.StartsWith("Equip"));
        member.EmitSignal(Button.SignalName.Pressed);
        await Frames(parent, 2);
        var error = (Label)typeof(Shell).GetField("_error", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(shellUi)!;
        RendererAssert.Eq("no retinue", error.Text, "Renderer-INV-45 Shell button writes exception text");
        shellUi.GetParent()?.RemoveChild(shellUi);
        shellUi.Free();
        Shell.ForcedSeed = null;
    }

    static GameShell ShellOf(Shell shellUi) =>
        (GameShell)typeof(Shell).GetField("_shell", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(shellUi)!;

    static void FinishShellCharGen(Shell shellUi)
    {
        Press(shellUi, "Continue");
        Press(shellUi, "Lantern Archive");
        Press(shellUi, "Continue");
        Press(shellUi, "Archive Copyist");
        Press(shellUi, "Continue");
        Press(shellUi, "Case-Scribe");
        Press(shellUi, "Continue");
        Press(shellUi, "Rolled characteristics");
        Press(shellUi, "Continue");
        var gen = ShellOf(shellUi).CharGenScreen();
        Press(shellUi, gen.Skills[0].Label);
        Press(shellUi, gen.Talents[0].Label);
        Press(shellUi, "Continue");
        Press(shellUi, "Roll wounds, Lantern-Sparks, and omen");
        Press(shellUi, "Continue");
        Press(shellUi, "Enforcer kit");
        Press(shellUi, "Continue");
        Press(shellUi, "Begin the Emberreach Arc");
    }

    static void Press(Node root, string text)
    {
        var button = root.FindChildren("*", "Button", true, false).OfType<Button>()
            .FirstOrDefault(item => item.Text == text || item.Text.StartsWith(text, System.StringComparison.Ordinal));
        if (button is null)
            throw new System.InvalidOperationException("missing Shell button " + text + " have " +
                string.Join(" | ", root.FindChildren("*", "Button", true, false).OfType<Button>().Select(b => b.Text)));
        button.EmitSignal(Button.SignalName.Pressed);
    }

    static string FindGame2DCombat()
    {
        var dir = ProjectSettings.GlobalizePath("res://");
        foreach (var file in System.IO.Directory.GetFiles(dir, "Game2DCombat.cs", System.IO.SearchOption.AllDirectories))
            return file;
        throw new System.InvalidOperationException("Game2DCombat.cs missing");
    }

    static string Slice(string source, string start, string end)
    {
        var i = source.IndexOf(start, System.StringComparison.Ordinal);
        var j = source.IndexOf(end, System.StringComparison.Ordinal);
        if (i < 0 || j <= i) throw new System.InvalidOperationException("slice " + start);
        return source[i..j];
    }

    static async Task Frames(Node parent, int n)
    {
        for (var i = 0; i < n; i++)
            await parent.ToSignal(parent.GetTree(), SceneTree.SignalName.ProcessFrame);
    }
}

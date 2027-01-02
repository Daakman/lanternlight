using Godot;
using VesperInquest.Core;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

/// <summary>Boots Game2D.tscn / Shell.tscn for Renderer characterization.</summary>
sealed class RendererHarness : IDisposable
{
    public Game2D Ui { get; }
    public GameShell Shell => Ui.Shell;
    readonly Node _parent;
    bool _disposed;

    RendererHarness(Node parent, Game2D ui)
    {
        _parent = parent;
        Ui = ui;
    }

    public static async Task<RendererHarness> BootGame2D(Node parent, int seed = 42)
    {
        var ui = GD.Load<PackedScene>("res://Game2D.tscn").Instantiate<Game2D>();
        ui.SeedOverride = seed;
        parent.AddChild(ui);
        var harness = new RendererHarness(parent, ui);
        await harness.Frames(4);
        return harness;
    }

    public async Task Frames(int n = 2)
    {
        for (var i = 0; i < n; i++)
            await _parent.ToSignal(_parent.GetTree(), SceneTree.SignalName.ProcessFrame);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        if (GodotObject.IsInstanceValid(Ui))
        {
            Ui.GetParent()?.RemoveChild(Ui);
            Ui.Free();
        }
    }

    public Label OverlayStatus()
    {
        var overlay = Ui.GetNode<CanvasLayer>("NarrativeOverlay");
        return overlay.FindChildren("*", "Label", true, false).OfType<Label>().First();
    }

    public List<string> OverlayButtons()
    {
        var overlay = Ui.GetNode<CanvasLayer>("NarrativeOverlay");
        return overlay.FindChildren("*", "Button", true, false).OfType<Button>()
            .Select(button => button.Text)
            .Where(text => !string.IsNullOrWhiteSpace(text))
            .ToList();
    }

    public List<string> VisibleTexts()
    {
        return Ui.FindChildren("*", "Label", true, false).OfType<Label>()
            .Select(label => label.Text)
            .Where(text => !string.IsNullOrWhiteSpace(text))
            .ToList();
    }

    public Button? FindButton(string text)
    {
        return Ui.FindChildren("*", "Button", true, false).OfType<Button>()
            .FirstOrDefault(button => button.Text == text || button.Text.StartsWith(text, StringComparison.Ordinal));
    }

    public async Task Press(string text)
    {
        var button = FindButton(text) ?? throw new InvalidOperationException("missing button " + text);
        button.EmitSignal(Button.SignalName.Pressed);
        await Frames(3);
    }

    public static void FinishWizard(GameShell shell)
    {
        shell.StartNewCampaign();
        shell.SetCharGenName("Acolyte Vale");
        if (!shell.AdvanceCharGen()) throw new InvalidOperationException(shell.LastError);
        shell.SelectHomeworld("lantern_archive");
        if (!shell.AdvanceCharGen()) throw new InvalidOperationException(shell.LastError);
        shell.SelectBackground("archive_copyist");
        if (!shell.AdvanceCharGen()) throw new InvalidOperationException(shell.LastError);
        shell.SelectCareer("case_scribe");
        if (!shell.AdvanceCharGen()) throw new InvalidOperationException(shell.LastError);
        shell.SetStatMode("rolled");
        shell.RollCharacteristics();
        if (!shell.AdvanceCharGen()) throw new InvalidOperationException(shell.LastError);
        var gen = shell.CharGenScreen();
        shell.SelectSkill(gen.Skills[0].Id);
        shell.SelectTalent(gen.Talents[0].Id);
        if (!shell.AdvanceCharGen()) throw new InvalidOperationException(shell.LastError);
        shell.RollOmenPackage();
        if (!shell.AdvanceCharGen()) throw new InvalidOperationException(shell.LastError);
        shell.SelectLoadout("enforcer_kit");
        if (!shell.AdvanceCharGen()) throw new InvalidOperationException(shell.LastError);
        if (!shell.FinishCharGen()) throw new InvalidOperationException(shell.LastError);
        if (!shell.ChooseCase("take_bren_along")) throw new InvalidOperationException(shell.LastError);
    }

    public static void FinishWizardWithoutBrenDuty(GameShell shell)
    {
        shell.StartNewCampaign();
        shell.SetCharGenName("Acolyte Vale");
        if (!shell.AdvanceCharGen()) throw new InvalidOperationException(shell.LastError);
        shell.SelectHomeworld("lantern_archive");
        if (!shell.AdvanceCharGen()) throw new InvalidOperationException(shell.LastError);
        shell.SelectBackground("archive_copyist");
        if (!shell.AdvanceCharGen()) throw new InvalidOperationException(shell.LastError);
        shell.SelectCareer("case_scribe");
        if (!shell.AdvanceCharGen()) throw new InvalidOperationException(shell.LastError);
        shell.SetStatMode("rolled");
        shell.RollCharacteristics();
        if (!shell.AdvanceCharGen()) throw new InvalidOperationException(shell.LastError);
        var gen = shell.CharGenScreen();
        shell.SelectSkill(gen.Skills[0].Id);
        shell.SelectTalent(gen.Talents[0].Id);
        if (!shell.AdvanceCharGen()) throw new InvalidOperationException(shell.LastError);
        shell.RollOmenPackage();
        if (!shell.AdvanceCharGen()) throw new InvalidOperationException(shell.LastError);
        shell.SelectLoadout("enforcer_kit");
        if (!shell.AdvanceCharGen()) throw new InvalidOperationException(shell.LastError);
        if (!shell.FinishCharGen()) throw new InvalidOperationException(shell.LastError);
    }

    public async Task EnterCase()
    {
        FinishWizard(Shell);
        Ui.Refresh();
        await Frames(3);
    }

    public async Task ConfirmIntro()
    {
        if (Ui.BattleIntroVisible)
            await Press("Enter the confrontation");
        RendererAssert.True(!Ui.BattleIntroVisible, "battle intro still visible");
    }

    public ExplorationToken2D ExploreToken(string actorId) =>
        Ui.Explore.GetNode<Node2D>("SortedRoom").GetChildren().OfType<ExplorationToken2D>()
            .First(token => token.ActorId == actorId);

    public UnitToken2D UnitToken(string unitId) =>
        Ui.Board.GetNode<Node2D>("SortedProps").GetChildren().OfType<UnitToken2D>()
            .First(token => token.UnitId == unitId);
}

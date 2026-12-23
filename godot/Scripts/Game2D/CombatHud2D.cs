using Godot;
using Lanternfall.Core;
using System;
using System.Collections.Generic;
using System.Linq;

/// <summary>Isometric combat chrome: retinue strip, newest-at-top
/// log, action hotbar, hover readout, and a Dodge/Parry reaction modal.</summary>
public partial class CombatHud2D : CanvasLayer
{
    static readonly Color Iron = new("1a1612ee");
    static readonly Color Panel = new("241e18");
    static readonly Color Gold = new("d4a017");
    static readonly Color Parchment = new("e8dcc8");
    static readonly Color Muted = new("a89880");
    static readonly Color Danger = new("8b3a2a");

    Label _objective = null!;
    Label _turn = null!;
    Label _hover = null!;
    Label _budget = null!;
    VBoxContainer _roster = null!;
    VBoxContainer _log = null!;
    HBoxContainer _hotbar = null!;
    PanelContainer _reaction = null!;
    Label _reactionPrompt = null!;
    HBoxContainer _reactionButtons = null!;
    Label _banner = null!;
    Button _leave = null!;

    public event Action<string>? ActionPressed;
    public event Action<string>? ReactionPressed;
    public event Action? LeavePressed;
    public event Action<string>? TargetPressed;

    public override void _Ready()
    {
        var root = new Control { Name = "HudRoot", MouseFilter = Control.MouseFilterEnum.Ignore };
        root.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        AddChild(root);

        var left = MakePanel();
        left.SetAnchorsPreset(Control.LayoutPreset.LeftWide);
        left.OffsetLeft = 8;
        left.OffsetTop = 8;
        left.OffsetRight = 228;
        left.OffsetBottom = -78;
        root.AddChild(left);
        var leftCol = new VBoxContainer();
        left.AddChild(leftCol);
        leftCol.AddChild(MakeLabel("Retinue", 16, Gold));
        _roster = new VBoxContainer();
        leftCol.AddChild(_roster);

        var right = MakePanel();
        right.SetAnchorsPreset(Control.LayoutPreset.RightWide);
        right.OffsetLeft = -292;
        right.OffsetTop = 8;
        right.OffsetRight = -8;
        right.OffsetBottom = -78;
        root.AddChild(right);
        var rightCol = new VBoxContainer();
        right.AddChild(rightCol);
        _objective = MakeLabel("Objective", 14, Gold);
        rightCol.AddChild(_objective);
        _turn = MakeLabel("", 12, Parchment);
        rightCol.AddChild(_turn);
        rightCol.AddChild(MakeLabel("Combat Log", 14, Gold));
        _log = new VBoxContainer();
        rightCol.AddChild(_log);
        rightCol.AddChild(MakeLabel("Half cover · Full cover · Wall · Reachable · Attackable", 11, Muted));

        var bottom = MakePanel();
        bottom.SetAnchorsPreset(Control.LayoutPreset.BottomWide);
        bottom.OffsetLeft = 236;
        bottom.OffsetTop = -70;
        bottom.OffsetRight = -300;
        bottom.OffsetBottom = -8;
        root.AddChild(bottom);
        var bottomCol = new VBoxContainer();
        bottom.AddChild(bottomCol);
        _budget = MakeLabel("", 12, Gold);
        bottomCol.AddChild(_budget);
        _hotbar = new HBoxContainer();
        bottomCol.AddChild(_hotbar);

        _hover = MakeLabel("", 12, Parchment);
        _hover.SetAnchorsPreset(Control.LayoutPreset.CenterTop);
        _hover.OffsetTop = 10;
        root.AddChild(_hover);

        _banner = MakeLabel("", 20, Gold);
        _banner.SetAnchorsPreset(Control.LayoutPreset.CenterTop);
        _banner.OffsetTop = 36;
        root.AddChild(_banner);

        _leave = MakeButton("Return to Case", () => LeavePressed?.Invoke());
        _leave.SetAnchorsPreset(Control.LayoutPreset.CenterBottom);
        _leave.OffsetTop = -108;
        _leave.Visible = false;
        root.AddChild(_leave);

        _reaction = MakePanel();
        _reaction.SetAnchorsPreset(Control.LayoutPreset.Center);
        _reaction.OffsetLeft = -180;
        _reaction.OffsetTop = -70;
        _reaction.OffsetRight = 180;
        _reaction.OffsetBottom = 70;
        _reaction.Visible = false;
        root.AddChild(_reaction);
        var reactCol = new VBoxContainer();
        _reaction.AddChild(reactCol);
        _reactionPrompt = MakeLabel("", 14, Gold);
        reactCol.AddChild(_reactionPrompt);
        _reactionButtons = new HBoxContainer();
        reactCol.AddChild(_reactionButtons);
    }

    public void Bind(BattleView battle, string hoverText)
    {
        _objective.Text = $"Objective: {battle.Objective}";
        _turn.Text = string.IsNullOrEmpty(battle.TurnPrompt) ? battle.TurnOrderStrip : battle.TurnPrompt;
        _budget.Text = battle.ActionBudget;
        _hover.Text = hoverText;
        _banner.Text = battle.StatusBanner;
        _leave.Visible = battle.Status != "active";
        _leave.Text = battle.LeaveLabel;

        Clear(_roster);
        foreach (var row in battle.Roster.Where(r => !r.IsFoe))
        {
            var pips = ActionPips(row.Active ? battle.HalfActionsLeft : 0);
            var ammo = string.IsNullOrEmpty(row.Ammo) ? "" : $"  {row.Ammo}";
            var down = row.Alive ? "" : "  DOWN";
            _roster.AddChild(MakeLabel($"{row.Callsign}  {row.Name}\n{row.Wounds}/{row.MaxWounds}{ammo}  {pips}{down}", 12, row.Active ? Gold : Parchment));
        }
        foreach (var row in battle.Roster.Where(r => r.IsFoe && r.Alive))
        {
            var id = row.UnitId;
            var mark = row.IsTarget ? "◎ " : "";
            _roster.AddChild(MakeButton($"{mark}{row.Callsign}  {row.Wounds}/{row.MaxWounds}", () => TargetPressed?.Invoke(id)));
        }

        Clear(_log);
        if (!string.IsNullOrEmpty(battle.CombatLogHeader))
            _log.AddChild(MakeLabel(battle.CombatLogHeader, 12, Gold));
        foreach (var line in battle.CombatLog.Take(12))
            _log.AddChild(MakeLabel(line, 11, Muted));

        Clear(_hotbar);
        foreach (var action in HotbarActions(battle))
        {
            var id = action.Id;
            _hotbar.AddChild(MakeButton(action.Label, () => ActionPressed?.Invoke(id), action.Enabled));
        }

        Clear(_reactionButtons);
        _reaction.Visible = battle.PendingReaction;
        if (battle.PendingReaction)
        {
            _reactionPrompt.Text = battle.ReactionPrompt;
            _reactionButtons.AddChild(MakeButton("Dodge", () => ReactionPressed?.Invoke("dodge"), battle.CanDodge));
            _reactionButtons.AddChild(MakeButton("Parry", () => ReactionPressed?.Invoke("parry"), battle.CanParry));
            _reactionButtons.AddChild(MakeButton("Take the Hit", () => ReactionPressed?.Invoke("take_hit")));
        }
    }

    public IReadOnlyList<string> HotbarLabels()
    {
        var labels = new List<string>();
        foreach (var child in _hotbar.GetChildren())
            if (child is Button button) labels.Add(button.Text);
        return labels;
    }

    static IEnumerable<ShellBattleAction> HotbarActions(BattleView battle)
    {
        string[] order = ["attack", "aim", "reload", "stance", "end_turn"];
        foreach (var id in order)
        {
            var action = battle.Actions.FirstOrDefault(a => a.Id == id);
            if (action is null) continue;
            if (id == "stance")
                yield return new ShellBattleAction { Id = "stance", Label = "Overwatch", Cost = action.Cost, Enabled = action.Enabled, Reason = action.Reason };
            else
                yield return action;
        }
    }

    static string ActionPips(int halves) => halves switch
    {
        >= 2 => "●●",
        1 => "●○",
        _ => "○○",
    };

    static void Clear(Node node)
    {
        foreach (var child in node.GetChildren().ToArray())
        {
            node.RemoveChild(child);
            child.QueueFree();
        }
    }

    static PanelContainer MakePanel()
    {
        var panel = new PanelContainer();
        var style = new StyleBoxFlat { BgColor = Iron, BorderColor = Gold, BorderWidthBottom = 1, BorderWidthTop = 1, BorderWidthLeft = 1, BorderWidthRight = 1, ContentMarginLeft = 8, ContentMarginRight = 8, ContentMarginTop = 6, ContentMarginBottom = 6 };
        panel.AddThemeStyleboxOverride("panel", style);
        panel.MouseFilter = Control.MouseFilterEnum.Stop;
        return panel;
    }

    static Label MakeLabel(string text, int size, Color color)
    {
        var label = new Label { Text = text, AutowrapMode = TextServer.AutowrapMode.WordSmart };
        label.AddThemeColorOverride("font_color", color);
        label.AddThemeFontSizeOverride("font_size", size);
        return label;
    }

    static Button MakeButton(string text, Action pressed, bool enabled = true)
    {
        var button = new Button { Text = text, Disabled = !enabled };
        button.AddThemeColorOverride("font_color", Parchment);
        button.AddThemeColorOverride("font_hover_color", Gold);
        var style = new StyleBoxFlat { BgColor = Panel, BorderColor = Gold, BorderWidthBottom = 1, BorderWidthTop = 1, BorderWidthLeft = 1, BorderWidthRight = 1, ContentMarginLeft = 8, ContentMarginRight = 8, ContentMarginTop = 4, ContentMarginBottom = 4 };
        button.AddThemeStyleboxOverride("normal", style);
        button.Pressed += pressed;
        return button;
    }
}

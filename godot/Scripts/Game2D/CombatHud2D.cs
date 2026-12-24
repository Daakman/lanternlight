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
    Label _intro = null!;
    Label _hover = null!;
    Label _budget = null!;
    Label _ammo = null!;
    Label _legend = null!;
    VBoxContainer _roster = null!;
    VBoxContainer _log = null!;
    HBoxContainer _hotbar = null!;
    HBoxContainer _hotbarB = null!;
    PanelContainer _reaction = null!;
    Label _reactionPrompt = null!;
    HBoxContainer _reactionButtons = null!;
    Label _banner = null!;
    Button _leave = null!;
    PanelContainer _transition = null!;
    Label _transitionBody = null!;
    Button _transitionEnter = null!;

    public event Action<string>? ActionPressed;
    public event Action<string>? ReactionPressed;
    public event Action? LeavePressed;
    public event Action<string>? TargetPressed;
    public event Action? EnterCombatPressed;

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
        left.OffsetBottom = -92;
        root.AddChild(left);
        var leftCol = new VBoxContainer();
        left.AddChild(leftCol);
        leftCol.AddChild(MakeLabel("Retinue", 16, Gold));
        _roster = new VBoxContainer();
        leftCol.AddChild(_roster);

        var right = MakePanel();
        right.SetAnchorsPreset(Control.LayoutPreset.RightWide);
        right.OffsetLeft = -308;
        right.OffsetTop = 8;
        right.OffsetRight = -8;
        right.OffsetBottom = -92;
        root.AddChild(right);
        var rightCol = new VBoxContainer();
        right.AddChild(rightCol);
        _objective = MakeLabel("Objective", 14, Gold);
        rightCol.AddChild(_objective);
        _turn = MakeLabel("", 12, Parchment);
        rightCol.AddChild(_turn);
        _intro = MakeLabel("", 11, Muted);
        rightCol.AddChild(_intro);
        rightCol.AddChild(MakeLabel("Combat Log", 14, Gold));
        _log = new VBoxContainer();
        rightCol.AddChild(_log);
        _legend = MakeLabel("Half cover · Full cover · Wall · Reachable · Attackable", 11, Muted);
        rightCol.AddChild(_legend);

        var bottom = MakePanel();
        bottom.SetAnchorsPreset(Control.LayoutPreset.BottomWide);
        bottom.OffsetLeft = 236;
        bottom.OffsetTop = -86;
        bottom.OffsetRight = -316;
        bottom.OffsetBottom = -8;
        root.AddChild(bottom);
        var bottomCol = new VBoxContainer();
        bottom.AddChild(bottomCol);
        _budget = MakeLabel("", 12, Gold);
        bottomCol.AddChild(_budget);
        _ammo = MakeLabel("", 12, Parchment);
        bottomCol.AddChild(_ammo);
        _hotbar = new HBoxContainer();
        bottomCol.AddChild(_hotbar);
        _hotbarB = new HBoxContainer();
        bottomCol.AddChild(_hotbarB);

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
        _leave.OffsetTop = -118;
        _leave.Visible = false;
        root.AddChild(_leave);

        _reaction = MakePanel();
        _reaction.SetAnchorsPreset(Control.LayoutPreset.Center);
        _reaction.OffsetLeft = -200;
        _reaction.OffsetTop = -80;
        _reaction.OffsetRight = 200;
        _reaction.OffsetBottom = 80;
        _reaction.Visible = false;
        root.AddChild(_reaction);
        var reactCol = new VBoxContainer();
        _reaction.AddChild(reactCol);
        _reactionPrompt = MakeLabel("", 14, Gold);
        reactCol.AddChild(_reactionPrompt);
        _reactionButtons = new HBoxContainer();
        reactCol.AddChild(_reactionButtons);

        _transition = MakePanel();
        _transition.SetAnchorsPreset(Control.LayoutPreset.Center);
        _transition.OffsetLeft = -280;
        _transition.OffsetTop = -160;
        _transition.OffsetRight = 280;
        _transition.OffsetBottom = 160;
        _transition.Visible = false;
        root.AddChild(_transition);
        var transCol = new VBoxContainer();
        _transition.AddChild(transCol);
        transCol.AddChild(MakeLabel("Confrontation", 18, Gold));
        _transitionBody = MakeLabel("", 13, Parchment);
        transCol.AddChild(_transitionBody);
        _transitionEnter = MakeButton("Enter the confrontation", () => EnterCombatPressed?.Invoke());
        transCol.AddChild(_transitionEnter);
    }

    public void Bind(BattleView battle, string hoverText, IReadOnlyDictionary<string, string>? unitStatus = null)
    {
        _transition.Visible = false;
        _objective.Text = $"Objective: {battle.Objective}";
        _turn.Text = string.IsNullOrEmpty(battle.TurnPrompt) ? battle.TurnOrderStrip : battle.TurnPrompt;
        _intro.Text = battle.Intro;
        _budget.Text = FormatBudget(battle);
        _ammo.Text = string.IsNullOrEmpty(battle.LoadoutSummary) ? "" : battle.LoadoutSummary;
        _hover.Text = hoverText;
        _banner.Text = battle.StatusBanner;
        _leave.Visible = battle.Status != "active";
        _leave.Text = battle.LeaveLabel;
        _legend.Text = battle.Legend.Count == 0
            ? "Half cover · Full cover · Wall · Reachable · Attackable"
            : string.Join("  ", battle.Legend);

        Clear(_roster);
        foreach (var row in battle.Roster.Where(r => !r.IsFoe))
        {
            var pips = ActionPips(row.Active ? battle.HalfActionsLeft : 0);
            var ammo = string.IsNullOrEmpty(row.Ammo) ? "" : $"  {row.Ammo}";
            var down = row.Alive ? "" : "  DOWN";
            var extra = unitStatus is not null && unitStatus.TryGetValue(row.UnitId, out var status) && !string.IsNullOrEmpty(status)
                ? "  " + status
                : "";
            _roster.AddChild(MakeLabel($"{row.Callsign}  {row.Name}\n{row.Wounds}/{row.MaxWounds}{ammo}  {pips}{down}{extra}", 12, row.Active ? Gold : Parchment));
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
        Clear(_hotbarB);
        var actions = HotbarActions(battle).ToList();
        foreach (var action in actions.Take(5))
        {
            var id = action.Id;
            _hotbar.AddChild(MakeButton(action.Label, () => ActionPressed?.Invoke(id), action.Enabled));
        }
        foreach (var action in actions.Skip(5))
        {
            var id = action.Id;
            _hotbarB.AddChild(MakeButton(action.Label, () => ActionPressed?.Invoke(id), action.Enabled));
        }

        Clear(_reactionButtons);
        _reaction.Visible = battle.PendingReaction;
        if (battle.PendingReaction)
        {
            _reactionPrompt.Text = battle.ReactionPrompt;
            _reactionButtons.AddChild(MakeButton("Dodge [Reaction]", () => ReactionPressed?.Invoke("dodge"), battle.CanDodge));
            _reactionButtons.AddChild(MakeButton("Parry [Reaction]", () => ReactionPressed?.Invoke("parry"), battle.CanParry));
            _reactionButtons.AddChild(MakeButton("Take the Hit", () => ReactionPressed?.Invoke("take_hit")));
        }
    }

    public void BindExploration(string roomName, string hoverText)
    {
        _transition.Visible = false;
        _reaction.Visible = false;
        _leave.Visible = false;
        _banner.Text = "";
        _objective.Text = roomName;
        _turn.Text = "Explore the room. Click a hotspot, NPC, or exit.";
        _intro.Text = "";
        _budget.Text = "";
        _ammo.Text = "";
        _hover.Text = hoverText;
        _legend.Text = "Hotspot · NPC · [Travel → Destination] · Retinue";
        Clear(_roster);
        Clear(_log);
        Clear(_hotbar);
        Clear(_hotbarB);
    }

    public void ShowTransition(string narrative, string objective, string callsigns, string legend, string roster)
    {
        _transition.Visible = true;
        _reaction.Visible = false;
        _transitionBody.Text = string.Join("\n\n", new[]
        {
            narrative,
            "Objective: " + objective,
            "Callsigns: " + callsigns,
            legend,
            roster,
        }.Where(line => !string.IsNullOrWhiteSpace(line)));
    }

    public void HideTransition() => _transition.Visible = false;

    public bool TransitionVisible => _transition.Visible;

    public IReadOnlyList<string> HotbarLabels()
    {
        var labels = new List<string>();
        foreach (var child in _hotbar.GetChildren().Concat(_hotbarB.GetChildren()))
            if (child is Button button) labels.Add(button.Text);
        return labels;
    }

    static IEnumerable<ShellBattleAction> HotbarActions(BattleView battle)
    {
        string[] order = ["attack", "semi_burst", "full_burst", "clear_jam", "aim", "reload", "stance", "end_turn"];
        foreach (var id in order)
        {
            var action = battle.Actions.FirstOrDefault(a => a.Id == id);
            if (action is null) continue;
            if (id == "semi_burst" && action.Reason == "weapon cannot use that firing mode") continue;
            if (id == "full_burst" && action.Reason == "weapon cannot use that firing mode") continue;
            if (id == "clear_jam" && !action.Enabled && action.Reason == "weapon is not jammed") continue;
            if (id == "stance")
                yield return new ShellBattleAction { Id = "stance", Label = "Overwatch [" + action.Cost + "]", Cost = action.Cost, Enabled = action.Enabled, Reason = action.Reason };
            else
                yield return action;
        }
    }

    static string FormatBudget(BattleView battle)
    {
        if (string.IsNullOrEmpty(battle.ActionBudget)) return "";
        var halves = battle.HalfActionsLeft;
        var full = halves >= 2 ? "Full ready" : "no Full";
        var half = halves >= 1 ? "Half ready" : "no Half";
        var reaction = battle.ReactionAvailable ? "Reaction Ready" : "Reaction Spent";
        return $"{battle.ActionBudget}  ·  {half} / {full} / {reaction}";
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

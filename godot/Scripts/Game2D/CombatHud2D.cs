using Godot;
using VesperInquest.Core;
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
    HBoxContainer _powerPicker = null!;
    PanelContainer _reaction = null!;
    Label _reactionPrompt = null!;
    HBoxContainer _reactionButtons = null!;
    Label _banner = null!;
    Button _leave = null!;
    PanelContainer _transition = null!;
    Label _transitionBody = null!;
    Button _transitionEnter = null!;
    PanelContainer _leftPanel = null!;
    PanelContainer _rightPanel = null!;
    PanelContainer _bottomPanel = null!;
    bool _explorationChrome;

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

        _leftPanel = MakePanel();
        _leftPanel.SetAnchorsPreset(Control.LayoutPreset.LeftWide);
        root.AddChild(_leftPanel);
        var leftCol = new VBoxContainer();
        _leftPanel.AddChild(leftCol);
        leftCol.AddChild(MakeLabel("Retinue", 16, Gold));
        _roster = new VBoxContainer();
        leftCol.AddChild(_roster);

        _rightPanel = MakePanel();
        _rightPanel.SetAnchorsPreset(Control.LayoutPreset.RightWide);
        root.AddChild(_rightPanel);
        var rightCol = new VBoxContainer();
        _rightPanel.AddChild(rightCol);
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

        _bottomPanel = MakePanel();
        _bottomPanel.SetAnchorsPreset(Control.LayoutPreset.BottomWide);
        root.AddChild(_bottomPanel);
        var bottomCol = new VBoxContainer();
        _bottomPanel.AddChild(bottomCol);
        _budget = MakeLabel("", 12, Gold);
        bottomCol.AddChild(_budget);
        _ammo = MakeLabel("", 11, Parchment);
        _ammo.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _ammo.MaxLinesVisible = 2;
        bottomCol.AddChild(_ammo);
        _hotbar = new HBoxContainer();
        bottomCol.AddChild(_hotbar);
        _hotbarB = new HBoxContainer();
        bottomCol.AddChild(_hotbarB);
        _powerPicker = new HBoxContainer();
        bottomCol.AddChild(_powerPicker);

        _hover = MakeLabel("", 12, Parchment);
        _hover.SetAnchorsPreset(Control.LayoutPreset.CenterTop);
        _hover.HorizontalAlignment = HorizontalAlignment.Center;
        _hover.AutowrapMode = TextServer.AutowrapMode.Off;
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
        _transition.ClipContents = true;
        _transition.AddThemeStyleboxOverride("panel", new StyleBoxFlat
        {
            BgColor = new Color("241e18"),
            BorderColor = Gold,
            BorderWidthBottom = 1,
            BorderWidthTop = 1,
            BorderWidthLeft = 1,
            BorderWidthRight = 1,
            ContentMarginLeft = 8,
            ContentMarginRight = 8,
            ContentMarginTop = 6,
            ContentMarginBottom = 6,
        });
        _transition.Visible = false;
        root.AddChild(_transition);
        var transCol = new VBoxContainer();
        _transition.AddChild(transCol);
        transCol.AddChild(MakeLabel("Confrontation", 18, Gold));
        _transitionBody = MakeLabel("", 13, Parchment);
        transCol.AddChild(_transitionBody);
        _transitionEnter = MakeButton("Enter the confrontation", () => EnterCombatPressed?.Invoke());
        transCol.AddChild(_transitionEnter);
        LayoutChrome();
        GetViewport().SizeChanged += LayoutChrome;
    }

    public override void _ExitTree()
    {
        var viewport = GetViewport();
        if (viewport is not null)
            viewport.SizeChanged -= LayoutChrome;
    }

    public void SetExplorationChrome(bool exploring)
    {
        _explorationChrome = exploring;
        LayoutChrome();
    }

    void LayoutChrome()
    {
        if (_leftPanel is null) return;
        var view = GetViewport().GetVisibleRect().Size;
        var leftWidth = Mathf.Clamp(view.X * 0.18f, 196f, 248f);
        var rightWidth = Mathf.Clamp(view.X * 0.24f, 268f, 340f);
        var bottomHeight = view.Y < 760f ? 118f : 128f;

        _leftPanel.Visible = !_explorationChrome;
        _rightPanel.Visible = !_explorationChrome;
        _bottomPanel.Visible = !_explorationChrome;
        _leftPanel.MouseFilter = _explorationChrome ? Control.MouseFilterEnum.Ignore : Control.MouseFilterEnum.Stop;
        _rightPanel.MouseFilter = _explorationChrome ? Control.MouseFilterEnum.Ignore : Control.MouseFilterEnum.Stop;
        _bottomPanel.MouseFilter = _explorationChrome ? Control.MouseFilterEnum.Ignore : Control.MouseFilterEnum.Stop;
        _hover.MouseFilter = Control.MouseFilterEnum.Ignore;
        _banner.MouseFilter = Control.MouseFilterEnum.Ignore;
        _reaction.MouseFilter = _reaction.Visible ? Control.MouseFilterEnum.Stop : Control.MouseFilterEnum.Ignore;
        _transition.MouseFilter = _transition.Visible ? Control.MouseFilterEnum.Stop : Control.MouseFilterEnum.Ignore;
        _leave.MouseFilter = _leave.Visible ? Control.MouseFilterEnum.Stop : Control.MouseFilterEnum.Ignore;

        _leftPanel.OffsetLeft = 8;
        _leftPanel.OffsetTop = 8;
        _leftPanel.OffsetRight = 8 + leftWidth;
        _leftPanel.OffsetBottom = -(bottomHeight + 8);

        _rightPanel.OffsetLeft = -(rightWidth + 8);
        _rightPanel.OffsetTop = 8;
        _rightPanel.OffsetRight = -8;
        _rightPanel.OffsetBottom = -(bottomHeight + 8);

        _bottomPanel.OffsetLeft = _explorationChrome ? 8 : leftWidth + 16;
        _bottomPanel.OffsetTop = -bottomHeight;
        _bottomPanel.OffsetRight = _explorationChrome ? -8 : -(rightWidth + 16);
        _bottomPanel.OffsetBottom = -10;

        var overlayReserve = _explorationChrome ? OverlayReserve(view.X) : 0f;
        var boardWidth = Mathf.Max(320f, view.X - overlayReserve);
        var halfW = Mathf.Min(280f, boardWidth * 0.42f);
        var halfH = Mathf.Min(168f, view.Y * 0.28f);
        var centreX = _explorationChrome ? boardWidth * 0.5f - view.X * 0.5f : 0f;
        _transition.OffsetLeft = centreX - halfW;
        _transition.OffsetRight = centreX + halfW;
        _transition.OffsetTop = -halfH;
        _transition.OffsetBottom = halfH;

        _leave.OffsetLeft = -90;
        _leave.OffsetRight = 90;
        _leave.OffsetTop = -(bottomHeight + 36);
        _leave.OffsetBottom = -(bottomHeight + 4);

        var hoverWidth = Mathf.Min(520f, Mathf.Max(240f, view.X - leftWidth - rightWidth - 48f));
        _hover.OffsetLeft = -hoverWidth * 0.5f;
        _hover.OffsetRight = hoverWidth * 0.5f;
        _hover.OffsetTop = 8;
        _hover.OffsetBottom = 32;
        _banner.OffsetLeft = -hoverWidth * 0.5f;
        _banner.OffsetRight = hoverWidth * 0.5f;
        _banner.OffsetTop = 34;
        _banner.OffsetBottom = 62;
        _banner.HorizontalAlignment = HorizontalAlignment.Center;
    }

    public static float OverlayReserve(float viewportWidth) =>
        Mathf.Clamp(viewportWidth * 0.36f, 380f, 520f);

    public void Bind(BattleView battle, string hoverText, IReadOnlyDictionary<string, string>? unitStatus = null)
    {
        SetExplorationChrome(false);
        _transition.Visible = false;
        _objective.Text = "Objective: " + KeepTogether(battle.Objective);
        _objective.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _turn.Text = string.IsNullOrEmpty(battle.TurnPrompt) ? battle.TurnOrderStrip : battle.TurnPrompt;
        _intro.Text = _transition.Visible ? "" : battle.Intro;
        _intro.Visible = !_transition.Visible;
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
        foreach (var line in battle.CombatLog.Where(entry => !entry.Contains(" takes a turn.", StringComparison.Ordinal)).Take(12))
            _log.AddChild(MakeLabel(line, 11, Muted));

        Clear(_hotbar);
        Clear(_hotbarB);
        var actions = HotbarActions(battle).ToList();
        foreach (var action in actions.Take(6))
        {
            var id = action.Id;
            _hotbar.AddChild(MakeButton(action.Label, () => ActionPressed?.Invoke(id), action.Enabled));
        }
        foreach (var action in actions.Skip(6))
        {
            var id = action.Id;
            _hotbarB.AddChild(MakeButton(action.Label, () => ActionPressed?.Invoke(id), action.Enabled));
        }

        Clear(_powerPicker);
        Clear(_reactionButtons);
        _reaction.Visible = battle.PendingReaction;
        _reaction.MouseFilter = battle.PendingReaction ? Control.MouseFilterEnum.Stop : Control.MouseFilterEnum.Ignore;
        if (battle.PendingReaction)
        {
            _reactionPrompt.Text = battle.ReactionPrompt;
            _reactionButtons.AddChild(MakeButton("Dodge [Reaction]", () => ReactionPressed?.Invoke("dodge"), battle.CanDodge));
            _reactionButtons.AddChild(MakeButton("Parry [Reaction]", () => ReactionPressed?.Invoke("parry"), battle.CanParry));
            _reactionButtons.AddChild(MakeButton("Take the Hit", () => ReactionPressed?.Invoke("take_hit")));
        }
        _leave.MouseFilter = _leave.Visible ? Control.MouseFilterEnum.Stop : Control.MouseFilterEnum.Ignore;
    }

    public void BindExploration(string roomName, string hoverText)
    {
        SetExplorationChrome(true);
        _transition.Visible = false;
        _reaction.Visible = false;
        _leave.Visible = false;
        _banner.Text = "";
        _objective.Text = roomName;
        _turn.Text = "Explore the room. Click a hotspot, NPC, or exit.";
        _intro.Text = "";
        _budget.Text = "";
        _ammo.Text = "";
        _hover.Text = string.IsNullOrEmpty(hoverText) ? roomName : hoverText;
        _hover.MouseFilter = Control.MouseFilterEnum.Ignore;
        _transition.MouseFilter = _transition.Visible ? Control.MouseFilterEnum.Stop : Control.MouseFilterEnum.Ignore;
        _legend.Text = "Hotspot · NPC · [Travel → Destination] · Retinue";
        Clear(_roster);
        Clear(_log);
        Clear(_hotbar);
        Clear(_hotbarB);
        Clear(_powerPicker);
    }

    public void ShowTransition(string narrative, string objective, string callsigns, string legend, string roster, string enterLabel = "Enter the confrontation", bool enterEnabled = true)
    {
        LayoutChrome();
        _transition.Visible = true;
        _transition.MouseFilter = Control.MouseFilterEnum.Stop;
        _hover.Text = "";
        _hover.Visible = false;
        _intro.Text = "";
        _intro.Visible = false;
        _reaction.Visible = false;
        _reaction.MouseFilter = Control.MouseFilterEnum.Ignore;
        _transitionEnter.Text = enterLabel;
        _transitionEnter.Disabled = !enterEnabled;
        _transitionBody.Text = string.Join("\n\n", new[]
        {
            narrative,
            "Objective: " + objective,
            "Callsigns: " + callsigns,
            legend,
            roster,
        }.Where(line => !string.IsNullOrWhiteSpace(line)));
        LayoutChrome();
    }

    public void HideTransition()
    {
        _transition.Visible = false;
        _transition.MouseFilter = Control.MouseFilterEnum.Ignore;
        _hover.Visible = true;
        _intro.Visible = true;
    }

    public void ClearBattleResult()
    {
        _leave.Visible = false;
        _leave.MouseFilter = Control.MouseFilterEnum.Ignore;
        _banner.Text = "";
    }

    public bool LeaveVisible => _leave.Visible;
    public bool LeaveIgnoresMouse => _leave.MouseFilter == Control.MouseFilterEnum.Ignore;

    static string KeepTogether(string text)
    {
        if (string.IsNullOrEmpty(text)) return text;
        var chars = text.ToCharArray();
        var depth = 0;
        for (var i = 0; i < chars.Length; i++)
        {
            if (chars[i] == '(') depth++;
            else if (chars[i] == ')' && depth > 0) depth--;
            else if (chars[i] == ' ' && depth > 0) chars[i] = '\u00A0';
        }
        return new string(chars);
    }

    public bool TransitionVisible => _transition.Visible;

    public void ShowPowerPicker(IReadOnlyList<ShellBattleAction> powers)
    {
        Clear(_powerPicker);
        _powerPicker.Visible = false;
        if (powers.Count == 0) return;
        Clear(_hotbarB);
        foreach (var power in powers)
        {
            var id = power.Id;
            _hotbarB.AddChild(MakeButton("Cast " + power.Label.Replace("Focus ", ""), () => ActionPressed?.Invoke(id), power.Enabled));
        }
        _hotbarB.AddChild(MakeButton("Cancel", () => ActionPressed?.Invoke("cancel_power_picker")));
    }

    public IReadOnlyList<string> HotbarLabels()
    {
        var labels = new List<string>();
        foreach (var child in _hotbar.GetChildren().Concat(_hotbarB.GetChildren()))
            if (child is Button button) labels.Add(button.Text);
        return labels;
    }

    static IEnumerable<ShellBattleAction> HotbarActions(BattleView battle)
    {
        string[] order = ["attack", "semi_burst", "full_burst", "clear_jam", "aim", "reload", "stance", "disengage", "focus_power", "end_turn"];
        foreach (var id in order)
        {
            if (id == "focus_power")
            {
                var powers = battle.Actions.Where(a => a.Id.StartsWith("use_power:", StringComparison.Ordinal)).ToList();
                if (powers.Count == 0) continue;
                yield return new ShellBattleAction
                {
                    Id = "focus_power",
                    Label = "Focus Power",
                    Enabled = powers.Any(power => power.Enabled),
                    Reason = powers.Any(power => power.Enabled) ? "" : powers[0].Reason,
                };
                foreach (var drop in battle.Actions.Where(a => a.Id.StartsWith("end_sustain:", StringComparison.Ordinal)))
                    yield return drop;
                continue;
            }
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
        var label = new Label { Text = text, AutowrapMode = TextServer.AutowrapMode.WordSmart, MouseFilter = Control.MouseFilterEnum.Ignore };
        label.AddThemeColorOverride("font_color", color);
        label.AddThemeFontSizeOverride("font_size", size);
        return label;
    }

    static Button MakeButton(string text, Action pressed, bool enabled = true)
    {
        var button = new Button { Text = text, Disabled = !enabled, AutowrapMode = TextServer.AutowrapMode.Off };
        button.AddThemeColorOverride("font_color", Parchment);
        button.AddThemeColorOverride("font_hover_color", Gold);
        button.AddThemeColorOverride("font_disabled_color", Muted);
        button.AddThemeFontSizeOverride("font_size", 12);
        var style = new StyleBoxFlat { BgColor = Panel, BorderColor = Gold, BorderWidthBottom = 1, BorderWidthTop = 1, BorderWidthLeft = 1, BorderWidthRight = 1, ContentMarginLeft = 6, ContentMarginRight = 6, ContentMarginTop = 3, ContentMarginBottom = 3 };
        var hover = new StyleBoxFlat { BgColor = new Color("2e261c"), BorderColor = Gold, BorderWidthBottom = 1, BorderWidthTop = 1, BorderWidthLeft = 1, BorderWidthRight = 1, ContentMarginLeft = 6, ContentMarginRight = 6, ContentMarginTop = 3, ContentMarginBottom = 3 };
        button.AddThemeStyleboxOverride("normal", style);
        button.AddThemeStyleboxOverride("hover", hover);
        button.AddThemeStyleboxOverride("pressed", hover);
        button.AddThemeStyleboxOverride("disabled", style);
        button.Pressed += pressed;
        return button;
    }
}

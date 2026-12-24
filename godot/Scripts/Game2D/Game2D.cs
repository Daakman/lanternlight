using Godot;
using Lanternfall.Core;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

/// <summary>
/// Fresh 2D isometric front-end over GameShell. Non-combat screens use
/// grimdark overlays; tactical combat uses the clickable diamond board.
/// </summary>
public partial class Game2D : Node2D
{
    static readonly Color Iron = new("1a1612");
    static readonly Color PanelIron = new("241e18");
    static readonly Color Gold = new("d4a017");
    static readonly Color Parchment = new("e8dcc8");
    static readonly Color Muted = new("a89880");
    static readonly Color Danger = new("8b3a2a");

    GameShell _shell = null!;
    TacticalBoard2D _board = null!;
    ExplorationBoard2D _explore = null!;
    IsoCamera2D _camera = null!;
    CombatHud2D _hud = null!;
    CanvasLayer _overlayLayer = null!;
    Control _overlay = null!;
    ColorRect _overlayFill = null!;
    VBoxContainer _root = null!;
    Label _status = null!;
    Label _error = null!;
    ScrollContainer _bodyScroll = null!;
    VBoxContainer _body = null!;
    LineEdit? _nameEdit;
    ShellScreen? _lastScreen;
    int _lastCharGenStep = -1;
    string _selectedMemberId = "";
    string _selectedActionId = "recuperate";
    string _selectedFactionId = "";
    int? _hoverX;
    int? _hoverY;
    string _lastBoardKey = "";
    string _dataDir = "";
    System.Text.Json.JsonElement _isoRooms;
    bool _combatArmed;
    bool _exploreSafehouse;
    string _battleIntroKey = "";
    bool _battleIntroConfirmed;
    bool _scrollToDowntime;
    Label? _downtimeAnchor;

    public int SeedOverride { get; set; }
    public GameShell Shell => _shell;
    public TacticalBoard2D Board => _board;
    public ExplorationBoard2D Explore => _explore;
    public CombatHud2D Hud => _hud;
    public bool BoardVisible => _board.Visible;
    public bool ExploreVisible => _explore.Visible;

    public override void _Ready()
    {
        var saveDir = Path.Combine(OS.GetUserDataDir(), "saves");
        var seed = SeedOverride;
        foreach (var arg in OS.GetCmdlineUserArgs())
        {
            if (arg.StartsWith("--seed=") && int.TryParse(arg["--seed=".Length..], out var parsed))
                seed = parsed;
        }
        if (seed == 0)
            seed = (int)(Time.GetUnixTimeFromSystem() % int.MaxValue);
        if (seed == 0) seed = 1;
        _dataDir = FindDataDir();
        _isoRooms = IsoRoomCatalog.Load(_dataDir);
        _shell = new GameShell(_dataDir, seed: seed, saveDirectory: saveDir);

        var bg = new ColorRect { Color = Iron, MouseFilter = Control.MouseFilterEnum.Ignore };
        var bgLayer = new CanvasLayer { Layer = -1 };
        AddChild(bgLayer);
        var bgRoot = new Control();
        bgRoot.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        bgLayer.AddChild(bgRoot);
        bg.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        bgRoot.AddChild(bg);

        _board = new TacticalBoard2D { Name = "TacticalBoard2D", Visible = false };
        AddChild(_board);
        _board.TileClicked += OnBoardTile;

        _explore = new ExplorationBoard2D { Name = "ExplorationBoard2D", Visible = false };
        AddChild(_explore);
        _explore.TileClicked += OnExploreTile;

        _camera = new IsoCamera2D { Name = "IsoCamera2D" };
        AddChild(_camera);
        _camera.MakeCurrent();

        _hud = new CombatHud2D { Name = "CombatHud2D", Visible = false };
        AddChild(_hud);
        _hud.ActionPressed += PressHotbar;
        _hud.ReactionPressed += ResolveBoardReaction;
        _hud.LeavePressed += () => { _shell.LeaveBattle(); Render(); };
        _hud.TargetPressed += ClickTarget;
        _hud.EnterCombatPressed += EnterArmedCombat;

        BuildOverlay();
        GetViewport().SizeChanged += OnViewportResized;
        Render();
    }

    public override void _ExitTree()
    {
        var viewport = GetViewport();
        if (viewport is not null)
            viewport.SizeChanged -= OnViewportResized;
    }

    void OnViewportResized()
    {
        var exploring = IsExplorationScreen(_shell.Screen);
        LayoutOverlay(exploring);
        _camera.RefreshClamp();
    }

    public override void _Process(double delta)
    {
        if (_shell.Screen == ShellScreen.Battle)
        {
            var world = _board.GetGlobalMousePosition();
            if (_board.TryPick(world, out var hx, out var hy))
            {
                if (_hoverX != hx || _hoverY != hy)
                {
                    _hoverX = hx;
                    _hoverY = hy;
                    RenderBattle();
                }
            }
        }
        else if (_explore.Visible)
        {
            var world = _explore.GetGlobalMousePosition();
            if (_explore.TryPick(world, out var hx, out var hy) && (_hoverX != hx || _hoverY != hy))
            {
                _hoverX = hx;
                _hoverY = hy;
                _explore.SetHover(hx, hy);
                _hud.BindExploration(_explore.View.Name, _explore.HoverText);
            }
        }
        if (_shell.Screen != ShellScreen.Battle) { _ = delta; return; }
        var battle = _shell.Battle();
        if (!battle.PlayerTurn && !battle.PendingReaction && battle.Status == "active")
        {
            _shell.StepAiUntilPlayer();
            Render();
        }
        _ = delta;
    }

    public void ClickBoardTile(int x, int y) => OnBoardTile(x, y);

    public void ClickExploreTile(int x, int y) => OnExploreTile(x, y);

    Dictionary<string, string> UnitStatus()
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        if (_shell.Encounter is null) return result;
        foreach (var combatant in _shell.Encounter.Combatants.Values)
        {
            var bits = new List<string>();
            if (combatant.Conditions.Contains("stunned")) bits.Add("Stunned");
            if (combatant.Fatigue > 0 || combatant.Conditions.Contains("fatigued")) bits.Add("Fatigue");
            if (combatant.Conditions.Contains("bleeding")) bits.Add("Blood Loss");
            if (combatant.Conditions.Contains("prone")) bits.Add("Prone");
            if (combatant.Conditions.Contains("downed") || combatant.Wounds <= 0) bits.Add("Downed");
            if (combatant.Jammed) bits.Add("Jammed");
            if (bits.Count > 0) result[combatant.Id] = string.Join(", ", bits);
        }
        return result;
    }

    public void ClickTarget(string unitId)
    {
        _shell.SelectTarget(unitId);
        if (_shell.Screen == ShellScreen.Battle && _shell.Battle().PlayerTurn && !_shell.Battle().PendingReaction)
            _shell.Attack(unitId);
        Render();
    }

    public void PressHotbar(string actionId)
    {
        switch (actionId)
        {
            case "attack":
                _shell.Attack(_shell.SelectedTargetId);
                break;
            case "semi_burst":
                _shell.SemiBurst(_shell.SelectedTargetId);
                break;
            case "full_burst":
                _shell.FullBurst(_shell.SelectedTargetId);
                break;
            case "aim":
                _shell.Aim();
                break;
            case "reload":
                _shell.Reload();
                break;
            case "clear_jam":
                _shell.ClearJam();
                break;
            case "stance":
            case "overwatch":
                _shell.DefensiveStance();
                break;
            case "disengage":
                _shell.BeginPendingAction("disengage");
                break;
            case "end_turn":
                _shell.EndTurn();
                break;
        }
        Render();
    }

    public void ResolveBoardReaction(string choice)
    {
        _shell.ResolveReaction(choice);
        Render();
    }

    void OnBoardTile(int x, int y)
    {
        if (_shell.Screen != ShellScreen.Battle)
        {
            OnExploreTile(x, y);
            return;
        }
        var battle = _shell.Battle();
        if (battle.PendingReaction || battle.Status != "active") return;
        var tile = battle.Tiles.FirstOrDefault(t => t.X == x && t.Y == y);
        if (battle.PendingAction == "disengage")
        {
            _shell.Disengage(x, y);
            Render();
            return;
        }
        if (tile?.IsFoe == true && tile.UnitId is string foe)
        {
            ClickTarget(foe);
            return;
        }
        var reachable = _shell.ReachableMoveTiles();
        if (reachable.Any(t => t.X == x && t.Y == y))
            _shell.TryMoveTo(x, y);
        else
            _shell.ClickTile(x, y);
        Render();
    }

    void BuildOverlay()
    {
        _overlayLayer = new CanvasLayer { Layer = 10, Name = "NarrativeOverlay" };
        AddChild(_overlayLayer);
        _overlay = new Control { Name = "OverlayRoot" };
        _overlay.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        _overlayLayer.AddChild(_overlay);

        _overlayFill = new ColorRect { Color = Iron, MouseFilter = Control.MouseFilterEnum.Ignore };
        _overlayFill.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        _overlay.AddChild(_overlayFill);

        _root = new VBoxContainer();
        _root.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        _root.OffsetLeft = 16;
        _root.OffsetTop = 12;
        _root.OffsetRight = -16;
        _root.OffsetBottom = -12;
        _root.AddThemeConstantOverride("separation", 8);
        _overlay.AddChild(_root);

        _status = MakeLabel("Lanternfall", 22, Gold);
        _root.AddChild(_status);
        _error = MakeLabel("", 14, Danger);
        _root.AddChild(_error);

        _bodyScroll = new ScrollContainer { SizeFlagsVertical = Control.SizeFlags.ExpandFill, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        _root.AddChild(_bodyScroll);
        _body = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        _body.AddThemeConstantOverride("separation", 8);
        _bodyScroll.AddChild(_body);
    }

    void Render()
    {
        _nameEdit = null;
        _downtimeAnchor = null;
        foreach (var child in _body.GetChildren().ToArray())
        {
            _body.RemoveChild(child);
            child.QueueFree();
        }
        _error.Text = _shell.LastError;
        _status.Text = _shell.Screen switch
        {
            ShellScreen.Title => "Lanternfall  ·  The Emberreach Arc",
            ShellScreen.CharGen => "Character Creation",
            ShellScreen.Hub => "Safe House",
            ShellScreen.Case => "Case File",
            ShellScreen.Battle => "Tactical Board",
            ShellScreen.Epilogue => "Campaign Epilogue",
            ShellScreen.Load => "Load Saved Game",
            ShellScreen.Save => "Save Game",
            ShellScreen.Loadout => "Loadout",
            ShellScreen.SpendXp => "Spend Experience",
            _ => "Lanternfall",
        };

        var inBattle = _shell.Screen == ShellScreen.Battle;
        var exploring = IsExplorationScreen(_shell.Screen);
        _board.Visible = inBattle;
        _explore.Visible = exploring;
        _hud.Visible = inBattle || exploring;
        _hud.SetExplorationChrome(exploring && !inBattle);
        _overlayLayer.Visible = !inBattle;
        _camera.Enabled = inBattle || exploring;
        LayoutOverlay(exploring);

        if (inBattle)
        {
            _combatArmed = false;
            RenderBattle();
            MaybeShowBattleIntro();
            return;
        }

        if (_shell.Screen == ShellScreen.Hub) _exploreSafehouse = true;
        if (_shell.Screen == ShellScreen.Case) _exploreSafehouse = false;

        var chargenStep = _shell.Screen == ShellScreen.CharGen ? _shell.CharGenScreen().Step : -1;
        var resetScroll = _lastScreen != _shell.Screen
            || (_shell.Screen == ShellScreen.CharGen && _lastCharGenStep != chargenStep);
        _lastScreen = _shell.Screen;
        _lastCharGenStep = chargenStep;
        switch (_shell.Screen)
        {
            case ShellScreen.Title: RenderTitle(); break;
            case ShellScreen.CharGen: RenderCharGen(); break;
            case ShellScreen.Hub: RenderHub(); break;
            case ShellScreen.Case: RenderCase(); break;
            case ShellScreen.Epilogue: RenderEpilogue(); break;
            case ShellScreen.Load: RenderLoad(); break;
            case ShellScreen.Save: RenderSave(); break;
            case ShellScreen.Loadout: RenderLoadout(); break;
            case ShellScreen.SpendXp: RenderSpendXp(); break;
        }
        if (exploring)
            RenderExploration();
        if (resetScroll)
            _bodyScroll.ScrollVertical = 0;
        if (_scrollToDowntime && _downtimeAnchor is not null)
        {
            _bodyScroll.EnsureControlVisible(_downtimeAnchor);
            _scrollToDowntime = false;
        }
    }

    static bool IsExplorationScreen(ShellScreen screen) =>
        screen is ShellScreen.Hub or ShellScreen.Case or ShellScreen.Loadout or ShellScreen.SpendXp or ShellScreen.Save;

    void LayoutOverlay(bool exploring)
    {
        var view = GetViewport().GetVisibleRect().Size;
        if (exploring)
        {
            var panel = view.X < 900
                ? Math.Max(240, view.X)
                : CombatHud2D.OverlayReserve(view.X);
            _overlayFill.SetAnchorsPreset(Control.LayoutPreset.RightWide);
            _overlayFill.OffsetLeft = -panel;
            _overlayFill.OffsetRight = 0;
            _overlayFill.OffsetTop = 0;
            _overlayFill.OffsetBottom = 0;
            _root.SetAnchorsPreset(Control.LayoutPreset.RightWide);
            _root.OffsetLeft = -(panel - 12);
            _root.OffsetRight = -12;
            _root.OffsetTop = 12;
            _root.OffsetBottom = -12;
            _overlay.MouseFilter = Control.MouseFilterEnum.Ignore;
            _root.MouseFilter = Control.MouseFilterEnum.Stop;
            _body.CustomMinimumSize = new Vector2(Math.Max(240, panel - 36), 0);
        }
        else
        {
            _overlayFill.SetAnchorsPreset(Control.LayoutPreset.FullRect);
            _overlayFill.OffsetLeft = 0;
            _overlayFill.OffsetRight = 0;
            _overlayFill.OffsetTop = 0;
            _overlayFill.OffsetBottom = 0;
            _root.SetAnchorsPreset(Control.LayoutPreset.FullRect);
            _root.OffsetLeft = 16;
            _root.OffsetTop = 12;
            _root.OffsetRight = -16;
            _root.OffsetBottom = -12;
            _overlay.MouseFilter = Control.MouseFilterEnum.Stop;
            _root.MouseFilter = Control.MouseFilterEnum.Stop;
            _body.CustomMinimumSize = new Vector2(Math.Max(320, view.X - 48), 0);
        }
        _bodyScroll.HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled;
    }

    void RenderExploration()
    {
        var retinue = RetinueRows();
        IsoRoomView view;
        CaseView? caseView = null;
        if (_shell.Screen == ShellScreen.Hub || _exploreSafehouse)
        {
            var room = IsoRoomCatalog.Resolve(_isoRooms, null, null, "Safe House", safehouse: true);
            view = IsoRoomCatalog.BuildSafehouseView(room, retinue);
        }
        else if (_shell.CampaignState?.CurrentCaseId is string caseId && _shell.CampaignState.CaseState is not null)
        {
            caseView = _shell.Case();
            var sceneId = caseView.SceneId;
            var title = caseView.SceneTitle;
            var room = IsoRoomCatalog.Resolve(_isoRooms, caseId, sceneId, title, safehouse: false);
            var choices = caseView.Choices.Select(choice => new IsoRoomChoice
            {
                Id = choice.Id,
                Label = choice.Label,
                Travels = choice.Travels,
                Destination = choice.Destination,
            }).ToList();
            view = IsoRoomCatalog.BuildCaseView(room, retinue, choices, caseView.InDialogue ? caseView.DialogueNpc : null);
        }
        else
        {
            var room = IsoRoomCatalog.Resolve(_isoRooms, null, null, "Safe House", safehouse: true);
            view = IsoRoomCatalog.BuildSafehouseView(room, retinue);
        }
        _explore.Bind(view);
        _explore.SetHover(_hoverX, _hoverY);
        _hud.BindExploration(view.Name, _explore.HoverText);
        _camera.SetBoard(view.Width, view.Height);
        var focus = view.Actors.FirstOrDefault(actor => actor.Kind == "retinue") ?? view.Actors.FirstOrDefault();
        if (focus is not null)
            _camera.FocusTile(focus.X, focus.Y);
        if (caseView is { PendingEncounter: true })
            ShowCombatTransition();
        else
            _hud.HideTransition();
    }

    List<(string Id, string Name, string Role)> RetinueRows()
    {
        if (_shell.Party is null) return [];
        return _shell.Party.Members
            .Where(member => member.Active)
            .Select(member => (member.Id, string.IsNullOrEmpty(member.Name) ? member.Snapshot.Name : member.Name, member.Role))
            .ToList();
    }

    void ShowCombatTransition()
    {
        var battleReady = _shell.Case();
        var names = string.Join(", ", RetinueRows().Select((row, i) => (i == 0 ? "YOU" : i.ToString()) + " " + row.Name));
        var narrative = string.IsNullOrEmpty(battleReady.OutcomeNarrative) ? battleReady.Prose : battleReady.OutcomeNarrative;
        _hud.Visible = true;
        _hud.ShowTransition(
            narrative,
            "Defeat all hostile combatants",
            names,
            "Half cover · Full cover · Wall · Open ground",
            "Retinue: " + names);
        _combatArmed = true;
    }

    void MaybeShowBattleIntro()
    {
        var view = _shell.Battle();
        if (_battleIntroKey != view.MapId + view.Objective)
        {
            _battleIntroKey = view.MapId + view.Objective;
            _battleIntroConfirmed = false;
        }
        if (_battleIntroConfirmed)
        {
            _hud.HideTransition();
            return;
        }
        var callsigns = string.Join(", ", view.Roster.Select(row => $"{row.Callsign} {row.Name}"));
        var legend = view.Legend.Count == 0 ? "Half cover · Full cover · Wall" : string.Join(" · ", view.Legend);
        var roster = string.Join(" · ", view.Roster.Select(row => $"{row.Callsign} {row.Wounds}/{row.MaxWounds}"));
        _hud.ShowTransition(
            string.IsNullOrEmpty(view.Intro) ? "The retinue takes the grid." : view.Intro,
            view.Objective,
            callsigns,
            legend,
            roster);
    }

    void EnterArmedCombat()
    {
        if (_shell.Screen == ShellScreen.Battle)
        {
            _battleIntroConfirmed = true;
            _hud.HideTransition();
            Render();
            return;
        }
        _hud.HideTransition();
        _combatArmed = false;
        _shell.EnterPendingEncounter();
        Render();
    }

    void OnExploreTile(int x, int y)
    {
        if (!_explore.Visible) return;
        var item = _explore.View.InteractableAt(x, y);
        if (item is null)
        {
            var actor = _explore.View.Actors.FirstOrDefault(row => row.X == x && row.Y == y && row.Kind == "npc");
            if (actor is not null)
            {
                var speak = _shell.Screen == ShellScreen.Case
                    ? _shell.Case().Choices.FirstOrDefault(choice => choice.Label.Contains(actor.Name, StringComparison.OrdinalIgnoreCase) || choice.Id.StartsWith("dialogue:open:", StringComparison.Ordinal))
                    : null;
                if (speak is not null)
                {
                    _shell.ChooseCase(speak.Id);
                    Render();
                }
            }
            return;
        }
        if (!string.IsNullOrEmpty(item.Action))
        {
            switch (item.Action)
            {
                case "loadout": _shell.OpenLoadout(); break;
                case "spend_xp": _shell.OpenSpendXp(); break;
                case "save": _shell.OpenSave(); break;
                case "leave": _shell.LeaveSafehouse(); break;
                case "downtime":
                    _shell.OpenHub();
                    _scrollToDowntime = true;
                    break;
            }
            Render();
            return;
        }
        if (!string.IsNullOrEmpty(item.ChoiceId) && _shell.Screen == ShellScreen.Case)
        {
            _shell.ChooseCase(item.ChoiceId);
            Render();
        }
    }

    void RenderBattle()
    {
        var guard = 0;
        var view = _shell.Battle();
        while (!view.PlayerTurn && !view.PendingReaction && view.Status == "active" && guard++ < 32)
        {
            _shell.StepAiUntilPlayer();
            view = _shell.Battle();
        }
        var hoverTile = _hoverX is int hx && _hoverY is int hy
            ? IsoBoardView.FromBattle(view, _shell.ReachableMoveTiles(), _shell.AttackableEnemyIds(), _shell.UnitAmmo(), hx, hy).TileAt(hx, hy)
            : null;
        var board = IsoBoardView.FromBattle(view, _shell.ReachableMoveTiles(), _shell.AttackableEnemyIds(), _shell.UnitAmmo(), _hoverX, _hoverY);
        _board.Bind(board);
        _board.SetHover(_hoverX, _hoverY);
        _hud.Bind(view, hoverTile?.HoverText ?? _board.HoverText, UnitStatus());
        _camera.SetBoard(view.Width, view.Height);
        var key = $"{view.CurrentUnitId}:{view.Round}:{view.Status}";
        if (key != _lastBoardKey)
        {
            _lastBoardKey = key;
            var focus = view.Tiles.FirstOrDefault(t => t.UnitId == view.CurrentUnitId)
                ?? view.Tiles.FirstOrDefault(t => t.IsAlly);
            if (focus is not null)
                _camera.FocusTile(focus.X, focus.Y);
        }
    }

    void RenderTitle()
    {
        var view = _shell.Title();
        _body.AddChild(MakeLabel(view.Subtitle, 18, Gold));
        _body.AddChild(MakeWrap(view.Briefing));
        _body.AddChild(MakeButton("Start New Emberreach Campaign", () => { _shell.StartNewCampaign(); Render(); }));
        _body.AddChild(MakeButton("Load Saved Game", () => { _shell.OpenLoad(); Render(); }, view.CanLoad));
        _body.AddChild(MakeButton("Quick Tactical Skirmish", () => { _shell.QuickSkirmish(); Render(); }));
        _body.AddChild(MakeButton("Quit", () => GetTree().Quit()));
    }

    void RenderLoad()
    {
        var slots = _shell.ListSaveSlots();
        _body.AddChild(MakeWrap(slots.Count == 0 ? "No saved slots yet." : "Choose a slot:"));
        foreach (var slot in slots)
        {
            var name = slot;
            _body.AddChild(MakeButton($"Load {name}", () => { _shell.LoadGame(name); Render(); }));
        }
        _body.AddChild(MakeButton("Back", () => { _shell.GoTitle(); Render(); }));
    }

    void RenderSave()
    {
        _body.AddChild(MakeWrap("Choose a slot. Occupied slots ask you to confirm overwrite."));
        var occupied = _shell.ListSaveSlots().ToHashSet();
        foreach (var slot in GameShell.NamedSaveSlots)
        {
            var name = slot;
            if (occupied.Contains(name))
                _body.AddChild(MakeButton($"Overwrite {name}", () => { _shell.SaveGame(name, overwrite: true); Render(); }));
            else
                _body.AddChild(MakeButton($"Save to {name}", () => { _shell.SaveGame(name, overwrite: false); Render(); }));
        }
        _body.AddChild(MakeButton("Back", () => { _shell.CloseSave(); Render(); }));
    }

    void RenderCharGen()
    {
        var view = _shell.CharGenScreen();
        _body.AddChild(MakeLabel($"Step {view.Step + 1}: {view.StepName}", 18, Gold));
        if (!string.IsNullOrEmpty(view.Summary))
            _body.AddChild(MakeWrap(view.Summary));
        switch (view.Step)
        {
            case 0:
                _nameEdit = new LineEdit { Text = view.Name, PlaceholderText = "Acolyte name", SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
                StyleField(_nameEdit);
                _nameEdit.TextChanged += text => _shell.SetCharGenName(text);
                _body.AddChild(_nameEdit);
                break;
            case 1:
                AddOptions(view.Homeworlds, id => { _shell.SelectHomeworld(id); Render(); }, view.HomeworldId);
                break;
            case 2:
                AddOptions(view.Backgrounds, id => { _shell.SelectBackground(id); Render(); }, view.BackgroundId);
                break;
            case 3:
                AddOptions(view.Careers, id => { _shell.SelectCareer(id); Render(); }, view.CareerId);
                break;
            case 4:
                _body.AddChild(MakeButton("Rolled characteristics", () => { _shell.SetStatMode("rolled"); _shell.RollCharacteristics(); Render(); }));
                _body.AddChild(MakeButton("Point-buy characteristics", () => { _shell.SetStatMode("point_buy"); Render(); }));
                if (view.StatMode == "rolled")
                    _body.AddChild(MakeButton("Roll 2d10 + 20", () => { _shell.RollCharacteristics(); Render(); }));
                else
                {
                    _body.AddChild(MakeLabel($"Point-buy remaining: {view.PointBuyRemaining}", 14, Gold));
                    foreach (var id in new[] { "ws", "bs", "str", "tgh", "agil", "int", "per", "wp", "fel" })
                    {
                        var row = new HBoxContainer();
                        var stat = id;
                        row.AddChild(MakeLabel($"{CharLabel(stat)}  {view.Characteristics.GetValueOrDefault(stat, 25 + view.PointBuy.GetValueOrDefault(stat))}", 14, Parchment));
                        var spent = view.PointBuy.GetValueOrDefault(stat);
                        row.AddChild(MakeButton("-", () => { _shell.SetPointBuy(stat, spent - 1); Render(); }, spent > 0));
                        row.AddChild(MakeButton("+", () => { _shell.SetPointBuy(stat, spent + 1); Render(); }, spent < 15 && view.PointBuyRemaining > 0));
                        _body.AddChild(row);
                    }
                }
                if (view.Characteristics.Count > 0)
                    _body.AddChild(MakeWrap(string.Join("   ", view.Characteristics.Select(p => $"{CharLabel(p.Key)} {p.Value}"))));
                break;
            case 5:
                _body.AddChild(MakeLabel("Skill", 14, Gold));
                AddOptions(view.Skills, id => { _shell.SelectSkill(id); Render(); }, view.SkillChoice);
                _body.AddChild(MakeLabel("Talent", 14, Gold));
                AddOptions(view.Talents, id => { _shell.SelectTalent(id); Render(); }, view.TalentChoice);
                break;
            case 6:
                _body.AddChild(MakeButton("Roll wounds, Lantern-Sparks, and omen", () => { _shell.RollOmenPackage(); Render(); }));
                if (view.OmenRoll is not null)
                    _body.AddChild(MakeWrap(view.Summary));
                break;
            case 7:
                _body.AddChild(MakeLabel("Choose starting equipment. Stats are shown under each kit.", 14, Gold));
                if (!string.IsNullOrEmpty(view.BaselineGearNote))
                    _body.AddChild(MakeWrap(view.BaselineGearNote));
                AddOptions(view.Loadouts, id => { _shell.SelectLoadout(id); Render(); }, view.LoadoutId);
                break;
            case 8:
                foreach (var recruit in view.Recruits)
                    _body.AddChild(MakeWrap($"{recruit.Name} · {recruit.Role} · Wounds {recruit.Wounds}/{recruit.MaxWounds}"));
                if (!string.IsNullOrEmpty(view.OmenName))
                    _body.AddChild(MakeWrap(string.IsNullOrEmpty(view.OmenDescription)
                        ? $"Omen: {view.OmenName}"
                        : $"Omen: {view.OmenName} — {view.OmenDescription}"));
                _body.AddChild(MakeWrap(string.IsNullOrEmpty(view.RetinueNote)
                    ? "The Magister may assign other acolytes to your retinue as deemed necessary."
                    : view.RetinueNote));
                _body.AddChild(MakeButton("Begin the Emberreach Arc", () => { _shell.FinishCharGen(); Render(); }, view.CanFinish || view.Recruits.Count == 0));
                break;
        }
        var nav = new HBoxContainer();
        nav.AddChild(MakeButton("Back", () =>
        {
            if (view.Step == 0 && view.Recruits.Count == 0) _shell.GoTitle();
            else _shell.BackCharGen();
            Render();
        }));
        if (view.Step < 8)
            nav.AddChild(MakeButton("Continue", () =>
            {
                if (view.Step == 0 && _nameEdit is not null && GodotObject.IsInstanceValid(_nameEdit))
                    _shell.SetCharGenName(_nameEdit.Text);
                _shell.AdvanceCharGen();
                Render();
            }, view.CanAdvance || view.Step == 6));
        _body.AddChild(nav);
    }

    void RenderHub()
    {
        var view = _shell.Hub();
        _body.AddChild(MakeLabel(view.SafehouseName, 18, Gold));
        _body.AddChild(MakeLabel(view.ResourceLine, 16, Gold));
        _body.AddChild(MakeWrap(view.Description));
        _body.AddChild(MakeWrap(view.InfluenceNote));
        _body.AddChild(MakeButton(view.LeaveLabel, () => { _shell.LeaveSafehouse(); Render(); }, view.CanLeave));
        if (!string.IsNullOrEmpty(view.LeaveDetail))
            _body.AddChild(MakeWrap(view.LeaveDetail));
        _body.AddChild(MakeButton("Inspect Loadout", () => { _shell.OpenLoadout(); Render(); }));
        if (!string.IsNullOrEmpty(view.InspectLoadoutDetail))
            _body.AddChild(MakeWrap(view.InspectLoadoutDetail));
        _body.AddChild(MakeButton("Spend Experience", () => { _shell.OpenSpendXp(); Render(); }));
        if (!string.IsNullOrEmpty(view.SpendXpDetail))
            _body.AddChild(MakeWrap(view.SpendXpDetail));
        if (!string.IsNullOrEmpty(view.CompanionNote))
            _body.AddChild(MakeWrap(view.CompanionNote));
        foreach (var faction in view.Factions)
            _body.AddChild(MakeLabel($"{faction.Name}: {faction.Standing} ({faction.Tier})", 13, Parchment));
        if (!string.IsNullOrEmpty(view.ResourceHelp))
            _body.AddChild(MakeWrap(view.ResourceHelp));
        if (!string.IsNullOrEmpty(view.TermHelp))
            _body.AddChild(MakeWrap(view.TermHelp));
        _body.AddChild(MakeLabel("Retinue", 16, Gold));
        if (view.Party.Count > 0 && view.Party.All(member => member.Id != _selectedMemberId))
            _selectedMemberId = view.Party[0].Id;
        foreach (var member in view.Party)
        {
            var id = member.Id;
            var mark = _selectedMemberId == id ? "▸ " : "";
            var duty = member.Active ? "accompanying" : "Safe House";
            _body.AddChild(MakeButton(
                $"{mark}{member.Name}  {member.Role}  Wounds {member.Wounds}/{member.MaxWounds}  Taint {member.Corruption}  Fracture {member.Insanity}  [{(string.IsNullOrEmpty(member.Assignment) ? "unassigned" : member.Assignment)}]  {duty}",
                () => { _selectedMemberId = id; Render(); }));
        }
        if (view.Party.Any(member => member.Id == GameShell.CompanionBrenId || (member.Name == "Acolyte Bren" && member.Id != view.Party[0].Id)))
        {
            var bren = view.Party.First(member => member.Id == GameShell.CompanionBrenId || (member.Name == "Acolyte Bren" && member.Id != view.Party[0].Id));
            _body.AddChild(MakeButton(bren.Active ? "Leave Acolyte Bren at the Safe House" : "Take Acolyte Bren with the retinue",
                () => { _shell.ToggleBrenAccompanying(); Render(); }));
            if (!string.IsNullOrEmpty(view.BrenToggleDetail))
                _body.AddChild(MakeWrap(view.BrenToggleDetail));
        }
        _downtimeAnchor = MakeLabel("Downtime action", 14, Gold);
        _body.AddChild(_downtimeAnchor);
        foreach (var action in view.Actions)
        {
            var actionId = action.Id;
            var mark = _selectedActionId == actionId ? "▸ " : "";
            _body.AddChild(MakeButton($"{mark}{action.Label}", () =>
            {
                _selectedActionId = actionId;
                if (actionId != "cultivate_contacts")
                    _selectedFactionId = "";
                if (!string.IsNullOrEmpty(_selectedMemberId) && actionId != "cultivate_contacts")
                    _shell.AssignDowntime(_selectedMemberId, _selectedActionId, null);
                Render();
            }, !string.IsNullOrEmpty(_selectedMemberId)));
            if (!string.IsNullOrEmpty(action.Detail))
                _body.AddChild(MakeWrap(action.Detail));
        }
        if (_selectedActionId == "cultivate_contacts")
        {
            _body.AddChild(MakeLabel("Faction", 14, Gold));
            foreach (var faction in view.Factions)
            {
                var factionId = faction.Id;
                var mark = _selectedFactionId == factionId ? "▸ " : "";
                _body.AddChild(MakeButton($"{mark}{faction.Name}", () =>
                {
                    _selectedFactionId = factionId;
                    if (!string.IsNullOrEmpty(_selectedMemberId))
                        _shell.AssignDowntime(_selectedMemberId, "cultivate_contacts", _selectedFactionId);
                    Render();
                }, !string.IsNullOrEmpty(_selectedMemberId)));
            }
        }
        if (!string.IsNullOrEmpty(view.NextTierId))
        {
            _body.AddChild(MakeButton($"Upgrade Safe House to {view.NextTierLabel}", () => { _shell.UpgradeSafehouse(); Render(); }));
            if (!string.IsNullOrEmpty(view.UpgradeDetail))
                _body.AddChild(MakeWrap(view.UpgradeDetail));
        }
        _body.AddChild(MakeLabel("Install upgrade", 14, Gold));
        foreach (var upgrade in view.Upgrades)
        {
            var upgradeId = upgrade.Id;
            if (upgrade.Enabled)
                _body.AddChild(MakeButton($"{upgrade.Label}", () => { _shell.InstallUpgrade(upgradeId); Render(); }));
            else
                _body.AddChild(MakeLabel($"{upgrade.Label} (installed)", 13, Gold));
            if (!string.IsNullOrEmpty(upgrade.Detail))
                _body.AddChild(MakeWrap(upgrade.Detail));
        }
        _body.AddChild(MakeButton("Assign remaining to Recuperate", () => { _shell.AssignAllDowntime(); Render(); }));
        if (!string.IsNullOrEmpty(view.AssignRemainingDetail))
            _body.AddChild(MakeWrap(view.AssignRemainingDetail));
        _body.AddChild(MakeButton("Resolve Cycle", () => { _shell.ResolveDowntime(); Render(); }));
        if (!string.IsNullOrEmpty(view.ResolveCycleDetail))
            _body.AddChild(MakeWrap(view.ResolveCycleDetail));
        _body.AddChild(MakeButton(view.LeaveLabel, () => { _shell.LeaveSafehouse(); Render(); }, view.CanLeave));
        if (!string.IsNullOrEmpty(view.LeaveDetail))
            _body.AddChild(MakeWrap(view.LeaveDetail));
        _body.AddChild(MakeButton("Save Game", () => { _shell.OpenSave(); Render(); }));
        if (!string.IsNullOrEmpty(view.SaveDetail))
            _body.AddChild(MakeWrap(view.SaveDetail));
        _body.AddChild(MakeButton("Return to Title", () => { _shell.GoTitle(); Render(); }));
        if (!string.IsNullOrEmpty(view.ReturnTitleDetail))
            _body.AddChild(MakeWrap(view.ReturnTitleDetail));
    }

    void RenderCase()
    {
        var view = _shell.Case();
        _body.AddChild(MakeLabel(view.CaseTitle, 18, Gold));
        _body.AddChild(MakeLabel(view.SceneTitle, 16, Parchment));
        _body.AddChild(MakeWrap(view.Prose));
        if (!string.IsNullOrEmpty(view.EndingTitle))
            _body.AddChild(MakeLabel(view.EndingTitle, 16, Gold));
        if (!string.IsNullOrEmpty(view.DebriefSummary))
            _body.AddChild(MakeWrap(view.DebriefSummary));
        _body.AddChild(MakeLabel($"Subtlety {view.Subtlety}  ·  {view.SealLabel}  ·  Lantern-Sparks {view.LanternSparks}  ·  Clues: {(view.Clues.Count == 0 ? "none" : string.Join(", ", view.Clues))}", 13, Muted));
        if (!string.IsNullOrEmpty(view.LoadoutSummary))
            _body.AddChild(MakeWrap(view.LoadoutSummary));
        if (!string.IsNullOrEmpty(view.CompanionNote))
            _body.AddChild(MakeWrap(view.CompanionNote));
        _body.AddChild(MakeButton("Inspect Loadout", () => { _shell.OpenLoadout(); Render(); }));
        if (view.InDialogue)
        {
            _body.AddChild(MakeLabel($"Conversation with {view.DialogueNpc}", 16, Gold));
            if (!string.IsNullOrEmpty(view.DialoguePrompt))
                _body.AddChild(MakeWrap(view.DialoguePrompt));
        }
        var outcome = string.IsNullOrEmpty(view.OutcomeNarrative) ? view.LastResult : view.OutcomeNarrative;
        if (!string.IsNullOrEmpty(outcome))
        {
            _body.AddChild(MakeLabel(view.Completed ? "Case ending" : "What unfolded", 15, Gold));
            _body.AddChild(MakeLabel(outcome, 15, Parchment));
        }
        if (view.PendingReroll)
            _body.AddChild(MakeLabel("The test failed. Spend a Lantern-Spark to reroll, or choose another action.", 14, Gold));
        if (view.PendingEncounter)
        {
            _body.AddChild(MakeLabel("A confrontation is waiting on the board.", 14, Gold));
            _body.AddChild(MakeButton("Enter the confrontation", EnterArmedCombat));
        }
        foreach (var choice in view.Choices)
        {
            var id = choice.Id;
            var label = choice.IsReroll || string.IsNullOrEmpty(choice.Requirement)
                ? choice.Label
                : choice.NeedsTest ? $"{choice.Label}  [{choice.Requirement}]" : choice.Label;
            _body.AddChild(MakeButton(label, () => { _shell.ChooseCase(id); Render(); }, choice.Enabled));
            if (!string.IsNullOrEmpty(choice.Description))
                _body.AddChild(MakeWrap(choice.Description));
        }
        if (view.Choices.Count == 0 && !view.PendingEncounter)
            _body.AddChild(MakeButton("Continue", () => { _shell.ContinueFromCase(); Render(); }));
        var row = new HBoxContainer();
        row.AddChild(MakeButton("Safe House", () => { _shell.OpenHub(); Render(); }));
        row.AddChild(MakeButton("Save Game", () => { _shell.OpenSave(); Render(); }));
        _body.AddChild(row);
    }

    void RenderLoadout()
    {
        var view = _shell.Loadout();
        _body.AddChild(MakeLabel(view.MemberName, 18, Gold));
        _body.AddChild(MakeWrap(view.Summary));
        foreach (var member in view.Party)
        {
            var id = member.Id;
            var mark = view.MemberId == id ? "▸ " : "";
            _body.AddChild(MakeButton($"{mark}{member.Name}", () => { _shell.OpenLoadout(id); Render(); }));
        }
        _body.AddChild(MakeLabel("Weapons", 14, Gold));
        foreach (var weapon in view.Weapons)
        {
            var id = weapon.Id;
            _body.AddChild(MakeButton($"Equip {weapon.Label}", () => { _shell.EquipWeapon(view.MemberId, id); Render(); }, weapon.Enabled));
            if (!string.IsNullOrEmpty(weapon.Detail))
                _body.AddChild(MakeWrap(weapon.Detail));
        }
        _body.AddChild(MakeLabel("Armour", 14, Gold));
        foreach (var armour in view.Armour)
        {
            var id = armour.Id;
            _body.AddChild(MakeButton($"Equip {armour.Label}", () => { _shell.EquipArmourPiece(view.MemberId, id); Render(); }, armour.Enabled));
            if (!string.IsNullOrEmpty(armour.Detail))
                _body.AddChild(MakeWrap(armour.Detail));
        }
        _body.AddChild(MakeLabel("Gear", 14, Gold));
        foreach (var gear in view.Gear)
            _body.AddChild(MakeWrap($"{gear.Label}: {gear.Detail}"));
        foreach (var item in view.Consumables)
        {
            var id = item.Id;
            _body.AddChild(MakeButton(item.Label, () => { _shell.UseConsumable(view.MemberId, id); Render(); }, item.Enabled));
        }
        _body.AddChild(MakeButton(view.ReturnLabel, () => { _shell.CloseLoadout(); Render(); }));
    }

    void RenderSpendXp()
    {
        var view = _shell.SpendXp();
        _body.AddChild(MakeLabel("Spend Experience", 18, Gold));
        _body.AddChild(MakeWrap(view.Summary));
        foreach (var member in view.Party)
        {
            var id = member.Id;
            var mark = view.MemberId == id ? "▸ " : "";
            _body.AddChild(MakeButton($"{mark}{member.Name}", () => { _shell.OpenSpendXp(id); Render(); }));
        }
        _body.AddChild(MakeLabel("Characteristic advances", 14, Gold));
        foreach (var advance in view.Characteristics)
        {
            var id = advance.Id;
            _body.AddChild(MakeButton($"Advance {advance.Label}", () => { _shell.BuyAdvance(view.MemberId, "characteristic", id); Render(); }, advance.Enabled));
            if (!string.IsNullOrEmpty(advance.Detail))
                _body.AddChild(MakeWrap(advance.Detail));
        }
        _body.AddChild(MakeLabel("Skill training", 14, Gold));
        foreach (var advance in view.Skills)
        {
            var id = advance.Id;
            _body.AddChild(MakeButton($"Train {advance.Label}", () => { _shell.BuyAdvance(view.MemberId, "skill", id); Render(); }, advance.Enabled));
            if (!string.IsNullOrEmpty(advance.Detail))
                _body.AddChild(MakeWrap(advance.Detail));
        }
        _body.AddChild(MakeLabel("Talents", 14, Gold));
        foreach (var talent in view.Talents)
        {
            var id = talent.Id;
            _body.AddChild(MakeButton($"Buy {talent.Label}", () => { _shell.BuyAdvance(view.MemberId, "talent", id); Render(); }, talent.Enabled));
            if (!string.IsNullOrEmpty(talent.Detail))
                _body.AddChild(MakeWrap(talent.Detail));
        }
        _body.AddChild(MakeButton(view.ReturnLabel, () => { _shell.CloseSpendXp(); Render(); }));
    }

    void RenderEpilogue()
    {
        var view = _shell.Epilogue();
        _body.AddChild(MakeLabel(view.Title, 20, Gold));
        _body.AddChild(MakeWrap(view.Summary));
        foreach (var ending in view.Endings)
            _body.AddChild(MakeLabel(ending, 13, Parchment));
        _body.AddChild(MakeButton("Return to Title", () => { _shell.ReturnFromEpilogue(); Render(); }));
    }

    void AddOptions(List<ShellOption> options, Action<string> pick, string? selected)
    {
        foreach (var option in options)
        {
            var id = option.Id;
            var mark = selected == id ? "▸ " : "";
            _body.AddChild(MakeButton($"{mark}{option.Label}", () => pick(id)));
            if (!string.IsNullOrEmpty(option.Detail))
                _body.AddChild(MakeWrap(option.Detail));
        }
    }

    static string CharLabel(string id) => id switch
    {
        "ws" => "Weapon Skill (WS)",
        "bs" => "Ballistic Skill (BS)",
        "str" => "Strength (STR)",
        "tgh" => "Toughness (TGH)",
        "agil" => "Agility (AGIL)",
        "int" => "Intelligence (INT)",
        "per" => "Perception (PER)",
        "wp" => "Willpower (WP)",
        "fel" => "Fellowship (FEL)",
        _ => id.ToUpperInvariant(),
    };

    string FindDataDir()
    {
        var exeDir = Path.GetDirectoryName(OS.GetExecutablePath()) ?? "";
        foreach (var candidate in new[] { "res://data", "../data", "data", "res://../data", Path.Combine(exeDir, "data"), Path.Combine(exeDir, "..", "data") })
        {
            var path = candidate.StartsWith("res://") ? ProjectSettings.GlobalizePath(candidate) : candidate;
            if ((Directory.Exists(candidate) || Directory.Exists(path)) && File.Exists(Path.Combine(Directory.Exists(candidate) ? candidate : path, "chargen.json")))
                return Directory.Exists(candidate) ? candidate : path;
        }
        var dir = new DirectoryInfo(Directory.GetCurrentDirectory());
        while (dir is not null)
        {
            var candidate = Path.Combine(dir.FullName, "data");
            if (File.Exists(Path.Combine(candidate, "chargen.json"))) return candidate;
            dir = dir.Parent;
        }
        throw new InvalidOperationException("could not locate data/chargen.json");
    }

    Label MakeLabel(string text, int size, Color color)
    {
        var label = new Label { Text = text, AutowrapMode = TextServer.AutowrapMode.WordSmart };
        label.AddThemeColorOverride("font_color", color);
        label.AddThemeFontSizeOverride("font_size", size);
        return label;
    }

    Label MakeWrap(string text) => MakeLabel(text, 14, Parchment);

    Button MakeButton(string text, Action pressed, bool enabled = true)
    {
        var button = new Button
        {
            Text = text,
            Disabled = !enabled,
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
        };
        button.AddThemeColorOverride("font_color", Parchment);
        button.AddThemeColorOverride("font_hover_color", Gold);
        button.AddThemeColorOverride("font_disabled_color", Muted);
        var style = new StyleBoxFlat { BgColor = PanelIron, BorderColor = Gold, BorderWidthBottom = 1, BorderWidthTop = 1, BorderWidthLeft = 1, BorderWidthRight = 1, ContentMarginLeft = 10, ContentMarginRight = 10, ContentMarginTop = 6, ContentMarginBottom = 6 };
        var hover = new StyleBoxFlat { BgColor = new Color("2e261c"), BorderColor = Gold, BorderWidthBottom = 1, BorderWidthTop = 1, BorderWidthLeft = 1, BorderWidthRight = 1, ContentMarginLeft = 10, ContentMarginRight = 10, ContentMarginTop = 6, ContentMarginBottom = 6 };
        button.AddThemeStyleboxOverride("normal", style);
        button.AddThemeStyleboxOverride("hover", hover);
        button.AddThemeStyleboxOverride("pressed", hover);
        button.AddThemeStyleboxOverride("disabled", style);
        button.Pressed += () =>
        {
            try { pressed(); }
            catch (Exception ex) { _error.Text = ex.Message; }
        };
        return button;
    }

    void StyleField(LineEdit edit)
    {
        edit.AddThemeColorOverride("font_color", Parchment);
        edit.AddThemeColorOverride("font_placeholder_color", Muted);
    }
}

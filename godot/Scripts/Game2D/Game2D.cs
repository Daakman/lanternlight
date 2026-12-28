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
    ExplorationHud2D _exploreHud = null!;
    CanvasLayer _overlayLayer = null!;
    Control _overlay = null!;
    ColorRect _overlayFill = null!;
    VBoxContainer _root = null!;
    CanvasLayer _bgLayer = null!;
    Control _bgRoot = null!;
    Label _status = null!;
    Label _error = null!;
    ScrollContainer _bodyScroll = null!;
    VBoxContainer _body = null!;
    VBoxContainer _footer = null!;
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
    bool _wasInBattle;
    int _battleSerial;
    bool _scrollToDowntime;
    Label? _downtimeAnchor;
    bool _journalOpen;
    bool _stationOpen;
    bool _menuOpen;
    bool _outcomeDismissed;
    string _outcomeKey = "";
    IsoRoomPick? _popupPick;
    Vector2 _popupAnchor;
    Vector2 _pointerViewport;
    bool _hasPointer;
    string _exploreRoomId = "";
    string _walkerId = "";
    readonly Dictionary<string, (int X, int Y)> _explorePos = new(StringComparer.Ordinal);
    readonly List<(int X, int Y)> _walkPath = [];
    int _walkStep;
    float _walkT;
    IsoRoomPick? _pendingInteract;
    IsoRoomPick? _queuedPick;
    double _noticeUntilMs;
    public string ExploreNotice => _exploreHud.NoticeText;

    public int SeedOverride { get; set; }
    public GameShell Shell => _shell;
    public TacticalBoard2D Board => _board;
    public ExplorationBoard2D Explore => _explore;
    public CombatHud2D Hud => _hud;
    public ExplorationHud2D ExploreHud => _exploreHud;
    public bool BoardVisible => _board.Visible;
    public bool ExploreVisible => _explore.Visible;
    public bool ExplorationSidebarCollapsed =>
        IsExplorationScreen(_shell.Screen) && (_exploreHud is null || _exploreHud.SidebarCollapsed);
    public bool ActionPopupVisible => _exploreHud is { PopupVisible: true };
    public bool ConversationPanelVisible => _exploreHud is { ConversationVisible: true };
    public bool OutcomeDrawerVisible => _exploreHud is { OutcomeVisible: true };
    public bool StationPanelVisible => _exploreHud is { StationVisible: true };
    public bool ExploreWalking => _walkPath.Count > 0;
    public string SelectedWalkerId => _walkerId;
    public (int X, int Y)? WalkerTile =>
        !string.IsNullOrEmpty(_walkerId) && _explorePos.TryGetValue(_walkerId, out var tile) ? tile : null;
    public bool RerollRecoverVisible => _exploreHud is { RerollRecoverVisible: true };
    public bool BattleIntroVisible => _hud is { TransitionVisible: true };
    public bool MenuVisible => _exploreHud is { MenuVisible: true };
    public string ErrorText => _error?.Text ?? "";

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
        _bgLayer = new CanvasLayer { Layer = -1 };
        AddChild(_bgLayer);
        _bgRoot = new Control { Name = "BgRoot", MouseFilter = Control.MouseFilterEnum.Ignore };
        _bgRoot.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        _bgLayer.AddChild(_bgRoot);
        bg.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        _bgRoot.AddChild(bg);

        _board = new TacticalBoard2D { Name = "TacticalBoard2D", Visible = false };
        AddChild(_board);
        _board.TileClicked += OnBoardTile;

        _explore = new ExplorationBoard2D { Name = "ExplorationBoard2D", Visible = false };
        AddChild(_explore);
        _explore.Picked += OnExplorePick;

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

        _exploreHud = new ExplorationHud2D { Name = "ExplorationHud2D", Visible = false };
        AddChild(_exploreHud);
        _exploreHud.JournalToggled += () => { _journalOpen = !_journalOpen; Render(); };
        _exploreHud.LoadoutPressed += () => { _menuOpen = false; _shell.OpenLoadout(); Render(); };
        _exploreHud.SavePressed += () => { _menuOpen = false; _shell.OpenSave(); Render(); };
        _exploreHud.MenuPressed += () => { _menuOpen = !_menuOpen; Render(); };
        _exploreHud.RerollRecoverPressed += () => { _outcomeDismissed = false; Render(); };
        _exploreHud.StationClosePressed += CloseStationPanel;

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
            var world = PointerWorld(_board);
            if (_board.TryPick(world, out var hx, out var hy))
            {
                if (_hoverX != hx || _hoverY != hy)
                {
                    _hoverX = hx;
                    _hoverY = hy;
                    RenderBattle();
                    MaybeShowBattleIntro();
                }
            }
        }
        else if (_explore.Visible)
        {
            TickExploreWalk((float)delta);
            TickExploreNotice();
            var world = PointerWorld(_explore);
            var pick = _explore.Pick(world);
            if (pick is not null && (_hoverX != pick.X || _hoverY != pick.Y || _explore.HoverText != pick.HoverLabel))
            {
                _hoverX = pick.X;
                _hoverY = pick.Y;
                _explore.SetHoverPick(pick);
            }
            else if (pick is null && _hoverX is not null)
            {
                _hoverX = null;
                _hoverY = null;
                _explore.SetHoverPick(null);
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

    public void ClickExploreWorld(float screenX, float screenY)
    {
        var pick = IsoRoomCatalog.PickExplore(screenX, screenY, _explore.View);
        if (pick is not null)
            OnExplorePick(pick);
    }

    public Vector2 ExploreActorUprightPoint(string actorName)
    {
        var actor = _explore.View.Actors.FirstOrDefault(row =>
            row.Name.Contains(actorName, StringComparison.OrdinalIgnoreCase));
        if (actor is null) return Vector2.Zero;
        var centre = IsoMath.TileToScreen(actor.X, actor.Y);
        return new Vector2(centre.X, centre.Y - 20f);
    }

    public bool MapClickBlocked()
    {
        if (!IsExplorationScreen(_shell.Screen)) return false;
        return !string.IsNullOrEmpty(FirstBlockingFullRect(this));
    }

    public string FirstBlockingFullRect() => FirstBlockingFullRect(this);

    string FirstBlockingFullRect(Node node)
    {
        if (node is CanvasLayer layer && !layer.Visible)
            return "";
        if (node is CanvasItem canvas && !canvas.Visible)
            return "";
        if (node is Control control && control.MouseFilter == Control.MouseFilterEnum.Stop)
        {
            var rect = control.GetGlobalRect();
            var view = GetViewport().GetVisibleRect();
            var coversCentre = rect.HasPoint(view.GetCenter());
            var largeView = view.Size.X >= 640f && view.Size.Y >= 360f;
            if (largeView && coversCentre && rect.Size.X >= view.Size.X * 0.8f && rect.Size.Y >= view.Size.Y * 0.8f)
                return control.GetPath() + " " + rect + " view " + view.Size;
            var fullAnchors = control.AnchorLeft <= 0.01f && control.AnchorTop <= 0.01f
                && control.AnchorRight >= 0.99f && control.AnchorBottom >= 0.99f;
            if (fullAnchors)
                return control.GetPath() + " full-rect anchors";
        }
        foreach (var child in node.GetChildren())
        {
            var hit = FirstBlockingFullRect(child);
            if (!string.IsNullOrEmpty(hit)) return hit;
        }
        return "";
    }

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
        if (_shell.Screen == ShellScreen.Battle && _shell.Battle().PlayerTurn && !_shell.Battle().PendingReaction
            && _shell.AttackableEnemyIds().Contains(unitId))
            _shell.Attack(unitId);
        Render();
    }

    string? AttackTarget()
    {
        var attackable = _shell.AttackableEnemyIds();
        if (attackable.Count == 0) return null;
        var selected = _shell.SelectedTargetId;
        return selected is not null && attackable.Contains(selected) ? selected : attackable[0];
    }

    bool CanFieldAcolyte() =>
        _shell.Party?.Members.Any(member => member.Active && member.Snapshot.Wounds > 0 && !member.Snapshot.Incapacitated) == true;

    public void PressHotbar(string actionId)
    {
        switch (actionId)
        {
            case "attack":
            {
                var target = AttackTarget();
                if (target is not null)
                    _shell.Attack(target);
                break;
            }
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
        if (battle.PendingAction is "attack" or "semi_burst" or "full_burst")
            return;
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
        _overlay = new Control { Name = "OverlayRoot", MouseFilter = Control.MouseFilterEnum.Ignore };
        _overlay.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        _overlayLayer.AddChild(_overlay);

        _overlayFill = new ColorRect { Color = Iron, MouseFilter = Control.MouseFilterEnum.Ignore };
        _overlayFill.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        _overlay.AddChild(_overlayFill);

        _root = new VBoxContainer { MouseFilter = Control.MouseFilterEnum.Stop };
        _root.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        _root.OffsetLeft = 16;
        _root.OffsetTop = 12;
        _root.OffsetRight = -16;
        _root.OffsetBottom = -4;
        _root.AddThemeConstantOverride("separation", 8);
        _overlay.AddChild(_root);

        _status = MakeLabel("Lanternfall", 22, Gold);
        _root.AddChild(_status);
        _error = MakeLabel("", 14, Danger);
        _root.AddChild(_error);

        _bodyScroll = new ScrollContainer { SizeFlagsVertical = Control.SizeFlags.ExpandFill, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, MouseFilter = Control.MouseFilterEnum.Stop };
        _root.AddChild(_bodyScroll);
        _body = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, MouseFilter = Control.MouseFilterEnum.Stop };
        _body.AddThemeConstantOverride("separation", 8);
        _bodyScroll.AddChild(_body);
        _footer = new VBoxContainer { Name = "PinnedFooter", SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, Visible = false };
        _footer.AddThemeConstantOverride("separation", 8);
        _root.AddChild(_footer);
    }

    void PinFooter(Control control)
    {
        _footer.AddChild(control);
        _footer.Visible = true;
    }

    void Render()
    {
        _nameEdit = null;
        _downtimeAnchor = null;
        foreach (var child in _footer.GetChildren().ToArray())
        {
            _footer.RemoveChild(child);
            child.QueueFree();
        }
        _footer.Visible = false;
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
        _hud.Visible = inBattle;
        _hud.SetExplorationChrome(false);
        _exploreHud.Visible = exploring;
        if (!exploring)
            _exploreHud.HideAllTransient();
        _overlayLayer.Visible = !inBattle && !exploring;
        _camera.Enabled = inBattle || exploring;
        LayoutOverlay(exploring);

        if (inBattle)
        {
            if (!_wasInBattle)
            {
                _battleSerial++;
                _battleIntroKey = "";
                _battleIntroConfirmed = false;
            }
            _wasInBattle = true;
            _combatArmed = false;
            _exploreHud.HideAllTransient();
            RenderBattle();
            MaybeShowBattleIntro();
            return;
        }

        _wasInBattle = false;
        _battleIntroKey = "";
        _battleIntroConfirmed = false;

        if (_shell.Screen == ShellScreen.Hub) _exploreSafehouse = true;
        if (_shell.Screen == ShellScreen.Case) _exploreSafehouse = false;
        if (!exploring)
        {
            _journalOpen = false;
            _stationOpen = false;
            _menuOpen = false;
            _popupPick = null;
            _exploreHud.HideAllTransient();
        }

        var chargenStep = _shell.Screen == ShellScreen.CharGen ? _shell.CharGenScreen().Step : -1;
        var resetScroll = _lastScreen != _shell.Screen
            || (_shell.Screen == ShellScreen.CharGen && _lastCharGenStep != chargenStep);
        _lastScreen = _shell.Screen;
        _lastCharGenStep = chargenStep;
        if (!exploring)
        {
            switch (_shell.Screen)
            {
                case ShellScreen.Title: RenderTitle(); break;
                case ShellScreen.CharGen: RenderCharGen(); break;
                case ShellScreen.Epilogue: RenderEpilogue(); break;
                case ShellScreen.Load: RenderLoad(); break;
                case ShellScreen.Save: RenderSave(); break;
                case ShellScreen.Loadout: RenderLoadout(); break;
                case ShellScreen.SpendXp: RenderSpendXp(); break;
            }
        }
        if (exploring)
            RenderExploration();
        if (resetScroll)
            _bodyScroll.ScrollVertical = 0;
    }

    static bool IsExplorationScreen(ShellScreen screen) =>
        screen is ShellScreen.Hub or ShellScreen.Case;

    void LayoutOverlay(bool exploring)
    {
        var view = GetViewport().GetVisibleRect().Size;
        _overlayFill.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        _overlayFill.OffsetLeft = 0;
        _overlayFill.OffsetRight = 0;
        _overlayFill.OffsetTop = 0;
        _overlayFill.OffsetBottom = 0;
        _root.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        _root.OffsetLeft = 16;
        _root.OffsetTop = 12;
        _root.OffsetRight = -16;
        _root.OffsetBottom = -4;
        _overlay.MouseFilter = exploring ? Control.MouseFilterEnum.Ignore : Control.MouseFilterEnum.Stop;
        _root.Visible = !exploring;
        _root.MouseFilter = exploring ? Control.MouseFilterEnum.Ignore : Control.MouseFilterEnum.Stop;
        _overlayFill.Visible = !exploring;
        _overlayFill.MouseFilter = Control.MouseFilterEnum.Ignore;
        _bodyScroll.MouseFilter = exploring ? Control.MouseFilterEnum.Ignore : Control.MouseFilterEnum.Stop;
        _body.MouseFilter = exploring ? Control.MouseFilterEnum.Ignore : Control.MouseFilterEnum.Stop;
        _body.CustomMinimumSize = new Vector2(Math.Max(320, view.X - 48), 0);
        _bodyScroll.HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled;
        _bgRoot.MouseFilter = Control.MouseFilterEnum.Ignore;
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
                IsReroll = choice.IsReroll,
            }).ToList();
            if (caseView.Choices.Count == 0 && !caseView.PendingEncounter)
            {
                choices.Add(new IsoRoomChoice
                {
                    Id = "continue_from_case",
                    Label = "Continue",
                });
            }
            view = IsoRoomCatalog.BuildCaseView(room, retinue, choices, caseView.InDialogue ? caseView.DialogueNpc : null);
        }
        else
        {
            var room = IsoRoomCatalog.Resolve(_isoRooms, null, null, "Safe House", safehouse: true);
            view = IsoRoomCatalog.BuildSafehouseView(room, retinue);
        }
        SyncExploreActors(view);
        _explore.SelectedActorId = _walkerId;
        _explore.Bind(view);
        ApplyWalkVisual();
        _explore.SetHover(_hoverX, _hoverY);
        _camera.SetBoard(view.Width, view.Height);
        var focus = view.Actors.FirstOrDefault(actor => actor.Kind == "retinue") ?? view.Actors.FirstOrDefault();
        if (focus is not null)
            _camera.FocusTile(focus.X, focus.Y);
        FillExplorationHud(view, caseView);
        if (caseView is { PendingEncounter: true })
            ShowCombatTransition();
        else
            _hud.HideTransition();
    }

    void FillExplorationHud(IsoRoomView view, CaseView? caseView)
    {
        var inDialogue = caseView is { InDialogue: true };
        var status = "";
        if (_shell.Screen == ShellScreen.Hub)
        {
            var hub = _shell.Hub();
            status = hub.ResourceLine;
            if (!string.IsNullOrEmpty(_shell.LastError))
                status = string.IsNullOrEmpty(status) ? _shell.LastError : status + "  ·  " + _shell.LastError;
            _exploreHud.BindChrome(hub.SafehouseName, status);
        }
        else if (caseView is not null)
        {
            status = $"Subtlety {caseView.Subtlety}  ·  Lantern-Sparks {caseView.LanternSparks}";
            if (!string.IsNullOrEmpty(_shell.LastError))
                status = string.IsNullOrEmpty(status) ? _shell.LastError : status + "  ·  " + _shell.LastError;
            _exploreHud.BindChrome(caseView.SceneTitle, status);
        }
        else
            _exploreHud.BindChrome(view.Name, status);

        ClearBox(_exploreHud.JournalBody);
        ClearBox(_exploreHud.ConversationBody);
        ClearBox(_exploreHud.OutcomeBody);
        ClearBox(_exploreHud.OutcomeActions);
        ClearBox(_exploreHud.StationBody);
        ClearBox(_exploreHud.MenuBody);

        if (_journalOpen)
            FillJournal(caseView);
        _exploreHud.SetJournalVisible(_journalOpen);

        if (inDialogue && caseView is not null)
            FillConversation(caseView);
        _exploreHud.SetConversationVisible(inDialogue);

        if (_shell.Screen == ShellScreen.Hub && _stationOpen)
            RenderInto(_exploreHud.StationBody, RenderHub);
        _exploreHud.SetStationVisible(_shell.Screen == ShellScreen.Hub && _stationOpen);

        if (_menuOpen)
            FillMenu();
        else
            ClearBox(_exploreHud.MenuBody);
        _exploreHud.SetMenuVisible(_menuOpen);

        var outcome = CurrentOutcome(caseView);
        var showOutcome = !inDialogue && !string.IsNullOrEmpty(outcome) && !_outcomeDismissed;
        if (showOutcome)
            FillOutcome(caseView, outcome);
        _exploreHud.SetOutcomeVisible(showOutcome);
        var recoverReroll = !inDialogue
            && _outcomeDismissed
            && caseView is { PendingReroll: true }
            && caseView.Choices.Any(choice => choice.IsReroll);
        _exploreHud.SetRerollRecoverVisible(recoverReroll);

        if (_popupPick is not null && !inDialogue)
            ShowActionPopup(_popupPick);
        else
            _exploreHud.HidePopup();
    }

    void FillJournal(CaseView? caseView)
    {
        if (_shell.Screen == ShellScreen.Hub)
        {
            var hub = _shell.Hub();
            _exploreHud.JournalBody.AddChild(MakeLabel(hub.SafehouseName, 16, Gold));
            _exploreHud.JournalBody.AddChild(MakeWrap(hub.Description));
            _exploreHud.JournalBody.AddChild(MakeWrap(hub.InfluenceNote));
            if (!string.IsNullOrEmpty(hub.CompanionNote))
                _exploreHud.JournalBody.AddChild(MakeWrap(hub.CompanionNote));
            return;
        }
        if (caseView is null) return;
        _exploreHud.JournalBody.AddChild(MakeLabel(caseView.CaseTitle, 16, Gold));
        _exploreHud.JournalBody.AddChild(MakeLabel(caseView.SceneTitle, 14, Parchment));
        _exploreHud.JournalBody.AddChild(MakeWrap(caseView.Prose));
        _exploreHud.JournalBody.AddChild(MakeLabel($"Clues: {(caseView.Clues.Count == 0 ? "none" : string.Join(", ", caseView.Clues))}", 12, Muted));
    }

    void FillConversation(CaseView view)
    {
        _exploreHud.ConversationBody.AddChild(MakeLabel($"Conversation with {view.DialogueNpc}", 16, Gold));
        if (!string.IsNullOrEmpty(view.DialoguePrompt))
            _exploreHud.ConversationBody.AddChild(MakeWrap(view.DialoguePrompt));
        var outcome = string.IsNullOrEmpty(view.OutcomeNarrative) ? view.LastResult : view.OutcomeNarrative;
        if (!string.IsNullOrEmpty(outcome) && outcome != view.DialoguePrompt)
            _exploreHud.ConversationBody.AddChild(MakeWrap(outcome));
        foreach (var choice in view.Choices)
        {
            var id = choice.Id;
            var label = ChoiceButtonLabel(choice);
            _exploreHud.ConversationBody.AddChild(MakeButton(label, () => { _shell.ChooseCase(id); Render(); }, choice.Enabled));
        }
        if (!view.Choices.Any(choice => choice.Id == "dialogue:close"))
            _exploreHud.ConversationBody.AddChild(MakeButton("Finish speaking / Step back", () => { _shell.ChooseCase("dialogue:close"); Render(); }));
    }

    void FillOutcome(CaseView? caseView, string outcome)
    {
        _exploreHud.OutcomeBody.AddChild(MakeLabel(caseView is { Completed: true } ? "Case ending" : "What unfolded", 15, Gold));
        _exploreHud.OutcomeBody.AddChild(MakeWrap(outcome));
        if (caseView is { PendingReroll: true })
        {
            var reroll = caseView.Choices.FirstOrDefault(choice => choice.IsReroll);
            if (reroll is not null)
            {
                var id = reroll.Id;
                _exploreHud.OutcomeActions.AddChild(MakeButton(reroll.Label, () => { _shell.ChooseCase(id); Render(); }, reroll.Enabled));
            }
        }
        if (caseView is { PendingEncounter: true })
            _exploreHud.OutcomeActions.AddChild(MakeButton("Enter the confrontation", EnterArmedCombat, CanFieldAcolyte()));
        if (caseView is not null && caseView.Choices.Count == 0 && !caseView.PendingEncounter)
            _exploreHud.OutcomeActions.AddChild(MakeButton("Continue", () => { _shell.ContinueFromCase(); Render(); }));
        _exploreHud.OutcomeActions.AddChild(MakeButton("Close", () => { _outcomeDismissed = true; Render(); }));
    }

    void FillMenu()
    {
        if (_shell.Screen == ShellScreen.Case)
            _exploreHud.MenuBody.AddChild(MakeButton("Safe House", () => { _menuOpen = false; _shell.OpenHub(); Render(); }));
        if (_shell.Screen == ShellScreen.Hub)
        {
            var hub = _shell.Hub();
            _exploreHud.MenuBody.AddChild(MakeButton(hub.LeaveLabel, () => { _menuOpen = false; _shell.LeaveSafehouse(); Render(); }, hub.CanLeave));
        }
        _exploreHud.MenuBody.AddChild(MakeButton("Save Game", () => { _menuOpen = false; _shell.OpenSave(); Render(); }));
        _exploreHud.MenuBody.AddChild(MakeButton("Inspect Loadout", () => { _menuOpen = false; _shell.OpenLoadout(); Render(); }));
        if (_shell.Screen == ShellScreen.Hub)
            _exploreHud.MenuBody.AddChild(MakeButton("Spend Experience", () => { _menuOpen = false; _shell.OpenSpendXp(); Render(); }));
        _exploreHud.MenuBody.AddChild(MakeButton("Return to Title", () => { _menuOpen = false; _shell.GoTitle(); Render(); }));
        _exploreHud.MenuBody.AddChild(MakeButton("Close", () => { _menuOpen = false; Render(); }));
    }

    string CurrentOutcome(CaseView? caseView)
    {
        if (caseView is null) return "";
        var outcome = string.IsNullOrEmpty(caseView.OutcomeNarrative) ? caseView.LastResult : caseView.OutcomeNarrative;
        var key = caseView.SceneId + "|" + outcome + "|" + caseView.PendingReroll;
        if (key != _outcomeKey)
        {
            _outcomeKey = key;
            _outcomeDismissed = false;
        }
        return outcome;
    }

    static string ChoiceButtonLabel(ShellCaseChoice choice) =>
        choice.IsReroll || string.IsNullOrEmpty(choice.Requirement)
            ? choice.Label
            : choice.NeedsTest ? $"{choice.Label}  [{choice.Requirement}]" : choice.Label;

    void RenderInto(VBoxContainer target, Action render)
    {
        var previous = _body;
        _body = target;
        render();
        _body = previous;
    }

    static void ClearBox(VBoxContainer box)
    {
        foreach (var child in box.GetChildren().ToArray())
        {
            box.RemoveChild(child);
            child.QueueFree();
        }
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
        _hud.SetExplorationChrome(true);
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
        var introKey = view.MapId + ":" + _battleSerial;
        if (_battleIntroKey != introKey)
        {
            _battleIntroKey = introKey;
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
        if (!CanFieldAcolyte())
            return;
        _shell.EnterPendingEncounter();
        Render();
    }

    void OnExploreTile(int x, int y)
    {
        if (!_explore.Visible) return;
        OnExplorePick(new IsoRoomPick
        {
            X = x,
            Y = y,
            InteractableId = _explore.View.InteractableAt(x, y)?.Id,
            ActorId = _explore.View.Actors.FirstOrDefault(actor => actor.X == x && actor.Y == y)?.Id,
            HoverLabel = IsoRoomCatalog.HoverLabelFor(_explore.View, x, y),
        });
    }

    void OnExplorePick(IsoRoomPick pick)
    {
        if (!_explore.Visible) return;
        if (_shell.Screen == ShellScreen.Case && _shell.Case().InDialogue)
            return;
        if (_exploreHud.PopupVisible)
        {
            _popupPick = null;
            _exploreHud.HidePopup();
            Render();
            return;
        }
        if (ExploreWalking)
        {
            // A click during a walk retargets it once the current step ends.
            _queuedPick = pick;
            return;
        }
        HandleExplorePick(pick);
    }

    void HandleExplorePick(IsoRoomPick pick)
    {
        var view = _explore.View;
        var walker = WalkerActor(view);
        if (walker is null) return;

        var clickedActor = view.Actors.FirstOrDefault(actor => actor.Id == pick.ActorId)
            ?? view.Actors.FirstOrDefault(actor => actor.X == pick.X && actor.Y == pick.Y);
        // Clicking a retinue member never switches the walker.
        if (clickedActor is { Kind: "retinue" }
            && ActionsForPick(pick).Count == 0 && view.InteractableAt(pick.X, pick.Y) is null)
        {
            if (clickedActor.Id != walker.Id)
                ShowExploreNotice(clickedActor.Name + " is with the retinue.");
            return;
        }

        var wantsInteract = ActionsForPick(pick).Count > 0
            || clickedActor is { Kind: "npc" }
            || view.Props.Any(prop => prop.X == pick.X && prop.Y == pick.Y)
            || view.InteractableAt(pick.X, pick.Y) is not null;
        if (wantsInteract)
        {
            if (IsoExploreMove.CanInteract(view, walker.X, walker.Y, pick.X, pick.Y, walker.Id))
            {
                OpenExplorePopup(pick);
                return;
            }
            var approach = IsoExploreMove.NearestApproach(view, walker.X, walker.Y, pick.X, pick.Y, walker.Id);
            if (approach is null)
            {
                ShowExploreNotice("Can't reach that.");
                return;
            }
            _pendingInteract = pick;
            BeginWalk(walker, approach.Value.X, approach.Value.Y);
            return;
        }

        if (pick.X == walker.X && pick.Y == walker.Y) return;
        if (IsoExploreMove.IsWalkable(view, pick.X, pick.Y, walker.Id))
        {
            BeginWalk(walker, pick.X, pick.Y);
            if (_walkPath.Count == 0)
                ShowExploreNotice("Can't reach that.");
            return;
        }
        ShowExploreNotice("Can't reach that.");
    }

    void ShowExploreNotice(string text)
    {
        _exploreHud.ShowNotice(text);
        _noticeUntilMs = Time.GetTicksMsec() + 1600;
    }

    void TickExploreNotice()
    {
        if (_noticeUntilMs > 0 && Time.GetTicksMsec() >= _noticeUntilMs)
        {
            _noticeUntilMs = 0;
            _exploreHud.HideNotice();
        }
    }

    void OpenExplorePopup(IsoRoomPick pick)
    {
        var actions = ActionsForPick(pick);
        if (actions.Count == 0) return;
        _popupPick = pick;
        var centre = IsoMath.TileToScreen(pick.X, pick.Y);
        _popupAnchor = _explore.GetGlobalTransformWithCanvas() * new Vector2(centre.X, centre.Y);
        Render();
    }

    IsoRoomActor? WalkerActor(IsoRoomView view)
    {
        if (!string.IsNullOrEmpty(_walkerId))
        {
            var selected = view.Actors.FirstOrDefault(actor => actor.Id == _walkerId);
            if (selected is not null) return selected;
        }
        return view.Actors.FirstOrDefault(actor => actor.Kind == "retinue");
    }

    void SyncExploreActors(IsoRoomView view)
    {
        if (_exploreRoomId != view.RoomId)
        {
            _exploreRoomId = view.RoomId;
            _explorePos.Clear();
            _walkPath.Clear();
            _walkStep = 0;
            _walkT = 0;
            _pendingInteract = null;
            _queuedPick = null;
            _walkerId = "";
        }
        foreach (var actor in view.Actors)
        {
            if (!_explorePos.ContainsKey(actor.Id))
                _explorePos[actor.Id] = (actor.X, actor.Y);
            var pos = _explorePos[actor.Id];
            actor.X = pos.X;
            actor.Y = pos.Y;
            var tile = view.TileAt(pos.X, pos.Y);
            if (tile is not null)
            {
                tile.ActorId = actor.Id;
                tile.ActorLabel = actor.Name;
            }
        }
        // The freshly built view stamps actors at their spawn tiles, so a
        // walker that has moved still leaves its spawn stamp behind. Clear
        // any stamp whose actor is no longer standing on that tile.
        foreach (var tile in view.Tiles)
        {
            if (string.IsNullOrEmpty(tile.ActorId)) continue;
            if (!view.Actors.Any(actor => actor.Id == tile.ActorId && actor.X == tile.X && actor.Y == tile.Y))
            {
                tile.ActorId = null;
                tile.ActorLabel = null;
            }
        }
        if (string.IsNullOrEmpty(_walkerId) || view.Actors.All(actor => actor.Id != _walkerId))
            _walkerId = view.Actors.FirstOrDefault(actor => actor.Kind == "retinue")?.Id ?? "";
    }

    void BeginWalk(IsoRoomActor walker, int destX, int destY)
    {
        var path = IsoExploreMove.FindPath(_explore.View, walker.X, walker.Y, destX, destY, walker.Id);
        if (path.Count <= 1)
        {
            if (_pendingInteract is { } pending)
            {
                _pendingInteract = null;
                OpenExplorePopup(pending);
            }
            return;
        }
        _walkPath.Clear();
        _walkPath.AddRange(path);
        _walkStep = 0;
        _walkT = 0;
        _walkerId = walker.Id;
    }

    void TickExploreWalk(float delta)
    {
        if (_walkPath.Count == 0 || string.IsNullOrEmpty(_walkerId)) return;
        _walkT += delta * 6f;
        while (_walkT >= 1f && _walkStep < _walkPath.Count - 1)
        {
            _walkT -= 1f;
            _walkStep++;
            var tile = _walkPath[_walkStep];
            _explorePos[_walkerId] = tile;
            if (_queuedPick is not null)
            {
                var queued = _queuedPick;
                _queuedPick = null;
                _pendingInteract = null;
                _walkPath.Clear();
                _walkStep = 0;
                _walkT = 0;
                Render();
                HandleExplorePick(queued);
                return;
            }
        }
        if (_walkStep >= _walkPath.Count - 1)
        {
            var dest = _walkPath[^1];
            _explorePos[_walkerId] = dest;
            _walkPath.Clear();
            _walkStep = 0;
            _walkT = 0;
            var pending = _pendingInteract;
            _pendingInteract = null;
            Render();
            if (pending is not null)
                OpenExplorePopup(pending);
            return;
        }
        ApplyWalkVisual();
    }

    void ApplyWalkVisual()
    {
        if (_walkPath.Count == 0 || string.IsNullOrEmpty(_walkerId) || _walkStep >= _walkPath.Count - 1)
            return;
        var from = _walkPath[_walkStep];
        var to = _walkPath[_walkStep + 1];
        var a = IsoMath.TileToScreen(from.X, from.Y);
        var b = IsoMath.TileToScreen(to.X, to.Y);
        var t = Mathf.Clamp(_walkT, 0f, 1f);
        _explore.SetActorScreenPosition(_walkerId, new Vector2(a.X + (b.X - a.X) * t, a.Y + (b.Y - a.Y) * t));
    }

    List<(string Label, Action Run, bool Enabled)> ActionsForPick(IsoRoomPick pick)
    {
        var actions = new List<(string Label, Action Run, bool Enabled)>();
        foreach (var item in _explore.View.InteractablesAt(pick.X, pick.Y))
        {
            if (!string.IsNullOrEmpty(item.Action))
            {
                var action = item.Action;
                var label = item.Label;
                actions.Add((label, () => RunSafehouseAction(action), true));
                continue;
            }
            if (!string.IsNullOrEmpty(item.ChoiceId) && _shell.Screen == ShellScreen.Case)
            {
                var choice = _shell.Case().Choices.FirstOrDefault(row => row.Id == item.ChoiceId);
                var id = item.ChoiceId;
                var label = choice is null ? item.Label : ChoiceButtonLabel(choice);
                actions.Add((label, () =>
                {
                    if (id == "continue_from_case") _shell.ContinueFromCase();
                    else _shell.ChooseCase(id);
                    _popupPick = null;
                    Render();
                }, choice?.Enabled ?? true));
            }
            else if (!string.IsNullOrEmpty(item.Label) && item.Kind == "npc" && _shell.Screen == ShellScreen.Case)
            {
                var speak = _shell.Case().Choices.FirstOrDefault(choice =>
                    choice.Label.Contains(item.Label, StringComparison.OrdinalIgnoreCase)
                    || choice.Id.StartsWith("dialogue:open:", StringComparison.Ordinal) && choice.Label.Contains(item.Label, StringComparison.OrdinalIgnoreCase));
                if (speak is not null)
                {
                    var id = speak.Id;
                    actions.Add((speak.Label, () => { _shell.ChooseCase(id); _popupPick = null; Render(); }, speak.Enabled));
                }
            }
        }
        var actor = _explore.View.Actors.FirstOrDefault(row => row.X == pick.X && row.Y == pick.Y && row.Kind == "npc")
            ?? _explore.View.Actors.FirstOrDefault(row => row.Id == pick.ActorId && row.Kind == "npc");
        if (actor is not null && _shell.Screen == ShellScreen.Case)
        {
            if (actor.Name.Contains("Acolyte Bren", StringComparison.OrdinalIgnoreCase))
            {
                foreach (var duty in _shell.Case().Choices.Where(choice =>
                             choice.Id is "take_bren_along" or "leave_bren_at_safehouse" or "dialogue:open:Acolyte Bren"))
                {
                    var id = duty.Id;
                    actions.Add((duty.Label, () => { _shell.ChooseCase(id); _popupPick = null; Render(); }, duty.Enabled));
                }
            }
            else if (actions.Count == 0)
            {
                var speak = _shell.Case().Choices.FirstOrDefault(choice =>
                    choice.Label.Contains(actor.Name, StringComparison.OrdinalIgnoreCase)
                    || choice.Id == "dialogue:open:" + actor.Name);
                if (speak is not null)
                {
                    var id = speak.Id;
                    actions.Add((speak.Label, () => { _shell.ChooseCase(id); _popupPick = null; Render(); }, speak.Enabled));
                }
            }
        }
        return actions
            .GroupBy(row => row.Label, StringComparer.Ordinal)
            .Select(group => group.First())
            .ToList();
    }

    void ShowActionPopup(IsoRoomPick pick)
    {
        ClearBox(_exploreHud.PopupBody);
        var title = string.IsNullOrWhiteSpace(pick.HoverLabel) ? "Actions" : pick.HoverLabel;
        _exploreHud.PopupBody.AddChild(MakeLabel(title, 14, Gold));
        foreach (var action in ActionsForPick(pick))
        {
            var run = action.Run;
            _exploreHud.PopupBody.AddChild(MakeButton(action.Label, () =>
            {
                _popupPick = null;
                _exploreHud.HidePopup();
                run();
            }, action.Enabled));
        }
        _exploreHud.PopupBody.AddChild(MakeButton("Close", () => { _popupPick = null; _exploreHud.HidePopup(); Render(); }));
        _exploreHud.ShowPopup(_popupAnchor, GetViewport().GetVisibleRect().Size);
    }

    void CloseStationPanel()
    {
        _stationOpen = false;
        Render();
    }

    void RunSafehouseAction(string action)
    {
        switch (action)
        {
            case "loadout": _shell.OpenLoadout(); break;
            case "spend_xp": _shell.OpenSpendXp(); break;
            case "save": _shell.OpenSave(); break;
            case "leave": _shell.LeaveSafehouse(); break;
            case "downtime":
                _shell.OpenHub();
                _stationOpen = true;
                _scrollToDowntime = true;
                break;
        }
        Render();
    }

    public override void _Input(InputEvent @event)
    {
        if (@event is InputEventMouse mouse)
        {
            _pointerViewport = mouse.Position;
            _hasPointer = true;
        }
    }

    Vector2 PointerWorld(Node2D space)
    {
        var viewportPoint = _hasPointer ? _pointerViewport : space.GetViewport().GetMousePosition();
        return space.GetGlobalTransformWithCanvas().AffineInverse() * viewportPoint;
    }

    public override void _UnhandledInput(InputEvent @event)
    {
        if (@event is InputEventKey key && key.Pressed && key.Keycode == Key.Escape)
        {
            if (_exploreHud.PopupVisible)
            {
                _popupPick = null;
                _exploreHud.HidePopup();
                Render();
            }
            else if (_menuOpen)
            {
                _menuOpen = false;
                Render();
            }
            else if (_stationOpen)
            {
                CloseStationPanel();
            }
            else if (_exploreHud.OutcomeVisible)
            {
                _outcomeDismissed = true;
                Render();
            }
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
        PinFooter(MakeButton("Back", () => { _shell.GoTitle(); Render(); }));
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
        PinFooter(MakeButton("Back", () => { _shell.CloseSave(); Render(); }));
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
                _body.AddChild(MakeButton(
                    view.CanRollOmenPackage ? "Roll wounds, Lantern-Sparks, and omen" : "Wounds, Lantern-Sparks, and omen rolled",
                    () => { _shell.RollOmenPackage(); Render(); },
                    view.CanRollOmenPackage));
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
        PinFooter(nav);
    }

    void RenderHub()
    {
        var view = _shell.Hub();
        _body.AddChild(MakeLabel(view.SafehouseName, 18, Gold));
        var resources = MakeLabel(view.ResourceLine.Replace("Lantern-Sparks", "Lantern\u2011Sparks"), 16, Gold);
        resources.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _body.AddChild(resources);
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
            _body.AddChild(MakeButton("Enter the confrontation", EnterArmedCombat, CanFieldAcolyte()));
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
        PinFooter(MakeButton(view.ReturnLabel, () => { _shell.CloseLoadout(); Render(); }));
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
        PinFooter(MakeButton(view.ReturnLabel, () => { _shell.CloseSpendXp(); Render(); }));
    }

    void RenderEpilogue()
    {
        var view = _shell.Epilogue();
        _body.AddChild(MakeLabel(view.Title, 20, Gold));
        _body.AddChild(MakeWrap(view.Summary));
        foreach (var ending in view.Endings)
            _body.AddChild(MakeLabel(ending, 13, Parchment));
        PinFooter(MakeButton("Return to Title", () => { _shell.ReturnFromEpilogue(); Render(); }));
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
        var label = new Label { Text = text, AutowrapMode = TextServer.AutowrapMode.WordSmart, MouseFilter = Control.MouseFilterEnum.Ignore };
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

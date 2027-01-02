using Godot;
using VesperInquest.Core;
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
    string _arrivalKey = "";
    string _arrivalSceneId = "";
    string _arrivalBaselineMessage = "";
    bool _arrivalPending;
    bool _arrivalShown;
    bool _arrivalDismissed;
    int _arrivalRevision = -1;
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
    public Rect2 OutcomeDrawerRect => _exploreHud is { OutcomeVisible: true } ? _exploreHud.OutcomeRect : new Rect2();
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
        var userDataDir = OS.GetUserDataDir();
        LegacySaveDirectoryMigration.Migrate(userDataDir);
        var saveDir = Path.Combine(userDataDir, "saves");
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
        _exploreHud.NoticeDismissed += DismissArrivalNotice;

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

        _status = MakeLabel("Vesper Inquest", 22, Gold);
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

    public void Refresh() => Render();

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
            ShellScreen.Title => "Vesper Inquest  ·  The Emberreach Arc",
            ShellScreen.CharGen => "Character Creation",
            ShellScreen.Hub => "Safe House",
            ShellScreen.Case => "Case File",
            ShellScreen.Battle => "Tactical Board",
            ShellScreen.Epilogue => "Campaign Epilogue",
            ShellScreen.Load => "Load Saved Game",
            ShellScreen.Save => "Save Game",
            ShellScreen.Loadout => "Loadout",
            ShellScreen.SpendXp => "Spend Experience",
            ShellScreen.Requisition => "Requisition",
            _ => "Vesper Inquest",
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
                case ShellScreen.Requisition: RenderRequisition(); break;
            }
        }
        if (exploring)
            RenderExploration();
        RenderSparksPrompt();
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
        if (@event is InputEventKey key && key.Pressed && !key.Echo
            && (key.Keycode == Key.Escape || key.PhysicalKeycode == Key.Escape || key.IsActionPressed("ui_cancel")))
        {
            if (_powerPickerOpen)
            {
                _powerPickerOpen = false;
                Render();
            }
            else if (_exploreHud.PopupVisible)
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
            else if (_arrivalShown)
            {
                DismissArrivalNotice();
            }
        }
    }

    void DismissArrivalNotice()
    {
        _arrivalPending = false;
        _arrivalShown = false;
        _arrivalDismissed = true;
        _noticeUntilMs = 0;
        SyncArrivalState(true);
        _exploreHud.HideNotice();
    }

    void SyncArrivalState(bool dismissed)
    {
        if (string.IsNullOrEmpty(_arrivalSceneId)) return;
        _shell.SetArrivalState(_arrivalSceneId, dismissed);
        _arrivalRevision = _shell.ArrivalRevision;
    }
}

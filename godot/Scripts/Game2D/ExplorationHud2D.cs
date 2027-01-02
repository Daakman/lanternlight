using Godot;
using System;

/// <summary>Minimal exploration chrome: top location bar, corner utilities,
/// on-map action popup, conversation panel, outcome drawer, and station views.</summary>
public partial class ExplorationHud2D : CanvasLayer
{
    static readonly Color Iron = new("1a1612ee");
    static readonly Color Panel = new("241e18");
    static readonly Color Gold = new("d4a017");
    static readonly Color Parchment = new("e8dcc8");
    static readonly Color Muted = new("a89880");

    Control _root = null!;
    PanelContainer _topBar = null!;
    Label _location = null!;
    Label _status = null!;
    PanelContainer _noticePanel = null!;
    Label _notice = null!;
    Button _noticeDismiss = null!;
    Button _journalToggle = null!;
    Button _rerollRecover = null!;
    PanelContainer _journal = null!;
    VBoxContainer _journalBody = null!;
    HBoxContainer _corners = null!;
    PanelContainer _popup = null!;
    VBoxContainer _popupBody = null!;
    PanelContainer _conversation = null!;
    VBoxContainer _conversationBody = null!;
    PanelContainer _outcome = null!;
    VBoxContainer _outcomeBody = null!;
    VBoxContainer _outcomeActions = null!;
    PanelContainer _station = null!;
    VBoxContainer _stationBody = null!;
    PanelContainer _menu = null!;
    VBoxContainer _menuBody = null!;

    public VBoxContainer JournalBody => _journalBody;
    public VBoxContainer PopupBody => _popupBody;
    public VBoxContainer ConversationBody => _conversationBody;
    public VBoxContainer OutcomeBody => _outcomeBody;
    public VBoxContainer OutcomeActions => _outcomeActions;
    public VBoxContainer StationBody => _stationBody;
    public VBoxContainer MenuBody => _menuBody;
    public bool JournalVisible => _journal.Visible;
    public bool PopupVisible => _popup.Visible;
    public bool ConversationVisible => _conversation.Visible;
    public bool OutcomeVisible => _outcome.Visible;
    public bool StationVisible => _station.Visible;
    public bool MenuVisible => _menu.Visible;
    public bool RerollRecoverVisible => _rerollRecover.Visible;
    public bool SidebarCollapsed => !_conversation.Visible && !_station.Visible;

    public event Action? JournalToggled;
    public event Action? LoadoutPressed;
    public event Action? SavePressed;
    public event Action? MenuPressed;
    public event Action? PopupDismissed;
    public event Action? RerollRecoverPressed;
    public event Action? StationClosePressed;
    public event Action? NoticeDismissed;

    public override void _Ready()
    {
        Layer = 11;
        _root = new Control { Name = "ExploreHudRoot", MouseFilter = Control.MouseFilterEnum.Ignore };
        _root.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        AddChild(_root);

        _topBar = MakePanel();
        _topBar.SetAnchorsPreset(Control.LayoutPreset.TopWide);
        _topBar.OffsetLeft = 8;
        _topBar.OffsetTop = 8;
        _topBar.OffsetRight = -8;
        _topBar.OffsetBottom = 56;
        _topBar.CustomMinimumSize = new Vector2(0, 44);
        _root.AddChild(_topBar);
        var topRow = new HBoxContainer();
        _topBar.AddChild(topRow);
        var titles = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        topRow.AddChild(titles);
        _location = MakeLabel("Vesper Inquest", 16, Gold);
        _location.AutowrapMode = TextServer.AutowrapMode.Off;
        titles.AddChild(_location);
        _status = MakeLabel("", 12, Muted);
        _status.AutowrapMode = TextServer.AutowrapMode.Off;
        // The notice is a full-width banner band directly below the top bar
        // (not a centred label). LayoutChrome gives it a height for the
        // wrapped text and pushes the journal / conversation / station
        // panels below it, so it can never overlap them at any viewport
        // size. The panel is click-through like the label it replaces.
        _noticePanel = MakePanel();
        _noticePanel.Name = "ExploreNotice";
        _noticePanel.Visible = false;
        _noticePanel.MouseFilter = Control.MouseFilterEnum.Ignore;
        _noticePanel.SetAnchorsPreset(Control.LayoutPreset.TopWide);
        // Row inside the panel: the notice text (click-through label) and
        // a small Dismiss button. The panel itself stays MouseFilter.Ignore
        // so board clicks pass through everywhere except the button.
        var noticeRow = new HBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        _notice = MakeLabel("", 14, Gold);
        _notice.HorizontalAlignment = HorizontalAlignment.Center;
        _notice.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        // Dismiss sits on the left so the right-side conversation and
        // station panels, which draw above this band, cannot cover it.
        _noticeDismiss = MakeButton("Dismiss", () => NoticeDismissed?.Invoke());
        noticeRow.AddChild(_noticeDismiss);
        noticeRow.AddChild(_notice);
        _noticePanel.AddChild(noticeRow);
        _root.AddChild(_noticePanel);
        titles.AddChild(_status);
        _rerollRecover = MakeButton("Lantern-Spark Reroll", () => RerollRecoverPressed?.Invoke());
        _rerollRecover.Visible = false;
        topRow.AddChild(_rerollRecover);
        _journalToggle = MakeButton("Journal", () => JournalToggled?.Invoke());
        topRow.AddChild(_journalToggle);

        _journal = MakePanel();
        _journal.SetAnchorsPreset(Control.LayoutPreset.TopWide);
        _journal.OffsetLeft = 8;
        _journal.OffsetTop = 56;
        _journal.OffsetRight = -360;
        _journal.OffsetBottom = 220;
        _root.AddChild(_journal);
        var journalScroll = new ScrollContainer { SizeFlagsVertical = Control.SizeFlags.ExpandFill, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        _journal.AddChild(journalScroll);
        _journalBody = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        journalScroll.AddChild(_journalBody);

        _corners = new HBoxContainer();
        _corners.SetAnchorsPreset(Control.LayoutPreset.BottomLeft);
        _corners.OffsetLeft = 8;
        _corners.OffsetTop = -44;
        _corners.OffsetRight = 280;
        _corners.OffsetBottom = -8;
        _root.AddChild(_corners);
        _corners.AddChild(MakeButton("Inspect Loadout", () => LoadoutPressed?.Invoke()));
        _corners.AddChild(MakeButton("Save Game", () => SavePressed?.Invoke()));
        _corners.AddChild(MakeButton("Menu", () => MenuPressed?.Invoke()));

        _popup = MakePanel();
        _popup.Visible = false;
        _root.AddChild(_popup);
        _popupBody = new VBoxContainer();
        _popup.AddChild(_popupBody);

        _conversation = MakePanel();
        _conversation.SetAnchorsPreset(Control.LayoutPreset.RightWide);
        _root.AddChild(_conversation);
        var conversationScroll = new ScrollContainer { SizeFlagsVertical = Control.SizeFlags.ExpandFill, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        _conversation.AddChild(conversationScroll);
        _conversationBody = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        conversationScroll.AddChild(_conversationBody);

        _outcome = MakePanel();
        _outcome.SetAnchorsPreset(Control.LayoutPreset.CenterBottom);
        _root.AddChild(_outcome);
        var outcomeColumn = new VBoxContainer { SizeFlagsVertical = Control.SizeFlags.ExpandFill, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, MouseFilter = Control.MouseFilterEnum.Pass };
        _outcome.AddChild(outcomeColumn);
        // The drawer must never swallow board clicks: its panel, layout
        // containers, and scroll area let input fall through to the board,
        // so an exit underneath still opens its popup (which then dismisses
        // the drawer). Buttons and the scrollbar keep their own handling.
        var outcomeScroll = new ScrollContainer
        {
            SizeFlagsVertical = Control.SizeFlags.ExpandFill,
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            MouseFilter = Control.MouseFilterEnum.Pass,
        };
        outcomeColumn.AddChild(outcomeScroll);
        _outcomeBody = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, MouseFilter = Control.MouseFilterEnum.Pass };
        outcomeScroll.AddChild(_outcomeBody);
        _outcomeActions = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, MouseFilter = Control.MouseFilterEnum.Pass };
        outcomeColumn.AddChild(_outcomeActions);

        _station = MakePanel();
        _station.SetAnchorsPreset(Control.LayoutPreset.RightWide);
        _root.AddChild(_station);
        var stationColumn = new VBoxContainer { SizeFlagsVertical = Control.SizeFlags.ExpandFill, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        _station.AddChild(stationColumn);
        var stationHeader = new HBoxContainer();
        stationColumn.AddChild(stationHeader);
        var stationTitle = MakeLabel("Safe House", 15, Gold);
        stationTitle.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        stationHeader.AddChild(stationTitle);
        stationHeader.AddChild(MakeButton("Close", () => StationClosePressed?.Invoke()));
        var stationScroll = new ScrollContainer { SizeFlagsVertical = Control.SizeFlags.ExpandFill, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        stationColumn.AddChild(stationScroll);
        _stationBody = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        stationScroll.AddChild(_stationBody);

        _menu = MakePanel();
        _menu.SetAnchorsPreset(Control.LayoutPreset.BottomLeft);
        _menu.GrowVertical = Control.GrowDirection.Begin;
        _root.AddChild(_menu);
        _menuBody = new VBoxContainer();
        _menu.AddChild(_menuBody);

        HideAllTransient();
        LayoutChrome();
        GetViewport().SizeChanged += LayoutChrome;
    }

    public override void _ExitTree()
    {
        var viewport = GetViewport();
        if (viewport is not null)
            viewport.SizeChanged -= LayoutChrome;
    }

    public void BindChrome(string location, string status)
    {
        if (!string.IsNullOrEmpty(location))
            _location.Text = location;
        if (status is not null)
            _status.Text = status;
        LayoutChrome();
    }

    public void SetJournalVisible(bool visible) => SetPanel(_journal, visible);

    public void SetConversationVisible(bool visible) => SetPanel(_conversation, visible);

    public void SetOutcomeVisible(bool visible)
    {
        // Unlike the other panels, the drawer stays click-through even
        // when visible: MouseFilter.Ignore lets board clicks beneath it
        // reach ExplorationBoard2D._UnhandledInput. The action buttons and
        // scrollbar still consume their own input.
        _outcome.Visible = visible;
        _outcome.MouseFilter = Control.MouseFilterEnum.Ignore;
    }

    public Rect2 OutcomeRect => _outcome is { Visible: true } ? _outcome.GetGlobalRect() : new Rect2();

    public void SetStationVisible(bool visible) => SetPanel(_station, visible);

    public void SetMenuVisible(bool visible)
    {
        SetPanel(_menu, visible);
        LayoutChrome();
    }

    public void SetRerollRecoverVisible(bool visible)
    {
        _rerollRecover.Visible = visible;
        _rerollRecover.MouseFilter = visible ? Control.MouseFilterEnum.Stop : Control.MouseFilterEnum.Ignore;
    }

    public bool NoticeVisible => _noticePanel.Visible;
    public string NoticeText => _noticePanel.Visible ? _notice.Text : "";

    public void ShowNotice(string text)
    {
        _notice.Text = text;
        _noticePanel.Visible = true;
        _noticePanel.MouseFilter = Control.MouseFilterEnum.Ignore;
        LayoutChrome();
    }

    public void HideNotice()
    {
        _noticePanel.Visible = false;
        LayoutChrome();
    }

    public void HidePopup()
    {
        SetPanel(_popup, false);
        Clear(_popupBody);
    }

    public void HideAllTransient()
    {
        HidePopup();
        SetPanel(_journal, false);
        SetPanel(_conversation, false);
        SetPanel(_outcome, false);
        SetPanel(_station, false);
        SetPanel(_menu, false);
        SetRerollRecoverVisible(false);
    }

    public void ShowPopup(Vector2 viewportPoint, Vector2 viewportSize)
    {
        SetPanel(_popup, true);
        var width = 260f;
        var height = Math.Max(88f, 36f + _popupBody.GetChildCount() * 34f);
        var x = Mathf.Clamp(viewportPoint.X + 12f, 8f, Math.Max(8f, viewportSize.X - width - 8f));
        // Keep popups below the notice banner when it is showing.
        var minY = _noticePanel.Visible ? _noticePanel.OffsetBottom + 4f : 56f;
        var y = Mathf.Clamp(viewportPoint.Y - height - 8f, minY, Math.Max(minY, viewportSize.Y - height - 52f));
        _popup.SetAnchorsPreset(Control.LayoutPreset.TopLeft);
        _popup.OffsetLeft = x;
        _popup.OffsetTop = y;
        _popup.OffsetRight = x + width;
        _popup.OffsetBottom = y + height;
    }

    public bool PopupContains(Vector2 viewportPoint) =>
        _popup.Visible && _popup.GetGlobalRect().HasPoint(viewportPoint);

    public void DismissPopup()
    {
        if (!_popup.Visible) return;
        HidePopup();
        PopupDismissed?.Invoke();
    }

    void LayoutChrome()
    {
        if (_conversation is null || _noticePanel is null) return;
        var view = GetViewport().GetVisibleRect().Size;
        var panel = Mathf.Clamp(view.X * 0.32f, 300f, 420f);
        // The notice banner occupies a band below the top bar. When it is
        // visible, every panel that used to start at y=56 starts below the
        // band instead, so the banner never covers conversation, journal,
        // or station text at any viewport size. The band grows with the
        // wrapped text (roughly 7 px per 14 px character) so long notices
        // stay fully readable on narrow screens.
        // Side panels keep their full height. The notice band draws
        // behind the conversation and station panels, so those panels
        // stay readable and their actions stay inside the scroll area.
        // Only the journal, which sits on the left under the band, moves down.
        var journalTop = 56f;
        if (_noticePanel.Visible)
        {
            var innerWidth = Math.Max(40f, view.X - 16f - 16f);
            var charsPerLine = Math.Max(10f, innerWidth / 7f);
            var lines = Math.Max(1, (int)Math.Ceiling(_notice.Text.Length / charsPerLine));
            var bandHeight = Math.Max(40f, 12f + lines * 18f);
            _noticePanel.AnchorLeft = 0;
            _noticePanel.AnchorTop = 0;
            _noticePanel.AnchorRight = 1;
            _noticePanel.AnchorBottom = 0;
            _noticePanel.OffsetLeft = 8;
            _noticePanel.OffsetTop = 60;
            _noticePanel.OffsetRight = -8;
            _noticePanel.OffsetBottom = 60 + bandHeight;
            journalTop = 60 + bandHeight + 4;
            // Keep the band out from under an open right-side panel when
            // there is room beside it, so the arrival text stays visible.
            var rightOpen = _conversation.Visible || _station.Visible;
            var beside = view.X - panel - 24f;
            _noticePanel.OffsetRight = (rightOpen && beside >= 280f) ? -(panel + 16f) : -8f;
        }
        _conversation.OffsetLeft = -panel;
        _conversation.OffsetTop = 56;
        _conversation.OffsetRight = -8;
        _conversation.OffsetBottom = -52;
        _station.OffsetLeft = -panel;
        _station.OffsetTop = 56;
        _station.OffsetRight = -8;
        _station.OffsetBottom = -16;
        _journal.OffsetTop = journalTop;
        _journal.OffsetBottom = journalTop + 164;
        _journal.OffsetRight = _conversation.Visible || _station.Visible ? -(panel + 16) : -8;
        _outcome.OffsetLeft = -Mathf.Min(420f, view.X * 0.42f);
        _outcome.OffsetRight = Mathf.Min(420f, view.X * 0.42f);
        // 192 px, matching the pre-#13 drawer, so a normal outcome is
        // readable without scrolling. Exit plates lift above this rect.
        _outcome.OffsetTop = -248;
        _outcome.OffsetBottom = -56;
        if (_corners.GetChildCount() > 0 && _corners.GetChild(0) is CanvasItem loadoutCorner)
            loadoutCorner.Visible = !_station.Visible;
        // Sit fully above the bottom corner bar (Inspect Loadout / Save Game / Menu),
        // sized to the real content so the panel never grows down over those buttons.
        var menuButtons = Math.Max(4, _menuBody.GetChildCount());
        var menuMin = _menu.GetCombinedMinimumSize();
        var menuHeight = Math.Max(16f + menuButtons * 34f, menuMin.Y);
        const float cornerBarTop = 52f;
        _menu.OffsetLeft = 8;
        _menu.OffsetBottom = -cornerBarTop;
        _menu.OffsetTop = -(cornerBarTop + menuHeight);
        _menu.OffsetRight = Math.Max(220f, 8f + menuMin.X);
        _topBar.OffsetLeft = 8;
        _topBar.OffsetTop = 8;
        _topBar.OffsetRight = -8;
        _topBar.OffsetBottom = 56;
        _topBar.AnchorLeft = 0;
        _topBar.AnchorTop = 0;
        _topBar.AnchorRight = 1;
        _topBar.AnchorBottom = 0;
    }

    static void SetPanel(Control panel, bool visible)
    {
        panel.Visible = visible;
        panel.MouseFilter = visible ? Control.MouseFilterEnum.Stop : Control.MouseFilterEnum.Ignore;
    }

    static void Clear(Node node)
    {
        foreach (var child in node.GetChildren())
        {
            node.RemoveChild(child);
            child.QueueFree();
        }
    }

    static PanelContainer MakePanel()
    {
        var panel = new PanelContainer { MouseFilter = Control.MouseFilterEnum.Stop, ClipContents = true };
        var style = new StyleBoxFlat
        {
            BgColor = Iron,
            BorderColor = Gold,
            BorderWidthBottom = 1,
            BorderWidthTop = 1,
            BorderWidthLeft = 1,
            BorderWidthRight = 1,
            ContentMarginLeft = 8,
            ContentMarginRight = 8,
            ContentMarginTop = 6,
            ContentMarginBottom = 6,
        };
        panel.AddThemeStyleboxOverride("panel", style);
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
        var button = new Button { Text = text, Disabled = !enabled };
        VesperButtonStyles.Apply(button, 8, 4);
        button.Pressed += pressed;
        return button;
    }
}

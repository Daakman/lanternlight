using Godot;
using Lanternfall.Core;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

/// <summary>
/// Phase 3a front-end: a 3D world over the ported adventure engine.
/// The engine stays authoritative -- hotspots either fire a choice or
/// open the current scene's panel, and travel choices teleport the
/// player to the matching zone. Combat is still the scripted auto-fight
/// (Phase 3b replaces it with the tactical grid). UI is built in code:
/// status bar, log, bottom prompt, and a centred scene panel.
/// </summary>
public partial class Main : Node2D
{
    private GameData _data = null!;
    private AdventureEngine _engine = null!;
    private Player _player = null!;
    private List<Hotspot> _hotspots = [];
    private bool _eWasDown;
    private bool _tabWasDown;

    private Label _status = null!;
    private Label _prompt = null!;
    private VBoxContainer _logBox = null!;
    private PanelContainer _panel = null!;
    private RichTextLabel _panelText = null!;
    private VBoxContainer _panelChoices = null!;
    private Button _rerollButton = null!;
    private bool _panelOpen;
    private Control _pauseMenu = null!;
    private bool _pauseMenuOpen;

    // Zone spawn points in pixels (world units x 16). Matches the
    // z=3 spawn of the 3D layout.
    private static readonly Dictionary<string, Vector2> ZoneSpawn = new()
    {
        ["intro"] = new Vector2(0, 48),
        ["safehouse"] = new Vector2(0, 48),
        ["wardrobe"] = new Vector2(0, 48),
        ["docks"] = new Vector2(-320, 48),
        ["archive"] = new Vector2(320, 48),
        ["informant"] = new Vector2(640, 48),
        ["chapel"] = new Vector2(-640, 48),
        ["chapel_approach"] = new Vector2(-640, 48),
        ["aftermath"] = new Vector2(-640, 48),
        ["crew_confrontation"] = new Vector2(-320, 48),
        ["midnight"] = new Vector2(0, 48),
    };

    public override void _Ready()
    {
        _hotspots = WorldBuilder.Build(this);
        _player = new Player();
        AddChild(_player);
        // Camera as a sibling, pinned to the active room (see Player).
        _player.AttachCamera(this);
        BuildUi();
        NewGame();
    }

    private void BuildUi()
    {
        var layer = new CanvasLayer();
        AddChild(layer);
        var root = new VBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        // SetAnchorsPreset(..., keepOffsets: false) so the root really
        // fills the viewport; assigning AnchorsPreset alone keeps the
        // zero-size default offsets and collapses the layout to the top.
        root.SetAnchorsPreset(Control.LayoutPreset.FullRect, false);
        root.AddThemeConstantOverride("separation", 6);
        layer.AddChild(root);

        var topBar = new HBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        _status = new Label
        {
            HorizontalAlignment = HorizontalAlignment.Left,
            Text = "Lanternfall",
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            // The status line is longer than the viewport; without
            // wrapping its minimum width pushes the top-bar buttons
            // off the right edge of the window. Wrapping needs two
            // lines of minimum height, or the wrapped text clips away.
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
            CustomMinimumSize = new Vector2(0, 44),
        };
        topBar.AddChild(_status);
        var saveButton = new Button { Text = "Save" };
        saveButton.Pressed += () => { _engine.Save(); Log("Game saved."); };
        topBar.AddChild(saveButton);
        var newButton = new Button { Text = "New game" };
        newButton.Pressed += NewGame;
        topBar.AddChild(newButton);
        var menuButton = new Button { Text = "Menu (Esc)" };
        menuButton.Pressed += TogglePauseMenu;
        topBar.AddChild(menuButton);
        root.AddChild(topBar);

        BuildPauseMenu(layer);

        _logBox = new VBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        _logBox.CustomMinimumSize = new Vector2(0, 90);
        root.AddChild(_logBox);

        var spacer = new Control { SizeFlagsVertical = Control.SizeFlags.ExpandFill, MouseFilter = Control.MouseFilterEnum.Ignore };
        root.AddChild(spacer);

        _prompt = new Label { HorizontalAlignment = HorizontalAlignment.Center, Text = "WASD move  -  E interact  -  Tab journal  -  Esc menu" };
        root.AddChild(_prompt);

        var center = new CenterContainer();
        center.SetAnchorsPreset(Control.LayoutPreset.FullRect, false);
        layer.AddChild(center);
        _panel = new PanelContainer { Visible = false, CustomMinimumSize = new Vector2(640, 0) };
        center.AddChild(_panel);
        var panelBox = new VBoxContainer();
        panelBox.AddThemeConstantOverride("separation", 6);
        _panel.AddChild(panelBox);
        _panelText = new RichTextLabel
        {
            BbcodeEnabled = false,
            ScrollActive = true,
            CustomMinimumSize = new Vector2(0, 240),
        };
        panelBox.AddChild(_panelText);
        _panelChoices = new VBoxContainer();
        _panelChoices.AddThemeConstantOverride("separation", 4);
        panelBox.AddChild(_panelChoices);
        var footer = new HBoxContainer();
        footer.AddThemeConstantOverride("separation", 6);
        _rerollButton = new Button { Text = "Spend a fate point to reroll", Visible = false };
        _rerollButton.Pressed += OnRerollPressed;
        footer.AddChild(_rerollButton);
        var closeButton = new Button { Text = "Close — return to the world" };
        closeButton.Pressed += ClosePanel;
        footer.AddChild(closeButton);
        panelBox.AddChild(footer);
    }

    // Pause / exit overlay: ESC or the Menu button. Blocks world input
    // while open; the game state is untouched until a button is chosen.
    private void BuildPauseMenu(CanvasLayer layer)
    {
        _pauseMenu = new Control { Visible = false };
        _pauseMenu.SetAnchorsPreset(Control.LayoutPreset.FullRect, false);
        var dim = new ColorRect { Color = new Color(0, 0, 0, 0.6f) };
        dim.SetAnchorsPreset(Control.LayoutPreset.FullRect, false);
        _pauseMenu.AddChild(dim);
        var center = new CenterContainer();
        center.SetAnchorsPreset(Control.LayoutPreset.FullRect, false);
        _pauseMenu.AddChild(center);
        var box = new PanelContainer { CustomMinimumSize = new Vector2(320, 0) };
        center.AddChild(box);
        var vbox = new VBoxContainer();
        vbox.AddThemeConstantOverride("separation", 8);
        box.AddChild(vbox);
        vbox.AddChild(new Label { Text = "Paused", HorizontalAlignment = HorizontalAlignment.Center });
        var resume = new Button { Text = "Resume" };
        resume.Pressed += () => SetPauseMenu(false);
        vbox.AddChild(resume);
        var saveQuit = new Button { Text = "Save & Quit" };
        saveQuit.Pressed += () => { _engine.Save(); Log("Saved. Good hunting."); GetTree().Quit(); };
        vbox.AddChild(saveQuit);
        var quit = new Button { Text = "Quit to Desktop" };
        quit.Pressed += () => GetTree().Quit();
        vbox.AddChild(quit);
        layer.AddChild(_pauseMenu);
    }

    public override void _Input(InputEvent e)
    {
        if (e is InputEventKey key && key.Pressed && !key.Echo && key.Keycode == Key.Escape)
            TogglePauseMenu();
    }

    private void TogglePauseMenu() => SetPauseMenu(!_pauseMenuOpen);

    private void SetPauseMenu(bool open)
    {
        _pauseMenuOpen = open;
        _pauseMenu.Visible = open;
        _player.InputEnabled = !open && !_panelOpen;
    }

    // -- game setup ------------------------------------------------------
    private string FindDataDir()
    {
        foreach (var candidate in new[] { "../data", "data", "res://../data" })
            if (Directory.Exists(candidate)) return candidate;
        throw new InvalidOperationException("could not locate the data/ folder from " + Directory.GetCurrentDirectory());
    }

    private void NewGame()
    {
        _data = GameData.LoadFromDirectory(FindDataDir());
        var adv = AdventureData.LoadFromDirectory(FindDataDir(), "first_case");
        var rng = new RandomRng();
        var party = adv.Party.EnumerateArray()
            .Select(s => Character.GenerateCharacter(_data, rng,
                s.GetProperty("name").GetString()!,
                s.GetProperty("homeworld").GetString()!,
                s.GetProperty("career").GetString()!))
            .ToList();
        _engine = new AdventureEngine(_data, rng, adv, characters: party);
        _logBox.GetChildren().ToList().ForEach(c => c.QueueFree());
        _panel.Visible = false;
        _panelOpen = false;
        _player.InputEnabled = true;
        TeleportToScene(_engine.State.Scene);
        RefreshStatus();
        Log($"Welcome, {_engine.Character.Name}. Find Ostrane in the safehouse.");
    }

    private void TeleportToScene(string sceneId)
    {
        if (ZoneSpawn.TryGetValue(sceneId, out var spawn))
        {
            // Every spawn is its room centre + (0, 48), so spawn.X is
            // the centre: chapel -640, docks -320, safehouse 0,
            // archive 320, viaduct 640, all at y 0. Pin the camera
            // there before moving the player, so only this room shows.
            _player.SetRoomCentre(new Vector2(spawn.X, 0f));
            _player.TeleportTo(spawn);
        }
        _player.SetOutfitColor(OutfitColor(_engine.State.Outfit));
    }

    private static Color OutfitColor(string? outfit) => outfit switch
    {
        "dockhand" => new Color(0.54f, 0.42f, 0.29f),
        "uniform" => new Color(0.18f, 0.44f, 0.42f),
        "armour" => new Color(0.6f, 0.63f, 0.66f),
        "pilgrim" => new Color(0.91f, 0.89f, 0.82f),
        _ => new Color(0.69f, 0.23f, 0.19f),
    };

    private void RefreshStatus()
    {
        var c = _engine.Character;
        _status.Text = $"{_engine.Adventure.Title}  |  {_engine.Character.Name} (active, {c.CareerId})" +
            $"  Wounds {Math.Max(0, c.Wounds)}/{c.MaxWounds}  Fate {c.FatePoints}  XP {c.Xp}  |  {_engine.ClockText()}";
    }

    private void Log(string line)
    {
        // Trim to the last 8 entries. RemoveChild first: QueueFree only
        // deletes at end of frame, so a while loop on GetChildCount()
        // would spin forever once the log passed the cap.
        var excess = _logBox.GetChildCount() - 7;
        for (var i = 0; i < excess; i++)
        {
            var child = _logBox.GetChild(0);
            _logBox.RemoveChild(child);
            child.QueueFree();
        }
        var label = new Label { Text = line, AutowrapMode = TextServer.AutowrapMode.WordSmart };
        _logBox.AddChild(label);
    }

    // -- interaction ------------------------------------------------------
    private bool IsChoiceInScene(string sceneId, string choiceId)
    {
        if (!_engine.Adventure.Scenes.TryGetProperty(sceneId, out var scene)) return false;
        return scene.GetProperty("choices").EnumerateArray()
            .Any(c => c.GetProperty("id").GetString() == choiceId);
    }

    private bool HotspotActive(Hotspot h)
    {
        if (h.ChoiceId is not null) return IsChoiceInScene(_engine.State.Scene, h.ChoiceId);
        return h.SceneId is null || h.SceneId == _engine.State.Scene;
    }

    public override void _Process(double delta)
    {
        if (_pauseMenuOpen) return;
        var eDown = Input.IsPhysicalKeyPressed(Key.E);
        var tabDown = Input.IsPhysicalKeyPressed(Key.Tab);
        if (_panelOpen)
        {
            if (tabDown && !_tabWasDown) ClosePanel();
            _eWasDown = eDown; _tabWasDown = tabDown;
            return;
        }
        var nearest = _hotspots
            .Where(HotspotActive)
            .OrderBy(h => _player.GlobalPosition.DistanceSquaredTo(h.GlobalPosition))
            .FirstOrDefault();
        var inRange = nearest is not null
            && _player.GlobalPosition.DistanceTo(nearest.GlobalPosition) <= nearest.Radius;
        // World-space markers only for hotspots live in the current
        // scene, and the prompt label only for the one in range --
        // otherwise every zone's prompts stack on top of each other.
        foreach (var h in _hotspots)
        {
            h.SetMarkerVisible(HotspotActive(h));
            h.SetPromptVisible(inRange && h == nearest);
        }
        if (inRange && nearest is not null)
        {
            _prompt.Text = nearest.Prompt;
            if (eDown && !_eWasDown) ActivateHotspot(nearest);
        }
        else
        {
            _prompt.Text = "WASD move  -  E interact  -  Tab journal  -  Esc menu";
        }
        if (tabDown && !_tabWasDown) ShowPanel(_engine.State.Scene);
        _eWasDown = eDown; _tabWasDown = tabDown;
    }

    private void ActivateHotspot(Hotspot h)
    {
        if (h.ChoiceId is not null) OnChoice(h.ChoiceId);
        else ShowPanel(_engine.State.Scene);
    }

    private void ShowPanel(string sceneId)
    {
        if (sceneId == "__notebook__") { ShowNotebook(); return; }
        if (sceneId == "__party__") { ShowRoster(); return; }
        if (!IsRealScene(sceneId)) return;
        var (title, text, hint) = _engine.RenderScene(sceneId);
        _panelText.Text = $"--- {title} ---\n{text}" + (string.IsNullOrEmpty(hint) ? "" : $"\n  >> {hint}");
        RefreshStatus();
        _panelChoices.GetChildren().ToList().ForEach(c => c.QueueFree());
        foreach (var ac in _engine.AvailableChoices(sceneId).Where(a => a.Lock is null))
        {
            var (label, detail) = _engine.ChoiceDisplay(ac.Choice);
            var skillTag = ac.Choice.TryGetProperty("skill", out _) ? "  (skill test)" : "";
            var display = label + skillTag + (string.IsNullOrEmpty(detail) ? "" : "\n" + detail);
            var id = ac.Choice.GetProperty("id").GetString()!;
            var button = new Button { Text = display, AutowrapMode = TextServer.AutowrapMode.WordSmart };
            button.Pressed += () => OnChoice(id);
            _panelChoices.AddChild(button);
        }
        RefreshRerollButton();
        OpenPanel();
    }

    private void ShowNotebook()
    {
        _panelText.Text = "--- Notebook ---\n" + _engine.NotebookText();
        RefreshStatus();
        _panelChoices.GetChildren().ToList().ForEach(c => c.QueueFree());
        var back = new Button { Text = "Back to the safehouse" };
        back.Pressed += ClosePanel;
        _panelChoices.AddChild(back);
        _engine.State.Scene = "safehouse";
        RefreshRerollButton();
        OpenPanel();
    }

    private void ShowRoster()
    {
        _panelText.Text = "--- Retinue Roster ---  (skill tests use the active acolyte)";
        RefreshStatus();
        _panelChoices.GetChildren().ToList().ForEach(c => c.QueueFree());
        foreach (var (c, i) in _engine.Party.Select((c, i) => (c, i)))
        {
            var index = i;
            var button = new Button { Text = $"{i + 1}. {c}" + (i == _engine.ActiveIndex ? "  <-- active" : "") };
            button.Pressed += () =>
            {
                _engine.SetActive(index);
                Log($"Active acolyte: {_engine.Character.Name}");
                ClosePanel();
                RefreshStatus();
            };
            _panelChoices.AddChild(button);
        }
        _engine.State.Scene = "safehouse";
        RefreshRerollButton();
        OpenPanel();
    }

    private bool IsRealScene(string sceneId) =>
        _engine.Adventure.Scenes.TryGetProperty(sceneId, out _) && !sceneId.StartsWith("__");

    private void OpenPanel()
    {
        _panel.Visible = true;
        _panelOpen = true;
        _player.InputEnabled = false;
    }

    private void ClosePanel()
    {
        _panel.Visible = false;
        _panelOpen = false;
        _player.InputEnabled = true;
    }

    private void RefreshRerollButton()
    {
        _rerollButton.Visible = _engine.LastFailedChoice is not null && _engine.Character.FatePoints > 0;
        _rerollButton.Text = $"Spend a fate point to reroll ({_engine.Character.FatePoints} left)";
    }

    private void OnRerollPressed()
    {
        var previousScene = _engine.State.Scene;
        var result = _engine.RerollFailed();
        if (result is null) { RefreshRerollButton(); return; }
        HandleResult(result, previousScene, keepPanelOpenOnFailure: true);
    }

    // -- choice handling ---------------------------------------------------
    private void OnChoice(string choiceId)
    {
        var previousScene = _engine.State.Scene;
        var result = _engine.ProcessChoice(choiceId);
        if (!result.Ok) { Log($"  {result.Error}"); return; }
        HandleResult(result, previousScene, keepPanelOpenOnFailure: true);
    }

    private void HandleResult(ChoiceResult result, string previousScene, bool keepPanelOpenOnFailure)
    {
        if (result.Success is false)
        {
            Log($"  Test failed (roll {result.Roll} vs {result.Target}).");
            if (result.FailText is not null) Log($"  {result.FailText}");
            if (result.EscalationText is not null) Log($"  {result.EscalationText}");
            if (result.Exhausted) Log("  This approach has run its course and is no longer available.");
            if (result.AlternativeHint is not null) Log($"  Alternative: {result.AlternativeHint}");
        }
        if (result.Success is true && result.Test is not null)
            Log($"  Test succeeded (roll {result.Roll} vs {result.Target}).");
        if (result.ResultText is not null) Log($"  {result.ResultText}");
        foreach (var clueId in result.NewClues)
            Log($"  Clue found: {_engine.Adventure.Clues.GetProperty(clueId).GetProperty("name").GetString()}");
        if (result.TimeoutText is not null) Log($"  {result.TimeoutText}");
        var routeOpenedPanel = RouteTo(result.Next ?? _engine.State.Scene, previousScene);
        if (result.Success is false && keepPanelOpenOnFailure && !routeOpenedPanel)
        {
            // Stay on (or open) the panel so the player can spend fate to reroll.
            if (_panelOpen) { RefreshStatus(); RefreshRerollButton(); }
            else ShowPanel(_engine.State.Scene);
        }
        else if (_panelOpen && !routeOpenedPanel)
        {
            ClosePanel();
        }
        RefreshStatus();
    }

    private bool RouteTo(string next, string previousScene)
    {
        switch (next)
        {
            case "__notebook__":
                _engine.State.Scene = "safehouse";
                ShowNotebook();
                return true;
            case "__party__":
                _engine.State.Scene = "safehouse";
                ShowRoster();
                return true;
            case "__confrontation__":
                RunCombat(r => _engine.RunConfrontation(report: r), "aftermath");
                if (_panelOpen) return true;
                TeleportToScene(_engine.State.Scene);
                return false;
            case "__workers_fight__":
                RunCombat(r => _engine.RunWorkersFight(report: r), null);
                if (_panelOpen) return true;
                if (IsRealScene(_engine.State.Scene) && _engine.State.Scene != previousScene)
                    TeleportToScene(_engine.State.Scene);
                return false;
            case "__debrief__":
                RunDebrief();
                return true;
            case "__save_quit__":
                _engine.Save();
                Log("Saved. Good hunting.");
                return false;
            case "__quit__":
                Log("Good hunting.");
                return false;
        }
        if (IsRealScene(next) && next != previousScene)
            TeleportToScene(next);
        return false;
    }

    private void RunCombat(Func<Action<string>, bool> run, string? sceneAfterWin)
    {
        var report = new List<string>();
        var survived = run(report.Add);
        report.ForEach(Log);
        if (survived)
        {
            if (sceneAfterWin is not null)
            {
                _engine.State.Scene = sceneAfterWin;
                TeleportToScene(sceneAfterWin);
            }
        }
        else
        {
            var ending = _engine.EvaluatePartyEnding(_engine.State, _engine.Party);
            Log($"=== {ending.Title} ===");
            Log(ending.Text);
            _panelText.Text = $"=== {ending.Title} ===\n{ending.Text}";
            _panelChoices.GetChildren().ToList().ForEach(c => c.QueueFree());
            var again = new Button { Text = "Start a new retinue" };
            again.Pressed += NewGame;
            _panelChoices.AddChild(again);
            OpenPanel();
        }
        RefreshStatus();
    }

    private void RunDebrief()
    {
        var lines = new List<string>();
        var ending = _engine.Debrief(lines.Add);
        lines.ForEach(Log);
        _panelText.Text = ending is { } e
            ? "=== Debrief: " + e.Title + " ===\n" + e.Text + "\n" + string.Join("\n", lines)
            : "The night is already recorded.";
        _panelChoices.GetChildren().ToList().ForEach(c => c.QueueFree());
        var again = new Button { Text = "Start a new retinue" };
        again.Pressed += NewGame;
        _panelChoices.AddChild(again);
        OpenPanel();
        RefreshStatus();
    }
}

using Godot;
using Lanternfall.Core;
using System;
using System.IO;
using System.Linq;
using System.Text.Json;

/// <summary>
/// Playable front-end for "The Silent Bell" over the ported adventure
/// engine. Builds its UI in code: status bar (active acolyte + clock),
/// scene text, and choice buttons. Locked choices are hidden, matching
/// the Python CLI/GUI behaviour. Combat runs as a scripted auto-fight
/// (the Core decider hook is ready for a real combat UI later).
/// </summary>
public partial class Main : Control
{
    private GameData _data = null!;
    private AdventureEngine _engine = null!;
    private Label _status = null!;
    private RichTextLabel _sceneText = null!;
    private VBoxContainer _choiceBox = null!;
    private VBoxContainer _logBox = null!;

    public override void _Ready()
    {
        BuildUi();
        NewGame();
    }

    private void BuildUi()
    {
        var root = new VBoxContainer { AnchorsPreset = (int)LayoutPreset.FullRect };
        root.AddThemeConstantOverride("separation", 8);
        _status = new Label { Text = "Lanternfall", HorizontalAlignment = HorizontalAlignment.Center };
        root.AddChild(_status);
        _sceneText = new RichTextLabel
        {
            BbcodeEnabled = false,
            FitContent = true,
            ScrollActive = false,
            CustomMinimumSize = new Vector2(0, 320),
        };
        root.AddChild(_sceneText);
        _choiceBox = new VBoxContainer();
        _choiceBox.AddThemeConstantOverride("separation", 4);
        root.AddChild(_choiceBox);
        _logBox = new VBoxContainer();
        _logBox.AddThemeConstantOverride("separation", 2);
        root.AddChild(_logBox);
        AddChild(root);
    }

    private string FindDataDir()
    {
        foreach (var candidate in new[] { "../data", "data", "res://../data" })
        {
            if (Directory.Exists(candidate)) return candidate;
        }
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
        ShowScene(_engine.State.Scene);
    }

    private void Log(string line)
    {
        var label = new Label { Text = line, AutowrapMode = TextServer.AutowrapMode.WordSmart };
        _logBox.AddChild(label);
    }

    private void RefreshStatus()
    {
        var c = _engine.Character;
        _status.Text = $"{_engine.Adventure.Title}  |  {_engine.Character.Name} (active, {c.CareerId})" +
            $"  Wounds {Math.Max(0, c.Wounds)}/{c.MaxWounds}  Fate {c.FatePoints}  XP {c.Xp}  |  {_engine.ClockText()}";
    }

    private void ShowScene(string sceneId)
    {
        if (sceneId == "__notebook__")
        {
            RefreshStatus();
            _sceneText.Text = "--- Notebook ---\n" + _engine.NotebookText();
            ReplaceChoices(new[] { ("Back to the safehouse", (Action)(() => ShowScene("safehouse"))) });
            _engine.State.Scene = "safehouse";
            return;
        }
        if (sceneId == "__party__")
        {
            RefreshStatus();
            _sceneText.Text = "--- Retinue Roster ---  (skill tests use the active acolyte)";
            var entries = _engine.Party.Select((c, i) => (Label: $"{i + 1}. {c}" + (i == _engine.ActiveIndex ? "  <-- active" : ""), Index: i)).ToList();
            ReplaceChoices(entries.Select(e => (e.Label, (Action)(() =>
            {
                _engine.SetActive(e.Index);
                Log($"Active acolyte: {_engine.Character.Name}");
                ShowScene("safehouse");
            }))).ToList());
            _engine.State.Scene = "safehouse";
            return;
        }
        if (sceneId == "__confrontation__")
        {
            RefreshStatus();
            _sceneText.Text = "The confrontation begins...";
            var report = new System.Collections.Generic.List<string>();
            var survived = _engine.RunConfrontation(report: report.Add);
            report.ForEach(Log);
            if (survived)
            {
                _engine.State.Scene = "aftermath";
                ShowScene("aftermath");
            }
            else
            {
                var ending = AdventureEngine.EvaluatePartyEnding(_engine.State, _engine.Party);
                _sceneText.Text = $"=== {ending.Title} ===\n{ending.Text}";
                ReplaceChoices(new[] { ("Start a new retinue", (Action)NewGame) });
            }
            return;
        }
        if (sceneId == "__workers_fight__")
        {
            RefreshStatus();
            var report = new System.Collections.Generic.List<string>();
            _engine.RunWorkersFight(report: report.Add);
            report.ForEach(Log);
            ShowScene(_engine.State.Scene);
            return;
        }
        if (sceneId == "__debrief__")
        {
            RefreshStatus();
            var lines = new System.Collections.Generic.List<string>();
            var ending = _engine.Debrief(lines.Add);
            _sceneText.Text = ending is { } e
                ? "=== Debrief: " + e.Title + " ===\n" + e.Text + "\n" + string.Join("\n", lines)
                : "The night is already recorded.";
            ReplaceChoices(new[] { ("Start a new retinue", (Action)NewGame) });
            return;
        }
        if (sceneId == "__save_quit__" || sceneId == "__quit__")
        {
            if (sceneId == "__save_quit__") _engine.Save();
            _sceneText.Text = "Good hunting.";
            ReplaceChoices(new[] { ("Start a new retinue", (Action)NewGame) });
            return;
        }

        var (title, text, hint) = _engine.RenderScene(sceneId);
        RefreshStatus();
        _sceneText.Text = $"--- {title} ---\n{text}" + (string.IsNullOrEmpty(hint) ? "" : $"\n  >> {hint}");
        var buttons = _engine.AvailableChoices(sceneId)
            .Where(ac => ac.Lock is null)
            .Select(ac =>
            {
                var (label, detail) = _engine.ChoiceDisplay(ac.Choice);
                var skillTag = ac.Choice.TryGetProperty("skill", out _) ? "  (skill test)" : "";
                var display = label + skillTag + (string.IsNullOrEmpty(detail) ? "" : "\n" + detail);
                return (display, (Action)(() => OnChoice(ac.Choice.GetProperty("id").GetString()!)));
            }).ToList();
        ReplaceChoices(buttons);
    }

    private void OnChoice(string choiceId)
    {
        var result = _engine.ProcessChoice(choiceId);
        if (!result.Ok)
        {
            Log($"  {result.Error}");
            return;
        }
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
        ShowScene(result.Next ?? _engine.State.Scene);
    }

    private void ReplaceChoices(System.Collections.Generic.IEnumerable<(string Label, Action OnPressed)> buttons)
    {
        _choiceBox.GetChildren().ToList().ForEach(c => c.QueueFree());
        foreach (var (label, onPressed) in buttons)
        {
            var button = new Button { Text = label, AutowrapMode = TextServer.AutowrapMode.WordSmart };
            button.Pressed += onPressed;
            _choiceBox.AddChild(button);
        }
    }
}

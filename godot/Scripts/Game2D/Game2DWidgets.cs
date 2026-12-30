using Godot;
using Lanternfall.Core;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

public partial class Game2D : Node2D
{
    static string ChoiceButtonLabel(ShellCaseChoice choice) =>
        choice.IsReroll || string.IsNullOrEmpty(choice.Requirement)
            ? choice.Label
            : choice.NeedsTest ? $"{choice.Label}  [{choice.Requirement}]" : choice.Label;

    void RenderInto(VBoxContainer target, Action render)
    {
        var previous = _body;
        _body = target;
        try { render(); }
        finally { _body = previous; }
    }

    static void ClearBox(VBoxContainer box)
    {
        foreach (var child in box.GetChildren().ToArray())
        {
            box.RemoveChild(child);
            child.QueueFree();
        }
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

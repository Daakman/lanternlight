using Godot;
using System;

/// <summary>
/// A physical point of interest in the 2D world. Two kinds:
/// - ChoiceId set: pressing E fires that choice directly (travel gates,
///   wardrobe, notebook, ...). Inactive unless the choice is in the
///   engine's current scene, so one physical prop can serve two scenes.
/// - ChoiceId null: pressing E opens the current scene's choice panel.
///   SceneId optionally restricts it to one scene (NPCs, confrontation).
/// The adventure engine stays authoritative; a hotspot never resolves
/// rules itself.
/// </summary>
public partial class Hotspot : Node2D
{
    public string Prompt { get; set; } = "E — Interact";
    public string? ChoiceId { get; set; }
    public string? SceneId { get; set; }
    public float Radius { get; set; } = 38f; // 2.4 world units at 16 px/unit

    private float _pulse;

    public override void _Ready()
    {
        var label = new Label
        {
            Text = Prompt,
            HorizontalAlignment = HorizontalAlignment.Center,
            Position = new Vector2(-110, -52),
            CustomMinimumSize = new Vector2(220, 0),
            MouseFilter = Control.MouseFilterEnum.Ignore,
        };
        label.AddThemeColorOverride("font_color", new Color(1f, 0.9f, 0.55f));
        label.AddThemeColorOverride("font_outline_color", new Color(0f, 0f, 0f, 0.85f));
        label.AddThemeConstantOverride("outline_size", 6);
        AddChild(label);
    }

    public override void _Process(double delta)
    {
        _pulse += (float)delta * 2.5f;
        QueueRedraw();
    }

    public override void _Draw()
    {
        // Pulsing golden diamond marking the interaction point.
        var r = 7f + MathF.Sin(_pulse) * 2f;
        DrawColoredPolygon(new[]
        {
            new Vector2(0, -r - 4), new Vector2(r, 0),
            new Vector2(0, r - 4), new Vector2(-r, 0),
        }, new Color(1f, 0.8f, 0.3f, 0.9f));
        DrawCircle(new Vector2(0, -4), 2.5f, new Color(1f, 0.95f, 0.7f));
    }
}

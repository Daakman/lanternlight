using Godot;

/// <summary>
/// A physical point of interest in the 3D world. Two kinds:
/// - ChoiceId set: pressing E fires that choice directly (travel gates,
///   wardrobe, notebook, ...). Inactive unless the choice is in the
///   engine's current scene, so one physical prop can serve two scenes.
/// - ChoiceId null: pressing E opens the current scene's choice panel.
///   SceneId optionally restricts it to one scene (NPCs, confrontation).
/// The adventure engine stays authoritative; a hotspot never resolves
/// rules itself.
/// </summary>
public partial class Hotspot : Node3D
{
    public string Prompt { get; set; } = "E — Interact";
    public string? ChoiceId { get; set; }
    public string? SceneId { get; set; }
    public float Radius { get; set; } = 2.4f;

    private MeshInstance3D _marker = null!;

    public override void _Ready()
    {
        _marker = new MeshInstance3D
        {
            Mesh = new SphereMesh { Radius = 0.12f, Height = 0.24f },
            Position = new Vector3(0, 1.15f, 0),
            MaterialOverride = new StandardMaterial3D
            {
                AlbedoColor = new Color(1f, 0.85f, 0.35f),
                EmissionEnabled = true,
                Emission = new Color(1f, 0.75f, 0.2f),
            },
        };
        AddChild(_marker);

        var label = new Label3D
        {
            Text = Prompt,
            FontSize = 48,
            PixelSize = 0.006f,
            Billboard = BaseMaterial3D.BillboardModeEnum.Enabled,
            Modulate = new Color(1f, 0.9f, 0.55f),
            OutlineSize = 8,
            OutlineModulate = new Color(0f, 0f, 0f, 0.8f),
            Position = new Vector3(0, 1.6f, 0),
        };
        AddChild(label);
    }

    public override void _Process(double delta)
    {
        if (_marker is not null) _marker.RotateY((float)delta * 2f);
    }
}

using Godot;
using Lanternfall.Core;

/// <summary>Isometric exploration token for a retinue member or NPC.</summary>
public partial class ExplorationToken2D : Node2D
{
    IsoRoomActor _actor = new();
    bool _hovered;

    public string ActorId => _actor.Id;
    public int TileX => _actor.X;
    public int TileY => _actor.Y;

    public void Bind(IsoRoomActor actor)
    {
        _actor = actor;
        var centre = IsoMath.TileToScreen(actor.X, actor.Y);
        Position = new Vector2(centre.X, centre.Y);
        QueueRedraw();
    }

    public void SetHovered(bool hovered)
    {
        if (_hovered == hovered) return;
        _hovered = hovered;
        QueueRedraw();
    }

    public override void _Draw()
    {
        var npc = _actor.Kind == "npc";
        var body = npc ? new Color("6a5430") : new Color("3f6b45");
        var trim = _hovered ? new Color("f0d878") : npc ? new Color("d4a017") : new Color("e8dcc8");
        var silhouette = new[] { new Vector2(0, -16), new Vector2(9, -4), new Vector2(7, 12), new Vector2(-7, 12), new Vector2(-9, -4) };
        if (_hovered)
            DrawArc(Vector2.Zero, 20f, 0f, Mathf.Tau, 28, new Color("d4a017"), 2.2f);
        DrawColoredPolygon(silhouette, body);
        DrawPolyline([.. silhouette, silhouette[0]], trim, _hovered ? 2.2f : 1.4f);
        var font = ThemeDB.FallbackFont;
        var tag = string.IsNullOrEmpty(_actor.Callsign) ? _actor.Name : _actor.Callsign;
        DrawFitted(font, tag, -24f, 10, new Color("e8dcc8"));
        DrawFitted(font, _actor.Name, 30f, 9, _hovered ? new Color("e8dcc8") : new Color("a89880"));
    }

    void DrawFitted(Font font, string text, float baseline, int size, Color color)
    {
        if (string.IsNullOrEmpty(text)) return;
        var width = Mathf.Max(24f, font.GetStringSize(text, HorizontalAlignment.Left, -1, size).X + 4f);
        DrawString(font, new Vector2(-width * 0.5f, baseline), text, HorizontalAlignment.Center, width, size, color);
    }
}

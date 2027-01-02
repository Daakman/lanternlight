using Godot;
using VesperInquest.Core;

/// <summary>Isometric exploration token for a retinue member or NPC.
/// Feet sit on a tile-footing diamond so the occupied tile is obvious.</summary>
public partial class ExplorationToken2D : Node2D
{
    IsoRoomActor _actor = new();
    bool _hovered;
    bool _selected;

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

    public void SetScreenPosition(Vector2 screen) => Position = screen;

    public void SetHovered(bool hovered)
    {
        if (_hovered == hovered) return;
        _hovered = hovered;
        QueueRedraw();
    }

    public void SetSelected(bool selected)
    {
        if (_selected == selected) return;
        _selected = selected;
        QueueRedraw();
    }

    public override void _Draw()
    {
        var npc = _actor.Kind == "npc";
        var bodyHex = npc ? IsoRoomCatalog.NpcBodyColor(_actor.Id, _actor.Name) : IsoRoomCatalog.RetinueBodyColorHex;
        var body = new Color(bodyHex);
        var trim = _hovered || _selected ? new Color("f0d878")
            : npc ? new Color(IsoRoomCatalog.NpcTrimColor(bodyHex)) : new Color("e8dcc8");
        var footing = new[]
        {
            new Vector2(0, -10),
            new Vector2(18, 0),
            new Vector2(0, 10),
            new Vector2(-18, 0),
        };
        DrawColoredPolygon(footing, new Color("1a161288"));
        DrawPolyline([.. footing, footing[0]], _selected ? new Color("f0d878") : new Color("d4a017aa"), 1.4f);
        DrawCircle(new Vector2(0, 2), 7f, new Color("0d0b09aa"));

        var silhouette = new[] { new Vector2(0, -28), new Vector2(9, -16), new Vector2(7, 0), new Vector2(-7, 0), new Vector2(-9, -16) };
        if (_hovered)
            DrawArc(new Vector2(0, -12), 20f, 0f, Mathf.Tau, 28, new Color("d4a017"), 2.2f);
        DrawColoredPolygon(silhouette, body);
        DrawPolyline([.. silhouette, silhouette[0]], trim, _hovered ? 2.2f : 1.4f);
        var font = ThemeDB.FallbackFont;
        var tag = string.IsNullOrEmpty(_actor.Callsign) ? _actor.Name : _actor.Callsign;
        DrawFitted(font, tag, -34f, 10, new Color("e8dcc8"));
        DrawFitted(font, _actor.Name, 22f, 9, _hovered ? new Color("e8dcc8") : new Color("a89880"));
    }

    void DrawFitted(Font font, string text, float baseline, int size, Color color)
    {
        if (string.IsNullOrEmpty(text)) return;
        var width = Mathf.Max(24f, font.GetStringSize(text, HorizontalAlignment.Left, -1, size).X + 4f);
        DrawString(font, new Vector2(-width * 0.5f, baseline), text, HorizontalAlignment.Center, width, size, color);
    }
}

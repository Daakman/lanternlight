using Godot;
using Lanternfall.Core;

/// <summary>Isometric exploration token for a retinue member or NPC.</summary>
public partial class ExplorationToken2D : Node2D
{
    IsoRoomActor _actor = new();

    public void Bind(IsoRoomActor actor)
    {
        _actor = actor;
        var centre = IsoMath.TileToScreen(actor.X, actor.Y);
        Position = new Vector2(centre.X, centre.Y);
        QueueRedraw();
    }

    public override void _Draw()
    {
        var npc = _actor.Kind == "npc";
        var body = npc ? new Color("6a5430") : new Color("3f6b45");
        var trim = npc ? new Color("d4a017") : new Color("e8dcc8");
        var silhouette = new[] { new Vector2(0, -16), new Vector2(9, -4), new Vector2(7, 12), new Vector2(-7, 12), new Vector2(-9, -4) };
        DrawColoredPolygon(silhouette, body);
        DrawPolyline([.. silhouette, silhouette[0]], trim, 1.4f);
        var font = ThemeDB.FallbackFont;
        var tag = string.IsNullOrEmpty(_actor.Callsign) ? _actor.Name : _actor.Callsign;
        DrawString(font, new Vector2(-28, -20), tag, HorizontalAlignment.Center, 56, 10, new Color("e8dcc8"));
        DrawString(font, new Vector2(-32, 22), Short(_actor.Name), HorizontalAlignment.Center, 64, 9, new Color("a89880"));
    }

    static string Short(string name) => name.Length <= 16 ? name : name[..14] + "…";
}

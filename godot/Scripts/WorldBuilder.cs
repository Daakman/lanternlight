using Godot;
using System;
using System.Collections.Generic;

/// <summary>
/// Builds the Phase 3a world procedurally (no editor scenes, no art
/// assets): five enclosed 12x12 zones on one ground plane -- safehouse
/// (intro + wardrobe), Dock 9, archive, viaduct, chapel. Zones are
/// separated by walls; travel happens through gate hotspots, which fire
/// the engine's travel choices (so the clock charges exactly as before)
/// and Main teleports the player. The look is top-down with a hint of
/// isometric depth: diamond-tile zone floors and props drawn with a
/// slanted top face. World units from the 3D version are kept and
/// scaled by Px pixels per unit.
/// </summary>
public static partial class WorldBuilder
{
    private const float Px = 16f; // pixels per world unit
    private static readonly List<Hotspot> Hotspots = [];

    private static Vector2 P(float x, float z) => new(x * Px, z * Px);

    public static List<Hotspot> Build(Node2D parent)
    {
        Hotspots.Clear();
        RenderingServer.SetDefaultClearColor(new Color(0.08f, 0.1f, 0.13f));
        BuildGround(parent);

        Safehouse(parent);
        Docks(parent);
        Archive(parent);
        Informant(parent);
        Chapel(parent);

        return Hotspots;
    }

    // -- palette -------------------------------------------------------
    private static readonly Color Stone = new(0.32f, 0.32f, 0.34f);
    private static readonly Color StoneDark = new(0.22f, 0.22f, 0.24f);
    private static readonly Color Wood = new(0.45f, 0.32f, 0.18f);
    private static readonly Color WoodDark = new(0.32f, 0.22f, 0.12f);
    private static readonly Color Rust = new(0.5f, 0.28f, 0.15f);
    private static readonly Color Brass = new(0.75f, 0.6f, 0.3f);
    private static readonly Color Teal = new(0.25f, 0.5f, 0.5f);
    private static readonly Color Parchment = new(0.8f, 0.74f, 0.58f);
    private static readonly Color ChapelWhite = new(0.78f, 0.76f, 0.7f);
    private static readonly Color ViaductGrey = new(0.4f, 0.42f, 0.44f);
    private static readonly Color LanternateRed = new(0.55f, 0.15f, 0.12f);
    private static readonly Color Skin = new(0.85f, 0.7f, 0.55f);

    // -- ground ---------------------------------------------------------
    private static void BuildGround(Node2D parent)
    {
        var ground = new Polygon2D
        {
            Polygon = new[]
            {
                new Vector2(-115f * Px / 2, -34f * Px / 2), new Vector2(115f * Px / 2, -34f * Px / 2),
                new Vector2(115f * Px / 2, 34f * Px / 2), new Vector2(-115f * Px / 2, 34f * Px / 2),
            },
            Color = StoneDark.Darkened(0.25f),
        };
        parent.AddChild(ground);
    }

    // -- zones ----------------------------------------------------------
    private static void Zone(Node2D parent, float originX, string name, Color floorColor)
    {
        var floor = new IsoFloor { Area = new Rect2(P(originX, 0) - new Vector2(6f * Px, 6f * Px), new Vector2(12f * Px, 12f * Px)), Base = floorColor };
        parent.AddChild(floor);
        // Perimeter walls (12x12 room, wall thickness 0.4, height 3).
        Box(parent, originX, 1.5f, -6.2f, 12.8f, 3f, 0.4f, Stone);
        Box(parent, originX, 1.5f, 6.2f, 12.8f, 3f, 0.4f, Stone);
        Box(parent, originX - 6.2f, 1.5f, 0, 0.4f, 3f, 12.4f, Stone);
        Box(parent, originX + 6.2f, 1.5f, 0, 0.4f, 3f, 12.4f, Stone);
        Sign(parent, name, P(originX, -5.4f));
    }

    private static void Gate(Node2D parent, float originX, float localX, float localZ, string choiceId, string prompt)
    {
        // Door frame on the wall: two posts + lintel, then the hotspot.
        var pos = P(originX + localX, localZ);
        var alongZ = Math.Abs(localZ) > Math.Abs(localX);
        var postSize = alongZ ? new Vector2(0.55f * Px, 0.5f * Px) : new Vector2(0.5f * Px, 0.55f * Px);
        var offset = alongZ ? new Vector2(0.8f * Px, 0) : new Vector2(0, 0.8f * Px);
        Prop(parent, pos - offset, postSize, 1.6f, Brass);
        Prop(parent, pos + offset, postSize, 1.6f, Brass);
        var lintelSize = alongZ ? new Vector2(2.2f * Px, 0.5f * Px) : new Vector2(0.5f * Px, 2.2f * Px);
        Prop(parent, pos + new Vector2(0, -1.6f * Px * 0.55f - 2f), lintelSize, 0.3f, Brass);
        Hotspot(parent, pos, choiceId: choiceId, prompt: prompt);
    }

    // -- helpers --------------------------------------------------------
    /// <summary>Draw a box-like prop: front face, shaded side face, and a
    /// slanted top face offset upward to fake height in the top-down view.</summary>
    private static void Prop(Node2D parent, Vector2 pos, Vector2 size, float heightUnits, Color color, bool emissive = false)
    {
        var height = heightUnits * Px * 0.55f;
        var top = color;
        if (emissive) top = color.Lightened(0.35f);
        var x0 = pos.X - size.X / 2; var x1 = pos.X + size.X / 2;
        var y0 = pos.Y - size.Y / 2; var y1 = pos.Y + size.Y / 2;
        var front = new Polygon2D
        {
            Polygon = new[] { new Vector2(x0, y0), new Vector2(x1, y0), new Vector2(x1, y1), new Vector2(x0, y1) },
            Color = color.Darkened(0.3f),
        };
        var side = new Polygon2D
        {
            Polygon = new[] { new Vector2(x1, y0), new Vector2(x1 + 6f, y0), new Vector2(x1 + 6f, y0 - height), new Vector2(x1, y0 - height) },
            Color = color.Darkened(0.12f),
        };
        var topFace = new Polygon2D
        {
            Polygon = new[] { new Vector2(x0, y0 - height), new Vector2(x1, y0 - height), new Vector2(x1 + 6f, y0), new Vector2(x0 + 6f, y0) },
            Color = top,
        };
        parent.AddChild(front);
        parent.AddChild(side);
        parent.AddChild(topFace);
    }

    private static void Box(Node2D parent, float x, float y, float z, float sx, float sy, float sz, Color color, bool collide = true, bool emissive = false)
        => Prop(parent, P(x, z), new Vector2(sx * Px, sz * Px), sy, color, emissive);

    private static void Cylinder(Node2D parent, float x, float y, float z, float radius, float height, Color color)
        => parent.AddChild(new CylinderProp { Position = P(x, z), Radius = radius * Px, Height = height * Px * 0.55f, Color = color });

    private static void Figure(Node2D parent, float x, float z, string name, Color cloth)
        => parent.AddChild(new FigureNode { Position = P(x, z), DisplayName = name, Cloth = cloth });

    private static void Sign(Node2D parent, string text, Vector2 pos)
    {
        var label = new Label
        {
            Text = text,
            HorizontalAlignment = HorizontalAlignment.Center,
            // Label top lands at y ~ -108, on the north wall face and
            // inside the zoom-3.0 visible band (y -120..120 at 1280x720);
            // the old -78 offset put it at y ~ -172, off the top of the
            // screen entirely.
            Position = pos + new Vector2(-160, -22),
            CustomMinimumSize = new Vector2(320, 0),
            MouseFilter = Control.MouseFilterEnum.Ignore,
        };
        label.AddThemeColorOverride("font_color", new Color(0.95f, 0.9f, 0.7f));
        label.AddThemeColorOverride("font_outline_color", new Color(0f, 0f, 0f, 0.85f));
        label.AddThemeConstantOverride("outline_size", 6);
        label.AddThemeFontSizeOverride("font_size", 26);
        parent.AddChild(label);
    }

    private static void Hotspot(Node2D parent, Vector2 pos, string? choiceId = null, string? sceneId = null, string prompt = "E — Interact")
    {
        var h = new Hotspot { Position = pos, ChoiceId = choiceId, SceneId = sceneId, Prompt = prompt };
        parent.AddChild(h);
        Hotspots.Add(h);
    }

    // -- the five zones --------------------------------------------------
    private static void Safehouse(Node2D parent)
    {
        Zone(parent, 0, "THE SAFEHOUSE", WoodDark);

        // Ostrane's desk (intro) and the front door.
        Box(parent, -2, 0.5f, -1, 2.2f, 1f, 1f, Wood);
        Figure(parent, -2, -2.4f, "Magister Ostrane", LanternateRed);
        Hotspot(parent, P(-2, -1.2f), sceneId: "intro", prompt: "E — Talk to Ostrane");
        Box(parent, 3.4f, 1.4f, -0.3f, 0.4f, 2.8f, 0.4f, Brass);
        Box(parent, 3.4f, 1.4f, 0.3f, 0.4f, 2.8f, 0.4f, Brass);
        Box(parent, 3.4f, 2.9f, 0, 0.4f, 0.3f, 1f, Brass);
        Hotspot(parent, P(3.1f, 0), choiceId: "accept_assignment", prompt: "E — Take the ink-slate and go out");

        // Wardrobe (and the outfits inside it).
        Box(parent, -3.6f, 1.2f, -3.8f, 1.4f, 2.4f, 0.8f, WoodDark);
        Hotspot(parent, P(-3.6f, -2.9f), choiceId: "open_wardrobe", prompt: "E — Open the wardrobe");
        // Outfit hotspots are spread in an arc in front of the wardrobe
        // (only one group is live at a time: open_wardrobe in the
        // safehouse scene, the outfits in the wardrobe scene).
        Hotspot(parent, P(-4.7f, -2.6f), choiceId: "wear_dockhand", prompt: "E — Put on the dockhand's clothes");
        Hotspot(parent, P(-3.6f, -2.6f), choiceId: "wear_uniform", prompt: "E — Put on the Lanternate dress");
        Hotspot(parent, P(-2.5f, -2.6f), choiceId: "wear_armour", prompt: "E — Put on the combat armour");
        Hotspot(parent, P(-4.1f, -1.9f), choiceId: "wear_pilgrim", prompt: "E — Put on the pilgrim's robes");
        Hotspot(parent, P(-3.1f, -1.9f), choiceId: "close_wardrobe", prompt: "E — Close the wardrobe and leave");

        // Notebook desk, retinue board, confrontation map table.
        Box(parent, 2, 0.5f, -2, 1.6f, 1f, 0.9f, Wood);
        Hotspot(parent, P(2, -1.2f), choiceId: "notebook", prompt: "E — Read your notebook");
        Box(parent, 0, 1.3f, -4.8f, 2f, 1.4f, 0.2f, Parchment);
        Hotspot(parent, P(0, -3.9f), choiceId: "switch_acolyte", prompt: "E — Retinue roster");
        Box(parent, 2, 0.5f, 2, 1.8f, 1f, 1.2f, Wood);
        Hotspot(parent, P(2, 1.2f), choiceId: "confront", prompt: "E — Move on the store-room now");

        Gate(parent, 0, -5.6f, 0, "to_docks", "E — To Dock 9");
        Gate(parent, 0, 5.6f, 0, "to_archive", "E — To the archive");
        Gate(parent, 0, 0, 5.6f, "to_informant", "E — Under the viaduct");
        Gate(parent, 0, 0, -5.6f, "to_chapel", "E — To the chapel");
    }

    private static void Docks(Node2D parent)
    {
        var x = -20f;
        Zone(parent, x, "DOCK 9", Rust);

        Figure(parent, x - 2, -1, "Dock foreman", new Color(0.45f, 0.35f, 0.2f));
        Hotspot(parent, P(x - 2, 0.2f), sceneId: "docks", prompt: "E — The foreman");
        Figure(parent, x + 2, -1.5f, "Dock workers", new Color(0.4f, 0.42f, 0.38f));
        Hotspot(parent, P(x + 2, -0.4f), sceneId: "docks", prompt: "E — The workers");
        // Crates.
        Box(parent, x - 3.4f, 0.5f, -3, 1.4f, 1f, 1.4f, Wood);
        Box(parent, x - 3.4f, 1.4f, -3, 1.2f, 0.8f, 1.2f, WoodDark);
        Box(parent, x - 4.6f, 0.5f, -2.2f, 1.2f, 1f, 1.2f, Rust);
        Cylinder(parent, x + 4.2f, 0.6f, -3.5f, 0.5f, 1.2f, Teal);
        Hotspot(parent, P(x - 3.4f, -1.9f), choiceId: "search_crates", prompt: "E — Search the crates");
        Hotspot(parent, P(x, 1.8f), sceneId: "crew_confrontation", prompt: "E — The crew confronts you");
        Hotspot(parent, P(x + 3.4f, 3), choiceId: "prepare_first", prompt: "E — Go back and change first");

        Gate(parent, x, 5.6f, 0, "back", "E — Back to the safehouse");
        Gate(parent, x, -5.6f, 0, "to_archive", "E — To the archive");
        Gate(parent, x, 0, 5.6f, "to_informant", "E — Under the viaduct");
        Gate(parent, x, 0, -5.6f, "to_chapel", "E — To the chapel");
    }

    private static void Archive(Node2D parent)
    {
        var x = 20f;
        Zone(parent, x, "THE ARCHIVE", Teal);

        Box(parent, x - 2, 0.7f, -1.5f, 1.8f, 1.4f, 1f, Stone);
        Box(parent, x - 2, 1.7f, -1.5f, 1.4f, 0.5f, 0.9f, new Color(0.3f, 0.7f, 0.8f), emissive: true);
        Hotspot(parent, P(x - 2, -0.4f), sceneId: "archive", prompt: "E — The machine ledger");
        Box(parent, x + 2, 0.06f, -2, 0.9f, 0.12f, 0.9f, new Color(0.9f, 0.9f, 0.85f), emissive: true);
        Hotspot(parent, P(x + 2, -1.2f), choiceId: "read_mark", prompt: "E — Study the chalk mark");
        Box(parent, x + 4, 0.5f, 2.5f, 1.2f, 1f, 1.2f, Parchment);

        Gate(parent, x, 5.6f, 0, "back", "E — Back to the safehouse");
        Gate(parent, x, -5.6f, 0, "to_docks", "E — To Dock 9");
        Gate(parent, x, 0, 5.6f, "to_informant", "E — Under the viaduct");
        Gate(parent, x, 0, -5.6f, "to_chapel", "E — To the chapel");
    }

    private static void Informant(Node2D parent)
    {
        var x = 40f;
        Zone(parent, x, "UNDER THE VIADUCT", ViaductGrey);

        Box(parent, x, 0.25f, -4.6f, 10f, 0.5f, 2.4f, ViaductGrey);
        for (var i = -2; i <= 2; i++)
            Box(parent, x + i * 2.4f, 1.3f, -4.6f, 0.15f, 1.2f, 0.15f, StoneDark);
        Figure(parent, x, -2, "The informant", new Color(0.6f, 0.2f, 0.25f));
        Hotspot(parent, P(x, -0.9f), sceneId: "informant", prompt: "E — The informant");
        Cylinder(parent, x - 4, 0.6f, 3, 0.45f, 1.2f, Rust);

        Gate(parent, x, -5.6f, 0, "back", "E — Back to the safehouse");
        Gate(parent, x, 5.6f, 0, "to_archive", "E — To the archive");
        Gate(parent, x, 0, -5.6f, "to_docks", "E — To Dock 9");
        Gate(parent, x, 0, 5.6f, "to_chapel", "E — To the chapel");
    }

    private static void Chapel(Node2D parent)
    {
        var x = -40f;
        Zone(parent, x, "THE CHAPEL", ChapelWhite);

        // Store-room door on the north wall, porch steps, exterior mark.
        Box(parent, x, 1.5f, -5.5f, 2.4f, 3f, 0.5f, WoodDark);
        Box(parent, x + 2, 0.15f, -3.4f, 2.4f, 0.3f, 1.2f, Stone);
        Box(parent, x + 2, 0.45f, -3.4f, 1.8f, 0.3f, 0.9f, Stone);
        Box(parent, x - 2, 0.06f, -2, 0.9f, 0.12f, 0.9f, new Color(0.9f, 0.9f, 0.85f), emissive: true);
        Hotspot(parent, P(x, -4.4f), sceneId: "chapel_approach", prompt: "E — The store-room");
        Hotspot(parent, P(x, -4.4f), sceneId: "chapel", prompt: "E — The store-room door");
        Hotspot(parent, P(x + 2, -2.2f), choiceId: "search_porch", prompt: "E — Search the chapel porch");
        Hotspot(parent, P(x - 2, -1.2f), choiceId: "study_exterior_mark", prompt: "E — Study the chalk mark");
        Figure(parent, x - 1, -3.6f, "Sister Corva", new Color(0.75f, 0.72f, 0.65f));
        Hotspot(parent, P(x - 1, -2.5f), sceneId: "aftermath", prompt: "E — Sister Corva");
        Cylinder(parent, x + 4.2f, 0.9f, -4.2f, 0.3f, 1.8f, Brass);

        Gate(parent, x, 5.6f, 0, "back", "E — Back to the safehouse");
        Gate(parent, x, 0, -5.6f, "confront_from_chapel", "E — Move on the store-room now");
    }

    // -- drawn pieces ----------------------------------------------------
    /// <summary>Diamond-tile zone floor, drawn as a checkerboard of
    /// isometric diamonds over the zone footprint.</summary>
    private sealed partial class IsoFloor : Node2D
    {
        public Rect2 Area;
        public Color Base;

        public override void _Draw()
        {
            DrawRect(Area, Base.Darkened(0.45f));
            var tw = 16f; var th = 8f;
            var row = 0;
            for (var cy = Area.Position.Y + th / 2; cy < Area.End.Y; cy += th, row++)
            {
                var offset = row % 2 == 0 ? 0f : tw / 2;
                for (var cx = Area.Position.X + tw / 2 + offset; cx < Area.End.X; cx += tw)
                {
                    var shade = (row + (int)((cx - Area.Position.X) / tw)) % 2 == 0
                        ? Base.Lightened(0.08f) : Base.Darkened(0.08f);
                    DrawColoredPolygon(new[]
                    {
                        new Vector2(cx, cy - th / 2), new Vector2(cx + tw / 2, cy),
                        new Vector2(cx, cy + th / 2), new Vector2(cx - tw / 2, cy),
                    }, shade);
                }
            }
        }
    }

    private sealed partial class CylinderProp : Node2D
    {
        public float Radius = 8f;
        public float Height = 10f;
        public Color Color;

        public override void _Draw()
        {
            DrawRect(new Rect2(-Radius, -Height, Radius * 2, Height), Color.Darkened(0.25f));
            var top = new List<Vector2>();
            for (var i = 0; i < 16; i++)
            {
                var a = i / 16f * MathF.PI * 2f;
                top.Add(new Vector2(MathF.Cos(a) * Radius, -Height + MathF.Sin(a) * Radius * 0.5f));
            }
            DrawColoredPolygon(top.ToArray(), Color);
        }
    }

    private sealed partial class FigureNode : Node2D
    {
        public string DisplayName = "";
        public Color Cloth;

        public override void _Ready()
        {
            var label = new Label
            {
                Text = DisplayName,
                HorizontalAlignment = HorizontalAlignment.Center,
                Position = new Vector2(-60, -52),
                CustomMinimumSize = new Vector2(120, 0),
                MouseFilter = Control.MouseFilterEnum.Ignore,
            };
            label.AddThemeColorOverride("font_color", new Color(1f, 1f, 1f));
            label.AddThemeColorOverride("font_outline_color", new Color(0f, 0f, 0f, 0.85f));
            label.AddThemeConstantOverride("outline_size", 6);
            AddChild(label);
        }

        public override void _Draw()
        {
            var pts = new List<Vector2>();
            for (var i = 0; i < 16; i++)
            {
                var a = i / 16f * MathF.PI * 2f;
                pts.Add(new Vector2(MathF.Cos(a) * 9f, 6f + MathF.Sin(a) * 4f));
            }
            DrawColoredPolygon(pts.ToArray(), new Color(0, 0, 0, 0.3f));
            DrawRect(new Rect2(-7, -16, 14, 22), Cloth);
            DrawCircle(new Vector2(0, -22), 6f, Skin);
        }
    }
}

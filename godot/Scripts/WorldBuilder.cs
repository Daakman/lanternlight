using Godot;
using System.Collections.Generic;
using Environment = Godot.Environment;

/// <summary>
/// Builds the Phase 3a world procedurally (no editor scenes, no art
/// assets): five enclosed 12x12 zones on one ground plane — safehouse
/// (intro + wardrobe), Dock 9, archive, viaduct, chapel. Zones are
/// separated by walls; travel happens through gate hotspots, which fire
/// the engine's travel choices (so the clock charges exactly as before)
/// and Main teleports the player. Placeholder geometry only: boxes,
/// cylinders, capsule NPC figures with name labels.
/// </summary>
public static class WorldBuilder
{
    private static readonly List<Hotspot> Hotspots = [];

    public static List<Hotspot> Build(Node3D parent)
    {
        Hotspots.Clear();
        BuildLighting(parent);
        BuildGround(parent);

        Safehouse(parent);
        Docks(parent);
        Archive(parent);
        Informant(parent);
        Chapel(parent);

        // Distant set dressing between zones (visual only).
        Box(parent, new Vector3(-10, 0.5f, 6), new Vector3(1.2f, 1f, 1.2f), Stone, collide: false);
        Box(parent, new Vector3(10, 0.75f, -6), new Vector3(1.5f, 1.5f, 1.5f), Stone, collide: false);
        Box(parent, new Vector3(30, 0.4f, 7), new Vector3(0.8f, 0.8f, 0.8f), Rust, collide: false);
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

    // -- lighting / ground ---------------------------------------------
    private static void BuildLighting(Node3D parent)
    {
        var sun = new DirectionalLight3D
        {
            Rotation = new Vector3(-0.9f, -0.5f, 0),
            LightColor = new Color(1f, 0.9f, 0.75f),
            LightEnergy = 1.15f,
            ShadowEnabled = true,
        };
        parent.AddChild(sun);

        var worldEnv = new WorldEnvironment
        {
            Environment = new Environment
            {
                BackgroundMode = Environment.BGMode.Color,
                BackgroundColor = new Color(0.08f, 0.1f, 0.13f),
                AmbientLightSource = Environment.AmbientSource.Color,
                AmbientLightColor = new Color(0.5f, 0.58f, 0.66f),
                AmbientLightEnergy = 0.7f,
                FogEnabled = true,
                FogLightColor = new Color(0.1f, 0.12f, 0.16f),
                FogDensity = 0.012f,
            },
        };
        parent.AddChild(worldEnv);
    }

    private static void BuildGround(Node3D parent)
    {
        Box(parent, new Vector3(0, -0.5f, 0), new Vector3(115, 1f, 34), StoneDark);
    }

    // -- zones ----------------------------------------------------------
    private static void Zone(Node3D parent, float originX, string name, Color floorColor)
    {
        var floor = new MeshInstance3D
        {
            Mesh = new BoxMesh { Size = new Vector3(12, 0.2f, 12) },
            Position = new Vector3(originX, -0.1f, 0),
            MaterialOverride = new StandardMaterial3D { AlbedoColor = floorColor },
        };
        parent.AddChild(floor);
        // Perimeter walls (12x12 room, wall thickness 0.4, height 3).
        Box(parent, new Vector3(originX, 1.5f, -6.2f), new Vector3(12.8f, 3f, 0.4f), Stone);
        Box(parent, new Vector3(originX, 1.5f, 6.2f), new Vector3(12.8f, 3f, 0.4f), Stone);
        Box(parent, new Vector3(originX - 6.2f, 1.5f, 0), new Vector3(0.4f, 3f, 12.4f), Stone);
        Box(parent, new Vector3(originX + 6.2f, 1.5f, 0), new Vector3(0.4f, 3f, 12.4f), Stone);
        Sign(parent, name, new Vector3(originX, 3.4f, -5.9f), 128);
    }

    private static void Gate(Node3D parent, float originX, Vector3 localPos, string choiceId, string prompt)
    {
        // Door frame on the wall: two posts + lintel, then the hotspot.
        var pos = new Vector3(originX + localPos.X, 0, localPos.Z);
        var alongZ = Math.Abs(localPos.Z) > Math.Abs(localPos.X);
        var side = alongZ ? new Vector3(0.55f, 1.6f, 0.5f) : new Vector3(0.5f, 1.6f, 0.55f);
        var offset = alongZ ? new Vector3(0.8f, 0, 0) : new Vector3(0, 0, 0.8f);
        Box(parent, pos + new Vector3(0, 1.6f, 0) - offset, side, Brass, collide: false);
        Box(parent, pos + new Vector3(0, 1.6f, 0) + offset, side, Brass, collide: false);
        Box(parent, pos + new Vector3(0, 2.1f, 0), alongZ ? new Vector3(2.2f, 0.3f, 0.5f) : new Vector3(0.5f, 0.3f, 2.2f), Brass, collide: false);
        Hotspot(parent, pos, choiceId: choiceId, prompt: prompt);
    }

    // -- helpers --------------------------------------------------------
    private static void Box(Node3D parent, Vector3 pos, Vector3 size, Color color, bool collide = true, bool emissive = false)
    {
        var mat = new StandardMaterial3D { AlbedoColor = color };
        if (emissive) { mat.EmissionEnabled = true; mat.Emission = color; }
        var mesh = new MeshInstance3D { Mesh = new BoxMesh { Size = size }, Position = pos, MaterialOverride = mat };
        parent.AddChild(mesh);
        if (collide)
        {
            var body = new StaticBody3D { Position = pos };
            body.AddChild(new CollisionShape3D { Shape = new BoxShape3D { Size = size } });
            parent.AddChild(body);
        }
    }

    private static void Cylinder(Node3D parent, Vector3 pos, float radius, float height, Color color, bool collide = true)
    {
        var mesh = new MeshInstance3D
        {
            Mesh = new CylinderMesh { TopRadius = radius, BottomRadius = radius, Height = height },
            Position = pos,
            MaterialOverride = new StandardMaterial3D { AlbedoColor = color },
        };
        parent.AddChild(mesh);
        if (collide)
        {
            var body = new StaticBody3D { Position = pos };
            body.AddChild(new CollisionShape3D { Shape = new CylinderShape3D { Radius = radius, Height = height } });
            parent.AddChild(body);
        }
    }

    private static void Figure(Node3D parent, Vector3 pos, string name, Color cloth)
    {
        var figure = new Node3D { Position = pos };
        parent.AddChild(figure);
        figure.AddChild(new MeshInstance3D
        {
            Mesh = new CapsuleMesh { Radius = 0.35f, Height = 1.35f },
            Position = new Vector3(0, 0.8f, 0),
            MaterialOverride = new StandardMaterial3D { AlbedoColor = cloth },
        });
        figure.AddChild(new MeshInstance3D
        {
            Mesh = new SphereMesh { Radius = 0.24f, Height = 0.48f },
            Position = new Vector3(0, 1.58f, 0),
            MaterialOverride = new StandardMaterial3D { AlbedoColor = Skin },
        });
        figure.AddChild(new Label3D
        {
            Text = name,
            FontSize = 48,
            PixelSize = 0.006f,
            Billboard = BaseMaterial3D.BillboardModeEnum.Enabled,
            Modulate = new Color(1f, 1f, 1f),
            OutlineSize = 8,
            OutlineModulate = new Color(0f, 0f, 0f, 0.8f),
            Position = new Vector3(0, 2.1f, 0),
        });
    }

    private static void Sign(Node3D parent, string text, Vector3 pos, int fontSize)
    {
        parent.AddChild(new Label3D
        {
            Text = text,
            FontSize = fontSize,
            PixelSize = 0.008f,
            Modulate = new Color(0.95f, 0.9f, 0.7f),
            OutlineSize = 10,
            OutlineModulate = new Color(0f, 0f, 0f, 0.85f),
            Position = pos,
        });
    }

    private static void Hotspot(Node3D parent, Vector3 pos, string? choiceId = null, string? sceneId = null, string prompt = "E — Interact")
    {
        var h = new Hotspot { Position = pos, ChoiceId = choiceId, SceneId = sceneId, Prompt = prompt };
        parent.AddChild(h);
        Hotspots.Add(h);
    }

    // -- the five zones --------------------------------------------------
    private static void Safehouse(Node3D parent)
    {
        Zone(parent, 0, "THE SAFEHOUSE", WoodDark);

        // Ostrane's desk (intro) and the front door.
        Box(parent, new Vector3(-2, 0.5f, -1), new Vector3(2.2f, 1f, 1f), Wood);
        Figure(parent, new Vector3(-2, 0, -2.4f), "Magister Ostrane", LanternateRed);
        Hotspot(parent, new Vector3(-2, 0, -1.2f), sceneId: "intro", prompt: "E — Talk to Ostrane");
        Box(parent, new Vector3(3.4f, 1.4f, -0.3f), new Vector3(0.4f, 2.8f, 0.4f), Brass, collide: false);
        Box(parent, new Vector3(3.4f, 1.4f, 0.3f), new Vector3(0.4f, 2.8f, 0.4f), Brass, collide: false);
        Box(parent, new Vector3(3.4f, 2.9f, 0), new Vector3(0.4f, 0.3f, 1f), Brass, collide: false);
        Hotspot(parent, new Vector3(3.1f, 0, 0), choiceId: "accept_assignment", prompt: "E — Take the dataslate and go out");

        // Wardrobe (and the outfits inside it).
        Box(parent, new Vector3(-3.6f, 1.2f, -3.8f), new Vector3(1.4f, 2.4f, 0.8f), WoodDark);
        Hotspot(parent, new Vector3(-3.6f, 0, -2.9f), choiceId: "open_wardrobe", prompt: "E — Open the wardrobe");
        Hotspot(parent, new Vector3(-4.3f, 0, -2.9f), choiceId: "wear_dockhand", prompt: "E — Put on the dockhand's clothes");
        Hotspot(parent, new Vector3(-3.6f, 0, -2.9f), choiceId: "wear_uniform", prompt: "E — Put on the Lanternate dress");
        Hotspot(parent, new Vector3(-2.9f, 0, -2.9f), choiceId: "wear_armour", prompt: "E — Put on the combat armour");
        Hotspot(parent, new Vector3(-3.6f, 0, -2.2f), choiceId: "wear_pilgrim", prompt: "E — Put on the pilgrim's robes");
        Hotspot(parent, new Vector3(3.1f, 0, 0), choiceId: "close_wardrobe", prompt: "E — Close the wardrobe and leave");

        // Notebook desk, retinue board, confrontation map table.
        Box(parent, new Vector3(2, 0.5f, -2), new Vector3(1.6f, 1f, 0.9f), Wood);
        Hotspot(parent, new Vector3(2, 0, -1.2f), choiceId: "notebook", prompt: "E — Read your notebook");
        Box(parent, new Vector3(0, 1.3f, -4.8f), new Vector3(2f, 1.4f, 0.2f), Parchment);
        Hotspot(parent, new Vector3(0, 0, -3.9f), choiceId: "switch_acolyte", prompt: "E — Retinue roster");
        Box(parent, new Vector3(2, 0.5f, 2), new Vector3(1.8f, 1f, 1.2f), Wood);
        Hotspot(parent, new Vector3(2, 0, 1.2f), choiceId: "confront", prompt: "E — Move on the store-room now");

        Gate(parent, 0, new Vector3(-5.6f, 0, 0), "to_docks", "E — To Dock 9");
        Gate(parent, 0, new Vector3(5.6f, 0, 0), "to_archive", "E — To the archive");
        Gate(parent, 0, new Vector3(0, 0, 5.6f), "to_informant", "E — Under the viaduct");
        Gate(parent, 0, new Vector3(0, 0, -5.6f), "to_chapel", "E — To the chapel");
    }

    private static void Docks(Node3D parent)
    {
        var x = -20f;
        Zone(parent, x, "DOCK 9", Rust);

        Figure(parent, new Vector3(x - 2, 0, -1), "Dock foreman", new Color(0.45f, 0.35f, 0.2f));
        Hotspot(parent, new Vector3(x - 2, 0, 0.2f), sceneId: "docks", prompt: "E — The foreman");
        Figure(parent, new Vector3(x + 2, 0, -1.5f), "Dock workers", new Color(0.4f, 0.42f, 0.38f));
        Hotspot(parent, new Vector3(x + 2, 0, -0.4f), sceneId: "docks", prompt: "E — The workers");
        // Crates.
        Box(parent, new Vector3(x - 3.4f, 0.5f, -3), new Vector3(1.4f, 1f, 1.4f), Wood);
        Box(parent, new Vector3(x - 3.4f, 1.4f, -3), new Vector3(1.2f, 0.8f, 1.2f), WoodDark);
        Box(parent, new Vector3(x - 4.6f, 0.5f, -2.2f), new Vector3(1.2f, 1f, 1.2f), Rust);
        Cylinder(parent, new Vector3(x + 4.2f, 0.6f, -3.5f), 0.5f, 1.2f, Teal);
        Hotspot(parent, new Vector3(x - 3.4f, 0, -1.9f), choiceId: "search_crates", prompt: "E — Search the crates");
        Hotspot(parent, new Vector3(x, 0, 1.8f), sceneId: "crew_confrontation", prompt: "E — The crew confronts you");
        Hotspot(parent, new Vector3(x + 3.4f, 0, 3), choiceId: "prepare_first", prompt: "E — Go back and change first");

        Gate(parent, x, new Vector3(5.6f, 0, 0), "back", "E — Back to the safehouse");
        Gate(parent, x, new Vector3(-5.6f, 0, 0), "to_archive", "E — To the archive");
        Gate(parent, x, new Vector3(0, 0, 5.6f), "to_informant", "E — Under the viaduct");
        Gate(parent, x, new Vector3(0, 0, -5.6f), "to_chapel", "E — To the chapel");
    }

    private static void Archive(Node3D parent)
    {
        var x = 20f;
        Zone(parent, x, "THE ARCHIVE", Teal);

        Box(parent, new Vector3(x - 2, 0.7f, -1.5f), new Vector3(1.8f, 1.4f, 1f), Stone);
        Box(parent, new Vector3(x - 2, 1.7f, -1.5f), new Vector3(1.4f, 0.5f, 0.9f), new Color(0.3f, 0.7f, 0.8f), emissive: true);
        Hotspot(parent, new Vector3(x - 2, 0, -0.4f), sceneId: "archive", prompt: "E — The machine ledger");
        Box(parent, new Vector3(x + 2, 0.06f, -2), new Vector3(0.9f, 0.12f, 0.9f), new Color(0.9f, 0.9f, 0.85f), collide: false, emissive: true);
        Hotspot(parent, new Vector3(x + 2, 0, -1.2f), choiceId: "read_mark", prompt: "E — Study the chalk mark");
        Box(parent, new Vector3(x + 4, 0.5f, 2.5f), new Vector3(1.2f, 1f, 1.2f), Parchment);

        Gate(parent, x, new Vector3(5.6f, 0, 0), "back", "E — Back to the safehouse");
        Gate(parent, x, new Vector3(-5.6f, 0, 0), "to_docks", "E — To Dock 9");
        Gate(parent, x, new Vector3(0, 0, 5.6f), "to_informant", "E — Under the viaduct");
        Gate(parent, x, new Vector3(0, 0, -5.6f), "to_chapel", "E — To the chapel");
    }

    private static void Informant(Node3D parent)
    {
        var x = 40f;
        Zone(parent, x, "UNDER THE VIADUCT", ViaductGrey);

        Box(parent, new Vector3(x, 0.25f, -4.6f), new Vector3(10, 0.5f, 2.4f), ViaductGrey);
        for (var i = -2; i <= 2; i++)
            Box(parent, new Vector3(x + i * 2.4f, 1.3f, -4.6f), new Vector3(0.15f, 1.2f, 0.15f), StoneDark);
        Figure(parent, new Vector3(x, 0, -2), "The informant", new Color(0.6f, 0.2f, 0.25f));
        Hotspot(parent, new Vector3(x, 0, -0.9f), sceneId: "informant", prompt: "E — The informant");
        Cylinder(parent, new Vector3(x - 4, 0.6f, 3), 0.45f, 1.2f, Rust);

        Gate(parent, x, new Vector3(-5.6f, 0, 0), "back", "E — Back to the safehouse");
        Gate(parent, x, new Vector3(5.6f, 0, 0), "to_archive", "E — To the archive");
        Gate(parent, x, new Vector3(0, 0, -5.6f), "to_docks", "E — To Dock 9");
        Gate(parent, x, new Vector3(0, 0, 5.6f), "to_chapel", "E — To the chapel");
    }

    private static void Chapel(Node3D parent)
    {
        var x = -40f;
        Zone(parent, x, "THE CHAPEL", ChapelWhite);

        // Store-room door on the north wall, porch steps, exterior mark.
        Box(parent, new Vector3(x, 1.5f, -5.5f), new Vector3(2.4f, 3f, 0.5f), WoodDark);
        Box(parent, new Vector3(x + 2, 0.15f, -3.4f), new Vector3(2.4f, 0.3f, 1.2f), Stone);
        Box(parent, new Vector3(x + 2, 0.45f, -3.4f), new Vector3(1.8f, 0.3f, 0.9f), Stone);
        Box(parent, new Vector3(x - 2, 0.06f, -2), new Vector3(0.9f, 0.12f, 0.9f), new Color(0.9f, 0.9f, 0.85f), collide: false, emissive: true);
        Hotspot(parent, new Vector3(x, 0, -4.4f), sceneId: "chapel_approach", prompt: "E — The store-room");
        Hotspot(parent, new Vector3(x, 0, -4.4f), sceneId: "chapel", prompt: "E — The store-room door");
        Hotspot(parent, new Vector3(x + 2, 0, -2.2f), choiceId: "search_porch", prompt: "E — Search the chapel porch");
        Hotspot(parent, new Vector3(x - 2, 0, -1.2f), choiceId: "study_exterior_mark", prompt: "E — Study the chalk mark");
        Figure(parent, new Vector3(x - 1, 0, -3.6f), "Sister Corva", new Color(0.75f, 0.72f, 0.65f));
        Hotspot(parent, new Vector3(x - 1, 0, -2.5f), sceneId: "aftermath", prompt: "E — Sister Corva");
        Cylinder(parent, new Vector3(x + 4.2f, 0.9f, -4.2f), 0.3f, 1.8f, Brass);

        Gate(parent, x, new Vector3(5.6f, 0, 0), "back", "E — Back to the safehouse");
        Gate(parent, x, new Vector3(0, 0, -5.6f), "confront_from_chapel", "E — Move on the store-room now");
    }

}

using System.Text.Json;

namespace Lanternfall.Core;

/// <summary>Data-driven isometric exploration rooms for Emberreach.
/// Layouts live in <c>data/iso_rooms.json</c>. Scenes without a hand-authored
/// room receive a deterministic fallback so every case screen still renders
/// a grounded board. Projection reuses <see cref="IsoMath"/>.</summary>
public static class IsoRoomCatalog
{
    public const string FileName = "iso_rooms.json";
    public const string SafehouseRoomId = "emberreach_safehouse";
    static readonly HashSet<string> Floors = new(StringComparer.Ordinal) { "stone", "timber", "dock", "ash", "chapel", "vault", "earth" };
    static readonly HashSet<string> PropKinds = new(StringComparer.Ordinal) { "lantern", "crate", "desk", "cot", "pew", "pillar", "barrel", "altar", "shelf", "grate", "door" };
    static readonly HashSet<string> HotspotKinds = new(StringComparer.Ordinal) { "hotspot", "exit", "npc", "service" };

    public static JsonElement Load(string dataDir)
    {
        var path = Path.Combine(dataDir, FileName);
        using var doc = JsonDocument.Parse(File.ReadAllText(path));
        var root = doc.RootElement.Clone();
        Validate(root, dataDir);
        return root;
    }

    public static void Validate(JsonElement root, string? dataDir = null)
    {
        if (root.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException("iso_rooms.json: root must be an object");
        if (!root.TryGetProperty("rooms", out var rooms) || rooms.ValueKind != JsonValueKind.Array || rooms.GetArrayLength() == 0)
            throw new InvalidDataException("iso_rooms.json: expected a non-empty 'rooms' list");
        var safehouseId = RequireString(root, "safehouse_id", "iso_rooms.json");
        var roomIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var room in rooms.EnumerateArray())
        {
            if (room.ValueKind != JsonValueKind.Object)
                throw new InvalidDataException("iso_rooms.json: room entry must be an object");
            var id = RequireString(room, "id", "iso_rooms.json room");
            if (!roomIds.Add(id))
                throw new InvalidDataException($"iso_rooms.json: duplicate room id '{id}'");
            ValidateRoom(room, id);
        }
        if (!roomIds.Contains(safehouseId))
            throw new InvalidDataException($"iso_rooms.json: safehouse_id '{safehouseId}' is not a room");
        if (!root.TryGetProperty("bindings", out var bindings) || bindings.ValueKind != JsonValueKind.Array)
            throw new InvalidDataException("iso_rooms.json: expected a 'bindings' list");
        var seenBindings = new HashSet<string>(StringComparer.Ordinal);
        Dictionary<string, HashSet<string>>? caseScenes = dataDir is null ? null : LoadCaseScenes(dataDir);
        foreach (var binding in bindings.EnumerateArray())
        {
            if (binding.ValueKind != JsonValueKind.Object)
                throw new InvalidDataException("iso_rooms.json: binding must be an object");
            var caseId = RequireString(binding, "case_id", "iso_rooms.json binding");
            var sceneId = RequireString(binding, "scene_id", "iso_rooms.json binding");
            var roomId = RequireString(binding, "room_id", "iso_rooms.json binding");
            var key = caseId + ":" + sceneId;
            if (!seenBindings.Add(key))
                throw new InvalidDataException($"iso_rooms.json: duplicate binding '{key}'");
            if (!roomIds.Contains(roomId))
                throw new InvalidDataException($"iso_rooms.json: binding '{key}' uses unknown room '{roomId}'");
            if (caseScenes is not null)
            {
                if (!caseScenes.TryGetValue(caseId, out var scenes))
                    throw new InvalidDataException($"iso_rooms.json: binding '{key}' uses unknown case '{caseId}'");
                if (!scenes.Contains(sceneId))
                    throw new InvalidDataException($"iso_rooms.json: binding '{key}' uses unknown scene '{sceneId}'");
            }
        }
    }

    public static IsoRoomLayout Resolve(JsonElement catalog, string? caseId, string? sceneId, string sceneTitle, bool safehouse)
    {
        if (safehouse)
            return ReadRoom(FindRoom(catalog, catalog.GetProperty("safehouse_id").GetString() ?? SafehouseRoomId));
        if (!string.IsNullOrEmpty(caseId) && !string.IsNullOrEmpty(sceneId)
            && catalog.TryGetProperty("bindings", out var bindings) && bindings.ValueKind == JsonValueKind.Array)
        {
            foreach (var binding in bindings.EnumerateArray())
            {
                if (binding.GetProperty("case_id").GetString() == caseId && binding.GetProperty("scene_id").GetString() == sceneId)
                    return ReadRoom(FindRoom(catalog, binding.GetProperty("room_id").GetString() ?? ""));
            }
        }
        return GenerateFallback(caseId ?? "", sceneId ?? "", sceneTitle);
    }

    public static IsoRoomLayout GenerateFallback(string caseId, string sceneId, string sceneTitle)
    {
        var seed = Fnv(caseId + "/" + sceneId + "/" + sceneTitle);
        var width = 10 + (int)(seed % 3);
        var height = 8 + (int)((seed >> 3) % 3);
        var floor = FloorFor(sceneId, sceneTitle);
        var room = new IsoRoomLayout
        {
            Id = "fallback:" + caseId + ":" + sceneId,
            Name = string.IsNullOrWhiteSpace(sceneTitle) ? "Emberreach chamber" : sceneTitle,
            Kind = "fallback",
            Width = width,
            Height = height,
            Floor = floor,
            Authored = false,
        };
        FillWallsAndFloor(room);
        room.RetinueSlots.AddRange(DefaultRetinueSlots(width, height));
        var propCount = 2 + (int)((seed >> 6) % 3);
        for (var i = 0; i < propCount; i++)
        {
            var x = 2 + (int)((seed >> (8 + i * 3)) % (uint)Math.Max(1, width - 4));
            var y = 2 + (int)((seed >> (10 + i * 3)) % (uint)Math.Max(1, height - 4));
            if (room.RetinueSlots.Any(slot => slot.X == x && slot.Y == y)) continue;
            room.Props.Add(new IsoRoomProp
            {
                Id = "prop_" + i,
                Kind = i % 2 == 0 ? "crate" : "lantern",
                X = x,
                Y = y,
                Label = i % 2 == 0 ? "Stacked crates" : "Hooded lantern",
            });
        }
        room.Hotspots.Add(new IsoRoomHotspot
        {
            Id = "exit_main",
            Kind = "exit",
            X = width / 2,
            Y = height - 1,
            Label = "Way out",
        });
        return room;
    }

    public static IsoMath.Point Project(int tileX, int tileY) => IsoMath.TileToScreen(tileX, tileY);

    public static bool TryPick(float screenX, float screenY, IsoRoomView view, out int tileX, out int tileY) =>
        IsoMath.TryScreenToTile(screenX, screenY, view.Width, view.Height, out tileX, out tileY);

    static IsoRoomView BaseView(IsoRoomLayout room)
    {
        var view = new IsoRoomView
        {
            RoomId = room.Id,
            Name = room.Name,
            Kind = room.Kind,
            Width = room.Width,
            Height = room.Height,
            Floor = room.Floor,
            Authored = room.Authored,
            DrawOrder = IsoMath.DrawOrder(room.Width, room.Height).ToList(),
        };
        foreach (var tile in room.Tiles)
        {
            view.Tiles.Add(new IsoRoomTile
            {
                X = tile.X,
                Y = tile.Y,
                Depth = IsoMath.Depth(tile.X, tile.Y),
                Terrain = tile.Terrain,
                Impassable = tile.Terrain == "impassable",
                HalfCover = tile.Terrain == "low_cover",
                FullCover = tile.Terrain == "high_cover",
            });
        }
        foreach (var prop in room.Props)
        {
            view.Props.Add(prop);
            var tile = view.TileAt(prop.X, prop.Y);
            if (tile is not null && tile.Terrain == "open")
            {
                tile.Terrain = prop.Kind is "pillar" or "altar" ? "high_cover" : "low_cover";
                tile.HalfCover = tile.Terrain == "low_cover";
                tile.FullCover = tile.Terrain == "high_cover";
            }
        }
        return view;
    }

    public static IsoRoomView BuildSafehouseView(IsoRoomLayout room, IReadOnlyList<(string Id, string Name, string Role)> retinue, IReadOnlyList<IsoRoomSlot>? slots = null)
    {
        var view = BaseView(room);
        PlaceRetinueOnSlots(view, retinue, slots ?? room.RetinueSlots);
        foreach (var hotspot in room.Hotspots)
            view.Interactables.Add(ToInteractable(hotspot, hotspot.Action, hotspot.Label));
        StampInteractables(view);
        return view;
    }

    public static IsoRoomView BuildCaseView(
        IsoRoomLayout room,
        IReadOnlyList<(string Id, string Name, string Role)> retinue,
        IReadOnlyList<IsoRoomChoice> choices,
        string? dialogueNpc,
        IReadOnlyList<IsoRoomSlot>? slots = null)
    {
        var view = BaseView(room);
        PlaceRetinueOnSlots(view, retinue, slots ?? room.RetinueSlots);
        foreach (var npc in room.Npcs)
        {
            view.Actors.Add(new IsoRoomActor
            {
                Id = "npc:" + npc.Id,
                Name = npc.Name,
                Role = "npc",
                Kind = "npc",
                X = npc.X,
                Y = npc.Y,
                Label = npc.Name,
            });
            var tile = view.TileAt(npc.X, npc.Y);
            if (tile is not null)
            {
                tile.ActorId = "npc:" + npc.Id;
                tile.ActorLabel = npc.Name;
            }
        }

        var unused = new HashSet<string>(choices.Select(choice => choice.Id), StringComparer.Ordinal);
        foreach (var hotspot in room.Hotspots)
        {
            IsoRoomChoice? match = null;
            if (!string.IsNullOrEmpty(hotspot.ChoiceId))
                match = choices.FirstOrDefault(choice => choice.Id == hotspot.ChoiceId);
            if (match is null && hotspot.Kind == "exit" && !string.IsNullOrEmpty(hotspot.Destination))
                match = choices.FirstOrDefault(choice => choice.Travels && DestinationsMatch(choice, hotspot.Destination));
            if (match is null && hotspot.Kind == "npc" && !string.IsNullOrEmpty(hotspot.NpcName))
                match = choices.FirstOrDefault(choice =>
                    choice.Label.Contains(hotspot.NpcName, StringComparison.OrdinalIgnoreCase)
                    || (!string.IsNullOrEmpty(dialogueNpc) && dialogueNpc.Contains(hotspot.NpcName, StringComparison.OrdinalIgnoreCase)));
            if (match is null) continue;
            unused.Remove(match.Id);
            view.Interactables.Add(ToInteractable(hotspot, match.Id, match.Travels ? TravelLabel(match) : match.Label));
        }

        var floor = OpenFloorTiles(view).ToList();
        var cursor = 0;
        foreach (var choice in choices.Where(item => unused.Contains(item.Id)))
        {
            (int X, int Y) tile;
            if (choice.Travels)
            {
                var exit = room.Hotspots.FirstOrDefault(hotspot => hotspot.Kind == "exit");
                tile = exit is null
                    ? (floor.Count == 0 ? (room.Width / 2, room.Height - 1) : floor[cursor % Math.Max(1, floor.Count)])
                    : (exit.X, exit.Y);
                view.Interactables.Add(new IsoRoomInteractable
                {
                    Id = "exit:" + choice.Id,
                    Kind = "exit",
                    ChoiceId = choice.Id,
                    Label = TravelLabel(choice),
                    X = tile.X,
                    Y = tile.Y,
                });
            }
            else
            {
                tile = floor.Count == 0 ? (room.Width / 2, room.Height / 2) : floor[cursor % floor.Count];
                view.Interactables.Add(new IsoRoomInteractable
                {
                    Id = "hotspot:" + choice.Id,
                    Kind = string.IsNullOrEmpty(dialogueNpc) ? "hotspot" : "npc",
                    ChoiceId = choice.Id,
                    Label = choice.Label,
                    X = tile.X,
                    Y = tile.Y,
                });
            }
            cursor++;
        }
        StampInteractables(view);
        return view;
    }

    static void PlaceRetinueOnSlots(IsoRoomView view, IReadOnlyList<(string Id, string Name, string Role)> retinue, IReadOnlyList<IsoRoomSlot> slots)
    {
        var fallback = DefaultRetinueSlots(view.Width, view.Height);
        var used = new HashSet<(int X, int Y)>();
        foreach (var actor in view.Actors)
            used.Add((actor.X, actor.Y));
        for (var i = 0; i < retinue.Count; i++)
        {
            var slot = i < slots.Count ? slots[i] : fallback[i % fallback.Count];
            var x = slot.X;
            var y = slot.Y;
            var guard = 0;
            while ((!InBounds(view, x, y) || used.Contains((x, y)) || view.TileAt(x, y)?.Impassable == true) && guard++ < 32)
            {
                x = 1 + ((x + 1) % Math.Max(1, view.Width - 2));
                if (x == 1) y = 1 + ((y + 1) % Math.Max(1, view.Height - 2));
            }
            used.Add((x, y));
            var member = retinue[i];
            view.Actors.Add(new IsoRoomActor
            {
                Id = member.Id,
                Name = member.Name,
                Role = member.Role,
                Kind = "retinue",
                X = x,
                Y = y,
                Label = member.Name,
                Callsign = i == 0 ? "YOU" : i.ToString(),
            });
            var tile = view.TileAt(x, y);
            if (tile is not null)
            {
                tile.ActorId = member.Id;
                tile.ActorLabel = member.Name;
            }
        }
    }

    static void StampInteractables(IsoRoomView view)
    {
        foreach (var item in view.Interactables)
        {
            var tile = view.TileAt(item.X, item.Y);
            if (tile is null) continue;
            tile.InteractableId = item.Id;
            tile.InteractableLabel = item.Label;
            tile.ChoiceId = item.ChoiceId;
            tile.InteractableKind = item.Kind;
        }
        foreach (var tile in view.Tiles)
            tile.HoverText = HoverText(tile);
    }

    static string HoverText(IsoRoomTile tile)
    {
        var bits = new List<string> { $"({tile.X}, {tile.Y})" };
        if (tile.Impassable) bits.Add("Wall");
        else if (tile.FullCover) bits.Add("Full cover");
        else if (tile.HalfCover) bits.Add("Half cover");
        else bits.Add("Floor");
        if (!string.IsNullOrEmpty(tile.ActorLabel)) bits.Add(tile.ActorLabel);
        if (!string.IsNullOrEmpty(tile.InteractableLabel)) bits.Add(tile.InteractableLabel);
        return string.Join(" · ", bits);
    }

    static IEnumerable<(int X, int Y)> OpenFloorTiles(IsoRoomView view) =>
        view.Tiles.Where(tile => !tile.Impassable && string.IsNullOrEmpty(tile.ActorId) && tile.X > 0 && tile.Y > 0 && tile.X < view.Width - 1 && tile.Y < view.Height - 1)
            .OrderBy(tile => tile.Y).ThenBy(tile => tile.X)
            .Select(tile => (tile.X, tile.Y));

    static IsoRoomInteractable ToInteractable(IsoRoomHotspot hotspot, string choiceOrAction, string label) => new()
    {
        Id = hotspot.Id,
        Kind = hotspot.Kind,
        ChoiceId = choiceOrAction,
        Label = string.IsNullOrWhiteSpace(label) ? hotspot.Label : label,
        X = hotspot.X,
        Y = hotspot.Y,
        Action = hotspot.Action,
    };

    static string TravelLabel(IsoRoomChoice choice)
    {
        if (choice.Label.Contains("[Travel", StringComparison.Ordinal)) return choice.Label;
        var dest = string.IsNullOrWhiteSpace(choice.Destination) ? choice.Label : choice.Destination;
        return $"[Travel → {dest}]";
    }

    static bool DestinationsMatch(IsoRoomChoice choice, string destination) =>
        choice.Destination.Contains(destination, StringComparison.OrdinalIgnoreCase)
        || choice.Label.Contains(destination, StringComparison.OrdinalIgnoreCase)
        || destination.Contains(choice.Destination, StringComparison.OrdinalIgnoreCase);

    static bool InBounds(IsoRoomView view, int x, int y) => x >= 0 && y >= 0 && x < view.Width && y < view.Height;

    static List<IsoRoomSlot> DefaultRetinueSlots(int width, int height)
    {
        var y = Math.Max(1, height / 2);
        var mid = Math.Max(2, width / 2);
        return
        [
            new IsoRoomSlot { X = mid, Y = y },
            new IsoRoomSlot { X = Math.Max(1, mid - 1), Y = y },
            new IsoRoomSlot { X = Math.Min(width - 2, mid + 1), Y = y },
            new IsoRoomSlot { X = mid, Y = Math.Min(height - 2, y + 1) },
        ];
    }

    static void FillWallsAndFloor(IsoRoomLayout room)
    {
        for (var y = 0; y < room.Height; y++)
        {
            for (var x = 0; x < room.Width; x++)
            {
                var wall = x == 0 || y == 0 || x == room.Width - 1 || y == room.Height - 1;
                if (wall && y == room.Height - 1 && x == room.Width / 2) wall = false;
                room.Tiles.Add(new IsoRoomTile
                {
                    X = x,
                    Y = y,
                    Terrain = wall ? "impassable" : "open",
                    Impassable = wall,
                });
            }
        }
    }

    static string FloorFor(string sceneId, string title)
    {
        var text = (sceneId + " " + title).ToLowerInvariant();
        if (text.Contains("pier") || text.Contains("dock") || text.Contains("warehouse")) return "dock";
        if (text.Contains("chapel") || text.Contains("shrine") || text.Contains("hymn") || text.Contains("ossuary")) return "chapel";
        if (text.Contains("vault") || text.Contains("stacks") || text.Contains("well")) return "vault";
        if (text.Contains("ash") || text.Contains("cinder")) return "ash";
        if (text.Contains("office") || text.Contains("study") || text.Contains("scriptorium") || text.Contains("annex")) return "timber";
        return "stone";
    }

    static uint Fnv(string text)
    {
        uint hash = 2166136261;
        foreach (var ch in text)
        {
            hash ^= ch;
            hash *= 16777619;
        }
        return hash;
    }

    static JsonElement FindRoom(JsonElement catalog, string roomId)
    {
        foreach (var room in catalog.GetProperty("rooms").EnumerateArray())
            if (room.GetProperty("id").GetString() == roomId)
                return room;
        throw new InvalidDataException($"iso_rooms.json: unknown room '{roomId}'");
    }

    static IsoRoomLayout ReadRoom(JsonElement room)
    {
        var layout = new IsoRoomLayout
        {
            Id = room.GetProperty("id").GetString() ?? "",
            Name = room.GetProperty("name").GetString() ?? "",
            Kind = room.TryGetProperty("kind", out var kind) ? kind.GetString() ?? "room" : "room",
            Width = room.GetProperty("width").GetInt32(),
            Height = room.GetProperty("height").GetInt32(),
            Floor = room.TryGetProperty("floor", out var floor) ? floor.GetString() ?? "stone" : "stone",
            Authored = true,
        };
        if (room.TryGetProperty("tiles", out var tiles) && tiles.ValueKind == JsonValueKind.Array && tiles.GetArrayLength() > 0)
        {
            foreach (var tile in tiles.EnumerateArray())
            {
                layout.Tiles.Add(new IsoRoomTile
                {
                    X = tile.GetProperty("x").GetInt32(),
                    Y = tile.GetProperty("y").GetInt32(),
                    Terrain = tile.TryGetProperty("terrain", out var terrain) ? terrain.GetString() ?? "open" : "open",
                });
            }
        }
        else
            FillWallsAndFloor(layout);

        ReadList(room, "props", layout.Props, entry => new IsoRoomProp
        {
            Id = entry.GetProperty("id").GetString() ?? "",
            Kind = entry.TryGetProperty("kind", out var kindEl) ? kindEl.GetString() ?? "crate" : "crate",
            X = entry.GetProperty("x").GetInt32(),
            Y = entry.GetProperty("y").GetInt32(),
            Label = entry.TryGetProperty("label", out var label) ? label.GetString() ?? "" : "",
        });
        ReadList(room, "npcs", layout.Npcs, entry => new IsoRoomNpc
        {
            Id = entry.GetProperty("id").GetString() ?? "",
            Name = entry.GetProperty("name").GetString() ?? "",
            X = entry.GetProperty("x").GetInt32(),
            Y = entry.GetProperty("y").GetInt32(),
        });
        ReadList(room, "hotspots", layout.Hotspots, entry => new IsoRoomHotspot
        {
            Id = entry.GetProperty("id").GetString() ?? "",
            Kind = entry.TryGetProperty("kind", out var kindEl) ? kindEl.GetString() ?? "hotspot" : "hotspot",
            X = entry.GetProperty("x").GetInt32(),
            Y = entry.GetProperty("y").GetInt32(),
            Label = entry.TryGetProperty("label", out var label) ? label.GetString() ?? "" : "",
            ChoiceId = entry.TryGetProperty("choice_id", out var choice) ? choice.GetString() ?? "" : "",
            Destination = entry.TryGetProperty("destination", out var dest) ? dest.GetString() ?? "" : "",
            NpcName = entry.TryGetProperty("npc_name", out var npc) ? npc.GetString() ?? "" : "",
            Action = entry.TryGetProperty("action", out var action) ? action.GetString() ?? "" : "",
        });
        ReadList(room, "retinue_slots", layout.RetinueSlots, entry => new IsoRoomSlot
        {
            X = entry.GetProperty("x").GetInt32(),
            Y = entry.GetProperty("y").GetInt32(),
        });
        if (layout.RetinueSlots.Count == 0)
            layout.RetinueSlots.AddRange(DefaultRetinueSlots(layout.Width, layout.Height));
        return layout;
    }

    static void ReadList<T>(JsonElement room, string key, List<T> dest, Func<JsonElement, T> read)
    {
        if (!room.TryGetProperty(key, out var list) || list.ValueKind != JsonValueKind.Array) return;
        foreach (var entry in list.EnumerateArray())
            dest.Add(read(entry));
    }

    static void ValidateRoom(JsonElement room, string id)
    {
        RequireString(room, "name", $"iso_rooms.json room '{id}'");
        var width = RequireInt(room, "width", $"iso_rooms.json room '{id}'");
        var height = RequireInt(room, "height", $"iso_rooms.json room '{id}'");
        if (width is < 6 or > 24 || height is < 6 or > 24)
            throw new InvalidDataException($"iso_rooms.json: room '{id}' width/height must be 6-24");
        if (room.TryGetProperty("floor", out var floor) && floor.ValueKind == JsonValueKind.String)
        {
            var floorId = floor.GetString() ?? "";
            if (!Floors.Contains(floorId))
                throw new InvalidDataException($"iso_rooms.json: room '{id}' has unknown floor '{floorId}'");
        }
        ValidatePoints(room, "props", id, width, height, entry =>
        {
            var kind = entry.TryGetProperty("kind", out var kindEl) && kindEl.ValueKind == JsonValueKind.String ? kindEl.GetString() ?? "" : "crate";
            if (!PropKinds.Contains(kind))
                throw new InvalidDataException($"iso_rooms.json: room '{id}' prop has unknown kind '{kind}'");
        });
        ValidatePoints(room, "npcs", id, width, height, entry => RequireString(entry, "name", $"iso_rooms.json room '{id}' npc"));
        ValidatePoints(room, "hotspots", id, width, height, entry =>
        {
            var kind = entry.TryGetProperty("kind", out var kindEl) && kindEl.ValueKind == JsonValueKind.String ? kindEl.GetString() ?? "hotspot" : "hotspot";
            if (!HotspotKinds.Contains(kind))
                throw new InvalidDataException($"iso_rooms.json: room '{id}' hotspot has unknown kind '{kind}'");
        });
        ValidatePoints(room, "retinue_slots", id, width, height, _ => { });
        if (room.TryGetProperty("tiles", out var tiles) && tiles.ValueKind == JsonValueKind.Array)
        {
            foreach (var tile in tiles.EnumerateArray())
            {
                var x = RequireInt(tile, "x", $"iso_rooms.json room '{id}' tile");
                var y = RequireInt(tile, "y", $"iso_rooms.json room '{id}' tile");
                if (x < 0 || y < 0 || x >= width || y >= height)
                    throw new InvalidDataException($"iso_rooms.json: room '{id}' tile ({x},{y}) is out of bounds");
            }
        }
    }

    static void ValidatePoints(JsonElement room, string key, string id, int width, int height, Action<JsonElement> extra)
    {
        if (!room.TryGetProperty(key, out var list) || list.ValueKind != JsonValueKind.Array) return;
        foreach (var entry in list.EnumerateArray())
        {
            if (entry.ValueKind != JsonValueKind.Object)
                throw new InvalidDataException($"iso_rooms.json: room '{id}' {key} entry must be an object");
            var x = RequireInt(entry, "x", $"iso_rooms.json room '{id}' {key}");
            var y = RequireInt(entry, "y", $"iso_rooms.json room '{id}' {key}");
            if (x < 0 || y < 0 || x >= width || y >= height)
                throw new InvalidDataException($"iso_rooms.json: room '{id}' {key} ({x},{y}) is out of bounds");
            extra(entry);
        }
    }

    static Dictionary<string, HashSet<string>> LoadCaseScenes(string dataDir)
    {
        var result = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        var casesDir = Path.Combine(dataDir, "cases");
        if (!Directory.Exists(casesDir)) return result;
        foreach (var path in Directory.GetFiles(casesDir, "*.json"))
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(path));
            var root = doc.RootElement;
            var caseId = root.GetProperty("id").GetString() ?? Path.GetFileNameWithoutExtension(path);
            var scenes = new HashSet<string>(StringComparer.Ordinal);
            foreach (var scene in root.GetProperty("scenes").EnumerateObject())
                scenes.Add(scene.Name);
            result[caseId] = scenes;
        }
        return result;
    }

    static string RequireString(JsonElement entry, string key, string where)
    {
        if (!entry.TryGetProperty(key, out var value) || value.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(value.GetString()))
            throw new InvalidDataException($"{where}: missing '{key}'");
        return value.GetString()!;
    }

    static int RequireInt(JsonElement entry, string key, string where)
    {
        if (!entry.TryGetProperty(key, out var value) || value.ValueKind != JsonValueKind.Number || !value.TryGetInt32(out var number))
            throw new InvalidDataException($"{where}: missing integer '{key}'");
        return number;
    }
}

public sealed class IsoRoomLayout
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Kind { get; set; } = "room";
    public int Width { get; set; }
    public int Height { get; set; }
    public string Floor { get; set; } = "stone";
    public bool Authored { get; set; }
    public List<IsoRoomTile> Tiles { get; set; } = [];
    public List<IsoRoomProp> Props { get; set; } = [];
    public List<IsoRoomNpc> Npcs { get; set; } = [];
    public List<IsoRoomHotspot> Hotspots { get; set; } = [];
    public List<IsoRoomSlot> RetinueSlots { get; set; } = [];
}

public sealed class IsoRoomView
{
    public string RoomId { get; set; } = "";
    public string Name { get; set; } = "";
    public string Kind { get; set; } = "";
    public int Width { get; set; }
    public int Height { get; set; }
    public string Floor { get; set; } = "stone";
    public bool Authored { get; set; }
    public List<IsoRoomTile> Tiles { get; set; } = [];
    public List<IsoRoomProp> Props { get; set; } = [];
    public List<IsoRoomActor> Actors { get; set; } = [];
    public List<IsoRoomInteractable> Interactables { get; set; } = [];
    public List<(int X, int Y)> DrawOrder { get; set; } = [];

    public IsoRoomTile? TileAt(int x, int y) => Tiles.FirstOrDefault(tile => tile.X == x && tile.Y == y);

    public IsoRoomInteractable? InteractableAt(int x, int y) =>
        Interactables.FirstOrDefault(item => item.X == x && item.Y == y);
}

public sealed class IsoRoomTile
{
    public int X { get; set; }
    public int Y { get; set; }
    public int Depth { get; set; }
    public string Terrain { get; set; } = "open";
    public bool Impassable { get; set; }
    public bool HalfCover { get; set; }
    public bool FullCover { get; set; }
    public string? ActorId { get; set; }
    public string? ActorLabel { get; set; }
    public string? InteractableId { get; set; }
    public string? InteractableLabel { get; set; }
    public string? InteractableKind { get; set; }
    public string? ChoiceId { get; set; }
    public string HoverText { get; set; } = "";
}

public sealed class IsoRoomProp
{
    public string Id { get; set; } = "";
    public string Kind { get; set; } = "crate";
    public int X { get; set; }
    public int Y { get; set; }
    public string Label { get; set; } = "";
}

public sealed class IsoRoomNpc
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public int X { get; set; }
    public int Y { get; set; }
}

public sealed class IsoRoomHotspot
{
    public string Id { get; set; } = "";
    public string Kind { get; set; } = "hotspot";
    public int X { get; set; }
    public int Y { get; set; }
    public string Label { get; set; } = "";
    public string ChoiceId { get; set; } = "";
    public string Destination { get; set; } = "";
    public string NpcName { get; set; } = "";
    public string Action { get; set; } = "";
}

public sealed class IsoRoomSlot
{
    public int X { get; set; }
    public int Y { get; set; }
}

public sealed class IsoRoomActor
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Role { get; set; } = "";
    public string Kind { get; set; } = "retinue";
    public string Callsign { get; set; } = "";
    public string Label { get; set; } = "";
    public int X { get; set; }
    public int Y { get; set; }
}

public sealed class IsoRoomInteractable
{
    public string Id { get; set; } = "";
    public string Kind { get; set; } = "hotspot";
    public string ChoiceId { get; set; } = "";
    public string Action { get; set; } = "";
    public string Label { get; set; } = "";
    public int X { get; set; }
    public int Y { get; set; }
}

public sealed class IsoRoomChoice
{
    public string Id { get; set; } = "";
    public string Label { get; set; } = "";
    public bool Travels { get; set; }
    public string Destination { get; set; } = "";
}

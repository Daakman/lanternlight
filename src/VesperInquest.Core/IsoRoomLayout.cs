using System.Text.Json;

namespace VesperInquest.Core;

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
        OpenExitTiles(room);
        return room;
    }

    /// <summary>Exit hotspots may sit on a wall tile (a door in the
    /// perimeter, e.g. Pier Nine's side doors). Open those tiles so the
    /// exit is drawable and approachable; the door prop on the tile still
    /// turns it into low cover in <see cref="BaseView"/>, so exits are
    /// reached by adjacency like every other room, not walked onto.</summary>
    static void OpenExitTiles(IsoRoomLayout room)
    {
        foreach (var hotspot in room.Hotspots.Where(hotspot => hotspot.Kind == "exit"))
        {
            var tile = room.Tiles.FirstOrDefault(tile => tile.X == hotspot.X && tile.Y == hotspot.Y);
            if (tile is not null && tile.Terrain == "impassable")
            {
                tile.Terrain = "open";
                tile.Impassable = false;
            }
        }
    }

    public static IsoMath.Point Project(int tileX, int tileY) => IsoMath.TileToScreen(tileX, tileY);

    public const float ActorHitHalfWidth = 38f;
    public const float ActorHitTop = 32f;
    public const float ActorHitBottom = 30f;
    public const float PropHitHalfWidth = 28f;
    public const float PropHitTop = 26f;
    public const float InteractableLabelHalfWidth = 42f;

    public static bool TryPick(float screenX, float screenY, IsoRoomView view, out int tileX, out int tileY) =>
        IsoMath.TryScreenToTile(screenX, screenY, view.Width, view.Height, out tileX, out tileY);

    public static bool ContainsActorHit(float screenX, float screenY, int tileX, int tileY)
    {
        var centre = IsoMath.TileToScreen(tileX, tileY);
        return screenX >= centre.X - ActorHitHalfWidth && screenX <= centre.X + ActorHitHalfWidth
            && screenY >= centre.Y - ActorHitTop && screenY <= centre.Y + ActorHitBottom;
    }

    public const float UpperBodyHalfWidth = 12f;
    public const float UpperBodyTop = 32f;

    /// <summary>True when the point is on a character's upper body, the part
    /// of the silhouette drawn above the top corner of its own tile. The
    /// centre of the tile straight behind sits on the top edge and counts as floor.</summary>
    public static bool OnUpperBody(float screenX, float screenY, int tileX, int tileY)
    {
        var centre = IsoMath.TileToScreen(tileX, tileY);
        var diamondTop = IsoMath.DefaultTileHeight * 0.5f;
        return Math.Abs(screenX - centre.X) <= UpperBodyHalfWidth
            && screenY > centre.Y - UpperBodyTop
            && screenY < centre.Y - diamondTop;
    }

    /// <summary>True when the point is on the upper body of a character that
    /// stands on a tile drawn in front of the given floor tile.</summary>
    static bool OnFrontUpperBody(float screenX, float screenY, IsoRoomView view, int floorX, int floorY) =>
        view.Actors.Any(actor => (actor.X != floorX || actor.Y != floorY)
            && IsoMath.Depth(actor.X, actor.Y) > IsoMath.Depth(floorX, floorY)
            && OnUpperBody(screenX, screenY, actor.X, actor.Y));

    public static bool ContainsPropHit(float screenX, float screenY, int tileX, int tileY)
    {
        var centre = IsoMath.TileToScreen(tileX, tileY);
        if (IsoMath.ContainsDiamond(screenX, screenY, tileX, tileY)) return true;
        return screenX >= centre.X - PropHitHalfWidth && screenX <= centre.X + PropHitHalfWidth
            && screenY >= centre.Y - PropHitTop && screenY <= centre.Y + 8f;
    }

    public static bool ContainsInteractableHit(float screenX, float screenY, int tileX, int tileY)
    {
        if (IsoMath.ContainsDiamond(screenX, screenY, tileX, tileY)) return true;
        var centre = IsoMath.TileToScreen(tileX, tileY);
        return screenX >= centre.X - InteractableLabelHalfWidth && screenX <= centre.X + InteractableLabelHalfWidth
            && screenY >= centre.Y - 10f && screenY <= centre.Y + 30f;
    }

    /// <summary>Pick an exploration target. A click inside a hotspot, NPC, or
    /// exit diamond wins first so a neighbouring retinue silhouette cannot
    /// steal the tile. Upright actor, hotspot, prop, and exit silhouettes
    /// are then tested front-to-back before the floor diamond.</summary>
    public static IsoRoomPick? PickExplore(float screenX, float screenY, IsoRoomView view)
    {
        if (view.Width <= 0 || view.Height <= 0) return null;

        if (TryPick(screenX, screenY, view, out var diamondX, out var diamondY)
            && IsoMath.ContainsDiamond(screenX, screenY, diamondX, diamondY))
        {
            var diamondItem = view.InteractableAt(diamondX, diamondY);
            var diamondActor = view.Actors.FirstOrDefault(row => row.X == diamondX && row.Y == diamondY);
            // A character drawn in front of this tile can have its upper body
            // over the tile's lower edge. That click belongs to the character.
            var frontBody = view.Actors
                .Where(row => (row.X != diamondX || row.Y != diamondY) && OnUpperBody(screenX, screenY, row.X, row.Y))
                .OrderByDescending(row => IsoMath.Depth(row.X, row.Y))
                .FirstOrDefault();
            if (frontBody is not null && (diamondItem is not null || diamondActor is not null))
            {
                var frontItem = view.InteractableAt(frontBody.X, frontBody.Y);
                return new IsoRoomPick
                {
                    X = frontBody.X,
                    Y = frontBody.Y,
                    ActorId = frontBody.Id,
                    InteractableId = frontItem?.Id,
                    HoverLabel = HoverLabelFor(view, frontBody.X, frontBody.Y, frontBody, frontItem),
                    HitUpright = true,
                };
            }
            if (diamondItem is not null || diamondActor is not null)
            {
                var diamondProp = view.Props.FirstOrDefault(row => row.X == diamondX && row.Y == diamondY);
                return new IsoRoomPick
                {
                    X = diamondX,
                    Y = diamondY,
                    ActorId = diamondActor?.Id,
                    InteractableId = diamondItem?.Id,
                    HoverLabel = HoverLabelFor(view, diamondX, diamondY, diamondActor, diamondItem, diamondProp?.Label),
                    HitUpright = false,
                };
            }
        }

        var insideTileDiamond = TryPick(screenX, screenY, view, out var floorX, out var floorY)
            && IsoMath.ContainsDiamond(screenX, screenY, floorX, floorY);

        foreach (var actor in view.Actors
            .OrderByDescending(row => IsoMath.Depth(row.X, row.Y))
            .ThenByDescending(row => row.X)
            .ThenByDescending(row => row.Y))
        {
            if (!ContainsActorHit(screenX, screenY, actor.X, actor.Y)) continue;
            // A click inside another tile's diamond belongs to that tile,
            // unless it lands on this character's upper body above its own tile.
            if (insideTileDiamond && (floorX != actor.X || floorY != actor.Y)
                && !OnUpperBody(screenX, screenY, actor.X, actor.Y))
                continue;
            var item = view.InteractableAt(actor.X, actor.Y);
            return new IsoRoomPick
            {
                X = actor.X,
                Y = actor.Y,
                ActorId = actor.Id,
                InteractableId = item?.Id,
                HoverLabel = HoverLabelFor(view, actor.X, actor.Y, actor, item),
                HitUpright = true,
            };
        }

        foreach (var item in view.Interactables
            .OrderByDescending(row => IsoMath.Depth(row.X, row.Y))
            .ThenByDescending(row => row.X)
            .ThenByDescending(row => row.Y))
        {
            if (!ContainsInteractableHit(screenX, screenY, item.X, item.Y)) continue;
            // A click inside another floor tile's diamond belongs to that tile,
            // unless it is on a character's upper body standing in front of it.
            if (insideTileDiamond && (floorX != item.X || floorY != item.Y)
                && !OnFrontUpperBody(screenX, screenY, view, floorX, floorY))
                continue;
            var actor = view.Actors.FirstOrDefault(row => row.X == item.X && row.Y == item.Y);
            return new IsoRoomPick
            {
                X = item.X,
                Y = item.Y,
                ActorId = actor?.Id,
                InteractableId = item.Id,
                HoverLabel = HoverLabelFor(view, item.X, item.Y, actor, item),
                HitUpright = !IsoMath.ContainsDiamond(screenX, screenY, item.X, item.Y),
            };
        }

        foreach (var prop in view.Props
            .OrderByDescending(row => IsoMath.Depth(row.X, row.Y))
            .ThenByDescending(row => row.X)
            .ThenByDescending(row => row.Y))
        {
            if (!ContainsPropHit(screenX, screenY, prop.X, prop.Y)) continue;
            if (insideTileDiamond && (floorX != prop.X || floorY != prop.Y)
                && !OnFrontUpperBody(screenX, screenY, view, floorX, floorY))
                continue;
            var item = view.InteractableAt(prop.X, prop.Y);
            var actor = view.Actors.FirstOrDefault(row => row.X == prop.X && row.Y == prop.Y);
            if (item is null && actor is null && string.IsNullOrWhiteSpace(prop.Label)) continue;
            return new IsoRoomPick
            {
                X = prop.X,
                Y = prop.Y,
                ActorId = actor?.Id,
                InteractableId = item?.Id,
                HoverLabel = HoverLabelFor(view, prop.X, prop.Y, actor, item, prop.Label),
                HitUpright = true,
            };
        }

        if (!TryPick(screenX, screenY, view, out var tileX, out var tileY)) return null;
        var tileActor = view.Actors.FirstOrDefault(row => row.X == tileX && row.Y == tileY);
        var tileItem = view.InteractableAt(tileX, tileY);
        var tileProp = view.Props.FirstOrDefault(row => row.X == tileX && row.Y == tileY);
        return new IsoRoomPick
        {
            X = tileX,
            Y = tileY,
            ActorId = tileActor?.Id,
            InteractableId = tileItem?.Id,
            HoverLabel = HoverLabelFor(view, tileX, tileY, tileActor, tileItem, tileProp?.Label),
            HitUpright = false,
        };
    }

    public static string HoverLabelFor(
        IsoRoomView view,
        int x,
        int y,
        IsoRoomActor? actor = null,
        IsoRoomInteractable? item = null,
        string? propLabel = null)
    {
        actor ??= view.Actors.FirstOrDefault(row => row.X == x && row.Y == y);
        item ??= view.InteractableAt(x, y);
        if (actor is { Kind: "npc" } && !string.IsNullOrWhiteSpace(actor.Name))
            return actor.Name;
        if (item is not null && !string.IsNullOrWhiteSpace(item.Label))
            return item.Label;
        if (actor is not null && !string.IsNullOrWhiteSpace(actor.Name))
            return actor.Name;
        if (!string.IsNullOrWhiteSpace(propLabel))
            return propLabel!;
        var tile = view.TileAt(x, y);
        return tile?.HoverText ?? "";
    }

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
        AnchorInteractablesToWorldObjects(view);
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
        // NPCs are placed before the retinue so a retinue member never
        // spawns on an NPC's tile.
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
        PlaceRetinueOnSlots(view, VisibleRetinue(room, retinue), slots ?? room.RetinueSlots);

        foreach (var npc in room.Npcs)
        {
            if (view.Interactables.Any(item => item.X == npc.X && item.Y == npc.Y && item.Kind == "npc"))
                continue;
            view.Interactables.Add(new IsoRoomInteractable
            {
                Id = "npc:" + npc.Id,
                Kind = "npc",
                Label = npc.Name,
                X = npc.X,
                Y = npc.Y,
            });
        }

        var unused = new HashSet<string>(
            choices.Where(choice => !choice.IsReroll).Select(choice => choice.Id),
            StringComparer.Ordinal);
        if (!string.IsNullOrEmpty(dialogueNpc))
        {
            StampInteractables(view);
            return view;
        }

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
                    || choice.Id.Contains(hotspot.NpcName, StringComparison.OrdinalIgnoreCase));
            if (match is null) continue;
            unused.Remove(match.Id);
            var existing = view.Interactables.FirstOrDefault(item => item.X == hotspot.X && item.Y == hotspot.Y && item.Kind == hotspot.Kind);
            if (existing is not null)
            {
                existing.ChoiceId = match.Id;
                existing.Label = match.Travels ? TravelLabel(match) : match.Label;
            }
            else
                view.Interactables.Add(ToInteractable(hotspot, match.Id, match.Travels ? TravelLabel(match) : match.Label));
        }

        foreach (var choice in choices.Where(item => unused.Contains(item.Id)))
        {
            var anchor = AnchorForChoice(view, room, choice);
            if (choice.Travels)
            {
                view.Interactables.Add(new IsoRoomInteractable
                {
                    Id = "exit:" + choice.Id,
                    Kind = "exit",
                    ChoiceId = choice.Id,
                    Label = TravelLabel(choice),
                    X = anchor.X,
                    Y = anchor.Y,
                });
                continue;
            }

            var bound = view.Interactables.FirstOrDefault(item => item.X == anchor.X && item.Y == anchor.Y && string.IsNullOrEmpty(item.ChoiceId));
            if (bound is not null)
            {
                bound.ChoiceId = choice.Id;
                bound.Label = choice.Label;
            }
            else
            {
                var npcHere = view.Actors.FirstOrDefault(actor => actor.Kind == "npc" && actor.X == anchor.X && actor.Y == anchor.Y);
                view.Interactables.Add(new IsoRoomInteractable
                {
                    Id = (npcHere is null ? "hotspot:" : "npc:") + choice.Id,
                    Kind = npcHere is null ? "hotspot" : "npc",
                    ChoiceId = choice.Id,
                    Label = choice.Label,
                    X = anchor.X,
                    Y = anchor.Y,
                });
            }
        }
        AnchorInteractablesToWorldObjects(view);
        StampInteractables(view);
        return view;
    }

    static IReadOnlyList<(string Id, string Name, string Role)> VisibleRetinue(
        IsoRoomLayout room,
        IReadOnlyList<(string Id, string Name, string Role)> retinue)
    {
        if (room.Npcs.Count == 0 || retinue.Count == 0) return retinue;
        var npcNames = room.Npcs.Select(npc => npc.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var visible = new List<(string Id, string Name, string Role)>();
        for (var i = 0; i < retinue.Count; i++)
        {
            var member = retinue[i];
            if (i > 0 && npcNames.Contains(member.Name)) continue;
            visible.Add(member);
        }
        return visible;
    }

    static (int X, int Y) AnchorForChoice(IsoRoomView view, IsoRoomLayout room, IsoRoomChoice choice)
    {
        if (choice.Id is "take_bren_along" or "leave_bren_at_safehouse" || choice.Id == "dialogue:open:Acolyte Bren"
            || choice.Label.Contains("Acolyte Bren", StringComparison.OrdinalIgnoreCase))
        {
            var bren = view.Actors.FirstOrDefault(actor => actor.Name.Contains("Acolyte Bren", StringComparison.OrdinalIgnoreCase));
            if (bren is not null) return (bren.X, bren.Y);
        }
        var npcActor = view.Actors.FirstOrDefault(actor =>
            actor.Kind == "npc" && (choice.Label.Contains(actor.Name, StringComparison.OrdinalIgnoreCase)
                || choice.Id.Contains(actor.Name, StringComparison.OrdinalIgnoreCase)));
        if (npcActor is not null) return (npcActor.X, npcActor.Y);
        if (choice.Travels)
        {
            var exitHotspot = room.Hotspots.FirstOrDefault(hotspot => hotspot.Kind == "exit");
            var exitItem = view.Interactables.FirstOrDefault(item => item.Kind == "exit");
            if (exitHotspot is not null) return (exitHotspot.X, exitHotspot.Y);
            if (exitItem is not null) return (exitItem.X, exitItem.Y);
        }
        var prop = BestPropForChoice(view, choice);
        if (prop is not null) return (prop.X, prop.Y);
        var anyNpc = view.Actors.FirstOrDefault(actor => actor.Kind == "npc");
        if (anyNpc is not null) return (anyNpc.X, anyNpc.Y);
        var anyExit = view.Interactables.FirstOrDefault(item => item.Kind == "exit");
        if (anyExit is not null) return (anyExit.X, anyExit.Y);
        var fallbackProp = view.Props.FirstOrDefault();
        if (fallbackProp is not null) return (fallbackProp.X, fallbackProp.Y);
        return (Math.Max(1, room.Width / 2), Math.Max(1, room.Height / 2));
    }

    static IsoRoomProp? BestPropForChoice(IsoRoomView view, IsoRoomChoice choice)
    {
        var haystack = (choice.Id + " " + choice.Label + " " + choice.Destination).ToLowerInvariant();
        IsoRoomProp? best = null;
        var bestScore = 0;
        foreach (var prop in view.Props)
        {
            var score = 0;
            foreach (var token in Tokenize(prop.Label + " " + prop.Kind + " " + prop.Id))
            {
                if (token.Length < 3) continue;
                if (haystack.Contains(token, StringComparison.Ordinal)) score += token.Length;
            }
            if (score > bestScore)
            {
                bestScore = score;
                best = prop;
            }
        }
        return bestScore > 0 ? best : view.Props.FirstOrDefault();
    }

    static IEnumerable<string> Tokenize(string text) =>
        text.ToLowerInvariant().Split([' ', '-', '_', '\'', '"', ',', '.'], StringSplitOptions.RemoveEmptyEntries);

    static void AnchorInteractablesToWorldObjects(IsoRoomView view)
    {
        foreach (var item in view.Interactables)
        {
            if (item.Kind == "exit") continue;
            var onNpc = view.Actors.Any(actor => actor.Kind == "npc" && actor.X == item.X && actor.Y == item.Y);
            var onProp = view.Props.Any(prop => prop.X == item.X && prop.Y == item.Y);
            if (onNpc || onProp) continue;
            var claimed = view.Interactables
                .Where(other => other != item && (view.Props.Any(prop => prop.X == other.X && prop.Y == other.Y)
                    || view.Actors.Any(actor => actor.Kind == "npc" && actor.X == other.X && actor.Y == other.Y)))
                .Select(other => (other.X, other.Y))
                .ToHashSet();
            var prop = BestPropForChoice(view, new IsoRoomChoice { Id = item.ChoiceId, Label = item.Label });
            if (prop is null || claimed.Contains((prop.X, prop.Y)))
                prop = view.Props.FirstOrDefault(candidate => !claimed.Contains((candidate.X, candidate.Y))) ?? prop;
            if (prop is null) continue;
            item.X = prop.X;
            item.Y = prop.Y;
        }
    }

    /// <summary>Body colour for retinue tokens on the exploration board.</summary>
    public const string RetinueBodyColorHex = "3f6b45";

    // Distinct, floor-readable body colours keyed by "npc id:name" so the
    // duplicated ids (watch, clerk, broker) still get different colours per
    // person. Every NPC in data/iso_rooms.json must have an entry here;
    // NpcTokenColorTests enforces that.
    static readonly Dictionary<string, string> NpcBodyColors = new(StringComparer.Ordinal)
    {
        ["ivelle:Magister Ivelle"] = "5b7fa6",
        ["bren:Acolyte Bren"] = "9b5c8a",
        ["haulers:Night haulers"] = "8f6fb8",
        ["watch:Harbour watch"] = "d9a03d",
        ["clerk:Clerk Holm"] = "3f9aa8",
        ["broker:Broker Sallow"] = "c2543a",
        ["watch:Cordon watch"] = "d1666b",
        ["patients:Ward patients"] = "7aa6c2",
        ["sister:Parish sister"] = "c86f9e",
        ["master:Choir-Master"] = "b08d4f",
        ["clerk:Annex clerk"] = "e07a4f",
        ["broker:Broker Vell"] = "d98f4f",
        ["witness:Parish witness"] = "a87f9e",
    };

    // Fallback palette for NPCs added to the data without a curated colour.
    // Deliberately avoids the retinue green.
    static readonly string[] NpcFallbackPalette =
    [
        "c2543a", "5b7fa6", "d9a03d", "9b5c8a", "3f9aa8", "d1666b", "8f6fb8",
        "b08d4f", "c86f9e", "7aa6c2", "e07a4f", "d98f4f", "8a6fb8", "a87f9e",
        "e0c26a", "b87f5a",
    ];

    /// <summary>Stable body colour (HTML hex) for an NPC, keyed by id and
    /// name so two NPCs sharing an id still differ. Unknown NPCs fall back
    /// to a deterministic hash into a palette that avoids retinue green.</summary>
    public static string NpcBodyColor(string npcId, string npcName)
    {
        var key = npcId + ":" + npcName;
        if (NpcBodyColors.TryGetValue(key, out var curated)) return curated;
        var hash = 2166136261u;
        foreach (var ch in key)
        {
            hash ^= ch;
            hash *= 16777619u;
        }
        return NpcFallbackPalette[(int)(hash % (uint)NpcFallbackPalette.Length)];
    }

    /// <summary>NPC outline colour: the body colour lightened toward white
    /// so the silhouette reads against the dark floors.</summary>
    public static string NpcTrimColor(string bodyHex)
    {
        var r = Convert.ToInt32(bodyHex.Substring(0, 2), 16);
        var g = Convert.ToInt32(bodyHex.Substring(2, 2), 16);
        var b = Convert.ToInt32(bodyHex.Substring(4, 2), 16);
        static int Light(int channel) => (int)Math.Round(channel + (255 - channel) * 0.45);
        return $"{Light(r):x2}{Light(g):x2}{Light(b):x2}";
    }

    /// <summary>Lead acolyte is tagged YOU. Companions use a short name
    /// such as Bren, never a lone roster index.</summary>
    public static string ExplorationCallsign(int index, string name)
    {
        if (index == 0) return "YOU";
        if (string.IsNullOrWhiteSpace(name)) return "Ally";
        var parts = name.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return parts.Length == 0 ? name.Trim() : parts[^1];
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
            if (!IsFreeSpawn(view, x, y, used))
            {
                var free = NearestFreeSpawn(view, slot.X, slot.Y, used);
                if (free is { } spot) (x, y) = spot;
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
                Callsign = ExplorationCallsign(i, member.Name),
            });
            var tile = view.TileAt(x, y);
            if (tile is not null)
            {
                tile.ActorId = member.Id;
                tile.ActorLabel = member.Name;
            }
        }
    }

    static bool IsFreeSpawn(IsoRoomView view, int x, int y, HashSet<(int X, int Y)> used)
    {
        if (!InBounds(view, x, y) || used.Contains((x, y))) return false;
        var tile = view.TileAt(x, y);
        return tile is not null && !tile.Impassable && !tile.HalfCover && !tile.FullCover;
    }

    /// <summary>Nearest free walkable tile to a blocked spawn slot, searched
    /// ring by ring. Ties go to the first tile in
    /// row-major order, so placement stays deterministic.</summary>
    static (int X, int Y)? NearestFreeSpawn(IsoRoomView view, int slotX, int slotY, HashSet<(int X, int Y)> used)
    {
        var maxRing = view.Width + view.Height;
        for (var ring = 1; ring <= maxRing; ring++)
        {
            (int X, int Y)? best = null;
            var bestDist = int.MaxValue;
            for (var y = slotY - ring; y <= slotY + ring; y++)
            {
                for (var x = slotX - ring; x <= slotX + ring; x++)
                {
                    if (Math.Max(Math.Abs(x - slotX), Math.Abs(y - slotY)) != ring) continue;
                    if (!IsFreeSpawn(view, x, y, used)) continue;
                    var dist = (x - slotX) * (x - slotX) + (y - slotY) * (y - slotY);
                    if (dist < bestDist)
                    {
                        bestDist = dist;
                        best = (x, y);
                    }
                }
            }
            if (best is not null) return best;
        }
        return null;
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
            tile.HoverText = HoverLabelFor(view, tile.X, tile.Y);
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
        OpenExitTiles(layout);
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

    public List<IsoRoomInteractable> InteractablesAt(int x, int y) =>
        Interactables.Where(item => item.X == x && item.Y == y).ToList();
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
    public bool IsReroll { get; set; }
}

public sealed class IsoRoomPick
{
    public int X { get; set; }
    public int Y { get; set; }
    public string? ActorId { get; set; }
    public string? InteractableId { get; set; }
    public string HoverLabel { get; set; } = "";
    public bool HitUpright { get; set; }
}

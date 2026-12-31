namespace VesperInquest.Core;

/// <summary>Walkability, adjacency, and pathfinding for 2D isometric exploration.
/// Combat movement stays in <see cref="TacticalGrid"/>; this helper is only for
/// hub and case rooms.</summary>
public static class IsoExploreMove
{
    static readonly (int Dx, int Dy)[] Neighbors =
    [
        (1, 0), (-1, 0), (0, 1), (0, -1),
        (1, 1), (1, -1), (-1, 1), (-1, -1),
    ];

    public static int Chebyshev(int x0, int y0, int x1, int y1) =>
        Math.Max(Math.Abs(x0 - x1), Math.Abs(y0 - y1));

    public static bool IsAdjacent(int x0, int y0, int x1, int y1) =>
        Chebyshev(x0, y0, x1, y1) <= 1;

    public static bool CanInteract(IsoRoomView view, int playerX, int playerY, int targetX, int targetY, string? walkerId = null)
    {
        if (!IsAdjacent(playerX, playerY, targetX, targetY)) return false;
        var dx = Math.Sign(targetX - playerX);
        var dy = Math.Sign(targetY - playerY);
        if (dx == 0 || dy == 0) return true;
        // A diagonal interact must not cut across a corner blocked by a wall or cover.
        // Characters block only their own tile. One exception: when a wall or cover
        // blocks one side of the corner and a character stands on the other side,
        // the character is treated as stepping aside, so a doorway stays usable
        // while someone stands just inside it. Movement never uses this exception.
        var sideAOpen = IsOpenCorner(view, playerX + dx, playerY);
        var sideBOpen = IsOpenCorner(view, playerX, playerY + dy);
        if (sideAOpen && sideBOpen) return true;
        if (!sideAOpen && !sideBOpen) return false;
        var otherX = sideAOpen ? playerX + dx : playerX;
        var otherY = sideAOpen ? playerY : playerY + dy;
        return view.Actors.Any(actor => actor.X == otherX && actor.Y == otherY
            && (walkerId is null || actor.Id != walkerId));
    }

    /// <summary>True when a tile's terrain does not block a diagonal corner.
    /// Unlike <see cref="IsWalkable"/>, a character standing there does not
    /// block the corner.</summary>
    public static bool IsOpenCorner(IsoRoomView view, int x, int y)
    {
        if (x < 0 || y < 0 || x >= view.Width || y >= view.Height) return false;
        var tile = view.TileAt(x, y);
        return tile is not null && !tile.Impassable && !tile.FullCover && !tile.HalfCover;
    }

    public static bool IsWalkable(IsoRoomView view, int x, int y, string? walkerId = null)
    {
        if (x < 0 || y < 0 || x >= view.Width || y >= view.Height) return false;
        var tile = view.TileAt(x, y);
        if (tile is null || tile.Impassable || tile.FullCover || tile.HalfCover) return false;
        var occupant = view.Actors.FirstOrDefault(actor => actor.X == x && actor.Y == y);
        if (occupant is null) return true;
        return walkerId is not null && occupant.Id == walkerId;
    }

    public static List<(int X, int Y)> FindPath(IsoRoomView view, int startX, int startY, int destX, int destY, string? walkerId = null)
    {
        if (startX == destX && startY == destY)
            return [(startX, startY)];
        if (!IsWalkable(view, destX, destY, walkerId) && !(destX == startX && destY == startY))
            return [];

        var start = (X: startX, Y: startY);
        var goal = (X: destX, Y: destY);
        var best = new Dictionary<(int X, int Y), int> { [start] = 0 };
        var parent = new Dictionary<(int X, int Y), (int X, int Y)>();
        var open = new PriorityQueue<(int X, int Y), (int Cost, int Y, int X)>();
        open.Enqueue(start, (0, startY, startX));
        while (open.Count > 0)
        {
            open.TryDequeue(out var current, out var priority);
            if (!best.TryGetValue(current, out var recorded) || priority.Cost != recorded)
                continue;
            if (current == goal) break;
            foreach (var (dx, dy) in Neighbors)
            {
                var next = (X: current.X + dx, Y: current.Y + dy);
                if (dx != 0 && dy != 0
                    && (!IsOpenCorner(view, current.X + dx, current.Y)
                        || !IsOpenCorner(view, current.X, current.Y + dy)))
                    continue;
                if (!IsWalkable(view, next.X, next.Y, walkerId) && next != goal) continue;
                if (next == goal && !IsWalkable(view, next.X, next.Y, walkerId)) continue;
                var cost = priority.Cost + 1;
                if (!best.TryGetValue(next, out var previous) || cost < previous)
                {
                    best[next] = cost;
                    parent[next] = current;
                    open.Enqueue(next, (cost, next.Y, next.X));
                }
            }
        }
        if (!best.ContainsKey(goal)) return [];
        var path = new List<(int X, int Y)> { goal };
        var cursor = goal;
        while (cursor != start)
        {
            cursor = parent[cursor];
            path.Add(cursor);
        }
        path.Reverse();
        return path;
    }

    public static (int X, int Y)? NearestApproach(IsoRoomView view, int playerX, int playerY, int targetX, int targetY, string? walkerId = null)
    {
        if (CanInteract(view, playerX, playerY, targetX, targetY, walkerId) && (playerX != targetX || playerY != targetY || IsWalkable(view, targetX, targetY, walkerId)))
        {
            if (playerX == targetX && playerY == targetY)
                return (playerX, playerY);
            if (CanInteract(view, playerX, playerY, targetX, targetY, walkerId))
                return (playerX, playerY);
        }

        (int X, int Y)? best = null;
        var bestLen = int.MaxValue;
        foreach (var (dx, dy) in Neighbors.Append((0, 0)))
        {
            var x = targetX + dx;
            var y = targetY + dy;
            if (!IsWalkable(view, x, y, walkerId)) continue;
            if (!CanInteract(view, x, y, targetX, targetY, walkerId)) continue;
            var path = FindPath(view, playerX, playerY, x, y, walkerId);
            if (path.Count == 0) continue;
            if (path.Count < bestLen)
            {
                bestLen = path.Count;
                best = (x, y);
            }
        }
        return best;
    }
}

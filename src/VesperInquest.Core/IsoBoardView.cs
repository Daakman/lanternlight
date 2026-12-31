namespace VesperInquest.Core;

public sealed class IsoBoardTile
{
    public int X { get; set; }
    public int Y { get; set; }
    public int Depth { get; set; }
    public string Terrain { get; set; } = "open";
    public bool Impassable { get; set; }
    public bool HalfCover { get; set; }
    public bool FullCover { get; set; }
    public bool Difficult { get; set; }
    public bool Hazard { get; set; }
    public bool Reachable { get; set; }
    public bool Attackable { get; set; }
    public bool Hover { get; set; }
    public string CoverLabel { get; set; } = "Open";
    public string? UnitId { get; set; }
    public string? Callsign { get; set; }
    public string? UnitName { get; set; }
    public bool IsAlly { get; set; }
    public bool IsFoe { get; set; }
    public bool Active { get; set; }
    public bool Downed { get; set; }
    public int Wounds { get; set; }
    public int MaxWounds { get; set; }
    public int Ammo { get; set; }
    public int Clip { get; set; }
    public bool Melee { get; set; }
    public string HoverText { get; set; } = "";
}

public sealed class IsoBoardView
{
    public string MapId { get; set; } = "";
    public string MapName { get; set; } = "";
    public int Width { get; set; }
    public int Height { get; set; }
    public string Status { get; set; } = "active";
    public string CurrentUnitId { get; set; } = "";
    public bool PlayerTurn { get; set; }
    public bool PendingReaction { get; set; }
    public List<IsoBoardTile> Tiles { get; set; } = [];
    public List<(int X, int Y)> DrawOrder { get; set; } = [];

    public IsoBoardTile? TileAt(int x, int y) =>
        Tiles.FirstOrDefault(tile => tile.X == x && tile.Y == y);

    public static IsoBoardView FromBattle(
        BattleView battle,
        IReadOnlyCollection<(int X, int Y)>? reachable = null,
        IReadOnlyCollection<string>? attackableIds = null,
        IReadOnlyDictionary<string, (int Ammo, int Clip, bool Melee)>? ammo = null,
        int? hoverX = null,
        int? hoverY = null)
    {
        var reach = reachable is null
            ? battle.Tiles.Where(tile => tile.Reachable).Select(tile => (tile.X, tile.Y)).ToHashSet()
            : reachable.ToHashSet();
        var attackable = attackableIds is null
            ? new HashSet<string>(StringComparer.Ordinal)
            : new HashSet<string>(attackableIds, StringComparer.Ordinal);
        var view = new IsoBoardView
        {
            MapId = battle.MapId,
            MapName = battle.MapName,
            Width = battle.Width,
            Height = battle.Height,
            Status = battle.Status,
            CurrentUnitId = battle.CurrentUnitId,
            PlayerTurn = battle.PlayerTurn,
            PendingReaction = battle.PendingReaction,
            DrawOrder = IsoMath.DrawOrder(battle.Width, battle.Height).ToList(),
        };
        foreach (var tile in battle.Tiles)
        {
            var ammoRow = tile.UnitId is not null && ammo is not null && ammo.TryGetValue(tile.UnitId, out var found)
                ? found
                : (Ammo: 0, Clip: 0, Melee: true);
            var downed = tile.UnitId is not null && (tile.Wounds <= 0);
            var attackableTile = tile.UnitId is not null && attackable.Contains(tile.UnitId);
            var hover = hoverX == tile.X && hoverY == tile.Y;
            var coverLabel = CoverLabel(tile.Terrain, tile.CoverKind);
            var iso = new IsoBoardTile
            {
                X = tile.X,
                Y = tile.Y,
                Depth = IsoMath.Depth(tile.X, tile.Y),
                Terrain = tile.Terrain,
                Impassable = tile.Terrain == "impassable",
                HalfCover = tile.Terrain == "low_cover",
                FullCover = tile.Terrain == "high_cover",
                Difficult = tile.Terrain == "difficult",
                Hazard = tile.Terrain == "hazard",
                Reachable = reach.Contains((tile.X, tile.Y)),
                Attackable = attackableTile,
                Hover = hover,
                CoverLabel = coverLabel,
                UnitId = tile.UnitId,
                Callsign = tile.Callsign,
                UnitName = tile.UnitName,
                IsAlly = tile.IsAlly,
                IsFoe = tile.IsFoe,
                Active = tile.Active,
                Downed = downed,
                Wounds = tile.Wounds,
                MaxWounds = tile.MaxWounds,
                Ammo = ammoRow.Ammo,
                Clip = ammoRow.Clip,
                Melee = ammoRow.Melee,
            };
            iso.HoverText = HoverText(iso);
            view.Tiles.Add(iso);
        }
        return view;
    }

    public static string CoverLabel(string terrain, string coverKind)
    {
        if (terrain == "low_cover") return "Half cover";
        if (terrain == "high_cover") return "Full cover";
        if (terrain == "impassable") return "Wall";
        if (terrain == "difficult") return "Difficult ground";
        if (terrain == "hazard") return "Hazard";
        return string.IsNullOrWhiteSpace(coverKind) ? "Open" : coverKind;
    }

    static string HoverText(IsoBoardTile tile)
    {
        var bits = new List<string> { $"({tile.X}, {tile.Y})", tile.CoverLabel };
        if (tile.Reachable) bits.Add("Reachable");
        if (tile.Attackable) bits.Add("Attackable");
        if (!string.IsNullOrEmpty(tile.Callsign))
            bits.Add($"{tile.Callsign} {tile.Wounds}/{tile.MaxWounds}");
        return string.Join(" · ", bits);
    }
}

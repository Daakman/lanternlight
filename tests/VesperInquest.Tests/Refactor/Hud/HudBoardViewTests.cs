using VesperInquest.Core;

static class HudBoardViewTests
{
    public static List<(string Name, Action Body)> RunAll()
    {
        var tests = new List<(string, Action)>();
        void Test(string name, Action body) => tests.Add((name, body));

        Test("Hud-INV-23 cover label table and terrain overrides coverKind", () =>
        {
            HudStage4Assert.Eq("Half cover", IsoBoardView.CoverLabel("low_cover", "Low Cover"), "low");
            HudStage4Assert.Eq("Full cover", IsoBoardView.CoverLabel("high_cover", "High Cover"), "high");
            HudStage4Assert.Eq("Wall", IsoBoardView.CoverLabel("impassable", "Nope"), "wall");
            HudStage4Assert.Eq("Difficult ground", IsoBoardView.CoverLabel("difficult", "Nope"), "difficult");
            HudStage4Assert.Eq("Hazard", IsoBoardView.CoverLabel("hazard", "Nope"), "hazard");
            HudStage4Assert.Eq("Open", IsoBoardView.CoverLabel("open", ""), "empty kind");
            HudStage4Assert.Eq("Open", IsoBoardView.CoverLabel("open", "  "), "whitespace kind");
            HudStage4Assert.Eq("Custom", IsoBoardView.CoverLabel("open", "Custom"), "passthrough kind");
            HudStage4Assert.Eq("Low Cover", IsoBoardView.CoverLabel("open", "Low Cover"), "open keeps kind");
        });

        Test("Hud-INV-24 FromBattle marks Downed only when a unit has wounds <= 0", () =>
        {
            var battle = HudStage4Assert.EmptyBattle();
            battle.Tiles[0].UnitId = "alive";
            battle.Tiles[0].Wounds = 1;
            battle.Tiles[0].MaxWounds = 8;
            battle.Tiles[1].UnitId = "down";
            battle.Tiles[1].Wounds = 0;
            battle.Tiles[1].MaxWounds = 8;
            battle.Tiles[2].UnitId = "neg";
            battle.Tiles[2].Wounds = -1;
            battle.Tiles[2].MaxWounds = 8;
            var view = IsoBoardView.FromBattle(battle);
            HudStage4Assert.True(!view.TileAt(0, 0)!.Downed, "alive not downed");
            HudStage4Assert.True(view.TileAt(1, 0)!.Downed, "zero wounds downed");
            HudStage4Assert.True(view.TileAt(2, 0)!.Downed, "negative wounds downed");
            HudStage4Assert.True(!view.TileAt(3, 0)!.Downed, "empty tile not downed");
        });

        Test("Hud-INV-25 missing ammo marks melee clip 0", () =>
        {
            var battle = HudStage4Assert.EmptyBattle();
            battle.Tiles[0].UnitId = "u1";
            battle.Tiles[0].Wounds = 4;
            battle.Tiles[1].UnitId = "u2";
            battle.Tiles[1].Wounds = 4;
            var missing = IsoBoardView.FromBattle(battle);
            HudStage4Assert.Eq(0, missing.TileAt(0, 0)!.Ammo, "null ammo dict ammo");
            HudStage4Assert.Eq(0, missing.TileAt(0, 0)!.Clip, "null ammo dict clip");
            HudStage4Assert.True(missing.TileAt(0, 0)!.Melee, "null ammo dict melee");
            var ammo = new Dictionary<string, (int Ammo, int Clip, bool Melee)>
            {
                ["u1"] = (3, 8, false),
            };
            var partial = IsoBoardView.FromBattle(battle, ammo: ammo);
            HudStage4Assert.Eq(3, partial.TileAt(0, 0)!.Ammo, "present ammo");
            HudStage4Assert.Eq(8, partial.TileAt(0, 0)!.Clip, "present clip");
            HudStage4Assert.True(!partial.TileAt(0, 0)!.Melee, "present ranged");
            HudStage4Assert.True(partial.TileAt(1, 0)!.Melee, "missing id melee");
            HudStage4Assert.Eq(0, partial.TileAt(1, 0)!.Clip, "missing id clip");
            HudStage4Assert.True(partial.TileAt(2, 0)!.Melee, "empty tile melee");
        });

        Test("Hud-INV-26 reachable null copies battle tiles; provided set wins", () =>
        {
            var battle = HudStage4Assert.EmptyBattle();
            battle.Tiles[0].Reachable = true;
            battle.Tiles[1].Reachable = false;
            var copied = IsoBoardView.FromBattle(battle);
            HudStage4Assert.True(copied.TileAt(0, 0)!.Reachable, "copied reachable");
            HudStage4Assert.True(!copied.TileAt(1, 0)!.Reachable, "copied unreachable");
            var provided = IsoBoardView.FromBattle(battle, reachable: [(1, 0)]);
            HudStage4Assert.True(!provided.TileAt(0, 0)!.Reachable, "provided set drops battle flag");
            HudStage4Assert.True(provided.TileAt(1, 0)!.Reachable, "provided set marks tile");
        });

        Test("Hud-INV-27 null attackable ids mark no tile attackable", () =>
        {
            var battle = HudStage4Assert.EmptyBattle();
            battle.Tiles[0].UnitId = "foe";
            battle.Tiles[0].IsFoe = true;
            battle.Tiles[0].IsTarget = true;
            battle.Tiles[0].Wounds = 5;
            var none = IsoBoardView.FromBattle(battle);
            HudStage4Assert.True(!none.TileAt(0, 0)!.Attackable, "null attackable is none");
            var marked = IsoBoardView.FromBattle(battle, attackableIds: ["foe"]);
            HudStage4Assert.True(marked.TileAt(0, 0)!.Attackable, "provided id is attackable");
            var other = IsoBoardView.FromBattle(battle, attackableIds: ["other"]);
            HudStage4Assert.True(!other.TileAt(0, 0)!.Attackable, "other id is not attackable");
        });

        Test("Hud-INV-28 hover is true only on the matching coordinate", () =>
        {
            var battle = HudStage4Assert.EmptyBattle();
            var none = IsoBoardView.FromBattle(battle);
            HudStage4Assert.True(none.Tiles.All(tile => !tile.Hover), "null hover marks none");
            var half = IsoBoardView.FromBattle(battle, hoverX: 1);
            HudStage4Assert.True(half.Tiles.All(tile => !tile.Hover), "null hoverY marks none");
            var hit = IsoBoardView.FromBattle(battle, hoverX: 1, hoverY: 2);
            HudStage4Assert.True(hit.TileAt(1, 2)!.Hover, "matching hover");
            HudStage4Assert.Eq(1, hit.Tiles.Count(tile => tile.Hover), "only one hover tile");
        });

        Test("Hud-INV-29 hover text joins optional bits with middle dots", () =>
        {
            var battle = HudStage4Assert.EmptyBattle();
            battle.Tiles[0].Terrain = "low_cover";
            battle.Tiles[0].CoverKind = "Low Cover";
            battle.Tiles[0].Reachable = true;
            battle.Tiles[0].UnitId = "u1";
            battle.Tiles[0].Callsign = "Vale";
            battle.Tiles[0].Wounds = 7;
            battle.Tiles[0].MaxWounds = 10;
            var view = IsoBoardView.FromBattle(battle, attackableIds: ["u1"], hoverX: 0, hoverY: 0);
            HudStage4Assert.Eq("(0, 0) · Half cover · Reachable · Attackable · Vale 7/10",
                view.TileAt(0, 0)!.HoverText, "Hud-INV-29 full hover");
            var bare = IsoBoardView.FromBattle(HudStage4Assert.EmptyBattle());
            HudStage4Assert.Eq("(0, 0) · Open", bare.TileAt(0, 0)!.HoverText, "Hud-INV-29 bare hover");
        });

        Test("Hud-INV-30 draw order and depth match IsoMath", () =>
        {
            var battle = HudStage4Assert.EmptyBattle(4, 3);
            battle.Status = "won";
            battle.PendingReaction = true;
            battle.PlayerTurn = false;
            var view = IsoBoardView.FromBattle(battle);
            HudStage4Assert.Eq("probe_map", view.MapId, "map id");
            HudStage4Assert.Eq("Probe Map", view.MapName, "map name");
            HudStage4Assert.Eq("won", view.Status, "status");
            HudStage4Assert.Eq("u1", view.CurrentUnitId, "current unit");
            HudStage4Assert.True(!view.PlayerTurn, "player turn copy");
            HudStage4Assert.True(view.PendingReaction, "pending reaction copy");
            HudStage4Assert.True(view.DrawOrder.SequenceEqual(IsoMath.DrawOrder(4, 3)), "draw order");
            foreach (var tile in view.Tiles)
                HudStage4Assert.Eq(IsoMath.Depth(tile.X, tile.Y), tile.Depth, $"depth {tile.X},{tile.Y}");
            HudStage4Assert.True(view.TileAt(9, 9) is null, "missing tile is null");
            HudStage4Assert.Eq(0, view.TileAt(0, 0)!.X, "TileAt first match");
        });

        Test("Hud-INV-31 terrain flags follow the terrain id", () =>
        {
            var battle = HudStage4Assert.EmptyBattle(5, 1);
            battle.Tiles[0].Terrain = "impassable";
            battle.Tiles[1].Terrain = "low_cover";
            battle.Tiles[2].Terrain = "high_cover";
            battle.Tiles[3].Terrain = "difficult";
            battle.Tiles[4].Terrain = "hazard";
            var view = IsoBoardView.FromBattle(battle);
            HudStage4Assert.True(view.TileAt(0, 0)!.Impassable && view.TileAt(0, 0)!.CoverLabel == "Wall", "wall");
            HudStage4Assert.True(view.TileAt(1, 0)!.HalfCover && !view.TileAt(1, 0)!.FullCover, "half");
            HudStage4Assert.True(view.TileAt(2, 0)!.FullCover && !view.TileAt(2, 0)!.HalfCover, "full");
            HudStage4Assert.True(view.TileAt(3, 0)!.Difficult, "difficult");
            HudStage4Assert.True(view.TileAt(4, 0)!.Hazard, "hazard");
            HudStage4Assert.True(!view.TileAt(0, 0)!.HalfCover, "wall is not half cover");
        });

        Test("Hud-INV-63 FromBattle does not change BattleView or its lists", () =>
        {
            var battle = HudStage4Assert.EmptyBattle();
            battle.Tiles[0].UnitId = "u1";
            battle.Tiles[0].Callsign = "Vale";
            battle.Tiles[0].Wounds = 6;
            battle.Tiles[0].Reachable = true;
            battle.Legend.Add("Half cover");
            battle.CombatLog.Add("Vale takes a turn.");
            battle.Actions.Add(new ShellBattleAction { Id = "attack", Label = "Attack" });
            var tilesBefore = battle.Tiles.ToArray();
            var legendBefore = battle.Legend.ToArray();
            var logBefore = battle.CombatLog.ToArray();
            var actionsBefore = battle.Actions.ToArray();
            var view = IsoBoardView.FromBattle(battle, reachable: [(0, 0)], attackableIds: ["u1"],
                ammo: new Dictionary<string, (int, int, bool)> { ["u1"] = (2, 6, false) }, hoverX: 0, hoverY: 0);
            HudStage4Assert.True(ReferenceEquals(tilesBefore[0], battle.Tiles[0]), "tile instance kept");
            HudStage4Assert.Eq(tilesBefore.Length, battle.Tiles.Count, "tile count");
            HudStage4Assert.True(legendBefore.SequenceEqual(battle.Legend), "legend");
            HudStage4Assert.True(logBefore.SequenceEqual(battle.CombatLog), "log");
            HudStage4Assert.True(actionsBefore.SequenceEqual(battle.Actions), "actions");
            HudStage4Assert.Eq("u1", battle.Tiles[0].UnitId, "unit id");
            HudStage4Assert.True(battle.Tiles[0].Reachable, "reachable flag");
            HudStage4Assert.True(!ReferenceEquals(view.Tiles[0], battle.Tiles[0]), "view owns new tiles");
            battle.Tiles[0].Callsign = "Changed";
            HudStage4Assert.Eq("Vale", view.Tiles[0].Callsign, "view copied callsign");
        });

        Test("Hud-INV-23 FromBattle rejects a null battle", () =>
        {
            HudStage4Assert.ThrowsNre(() => IsoBoardView.FromBattle(null!), "null battle");
        });

        return tests;
    }
}

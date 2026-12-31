using VesperInquest.Core;

static class IsoMathTests
{
    public static List<(string Name, Action Body)> RunAll()
    {
        var tests = new List<(string, Action)>();
        void Test(string name, Action body) => tests.Add((name, body));

        static void Eq<T>(T expected, T actual, string what = "")
        {
            if (!EqualityComparer<T>.Default.Equals(expected, actual))
                throw new InvalidOperationException($"{what} expected {expected}, got {actual}");
        }
        static void True(bool condition, string what = "")
        {
            if (!condition) throw new InvalidOperationException(what is { Length: > 0 } w ? w : "expected true");
        }
        static void Near(float expected, float actual, string what)
        {
            if (Math.Abs(expected - actual) > 0.001f)
                throw new InvalidOperationException($"{what} expected {expected}, got {actual}");
        }

        Test("iso origin tile sits at the origin", () =>
        {
            var p = IsoMath.TileToScreen(0, 0);
            Near(0f, p.X, "x");
            Near(0f, p.Y, "y");
        });

        Test("iso east and south steps match diamond axes", () =>
        {
            var east = IsoMath.TileToScreen(1, 0);
            Near(32f, east.X, "east x");
            Near(16f, east.Y, "east y");
            var south = IsoMath.TileToScreen(0, 1);
            Near(-32f, south.X, "south x");
            Near(16f, south.Y, "south y");
        });

        Test("iso screen-to-tile round-trips every warehouse tile centre", () =>
        {
            for (var y = 0; y < 12; y++)
            {
                for (var x = 0; x < 18; x++)
                {
                    var centre = IsoMath.TileToScreen(x, y);
                    True(IsoMath.TryScreenToTile(centre.X, centre.Y, 18, 12, out var px, out var py), $"missed centre {x},{y}");
                    Eq(x, px, $"x {x},{y}");
                    Eq(y, py, $"y {x},{y}");
                    True(IsoMath.ContainsDiamond(centre.X, centre.Y, x, y), $"centre not inside diamond {x},{y}");
                }
            }
        });

        Test("iso picking rejects points outside the board", () =>
        {
            True(!IsoMath.TryScreenToTile(4000f, 4000f, 18, 12, out _, out _), "far point picked a tile");
        });

        Test("iso depth sorts back-to-front for y-sort", () =>
        {
            Eq(0, IsoMath.Depth(0, 0));
            True(IsoMath.CompareDepth(0, 0, 1, 0) < 0, "east neighbour should draw later");
            True(IsoMath.CompareDepth(1, 0, 1, 1) < 0, "south neighbour should draw later");
            var order = IsoMath.DrawOrder(3, 2).ToList();
            Eq((0, 0), order[0]);
            Eq((2, 1), order[^1]);
            True(order.SequenceEqual(order.OrderBy(t => t.X + t.Y).ThenBy(t => t.X).ThenBy(t => t.Y)), "draw order drifted");
        });

        Test("iso camera clamp keeps the view on the board", () =>
        {
            var bounds = IsoMath.BoardBounds(18, 12);
            True(bounds.MaxX > bounds.MinX && bounds.MaxY > bounds.MinY, "empty board bounds");
            var clamped = IsoMath.ClampCamera(new IsoMath.Point(9000f, -9000f), 1f, 1280f, 720f, 18, 12);
            True(clamped.X < 9000f && clamped.Y > -9000f, "camera was not clamped");
            var boardCentre = new IsoMath.Point((bounds.MinX + bounds.MaxX) * 0.5f, (bounds.MinY + bounds.MaxY) * 0.5f);
            var kept = IsoMath.ClampCamera(boardCentre, 1.2f, 640f, 360f, 18, 12);
            Near(boardCentre.X, kept.X, "interior camera x");
            Near(boardCentre.Y, kept.Y, "interior camera y");
        });

        Test("iso board view-model marks cover, reach, and attackable foes", () =>
        {
            var shell = new GameShell(TestPaths.FindDataDir(), seed: 42, saveDirectory: Path.Combine(Path.GetTempPath(), "vesperinquest-iso-" + Guid.NewGuid().ToString("N")));
            shell.QuickSkirmish();
            True(shell.Screen == ShellScreen.Battle, "skirmish did not open");
            var battle = shell.Battle();
            var reachable = shell.ReachableMoveTiles();
            var attackable = shell.AttackableEnemyIds();
            var ammo = shell.UnitAmmo();
            var hover = battle.Tiles.First(tile => tile.UnitId == battle.CurrentUnitId);
            var view = IsoBoardView.FromBattle(battle, reachable, attackable, ammo, hover.X, hover.Y);
            Eq(battle.Width, view.Width);
            Eq(battle.Height, view.Height);
            Eq(battle.Tiles.Count, view.Tiles.Count);
            True(view.Tiles.Any(tile => tile.Impassable), "warehouse walls missing");
            True(view.Tiles.Any(tile => tile.HalfCover) || view.Tiles.Any(tile => tile.FullCover), "cover props missing");
            True(view.Tiles.Any(tile => tile.IsAlly && tile.UnitId is not null), "retinue tokens missing");
            True(view.Tiles.Any(tile => tile.IsFoe && tile.UnitId is not null), "enemy tokens missing");
            True(view.DrawOrder.Count == battle.Width * battle.Height, "draw order size");
            var hoverTile = view.TileAt(hover.X, hover.Y)!;
            True(hoverTile.Hover, "hover tile not marked");
            True(hoverTile.HoverText.Contains($"({hover.X}, {hover.Y})"), hoverTile.HoverText);
            True(hoverTile.HoverText.Contains(hoverTile.CoverLabel), hoverTile.HoverText);
            if (battle.PlayerTurn)
            {
                True(reachable.Count > 0, "player turn had no reachable tiles");
                True(view.Tiles.Any(tile => tile.Reachable), "view-model dropped reachable tiles");
            }
            Eq("Half cover", IsoBoardView.CoverLabel("low_cover", "Low Cover"));
            Eq("Full cover", IsoBoardView.CoverLabel("high_cover", "High Cover"));
        });

        Test("shell click-to-move spends half or full movement", () =>
        {
            var shell = new GameShell(TestPaths.FindDataDir(), seed: 7, saveDirectory: Path.Combine(Path.GetTempPath(), "vesperinquest-iso-move-" + Guid.NewGuid().ToString("N")));
            shell.QuickSkirmish();
            var guard = 0;
            while (shell.Screen == ShellScreen.Battle && shell.Encounter is { Status: "active" } && guard++ < 16)
            {
                if (shell.Battle().PendingReaction)
                    shell.ResolveReaction(shell.Battle().CanParry ? "parry" : "dodge");
                else if (!shell.Battle().PlayerTurn)
                    shell.StepAiUntilPlayer();
                else
                    break;
            }
            True(shell.Battle().PlayerTurn, "could not reach a player turn");
            var reachable = shell.ReachableMoveTiles();
            True(reachable.Count > 0, "no reachable tiles");
            var dest = reachable.First(tile =>
            {
                var occupant = shell.Encounter!.Board.UnitAt(tile.X, tile.Y);
                return occupant is null;
            });
            var actor = TacticalLoop.CurrentCombatant(shell.Encounter!)!;
            var beforeX = actor.X;
            var beforeY = actor.Y;
            var halves = actor.HalfActionsLeft;
            True(shell.TryMoveTo(dest.X, dest.Y), shell.LastError);
            actor = shell.Encounter!.Combatants[actor.Id];
            True(actor.X != beforeX || actor.Y != beforeY, "unit did not move");
            True(actor.HalfActionsLeft < halves, "move did not spend actions");
        });

        Test("label wrap hard-breaks a long word without repeating the previous chunk", () =>
        {
            static float Measure(string value) => value.Length;
            var lines = IsoLabelLayout.WrapLabel("Pier ABCDEFGHIJKLMNOP", 8, Measure);
            True(lines.Count >= 3, string.Join("|", lines));
            Eq("Pier", lines[0]);
            True(lines.Skip(1).All(line => line.Length <= 8), string.Join("|", lines));
            Eq("ABCDEFGHIJKLMNOP", string.Concat(lines.Skip(1)));
            True(lines.Skip(1).All(line => !line.StartsWith("Pier", StringComparison.Ordinal)), string.Join("|", lines));
        });

        return tests;
    }
}

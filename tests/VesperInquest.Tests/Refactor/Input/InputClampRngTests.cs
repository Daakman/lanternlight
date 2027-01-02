using VesperInquest.Core;

/// <summary>Camera clamp math and RNG silence. Pins Input-INV-26, 27, 33.</summary>
static class InputClampRngTests
{
    public static List<(string Name, Action Body)> RunAll()
    {
        var tests = new List<(string, Action)>();
        void Test(string name, Action body) => tests.Add((name, body));

        Test("Input-INV-26 ClampCamera uses default tile 64x32 and padding 48", () =>
        {
            var bounds = IsoMath.BoardBounds(18, 12);
            InputTestKit.Near(-384f, bounds.MinX, "min x");
            InputTestKit.Near(-16f, bounds.MinY, "min y");
            InputTestKit.Near(576f, bounds.MaxX, "max x");
            InputTestKit.Near(464f, bounds.MaxY, "max y");
            var explicitDefaults = IsoMath.ClampCamera(
                new IsoMath.Point(9000f, -9000f), 1.85f, 1280f, 720f, 18, 12, 64f, 32f, 48f);
            var implicitDefaults = IsoMath.ClampCamera(
                new IsoMath.Point(9000f, -9000f), 1.85f, 1280f, 720f, 18, 12);
            InputTestKit.Near(explicitDefaults.X, implicitDefaults.X, "default tile/padding x");
            InputTestKit.Near(explicitDefaults.Y, implicitDefaults.Y, "default tile/padding y");
            InputTestKit.Near(278.05405f, implicitDefaults.X, "far clamp x at 1.85", 0.0002f);
            InputTestKit.Near(130.59459f, implicitDefaults.Y, "far clamp y at 1.85", 0.0002f);
        });

        Test("Input-INV-27 padded board smaller than the view centres the camera", () =>
        {
            foreach (var zoom in new[] { 0.55f, 1f })
            {
                var clamped = IsoMath.ClampCamera(new IsoMath.Point(9000f, -9000f), zoom, 1280f, 720f, 18, 12);
                InputTestKit.Near(96f, clamped.X, $"centre x zoom {zoom}");
                InputTestKit.Near(224f, clamped.Y, $"centre y zoom {zoom}");
            }
            var tiny = IsoMath.ClampCamera(new IsoMath.Point(0f, 0f), 1f, 1280f, 720f, 2, 2);
            InputTestKit.Near(0f, tiny.X, "2x2 centre x");
            InputTestKit.Near(16f, tiny.Y, "2x2 centre y");
            var bounds = IsoMath.BoardBounds(2, 2);
            InputTestKit.Near(-64f, bounds.MinX, "2x2 min x");
            InputTestKit.Near(64f, bounds.MaxX, "2x2 max x");
            InputTestKit.Near(-16f, bounds.MinY, "2x2 min y");
            InputTestKit.Near(48f, bounds.MaxY, "2x2 max y");
        });

        Test("Input-INV-26 zoom 1.5 far clamp matches the live camera formula", () =>
        {
            var clamped = IsoMath.ClampCamera(new IsoMath.Point(9000f, -9000f), 1.5f, 1280f, 720f, 18, 12);
            InputTestKit.Near(197.33334f, clamped.X, "1.5x far x", 0.0002f);
            InputTestKit.Near(176f, clamped.Y, "1.5x far y");
            var kept = IsoMath.ClampCamera(new IsoMath.Point(96f, 224f), 1.5f, 1280f, 720f, 18, 12);
            InputTestKit.Near(96f, kept.X, "1.5x keep x");
            InputTestKit.Near(224f, kept.Y, "1.5x keep y");
        });

        Test("Input-INV-33 combat and explore picks draw no shell RNG", () =>
        {
            var data = TestPaths.FindDataDir();
            var save = Path.Combine(Path.GetTempPath(), "vesper-input-rng-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(save);
            try
            {
                static int[] RollOmen(GameShell shell)
                {
                    shell.StartNewCampaign();
                    shell.SetCharGenName("Acolyte Vale");
                    InputTestKit.True(shell.AdvanceCharGen(), "name");
                    shell.SelectHomeworld("lantern_archive");
                    InputTestKit.True(shell.AdvanceCharGen(), "homeworld");
                    shell.SelectBackground("archive_copyist");
                    InputTestKit.True(shell.AdvanceCharGen(), "background");
                    shell.SelectCareer("case_scribe");
                    InputTestKit.True(shell.AdvanceCharGen(), "career");
                    shell.SetStatMode("rolled");
                    shell.RollCharacteristics();
                    var rolled = shell.CharGenScreen();
                    InputTestKit.True(shell.AdvanceCharGen(), "stats");
                    var picks = shell.CharGenScreen();
                    shell.SelectSkill(picks.Skills[0].Id);
                    shell.SelectTalent(picks.Talents[0].Id);
                    InputTestKit.True(shell.AdvanceCharGen(), "skills");
                    shell.RollOmenPackage();
                    var omen = shell.CharGenScreen();
                    return
                    [
                        omen.WoundsRoll ?? -1,
                        omen.SparksRoll ?? -1,
                        omen.OmenRoll ?? -1,
                        rolled.Characteristics["mel"],
                    ];
                }

                var control = new GameShell(data, seed: 42, saveDirectory: save);
                var expected = RollOmen(control);

                var probedSave = save + "-probed";
                Directory.CreateDirectory(probedSave);
                var probed = new GameShell(data, seed: 42, saveDirectory: probedSave);
                var view = InputTestKit.StudyView();
                for (var y = 0; y < view.Height; y++)
                {
                    for (var x = 0; x < view.Width; x++)
                    {
                        var centre = IsoMath.TileToScreen(x, y);
                        IsoMath.TryScreenToTile(centre.X, centre.Y, 18, 12, out _, out _);
                        IsoMath.ClampCamera(new IsoMath.Point(centre.X, centre.Y), 1.5f, 1280f, 720f, 18, 12);
                        _ = IsoRoomCatalog.PickExplore(centre.X, centre.Y, view);
                        _ = IsoRoomCatalog.PickExplore(centre.X, centre.Y - 20f, view);
                    }
                }
                var actual = RollOmen(probed);
                InputTestKit.Eq(expected.Length, actual.Length, "roll vector length");
                for (var i = 0; i < expected.Length; i++)
                    InputTestKit.Eq(expected[i], actual[i], "rng draw " + i);
                InputTestKit.True(expected[0] is >= 1 and <= 100, "wounds roll range");
                InputTestKit.Eq(42, probed.Seed, "seed");
            }
            finally
            {
                try { Directory.Delete(save, true); } catch (IOException) { }
                try { Directory.Delete(save + "-probed", true); } catch (IOException) { }
            }
        });

        return tests;
    }
}

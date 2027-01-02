using System.Text.Json;
using VesperInquest.Core;

/// <summary>
/// Exploration tokens must let the player tell NPCs apart at a glance:
/// every NPC in <c>data/iso_rooms.json</c> gets a stable, distinct body
/// colour that is not the retinue green and is light enough to read
/// against the dark floors. This pins <see cref="IsoRoomCatalog.NpcBodyColor"/>
/// against the real data so a new NPC without a curated colour fails here.
/// </summary>
static class NpcTokenColorTests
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

        List<(string Id, string Name)> AllNpcs()
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(TestPaths.FindDataDir(), "iso_rooms.json")));
            var npcs = new List<(string, string)>();
            foreach (var room in doc.RootElement.GetProperty("rooms").EnumerateArray())
            {
                if (!room.TryGetProperty("npcs", out var list)) continue;
                foreach (var npc in list.EnumerateArray())
                    npcs.Add((npc.GetProperty("id").GetString()!, npc.GetProperty("name").GetString()!));
            }
            return npcs;
        }

        static double Luminance(string hex)
        {
            double channel(int offset) => Convert.ToInt32(hex.Substring(offset, 2), 16) / 255.0;
            return 0.2126 * channel(0) + 0.7152 * channel(2) + 0.0722 * channel(4);
        }

        Test("every NPC in iso_rooms.json has a unique name", () =>
        {
            var names = AllNpcs().Select(npc => npc.Name).ToList();
            True(names.Count > 0, "no NPCs found in iso_rooms.json");
            Eq(names.Count, names.Distinct(StringComparer.Ordinal).Count(), "duplicate NPC name: " + string.Join(", ", names.GroupBy(n => n).Where(g => g.Count() > 1).Select(g => g.Key)));
        });

        Test("every NPC gets a distinct body colour, none is retinue green", () =>
        {
            var npcs = AllNpcs();
            var colours = npcs.Select(npc => IsoRoomCatalog.NpcBodyColor(npc.Id, npc.Name)).ToList();
            Eq(npcs.Count, colours.Distinct(StringComparer.OrdinalIgnoreCase).Count(),
                "duplicate NPC body colour: " + string.Join(", ", colours.GroupBy(c => c, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1).Select(g => g.Key)));
            True(!colours.Contains(IsoRoomCatalog.RetinueBodyColorHex, StringComparer.OrdinalIgnoreCase),
                "an NPC body colour equals the retinue colour");
        });

        Test("NPC body colours are stable and readable against dark floors", () =>
        {
            foreach (var npc in AllNpcs())
            {
                var first = IsoRoomCatalog.NpcBodyColor(npc.Id, npc.Name);
                Eq(first, IsoRoomCatalog.NpcBodyColor(npc.Id, npc.Name), "colour not stable for " + npc.Name);
                True(Luminance(first) >= 0.30, $"NPC {npc.Name} colour {first} too dark against the floor");
                var trim = IsoRoomCatalog.NpcTrimColor(first);
                True(!string.Equals(trim, first, StringComparison.OrdinalIgnoreCase), "trim equals body for " + npc.Name);
                True(Luminance(trim) > Luminance(first), "trim not lighter than body for " + npc.Name);
            }
        });

        Test("unknown NPCs fall back deterministically and stay off retinue green", () =>
        {
            var first = IsoRoomCatalog.NpcBodyColor("newcomer", "Newcomer Test");
            Eq(first, IsoRoomCatalog.NpcBodyColor("newcomer", "Newcomer Test"), "fallback colour not stable");
            True(!string.Equals(first, IsoRoomCatalog.RetinueBodyColorHex, StringComparison.OrdinalIgnoreCase), "fallback colour is retinue green");
            True(first.Length == 6, "fallback colour is not a six-digit hex: " + first);
        });

        return tests;
    }
}

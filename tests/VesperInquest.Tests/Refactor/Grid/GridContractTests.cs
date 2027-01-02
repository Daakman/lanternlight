using System.Reflection;
using VesperInquest.Core;

static class GridContractTests
{
    public static List<(string Name, Action Body)> RunAll()
    {
        var tests = new List<(string, Action)>();
        void Test(string name, Action body) => tests.Add((name, body));

        Test("Grid Stage4 Grid-INV-01 Core assembly has no Godot reference", () =>
        {
            var names = typeof(IsoMath).Assembly.GetReferencedAssemblies().Select(a => a.Name ?? "").ToList();
            GridTestSupport.True(names.All(n => !n.Contains("Godot", StringComparison.OrdinalIgnoreCase)),
                "Core referenced Godot: " + string.Join(",", names));
            GridTestSupport.Eq("VesperInquest.Core", typeof(TacticalGrid).Assembly.GetName().Name);
            GridTestSupport.Eq("VesperInquest.Core", typeof(IsoRoomCatalog).Namespace);
        });

        Test("Grid Stage4 Grid-INV-02 Grid-INV-52 public Grid methods take no IRng", () =>
        {
            Type[] surfaces =
            [
                typeof(TacticalGrid), typeof(TacticalBoard), typeof(GridUnit), typeof(IsoMath),
                typeof(IsoExploreMove), typeof(IsoRoomCatalog), typeof(ExplorePickDecider),
            ];
            foreach (var type in surfaces)
            {
                foreach (var method in type.GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly))
                {
                    foreach (var parameter in method.GetParameters())
                    {
                        GridTestSupport.True(parameter.ParameterType != typeof(IRng),
                            $"{type.Name}.{method.Name} takes IRng");
                    }
                }
            }
            var a = IsoRoomCatalog.GenerateFallback("ash_ledger", "unbound_scene", "An Unbound Chamber");
            var b = IsoRoomCatalog.GenerateFallback("ash_ledger", "unbound_scene", "An Unbound Chamber");
            GridTestSupport.Eq(a.Width, b.Width);
            GridTestSupport.Eq(a.Height, b.Height);
            GridTestSupport.Eq(a.Props.Count, b.Props.Count);
            GridTestSupport.Eq(IsoRoomCatalog.NpcBodyColor("ghost", "Unknown Shade"),
                IsoRoomCatalog.NpcBodyColor("ghost", "Unknown Shade"));
        });

        Test("Grid Stage4 Grid-INV-54 TacticalGridException keeps code and message", () =>
        {
            var ex = new TacticalGridException("blocked", "destination (2, 1) is blocked");
            GridTestSupport.Eq("blocked", ex.Code);
            GridTestSupport.Eq("destination (2, 1) is blocked", ex.Message);
            GridTestSupport.True(ex is InvalidOperationException, "exception base type");
            GridTestSupport.ThrowsCode(
                () => TacticalGrid.Require(false, "invalid_payload", "tactical_maps.json must be an object"),
                "invalid_payload", "tactical_maps.json must be an object");
        });

        return tests;
    }
}

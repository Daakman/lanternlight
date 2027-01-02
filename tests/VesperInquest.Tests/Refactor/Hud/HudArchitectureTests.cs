using System.Reflection;
using VesperInquest.Core;

static class HudArchitectureTests
{
    public static List<(string Name, Action Body)> RunAll()
    {
        var tests = new List<(string, Action)>();
        void Test(string name, Action body) => tests.Add((name, body));

        Test("Hud-INV-01 Core assembly has no Godot reference", () =>
        {
            var refs = typeof(IsoLabelLayout).Assembly.GetReferencedAssemblies()
                .Select(name => name.Name ?? "")
                .ToArray();
            HudStage4Assert.True(refs.All(name =>
                    !name.Contains("Godot", StringComparison.OrdinalIgnoreCase)),
                "Core referenced Godot: " + string.Join(",", refs));
            HudStage4Assert.True(refs.Contains("System.Runtime") || refs.Length > 0, "Core assembly refs missing");
        });

        Test("Hud-INV-02 Hud Core public signatures never take GameShell", () =>
        {
            Type[] hudTypes =
            [
                typeof(IsoScreenRect), typeof(IsoLabelLayout), typeof(AmmoPip), typeof(AmmoDisplay),
                typeof(AmmoDisplayLayout), typeof(IsoBoardTile), typeof(IsoBoardView),
            ];
            foreach (var type in hudTypes)
            {
                foreach (var method in type.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly))
                {
                    HudStage4Assert.True(method.GetParameters().All(p => p.ParameterType != typeof(GameShell)),
                        type.Name + "." + method.Name + " takes GameShell");
                    HudStage4Assert.True(method.ReturnType != typeof(GameShell),
                        type.Name + "." + method.Name + " returns GameShell");
                }
            }
        });

        Test("Hud-INV-03 Hud Core public methods take no IRng and draw nothing", () =>
        {
            Type[] hudTypes =
            [
                typeof(IsoLabelLayout), typeof(AmmoDisplayLayout), typeof(IsoBoardView),
            ];
            foreach (var type in hudTypes)
            {
                foreach (var method in type.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly))
                {
                    HudStage4Assert.True(method.GetParameters().All(p => p.ParameterType != typeof(IRng)),
                        type.Name + "." + method.Name + " takes IRng");
                }
            }

            var first = AmmoDisplayLayout.Layout(5, 8);
            var second = AmmoDisplayLayout.Layout(5, 8);
            HudStage4Assert.Eq(first.Pips.Count, second.Pips.Count, "ammo layout pip count");
            HudStage4Assert.Near(first.Pips[0].X, second.Pips[0].X, "ammo layout is pure");
            var widthA = IsoLabelLayout.EstimateTextWidth("Retinue", 12);
            var widthB = IsoLabelLayout.EstimateTextWidth("Retinue", 12);
            HudStage4Assert.Near(widthA, widthB, "estimate width is pure");
        });

        Test("Hud-INV-62 surviving public Hud type names stay available", () =>
        {
            HudStage4Assert.Eq("AmmoDisplayLayout", typeof(AmmoDisplayLayout).Name, "AmmoDisplayLayout");
            HudStage4Assert.Eq("AmmoDisplay", typeof(AmmoDisplay).Name, "AmmoDisplay");
            HudStage4Assert.Eq("AmmoPip", typeof(AmmoPip).Name, "AmmoPip");
            HudStage4Assert.Eq("IsoBoardView", typeof(IsoBoardView).Name, "IsoBoardView");
            HudStage4Assert.Eq("IsoBoardTile", typeof(IsoBoardTile).Name, "IsoBoardTile");
            HudStage4Assert.Eq("IsoLabelLayout", typeof(IsoLabelLayout).Name, "IsoLabelLayout");
            HudStage4Assert.Eq("IsoScreenRect", typeof(IsoScreenRect).Name, "IsoScreenRect");
            HudStage4Assert.Eq("VesperInquest.Core", typeof(IsoBoardView).Namespace, "IsoBoardView namespace");
        });

        Test("Hud-INV-04 EstimateTextWidth rejects a null string", () =>
        {
            HudStage4Assert.ThrowsNre(() => IsoLabelLayout.EstimateTextWidth(null!, 12), "null estimate text");
        });

        return tests;
    }
}

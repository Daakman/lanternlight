using Godot;
using System;
using System.Collections.Generic;
using System.Threading.Tasks;

/// <summary>Headless Hud characterization suite. Exit 0 = all passed.</summary>
public partial class HudRefactorSuite : Control
{
    public override async void _Ready()
    {
        GetWindow().ContentScaleMode = Window.ContentScaleModeEnum.Disabled;
        var tests = new List<(string Name, Func<HudRefactorSuite, Task> Body)>();
        tests.AddRange(HudGodotCombatTests.All());
        tests.AddRange(HudGodotExploreTests.All());
        tests.AddRange(HudGodotLayoutTests.All());
        tests.AddRange(HudGodotWidgetTests.All());

        var failures = 0;
        foreach (var (name, body) in tests)
        {
            try
            {
                await body(this);
                GD.Print("PASS " + name);
            }
            catch (Exception ex)
            {
                failures++;
                GD.Print("FAIL " + name + ": " + ex.Message);
            }
        }

        if (failures == 0)
        {
            GD.Print($"HUD SUITE ALL {tests.Count} TESTS PASSED");
            GetTree().Quit(0);
        }
        else
        {
            GD.Print($"HUD SUITE FAILED: {failures}/{tests.Count}");
            GetTree().Quit(1);
        }
    }

    public async Task Frames(int n = 2)
    {
        for (var i = 0; i < n; i++)
            await new SignalAwaiter(GetTree(), SceneTree.SignalName.ProcessFrame, this);
    }

    public async Task Resize(int width, int height)
    {
        var window = GetWindow();
        window.ContentScaleMode = Window.ContentScaleModeEnum.Disabled;
        window.Size = new Vector2I(width, height);
        DisplayServer.WindowSetSize(new Vector2I(width, height));
        await Frames(4);
    }

    public async Task<CombatHud2D> MountCombat()
    {
        var hud = new CombatHud2D { Name = "CombatHud2D" };
        AddChild(hud);
        await Frames(3);
        return hud;
    }

    public async Task<ExplorationHud2D> MountExplore()
    {
        var hud = new ExplorationHud2D { Name = "ExplorationHud2D" };
        AddChild(hud);
        await Frames(3);
        return hud;
    }

    public void Unmount(Node node)
    {
        node.GetParent()?.RemoveChild(node);
        node.Free();
    }
}

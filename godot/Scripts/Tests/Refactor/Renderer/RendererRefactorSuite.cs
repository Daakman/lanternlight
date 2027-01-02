using Godot;
using System;
using System.Collections.Generic;
using System.Threading.Tasks;

/// <summary>Headless Renderer characterization suite. Exit 0 when every
/// case passes. Run: godot --headless --path godot res://Tests/Refactor/Renderer/RendererRefactorSuite.tscn</summary>
public partial class RendererRefactorSuite : Control
{
    public override async void _Ready()
    {
        var cases = new List<(string Name, Func<Task> Run)>
        {
            ("lifecycle seed visibility titles", Lifecycle),
            ("seed tables INV-06 INV-07", SeedTables),
            ("battle board geometry y-sort resolutions", BattleGeometry),
            ("combat intro clicks hotbar unit status", Combat),
            ("explore geometry labels picks", ExploreGeometry),
            ("explore walk dialogue hub", ExploreFlow),
            ("shell differences B29 B31 titles", ShellDiff),
            ("chargen save slots overlay", Overlay),
        };
        var failures = 0;
        foreach (var (name, run) in cases)
        {
            try
            {
                await run();
                GD.Print("RENDERER SUITE OK: " + name);
            }
            catch (Exception ex)
            {
                failures++;
                GD.Print("RENDERER SUITE FAIL: " + name + ": " + ex.Message);
            }
        }
        if (failures == 0)
        {
            GD.Print("RENDERER SUITE ALL PASSED: " + cases.Count);
            GetTree().Quit(0);
        }
        else
        {
            GD.Print($"RENDERER SUITE FAILED: {failures}/{cases.Count}");
            GetTree().Quit(1);
        }
    }

    async Task Lifecycle()
    {
        using var h = await RendererHarness.BootGame2D(this);
        await RendererLifecycleTests.Run(h);
    }

    async Task SeedTables() => await RendererLifecycleTests.SeedTables(this);

    async Task BattleGeometry()
    {
        using var h = await RendererHarness.BootGame2D(this);
        h.Shell.QuickSkirmish();
        h.Ui.Refresh();
        await h.Frames(2);
        await RendererBoardTests.BattleGeometry(h);
    }

    async Task Combat()
    {
        using var h = await RendererHarness.BootGame2D(this);
        h.Shell.QuickSkirmish();
        h.Ui.Refresh();
        await h.Frames(2);
        await RendererCombatTests.Run(h);
    }

    async Task ExploreGeometry()
    {
        using var h = await RendererHarness.BootGame2D(this);
        await RendererBoardTests.ExploreGeometry(h);
    }

    async Task ExploreFlow()
    {
        using var h = await RendererHarness.BootGame2D(this);
        await h.EnterCase();
        await RendererExploreTests.Run(h);
    }

    async Task ShellDiff() => await RendererShellTests.Run(this);

    async Task Overlay()
    {
        using var h = await RendererHarness.BootGame2D(this);
        await RendererOverlayTests.ChargenAndSave(h);
        await RendererShellTests.SaveSlots(h);
        await RendererOverlayTests.SparksLayer(h);
        await RendererOverlayTests.ConfrontationPresentation(h);
    }
}

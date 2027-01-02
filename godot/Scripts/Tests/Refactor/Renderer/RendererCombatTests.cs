using Godot;
using VesperInquest.Core;
using System.Linq;
using System.Threading.Tasks;

/// <summary>Battle click interpretation, intro modal, hotbar, UnitStatus.</summary>
static class RendererCombatTests
{
    public static async Task Run(RendererHarness h)
    {
        var ui = h.Ui;
        RendererAssert.True(ui.BattleIntroVisible, "intro before confirm");
        var before = h.Shell.Battle().Tiles.Where(t => t.UnitId is not null)
            .Select(t => (t.UnitId, t.X, t.Y)).OrderBy(t => t.UnitId).ToArray();
        ui.ClickBoardTile(8, 1);
        await h.Frames(1);
        var after = h.Shell.Battle().Tiles.Where(t => t.UnitId is not null)
            .Select(t => (t.UnitId, t.X, t.Y)).OrderBy(t => t.UnitId).ToArray();
        RendererAssert.Eq(before.Length, after.Length, "preserved bug B42, fix later: token count");
        for (var i = 0; i < before.Length; i++)
        {
            RendererAssert.Eq(before[i].UnitId, after[i].UnitId, "B42 unit");
            RendererAssert.Eq(before[i].X, after[i].X, "preserved bug B42, fix later: click ignored X");
            RendererAssert.Eq(before[i].Y, after[i].Y, "preserved bug B42, fix later: click ignored Y");
        }
        RendererAssert.True(ui.BattleIntroVisible, "Renderer-INV-14 intro still up");

        await h.ConfirmIntro();
        RendererAssert.True(h.Shell.Battle().PlayerTurn || h.Shell.Battle().PendingReaction || h.Shell.Battle().Status != "active",
            "Renderer-INV-22 RenderBattle advanced AI or player turn");

        var foe = h.Shell.Battle().Tiles.First(t => t.IsFoe && t.UnitId is not null);
        ui.ClickBoardTile(foe.X, foe.Y);
        await h.Frames(1);
        RendererAssert.Eq(foe.UnitId, h.Shell.SelectedTargetId, "Renderer-INV-15/19 foe click SelectTarget");

        ui.PressHotbar("focus_power");
        RendererAssert.True(ui.PowerPickerOpen, "Renderer-INV-18/58 focus_power opens picker");
        ui.PressHotbar("focus_power");
        RendererAssert.True(!ui.PowerPickerOpen, "Renderer-INV-18 focus_power closes picker");
        ui.PressHotbar("cancel_power_picker");
        RendererAssert.True(!ui.PowerPickerOpen, "cancel picker");
        ui.PressHotbar("not_a_real_action");
        RendererAssert.Eq(ShellScreen.Battle, h.Shell.Screen, "unknown hotbar stays in battle");

        var current = h.Shell.Encounter!.Combatants[h.Shell.Battle().CurrentUnitId];
        current.Conditions.Clear();
        current.Conditions.Add("stunned");
        current.Conditions.Add("bleeding");
        current.Jammed = true;
        current.Fatigue = 0;
        ui.Refresh();
        await h.Frames(1);
        if (ui.BattleIntroVisible)
            await h.ConfirmIntro();
        var hud = string.Join("\n", h.VisibleTexts());
        RendererAssert.True(hud.Contains("Stunned, Blood Loss, Jammed", StringComparison.Ordinal),
            "preserved bug B44, fix later: UnitStatus join order; hud=" + hud);

        current.Conditions.Clear();
        current.Jammed = false;
        current.Wounds = 0;
        ui.Refresh();
        await h.Frames(1);
        if (ui.BattleIntroVisible)
            await h.ConfirmIntro();
        hud = string.Join("\n", h.VisibleTexts());
        RendererAssert.True(hud.Contains("Downed", StringComparison.Ordinal),
            "Renderer-INV-20 Wounds<=0 adds Downed");

        var encounter = h.Shell.Encounter!;
        var playerTurn = h.Shell.Battle().PlayerTurn;
        if (playerTurn && h.Shell.Battle().Status == "active" && !h.Shell.Battle().PendingReaction)
        {
            h.Shell.EndTurn();
            ui.Refresh();
            await h.Frames(1);
            var battle = h.Shell.Battle();
            if (!battle.PlayerTurn && !battle.PendingReaction && battle.Status == "active")
            {
                ui._Process(0.016);
                await h.Frames(1);
                RendererAssert.True(h.Shell.Battle().PlayerTurn || h.Shell.Battle().PendingReaction || h.Shell.Battle().Status != "active",
                    "Renderer-INV-21 _Process steps AI");
            }
        }
        _ = encounter;
    }
}

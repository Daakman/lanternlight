using Godot;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

static class HudGodotExploreTests
{
    public static List<(string Name, Func<HudRefactorSuite, Task> Body)> All() =>
    [
        ("Hud-INV-44 Hud-INV-46 B45 explore layer root ignore and top-bar wrap off", LayerAndWrap),
        ("Hud-INV-45 outcome drawer stays Ignore when shown or hidden", OutcomeIgnore),
        ("Hud-INV-47 Hud-INV-48 notice Ignore and HideAllTransient leaves notice", NoticeAndTransient),
        ("Hud-INV-49 BindChrome writes location only when non-empty", BindChrome),
        ("Hud-INV-68 popup width height and clamps", PopupPlacement),
        ("Hud-INV-69 Hud-INV-70 notice band and outcome drawer offsets", NoticeAndOutcomeLayout),
    ];

    static async Task LayerAndWrap(HudRefactorSuite suite)
    {
        var hud = await suite.MountExplore();
        try
        {
            HudGodotAssert.Eq(11, hud.Layer, "Hud-INV-46 layer");
            var root = hud.GetNode<Control>("ExploreHudRoot");
            HudGodotAssert.Eq(Control.MouseFilterEnum.Ignore, root.MouseFilter, "Hud-INV-46 root ignore");
            var location = HudGodotAssert.LabelByText(hud, "Vesper Inquest");
            HudGodotAssert.Eq(TextServer.AutowrapMode.Off, location.AutowrapMode, "preserved bug B45, fix later: location wrap");
            hud.BindChrome("A very long exploration location title that will not wrap", "Status line");
            await suite.Frames(2);
            var status = HudGodotAssert.LabelByText(hud, "Status line");
            HudGodotAssert.Eq(TextServer.AutowrapMode.Off, status.AutowrapMode, "preserved bug B45, fix later: status wrap");
            HudGodotAssert.Eq(TextServer.AutowrapMode.Off,
                HudGodotAssert.LabelByText(hud, "A very long exploration location title that will not wrap").AutowrapMode,
                "preserved bug B45, fix later");
        }
        finally { suite.Unmount(hud); }
    }

    static async Task OutcomeIgnore(HudRefactorSuite suite)
    {
        var hud = await suite.MountExplore();
        try
        {
            hud.SetOutcomeVisible(true);
            await suite.Frames(2);
            HudGodotAssert.True(hud.OutcomeVisible, "outcome shown");
            var outcome = OutcomePanel(hud);
            HudGodotAssert.Eq(Control.MouseFilterEnum.Ignore, outcome.MouseFilter, "Hud-INV-45 visible ignore");
            hud.SetOutcomeVisible(false);
            await suite.Frames(1);
            HudGodotAssert.True(!hud.OutcomeVisible, "outcome hidden");
            HudGodotAssert.Eq(Control.MouseFilterEnum.Ignore, outcome.MouseFilter, "Hud-INV-45 hidden ignore");
            HudGodotAssert.Eq(new Rect2(), hud.OutcomeRect, "hidden outcome rect empty");
        }
        finally { suite.Unmount(hud); }
    }

    static async Task NoticeAndTransient(HudRefactorSuite suite)
    {
        var hud = await suite.MountExplore();
        try
        {
            hud.ShowNotice("Arrival at the study");
            hud.SetJournalVisible(true);
            hud.SetConversationVisible(true);
            hud.ShowPopup(new Vector2(40, 200), new Vector2(1280, 720));
            hud.SetRerollRecoverVisible(true);
            await suite.Frames(2);
            HudGodotAssert.True(hud.NoticeVisible, "notice visible");
            HudGodotAssert.Eq("Arrival at the study", hud.NoticeText, "notice text");
            var notice = hud.GetNode<PanelContainer>("ExploreHudRoot/ExploreNotice");
            HudGodotAssert.Eq(Control.MouseFilterEnum.Ignore, notice.MouseFilter, "Hud-INV-47 notice ignore");
            var dismiss = HudGodotAssert.ButtonByText(hud, "Dismiss");
            HudGodotAssert.Eq(Control.MouseFilterEnum.Stop, dismiss.MouseFilter, "dismiss keeps Stop");
            var noticeRow = dismiss.GetParent();
            HudGodotAssert.Eq(0, dismiss.GetIndex(), "Hud-INV-47 dismiss sits left");
            HudGodotAssert.True(noticeRow.GetChild(1) is Label, "notice label follows dismiss");
            hud.HideAllTransient();
            await suite.Frames(1);
            HudGodotAssert.True(hud.NoticeVisible, "Hud-INV-48 notice survived HideAllTransient");
            HudGodotAssert.Eq("Arrival at the study", hud.NoticeText, "notice text kept");
            HudGodotAssert.True(!hud.JournalVisible && !hud.ConversationVisible && !hud.PopupVisible && !hud.RerollRecoverVisible,
                "transient flags cleared");
            hud.HideNotice();
            HudGodotAssert.True(!hud.NoticeVisible, "HideNotice");
            HudGodotAssert.Eq("", hud.NoticeText, "hidden notice text empty");
        }
        finally { suite.Unmount(hud); }
    }

    static async Task BindChrome(HudRefactorSuite suite)
    {
        var hud = await suite.MountExplore();
        try
        {
            hud.BindChrome("Magister's Study", "Quiet");
            await suite.Frames(1);
            HudGodotAssert.Eq("Magister's Study", HudGodotAssert.LabelByText(hud, "Magister's Study").Text, "location written");
            hud.BindChrome("", "Cleared");
            await suite.Frames(1);
            HudGodotAssert.Eq("Magister's Study", HudGodotAssert.LabelByText(hud, "Magister's Study").Text,
                "Hud-INV-49 empty location kept title");
            HudGodotAssert.Eq("Cleared", HudGodotAssert.LabelByText(hud, "Cleared").Text, "status overwritten");
            hud.BindChrome("Pier Nine", "");
            await suite.Frames(1);
            HudGodotAssert.Eq("Pier Nine", HudGodotAssert.LabelByText(hud, "Pier Nine").Text, "new location");
            HudGodotAssert.True(HudGodotAssert.Labels(hud).Any(label => label.Text == ""), "empty status cleared");
        }
        finally { suite.Unmount(hud); }
    }

    static async Task PopupPlacement(HudRefactorSuite suite)
    {
        var hud = await suite.MountExplore();
        try
        {
            await suite.Resize(1280, 720);
            hud.PopupBody.AddChild(new Label { Text = "Inspect" });
            hud.PopupBody.AddChild(new Button { Text = "Close" });
            var view = hud.GetViewport().GetVisibleRect().Size;
            HudGodotAssert.Near(1280f, view.X, "popup viewport width");
            hud.ShowPopup(new Vector2(40, 200), view);
            await suite.Frames(2);
            HudGodotAssert.True(hud.PopupVisible, "popup shown");
            var popup = PopupPanel(hud);
            HudGodotAssert.Near(260f, popup.Size.X, "Hud-INV-68 width");
            var expectedHeight = Math.Max(88f, 36f + 2 * 34f);
            HudGodotAssert.Near(expectedHeight, popup.Size.Y, "Hud-INV-68 height");
            HudGodotAssert.Near(52f, popup.Position.X, "Hud-INV-68 x = point+12");
            HudGodotAssert.True(hud.PopupContains(popup.Position + popup.Size * 0.5f), "popup contains centre");
            hud.ShowPopup(new Vector2(view.X - 4f, 200f), view);
            await suite.Frames(1);
            HudGodotAssert.Near(Math.Max(8f, view.X - 260f - 8f), popup.Position.X, "Hud-INV-68 x clamp");
            hud.DismissPopup();
            HudGodotAssert.True(!hud.PopupVisible, "dismiss hid popup");
            hud.DismissPopup();
            HudGodotAssert.True(!hud.PopupVisible, "dismiss while hidden is a no-op");
        }
        finally { suite.Unmount(hud); }
    }

    static async Task NoticeAndOutcomeLayout(HudRefactorSuite suite)
    {
        var hud = await suite.MountExplore();
        try
        {
            await suite.Resize(1280, 720);
            hud.ShowNotice("Hi");
            hud.SetOutcomeVisible(true);
            await suite.Frames(3);
            var notice = hud.GetNode<PanelContainer>("ExploreHudRoot/ExploreNotice");
            HudGodotAssert.Near(40f, notice.OffsetBottom - notice.OffsetTop, "Hud-INV-69 short band");
            HudGodotAssert.Near(60f, notice.OffsetTop, "notice top");
            var view = hud.GetViewport().GetVisibleRect().Size;
            var half = Math.Min(420f, view.X * 0.42f);
            var outcome = OutcomePanel(hud);
            HudGodotAssert.Near(-half, outcome.OffsetLeft, "Hud-INV-70 left");
            HudGodotAssert.Near(half, outcome.OffsetRight, "Hud-INV-70 right");
            HudGodotAssert.Near(-248f, outcome.OffsetTop, "Hud-INV-70 top");
            HudGodotAssert.Near(-56f, outcome.OffsetBottom, "Hud-INV-70 bottom");
            hud.ShowNotice(new string('A', 200));
            await suite.Resize(390, 844);
            await suite.Frames(3);
            var narrow = hud.GetViewport().GetVisibleRect().Size;
            var inner = Math.Max(40f, narrow.X - 32f);
            var chars = Math.Max(10f, inner / 7f);
            var lines = Math.Max(1, (int)Math.Ceiling(200 / chars));
            var band = Math.Max(40f, 12f + lines * 18f);
            HudGodotAssert.Near(band, notice.OffsetBottom - notice.OffsetTop, "Hud-INV-69 long band at " + narrow);
        }
        finally { suite.Unmount(hud); }
    }

    static PanelContainer OutcomePanel(ExplorationHud2D hud) =>
        HudGodotAssert.Walk(hud).OfType<PanelContainer>()
            .First(panel => panel.GetChildren().OfType<VBoxContainer>()
                .Any(column => column.GetChildren().OfType<ScrollContainer>().Any()));

    static PanelContainer PopupPanel(ExplorationHud2D hud) =>
        hud.PopupBody.GetParent<PanelContainer>();
}

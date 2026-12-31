namespace VesperInquest.Core;

/// <summary>Snapshot of campaign facts that decide whether a shell screen or
/// campaign-phase action is legal.</summary>
public readonly record struct ShellTransitionContext(
    bool HasCampaign,
    string? Phase,
    bool HasActiveCase,
    bool CampaignCompleted,
    bool HasParty,
    bool HasEncounter,
    bool PendingEncounter);

/// <summary>Single gate for screen and campaign-phase changes. Every
/// <see cref="GameShell.Screen"/> write goes through <see cref="RejectReason"/>
/// so a Case screen cannot open without an active case, downtime cannot
/// resolve mid-case, and a wiped retinue can still return to the Safe House
/// to retry a pending encounter.</summary>
public static class ShellTransitions
{
    public static string? RejectReason(ShellScreen screen, ShellTransitionContext ctx) => screen switch
    {
        ShellScreen.Title or ShellScreen.Load => null,
        ShellScreen.CharGen => ctx.HasCampaign ? "character creation requires no active campaign" : null,
        ShellScreen.Hub => ctx.HasCampaign ? null : "no campaign",
        ShellScreen.Case => CaseRejectReason(ctx),
        ShellScreen.Battle => ctx.HasEncounter ? null : "no encounter",
        ShellScreen.Epilogue => EpilogueRejectReason(ctx),
        ShellScreen.Save => ctx.HasParty ? null : "nothing to save",
        ShellScreen.Loadout => ctx.HasParty ? null : "no retinue",
        ShellScreen.SpendXp => ctx.HasCampaign ? null : "no campaign",
        ShellScreen.Requisition => ctx.HasParty ? null : "no retinue",
        _ => "unknown screen",
    };

    public static bool CanEnter(ShellScreen screen, ShellTransitionContext ctx) =>
        RejectReason(screen, ctx) is null;

    public static void Require(ShellScreen screen, ShellTransitionContext ctx)
    {
        var reason = RejectReason(screen, ctx);
        if (reason is not null)
            throw new ShellRuleException("invalid_transition", reason);
    }

    public static bool CanResolveDowntime(string? phase) => phase == "downtime";

    public static bool CanRetryAfterDefeat(ShellTransitionContext ctx) =>
        ctx.HasCampaign && ctx.Phase == "case" && ctx.PendingEncounter && !ctx.HasEncounter;

    public static ShellScreen ScreenForCampaign(ShellTransitionContext ctx)
    {
        if (ctx.HasEncounter) return ShellScreen.Battle;
        if (!ctx.HasCampaign) return ShellScreen.Title;
        if (ctx.CampaignCompleted || ctx.Phase is "epilogue" or "complete") return ShellScreen.Epilogue;
        if (ctx.Phase == "downtime") return ShellScreen.Hub;
        if (ctx.Phase == "case" && ctx.HasActiveCase) return ShellScreen.Case;
        return ShellScreen.Hub;
    }

    static string? CaseRejectReason(ShellTransitionContext ctx)
    {
        if (!ctx.HasCampaign) return "no campaign";
        if (ctx.Phase != "case" || !ctx.HasActiveCase) return "no active case";
        return null;
    }

    static string? EpilogueRejectReason(ShellTransitionContext ctx)
    {
        if (!ctx.HasCampaign) return "no campaign";
        if (ctx.CampaignCompleted || ctx.Phase is "epilogue" or "complete") return null;
        return "campaign is not complete";
    }
}

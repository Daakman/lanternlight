namespace VesperInquest.Core;

/// <summary>What an exploration-board pick should do, decided without any UI.</summary>
public enum ExplorePickAction
{
    /// <summary>Do nothing.</summary>
    None,

    /// <summary>Show <see cref="ExplorePickDecision.Message"/> as a notice.</summary>
    ShowNotice,

    /// <summary>Open the action popup for the pick right away.</summary>
    OpenPopup,

    /// <summary>Walk to <see cref="ExplorePickDecision.Destination"/>, then
    /// open the action popup for the pick.</summary>
    WalkToInteract,

    /// <summary>Walk to <see cref="ExplorePickDecision.Destination"/>.</summary>
    WalkTo,

    /// <summary>A walk is already in progress; queue the pick and retarget
    /// after the current step.</summary>
    QueuePick,
}

/// <summary>The outcome of <see cref="ExplorePickDecider.Decide"/>.</summary>
public sealed class ExplorePickDecision
{
    public ExplorePickAction Action { get; init; }

    /// <summary>Notice text when <see cref="Action"/> is
    /// <see cref="ExplorePickAction.ShowNotice"/>; otherwise null.</summary>
    public string? Message { get; init; }

    /// <summary>Walk target when <see cref="Action"/> is
    /// <see cref="ExplorePickAction.WalkTo"/> or
    /// <see cref="ExplorePickAction.WalkToInteract"/>; otherwise null.</summary>
    public (int X, int Y)? Destination { get; init; }
}

/// <summary>Pure decision logic for exploration clicks on the 2D board.
/// The Godot front end gathers the inputs (whether the pick has actions,
/// whether a walk is in progress) and applies the returned decision; this
/// class owns the retinue note, the unreachable feedback, and the
/// mid-walk queueing rules so they can be unit-tested without Godot.</summary>
public static class ExplorePickDecider
{
    public const string UnreachableMessage = "Can't reach that.";

    public static string RetinueNote(string actorName) => actorName + " is with the retinue.";

    public static ExplorePickDecision Decide(
        IsoRoomView view,
        IsoRoomPick pick,
        IsoRoomActor? walker,
        bool hasActions,
        bool isWalking)
    {
        // A click during a walk retargets it once the current step ends.
        if (isWalking)
            return new ExplorePickDecision { Action = ExplorePickAction.QueuePick };
        if (walker is null)
            return new ExplorePickDecision { Action = ExplorePickAction.None };

        var clickedActor = view.Actors.FirstOrDefault(actor => actor.Id == pick.ActorId)
            ?? view.Actors.FirstOrDefault(actor => actor.X == pick.X && actor.Y == pick.Y);
        // Clicking a retinue member never switches the walker. With no
        // action or interactable on the tile, a companion gets a note and
        // the current walker gets nothing.
        if (clickedActor is { Kind: "retinue" }
            && !hasActions
            && view.InteractableAt(pick.X, pick.Y) is null)
        {
            return clickedActor.Id != walker.Id
                ? new ExplorePickDecision { Action = ExplorePickAction.ShowNotice, Message = RetinueNote(clickedActor.Name) }
                : new ExplorePickDecision { Action = ExplorePickAction.None };
        }

        var wantsInteract = hasActions
            || clickedActor is { Kind: "npc" }
            || view.Props.Any(prop => prop.X == pick.X && prop.Y == pick.Y)
            || view.InteractableAt(pick.X, pick.Y) is not null;
        if (wantsInteract)
        {
            if (IsoExploreMove.CanInteract(view, walker.X, walker.Y, pick.X, pick.Y, walker.Id))
                return new ExplorePickDecision { Action = ExplorePickAction.OpenPopup };
            var approach = IsoExploreMove.NearestApproach(view, walker.X, walker.Y, pick.X, pick.Y, walker.Id);
            if (approach is null)
                return new ExplorePickDecision { Action = ExplorePickAction.ShowNotice, Message = UnreachableMessage };
            // Already on the approach tile (or no route, which BeginWalk
            // treats the same way): the popup opens immediately.
            if (IsoExploreMove.FindPath(view, walker.X, walker.Y, approach.Value.X, approach.Value.Y, walker.Id).Count < 2)
                return new ExplorePickDecision { Action = ExplorePickAction.OpenPopup };
            return new ExplorePickDecision { Action = ExplorePickAction.WalkToInteract, Destination = approach };
        }

        if (pick.X == walker.X && pick.Y == walker.Y)
            return new ExplorePickDecision { Action = ExplorePickAction.None };
        if (IsoExploreMove.IsWalkable(view, pick.X, pick.Y, walker.Id))
        {
            // A walkable tile with no route (corners blocked) starts no
            // walk, which the front end reports as unreachable.
            if (IsoExploreMove.FindPath(view, walker.X, walker.Y, pick.X, pick.Y, walker.Id).Count < 2)
                return new ExplorePickDecision { Action = ExplorePickAction.ShowNotice, Message = UnreachableMessage };
            return new ExplorePickDecision { Action = ExplorePickAction.WalkTo, Destination = (pick.X, pick.Y) };
        }
        return new ExplorePickDecision { Action = ExplorePickAction.ShowNotice, Message = UnreachableMessage };
    }
}

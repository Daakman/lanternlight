namespace VesperInquest.Core;

/// <summary>Roster and board target clicks select a foe. They attack only
/// when the Attack action itself is enabled, so a jammed or spent weapon
/// cannot fire through a roster click.</summary>
public static class BattleTargetClick
{
    public static bool ShouldAttack(BattleView battle, IReadOnlyCollection<string> attackableIds, string unitId)
    {
        if (!battle.PlayerTurn || battle.PendingReaction || battle.Status != "active") return false;
        if (!attackableIds.Contains(unitId)) return false;
        return battle.Actions.Any(action => action.Id == "attack" && action.Enabled);
    }
}

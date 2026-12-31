namespace Lanternfall.Core;

public enum ShellScreen
{
    Title,
    CharGen,
    Hub,
    Case,
    Battle,
    Epilogue,
    Load,
    Save,
    Loadout,
    SpendXp,
    Requisition,
}

public sealed class ShellOption
{
    public string Id { get; set; } = "";
    public string Label { get; set; } = "";
    public string Detail { get; set; } = "";
    public bool Enabled { get; set; } = true;
}

public sealed class ShellPartyRow
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Role { get; set; } = "";
    public int Wounds { get; set; }
    public int MaxWounds { get; set; }
    public int Corruption { get; set; }
    public int Insanity { get; set; }
    public string Assignment { get; set; } = "";
    public bool Active { get; set; } = true;
    public string Specialty { get; set; } = "";
    public bool LostToHollow { get; set; }
    public bool MindShattered { get; set; }
    public bool TaggedGear { get; set; }
}

public sealed class ShellFactionRow
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public int Standing { get; set; }
    public string Tier { get; set; } = "";
}

public sealed class ShellCaseChoice
{
    public string Id { get; set; } = "";
    public string Label { get; set; } = "";
    public string Requirement { get; set; } = "";
    public string Description { get; set; } = "";
    public bool NeedsTest { get; set; }
    public bool IsReroll { get; set; }
    public bool Travels { get; set; }
    public string Destination { get; set; } = "";
    public bool Enabled { get; set; } = true;
}

public sealed class ShellTile
{
    public int X { get; set; }
    public int Y { get; set; }
    public string Terrain { get; set; } = "open";
    public string? UnitId { get; set; }
    public string? UnitLabel { get; set; }
    public string? Callsign { get; set; }
    public string? UnitName { get; set; }
    public string? Faction { get; set; }
    public int Wounds { get; set; }
    public int MaxWounds { get; set; }
    public bool Cover { get; set; }
    public string CoverKind { get; set; } = "Open";
    public int CoverAp { get; set; }
    public bool Reachable { get; set; }
    public bool HasLos { get; set; }
    public bool Selected { get; set; }
    public bool Active { get; set; }
    public bool IsTarget { get; set; }
    public bool IsAlly { get; set; }
    public bool IsFoe { get; set; }
    public string Tooltip { get; set; } = "";
}

public sealed class ShellInitiativeRow
{
    public string UnitId { get; set; } = "";
    public string Label { get; set; } = "";
    public string Callsign { get; set; } = "";
    public string Name { get; set; } = "";
    public string Faction { get; set; } = "";
    public int Initiative { get; set; }
    public bool Current { get; set; }
    public bool Alive { get; set; }
}

public sealed class ShellRosterRow
{
    public string UnitId { get; set; } = "";
    public string Callsign { get; set; } = "";
    public string Name { get; set; } = "";
    public string Faction { get; set; } = "";
    public int Wounds { get; set; }
    public int MaxWounds { get; set; }
    public string Ammo { get; set; } = "";
    public string Cover { get; set; } = "";
    public bool Alive { get; set; }
    public bool IsFoe { get; set; }
    public bool IsTarget { get; set; }
    public bool Active { get; set; }
}

public sealed class TitleView
{
    public string Title { get; set; } = "Vesper Inquest";
    public string Subtitle { get; set; } = "The Emberreach Arc";
    public string Briefing { get; set; } = "";
    public bool CanLoad { get; set; }
    public List<string> SaveSlots { get; set; } = [];
}

public sealed class CharGenView
{
    public int Step { get; set; }
    public string StepName { get; set; } = "";
    public string Name { get; set; } = "";
    public string? HomeworldId { get; set; }
    public string? BackgroundId { get; set; }
    public string? CareerId { get; set; }
    public string StatMode { get; set; } = "rolled";
    public string? SkillChoice { get; set; }
    public string? TalentChoice { get; set; }
    public Dictionary<string, int> Characteristics { get; set; } = [];
    public Dictionary<string, int> PointBuy { get; set; } = [];
    public int PointBuyRemaining { get; set; }
    public int? WoundsRoll { get; set; }
    public int? SparksRoll { get; set; }
    public int? OmenRoll { get; set; }
    public bool CanRollOmenPackage { get; set; } = true;
    public string OmenName { get; set; } = "";
    public string OmenDescription { get; set; } = "";
    public string BaselineGearNote { get; set; } = "";
    public List<ShellOption> Homeworlds { get; set; } = [];
    public List<ShellOption> Backgrounds { get; set; } = [];
    public List<ShellOption> Careers { get; set; } = [];
    public List<ShellOption> Skills { get; set; } = [];
    public List<ShellOption> Talents { get; set; } = [];
    public List<ShellOption> Loadouts { get; set; } = [];
    public string? LoadoutId { get; set; }
    public List<ShellPartyRow> Recruits { get; set; } = [];
    public string Summary { get; set; } = "";
    public string RetinueNote { get; set; } = "";
    public bool CanAdvance { get; set; }
    public bool CanFinish { get; set; }
}

public sealed class HubView
{
    public string SafehouseTier { get; set; } = "";
    public string SafehouseName { get; set; } = "";
    public int Influence { get; set; }
    public int Subtlety { get; set; }
    public int Heat { get; set; }
    public int Cycle { get; set; }
    public string? NextTierId { get; set; }
    public string NextTierLabel { get; set; } = "";
    public List<ShellFactionRow> Factions { get; set; } = [];
    public List<ShellPartyRow> Party { get; set; } = [];
    public List<ShellOption> Upgrades { get; set; } = [];
    public List<ShellOption> Actions { get; set; } = [];
    public List<string> Installed { get; set; } = [];
    public bool CanLaunchCase { get; set; }
    public string LaunchLabel { get; set; } = "Launch Next Case";
    public string Description { get; set; } = "";
    public string InfluenceNote { get; set; } = "";
    public string LeaveLabel { get; set; } = "Leave the Safe House and return to the case";
    public bool CanLeave { get; set; } = true;
    public int LanternSparks { get; set; }
    public int PartyXp { get; set; }
    public string ResourceLine { get; set; } = "";
    public string CompanionNote { get; set; } = "";
    public string LeaveDetail { get; set; } = "";
    public string InspectLoadoutDetail { get; set; } = "";
    public string SpendXpDetail { get; set; } = "";
    public string AssignRemainingDetail { get; set; } = "";
    public string ResolveCycleDetail { get; set; } = "";
    public string SaveDetail { get; set; } = "";
    public string ReturnTitleDetail { get; set; } = "";
    public string UpgradeDetail { get; set; } = "";
    public string BrenToggleDetail { get; set; } = "";
    public string ResourceHelp { get; set; } = "";
    public string TermHelp { get; set; } = "";
    public int Upkeep { get; set; }
    public int Capacity { get; set; }
    public int NextTierCost { get; set; }
}

public sealed class CaseView
{
    public string CaseId { get; set; } = "";
    public string CaseTitle { get; set; } = "";
    public string SceneId { get; set; } = "";
    public string SceneTitle { get; set; } = "";
    public string Prose { get; set; } = "";
    public int Subtlety { get; set; }
    public int Seals { get; set; }
    public List<string> Clues { get; set; } = [];
    public List<ShellCaseChoice> Choices { get; set; } = [];
    public string LastResult { get; set; } = "";
    public string OutcomeNarrative { get; set; } = "";
    public bool Completed { get; set; }
    public string EndingTitle { get; set; } = "";
    public string DebriefSummary { get; set; } = "";
    public bool PendingEncounter { get; set; }
    public int LanternSparks { get; set; }
    public bool PendingReroll { get; set; }
    public string SealLabel { get; set; } = "";
    public string LoadoutSummary { get; set; } = "";
    public string CompanionNote { get; set; } = "";
    public bool InDialogue { get; set; }
    public string DialogueNpc { get; set; } = "";
    public string DialoguePrompt { get; set; } = "";
}

public sealed class BattleView
{
    public string MapId { get; set; } = "";
    public string MapName { get; set; } = "";
    public int Width { get; set; }
    public int Height { get; set; }
    public string Status { get; set; } = "active";
    public int Round { get; set; }
    public string CurrentUnitId { get; set; } = "";
    public string CurrentCallsign { get; set; } = "";
    public string CurrentName { get; set; } = "";
    public bool PlayerTurn { get; set; }
    public int HalfActionsLeft { get; set; }
    public string PendingAction { get; set; } = "";
    public string Intro { get; set; } = "";
    public string Objective { get; set; } = "";
    public int EnemiesRemaining { get; set; }
    public string StatusBanner { get; set; } = "";
    public string TurnOrderStrip { get; set; } = "";
    public string TurnPrompt { get; set; } = "";
    public string EnemyTurnLabel { get; set; } = "";
    public string SelectedTargetId { get; set; } = "";
    public string LeaveLabel { get; set; } = "Return to Case";
    public List<string> Legend { get; set; } = [];
    public List<ShellTile> Tiles { get; set; } = [];
    public List<ShellInitiativeRow> Initiative { get; set; } = [];
    public List<ShellRosterRow> Roster { get; set; } = [];
    public string CombatLogHeader { get; set; } = "";
    public List<string> CombatLog { get; set; } = [];
    public bool ReactionAvailable { get; set; }
    public string ActionBudget { get; set; } = "";
    public bool PendingReaction { get; set; }
    public string ReactionPrompt { get; set; } = "";
    public bool CanDodge { get; set; }
    public bool CanParry { get; set; }
    public string LoadoutSummary { get; set; } = "";
    public List<ShellBattleAction> Actions { get; set; } = [];
    public string CombatHelp { get; set; } = "";
}

public sealed class ShellBattleAction
{
    public string Id { get; set; } = "";
    public string Label { get; set; } = "";
    public string Cost { get; set; } = "";
    public bool Enabled { get; set; } = true;
    public string Reason { get; set; } = "";
}

public sealed class SpendXpView
{
    public string MemberId { get; set; } = "";
    public string MemberName { get; set; } = "";
    public int XpAvailable { get; set; }
    public int XpTotal { get; set; }
    public string CareerRankTitle { get; set; } = "";
    public string Summary { get; set; } = "";
    public List<ShellPartyRow> Party { get; set; } = [];
    public List<ShellOption> Characteristics { get; set; } = [];
    public List<ShellOption> Skills { get; set; } = [];
    public List<ShellOption> Talents { get; set; } = [];
    public string ReturnLabel { get; set; } = "Return to the Safe House";
}

public sealed class LoadoutView
{
    public string MemberId { get; set; } = "";
    public string MemberName { get; set; } = "";
    public string Summary { get; set; } = "";
    public List<ShellPartyRow> Party { get; set; } = [];
    public List<ShellOption> Weapons { get; set; } = [];
    public List<ShellOption> Armour { get; set; } = [];
    public List<ShellOption> Gear { get; set; } = [];
    public List<ShellOption> Consumables { get; set; } = [];
    public string ReturnLabel { get; set; } = "Back";
}

public sealed class EpilogueView
{
    public string Id { get; set; } = "";
    public string Title { get; set; } = "";
    public string Summary { get; set; } = "";
    public List<string> Endings { get; set; } = [];
}

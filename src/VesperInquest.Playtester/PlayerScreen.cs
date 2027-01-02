using System.Text;
using VesperInquest.Core;

namespace VesperInquest.Playtester;

/// <summary>Renders only what a first-time player sees, plus numbered actions.</summary>
static class PlayerScreen
{
    public sealed class ActionItem
    {
        public string Label { get; init; } = "";
        public string Detail { get; init; } = "";
        public Func<bool> Apply { get; init; } = () => false;
        /// <summary>The screen this action was rendered from. An action is
        /// stale once the shell has moved to another screen, because the
        /// render that produced it no longer describes the game.</summary>
        public ShellScreen ScreenAtRender { get; set; }
        public string? ContextAtRender { get; set; }
        public bool Unavailable { get; set; }
    }

    public static string Render(GameShell shell, out List<ActionItem> actions)
    {
        actions = [];
        var text = new StringBuilder();
        if (!string.IsNullOrEmpty(shell.PendingSparksMemberId) && shell.Party?.MemberById(shell.PendingSparksMemberId) is { } dying)
        {
            text.AppendLine(dying.Name + " is dying.");
            text.AppendLine("A Lantern-Spark can pull them back. Burning one spends it.");
            Add(actions, "Burn a Lantern-Spark", "", () => shell.ResolveSparksChoice(true));
            Add(actions, "Accept the death", "", () => shell.ResolveSparksChoice(false));
            foreach (var action in actions)
            {
                action.ScreenAtRender = shell.Screen;
                action.ContextAtRender = ActionGuard.Context(shell);
            }
            WriteActions(text, actions);
            return text.ToString().TrimEnd() + Environment.NewLine;
        }
        switch (shell.Screen)
        {
            case ShellScreen.Title: RenderTitle(shell, text, actions); break;
            case ShellScreen.CharGen: RenderCharGen(shell, text, actions); break;
            case ShellScreen.Case: RenderCase(shell, text, actions); break;
            case ShellScreen.Hub: RenderHub(shell, text, actions); break;
            case ShellScreen.Loadout: RenderLoadout(shell, text, actions); break;
            case ShellScreen.SpendXp: RenderSpendXp(shell, text, actions); break;
            case ShellScreen.Requisition: RenderRequisition(shell, text, actions); break;
            case ShellScreen.Battle: RenderBattle(shell, text, actions); break;
            case ShellScreen.Epilogue: RenderEpilogue(shell, text, actions); break;
            case ShellScreen.Load: RenderLoad(shell, text, actions); break;
            case ShellScreen.Save: RenderSave(shell, text, actions); break;
            default: text.AppendLine("Vesper Inquest"); break;
        }
        if (!string.IsNullOrEmpty(shell.LastError))
            text.AppendLine().AppendLine("Note: " + shell.LastError);
        foreach (var action in actions)
        {
            action.ScreenAtRender = shell.Screen;
            action.ContextAtRender = ActionGuard.Context(shell);
        }
        return text.ToString().TrimEnd() + Environment.NewLine;
    }

    static void RenderTitle(GameShell shell, StringBuilder text, List<ActionItem> actions)
    {
        var view = shell.Title();
        text.AppendLine(view.Title);
        text.AppendLine(view.Subtitle);
        text.AppendLine();
        text.AppendLine(view.Briefing);
        Add(actions, "Start New Emberreach Campaign", "", () => { shell.StartNewCampaign(); return true; });
        Add(actions, "Load Saved Game", view.CanLoad ? "" : "No saved game yet.", () => { shell.OpenLoad(); return true; });
        Add(actions, "Quick Tactical Skirmish", "", () => { shell.QuickSkirmish(); return true; });
        WriteActions(text, actions);
    }

    static void RenderLoad(GameShell shell, StringBuilder text, List<ActionItem> actions)
    {
        text.AppendLine("Load Saved Game");
        var slots = shell.ListSaveSlots();
        text.AppendLine(slots.Count == 0 ? "No saved slots yet." : "Choose a slot:");
        foreach (var slot in slots)
        {
            var name = slot;
            Add(actions, "Load " + name, "", () => shell.LoadGame(name));
        }
        Add(actions, "Back", "", () => { shell.GoTitle(); return true; });
        WriteActions(text, actions);
    }

    static void RenderSave(GameShell shell, StringBuilder text, List<ActionItem> actions)
    {
        text.AppendLine("Save Game");
        text.AppendLine("Choose a slot. Occupied slots ask you to confirm overwrite.");
        var occupied = shell.ListSaveSlots().ToHashSet(StringComparer.Ordinal);
        foreach (var slot in GameShell.NamedSaveSlots)
        {
            var name = slot;
            if (occupied.Contains(name))
            {
                Add(actions, "Overwrite " + name, "Replace the save already in this slot.", () => shell.SaveGame(name, overwrite: true));
            }
            else
            {
                Add(actions, "Save to " + name, "Write the current retinue, case, and Safe House state to this empty slot.", () => shell.SaveGame(name, overwrite: false));
            }
        }
        Add(actions, "Back", "", () => { shell.CloseSave(); return true; });
        WriteActions(text, actions);
    }

    static void RenderCharGen(GameShell shell, StringBuilder text, List<ActionItem> actions)
    {
        var view = shell.CharGenScreen();
        text.AppendLine($"Character Creation — Step {view.Step + 1}: {view.StepName}");
        if (!string.IsNullOrEmpty(view.Summary))
            text.AppendLine(view.Summary);
        text.AppendLine();
        switch (view.Step)
        {
            case 0:
                text.AppendLine("Name: " + (string.IsNullOrWhiteSpace(view.Name) ? "(none)" : view.Name));
                Add(actions, "Keep the name Acolyte Vale", "", () => { shell.SetCharGenName("Acolyte Vale"); return shell.AdvanceCharGen(); });
                Add(actions, "Rename to Acolyte Rell", "Use a different acolyte name, then continue.", () => { shell.SetCharGenName("Acolyte Rell"); return true; });
                break;
            case 1:
                foreach (var option in view.Homeworlds)
                {
                    var id = option.Id;
                    Add(actions, option.Label, option.Detail, () => { shell.SelectHomeworld(id); return shell.AdvanceCharGen(); });
                }
                break;
            case 2:
                foreach (var option in view.Backgrounds)
                {
                    var id = option.Id;
                    Add(actions, option.Label, option.Detail, () => { shell.SelectBackground(id); return shell.AdvanceCharGen(); });
                }
                break;
            case 3:
                foreach (var option in view.Careers)
                {
                    var id = option.Id;
                    Add(actions, option.Label, option.Detail, () => { shell.SelectCareer(id); return shell.AdvanceCharGen(); });
                }
                break;
            case 4:
                Add(actions, "Roll characteristics", "Roll 2d10 + 20 for each characteristic.", () =>
                {
                    shell.SetStatMode("rolled");
                    shell.RollCharacteristics();
                    return shell.AdvanceCharGen();
                });
                Add(actions, "Use point-buy characteristics", "Spend sixty points, then continue.", () =>
                {
                    shell.SetStatMode("point_buy");
                    return shell.AdvanceCharGen();
                });
                break;
            case 5:
                foreach (var skill in view.Skills)
                {
                    foreach (var talent in view.Talents)
                    {
                        var skillId = skill.Id;
                        var talentId = talent.Id;
                        var detail = string.Join(" ", new[]
                        {
                            string.IsNullOrEmpty(skill.Detail) ? "" : $"{skill.Label}: {skill.Detail}",
                            string.IsNullOrEmpty(talent.Detail) ? "" : $"{talent.Label}: {talent.Detail}",
                        }.Where(bit => bit.Length > 0));
                        Add(actions, $"{skill.Label} and {talent.Label}", detail, () =>
                        {
                            shell.SelectSkill(skillId);
                            shell.SelectTalent(talentId);
                            return shell.AdvanceCharGen();
                        });
                    }
                }
                break;
            case 6:
                if (view.CanRollOmenPackage)
                {
                    Add(actions, "Roll wounds, Lantern-Sparks, and omen", "Wounds, Lantern-Sparks, and omen can each be rolled only once.", () =>
                    {
                        shell.RollOmenPackage();
                        return shell.AdvanceCharGen();
                    });
                }
                else
                {
                    if (!string.IsNullOrEmpty(view.Summary))
                        text.AppendLine(view.Summary);
                    Add(actions, "Continue", "Wounds, Lantern-Sparks, and omen are already rolled.", () => shell.AdvanceCharGen());
                }
                break;
            case 7:
                text.AppendLine("Choose starting equipment. Stats are shown under each kit.");
                if (!string.IsNullOrEmpty(view.BaselineGearNote))
                    text.AppendLine(view.BaselineGearNote);
                foreach (var kit in view.Loadouts)
                {
                    var id = kit.Id;
                    Add(actions, kit.Label, kit.Detail, () => { shell.SelectLoadout(id); return shell.AdvanceCharGen(); });
                }
                break;
            case 8:
                foreach (var recruit in view.Recruits)
                    text.AppendLine($"{recruit.Name} · {recruit.Role} · Wounds {recruit.Wounds}/{recruit.MaxWounds}");
                if (!string.IsNullOrEmpty(view.OmenName))
                    text.AppendLine(string.IsNullOrEmpty(view.OmenDescription)
                        ? $"Omen: {view.OmenName}"
                        : $"Omen: {view.OmenName} — {view.OmenDescription}");
                text.AppendLine(string.IsNullOrEmpty(view.RetinueNote)
                    ? "The Magister may assign other acolytes to your retinue as deemed necessary."
                    : view.RetinueNote);
                Add(actions, "Begin the Emberreach Arc", "", () => shell.FinishCharGen());
                break;
        }
        Add(actions, "Back", view.Step == 0 ? "Return to the title screen." : "", () =>
        {
            if (view.Step == 0) { shell.GoTitle(); return true; }
            shell.BackCharGen();
            return true;
        });
        WriteActions(text, actions);
    }

    static void RenderCase(GameShell shell, StringBuilder text, List<ActionItem> actions)
    {
        var view = shell.Case();
        text.AppendLine(view.CaseTitle);
        text.AppendLine(view.SceneTitle);
        text.AppendLine();
        text.AppendLine(view.Prose);
        if (!string.IsNullOrEmpty(view.EndingTitle))
            text.AppendLine(view.EndingTitle);
        if (!string.IsNullOrEmpty(view.DebriefSummary))
            text.AppendLine(view.DebriefSummary);
        text.AppendLine();
        text.AppendLine($"Discretion {view.Discretion}  ·  {view.SealLabel}  ·  Lantern-Sparks {view.LanternSparks}  ·  Clues: {(view.Clues.Count == 0 ? "none" : string.Join(", ", view.Clues))}");
        if (!string.IsNullOrEmpty(view.LoadoutSummary))
            text.AppendLine(view.LoadoutSummary);
        if (!string.IsNullOrEmpty(view.CompanionNote))
            text.AppendLine(view.CompanionNote);
        if (view.InDialogue)
        {
            text.AppendLine();
            text.AppendLine($"Conversation with {view.DialogueNpc}");
            if (!string.IsNullOrEmpty(view.DialoguePrompt))
                text.AppendLine(view.DialoguePrompt);
        }
        var outcome = string.IsNullOrEmpty(view.OutcomeNarrative) ? view.LastResult : view.OutcomeNarrative;
        if (!string.IsNullOrEmpty(outcome))
        {
            text.AppendLine();
            text.AppendLine(view.Completed ? "Case ending" : "What unfolded");
            text.AppendLine(outcome);
        }
        if (view.PendingReroll)
            text.AppendLine("The test failed. Spend a Lantern-Spark to reroll, or choose another action.");
        if (view.PendingEncounter)
        {
            text.AppendLine("A confrontation is waiting on the grid.");
            Add(actions, "Enter the confrontation", "", () => shell.EnterPendingEncounter());
        }
        var unavailable = new List<ShellCaseChoice>();
        foreach (var choice in view.Choices)
        {
            var id = choice.Id;
            var label = choice.IsReroll || string.IsNullOrEmpty(choice.Requirement)
                ? choice.Label
                : choice.NeedsTest ? $"{choice.Label}  [{choice.Requirement}]" : choice.Label;
            if (!choice.Enabled)
            {
                unavailable.Add(choice);
                continue;
            }
            Add(actions, label, choice.Description, () => shell.ChooseCase(id));
        }
        if (view.Choices.Count == 0 && !view.PendingEncounter)
            Add(actions, "Continue", "", () => { shell.ContinueFromCase(); return true; });
        Add(actions, "Inspect Loadout", "", () => { shell.OpenLoadout(); return true; });
        Add(actions, "Safe House", "", () => { shell.OpenHub(); return true; });
        Add(actions, "Save Game", "Choose one of three save slots.", () => { shell.OpenSave(); return true; });
        WriteActions(text, actions);
        if (unavailable.Count > 0)
        {
            text.AppendLine();
            text.AppendLine("Unavailable");
            foreach (var choice in unavailable)
            {
                text.AppendLine("- " + choice.Label);
                if (!string.IsNullOrWhiteSpace(choice.Description))
                    text.AppendLine("  " + choice.Description);
            }
        }
    }

    static void RenderHub(GameShell shell, StringBuilder text, List<ActionItem> actions)
    {
        var view = shell.Hub();
        text.AppendLine("Safe House");
        text.AppendLine(view.SafehouseName);
        text.AppendLine(view.ResourceLine);
        text.AppendLine();
        text.AppendLine(view.Description);
        text.AppendLine(view.SwayNote);
        if (!string.IsNullOrEmpty(view.CompanionNote))
            text.AppendLine(view.CompanionNote);
        text.AppendLine();
        text.AppendLine("Retinue");
        foreach (var member in view.Party)
        {
            var flags = "";
            if (member.LostToHollow) flags += "  Lost-to-Hollow";
            if (member.MindShattered) flags += "  Mind-shattered";
            if (member.TaggedGear) flags += "  tagged gear";
            text.AppendLine($"{member.Name}  {member.Role}  Wounds {member.Wounds}/{member.MaxWounds}  Taint {member.Corruption}  Fracture {member.Fracture}{flags}");
        }
        if (!string.IsNullOrEmpty(view.ResourceHelp))
            text.AppendLine(view.ResourceHelp);
        if (!string.IsNullOrEmpty(view.TermHelp))
            text.AppendLine(view.TermHelp);
        foreach (var faction in view.Factions)
            text.AppendLine($"{faction.Name}: {faction.Standing} ({faction.Tier})");
        text.AppendLine();
        text.AppendLine("Downtime actions");
        foreach (var action in view.Actions)
            text.AppendLine($"- {action.Label}: {action.Detail}");
        text.AppendLine();
        text.AppendLine("Upgrades");
        foreach (var upgrade in view.Upgrades)
            text.AppendLine($"- {upgrade.Label}: {upgrade.Detail}");

        Add(actions, view.LeaveLabel, view.LeaveDetail, () => { shell.LeaveSafehouse(); return shell.Screen != ShellScreen.Hub || string.IsNullOrEmpty(shell.LastError); });
        // Parity with the Godot Hubs: Bren's come-or-stay decision must be
        // reachable from the Safe House itself, because Leave is blocked
        // until it is made and the Case screen is not reachable to make it.
        var bren = view.Party.FirstOrDefault(member =>
            member.Id == GameShell.CompanionBrenId
            || (member.Name == "Acolyte Bren" && view.Party.Count > 0 && member.Id != view.Party[0].Id));
        if (bren is not null)
            Add(actions, bren.Active ? "Leave Acolyte Bren at the Safe House" : "Take Acolyte Bren with the retinue",
                view.BrenToggleDetail, () => shell.ToggleBrenAccompanying());
        Add(actions, "Inspect Loadout", view.InspectLoadoutDetail, () => { shell.OpenLoadout(); return true; });
        Add(actions, "Spend Experience", view.SpendXpDetail, () => { shell.OpenSpendXp(); return true; });
        if (shell.RequisitionChoices().Count > 0)
            Add(actions, "Requisition field stores", "", () => { shell.OpenRequisition(); return true; });
        foreach (var power in shell.LearnablePowerChoices())
        {
            var powerId = power.Id;
            Add(actions, "Learn " + power.Label, power.Detail, () => shell.LearnPower(powerId));
        }
        foreach (var power in shell.KnownPowerChoices())
        {
            var powerId = power.Id;
            Add(actions, "Focus " + power.Label, power.Detail, () => shell.FocusPower(powerId));
        }
        foreach (var lead in shell.HubLeadChoices())
        {
            var leadId = lead.Id;
            Add(actions, "Follow " + lead.Label, lead.Detail, () => shell.FollowLead(leadId));
        }
        foreach (var member in view.Party)
        {
            var memberId = member.Id;
            foreach (var action in view.Actions)
            {
                var actionId = action.Id;
                if (actionId == "cultivate_contacts")
                {
                    foreach (var faction in view.Factions)
                    {
                        var factionId = faction.Id;
                        Add(actions, $"Assign {member.Name} to Cultivate Contacts ({faction.Name})", action.Detail,
                            () => shell.AssignDowntime(memberId, actionId, factionId));
                    }
                }
                else
                {
                    Add(actions, "Assign " + member.Name + " to " + action.Label, action.Detail,
                        () => shell.AssignDowntime(memberId, actionId));
                }
            }
        }
        Add(actions, "Assign remaining to Recuperate", view.AssignRemainingDetail, () => shell.AssignAllDowntime());
        Add(actions, "Resolve Cycle", view.ResolveCycleDetail, () => shell.ResolveDowntime());
        if (!string.IsNullOrEmpty(view.NextTierId))
            Add(actions, "Upgrade Safe House to " + view.NextTierLabel, view.UpgradeDetail, () => shell.UpgradeSafehouse());
        foreach (var upgrade in view.Upgrades.Where(item => item.Enabled))
        {
            var upgradeId = upgrade.Id;
            Add(actions, "Install " + upgrade.Label, upgrade.Detail, () => shell.InstallUpgrade(upgradeId));
        }
        Add(actions, "Save Game", view.SaveDetail, () => { shell.OpenSave(); return true; });
        Add(actions, "Return to Title", view.ReturnTitleDetail, () => { shell.GoTitle(); return true; });
        WriteActions(text, actions);
    }

    static void RenderLoadout(GameShell shell, StringBuilder text, List<ActionItem> actions)
    {
        var view = shell.Loadout();
        text.AppendLine("Loadout");
        text.AppendLine(view.MemberName);
        text.AppendLine(view.Summary);
        text.AppendLine();
        text.AppendLine("Weapons");
        foreach (var weapon in view.Weapons)
            text.AppendLine($"- {weapon.Label}: {weapon.Detail}");
        text.AppendLine("Armour");
        foreach (var armour in view.Armour)
            text.AppendLine($"- {armour.Label}: {armour.Detail}");
        text.AppendLine("Gear");
        foreach (var gear in view.Gear)
            text.AppendLine($"- {gear.Label}: {gear.Detail}");
        foreach (var weapon in view.Weapons.Where(item => item.Enabled))
        {
            var id = weapon.Id;
            Add(actions, "Equip " + weapon.Label, weapon.Detail, () => shell.EquipWeapon(view.MemberId, id));
        }
        foreach (var armour in view.Armour.Where(item => item.Enabled))
        {
            var id = armour.Id;
            Add(actions, "Equip " + armour.Label, armour.Detail, () => shell.EquipArmourPiece(view.MemberId, id));
        }
        foreach (var item in view.Consumables.Where(entry => entry.Enabled))
        {
            var id = item.Id;
            Add(actions, item.Label, item.Detail, () => shell.UseConsumable(view.MemberId, id));
        }
        Add(actions, view.ReturnLabel, "", () => { shell.CloseLoadout(); return true; });
        WriteActions(text, actions);
    }

    static void RenderSpendXp(GameShell shell, StringBuilder text, List<ActionItem> actions)
    {
        var view = shell.SpendXp();
        text.AppendLine("Spend Experience");
        text.AppendLine(view.Summary);
        text.AppendLine();
        text.AppendLine("Retinue");
        foreach (var member in view.Party)
            text.AppendLine($"{member.Name}  {member.Role}");
        text.AppendLine();
        text.AppendLine("Characteristic advances");
        foreach (var advance in view.Characteristics)
            text.AppendLine($"- {advance.Label}: {advance.Detail}");
        text.AppendLine("Skill training");
        foreach (var advance in view.Skills)
            text.AppendLine($"- {advance.Label}: {advance.Detail}");
        text.AppendLine("Talents");
        foreach (var talent in view.Talents)
            text.AppendLine($"- {talent.Label}: {talent.Detail}");
        foreach (var member in view.Party)
        {
            var memberId = member.Id;
            Add(actions, "Review " + member.Name, "", () => { shell.OpenSpendXp(memberId); return true; });
        }
        foreach (var advance in view.Characteristics.Where(item => item.Enabled))
        {
            var id = advance.Id;
            Add(actions, "Advance " + advance.Label, advance.Detail, () => shell.BuyAdvance(view.MemberId, "characteristic", id));
        }
        foreach (var advance in view.Skills.Where(item => item.Enabled))
        {
            var id = advance.Id;
            Add(actions, "Train " + advance.Label, advance.Detail, () => shell.BuyAdvance(view.MemberId, "skill", id));
        }
        foreach (var talent in view.Talents.Where(item => item.Enabled))
        {
            var id = talent.Id;
            Add(actions, "Buy " + talent.Label, talent.Detail, () => shell.BuyAdvance(view.MemberId, "talent", id));
        }
        Add(actions, view.ReturnLabel, "", () => { shell.CloseSpendXp(); return true; });
        WriteActions(text, actions);
    }

    static void RenderRequisition(GameShell shell, StringBuilder text, List<ActionItem> actions)
    {
        text.AppendLine("Requisition");
        text.AppendLine("Choose stores to request. The roll uses that item's availability.");
        foreach (var item in shell.RequisitionChoices())
        {
            var itemId = item.Id;
            Add(actions, "Request " + item.Label, item.Detail, () => shell.RequisitionItem(itemId));
            actions[^1].Unavailable = !item.Enabled;
        }
        Add(actions, "Return to the Safe House", "", () => { shell.CloseRequisition(); return true; });
        WriteActions(text, actions);
    }

    static void RenderBattle(GameShell shell, StringBuilder text, List<ActionItem> actions)
    {
        var guard = 0;
        var view = shell.Battle();
        while (!view.PlayerTurn && !view.PendingReaction && view.Status == "active" && guard++ < 32)
        {
            shell.StepAiUntilPlayer();
            view = shell.Battle();
        }
        text.AppendLine("Tactical Grid");
        if (!string.IsNullOrEmpty(view.StatusBanner))
            text.AppendLine(view.StatusBanner);
        if (!string.IsNullOrEmpty(view.Intro))
            text.AppendLine(view.Intro);
        text.AppendLine("Objective: " + view.Objective);
        text.AppendLine($"{view.MapName}  ·  {view.TurnOrderStrip}");
        text.AppendLine(view.TurnPrompt);
        text.AppendLine();
        for (var y = 0; y < view.Height; y++)
        {
            var row = new StringBuilder();
            for (var x = 0; x < view.Width; x++)
            {
                var tile = view.Tiles.First(item => item.X == x && item.Y == y);
                var glyph = tile.UnitLabel ?? TerrainGlyph(tile.Terrain);
                row.Append(glyph.PadRight(4));
            }
            text.AppendLine(row.ToString().TrimEnd());
        }
        foreach (var line in view.Legend)
            text.AppendLine(line);
        text.AppendLine();
        if (!string.IsNullOrEmpty(view.ActionBudget))
            text.AppendLine(view.ActionBudget);
        if (!string.IsNullOrEmpty(view.CombatHelp) && view.Status == "active")
            text.AppendLine(view.CombatHelp);
        if (!string.IsNullOrEmpty(view.LoadoutSummary))
            text.AppendLine(view.LoadoutSummary);
        text.AppendLine("Unit Roster");
        foreach (var row in view.Roster)
        {
            var ammo = string.IsNullOrEmpty(row.Ammo) || row.Ammo == "melee" ? "" : "  " + row.Ammo;
            text.AppendLine($"{row.Callsign}  {row.Name}  {row.Wounds}/{row.MaxWounds}  {row.Cover}{ammo}{(row.Alive ? "" : "  DOWN")}");
        }
        text.AppendLine();
        text.AppendLine("Combat Log");
        if (!string.IsNullOrEmpty(view.CombatLogHeader))
            text.AppendLine(view.CombatLogHeader);
        foreach (var line in view.CombatLog.Take(10))
            text.AppendLine(line);

        if (view.PendingReaction)
        {
            text.AppendLine();
            text.AppendLine(view.ReactionPrompt);
            Add(actions, "Dodge [Reaction]", "", () => shell.ResolveReaction("dodge"));
            if (view.CanParry)
                Add(actions, "Parry [Reaction]", "", () => shell.ResolveReaction("parry"));
            Add(actions, "Take the Hit", "", () => shell.ResolveReaction("take_hit"));
        }
        else if (view.Status == "active" && view.PlayerTurn)
        {
            foreach (var action in view.Actions)
            {
                var captured = action;
                Add(actions, captured.Label + (captured.Enabled ? "" : " (unavailable)"), captured.Reason, () => ApplyBattle(shell, captured.Id));
                actions[^1].Unavailable = !captured.Enabled;
            }
            foreach (var foe in view.Roster.Where(row => row.IsFoe && row.Alive))
            {
                var unitId = foe.UnitId;
                Add(actions, "Target " + foe.Callsign + " " + foe.Name, "", () => shell.SelectTarget(unitId));
            }
        }
        else if (view.Status == "active")
        {
            Add(actions, view.EnemyTurnLabel, "", () => shell.StepAiUntilPlayer());
        }
        if (view.Status != "active")
            Add(actions, view.LeaveLabel, "", () => { shell.LeaveBattle(); return true; });
        Add(actions, "Inspect Loadout", "", () => { shell.OpenLoadout(); return true; });
        WriteActions(text, actions);
    }

    static bool ApplyBattle(GameShell shell, string actionId)
    {
        return actionId switch
        {
            "attack" => shell.Attack(),
            "semi_burst" => shell.SemiBurst(),
            "full_burst" => shell.FullBurst(),
            "aim" => shell.Aim(),
            "reload" => shell.Reload(),
            "clear_jam" => shell.ClearJam(),
            "stance" => shell.DefensiveStance(),
            "end_turn" => shell.EndTurn(),
            "half_move" => TryMove(shell, "half_move"),
            "full_move" => TryMove(shell, "full_move"),
            "disengage" => TryMove(shell, "disengage"),
            _ when actionId.StartsWith("use_power:", StringComparison.Ordinal) => TryPower(shell, actionId["use_power:".Length..]),
            _ when actionId.StartsWith("end_sustain:", StringComparison.Ordinal) => shell.EndSustainedPower(actionId["end_sustain:".Length..]),
            _ => false,
        };
    }

    static bool TryMove(GameShell shell, string kind)
    {
        shell.BeginPendingAction(kind);
        var tile = shell.Battle().Tiles.FirstOrDefault(item => item.Reachable);
        if (tile is null) return false;
        return shell.ClickTile(tile.X, tile.Y);
    }

    static bool TryPower(GameShell shell, string powerId)
    {
        var view = shell.Battle();
        var foe = view.Roster.FirstOrDefault(row => row.IsFoe && row.Alive);
        if (foe is not null && shell.UsePower(powerId, foe.UnitId))
            return true;
        var ally = view.Roster.FirstOrDefault(row => !row.IsFoe && row.Alive);
        return ally is not null && shell.UsePower(powerId, ally.UnitId);
    }

    static void RenderEpilogue(GameShell shell, StringBuilder text, List<ActionItem> actions)
    {
        var view = shell.Epilogue();
        text.AppendLine(view.Title);
        text.AppendLine(view.Summary);
        foreach (var ending in view.Endings)
            text.AppendLine(ending);
        Add(actions, "Return to Title", "", () => { shell.ReturnFromEpilogue(); return true; });
        WriteActions(text, actions);
    }

    static void WriteActions(StringBuilder text, List<ActionItem> actions)
    {
        text.AppendLine();
        text.AppendLine("Actions");
        for (var i = 0; i < actions.Count; i++)
        {
            text.AppendLine($"{i + 1}. {actions[i].Label}");
            if (!string.IsNullOrWhiteSpace(actions[i].Detail))
                text.AppendLine("   " + actions[i].Detail);
        }
    }

    static void Add(List<ActionItem> actions, string label, string detail, Func<bool> apply) =>
        actions.Add(new ActionItem { Label = label, Detail = detail, Apply = apply });

    static string TerrainGlyph(string terrain) => terrain switch
    {
        "impassable" => "#",
        "high_cover" => "H",
        "low_cover" => "c",
        "difficult" => ",",
        "hazard" => "!",
        _ => "·",
    };
}

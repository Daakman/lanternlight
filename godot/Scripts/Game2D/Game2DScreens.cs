using Godot;
using VesperInquest.Core;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

public partial class Game2D : Node2D
{
    void RenderTitle()
    {
        var view = _shell.Title();
        _body.AddChild(MakeLabel(view.Subtitle, 18, Gold));
        _body.AddChild(MakeWrap(view.Briefing));
        _body.AddChild(MakeButton("Start New Emberreach Campaign", () => { _shell.StartNewCampaign(); Render(); }));
        _body.AddChild(MakeButton("Load Saved Game", () => { _shell.OpenLoad(); Render(); }, view.CanLoad));
        _body.AddChild(MakeButton("Quick Tactical Skirmish", () => { _shell.QuickSkirmish(); Render(); }));
        _body.AddChild(MakeButton("Quit", () => GetTree().Quit()));
    }

    void RenderLoad()
    {
        var slots = _shell.ListSaveSlots();
        _body.AddChild(MakeWrap(slots.Count == 0 ? "No saved slots yet." : "Choose a slot:"));
        foreach (var slot in slots)
        {
            var name = slot;
            _body.AddChild(MakeButton($"Load {name}", () => { _shell.LoadGame(name); Render(); }));
        }
        PinFooter(MakeButton("Back", () => { _shell.GoTitle(); Render(); }));
    }

    void RenderSave()
    {
        _body.AddChild(MakeWrap("Choose a slot. Occupied slots ask you to confirm overwrite."));
        var occupied = _shell.ListSaveSlots().ToHashSet();
        foreach (var slot in GameShell.NamedSaveSlots)
        {
            var name = slot;
            if (occupied.Contains(name))
                _body.AddChild(MakeButton($"Overwrite {name}", () => { _shell.SaveGame(name, overwrite: true); Render(); }));
            else
                _body.AddChild(MakeButton($"Save to {name}", () => { _shell.SaveGame(name, overwrite: false); Render(); }));
        }
        PinFooter(MakeButton("Back", () => { _shell.CloseSave(); Render(); }));
    }

    void RenderCharGen()
    {
        var view = _shell.CharGenScreen();
        _body.AddChild(MakeLabel($"Step {view.Step + 1}: {view.StepName}", 18, Gold));
        if (!string.IsNullOrEmpty(view.Summary))
            _body.AddChild(MakeWrap(view.Summary));
        switch (view.Step)
        {
            case 0:
                _nameEdit = new LineEdit { Text = view.Name, PlaceholderText = "Acolyte name", SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
                StyleField(_nameEdit);
                _nameEdit.TextChanged += text => _shell.SetCharGenName(text);
                _body.AddChild(_nameEdit);
                break;
            case 1:
                AddOptions(view.Homeworlds, id => { _shell.SelectHomeworld(id); Render(); }, view.HomeworldId);
                break;
            case 2:
                AddOptions(view.Backgrounds, id => { _shell.SelectBackground(id); Render(); }, view.BackgroundId);
                break;
            case 3:
                AddOptions(view.Careers, id => { _shell.SelectCareer(id); Render(); }, view.CareerId);
                break;
            case 4:
                _body.AddChild(MakeButton("Rolled characteristics", () => { _shell.SetStatMode("rolled"); _shell.RollCharacteristics(); Render(); }));
                _body.AddChild(MakeButton("Point-buy characteristics", () => { _shell.SetStatMode("point_buy"); Render(); }));
                if (view.StatMode == "rolled")
                    _body.AddChild(MakeButton("Roll 2d10 + 20", () => { _shell.RollCharacteristics(); Render(); }));
                else
                {
                    _body.AddChild(MakeLabel($"Point-buy remaining: {view.PointBuyRemaining}", 14, Gold));
                    foreach (var id in new[] { "mel", "mrk", "str", "tgh", "agil", "int", "per", "wp", "prs" })
                    {
                        var row = new HBoxContainer();
                        var stat = id;
                        row.AddChild(MakeLabel($"{CharLabel(stat)}  {view.Characteristics.GetValueOrDefault(stat, 25 + view.PointBuy.GetValueOrDefault(stat))}", 14, Parchment));
                        var spent = view.PointBuy.GetValueOrDefault(stat);
                        row.AddChild(MakeButton("-", () => { _shell.SetPointBuy(stat, spent - 1); Render(); }, spent > 0));
                        row.AddChild(MakeButton("+", () => { _shell.SetPointBuy(stat, spent + 1); Render(); }, spent < 15 && view.PointBuyRemaining > 0));
                        _body.AddChild(row);
                    }
                }
                if (view.Characteristics.Count > 0)
                    _body.AddChild(MakeWrap(string.Join("   ", view.Characteristics.Select(p => $"{CharLabel(p.Key)} {p.Value}"))));
                break;
            case 5:
                _body.AddChild(MakeLabel("Skill", 14, Gold));
                AddOptions(view.Skills, id => { _shell.SelectSkill(id); Render(); }, view.SkillChoice);
                _body.AddChild(MakeLabel("Talent", 14, Gold));
                AddOptions(view.Talents, id => { _shell.SelectTalent(id); Render(); }, view.TalentChoice);
                break;
            case 6:
                _body.AddChild(MakeButton(
                    view.CanRollOmenPackage ? "Roll wounds, Lantern-Sparks, and omen" : "Wounds, Lantern-Sparks, and omen rolled",
                    () => { _shell.RollOmenPackage(); Render(); },
                    view.CanRollOmenPackage));
                if (view.OmenRoll is not null)
                    _body.AddChild(MakeWrap(view.Summary));
                break;
            case 7:
                _body.AddChild(MakeLabel("Choose starting equipment. Stats are shown under each kit.", 14, Gold));
                if (!string.IsNullOrEmpty(view.BaselineGearNote))
                    _body.AddChild(MakeWrap(view.BaselineGearNote));
                AddOptions(view.Loadouts, id => { _shell.SelectLoadout(id); Render(); }, view.LoadoutId);
                break;
            case 8:
                foreach (var recruit in view.Recruits)
                    _body.AddChild(MakeWrap($"{recruit.Name} · {recruit.Role} · Wounds {recruit.Wounds}/{recruit.MaxWounds}"));
                if (!string.IsNullOrEmpty(view.OmenName))
                    _body.AddChild(MakeWrap(string.IsNullOrEmpty(view.OmenDescription)
                        ? $"Omen: {view.OmenName}"
                        : $"Omen: {view.OmenName} — {view.OmenDescription}"));
                _body.AddChild(MakeWrap(string.IsNullOrEmpty(view.RetinueNote)
                    ? "The Magister may assign other acolytes to your retinue as deemed necessary."
                    : view.RetinueNote));
                _body.AddChild(MakeButton("Begin the Emberreach Arc", () => { _shell.FinishCharGen(); Render(); }, view.CanFinish || view.Recruits.Count == 0));
                break;
        }
        var nav = new HBoxContainer();
        nav.AddChild(MakeButton("Back", () =>
        {
            if (view.Step == 0 && view.Recruits.Count == 0) _shell.GoTitle();
            else _shell.BackCharGen();
            Render();
        }));
        if (view.Step < 8)
            nav.AddChild(MakeButton("Continue", () =>
            {
                if (view.Step == 0 && _nameEdit is not null && GodotObject.IsInstanceValid(_nameEdit))
                    _shell.SetCharGenName(_nameEdit.Text);
                _shell.AdvanceCharGen();
                Render();
            }, view.CanAdvance || view.Step == 6));
        PinFooter(nav);
    }

    void AddBrenDutyToggle(HubView view)
    {
        if (!view.Party.Any(member => member.Id == GameShell.CompanionBrenId || (member.Name == "Acolyte Bren" && member.Id != view.Party[0].Id)))
            return;
        var bren = view.Party.First(member => member.Id == GameShell.CompanionBrenId || (member.Name == "Acolyte Bren" && member.Id != view.Party[0].Id));
        _body.AddChild(MakeButton(bren.Active ? "Leave Acolyte Bren at the Safe House" : "Take Acolyte Bren with the retinue",
            () => { _shell.ToggleBrenAccompanying(); Render(); }));
        if (!string.IsNullOrEmpty(view.BrenToggleDetail))
            _body.AddChild(MakeWrap(view.BrenToggleDetail));
    }

    void RenderHub()
    {
        var view = _shell.Hub();
        _body.AddChild(MakeLabel(view.SafehouseName, 18, Gold));
        var resources = MakeLabel(view.ResourceLine.Replace("Lantern-Sparks", "Lantern\u2011Sparks"), 16, Gold);
        resources.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _body.AddChild(resources);
        AddBrenDutyToggle(view);
        _body.AddChild(MakeWrap(view.Description));
        _body.AddChild(MakeWrap(view.SwayNote));
        _body.AddChild(MakeButton(view.LeaveLabel, () => { _shell.LeaveSafehouse(); Render(); }, view.CanLeave));
        if (!string.IsNullOrEmpty(view.LeaveDetail))
            _body.AddChild(MakeWrap(view.LeaveDetail));
        _body.AddChild(MakeButton("Inspect Loadout", () => { _shell.OpenLoadout(); Render(); }));
        if (!string.IsNullOrEmpty(view.InspectLoadoutDetail))
            _body.AddChild(MakeWrap(view.InspectLoadoutDetail));
        _body.AddChild(MakeButton("Spend Experience", () => { _shell.OpenSpendXp(); Render(); }));
        if (!string.IsNullOrEmpty(view.SpendXpDetail))
            _body.AddChild(MakeWrap(view.SpendXpDetail));
        if (_shell.RequisitionChoices().Count > 0)
            _body.AddChild(MakeButton("Requisition field stores", () => { _shell.OpenRequisition(); Render(); }));
        foreach (var power in _shell.LearnablePowerChoices())
        {
            var powerId = power.Id;
            _body.AddChild(MakeButton("Learn " + power.Label, () => { _shell.LearnPower(powerId); Render(); }, power.Enabled));
        }
        foreach (var power in _shell.KnownPowerChoices())
        {
            var powerId = power.Id;
            _body.AddChild(MakeButton("Focus " + power.Label, () => { _shell.FocusPower(powerId); Render(); }, power.Enabled));
        }
        foreach (var lead in _shell.HubLeadChoices())
        {
            var leadId = lead.Id;
            _body.AddChild(MakeButton("Follow " + lead.Label, () => { _shell.FollowLead(leadId); Render(); }, lead.Enabled));
        }
        if (!string.IsNullOrEmpty(view.CompanionNote))
            _body.AddChild(MakeWrap(view.CompanionNote));
        foreach (var faction in view.Factions)
            _body.AddChild(MakeLabel($"{faction.Name}: {faction.Standing} ({faction.Tier})", 13, Parchment));
        if (!string.IsNullOrEmpty(view.ResourceHelp))
            _body.AddChild(MakeWrap(view.ResourceHelp));
        if (!string.IsNullOrEmpty(view.TermHelp))
            _body.AddChild(MakeWrap(view.TermHelp));
        _body.AddChild(MakeLabel("Retinue", 16, Gold));
        if (view.Party.Count > 0 && view.Party.All(member => member.Id != _selectedMemberId))
            _selectedMemberId = view.Party[0].Id;
        foreach (var member in view.Party)
        {
            var id = member.Id;
            var mark = _selectedMemberId == id ? "▸ " : "";
            var duty = member.Active ? "accompanying" : "Safe House";
            _body.AddChild(MakeButton(
                $"{mark}{member.Name}  {member.Role}  Wounds {member.Wounds}/{member.MaxWounds}  Taint {member.Corruption}  Fracture {member.Fracture}  [{(string.IsNullOrEmpty(member.Assignment) ? "unassigned" : member.Assignment)}]  {duty}",
                () => { _selectedMemberId = id; Render(); }));
        }
        _downtimeAnchor = MakeLabel("Downtime action", 14, Gold);
        _body.AddChild(_downtimeAnchor);
        foreach (var action in view.Actions)
        {
            var actionId = action.Id;
            var mark = _selectedActionId == actionId ? "▸ " : "";
            _body.AddChild(MakeButton($"{mark}{action.Label}", () =>
            {
                _selectedActionId = actionId;
                if (actionId != "cultivate_contacts")
                    _selectedFactionId = "";
                if (!string.IsNullOrEmpty(_selectedMemberId) && actionId != "cultivate_contacts")
                    _shell.AssignDowntime(_selectedMemberId, _selectedActionId, null);
                Render();
            }, !string.IsNullOrEmpty(_selectedMemberId)));
            if (!string.IsNullOrEmpty(action.Detail))
                _body.AddChild(MakeWrap(action.Detail));
        }
        if (_selectedActionId == "cultivate_contacts")
        {
            _body.AddChild(MakeLabel("Faction", 14, Gold));
            foreach (var faction in view.Factions)
            {
                var factionId = faction.Id;
                var mark = _selectedFactionId == factionId ? "▸ " : "";
                _body.AddChild(MakeButton($"{mark}{faction.Name}", () =>
                {
                    _selectedFactionId = factionId;
                    if (!string.IsNullOrEmpty(_selectedMemberId))
                        _shell.AssignDowntime(_selectedMemberId, "cultivate_contacts", _selectedFactionId);
                    Render();
                }, !string.IsNullOrEmpty(_selectedMemberId)));
            }
        }
        if (!string.IsNullOrEmpty(view.NextTierId))
        {
            _body.AddChild(MakeButton($"Upgrade Safe House to {view.NextTierLabel}", () => { _shell.UpgradeSafehouse(); Render(); }));
            if (!string.IsNullOrEmpty(view.UpgradeDetail))
                _body.AddChild(MakeWrap(view.UpgradeDetail));
        }
        _body.AddChild(MakeLabel("Install upgrade", 14, Gold));
        foreach (var upgrade in view.Upgrades)
        {
            var upgradeId = upgrade.Id;
            if (upgrade.Enabled)
                _body.AddChild(MakeButton($"{upgrade.Label}", () => { _shell.InstallUpgrade(upgradeId); Render(); }));
            else if (view.Installed.Contains(upgrade.Id))
                _body.AddChild(MakeLabel($"{upgrade.Label} (installed)", 13, Gold));
            else
                _body.AddChild(MakeLabel($"{upgrade.Label} (locked)", 13, Muted));
            if (!string.IsNullOrEmpty(upgrade.Detail))
                _body.AddChild(MakeWrap(upgrade.Detail));
        }
        _body.AddChild(MakeButton("Assign remaining to Recuperate", () => { _shell.AssignAllDowntime(); Render(); }));
        if (!string.IsNullOrEmpty(view.AssignRemainingDetail))
            _body.AddChild(MakeWrap(view.AssignRemainingDetail));
        _body.AddChild(MakeButton("Resolve Cycle", () => { _shell.ResolveDowntime(); Render(); }));
        if (!string.IsNullOrEmpty(view.ResolveCycleDetail))
            _body.AddChild(MakeWrap(view.ResolveCycleDetail));
        _body.AddChild(MakeButton(view.LeaveLabel, () => { _shell.LeaveSafehouse(); Render(); }, view.CanLeave));
        if (!string.IsNullOrEmpty(view.LeaveDetail))
            _body.AddChild(MakeWrap(view.LeaveDetail));
        _body.AddChild(MakeButton("Save Game", () => { _shell.OpenSave(); Render(); }));
        if (!string.IsNullOrEmpty(view.SaveDetail))
            _body.AddChild(MakeWrap(view.SaveDetail));
        _body.AddChild(MakeButton("Return to Title", () => { _shell.GoTitle(); Render(); }));
        if (!string.IsNullOrEmpty(view.ReturnTitleDetail))
            _body.AddChild(MakeWrap(view.ReturnTitleDetail));
    }

    void RenderCase()
    {
        var view = _shell.Case();
        _body.AddChild(MakeLabel(view.CaseTitle, 18, Gold));
        _body.AddChild(MakeLabel(view.SceneTitle, 16, Parchment));
        _body.AddChild(MakeWrap(view.Prose));
        if (!string.IsNullOrEmpty(view.EndingTitle))
            _body.AddChild(MakeLabel(view.EndingTitle, 16, Gold));
        if (!string.IsNullOrEmpty(view.DebriefSummary))
            _body.AddChild(MakeWrap(view.DebriefSummary));
        _body.AddChild(MakeLabel($"Discretion {view.Discretion}  ·  {view.SealLabel}  ·  Lantern-Sparks {view.LanternSparks}  ·  Clues: {(view.Clues.Count == 0 ? "none" : string.Join(", ", view.Clues))}", 13, Muted));
        if (!string.IsNullOrEmpty(view.LoadoutSummary))
            _body.AddChild(MakeWrap(view.LoadoutSummary));
        if (!string.IsNullOrEmpty(view.CompanionNote))
            _body.AddChild(MakeWrap(view.CompanionNote));
        _body.AddChild(MakeButton("Inspect Loadout", () => { _shell.OpenLoadout(); Render(); }));
        if (view.InDialogue)
        {
            _body.AddChild(MakeLabel($"Conversation with {view.DialogueNpc}", 16, Gold));
            if (!string.IsNullOrEmpty(view.DialoguePrompt))
                _body.AddChild(MakeWrap(view.DialoguePrompt));
        }
        var outcome = string.IsNullOrEmpty(view.OutcomeNarrative) ? view.LastResult : view.OutcomeNarrative;
        if (!string.IsNullOrEmpty(outcome))
        {
            _body.AddChild(MakeLabel(view.Completed ? "Case ending" : "What unfolded", 15, Gold));
            _body.AddChild(MakeLabel(outcome, 15, Parchment));
        }
        if (view.PendingReroll)
            _body.AddChild(MakeLabel("The test failed. Spend a Lantern-Spark to reroll, or choose another action.", 14, Gold));
        if (view.PendingEncounter)
        {
            _body.AddChild(MakeLabel("A confrontation is waiting on the board.", 14, Gold));
            _body.AddChild(MakeButton(ConfrontationLabel(), EnterArmedCombat, CanFieldAcolyte()));
        }
        foreach (var choice in view.Choices)
        {
            var id = choice.Id;
            var label = choice.IsReroll || string.IsNullOrEmpty(choice.Requirement)
                ? choice.Label
                : choice.NeedsTest ? $"{choice.Label}  [{choice.Requirement}]" : choice.Label;
            _body.AddChild(MakeButton(label, () => { _shell.ChooseCase(id); Render(); }, choice.Enabled));
            if (!string.IsNullOrEmpty(choice.Description))
                _body.AddChild(MakeWrap(choice.Description));
        }
        if (view.Choices.Count == 0 && !view.PendingEncounter)
            _body.AddChild(MakeButton("Continue", () => { _shell.ContinueFromCase(); Render(); }));
        var row = new HBoxContainer();
        row.AddChild(MakeButton("Safe House", () => { _shell.OpenHub(); Render(); }));
        row.AddChild(MakeButton("Save Game", () => { _shell.OpenSave(); Render(); }));
        _body.AddChild(row);
    }

    void RenderLoadout()
    {
        var view = _shell.Loadout();
        _body.AddChild(MakeLabel(view.MemberName, 18, Gold));
        _body.AddChild(MakeWrap(view.Summary));
        foreach (var member in view.Party)
        {
            var id = member.Id;
            var mark = view.MemberId == id ? "▸ " : "";
            _body.AddChild(MakeButton($"{mark}{member.Name}", () => { _shell.OpenLoadout(id); Render(); }));
        }
        _body.AddChild(MakeLabel("Weapons", 14, Gold));
        foreach (var weapon in view.Weapons)
        {
            var id = weapon.Id;
            _body.AddChild(MakeButton($"Equip {weapon.Label}", () => { _shell.EquipWeapon(view.MemberId, id); Render(); }, weapon.Enabled));
            if (!string.IsNullOrEmpty(weapon.Detail))
                _body.AddChild(MakeWrap(weapon.Detail));
        }
        _body.AddChild(MakeLabel("Armour", 14, Gold));
        foreach (var armour in view.Armour)
        {
            var id = armour.Id;
            _body.AddChild(MakeButton($"Equip {armour.Label}", () => { _shell.EquipArmourPiece(view.MemberId, id); Render(); }, armour.Enabled));
            if (!string.IsNullOrEmpty(armour.Detail))
                _body.AddChild(MakeWrap(armour.Detail));
        }
        _body.AddChild(MakeLabel("Gear", 14, Gold));
        foreach (var gear in view.Gear)
            _body.AddChild(MakeWrap($"{gear.Label}: {gear.Detail}"));
        foreach (var item in view.Consumables)
        {
            var id = item.Id;
            _body.AddChild(MakeButton(item.Label, () => { _shell.UseConsumable(view.MemberId, id); Render(); }, item.Enabled));
        }
        PinFooter(MakeButton(view.ReturnLabel, () => { _shell.CloseLoadout(); Render(); }));
    }

    void RenderSpendXp()
    {
        var view = _shell.SpendXp();
        _body.AddChild(MakeLabel("Spend Experience", 18, Gold));
        _body.AddChild(MakeWrap(view.Summary));
        foreach (var member in view.Party)
        {
            var id = member.Id;
            var mark = view.MemberId == id ? "▸ " : "";
            _body.AddChild(MakeButton($"{mark}{member.Name}", () => { _shell.OpenSpendXp(id); Render(); }));
        }
        _body.AddChild(MakeLabel("Characteristic advances", 14, Gold));
        foreach (var advance in view.Characteristics)
        {
            var id = advance.Id;
            _body.AddChild(MakeButton($"Advance {advance.Label}", () => { _shell.BuyAdvance(view.MemberId, "characteristic", id); Render(); }, advance.Enabled));
            if (!string.IsNullOrEmpty(advance.Detail))
                _body.AddChild(MakeWrap(advance.Detail));
        }
        _body.AddChild(MakeLabel("Skill training", 14, Gold));
        foreach (var advance in view.Skills)
        {
            var id = advance.Id;
            _body.AddChild(MakeButton($"Train {advance.Label}", () => { _shell.BuyAdvance(view.MemberId, "skill", id); Render(); }, advance.Enabled));
            if (!string.IsNullOrEmpty(advance.Detail))
                _body.AddChild(MakeWrap(advance.Detail));
        }
        _body.AddChild(MakeLabel("Talents", 14, Gold));
        foreach (var talent in view.Talents)
        {
            var id = talent.Id;
            _body.AddChild(MakeButton($"Buy {talent.Label}", () => { _shell.BuyAdvance(view.MemberId, "talent", id); Render(); }, talent.Enabled));
            if (!string.IsNullOrEmpty(talent.Detail))
                _body.AddChild(MakeWrap(talent.Detail));
        }
        PinFooter(MakeButton(view.ReturnLabel, () => { _shell.CloseSpendXp(); Render(); }));
    }

    void RenderSparksPrompt()
    {
        _overlayLayer.Layer = 10;
        var memberId = _shell.PendingSparksMemberId;
        if (string.IsNullOrEmpty(memberId) || _shell.Party?.MemberById(memberId) is not { } member)
            return;
        // Keep this required choice above the exploration HUD and its open panels.
        _overlayLayer.Layer = 12;
        _overlayLayer.Visible = true;
        _overlayFill.Visible = true;
        _overlay.MouseFilter = Control.MouseFilterEnum.Stop;
        _root.Visible = true;
        _root.MouseFilter = Control.MouseFilterEnum.Stop;
        _body.AddChild(MakeLabel(member.Name + " is dying.", 18, Gold));
        _body.AddChild(MakeWrap("A Lantern-Spark can pull them back. Burning one spends it."));
        _body.AddChild(MakeButton("Burn a Lantern-Spark", () => { _shell.ResolveSparksChoice(true); Render(); }));
        _body.AddChild(MakeButton("Accept the death", () => { _shell.ResolveSparksChoice(false); Render(); }));
    }

    void RenderRequisition()
    {
        _body.AddChild(MakeLabel("Requisition", 20, Gold));
        _body.AddChild(MakeWrap("Choose stores to request. The roll uses that item's availability."));
        foreach (var item in _shell.RequisitionChoices())
        {
            var itemId = item.Id;
            _body.AddChild(MakeButton("Request " + item.Label, () => { _shell.RequisitionItem(itemId); Render(); }, item.Enabled));
            if (!string.IsNullOrEmpty(item.Detail))
                _body.AddChild(MakeWrap(item.Detail));
        }
        _body.AddChild(MakeButton("Return to the Safe House", () => { _shell.CloseRequisition(); Render(); }));
    }

    void RenderEpilogue()
    {
        var view = _shell.Epilogue();
        _body.AddChild(MakeLabel(view.Title, 20, Gold));
        _body.AddChild(MakeWrap(view.Summary));
        foreach (var ending in view.Endings)
            _body.AddChild(MakeLabel(ending, 13, Parchment));
        PinFooter(MakeButton("Return to Title", () => { _shell.ReturnFromEpilogue(); Render(); }));
    }
}

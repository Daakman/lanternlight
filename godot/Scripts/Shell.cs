using Godot;
using VesperInquest.Core;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

/// <summary>
/// Thin Godot Control shell over the headless GameShell controller.
/// Opening the project starts Title -> Character Creation -> Emberreach
/// cases, downtime, tactical combat, and the campaign epilogue.
/// </summary>
public partial class Shell : Control
{
    public static int? ForcedSeed;
    static readonly Color Iron = new("1a1612");
    static readonly Color PanelIron = new("241e18");
    static readonly Color Gold = new("d4a017");
    static readonly Color Parchment = new("e8dcc8");
    static readonly Color Muted = new("a89880");
    static readonly Color Danger = new("8b3a2a");
    static readonly Color Ally = new("3d5a3a");
    static readonly Color Foe = new("6a3030");
    static readonly Color Amber = new("e0a020");
    static readonly Color TileOpen = new("2a241c");

    GameShell _shell = null!;
    VBoxContainer _root = null!;
    Label _status = null!;
    Label _error = null!;
    ScrollContainer _bodyScroll = null!;
    VBoxContainer _body = null!;
    LineEdit? _nameEdit;
    ShellScreen? _lastScreen;
    int _lastCharGenStep = -1;
    string _selectedMemberId = "";
    string _selectedActionId = "recuperate";
    string _selectedFactionId = "";
    string _loadSlot = "emberreach";

    public override void _Ready()
    {
        SetAnchorsPreset(LayoutPreset.FullRect, false);
        var userDataDir = OS.GetUserDataDir();
        LegacySaveDirectoryMigration.Migrate(userDataDir);
        var saveDir = Path.Combine(userDataDir, "saves");
        var seed = 0;
        foreach (var arg in OS.GetCmdlineUserArgs())
        {
            if (arg.StartsWith("--seed=") && int.TryParse(arg["--seed=".Length..], out var parsed))
                seed = parsed;
        }
        if (seed == 0 && ForcedSeed is int forced)
            seed = forced;
        if (seed == 0)
            seed = (int)(Time.GetUnixTimeFromSystem() % int.MaxValue);
        if (seed == 0) seed = 1;
        _shell = new GameShell(FindDataDir(), seed: seed, saveDirectory: saveDir);
        BuildChrome();
        Render();
    }

    string FindDataDir()
    {
        var exeDir = Path.GetDirectoryName(OS.GetExecutablePath()) ?? "";
        foreach (var candidate in new[] { "res://data", "../data", "data", "res://../data", Path.Combine(exeDir, "data"), Path.Combine(exeDir, "..", "data") })
        {
            var path = candidate.StartsWith("res://") ? ProjectSettings.GlobalizePath(candidate) : candidate;
            if ((Directory.Exists(candidate) || Directory.Exists(path)) && File.Exists(Path.Combine(Directory.Exists(candidate) ? candidate : path, "chargen.json")))
                return Directory.Exists(candidate) ? candidate : path;
        }
        var dir = new DirectoryInfo(Directory.GetCurrentDirectory());
        while (dir is not null)
        {
            var candidate = Path.Combine(dir.FullName, "data");
            if (File.Exists(Path.Combine(candidate, "chargen.json"))) return candidate;
            dir = dir.Parent;
        }
        throw new InvalidOperationException("could not locate data/chargen.json");
    }

    void BuildChrome()
    {
        var bg = new ColorRect { Color = Iron, MouseFilter = MouseFilterEnum.Ignore };
        bg.SetAnchorsPreset(LayoutPreset.FullRect, false);
        AddChild(bg);

        _root = new VBoxContainer();
        _root.SetAnchorsPreset(LayoutPreset.FullRect, false);
        _root.OffsetLeft = 16;
        _root.OffsetTop = 12;
        _root.OffsetRight = -16;
        _root.OffsetBottom = -12;
        _root.AddThemeConstantOverride("separation", 8);
        AddChild(_root);

        _status = MakeLabel("Vesper Inquest", 22, Gold);
        _root.AddChild(_status);
        _error = MakeLabel("", 14, Danger);
        _root.AddChild(_error);

        _bodyScroll = new ScrollContainer { SizeFlagsVertical = SizeFlags.ExpandFill, SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _root.AddChild(_bodyScroll);
        _body = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _body.AddThemeConstantOverride("separation", 8);
        _bodyScroll.AddChild(_body);
    }

    void Render()
    {
        _nameEdit = null;
        foreach (var child in _body.GetChildren().ToArray())
        {
            _body.RemoveChild(child);
            child.QueueFree();
        }
        _error.Text = _shell.LastError;
        _status.Text = _shell.Screen switch
        {
            ShellScreen.Title => "Vesper Inquest  ·  The Emberreach Arc",
            ShellScreen.CharGen => "Character Creation",
            ShellScreen.Hub => "Safe House",
            ShellScreen.Case => "Case File",
            ShellScreen.Battle => "Tactical Grid",
            ShellScreen.Epilogue => "Campaign Epilogue",
            ShellScreen.Load => "Load Saved Game",
            ShellScreen.Save => "Save Game",
            ShellScreen.Loadout => "Loadout",
            ShellScreen.SpendXp => "Spend Experience",
            ShellScreen.Requisition => "Requisition",
            _ => "Vesper Inquest",
        };
        var chargenStep = _shell.Screen == ShellScreen.CharGen ? _shell.CharGenScreen().Step : -1;
        var resetScroll = _lastScreen != _shell.Screen
            || (_shell.Screen == ShellScreen.CharGen && _lastCharGenStep != chargenStep);
        _lastScreen = _shell.Screen;
        _lastCharGenStep = chargenStep;
        switch (_shell.Screen)
        {
            case ShellScreen.Title: RenderTitle(); break;
            case ShellScreen.CharGen: RenderCharGen(); break;
            case ShellScreen.Hub: RenderHub(); break;
            case ShellScreen.Case: RenderCase(); break;
            case ShellScreen.Battle: RenderBattle(); break;
            case ShellScreen.Epilogue: RenderEpilogue(); break;
            case ShellScreen.Load: RenderLoad(); break;
            case ShellScreen.Save: RenderSave(); break;
            case ShellScreen.Loadout: RenderLoadout(); break;
            case ShellScreen.SpendXp: RenderSpendXp(); break;
            case ShellScreen.Requisition: RenderRequisition(); break;
        }
        if (_shell.Screen is not ShellScreen.Hub)
            RenderShellSparksPrompt();
        if (resetScroll)
            _bodyScroll.ScrollVertical = 0;
    }

    void RenderTitle()
    {
        var view = _shell.Title();
        _body.AddChild(MakeLabel(view.Subtitle, 18, Gold));
        _body.AddChild(MakeWrap(view.Briefing));
        _body.AddChild(MakeButton("Start New Emberreach Campaign", () => { _shell.StartNewCampaign(); Render(); }));
        _body.AddChild(MakeButton("Load Saved Game", () => { _shell.OpenLoad(); Render(); }, view.CanLoad));
        _body.AddChild(MakeButton("Quick Tactical Skirmish", () => { _shell.QuickSkirmish(); Render(); }));
        _body.AddChild(MakeLabel("This is the secondary text-shell. The default game is res://Game2D.tscn.", 12, Muted));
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
        _body.AddChild(MakeButton("Back", () => { _shell.GoTitle(); Render(); }));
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
        _body.AddChild(MakeButton("Back", () => { _shell.CloseSave(); Render(); }));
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
                _nameEdit = new LineEdit { Text = view.Name, PlaceholderText = "Acolyte name" };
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
        _body.AddChild(nav);
    }

    void RenderHub()
    {
        var view = _shell.Hub();
        _body.AddChild(MakeLabel(view.SafehouseName, 18, Gold));
        _body.AddChild(MakeLabel(view.ResourceLine, 16, Gold));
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
        RenderShellSparksPrompt();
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
        if (view.Party.Any(member => member.Id == GameShell.CompanionBrenId || (member.Name == "Acolyte Bren" && member.Id != view.Party[0].Id)))
        {
            var bren = view.Party.First(member => member.Id == GameShell.CompanionBrenId || (member.Name == "Acolyte Bren" && member.Id != view.Party[0].Id));
            _body.AddChild(MakeButton(bren.Active ? "Leave Acolyte Bren at the Safe House" : "Take Acolyte Bren with the retinue",
                () => { _shell.ToggleBrenAccompanying(); Render(); }));
            if (!string.IsNullOrEmpty(view.BrenToggleDetail))
                _body.AddChild(MakeWrap(view.BrenToggleDetail));
        }
        _body.AddChild(MakeLabel("Downtime action", 14, Gold));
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
            _body.AddChild(MakeLabel(view.Completed ? "Case ending" : view.InDialogue ? "What unfolded" : "What unfolded", 15, Gold));
            _body.AddChild(MakeLabel(outcome, 15, Parchment));
        }
        if (view.PendingReroll)
            _body.AddChild(MakeLabel("The test failed. Spend a Lantern-Spark to reroll, or choose another action.", 14, Gold));
        if (view.PendingEncounter)
        {
            _body.AddChild(MakeLabel("A confrontation is waiting on the grid.", 14, Gold));
            _body.AddChild(MakeButton("Enter the confrontation", () => { _shell.EnterPendingEncounter(); Render(); }));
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

    void RenderBattle()
    {
        var guard = 0;
        var view = _shell.Battle();
        while (!view.PlayerTurn && !view.PendingReaction && view.Status == "active" && guard++ < 32)
        {
            _shell.StepAiUntilPlayer();
            view = _shell.Battle();
        }

        if (!string.IsNullOrEmpty(view.StatusBanner))
            _body.AddChild(MakeLabel(view.StatusBanner, 18, view.Status == "victory" ? Gold : Danger));
        if (!string.IsNullOrEmpty(view.Intro))
            _body.AddChild(MakeLabel(view.Intro, 12, Muted));

        var battleRow = new HBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        battleRow.AddThemeConstantOverride("separation", 12);

        var left = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        left.AddThemeConstantOverride("separation", 4);
        left.AddChild(MakeLabel($"Objective: {view.Objective}", 14, Gold));
        left.AddChild(MakeLabel($"{view.MapName}  ·  {view.TurnOrderStrip}", 13, Gold));
        left.AddChild(MakeLabel(view.TurnPrompt, 12, Parchment));

        var grid = new GridContainer { Columns = Math.Max(1, view.Width) };
        grid.AddThemeConstantOverride("h_separation", 2);
        grid.AddThemeConstantOverride("v_separation", 2);
        foreach (var tile in view.Tiles)
        {
            var x = tile.X;
            var y = tile.Y;
            var text = tile.UnitLabel ?? TerrainGlyph(tile.Terrain);
            var button = new Button { Text = text, CustomMinimumSize = new Vector2(30, 30), TooltipText = tile.Tooltip };
            button.AddThemeFontSizeOverride("font_size", 11);
            var bg = tile.IsAlly ? Ally : tile.IsFoe ? Foe : tile.Cover ? new Color("3a3424") : TileOpen;
            var border = tile.Active || tile.IsTarget ? Amber : tile.Reachable ? Gold : Muted;
            var borderWidth = tile.Active || tile.IsTarget ? 3 : 1;
            button.AddThemeColorOverride("font_color", tile.UnitId is null ? Muted : Parchment);
            button.AddThemeStyleboxOverride("normal", TileStyle(bg, border, borderWidth));
            button.AddThemeStyleboxOverride("hover", TileStyle(bg, Gold, Math.Max(borderWidth, 2)));
            button.Pressed += () =>
            {
                try
                {
                    _shell.ClickTile(x, y);
                    Render();
                }
                catch (Exception ex) { _error.Text = ex.Message; }
            };
            grid.AddChild(button);
        }
        left.AddChild(grid);
        foreach (var line in view.Legend)
            left.AddChild(MakeLabel(line, 12, Parchment));
        battleRow.AddChild(left);

        var right = new VBoxContainer { CustomMinimumSize = new Vector2(360, 0), SizeFlagsHorizontal = SizeFlags.ExpandFill };
        right.AddThemeConstantOverride("separation", 4);
        right.AddChild(MakeLabel("Combat Actions", 14, Gold));
        if (!string.IsNullOrEmpty(view.ActionBudget))
            right.AddChild(MakeLabel(view.ActionBudget, 13, Gold));
        if (!string.IsNullOrEmpty(view.CombatHelp) && view.Status == "active")
            right.AddChild(MakeWrap(view.CombatHelp));
        if (!string.IsNullOrEmpty(view.LoadoutSummary))
            right.AddChild(MakeWrap(view.LoadoutSummary));
        right.AddChild(MakeCompactButton("Inspect Loadout", () => { _shell.OpenLoadout(); Render(); }));
        right.AddChild(MakeLabel("Click a reachable tile to move, or a hostile tile to target.", 11, Muted));
        if (view.PendingReaction)
        {
            right.AddChild(MakeWrap(view.ReactionPrompt));
            right.AddChild(MakeCompactButton("Dodge [Reaction]", () => { _shell.ResolveReaction("dodge"); Render(); }, view.CanDodge));
            right.AddChild(MakeCompactButton("Parry [Reaction]", () => { _shell.ResolveReaction("parry"); Render(); }, view.CanParry));
            right.AddChild(MakeCompactButton("Take the Hit", () => { _shell.ResolveReaction("take_hit"); Render(); }));
        }
        else
        {
            var actionRowA = new HBoxContainer();
            actionRowA.AddThemeConstantOverride("separation", 4);
            foreach (var action in view.Actions.Take(4))
            {
                var captured = action;
                actionRowA.AddChild(MakeCompactButton(captured.Label, () => { InvokeBattleAction(captured.Id); Render(); }, captured.Enabled));
            }
            right.AddChild(actionRowA);
            var actionRowB = new HBoxContainer();
            actionRowB.AddThemeConstantOverride("separation", 4);
            foreach (var action in view.Actions.Skip(4))
            {
                var captured = action;
                actionRowB.AddChild(MakeCompactButton(captured.Label, () => { InvokeBattleAction(captured.Id); Render(); }, captured.Enabled));
            }
            right.AddChild(actionRowB);
            foreach (var action in view.Actions.Where(a => !a.Enabled && !string.IsNullOrEmpty(a.Reason)))
                right.AddChild(MakeLabel($"{action.Label}: {action.Reason}", 11, Muted));
        }
        if (!view.PlayerTurn && !view.PendingReaction && view.Status == "active")
            right.AddChild(MakeCompactButton(view.EnemyTurnLabel, () => { _shell.StepAiUntilPlayer(); Render(); }));
        if (view.Status != "active")
            right.AddChild(MakeCompactButton(view.LeaveLabel, () => { _shell.LeaveBattle(); Render(); }));

        right.AddChild(MakeLabel("Unit Roster", 14, Gold));
        foreach (var row in view.Roster)
        {
            var unitId = row.UnitId;
            var mark = row.Active ? "★ " : row.IsTarget ? "◎ " : "";
            var status = row.Alive ? "" : "  DOWN";
            var ammo = string.IsNullOrEmpty(row.Ammo) || row.Ammo == "melee" ? "" : $"  {row.Ammo}";
            var text = $"{mark}{row.Callsign}  {row.Name}  {row.Wounds}/{row.MaxWounds}  {row.Cover}{ammo}{status}";
            if (row.IsFoe && row.Alive)
                right.AddChild(MakeCompactButton($"Target {text}", () => { _shell.SelectTarget(unitId); Render(); }));
            else
                right.AddChild(MakeLabel(text, 12, row.IsFoe ? Danger : Parchment));
        }

        right.AddChild(MakeLabel("Combat Log", 14, Gold));
        if (!string.IsNullOrEmpty(view.CombatLogHeader))
            right.AddChild(MakeLabel(view.CombatLogHeader, 12, Gold));
        foreach (var line in view.CombatLog.Take(10))
            right.AddChild(MakeLabel(line, 11, Muted));
        battleRow.AddChild(right);
        _body.AddChild(battleRow);
    }

    static StyleBoxFlat TileStyle(Color bg, Color border, int width) => new()
    {
        BgColor = bg,
        BorderColor = border,
        BorderWidthBottom = width,
        BorderWidthTop = width,
        BorderWidthLeft = width,
        BorderWidthRight = width,
        ContentMarginLeft = 2,
        ContentMarginRight = 2,
        ContentMarginTop = 2,
        ContentMarginBottom = 2,
    };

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
        _body.AddChild(MakeButton(view.ReturnLabel, () => { _shell.CloseLoadout(); Render(); }));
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
        _body.AddChild(MakeButton(view.ReturnLabel, () => { _shell.CloseSpendXp(); Render(); }));
    }

    void RenderShellSparksPrompt()
    {
        var memberId = _shell.PendingSparksMemberId;
        if (string.IsNullOrEmpty(memberId) || _shell.Party?.MemberById(memberId) is not { } member)
            return;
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

    string? LivingSelectedTarget()
    {
        var selected = _shell.SelectedTargetId;
        if (string.IsNullOrEmpty(selected)) return null;
        return _shell.Battle().Roster.Any(row => row.UnitId == selected && row.IsFoe && row.Alive) ? selected : null;
    }

    void InvokeBattleAction(string actionId)
    {
        switch (actionId)
        {
            case "attack": _shell.Attack(LivingSelectedTarget()); break;
            case "semi_burst": _shell.SemiBurst(LivingSelectedTarget()); break;
            case "full_burst": _shell.FullBurst(LivingSelectedTarget()); break;
            case "aim": _shell.Aim(); break;
            case "half_move": _shell.BeginPendingAction("half_move"); break;
            case "full_move": _shell.BeginPendingAction("full_move"); break;
            case "reload": _shell.Reload(); break;
            case "clear_jam": _shell.ClearJam(); break;
            case "stance": _shell.DefensiveStance(); break;
            case "disengage": _shell.BeginPendingAction("disengage"); break;
            case "end_turn": _shell.EndTurn(); break;
        }
    }

    void RenderEpilogue()
    {
        var view = _shell.Epilogue();
        _body.AddChild(MakeLabel(view.Title, 20, Gold));
        _body.AddChild(MakeWrap(view.Summary));
        foreach (var ending in view.Endings)
            _body.AddChild(MakeLabel(ending, 13, Parchment));
        _body.AddChild(MakeButton("Return to Title", () => { _shell.ReturnFromEpilogue(); Render(); }));
    }

    void AddOptions(List<ShellOption> options, Action<string> pick, string? selected)
    {
        foreach (var option in options)
        {
            var id = option.Id;
            var mark = selected == id ? "▸ " : "";
            _body.AddChild(MakeButton($"{mark}{option.Label}", () => pick(id)));
            if (!string.IsNullOrEmpty(option.Detail))
                _body.AddChild(MakeWrap(option.Detail));
        }
    }

    static string CharLabel(string id) => id switch
    {
        "mel" => "Melee (MEL)",
        "mrk" => "Marksmanship (MRK)",
        "str" => "Strength (STR)",
        "tgh" => "Toughness (TGH)",
        "agil" => "Agility (AGIL)",
        "int" => "Intelligence (INT)",
        "per" => "Perception (PER)",
        "wp" => "Willpower (WP)",
        "prs" => "Presence (PRS)",
        _ => id.ToUpperInvariant(),
    };

    static string TerrainGlyph(string terrain) => terrain switch
    {
        "impassable" => "#",
        "high_cover" => "H",
        "low_cover" => "c",
        "difficult" => ",",
        "hazard" => "!",
        _ => "·",
    };

    Label MakeLabel(string text, int size, Color color)
    {
        var label = new Label { Text = text, AutowrapMode = TextServer.AutowrapMode.WordSmart };
        label.AddThemeColorOverride("font_color", color);
        label.AddThemeFontSizeOverride("font_size", size);
        return label;
    }

    Label MakeWrap(string text) => MakeLabel(text, 14, Parchment);

    Button MakeButton(string text, Action pressed, bool enabled = true)
    {
        var button = new Button { Text = text, Disabled = !enabled };
        button.AddThemeColorOverride("font_color", Parchment);
        button.AddThemeColorOverride("font_hover_color", Gold);
        button.AddThemeColorOverride("font_disabled_color", Muted);
        var style = new StyleBoxFlat { BgColor = PanelIron, BorderColor = Gold, BorderWidthBottom = 1, BorderWidthTop = 1, BorderWidthLeft = 1, BorderWidthRight = 1, ContentMarginLeft = 10, ContentMarginRight = 10, ContentMarginTop = 6, ContentMarginBottom = 6 };
        button.AddThemeStyleboxOverride("normal", style);
        button.Pressed += () =>
        {
            try { pressed(); }
            catch (Exception ex) { _error.Text = ex.Message; }
        };
        return button;
    }

    Button MakeCompactButton(string text, Action pressed, bool enabled = true)
    {
        var button = MakeButton(text, pressed, enabled);
        button.AddThemeFontSizeOverride("font_size", 12);
        var style = new StyleBoxFlat { BgColor = PanelIron, BorderColor = Gold, BorderWidthBottom = 1, BorderWidthTop = 1, BorderWidthLeft = 1, BorderWidthRight = 1, ContentMarginLeft = 6, ContentMarginRight = 6, ContentMarginTop = 3, ContentMarginBottom = 3 };
        button.AddThemeStyleboxOverride("normal", style);
        return button;
    }

    void StyleField(LineEdit edit)
    {
        edit.AddThemeColorOverride("font_color", Parchment);
        edit.AddThemeColorOverride("font_placeholder_color", Muted);
    }
}

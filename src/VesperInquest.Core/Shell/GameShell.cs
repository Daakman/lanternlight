using System.Text.Json;

namespace VesperInquest.Core;

/// <summary>Headless playable controller for the Emberreach campaign UI.
/// Godot scenes bind to the view-models; tests drive the same methods.</summary>
public sealed partial class GameShell
{
    static readonly string[] CharIds = ["mel", "mrk", "str", "tgh", "agil", "int", "per", "wp", "prs"];
    public const string CompanionBrenId = "companion_bren";
    public const string CompanionSeraId = "companion_sera";
    public const string CompanionHoltId = "companion_holt";

    readonly string _dataDir;
    readonly CharGenCatalog _chargenCatalog;
    readonly DowntimeCatalog _downtime;
    readonly CampaignCatalog _campaign;
    readonly BestiaryCatalog _bestiary;
    readonly TurnOrderCatalog _turnOrder;
    readonly JsonElement _maps;
    readonly GameData _gameData;
    readonly ShellContent _shellContent;
    IShellRandom _rng;
    readonly BattleController _battle;
    readonly CharGenController _charGen;
    readonly SaveLoadController _saveLoad;
    readonly LoadoutController _loadout;
    readonly ProgressionController _progression;

    ShellScreen _screen = ShellScreen.Title;
    public ShellScreen Screen
    {
        get => _screen;
        private set
        {
            ShellTransitions.Require(value, TransitionContext());
            _screen = value;
        }
    }
    public string LastError { get; private set; } = "";
    public string LastMessage { get; private set; } = "";
    public int Seed { get; private set; }
    public string SaveDirectory { get; }
    public RetinueParty? Party { get; private set; }
    public CampaignRunState? CampaignState { get; private set; }
    public TacticalEncounterState? Encounter => _battle.Encounter;
    public int? ForcedRoll { get; set; }
    public int? ForcedTarget { get; set; }

    string? _pausedSceneId;
    string? _pausedCaseId;
    readonly HashSet<string> _introducedMembers = new(StringComparer.Ordinal);
    string _openDialogueNpc = "";
    string _dialogueSceneId = "";
    bool _brenDutyDecided;
    string _arrivalSceneId = "";
    bool _arrivalDismissed;
    int _arrivalRevision;
    public static readonly string[] NamedSaveSlots = ["slot_1", "slot_2", "slot_3"];

    /// <summary>Scene identifier of the arrival banner the UI last tracked,
    /// or "" when no arrival has been recorded. Persisted in the shell
    /// section of saves so a dismissed banner does not return on load.</summary>
    public string ArrivalSceneId => _arrivalSceneId;

    /// <summary>Whether the arrival banner for <see cref="ArrivalSceneId"/>
    /// was dismissed or replaced. A new scene identifier clears it.</summary>
    public bool ArrivalDismissed => _arrivalDismissed;

    /// <summary>Bumped whenever the arrival state changes, so a UI instance
    /// can tell a load (or a new campaign) reset it and re-evaluate.</summary>
    public int ArrivalRevision => _arrivalRevision;

    /// <summary>Records the UI arrival state for <paramref name="sceneId"/>.
    /// Called by the UI when a banner is shown, dismissed, or replaced.</summary>
    public void SetArrivalState(string sceneId, bool dismissed)
    {
        var id = sceneId ?? "";
        if (string.Equals(_arrivalSceneId, id, StringComparison.Ordinal) && _arrivalDismissed == dismissed)
            return;
        _arrivalSceneId = id;
        _arrivalDismissed = dismissed;
        _arrivalRevision++;
    }

    internal void RestoreArrivalState(string sceneId, bool dismissed)
    {
        _arrivalSceneId = sceneId ?? "";
        _arrivalDismissed = dismissed;
        _arrivalRevision++;
    }

    internal void RollbackArrivalState(string sceneId, bool dismissed, int revision)
    {
        _arrivalSceneId = sceneId ?? "";
        _arrivalDismissed = dismissed;
        _arrivalRevision = revision;
    }

    internal void ResetArrivalState()
    {
        _arrivalSceneId = "";
        _arrivalDismissed = false;
        _arrivalRevision++;
    }

    public GameShell(string? dataDir = null, int seed = 42, string? saveDirectory = null)
    {
        if (string.IsNullOrWhiteSpace(saveDirectory))
            throw new ArgumentException("saveDirectory is required and must be a non-empty path.", nameof(saveDirectory));
        _dataDir = dataDir ?? CaseEngine.DefaultDataDir();
        TacticalLoop.BindDataDirectory(_dataDir);
        Seed = seed;
        _rng = new ShellLcg(seed);
        SaveDirectory = saveDirectory!;
        _chargenCatalog = CharGen.LoadChargenData(Path.Combine(_dataDir, "chargen.json"));
        _downtime = Downtime.LoadDowntime(Path.Combine(_dataDir, "downtime.json"));
        _bestiary = Bestiary.LoadBestiary(Path.Combine(_dataDir, "bestiary.json"));
        _campaign = Campaign.LoadCampaign(Path.Combine(_dataDir, "campaigns", "emberreach_arc.json"), _dataDir, _bestiary);
        _turnOrder = TacticalLoop.LoadTurnOrder(Path.Combine(_dataDir, "turn_order.json"));
        _maps = TacticalGrid.LoadTacticalMaps(Path.Combine(_dataDir, "tactical_maps.json"));
        _gameData = GameData.LoadFromDirectory(_dataDir);
        _shellContent = ShellContent.FromGameData(_gameData);
        foreach (var companionId in new[] { CompanionBrenId, CompanionSeraId, CompanionHoltId })
            _ = _shellContent.CompanionById(companionId);
        if (_shellContent.AssignedCompanionId != CompanionBrenId)
            throw new InvalidDataException("shell_content.json companion ids must match the public GameShell companion constants");
        _battle = new BattleController(this);
        _charGen = new CharGenController(this);
        _saveLoad = new SaveLoadController(this);
        _loadout = new LoadoutController(this);
        _progression = new ProgressionController(this);
        Directory.CreateDirectory(SaveDirectory);
    }

    public TitleView Title()
    {
        var slots = ListSaveSlots();
        return new TitleView
        {
            Briefing = _campaign.Root.GetProperty("briefing").GetString() ?? "",
            CanLoad = slots.Count > 0,
            SaveSlots = slots,
        };
    }

    public CharGenView CharGenScreen() => _charGen.CharGenScreen();

    public HubView Hub()
    {
        var hub = RequireHub();
        var tier = Downtime.TierById(_downtime, hub.SafehouseTier);
        var next = NextTier(hub.SafehouseTier);
        var view = new HubView
        {
            SafehouseTier = hub.SafehouseTier,
            SafehouseName = tier.GetProperty("name").GetString() ?? hub.SafehouseTier,
            Sway = hub.Sway,
            Discretion = hub.Discretion,
            Heat = hub.Heat,
            Cycle = hub.Cycle,
            NextTierId = next?.GetProperty("id").GetString(),
            NextTierLabel = next is null ? "" : next.Value.GetProperty("name").GetString() ?? "",
            Installed = [.. hub.Upgrades],
            CanLaunchCase = CampaignState is { Phase: "case" } || CampaignState is { Phase: "downtime" },
            LaunchLabel = CampaignState?.Phase == "downtime" ? "Resolve Cycle and Launch Next Case" : "Launch Next Case",
            Description = HubCopy("place", tier.TryGetProperty("description", out var tierDesc) ? tierDesc.GetString() ?? "" : ""),
            SwayNote = HubCopy("sway_earn", "Earn Sway by closing cases, Magister commendations, key leads, and Cultivate Contacts."),
            LeaveLabel = LeaveSafehouseLabel(),
            CanLeave = true,
            LanternSparks = LeadSparksSafe(),
            PartyXp = hub.ListMembers().Sum(member => SnapshotOf(member).Xp),
            LeaveDetail = CampaignState?.Phase == "downtime"
                ? HubCopy("leave_next_detail", "Resolves the current downtime week if needed, then opens the next Emberreach case.")
                : HubCopy("leave_case_detail", "Returns you to the exact case scene you left, including the Magister's Study."),
            InspectLoadoutDetail = HubCopy("inspect_loadout", "Opens the loadout screen so you can inspect and swap weapons, armour, and usable gear."),
            SpendXpDetail = HubCopy("spend_xp", "Opens the experience ledger so any retinue member can spend available XP on characteristic advances, skill training, or talents. Each line shows the XP cost before you buy."),
            AssignRemainingDetail = HubCopy("assign_remaining", "Assigns every unassigned accompanying acolyte to Recuperate, which heals wounds and clears Fatigue."),
            ResolveCycleDetail = HubCopy("resolve_cycle", "Spends the week's downtime assignments, pays upkeep, and advances the campaign. Unassigned acolytes Recuperate."),
            SaveDetail = HubCopy("save_game", "Opens three save slots. Occupied slots ask you to confirm overwrite before they are replaced."),
            ReturnTitleDetail = HubCopy("return_title", "Returns to the title screen. Unsaved progress since the last save is not kept."),
            UpgradeDetail = next is null
                ? HubCopy("upgrade_detail", "The Safe House is already at the highest tier.")
                : $"Costs {next.Value.GetProperty("upgrade_cost").GetInt32()} Sway. Capacity becomes {next.Value.GetProperty("capacity").GetInt32()} accompanying acolytes. {HubCopy("upgrade_detail", "A higher tier raises capacity and improves recovery.")}",
            ResourceHelp = HubCopy("resource_help", "Heat is harbour attention. Cycle is the downtime week. XP is experience. Lantern-Sparks reroll one failed investigation."),
            TermHelp = string.Join(" ", new[]
            {
                HubCopy("lost_to_hollow", "Lost-to-Hollow: Hollow-Taint has taken the acolyte past recovery."),
                HubCopy("mind_shattered", "Mind-shattered: Mental Fracture has broken the acolyte's nerve."),
                HubCopy("tagged_gear", "Tagged gear: kit marked damaged or spent in the field."),
            }),
            Upkeep = tier.GetProperty("upkeep_sway").GetInt32(),
            Capacity = tier.GetProperty("capacity").GetInt32(),
            NextTierCost = next?.GetProperty("upgrade_cost").GetInt32() ?? 0,
            BrenToggleDetail = BrenMember() is { } brenMember
                ? (brenMember.Active
                    ? HubCopy("bren_leave", "Acolyte Bren stays at the Safe House and does not walk the case with the retinue.")
                    : HubCopy("bren_take", "Acolyte Bren checks his field kit and accompanies the retinue onto the case."))
                : "",
        };
        view.ResourceLine = $"Sway {view.Sway}  ·  Discretion {view.Discretion}  ·  Heat {view.Heat}  ·  Lantern-Sparks {view.LanternSparks}  ·  XP {view.PartyXp}  ·  Cycle {view.Cycle}  ·  Upkeep {view.Upkeep}  ·  Capacity {view.Capacity}";
        view.CompanionNote = CompanionNote();
        foreach (var faction in _downtime.Root.GetProperty("factions").EnumerateArray())
        {
            var id = faction.GetProperty("id").GetString()!;
            var standing = hub.FactionStanding.GetValueOrDefault(id);
            var band = Downtime.GetFactionTier(standing, _downtime);
            view.Factions.Add(new ShellFactionRow
            {
                Id = id,
                Name = faction.GetProperty("name").GetString() ?? id,
                Standing = standing,
                Tier = Convert.ToString(band.GetValueOrDefault("label") ?? band.GetValueOrDefault("id")) ?? "",
            });
        }
        foreach (var member in hub.ListMembers())
        {
            var snapshot = SnapshotOf(member);
            var id = SaveLoad.Str(member, "id");
            if (!IsIntroduced(id, SaveLoad.Str(member, "name", snapshot.Name)))
                continue;
            hub.Assignments.TryGetValue(id, out var assignment);
            view.Party.Add(new ShellPartyRow
            {
                Id = id,
                Name = SaveLoad.Str(member, "name", snapshot.Name),
                Role = snapshot.CareerRankTitle,
                Wounds = snapshot.Wounds,
                MaxWounds = snapshot.MaxWounds,
                Corruption = snapshot.Corruption,
                Fracture = snapshot.Fracture,
                Assignment = assignment is null ? "" : assignment.GetValueOrDefault("action_id") ?? "",
                Active = SaveLoad.Bool(member, "active", true),
                Specialty = CareerDisplayName(snapshot.CareerId, snapshot.CareerRankTitle),
                LostToHollow = snapshot.LostToHollow,
                MindShattered = snapshot.MindShattered,
                TaggedGear = snapshot.Gear.Count > 0 && snapshot.ConsumableUses.Values.Any(uses => uses <= 0),
            });
        }
        foreach (var upgrade in _downtime.Root.GetProperty("upgrades").EnumerateArray())
        {
            var id = upgrade.GetProperty("id").GetString()!;
            view.Upgrades.Add(new ShellOption
            {
                Id = id,
                Label = upgrade.GetProperty("name").GetString() ?? id,
                Detail = $"Sway {upgrade.GetProperty("sway_cost").GetInt32()} · min {Downtime.TierById(_downtime, upgrade.GetProperty("min_tier").GetString() ?? hub.SafehouseTier).GetProperty("name").GetString()}. {(upgrade.TryGetProperty("description", out var upgradeDesc) ? upgradeDesc.GetString() ?? "" : "")}{(hub.Upgrades.Contains(id) ? "" : TierRank(hub.SafehouseTier) < TierRank(upgrade.GetProperty("min_tier").GetString() ?? "") ? " Locked until that Safe House tier is reached." : "")}",
                Enabled = !hub.Upgrades.Contains(id) && TierRank(hub.SafehouseTier) >= TierRank(upgrade.GetProperty("min_tier").GetString() ?? ""),
            });
        }
        foreach (var action in _downtime.Root.GetProperty("actions").EnumerateArray())
        {
            view.Actions.Add(new ShellOption
            {
                Id = action.GetProperty("id").GetString()!,
                Label = action.GetProperty("name").GetString() ?? action.GetProperty("id").GetString()!,
                Detail = ActionDetail(action),
            });
        }
        return view;
    }

    public CaseView Case()
    {
        var state = RequireCampaign();
        ClearPausedSceneIfCaseChanged();
        if (state.CaseState is null || state.CurrentCaseId is null)
            throw new ShellRuleException("no_active_case", "no active case");
        state.CaseState.Heat = state.Hub.Heat;
        if (!_campaign.Cases[state.CurrentCaseId].GetProperty("scenes").TryGetProperty(state.CaseState.CurrentSceneId, out _))
            state.CaseState.CurrentSceneId = _campaign.Cases[state.CurrentCaseId].GetProperty("start_scene").GetString() ?? state.CaseState.CurrentSceneId;
        var caseDef = _campaign.Cases[state.CurrentCaseId];
        var scene = caseDef.GetProperty("scenes").GetProperty(state.CaseState.CurrentSceneId);
        var view = new CaseView
        {
            CaseId = state.CurrentCaseId,
            CaseTitle = caseDef.GetProperty("title").GetString() ?? state.CurrentCaseId,
            SceneId = state.CaseState.CurrentSceneId,
            SceneTitle = scene.GetProperty("title").GetString() ?? state.CaseState.CurrentSceneId,
            Prose = CaseEngine.SceneText(scene, state.CaseState),
            Discretion = state.CaseState.Discretion,
            Seals = state.CaseState.Seals,
            Clues = state.CaseState.CluesFound.Select(id =>
            {
                if (caseDef.GetProperty("clues").TryGetProperty(id, out var clue))
                    return clue.GetProperty("name").GetString() ?? id;
                return id;
            }).ToList(),
            LastResult = LastMessage,
            OutcomeNarrative = LastMessage,
            Completed = state.CaseState.Completed,
            PendingEncounter = state.CaseState.PendingEncounter is not null,
            LanternSparks = LeadSparks(),
            PendingReroll = state.CaseState.PendingReroll is not null,
            SealLabel = SealStatusLabel(state.CaseState.Seals),
            LoadoutSummary = _loadout.LeadLoadoutSummary(),
            CompanionNote = CompanionNote(),
        };
        if (state.CaseState.Debrief is { } debrief && state.CaseState.PendingEncounter is null)
        {
            view.EndingTitle = "";
            view.DebriefSummary = FormatDebrief(state, debrief, scene);
        }
        if (state.CaseState.Completed && state.CaseState.PendingEncounter is null)
        {
            view.Choices.Add(new ShellCaseChoice
            {
                Id = "continue_from_ending",
                Label = "Continue to the Safe House",
                Description = "Read the case ending, then return to the Safe House.",
            });
            return view;
        }
        if (!string.IsNullOrEmpty(_openDialogueNpc) && _dialogueSceneId != state.CaseState.CurrentSceneId)
        {
            _openDialogueNpc = "";
            _dialogueSceneId = "";
        }
        var available = CaseEngine.GetAvailableChoices(caseDef, state.CaseState).ToList();
        if (!string.IsNullOrEmpty(_openDialogueNpc))
        {
            view.InDialogue = true;
            view.DialogueNpc = _openDialogueNpc;
            view.DialoguePrompt = DialogueGreeting(_openDialogueNpc);
            if (view.OutcomeNarrative == view.DialoguePrompt)
            {
                view.LastResult = "";
                view.OutcomeNarrative = "";
            }
            if (_openDialogueNpc == "Acolyte Bren")
            {
                AddBrenDutyChoices(view);
            }
            else
            {
                foreach (var choice in available.Where(choice => DialogueNpc(choice) == _openDialogueNpc))
                    view.Choices.Add(BuildCaseChoice(choice, state.CaseState.CurrentSceneId, caseDef));
            }
            view.Choices.Add(new ShellCaseChoice
            {
                Id = "dialogue:close",
                Label = "Finish speaking / Step back",
                Description = $"End the conversation with {_openDialogueNpc} and return to the scene's main actions.",
            });
            if (state.CaseState.PendingReroll is { } dialoguePending && LeadSparks() >= 1)
            {
                var sparks = LeadSparks();
                var sparkWord = sparks == 1 ? "Spark" : "Sparks";
                view.Choices.Insert(0, new ShellCaseChoice
                {
                    Id = $"reroll:{dialoguePending.ChoiceId}",
                    Label = $"Spend Lantern-Spark to reroll: {dialoguePending.Label} ({sparks} {sparkWord} left)",
                    NeedsTest = true,
                    IsReroll = true,
                });
            }
            return view;
        }
        var openedNpcs = new HashSet<string>(StringComparer.Ordinal);
        foreach (var choice in available)
        {
            var npc = DialogueNpc(choice);
            if (!string.IsNullOrEmpty(npc))
            {
                if (!openedNpcs.Add(npc)) continue;
                view.Choices.Add(new ShellCaseChoice
                {
                    Id = $"dialogue:open:{npc}",
                    Label = npc == "Magister Ivelle" ? "Speak with Magister Ivelle" : $"Question {npc}",
                    Description = $"Open a conversation with {npc} and choose a question to ask.",
                });
                continue;
            }
            view.Choices.Add(BuildCaseChoice(choice, state.CaseState.CurrentSceneId, caseDef));
        }
        AddUnavailableSealChoices(view, caseDef, state.CaseState);
        if (CampaignState?.Hub.Leads is { Count: > 0 } leads)
        {
            foreach (var lead in leads)
            {
                var leadId = Convert.ToString(lead.GetValueOrDefault("id")) ?? "";
                var title = Convert.ToString(lead.GetValueOrDefault("title")) ?? "a rumour";
                if (leadId.Length == 0) continue;
                view.Choices.Add(new ShellCaseChoice
                {
                    Id = "follow_lead:" + leadId,
                    Label = "Follow the rumour: " + title,
                    Description = Convert.ToString(lead.GetValueOrDefault("hook")) ?? "Chase the rumour before it cools.",
                    NeedsTest = true,
                });
            }
        }
        var leadSnap = LeadSnapshot();
        foreach (var power in KnownPowerOptions(leadSnap))
        {
            view.Choices.Add(new ShellCaseChoice
            {
                Id = "focus_power:" + power.Id,
                Label = "Focus " + power.Label,
                Description = power.Detail,
                NeedsTest = true,
            });
        }
        if (state.CaseState.PendingReroll is { } pending && LeadSparks() >= 1)
        {
            var sparks = LeadSparks();
            var sparkWord = sparks == 1 ? "Spark" : "Sparks";
            view.Choices.Insert(0, new ShellCaseChoice
            {
                Id = $"reroll:{pending.ChoiceId}",
                Label = $"Spend Lantern-Spark to reroll: {pending.Label} ({sparks} {sparkWord} left)",
                NeedsTest = true,
                IsReroll = true,
            });
        }
        if (state.CaseState.CurrentSceneId == "magister_briefing" && BrenMember() is not null)
        {
            view.Choices.Insert(0, new ShellCaseChoice
            {
                Id = "dialogue:open:Acolyte Bren",
                Label = "Speak with Acolyte Bren",
                Description = "Ask Acolyte Bren whether he walks with the retinue or stays behind.",
            });
            AddBrenDutyChoices(view, insertAt: 1);
        }
        return view;
    }

    void AddBrenDutyChoices(CaseView view, int insertAt = 0)
    {
        if (BrenMember() is not { } bren) return;
        var accompanying = bren.Active && _brenDutyDecided;
        var stay = new ShellCaseChoice
        {
            Id = "leave_bren_at_safehouse",
            Label = "Tell Acolyte Bren to stay behind",
            Description = "Acolyte Bren stays at the Safe House and does not walk the case with the retinue.",
        };
        var come = new ShellCaseChoice
        {
            Id = "take_bren_along",
            Label = "Tell Acolyte Bren to come with you",
            Description = "Acolyte Bren checks his field kit and accompanies the retinue onto the case.",
        };
        if (accompanying)
        {
            view.Choices.Insert(insertAt, stay);
        }
        else if (!bren.Active && _brenDutyDecided)
        {
            view.Choices.Insert(insertAt, come);
        }
        else
        {
            view.Choices.Insert(insertAt, stay);
            view.Choices.Insert(insertAt, come);
        }
    }

    static string DialogueNpc(JsonElement choice) =>
        choice.TryGetProperty("dialogue_npc", out var npc) && npc.ValueKind == JsonValueKind.String
            ? npc.GetString() ?? ""
            : "";

    bool DialogueNpcAvailable(string npc, CampaignRunState state, JsonElement caseDef)
    {
        if (string.IsNullOrEmpty(npc) || state.CaseState is null) return false;
        if (npc == "Acolyte Bren")
            return state.CaseState.CurrentSceneId == "magister_briefing" && BrenMember() is not null;
        return CaseEngine.GetAvailableChoices(caseDef, state.CaseState)
            .Any(choice => DialogueNpc(choice) == npc);
    }

    ShellCaseChoice BuildCaseChoice(JsonElement choice, string sceneId, JsonElement caseDef)
    {
        var entry = new ShellCaseChoice
        {
            Id = choice.GetProperty("id").GetString()!,
            Label = ChoiceLabel(choice, sceneId, caseDef),
            Description = choice.TryGetProperty("description", out var choiceDesc) ? choiceDesc.GetString() ?? "" : "",
            Travels = ChoiceTravels(choice, sceneId) && !DestinationIsEnding(choice, sceneId, caseDef),
            Destination = ChoiceDestination(choice, sceneId, caseDef),
        };
        if (choice.TryGetProperty("skill_check", out var skill) && skill.ValueKind == JsonValueKind.Object)
        {
            entry.NeedsTest = true;
            var skillId = skill.TryGetProperty("skill", out var skillEl) ? skillEl.GetString() ?? "" : "";
            var characteristic = skill.TryGetProperty("characteristic", out var charEl) ? charEl.GetString() ?? "" : "";
            entry.Requirement = SkillLabel(skillId, characteristic);
        }
        return entry;
    }

    public EpilogueView Epilogue()
    {
        var state = RequireCampaign();
        var epi = state.Epilogue ?? Campaign.EvaluateEpilogue(_campaign, state);
        return new EpilogueView
        {
            Id = Convert.ToString(epi.GetValueOrDefault("id")) ?? "",
            Title = Convert.ToString(epi.GetValueOrDefault("title")) ?? "",
            Summary = Convert.ToString(epi.GetValueOrDefault("summary") ?? epi.GetValueOrDefault("text")) ?? "",
            Endings = state.CompletedEndings.Select(e => $"{e.GetValueOrDefault("case_id")}: {e.GetValueOrDefault("ending_id")}").ToList(),
        };
    }

    public void GoTitle()
    {
        Screen = ShellScreen.Title;
        LastError = "";
    }

    public void StartNewCampaign()
    {
        _charGen.ResetForNewCampaign();
        Party = null;
        CampaignState = null;
        _battle.ResetForNewCampaign();
        ResetSessionState();
        ResetArrivalState();
        _brenDutyDecided = false;
        Screen = ShellScreen.CharGen;
        LastError = "";
        LastMessage = "Magister Ivelle waits on a name.";
    }

    public void OpenLoad() => _saveLoad.OpenLoad();

    public void SetCharGenName(string name) => _charGen.SetCharGenName(name);
    public void SelectHomeworld(string id) => _charGen.SelectHomeworld(id);
    public void SelectBackground(string id) => _charGen.SelectBackground(id);
    public void SelectCareer(string id) => _charGen.SelectCareer(id);
    public void SetStatMode(string mode) => _charGen.SetStatMode(mode);
    public void SelectSkill(string id) => _charGen.SelectSkill(id);
    public void SelectTalent(string id) => _charGen.SelectTalent(id);
    public void SelectLoadout(string id) => _charGen.SelectLoadout(id);
    public void RollCharacteristics() => _charGen.RollCharacteristics();
    public void SetPointBuy(string characteristic, int points) => _charGen.SetPointBuy(characteristic, points);
    public void RollOmenPackage() => _charGen.RollOmenPackage();
    public bool AdvanceCharGen() => _charGen.AdvanceCharGen();
    public void BackCharGen() => _charGen.BackCharGen();
    public void AddCompanion() => _charGen.AddCompanion();
    public bool FinishCharGen() => _charGen.FinishCharGen();

    public void QuickSkirmish()
    {
        try
        {
            _charGen.PrepareQuickSkirmish();
            Party = _charGen.BuildParty();
            CampaignState = null;
            _battle.SkirmishOnly = true;
            _battle.StartBattle(_shellContent.SkirmishMapId("title"), _shellContent.SkirmishEnemyIds("title"), "title",
                _shellContent.SkirmishBriefing("title"));
            LastMessage = _shellContent.SkirmishStartMessage("title");
        }
        catch (CharGenException ex) { Fail(ex.Message); }
        catch (PartyException ex) { Fail(ex.Message); }
        catch (BestiaryException ex) { Fail(ex.Message); }
        catch (TacticalGridException ex) { Fail(ex.Message); }
        catch (TacticalLoopException ex) { Fail(ex.Message); }
        catch (ShellRuleException ex) { Fail(ex.Message); }
    }

    public bool ChooseCase(string choiceId)
    {
        try
        {
            if (string.IsNullOrEmpty(choiceId))
            { Fail("choice is not available"); return false; }
            var state = RequireCampaign();
            if (state.Phase != "case" || state.CaseState is null || state.CurrentCaseId is null)
            { Fail("no case is active"); return false; }
            var brenDutyFromHub = Screen == ShellScreen.Hub && choiceId == "dialogue:open:Acolyte Bren";
            if (Screen != ShellScreen.Case && !brenDutyFromHub)
            { Fail("case choices are only available on the case screen"); return false; }
            var caseDef = _campaign.Cases[state.CurrentCaseId];
            if (choiceId.StartsWith("follow_lead:", StringComparison.Ordinal))
                return FollowLead(choiceId["follow_lead:".Length..]);
            if (choiceId.StartsWith("focus_power:", StringComparison.Ordinal))
                return FocusPower(choiceId["focus_power:".Length..]);
            if (choiceId == "continue_from_ending")
            {
                LastError = "";
                ContinueFromCase();
                return LastError.Length == 0;
            }
            if (choiceId.StartsWith("reroll:", StringComparison.Ordinal))
                return RerollCase(choiceId["reroll:".Length..]);
            if (choiceId is "take_bren_along" or "leave_bren_at_safehouse")
                return SetBrenAccompanying(choiceId == "take_bren_along");
            if (choiceId.StartsWith("dialogue:open:", StringComparison.Ordinal))
            {
                var npc = choiceId["dialogue:open:".Length..];
                if (!DialogueNpcAvailable(npc, state, caseDef))
                { Fail("that person is not here to speak with"); return false; }
                _openDialogueNpc = npc;
                _dialogueSceneId = state.CaseState.CurrentSceneId;
                LastMessage = "";
                LastError = "";
                Screen = ShellScreen.Case;
                return true;
            }
            if (choiceId == "dialogue:close")
            {
                var npc = _openDialogueNpc;
                _openDialogueNpc = "";
                _dialogueSceneId = "";
                LastMessage = string.IsNullOrEmpty(npc) ? "You step back from the conversation." : $"You finish speaking with {npc} and step back.";
                LastError = "";
                Screen = ShellScreen.Case;
                return true;
            }

            if (state.CaseState.PendingReroll is not null)
            {
                var sceneForDecline = caseDef.GetProperty("scenes").GetProperty(state.CaseState.CurrentSceneId);
                var knownChoice = false;
                foreach (var entry in sceneForDecline.GetProperty("choices").EnumerateArray())
                {
                    if (entry.GetProperty("id").GetString() == choiceId) { knownChoice = true; break; }
                }
                if (!knownChoice) { Fail("choice is not available"); return false; }
                var declined = Campaign.DeclineCampaignReroll(_campaign, state, settleOnComplete: false);
                SyncPartySeals();
                LastMessage = Convert.ToString(declined.GetValueOrDefault("narrative")) ?? "";
                if (state.CaseState.PendingEncounter is { } declinedEncounter)
                {
                    _openDialogueNpc = "";
                    _dialogueSceneId = "";
                    _battle.StartBattle(MapForEncounter(state.CurrentCaseId, declinedEncounter), declinedEncounter.AdversaryIds, "case", LastMessage);
                    if (!string.IsNullOrEmpty(LastError)) return false;
                    LastError = "";
                    return true;
                }
                if (state.CaseState.Completed)
                {
                    _openDialogueNpc = "";
                    _dialogueSceneId = "";
                    Screen = ShellScreen.Case;
                    LastError = "";
                    return true;
                }
            }

            JsonElement choice = CaseEngine.GetAvailableChoices(caseDef, state.CaseState)
                .FirstOrDefault(c => c.GetProperty("id").GetString() == choiceId);
            if (choice.ValueKind != JsonValueKind.Object)
            {
                var sceneNow = caseDef.GetProperty("scenes").GetProperty(state.CaseState.CurrentSceneId);
                foreach (var entry in sceneNow.GetProperty("choices").EnumerateArray())
                {
                    if (entry.GetProperty("id").GetString() != choiceId) continue;
                    var minSeals = entry.TryGetProperty("min_seals", out var sealGate) ? sealGate.GetInt32() : 0;
                    if (minSeals > 0 && state.CaseState.Seals < minSeals)
                    {
                        Fail(SealStatusLabel(state.CaseState.Seals));
                        return false;
                    }
                }
                Fail("choice is not available");
                return false;
            }

            if (ChoiceTravels(choice, state.CaseState.CurrentSceneId) && !RequireBrenDutyDecided())
                return false;
            int? roll = null;
            int? target = null;
            var assistants = 0;
            if (choice.TryGetProperty("skill_check", out var skill) && skill.ValueKind == JsonValueKind.Object)
            {
                var skillId = skill.GetProperty("skill").GetString()!;
                var characteristic = skill.GetProperty("characteristic").GetString()!;
                target = ForcedTarget ?? LeadTarget(characteristic, skillId);
                roll = ForcedRoll ?? RollD100();
                assistants = CountAssistants(skillId);
            }
            ForcedRoll = null;
            ForcedTarget = null;
            var cluesBefore = state.CaseState.CluesFound.ToList();
            var askedNpc = DialogueNpc(choice);
            var result = Campaign.ApplyCampaignChoice(_campaign, state, choiceId, roll, target, assistants, LeadSparks(), settleOnComplete: false);
            SyncPartySeals();
            LastMessage = FormatCaseOutcome(caseDef, state, cluesBefore, result);
            if (!string.IsNullOrEmpty(askedNpc) && state.CaseState is { Completed: false })
            {
                _openDialogueNpc = askedNpc;
                _dialogueSceneId = state.CaseState.CurrentSceneId;
            }
            else
            {
                _openDialogueNpc = "";
                _dialogueSceneId = "";
            }
            if (state.CaseState.PendingReroll is { } pending)
            {
                LastMessage += $" Spend a Lantern-Spark to reroll {pending.Label}.";
                LastError = "";
                Screen = ShellScreen.Case;
                return true;
            }
            if (state.CaseState.PendingEncounter is { } encounter)
            {
                _battle.StartBattle(MapForEncounter(state.CurrentCaseId, encounter), encounter.AdversaryIds, "case", LastMessage);
                if (!string.IsNullOrEmpty(LastError)) return false;
                LastError = "";
                return true;
            }
            if (state.CaseState.Completed)
            {
                Screen = ShellScreen.Case;
                LastError = "";
                return true;
            }
            LastError = "";
            Screen = ShellScreen.Case;
            return true;
        }
        catch (CampaignException ex) { Fail(ex.Message); return false; }
        catch (CaseEngineException ex) { Fail(ex.Message); return false; }
        catch (ShellRuleException ex) { Fail(ex.Message); return false; }
        catch (TacticalLoopException ex) { Fail(ex.Message); return false; }
        catch (TacticalGridException ex) { Fail(ex.Message); return false; }
        catch (BestiaryException ex) { Fail(ex.Message); return false; }
    }

    public bool RerollCase(string choiceId)
    {
        try
        {
            var state = RequireCampaign();
            if (state.Phase != "case" || state.CaseState is null || state.CurrentCaseId is null)
            { Fail("no case is active"); return false; }
            var pending = state.CaseState.PendingReroll;
            if (pending is null) { Fail("no failed test is waiting for a reroll"); return false; }
            if (!string.IsNullOrEmpty(choiceId) && pending.ChoiceId != choiceId)
            { Fail("that reroll is not available"); return false; }
            if (LeadSparks() < 1) { Fail("no Lantern-Sparks left"); return false; }

            var caseDef = _campaign.Cases[state.CurrentCaseId];
            var choice = caseDef.GetProperty("scenes").GetProperty(state.CaseState.CurrentSceneId)
                .GetProperty("choices").EnumerateArray()
                .First(entry => entry.GetProperty("id").GetString() == pending.ChoiceId);
            int? roll = null;
            int? target = null;
            var assistants = pending.QualifiedAssistants;
            if (choice.TryGetProperty("skill_check", out var skill) && skill.ValueKind == JsonValueKind.Object)
            {
                var skillId = skill.GetProperty("skill").GetString()!;
                var characteristic = skill.GetProperty("characteristic").GetString()!;
                target = ForcedTarget ?? LeadTarget(characteristic, skillId);
                roll = ForcedRoll ?? RollD100();
                assistants = CountAssistants(skillId);
            }
            ForcedRoll = null;
            ForcedTarget = null;
            SpendLeadSpark();
            var cluesBefore = state.CaseState.CluesFound.ToList();
            var result = Campaign.RerollCampaignChoice(_campaign, state, roll, target, assistants, 1, settleOnComplete: false);
            SyncPartySeals();
            LastMessage = FormatCaseOutcome(caseDef, state, cluesBefore, result);
            if (state.CaseState.PendingEncounter is { } encounter)
            {
                _battle.StartBattle(MapForEncounter(state.CurrentCaseId, encounter), encounter.AdversaryIds, "case", LastMessage);
                if (!string.IsNullOrEmpty(LastError)) return false;
                LastError = "";
                return true;
            }
            if (state.CaseState.Completed)
            {
                Screen = ShellScreen.Case;
                LastError = "";
                return true;
            }
            LastError = "";
            Screen = ShellScreen.Case;
            return true;
        }
        catch (CampaignException ex) { Fail(ex.Message); return false; }
        catch (CaseEngineException ex) { Fail(ex.Message); return false; }
        catch (ShellRuleException ex) { Fail(ex.Message); return false; }
        catch (TacticalLoopException ex) { Fail(ex.Message); return false; }
        catch (TacticalGridException ex) { Fail(ex.Message); return false; }
        catch (BestiaryException ex) { Fail(ex.Message); return false; }
    }

    public void ContinueFromCase()
    {
        LastError = "";
        var state = CampaignState;
        if (state is null) { GoTitle(); return; }
        if (state.CaseState is { Completed: true })
        {
            var settled = Campaign.SettleCompletedCase(_campaign, state);
            ClearPausedScene();
            SyncPartySeals();
            var meterSummary = Convert.ToString(settled.GetValueOrDefault("meter_summary")) ?? "";
            if (!string.IsNullOrEmpty(meterSummary))
                LastMessage = meterSummary;
        }
        Screen = ShellTransitions.ScreenForCampaign(TransitionContext());
    }

    public bool UpgradeSafehouse()
    {
        try
        {
            var hub = RequireHub();
            var next = NextTier(hub.SafehouseTier) ?? throw new ShellRuleException("safehouse_max_tier", "safe house is already at the highest tier");
            Downtime.UpgradeSafehouse(hub, next.GetProperty("id").GetString()!, _downtime);
            LastMessage = $"Safe house raised to {next.GetProperty("name").GetString()}.";
            LastError = "";
            return true;
        }
        catch (DowntimeException ex) { Fail(ex.Message); return false; }
        catch (ShellRuleException ex) { Fail(ex.Message); return false; }
    }

    public bool InstallUpgrade(string upgradeId)
    {
        try
        {
            Downtime.InstallUpgrade(RequireHub(), upgradeId, _downtime);
            LastMessage = $"Installed {Pretty(upgradeId)}.";
            LastError = "";
            return true;
        }
        catch (DowntimeException ex) { Fail(ex.Message); return false; }
        catch (ShellRuleException ex) { Fail(ex.Message); return false; }
    }

    public bool AssignDowntime(string memberId, string actionId, string? factionId = null, string? skillId = null)
    {
        try
        {
            var state = RequireCampaign();
            if (state.Phase == "downtime")
                Campaign.AssignCampaignDowntime(state, memberId, actionId, factionId, skillId, _dataDir);
            else
                Downtime.AssignDowntimeAction(state.Hub, memberId, actionId, factionId, skillId, _downtime);
            LastMessage = $"{memberId} assigned to {Pretty(actionId)}.";
            LastError = "";
            return true;
        }
        catch (CampaignException ex) { Fail(ex.Message); return false; }
        catch (DowntimeException ex) { Fail(ex.Message); return false; }
        catch (ShellRuleException ex) { Fail(ex.Message); return false; }
    }

    public bool AssignAllDowntime(string actionId = "recuperate")
    {
        try
        {
            LastError = "";
            var hub = RequireHub();
            var allOk = true;
            foreach (var member in hub.ListMembers())
            {
                var snapshot = SnapshotOf(member);
                if (snapshot.Dead || !SaveLoad.Bool(member, "active", true)) continue;
                var id = SaveLoad.Str(member, "id");
                if (hub.Assignments.ContainsKey(id)) continue;
                allOk &= AssignDowntime(id, actionId, actionId == "cultivate_contacts" ? "lanternate_curia" : null);
            }
            return allOk;
        }
        catch (ShellRuleException ex) { Fail(ex.Message); return false; }
    }

    public bool ResolveDowntime()
    {
        try
        {
            var state = RequireCampaign();
            if (!ShellTransitions.CanResolveDowntime(state.Phase)) { Fail("the retinue is not in downtime"); return false; }
            foreach (var member in state.Hub.ListMembers())
            {
                var snapshot = SnapshotOf(member);
                var id = SaveLoad.Str(member, "id");
                if (snapshot.Dead || !SaveLoad.Bool(member, "active", true)) continue;
                if (!state.Hub.Assignments.ContainsKey(id))
                    Campaign.AssignCampaignDowntime(state, id, "recuperate", dataDir: _dataDir);
            }
            var result = Campaign.ResolveCampaignDowntime(_campaign, state);
            ClearPausedSceneIfCaseChanged();
            var meterSummary = Convert.ToString(result.GetValueOrDefault("meter_summary")) ?? "";
            LastMessage = string.IsNullOrEmpty(meterSummary)
                ? $"Downtime cycle {result.GetValueOrDefault("cycle")} resolved."
                : $"Downtime cycle {result.GetValueOrDefault("cycle")} resolved. {meterSummary}";
            LastError = "";
            Screen = state.Phase == "case" ? ShellScreen.Case : Screen;
            return true;
        }
        catch (CampaignException ex) { Fail(ex.Message); return false; }
        catch (DowntimeException ex) { Fail(ex.Message); return false; }
        catch (ShellRuleException ex) { Fail(ex.Message); return false; }
    }

    public void LaunchNextCase()
    {
        var state = CampaignState;
        if (state is null) { Fail("no campaign"); return; }
        if (state.Phase == "downtime") { ResolveDowntime(); return; }
        if (state.Phase == "case") { Screen = ShellScreen.Case; return; }
        if (state.Phase is "epilogue" or "complete") Screen = ShellScreen.Epilogue;
    }

    public void OpenHub()
    {
        if (CampaignState is null) { Fail("no campaign"); return; }
        LastError = "";
        _pausedSceneId = CampaignState.CaseState?.CurrentSceneId;
        _pausedCaseId = CampaignState.CurrentCaseId;
        Screen = ShellScreen.Hub;
        RecoverWipedRetinue();
        OfferSparksSurvival();
    }

    /// <summary>When every member who fought a battle ends it downed, those
    /// fighters get back up to at least 1 wound and keep their critical damage,
    /// capped at MaxCriticalDamage - 1 so they are alive. Anyone Dead — whether
    /// they died in this battle or in an earlier one — stays Dead: recovery
    /// never heals wounds, caps critical damage, or clears damage-over-time
    /// conditions for the Dead, and it never burns a Lantern-Spark. A Dead
    /// fighter with a Spark who has not yet been offered or declined a choice
    /// is left for OfferSparksSurvival, exactly as after a battle the retinue
    /// survives. Deaths in a battle the retinue survives stay permanent.
    /// Campaign encounters and hub skirmishes use the same rule.</summary>
    internal void RecoverWipedRetinue()
    {
        if (!_battle.PendingWipeRecovery || Party is null) return;
        LastError = "";
        var recoveredAny = false;
        foreach (var memberId in _battle.WipeFighterIds)
        {
            var member = Party.MemberById(memberId);
            if (member is null || member.Snapshot.Dead) continue;
            member.Snapshot.Wounds = Math.Max(member.Snapshot.Wounds, 1);
            member.Snapshot.CriticalDamage = Math.Min(member.Snapshot.CriticalDamage, Math.Max(0, member.Snapshot.MaxCriticalDamage - 1));
            ClearRoundDamageConditions(member.Snapshot);
            recoveredAny = true;
        }
        _battle.PendingWipeRecovery = false;
        _battle.WipeFighterIds.Clear();
        if (recoveredAny)
            LastMessage = "The fallen are patched up enough to stand.";
        PendingSparksMemberId = null;
    }

    public string? PendingSparksMemberId { get; private set; }
    readonly HashSet<string> _sparksDeclined = new(StringComparer.Ordinal);

    public void OfferSparksSurvival()
    {
        if (_battle.PendingWipeRecovery || Party is null)
        {
            PendingSparksMemberId = null;
            return;
        }
        var member = Party.Members.FirstOrDefault(entry =>
            entry.Snapshot.Dead && entry.Snapshot.SparksMax > 0 && !_sparksDeclined.Contains(entry.Id));
        PendingSparksMemberId = member?.Id;
    }

    public bool ResolveSparksChoice(bool burn)
    {
        if (string.IsNullOrEmpty(PendingSparksMemberId) || Party?.MemberById(PendingSparksMemberId) is not { } member)
        {
            Fail("no Lantern-Spark choice is waiting");
            return false;
        }
        if (burn)
        {
            if (!BurnSparks(member.Id)) return false;
        }
        else
        {
            _sparksDeclined.Add(member.Id);
            LastError = "";
            LastMessage = $"{member.Name} does not burn a Lantern-Spark.";
        }
        PendingSparksMemberId = null;
        OfferSparksSurvival();
        return true;
    }

    void ClearRoundDamageConditions(MemberSnapshot snapshot)
    {
        Conditions.EnsureConditionState(snapshot);
        foreach (var conditionId in snapshot.Conditions.Keys.ToList())
        {
            if (ConditionDealsRoundDamage(conditionId))
                snapshot.Conditions.Remove(conditionId);
        }
    }

    bool ConditionDealsRoundDamage(string conditionId)
    {
        if (!_gameData["conditions"].GetProperty("conditions").EnumerateArray().Any(entry => entry.GetProperty("id").GetString() == conditionId))
            return conditionId is "bleeding" or "burning";
        var spec = _gameData["conditions"].GetProperty("conditions").EnumerateArray()
            .First(entry => entry.GetProperty("id").GetString() == conditionId);
        var tick = spec.TryGetProperty("tick", out var tickEl) ? tickEl.GetString() : "";
        return tick is "damage" or "damage_die";
    }

    public void CloseSave() => _saveLoad.CloseSave();

    public void OpenSave() => _saveLoad.OpenSave();

    public bool SaveGame(string slotName = "emberreach", bool overwrite = true) =>
        _saveLoad.SaveGame(slotName, overwrite);

    public bool LoadGame(string slotName = "emberreach") => _saveLoad.LoadGame(slotName);

    public List<string> ListSaveSlots() => _saveLoad.ListSaveSlots();

    public BattleView Battle() => _battle.Battle();

    public void BeginPendingAction(string action) => _battle.BeginPendingAction(action);

    public bool ClickTile(int x, int y) => _battle.ClickTile(x, y);

    public bool SelectTarget(string unitId) => _battle.SelectTarget(unitId);

    public bool HalfMove(int x, int y) => _battle.HalfMove(x, y);
    public bool FullMove(int x, int y) => _battle.FullMove(x, y);
    public bool Disengage(int x, int y) => _battle.Disengage(x, y);
    public bool Aim() => _battle.Aim();
    public bool Attack(string? targetId = null) => _battle.Attack(targetId);
    public bool SemiBurst(string? targetId = null) => _battle.SemiBurst(targetId);
    public bool FullBurst(string? targetId = null) => _battle.FullBurst(targetId);
    public bool Reload() => _battle.Reload();
    public bool ClearJam() => _battle.ClearJam();
    public bool DefensiveStance() => _battle.DefensiveStance();
    public bool EndTurn() => _battle.EndTurn();
    public bool UsePower(string? powerId = null, string? targetId = null) => _battle.UsePower(powerId, targetId);
    public bool EndSustainedPower(string powerId) => _battle.EndSustainedPower(powerId);
    public string? SelectedTargetId => _battle.SelectedTargetId;

    public List<(int X, int Y)> ReachableMoveTiles() => _battle.ReachableMoveTiles();

    public List<string> AttackableEnemyIds() => _battle.AttackableEnemyIds();

    public Dictionary<string, (int Ammo, int Clip, bool Melee)> UnitAmmo() => _battle.UnitAmmo();

    public bool TryMoveTo(int x, int y) => _battle.TryMoveTo(x, y);

    public bool StepAi() => _battle.StepAi();

    public bool StepAiUntilPlayer() => _battle.StepAiUntilPlayer();

    public bool AutoFight(int maxTurns = 80) => _battle.AutoFight(maxTurns);

    public void StartHubSkirmish() => _battle.StartHubSkirmish();

    public void LeaveBattle() => _battle.LeaveBattle();

    public bool EnterPendingEncounter() => _battle.EnterPendingEncounter();

    public bool ResolveReaction(string choice) => _battle.ResolveReaction(choice);

    void StartBattle(string mapId, IReadOnlyList<string> adversaryIds, string returnTo, string intro = "", bool retryPending = false) =>
        _battle.StartBattle(mapId, adversaryIds, returnTo, intro, retryPending);

    public void ReturnFromEpilogue() => GoTitle();

    int LeadTarget(string characteristic, string skillId)
    {
        var lead = LeadSnapshot();
        var covert = CampaignState?.CaseState?.Flags.Contains("loud_arrival") != true;
        return SkillTarget(lead, characteristic, skillId, covert: covert);
    }

    string SkillLabel(string skillId, string characteristic)
    {
        if (!string.IsNullOrWhiteSpace(skillId))
        {
            foreach (var skill in _gameData["skills"].GetProperty("skills").EnumerateArray())
            {
                if (skill.GetProperty("id").GetString() == skillId)
                    return skill.GetProperty("name").GetString() ?? Pretty(skillId);
            }
            return Pretty(skillId);
        }
        return string.IsNullOrWhiteSpace(characteristic) ? "Test" : Pretty(characteristic);
    }

    string FormatCaseOutcome(JsonElement caseDef, CampaignRunState state, List<string> cluesBefore,
        Dictionary<string, object?> result)
    {
        var narrative = Convert.ToString(result.GetValueOrDefault("narrative")) ?? "";
        if (string.IsNullOrWhiteSpace(narrative))
            narrative = "The choice is made, and the harbour keeps its own counsel.";
        var cluesAfter = state.CaseState?.CluesFound
            ?? SettledClues(result)
            ?? cluesBefore;
        var gained = cluesAfter.Where(id => !cluesBefore.Contains(id)).Select(id =>
        {
            if (caseDef.TryGetProperty("clues", out var clues) && clues.TryGetProperty(id, out var clue))
                return clue.GetProperty("name").GetString() ?? id;
            return id;
        }).ToList();
        if (gained.Count > 0)
            narrative += " A clue settles into the case file: " + string.Join(", ", gained) + ".";
        var discretionNow = state.CaseState?.Discretion;
        if (discretionNow is int after && cluesBefore is not null)
        {
            // Discretion is already applied; report the live value when the last message mentioned a shift.
        }
        if (state.CaseState is not null)
        {
            var last = state.CaseState.StepLog.LastOrDefault();
            if (last is not null)
            {
                var delta = DiscretionDeltaForChoice(caseDef, last);
                if (delta != 0 && state.CaseState.PendingReroll is null)
                {
                    var verb = delta > 0 ? "rose" : "fell";
                    narrative += $" Discretion {verb} by {Math.Abs(delta)} after that choice, and is now {state.CaseState.Discretion}.";
                }
                else if (state.CaseState.PendingReroll is not null)
                    narrative += " The test failed, and the result is not settled yet.";
            }
        }
        if (result.GetValueOrDefault("settled") is Dictionary<string, object?> settled)
        {
            var summary = Convert.ToString(settled.GetValueOrDefault("summary"));
            if (!string.IsNullOrWhiteSpace(summary))
                narrative += " " + summary;
        }
        else if (state.CaseState?.PendingEncounter is not null)
            narrative += " Steel is drawn, and the talking is over.";
        return narrative;
    }

    static List<string>? SettledClues(Dictionary<string, object?> result)
    {
        if (result.GetValueOrDefault("settled") is not Dictionary<string, object?> settled)
            return null;
        if (settled.GetValueOrDefault("clues_found") is List<object?> clues)
            return clues.Select(item => Convert.ToString(item) ?? "").Where(id => id.Length > 0).ToList();
        return null;
    }

    int LeadSparks()
    {
        var lead = LeadSnapshot();
        return Math.Max(0, lead.SparksCurrent);
    }

    void SpendLeadSpark()
    {
        if (Party?.LeaderId is string leader && Party.MemberById(leader) is { } member)
        {
            member.Snapshot.SparksCurrent = Math.Max(0, member.Snapshot.SparksCurrent - 1);
        }
    }

    int CountAssistants(string skillId)
    {
        if (Party is null) return 0;
        var leader = Party.LeaderId;
        return Math.Min(2, Party.Members.Count(m => m.Id != leader && m.Snapshot.Skills.GetValueOrDefault(skillId) > 0));
    }

    MemberSnapshot LeadSnapshot()
    {
        if (Party?.LeaderId is string leader && Party.MemberById(leader) is { } member)
            return member.Snapshot;
        if (CampaignState?.Hub.ListMembers() is { Count: > 0 } hubMembers)
            return SnapshotOf(hubMembers[0]);
        return new MemberSnapshot { Characteristics = CharIds.ToDictionary(id => id, _ => 30) };
    }

    CampaignHubState RequireHub() => RequireCampaign().Hub;

    CampaignRunState RequireCampaign() =>
        CampaignState ?? throw new ShellRuleException("no_campaign", "no campaign is active");

    public ShellTransitionContext TransitionContext() => new(
        CampaignState is not null,
        CampaignState?.Phase,
        CampaignState?.CaseState is not null && CampaignState.CurrentCaseId is not null,
        CampaignState?.Completed == true,
        Party is not null,
        Encounter is not null,
        CampaignState?.CaseState?.PendingEncounter is not null);

    JsonElement? NextTier(string currentId)
    {
        var current = Downtime.TierById(_downtime, currentId);
        var rank = current.GetProperty("rank").GetInt32();
        foreach (var tier in _downtime.Root.GetProperty("safehouse_tiers").EnumerateArray())
            if (tier.GetProperty("rank").GetInt32() == rank + 1)
                return tier;
        return null;
    }

    string MapForEncounter(string? caseId, CaseEncounter encounter) =>
        _shellContent.MapForEncounter(caseId, encounter);

    int RollD100() => _rng.Next(1, 101);

    void Fail(string message)
    {
        LastError = message;
        LastMessage = message;
    }

    /// <summary>Used only to roll a failed load back to the screen that was
    /// already showing. Live transitions go through the <see cref="Screen"/>
    /// setter and <see cref="ShellTransitions"/>.</summary>
    internal void RestoreScreen(ShellScreen screen) => _screen = screen;

    static MemberSnapshot SnapshotOf(Dictionary<string, object?> member)
    {
        if (member.TryGetValue("snapshot", out var snap) && snap is Dictionary<string, object?> dict)
            return MemberSnapshot.FromDict(dict);
        return MemberSnapshot.FromDict(member);
    }

    static string Pretty(string id) => string.Join(" ", id.Split('_', StringSplitOptions.RemoveEmptyEntries)
        .Select(part => char.ToUpperInvariant(part[0]) + part[1..]));

    /// <summary>Full player-facing characteristic name, e.g.
    /// "Presence (PRS)". Single source for chargen and progression so
    /// the two screens never drift apart.</summary>
    internal static string CharacteristicDisplayName(string id) => id switch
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

    void SyncPartySeals()
    {
        if (Party is null) return;
        // CampaignState.Seals is the live authority total. CaseState.Seals is
        // copied onto CampaignState after every case choice, so a second
        // CaseState branch is unreachable. Title skirmishes have no campaign
        // and keep the party seal count as-is.
        if (CampaignState is not null)
            Party.Seals = CampaignState.Seals;
    }

    Dictionary<string, int> LocationArmourOf(MemberSnapshot snap)
    {
        Equipment.EnsureEquipmentState(snap);
        if (snap.EquippedArmour.Count > 0)
            return Equipment.ComputeLocationArmour(snap, _gameData);
        if (snap.ArmourByLocation.Count > 0)
            return new Dictionary<string, int>(snap.ArmourByLocation, StringComparer.Ordinal);
        var rating = snap.ArmourRating;
        return TacticalLoop.UniformLocationArmour(rating);
    }

    string HubCopy(string key, string fallback)
    {
        if (_downtime.Root.TryGetProperty("hub_copy", out var copy) && copy.TryGetProperty(key, out var value))
            return value.GetString() ?? fallback;
        return fallback;
    }

    string LeaveSafehouseLabel()
    {
        if (CampaignState?.Phase == "case") return HubCopy("leave_case", "Leave the Safe House and return to the case");
        if (CampaignState?.Phase == "downtime") return HubCopy("leave_next", "Leave the Safe House and begin the next case");
        return HubCopy("leave_epilogue", "Leave the Safe House");
    }

    int LeadSparksSafe()
    {
        try { return LeadSparks(); }
        catch { return Party?.Members.FirstOrDefault()?.Snapshot.SparksCurrent ?? 0; }
    }

    static string ActionDetail(JsonElement action)
    {
        var description = action.TryGetProperty("description", out var desc) ? desc.GetString() ?? "" : "";
        var benefits = action.TryGetProperty("benefits", out var ben) ? ben.GetString() ?? "" : "";
        var costs = action.TryGetProperty("costs", out var cost) ? cost.GetString() ?? "" : "";
        return string.Join(" ", new[] { description, string.IsNullOrEmpty(benefits) ? "" : "Advantage: " + benefits, string.IsNullOrEmpty(costs) ? "" : "Tradeoff: " + costs }.Where(s => s.Length > 0));
    }

    PartyMember? BrenMember()
    {
        if (Party is null) return null;
        var byId = Party.MemberById(CompanionBrenId);
        if (byId is not null) return byId;
        var leadId = Party.Members.FirstOrDefault()?.Id;
        var brenName = _shellContent.CompanionName(CompanionBrenId);
        return Party.Members.FirstOrDefault(member => member.Name == brenName && member.Id != leadId);
    }

    internal void ResetSessionState()
    {
        _openDialogueNpc = "";
        _dialogueSceneId = "";
        _introducedMembers.Clear();
        _pausedSceneId = null;
        _pausedCaseId = null;
        _sparksDeclined.Clear();
        PendingSparksMemberId = null;
        _requisitionTried.Clear();
        _requisitionCaseId = null;
    }

    internal IReadOnlyCollection<string> SparksDeclinedIds => _sparksDeclined;
    internal string? PendingSparksMemberIdValue => PendingSparksMemberId;
    internal IReadOnlyCollection<string> RequisitionTriedIds => _requisitionTried;
    internal string? RequisitionCaseId => _requisitionCaseId;

    internal void RestoreSparksState(IEnumerable<string> declined, string? pending)
    {
        _sparksDeclined.Clear();
        foreach (var id in declined) _sparksDeclined.Add(id);
        PendingSparksMemberId = pending;
    }

    internal void RestoreRequisitionState(IEnumerable<string> tried, string? caseId)
    {
        _requisitionTried.Clear();
        foreach (var id in tried) _requisitionTried.Add(id);
        _requisitionCaseId = caseId;
    }

    void ClearPausedScene()
    {
        _pausedSceneId = null;
        _pausedCaseId = null;
    }

    void ClearPausedSceneIfCaseChanged()
    {
        var current = CampaignState?.CurrentCaseId;
        if (!string.IsNullOrEmpty(_pausedCaseId) && _pausedCaseId != current)
            ClearPausedScene();
        else if (string.IsNullOrEmpty(current))
            ClearPausedScene();
    }

    bool PausedSceneBelongsToCurrentCase()
    {
        if (string.IsNullOrEmpty(_pausedSceneId) || CampaignState?.CaseState is null || CampaignState.CurrentCaseId is null)
            return false;
        if (!string.IsNullOrEmpty(_pausedCaseId) && _pausedCaseId != CampaignState.CurrentCaseId)
            return false;
        return _campaign.Cases.TryGetValue(CampaignState.CurrentCaseId, out var caseDef)
            && caseDef.GetProperty("scenes").TryGetProperty(_pausedSceneId, out _);
    }

    string CompanionNote()
    {
        var bren = BrenMember();
        if (bren is null) return "";
        var duty = bren.Active ? "accompanying the retinue" : "keeping the Safe House";
        return $"Acolyte Bren is the field acolyte Magister Ivelle assigned to this retinue. Specialty: {bren.Snapshot.CareerRankTitle}. Currently {duty}.";
    }

    static string SealStatusLabel(int seals) =>
        seals <= 0 ? "Lanternate Seal: badge of office. Formal invocations are spent; the badge still marks the warrant, but doors that demand a sealed flash stay shut."
        : seals == 1 ? "Lanternate Seal: badge of office, 1 formal invocation remaining. Presenting it opens doors and spends Discretion."
        : $"Lanternate Seal: badge of office, {seals} formal invocations remaining. Presenting it opens doors and spends Discretion.";

    void OfferBren()
    {
        if (Party is null) return;
        if (BrenMember() is not null) return;
        if (Party.Members.Count >= 4) return;
        var built = CharGen.GenerateRandomAcolyte(_chargenCatalog, _shellContent.CompanionName(CompanionBrenId), Seed + _shellContent.CompanionSeedOffset(CompanionBrenId));
        VesperInquest.Core.Party.AddMember(Party, new PartyMember
        {
            Id = CompanionBrenId,
            Name = built.Member.Name,
            Role = built.Member.CareerId,
            FormationSlot = "mid",
            Active = true,
            Snapshot = built.Member,
        });
        _introducedMembers.Add(CompanionBrenId);
        _introducedMembers.Add(Party.Members.Last().Id);
        _brenDutyDecided = false;
        LastMessage = "Magister Ivelle assigns Acolyte Bren as the retinue's field acolyte. Choose whether he walks with you or keeps the Safe House.";
    }

    bool SetBrenAccompanying(bool accompany)
    {
        OfferBren();
        var bren = BrenMember();
        if (bren is null) { Fail("Acolyte Bren is not assigned to this retinue"); return false; }
        bren.Active = accompany;
        _brenDutyDecided = true;
        LastMessage = accompany
            ? "Acolyte Bren checks his field kit and falls in with the retinue."
            : "Acolyte Bren stays at the Safe House to keep the grate and the lamp.";
        LastError = "";
        if (ShellTransitions.CanEnter(ShellScreen.Case, TransitionContext()))
            Screen = ShellScreen.Case;
        return true;
    }

    public bool BrenDutyDecided => _brenDutyDecided;

    internal void RestoreBrenDutyDecided(bool decided) => _brenDutyDecided = decided;

    bool RequireBrenDutyDecided()
    {
        if (BrenMember() is null || _brenDutyDecided) return true;
        Fail("Decide with Acolyte Bren first: tell him to come with you or stay behind.");
        return false;
    }

    public bool ToggleBrenAccompanying()
    {
        var bren = BrenMember();
        if (bren is null) { Fail("Acolyte Bren is not assigned to this retinue"); return false; }
        return SetBrenAccompanying(!bren.Active);
    }

    public void LeaveSafehouse()
    {
        var state = CampaignState;
        if (state is null) { GoTitle(); return; }
        if (!RequireBrenDutyDecided()) return;
        if (state.Phase == "downtime") { LaunchNextCase(); return; }
        if (state.Phase == "case")
        {
            ClearPausedSceneIfCaseChanged();
            if (PausedSceneBelongsToCurrentCase() && state.CaseState is not null)
                state.CaseState.CurrentSceneId = _pausedSceneId!;
            Screen = ShellScreen.Case;
            return;
        }
        if (state.Phase is "epilogue" or "complete") Screen = ShellScreen.Epilogue;
    }

    public void OpenLoadout(string? memberId = null) => _loadout.OpenLoadout(memberId);

    public void CloseLoadout() => _loadout.CloseLoadout();

    public void OpenSpendXp(string? memberId = null) => _progression.OpenSpendXp(memberId);

    public void CloseSpendXp() => _progression.CloseSpendXp();

    public SpendXpView SpendXp() => _progression.SpendXp();

    public bool BuyAdvance(string memberId, string kind, string advanceId) =>
        _progression.BuyAdvance(memberId, kind, advanceId);

    public LoadoutView Loadout() => _loadout.Loadout();

    public bool EquipWeapon(string memberId, string weaponId) => _loadout.EquipWeapon(memberId, weaponId);

    public bool EquipArmourPiece(string memberId, string armourId) => _loadout.EquipArmourPiece(memberId, armourId);

    public bool UseConsumable(string memberId, string gearId) => _loadout.UseConsumable(memberId, gearId);

    internal bool IsIntroducedMember(string id, string name) => IsIntroduced(id, name);

    bool IsIntroduced(string id, string name)
    {
        if (_introducedMembers.Count == 0) return true;
        return _introducedMembers.Contains(id) || Party?.Members.FirstOrDefault()?.Id == id || name == Party?.Members.FirstOrDefault()?.Name;
    }

    static bool ChoiceTravels(JsonElement choice, string sceneId)
    {
        if (choice.TryGetProperty("next_scene", out var next) && next.ValueKind == JsonValueKind.String && next.GetString() != sceneId)
            return true;
        foreach (var branchName in new[] { "on_success", "on_failure" })
        {
            if (choice.TryGetProperty(branchName, out var branch) && branch.ValueKind == JsonValueKind.Object
                && branch.TryGetProperty("next_scene", out var branchNext) && branchNext.ValueKind == JsonValueKind.String
                && branchNext.GetString() != sceneId)
                return true;
        }
        return false;
    }

    static string ChoiceDestination(JsonElement choice, string sceneId, JsonElement caseDef)
    {
        var titles = new List<string>();
        void Add(string? target)
        {
            if (string.IsNullOrEmpty(target) || target == sceneId) return;
            if (caseDef.GetProperty("scenes").TryGetProperty(target, out var scene))
                titles.Add(scene.GetProperty("title").GetString() ?? target);
        }
        if (choice.TryGetProperty("next_scene", out var next) && next.ValueKind == JsonValueKind.String)
            Add(next.GetString());
        foreach (var branchName in new[] { "on_success", "on_failure" })
        {
            if (choice.TryGetProperty(branchName, out var branch) && branch.ValueKind == JsonValueKind.Object
                && branch.TryGetProperty("next_scene", out var branchNext) && branchNext.ValueKind == JsonValueKind.String)
                Add(branchNext.GetString());
        }
        return string.Join(" or ", titles.Distinct());
    }

    string ChoiceLabel(JsonElement choice, string sceneId, JsonElement caseDef)
    {
        var label = choice.GetProperty("label").GetString() ?? choice.GetProperty("id").GetString()!;
        if (!ChoiceTravels(choice, sceneId)) return label;
        var destination = ChoiceDestination(choice, sceneId, caseDef);
        if (string.IsNullOrEmpty(destination) || DestinationIsEnding(choice, sceneId, caseDef))
            return label;
        return $"[Travel → {destination}] {label}";
    }

    string CareerDisplayName(string careerId, string rankTitle)
    {
        foreach (var career in _chargenCatalog.Root.GetProperty("careers").EnumerateArray())
            if (career.GetProperty("id").GetString() == careerId)
                return career.GetProperty("name").GetString() ?? rankTitle;
        return string.IsNullOrEmpty(rankTitle) ? Pretty(careerId) : rankTitle;
    }

    int TierRank(string tierId)
    {
        try { return Downtime.TierById(_downtime, tierId).GetProperty("rank").GetInt32(); }
        catch { return 0; }
    }

    string FormatDebrief(CampaignRunState state, CaseDebrief debrief, JsonElement _)
    {
        var record = state.CaseState!;
        var endingId = record.EndingId ?? state.CurrentCaseId ?? "";
        var heatDelta = 0;
        var factionBits = new List<string>();
        if (!string.IsNullOrEmpty(state.CurrentCaseId)
            && _campaign.Root.TryGetProperty("ending_outcomes", out var outcomes)
            && outcomes.TryGetProperty(state.CurrentCaseId, out var caseOutcomes)
            && caseOutcomes.TryGetProperty(endingId, out var outcome))
        {
            if (outcome.TryGetProperty("heat_delta", out var heat))
                heatDelta = heat.GetInt32();
            if (outcome.TryGetProperty("faction_deltas", out var deltas) && deltas.ValueKind == JsonValueKind.Object)
            {
                foreach (var pair in deltas.EnumerateObject())
                    factionBits.Add($"{Pretty(pair.Name)} {pair.Value.GetInt32():+0;-0;0}");
            }
        }
        var sway = debrief.SwayReward + record.SwayDelta;
        var factionLine = factionBits.Count == 0 ? "Faction standing holds." : "Faction standing: " + string.Join(", ", factionBits) + ".";
        var partyCount = Math.Max(1, state.Hub.ListMembers().Count);
        var xpEach = debrief.XpReward;
        var xpTotal = xpEach * partyCount;
        return string.Join("\n", new[]
        {
            debrief.Summary,
            $"Sway {(sway >= 0 ? "+" : "")}{sway} from this case's close and any commendations earned along the way.",
            $"Discretion settles at {record.Discretion} because the case carried that cover into the ending.",
            $"Heat {(heatDelta >= 0 ? "+" : "")}{heatDelta} from how loudly the ending landed on the harbour.",
            $"Hollow-Taint {(record.CorruptionDelta >= 0 ? "+" : "")}{record.CorruptionDelta} and Mental Fracture {(record.FractureDelta >= 0 ? "+" : "")}{record.FractureDelta} from what the case asked of the retinue.",
            $"XP +{xpEach} to each acolyte. Retinue XP +{xpTotal}.",
            factionLine,
            "Continue to the Safe House to apply these changes.",
        });
    }

    string DialogueGreeting(string npc) => _shellContent.DialogueGreeting(npc);

    void AddUnavailableSealChoices(CaseView view, JsonElement caseDef, CaseRunState caseState)
    {
        if (caseState.Seals > 0) return;
        var scene = caseDef.GetProperty("scenes").GetProperty(caseState.CurrentSceneId);
        if (!scene.TryGetProperty("choices", out var choices) || choices.ValueKind != JsonValueKind.Array)
            return;
        var shown = view.Choices.Select(choice => choice.Id).ToHashSet(StringComparer.Ordinal);
        foreach (var choice in choices.EnumerateArray())
        {
            var minSeals = choice.TryGetProperty("min_seals", out var gate) ? gate.GetInt32() : 0;
            if (minSeals <= 0) continue;
            var id = choice.GetProperty("id").GetString() ?? "";
            if (shown.Contains(id)) continue;
            view.Choices.Add(new ShellCaseChoice
            {
                Id = id,
                Label = choice.GetProperty("label").GetString() ?? id,
                Description = SealStatusLabel(caseState.Seals),
                Enabled = false,
            });
        }
    }

    static int DiscretionDeltaForChoice(JsonElement caseDef, CaseStepLogEntry last)
    {
        if (!caseDef.GetProperty("scenes").TryGetProperty(last.FromScene, out var scene))
            return 0;
        if (!scene.TryGetProperty("choices", out var choices) || choices.ValueKind != JsonValueKind.Array)
            return 0;
        foreach (var choice in choices.EnumerateArray())
        {
            if (choice.GetProperty("id").GetString() != last.ChoiceId) continue;
            JsonElement blob = default;
            if (choice.TryGetProperty("skill_check", out var skill) && skill.ValueKind == JsonValueKind.Object)
            {
                var branch = last.Success == true ? "on_success" : "on_failure";
                if (choice.TryGetProperty(branch, out blob) && blob.ValueKind == JsonValueKind.Object
                    && blob.TryGetProperty("discretion_delta", out var skillDelta))
                    return skillDelta.GetInt32();
                return 0;
            }
            if (choice.TryGetProperty("effects", out blob) && blob.ValueKind == JsonValueKind.Object
                && blob.TryGetProperty("discretion_delta", out var delta))
                return delta.GetInt32();
            if (choice.TryGetProperty("discretion_delta", out var top))
                return top.GetInt32();
            return 0;
        }
        return 0;
    }

    bool DestinationIsEnding(JsonElement choice, string sceneId, JsonElement caseDef)
    {
        bool Ending(string? target)
        {
            if (string.IsNullOrEmpty(target) || target == sceneId) return false;
            return caseDef.GetProperty("scenes").TryGetProperty(target, out var scene)
                && scene.TryGetProperty("ending", out var ending) && ending.ValueKind == JsonValueKind.True;
        }
        if (choice.TryGetProperty("next_scene", out var next) && next.ValueKind == JsonValueKind.String && Ending(next.GetString()))
            return true;
        foreach (var branchName in new[] { "on_success", "on_failure" })
        {
            if (choice.TryGetProperty(branchName, out var branch) && branch.ValueKind == JsonValueKind.Object
                && branch.TryGetProperty("next_scene", out var branchNext) && branchNext.ValueKind == JsonValueKind.String
                && Ending(branchNext.GetString()))
                return true;
        }
        return false;
    }

    interface IShellRandom
    {
        uint? State { get; }
        int Calls { get; }
        int Next(int minInclusive, int maxExclusive);
    }

    sealed class ShellLcg : IShellRandom
    {
        public uint StateValue { get; private set; }
        public uint? State => StateValue;
        public int Calls { get; private set; }
        public ShellLcg(int seed) => StateValue = unchecked((uint)seed);
        public ShellLcg(uint state) => StateValue = state;
        public int Next(int minInclusive, int maxExclusive)
        {
            Calls++;
            StateValue = Lcg.LcgNext(StateValue);
            return Lcg.RangeInclusive(StateValue, minInclusive, maxExclusive - 1);
        }
    }

    sealed class CountingRandom : IShellRandom
    {
        readonly Random _inner;
        public uint? State => null;
        public int Calls { get; private set; }
        public CountingRandom(int seed) => _inner = new Random(seed);
        public int Next(int minInclusive, int maxExclusive)
        {
            Calls++;
            return _inner.Next(minInclusive, maxExclusive);
        }
        public void Skip(int calls)
        {
            for (var i = 0; i < calls; i++)
                Next(0, 1);
        }
    }

    sealed class ShellRng(IShellRandom rng) : IRng
    {
        public int RandInt(int minInclusive, int maxInclusive) => rng.Next(minInclusive, maxInclusive + 1);
    }
}

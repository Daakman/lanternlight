using System.Text.Json;
using System.Text.RegularExpressions;

namespace Lanternfall.Core;

/// <summary>Headless playable controller for the Emberreach campaign UI.
/// Godot scenes bind to the view-models; tests drive the same methods.</summary>
public sealed class GameShell
{
    static readonly string[] CharIds = ["ws", "bs", "str", "tgh", "agil", "int", "per", "wp", "fel"];
    static readonly string[] CharGenSteps =
    [
        "Name", "Homeworld", "Background", "Career", "Characteristics",
        "Skill and Talent", "Omen", "Starting Equipment", "Retinue",
    ];
    public const string CompanionBrenId = "companion_bren";
    public const string CompanionSeraId = "companion_sera";
    public const string CompanionHoltId = "companion_holt";
    static readonly string[] CompanionNames = ["Acolyte Bren", "Acolyte Sera", "Acolyte Holt"];

    readonly string _dataDir;
    readonly CharGenCatalog _chargenCatalog;
    readonly DowntimeCatalog _downtime;
    readonly CampaignCatalog _campaign;
    readonly BestiaryCatalog _bestiary;
    readonly TurnOrderCatalog _turnOrder;
    readonly JsonElement _maps;
    readonly GameData _gameData;
    IShellRandom _rng;

    public ShellScreen Screen { get; private set; } = ShellScreen.Title;
    public string LastError { get; private set; } = "";
    public string LastMessage { get; private set; } = "";
    public int Seed { get; private set; }
    public string SaveDirectory { get; }
    public CellParty? Party { get; private set; }
    public CampaignRunState? CampaignState { get; private set; }
    public TacticalEncounterState? Encounter { get; private set; }
    public int? ForcedRoll { get; set; }
    public int? ForcedTarget { get; set; }

    CharGenDraft _draft = new();
    readonly List<CharGenResult> _recruits = [];
    string _pendingBattleAction = "";
    string? _selectedTargetId;
    int? _selectedX;
    int? _selectedY;
    bool _skirmishOnly;
    string _battleReturn = "case";
    string _battleIntro = "";
    string _leadUnitId = "";
    readonly Dictionary<string, string> _unitNames = new(StringComparer.Ordinal);
    readonly List<string> _shellLog = [];
    readonly Dictionary<string, string> _battleMemberIds = new(StringComparer.Ordinal);
    readonly Dictionary<string, int> _clipAmmo = new(StringComparer.Ordinal);
    int _battleSerial;
    string _loadoutMemberId = "";
    ShellScreen _loadoutReturn = ShellScreen.Hub;
    string? _pausedSceneId;
    string? _pausedCaseId;
    readonly HashSet<string> _introducedMembers = new(StringComparer.Ordinal);
    string _openDialogueNpc = "";
    string _dialogueSceneId = "";
    ShellScreen _saveReturn = ShellScreen.Hub;
    string _pendingOverwriteSlot = "";
    public static readonly string[] NamedSaveSlots = ["slot_1", "slot_2", "slot_3"];

    public GameShell(string? dataDir = null, int seed = 42, string? saveDirectory = null)
    {
        if (string.IsNullOrWhiteSpace(saveDirectory))
            throw new ArgumentException("saveDirectory is required and must be a non-empty path.", nameof(saveDirectory));
        _dataDir = dataDir ?? CaseEngine.DefaultDataDir();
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

    public CharGenView CharGenScreen()
    {
        var view = new CharGenView
        {
            Step = _draft.Step,
            StepName = CharGenSteps[Math.Clamp(_draft.Step, 0, CharGenSteps.Length - 1)],
            Name = _draft.Name,
            HomeworldId = _draft.HomeworldId,
            BackgroundId = _draft.BackgroundId,
            CareerId = _draft.CareerId,
            StatMode = _draft.StatMode,
            SkillChoice = _draft.SkillChoice,
            TalentChoice = _draft.TalentChoice,
            LoadoutId = _draft.LoadoutId,
            Characteristics = new Dictionary<string, int>(_draft.Characteristics),
            PointBuy = new Dictionary<string, int>(_draft.PointBuy),
            PointBuyRemaining = PointBuyRemaining(),
            WoundsRoll = _draft.WoundsRoll,
            SparksRoll = _draft.SparksRoll,
            OmenRoll = _draft.OmenRoll,
            Homeworlds = Options(_chargenCatalog.Root.GetProperty("homeworlds")),
            Backgrounds = Options(_chargenCatalog.Root.GetProperty("backgrounds")),
            Careers = Options(_chargenCatalog.Root.GetProperty("careers")),
            Recruits = _recruits.Select((r, i) => new ShellPartyRow
            {
                Id = MemberId(r.Member.Name, i),
                Name = r.Member.Name,
                Role = CareerDisplayName(r.Member.CareerId, r.Member.CareerRankTitle),
                Wounds = r.Member.Wounds,
                MaxWounds = r.Member.MaxWounds,
                Corruption = r.Member.Corruption,
                Insanity = r.Member.Insanity,
            }).ToList(),
        };
        if (_draft.BackgroundId is not null)
        {
            var background = ById(_chargenCatalog.Root.GetProperty("backgrounds"), _draft.BackgroundId);
            view.Skills = StrList(background, "skill_options").Select(id => new ShellOption { Id = id, Label = SkillLabel(id, ""), Detail = SkillHelp(id) }).ToList();
            view.Talents = StrList(background, "talent_options").Select(id => new ShellOption { Id = id, Label = TalentLabel(id), Detail = TalentHelp(id) }).ToList();
        }
        if (_draft.OmenRoll is int omen)
        {
            var omenRow = CharGen.LookupOmen(omen, _chargenCatalog);
            view.OmenName = omenRow.GetProperty("name").GetString() ?? "";
            view.OmenDescription = FormatOmenText(omenRow);
        }
        view.BaselineGearNote = BaselineGearNote();
        if (_chargenCatalog.Root.TryGetProperty("starting_loadouts", out var loadouts) && loadouts.ValueKind == JsonValueKind.Array)
        {
            foreach (var loadout in loadouts.EnumerateArray())
            {
                view.Loadouts.Add(new ShellOption
                {
                    Id = loadout.GetProperty("id").GetString() ?? "",
                    Label = loadout.GetProperty("name").GetString() ?? "",
                    Detail = loadout.TryGetProperty("description", out var loadoutDesc) ? loadoutDesc.GetString() ?? "" : "",
                });
            }
        }
        view.CanAdvance = CanAdvanceCharGen();
        view.CanFinish = _recruits.Count > 0;
        view.Summary = BuildCharGenSummary();
        view.RetinueNote = "The Magister may assign other acolytes to your retinue as deemed necessary.";
        return view;
    }

    public HubView Hub()
    {
        var hub = RequireHub();
        var tier = Downtime.TierById(_downtime, hub.SafehouseTier);
        var next = NextTier(hub.SafehouseTier);
        var view = new HubView
        {
            SafehouseTier = hub.SafehouseTier,
            SafehouseName = tier.GetProperty("name").GetString() ?? hub.SafehouseTier,
            Influence = hub.Influence,
            Subtlety = hub.Subtlety,
            Heat = hub.Heat,
            Cycle = hub.Cycle,
            NextTierId = next?.GetProperty("id").GetString(),
            NextTierLabel = next is null ? "" : next.Value.GetProperty("name").GetString() ?? "",
            Installed = [.. hub.Upgrades],
            CanLaunchCase = CampaignState is { Phase: "case" } || CampaignState is { Phase: "downtime" },
            LaunchLabel = CampaignState?.Phase == "downtime" ? "Resolve Cycle and Launch Next Case" : "Launch Next Case",
            Description = HubCopy("place", tier.TryGetProperty("description", out var tierDesc) ? tierDesc.GetString() ?? "" : ""),
            InfluenceNote = HubCopy("influence_earn", "Earn Influence by closing cases, Magister commendations, key leads, and Cultivate Contacts."),
            LeaveLabel = LeaveSafehouseLabel(),
            CanLeave = true,
            LanternSparks = LeadSparksSafe(),
            PartyXp = hub.ListMembers().Sum(member => SnapshotOf(member).Xp),
            LeaveDetail = CampaignState?.Phase == "downtime"
                ? HubCopy("leave_next_detail", "Resolves the current downtime week if needed, then opens the next Emberreach case.")
                : HubCopy("leave_case_detail", "Returns you to the exact case scene you left, including the Magister's Study."),
            InspectLoadoutDetail = HubCopy("inspect_loadout", "Opens the loadout screen so you can inspect and swap weapons, armour, and usable gear."),
            AssignRemainingDetail = HubCopy("assign_remaining", "Assigns every unassigned accompanying acolyte to Recuperate, which heals wounds and clears Fatigue."),
            ResolveCycleDetail = HubCopy("resolve_cycle", "Spends the week's downtime assignments, pays upkeep, and advances the campaign. Unassigned acolytes Recuperate."),
            SaveDetail = HubCopy("save_game", "Opens three save slots. Occupied slots ask you to confirm overwrite before they are replaced."),
            ReturnTitleDetail = HubCopy("return_title", "Returns to the title screen. Unsaved progress since the last save is not kept."),
            UpgradeDetail = next is null
                ? HubCopy("upgrade_detail", "The Safe House is already at the highest tier.")
                : $"Costs {next.Value.GetProperty("upgrade_cost").GetInt32()} Influence. Capacity becomes {next.Value.GetProperty("capacity").GetInt32()} accompanying acolytes. {HubCopy("upgrade_detail", "A higher tier raises capacity and improves recovery.")}",
            ResourceHelp = HubCopy("resource_help", "Heat is harbour attention. Cycle is the downtime week. XP is experience. Lantern-Sparks reroll one failed investigation."),
            TermHelp = string.Join(" ", new[]
            {
                HubCopy("lost_to_hollow", "Lost-to-Hollow: Hollow-Taint has taken the acolyte past recovery."),
                HubCopy("mind_shattered", "Mind-shattered: Mental Fracture has broken the acolyte's nerve."),
                HubCopy("tagged_gear", "Tagged gear: kit marked damaged or spent in the field."),
            }),
            Upkeep = tier.GetProperty("upkeep_influence").GetInt32(),
            Capacity = tier.GetProperty("capacity").GetInt32(),
            NextTierCost = next?.GetProperty("upgrade_cost").GetInt32() ?? 0,
            BrenToggleDetail = BrenMember() is { } brenMember
                ? (brenMember.Active
                    ? HubCopy("bren_leave", "Acolyte Bren stays at the Safe House and does not walk the case with the retinue.")
                    : HubCopy("bren_take", "Acolyte Bren checks his field kit and accompanies the retinue onto the case."))
                : "",
        };
        view.ResourceLine = $"Influence {view.Influence}  ·  Subtlety {view.Subtlety}  ·  Heat {view.Heat}  ·  Lantern-Sparks {view.LanternSparks}  ·  XP {view.PartyXp}  ·  Cycle {view.Cycle}  ·  Upkeep {view.Upkeep}  ·  Capacity {view.Capacity}";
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
                Insanity = snapshot.Insanity,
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
                Detail = $"Influence {upgrade.GetProperty("influence_cost").GetInt32()} · min {Downtime.TierById(_downtime, upgrade.GetProperty("min_tier").GetString() ?? hub.SafehouseTier).GetProperty("name").GetString()}. {(upgrade.TryGetProperty("description", out var upgradeDesc) ? upgradeDesc.GetString() ?? "" : "")}{(hub.Upgrades.Contains(id) ? "" : TierRank(hub.SafehouseTier) < TierRank(upgrade.GetProperty("min_tier").GetString() ?? "") ? " Locked until that Safe House tier is reached." : "")}",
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
            throw new InvalidOperationException("no active case");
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
            Subtlety = state.CaseState.Subtlety,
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
            LoadoutSummary = LeadLoadoutSummary(),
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
            foreach (var choice in available.Where(choice => DialogueNpc(choice) == _openDialogueNpc))
                view.Choices.Add(BuildCaseChoice(choice, state.CaseState.CurrentSceneId, caseDef));
            view.Choices.Add(new ShellCaseChoice
            {
                Id = "dialogue:close",
                Label = "Finish speaking / Step back",
                Description = $"End the conversation with {_openDialogueNpc} and return to the scene's main actions.",
            });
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
        if (state.CaseState.CurrentSceneId == "magister_briefing" && BrenMember() is { } briefingBren)
        {
            var accompanying = briefingBren.Active;
            view.Choices.Insert(0, new ShellCaseChoice
            {
                Id = accompanying ? "leave_bren_at_safehouse" : "take_bren_along",
                Label = accompanying
                    ? "Leave Acolyte Bren at the Safe House"
                    : "Take Acolyte Bren onto the case as field acolyte",
                Description = accompanying
                    ? "Acolyte Bren stays at the Safe House and does not walk the case with the retinue."
                    : "Acolyte Bren checks his field kit and accompanies the retinue onto the case.",
            });
        }
        return view;
    }

    static string DialogueNpc(JsonElement choice) =>
        choice.TryGetProperty("dialogue_npc", out var npc) && npc.ValueKind == JsonValueKind.String
            ? npc.GetString() ?? ""
            : "";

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

    public BattleView Battle()
    {
        var encounter = Encounter ?? throw new InvalidOperationException("no active encounter");
        TacticalLoop.AdvanceIfCurrentDown(encounter, _turnOrder, _maps);
        var map = TacticalGrid.GetMap(encounter.MapId, _maps);
        var current = TacticalLoop.CurrentCombatant(encounter);
        if (current is not null && (!current.Alive || current.Wounds <= 0))
            current = null;
        var callsigns = Callsigns(encounter);
        var enemiesRemaining = encounter.Combatants.Values.Count(c => c.Alive && c.Wounds > 0 && !TacticalLoop.IsPlayerFaction(c.Faction, _turnOrder));
        var view = new BattleView
        {
            MapId = encounter.MapId,
            MapName = map.GetProperty("name").GetString() ?? encounter.MapId,
            Width = encounter.Board.Width,
            Height = encounter.Board.Height,
            Status = encounter.Status,
            Round = encounter.RoundNumber,
            CurrentUnitId = current?.Id ?? "",
            CurrentCallsign = current is null ? "" : callsigns.GetValueOrDefault(current.Id, current.Id),
            CurrentName = current is null ? "" : UnitName(current),
            PlayerTurn = current is not null && TacticalLoop.IsPlayerFaction(current.Faction, _turnOrder) && encounter.Status == "active",
            HalfActionsLeft = current?.HalfActionsLeft ?? 0,
            ReactionAvailable = current?.ReactionAvailable ?? false,
            PendingAction = _pendingBattleAction,
            PendingReaction = encounter.PendingReaction is not null,
            CanDodge = encounter.PendingReaction is not null,
            CanParry = encounter.PendingReaction is not null && PendingKind(encounter) == "melee",
            LoadoutSummary = CurrentLoadoutSummary(current, current),
            Intro = _battleIntro,
            EnemiesRemaining = enemiesRemaining,
            SelectedTargetId = _selectedTargetId ?? "",
            LeaveLabel = _battleReturn == "case" ? "Return to Case" : _battleReturn == "hub" ? "Return to Safe House" : "Return to Title",
            Legend =
            [
                "Terrain: # Wall  ·  H High Cover  ·  c Low Cover  ·  , Difficult  ·  ! Hazard  ·  · Open",
                "Units: ★ Active Turn  ·  Green = You/Allies  ·  Red = Hostiles  ·  ◎ Target",
            ],
            CombatLogHeader = encounter.Status != "active"
                ? ""
                : current is null
                    ? "Waiting for the next combatant."
                    : $"{callsigns.GetValueOrDefault(current.Id, current.Id)} ({UnitName(current)})'s turn",
            CombatLog = CurrentTurnLog(encounter, callsigns),
        };
        view.Objective = encounter.Status == "active"
            ? $"Defeat all hostile combatants ({enemiesRemaining} remaining)"
            : encounter.Status == "victory"
                ? "All hostiles neutralized"
                : "Fall back and regroup";
        view.StatusBanner = encounter.Status switch
        {
            "victory" => "VICTORY — All hostiles neutralized!",
            "defeat" => "DEFEAT — Fall back to regroup",
            "retreated" => "DEFEAT — Fall back to regroup",
            _ => "",
        };
        var orderBits = encounter.InitiativeOrder.Select(id =>
        {
            var combatant = encounter.Combatants[id];
            var tag = callsigns.GetValueOrDefault(id, id);
            if (!combatant.Alive || combatant.Wounds <= 0) return $"{tag} down";
            return current?.Id == id ? $"★ {tag}" : tag;
        });
        view.TurnOrderStrip = $"Round {encounter.RoundNumber} · Turn Order: {string.Join(" -> ", orderBits)}";
        if (encounter.Status != "active")
            view.TurnPrompt = "";
        else if (current is null)
            view.TurnPrompt = "Waiting for the next combatant.";
        else if (view.PendingReaction)
            view.TurnPrompt = ReactionPromptText(encounter);
        else if (view.PlayerTurn)
        {
            var who = view.CurrentCallsign == "YOU"
                ? $"Your turn: {view.CurrentCallsign} ({view.CurrentName})"
                : $"Your turn: you control {view.CurrentName} ({view.CurrentCallsign})";
            view.TurnPrompt = $"{who} · {CurrentLoadoutSummary(current, current)} · {ActionBudgetText(current)}";
        }
        else
            view.TurnPrompt = $"Enemy turn: {view.CurrentCallsign} ({view.CurrentName})";
        view.ActionBudget = encounter.Status != "active" || current is null ? "" : ActionBudgetText(current);
        view.CombatHelp = "Half actions spend one pip; a Full action spends two. Single / semi / full are firing modes: one shot, a short burst, or a long burst. Reaction: Ready means you can Dodge or Parry. Stance braces. Disengage leaves melee. Aim improves the next shot.";
        view.ReactionPrompt = view.PendingReaction ? ReactionPromptText(encounter) : "";
        view.Actions = BattleActions(view, current);
        view.EnemyTurnLabel = current is null
            ? "Run Enemy Turn"
            : $"Run Enemy Turn ({view.CurrentCallsign}: {view.CurrentName})";

        HashSet<(int X, int Y)> reachable = [];
        if (current is not null && current.Alive && current.Wounds > 0 && view.PlayerTurn && _pendingBattleAction is "half_move" or "full_move" or "disengage")
        {
            var budget = MoveBudget(current, _pendingBattleAction);
            foreach (var tile in TacticalGrid.ReachableTiles(encounter.Board, current.Id, _maps, budget))
                reachable.Add((tile.X, tile.Y));
        }
        for (var y = 0; y < encounter.Board.Height; y++)
        {
            for (var x = 0; x < encounter.Board.Width; x++)
            {
                var terrain = encounter.Board.Tiles[y][x];
                var unit = encounter.Board.UnitAt(x, y);
                LoopCombatant? combatant = unit is null ? null : encounter.Combatants.GetValueOrDefault(unit.Id);
                var (coverKind, coverAp) = CoverInfo(terrain);
                var callsign = combatant is null ? null : callsigns.GetValueOrDefault(combatant.Id, combatant.Id);
                var active = current is not null && combatant is not null && current.Id == combatant.Id;
                var isTarget = combatant is not null && combatant.Id == _selectedTargetId;
                var isAlly = combatant is not null && TacticalLoop.IsPlayerFaction(combatant.Faction, _turnOrder);
                var isFoe = combatant is not null && !isAlly;
                var label = callsign;
                if (label is not null)
                {
                    if (isTarget && isFoe) label = $"◎{label}";
                    if (active) label = $"★{label}";
                }
                var tile = new ShellTile
                {
                    X = x,
                    Y = y,
                    Terrain = terrain,
                    UnitId = unit?.Id,
                    UnitLabel = label,
                    Callsign = callsign,
                    UnitName = combatant is null ? null : UnitName(combatant),
                    Faction = combatant?.Faction,
                    Wounds = combatant?.Wounds ?? 0,
                    MaxWounds = combatant?.WoundsMax ?? 0,
                    Cover = terrain is "low_cover" or "high_cover",
                    CoverKind = coverKind,
                    CoverAp = coverAp,
                    Reachable = reachable.Contains((x, y)),
                    Selected = _selectedX == x && _selectedY == y,
                    Active = active,
                    IsTarget = isTarget,
                    IsAlly = isAlly,
                    IsFoe = isFoe,
                };
                if (current is not null && unit is not null && unit.Id != current.Id)
                    tile.HasLos = TacticalGrid.HasLineOfSight(encounter.Board, encounter.Board.GetUnit(current.Id).X, encounter.Board.GetUnit(current.Id).Y, x, y, _maps);
                tile.Tooltip = TileTooltip(tile, reachable.Contains((x, y)));
                view.Tiles.Add(tile);
            }
        }
        foreach (var id in encounter.InitiativeOrder)
        {
            var combatant = encounter.Combatants[id];
            var callsign = callsigns.GetValueOrDefault(id, id);
            view.Initiative.Add(new ShellInitiativeRow
            {
                UnitId = id,
                Label = callsign,
                Callsign = callsign,
                Name = UnitName(combatant),
                Faction = combatant.Faction,
                Initiative = combatant.Initiative,
                Current = current?.Id == id,
                Alive = combatant.Alive && combatant.Wounds > 0,
            });
            var unit = encounter.Board.GetUnit(id);
            var terrain = encounter.Board.Tiles[unit.Y][unit.X];
            var (coverKind, _) = CoverInfo(terrain);
            var isFoe = !TacticalLoop.IsPlayerFaction(combatant.Faction, _turnOrder);
            view.Roster.Add(new ShellRosterRow
            {
                UnitId = id,
                Callsign = callsign,
                Name = UnitName(combatant),
                Faction = combatant.Faction,
                Wounds = combatant.Wounds,
                MaxWounds = combatant.WoundsMax,
                Ammo = combatant.WeaponRange <= 1 || combatant.WeaponClip <= 0
                    ? "Melee"
                    : $"Ammo: {combatant.Ammo}/{combatant.WeaponClip}",
                Cover = $"in {coverKind}",
                Alive = combatant.Alive && combatant.Wounds > 0,
                IsFoe = isFoe,
                IsTarget = id == _selectedTargetId,
                Active = current?.Id == id,
            });
        }
        return view;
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
        _draft = new CharGenDraft { Name = "Acolyte Vale" };
        _recruits.Clear();
        Party = null;
        CampaignState = null;
        Encounter = null;
        _skirmishOnly = false;
        Screen = ShellScreen.CharGen;
        LastError = "";
        LastMessage = "Magister Ivelle waits on a name.";
    }

    public void OpenLoad()
    {
        Screen = ShellScreen.Load;
        LastError = "";
    }

    public void SetCharGenName(string name)
    {
        _draft.Name = name?.Trim() ?? "";
        LastError = "";
    }

    public void SelectHomeworld(string id) { _draft.HomeworldId = id; LastError = ""; }
    public void SelectBackground(string id)
    {
        _draft.BackgroundId = id;
        _draft.SkillChoice = null;
        _draft.TalentChoice = null;
        LastError = "";
    }
    public void SelectCareer(string id) { _draft.CareerId = id; LastError = ""; }
    public void SetStatMode(string mode)
    {
        _draft.StatMode = mode is "point_buy" ? "point_buy" : "rolled";
        if (_draft.StatMode == "point_buy" && _draft.PointBuy.Count == 0)
            ResetPointBuy();
        LastError = "";
    }
    public void SelectSkill(string id) { _draft.SkillChoice = id; LastError = ""; }
    public void SelectTalent(string id) { _draft.TalentChoice = id; LastError = ""; }
    public void SelectLoadout(string id) { _draft.LoadoutId = id; LastError = ""; }

    public void RollCharacteristics()
    {
        if (_draft.HomeworldId is null) { Fail("choose a homeworld first"); return; }
        var rolled = CharGen.RollCharacteristics(_chargenCatalog, _draft.HomeworldId, Seed + _recruits.Count + _draft.Step);
        _draft.Characteristics = new Dictionary<string, int>((Dictionary<string, int>)rolled["characteristics"]!);
        _draft.StatMode = "rolled";
        LastMessage = "Characteristics rolled.";
        LastError = "";
    }

    public void SetPointBuy(string characteristic, int points)
    {
        if (!CharIds.Contains(characteristic)) { Fail("unknown characteristic"); return; }
        _draft.PointBuy[characteristic] = Math.Clamp(points, 0, 15);
        _draft.StatMode = "point_buy";
        if (_draft.HomeworldId is not null && PointBuyRemaining() == 0)
        {
            try
            {
                var bought = CharGen.AllocatePointBuy(_chargenCatalog, _draft.PointBuy, _draft.HomeworldId);
                _draft.Characteristics = new Dictionary<string, int>((Dictionary<string, int>)bought["characteristics"]!);
                LastError = "";
            }
            catch (Exception ex) { Fail(ex.Message); }
        }
    }

    public void RollOmenPackage()
    {
        _draft.WoundsRoll = _rng.Next(1, 6);
        _draft.SparksRoll = _rng.Next(1, 11);
        _draft.OmenRoll = _rng.Next(1, 101);
        LastMessage = $"Wounds {_draft.WoundsRoll}, Lantern-Sparks {_draft.SparksRoll}, omen {_draft.OmenRoll}.";
        LastError = "";
    }

    public bool AdvanceCharGen()
    {
        try
        {
            if (!CanAdvanceCharGen()) { Fail("complete this step first"); return false; }
            if (_draft.Step == 4 && _draft.StatMode == "rolled" && _draft.Characteristics.Count == 0)
                RollCharacteristics();
            if (_draft.Step == 6 && _draft.OmenRoll is null)
                RollOmenPackage();
            if (_draft.Step == 7)
            {
                CommitRecruit();
                _draft.Step = 8;
                return true;
            }
            _draft.Step = Math.Min(8, _draft.Step + 1);
            LastError = "";
            return true;
        }
        catch (Exception ex) { Fail(ex.Message); return false; }
    }

    public void BackCharGen()
    {
        if (_draft.Step == 8 && _recruits.Count > 0)
        {
            _draft.Step = 7;
            return;
        }
        if (_draft.Step == 0)
            return;
        _draft.Step = Math.Max(0, _draft.Step - 1);
    }

    public void AddCompanion()
    {
        if (_recruits.Count == 0) { Fail("create the lead acolyte first"); return; }
        if (_recruits.Count >= 4) { Fail("the retinue is full"); return; }
        Fail("companions join after they are introduced in the case, starting with Acolyte Bren at the Magister's briefing");
    }

    public bool FinishCharGen()
    {
        try
        {
            if (_recruits.Count == 0) CommitRecruit();
            Party = BuildParty(_recruits);
            foreach (var member in Party.Members)
            {
                EnsureFieldIssue(member.Snapshot);
                _introducedMembers.Add(member.Id);
            }
            OfferBren();
            var seals = Math.Max(1, _recruits.Sum(r => Convert.ToInt32(r.Summary.GetValueOrDefault("starting_seals") ?? 0)));
            Party.Seals = seals;
            var hub = Downtime.CreateHub(Party, new Dictionary<string, object?> { ["subtlety"] = 50, ["heat"] = 0 },
                "emberreach_arc", Seed, 40, _downtime);
            CampaignState = Campaign.StartCampaign(_campaign, hub, 50, seals, Seed, 40, Party, "emberreach_arc", _dataDir);
            ClearPausedScene();
            SyncPartySeals();
            Screen = ShellScreen.Case;
            LastMessage = "The Emberreach Arc opens in the Magister's Study.";
            LastError = "";
            return true;
        }
        catch (Exception ex) { Fail(ex.Message); return false; }
    }

    public void QuickSkirmish()
    {
        try
        {
            _recruits.Clear();
            _recruits.Add(CharGen.GenerateRandomAcolyte(_chargenCatalog, "Acolyte Vale", Seed));
            _recruits.Add(CharGen.GenerateRandomAcolyte(_chargenCatalog, "Acolyte Bren", Seed + 3));
            Party = BuildParty(_recruits);
            CampaignState = null;
            _skirmishOnly = true;
            StartBattle("pier_nine_warehouse", ["gutter_knife_pack", "ash_broker_runner"], "title",
                "Quick tactical skirmish on Pier Nine. Clear the warehouse floor.");
            LastMessage = "Quick tactical skirmish on Pier Nine.";
        }
        catch (Exception ex) { Fail(ex.Message); }
    }

    public bool ChooseCase(string choiceId)
    {
        try
        {
            var state = RequireCampaign();
            if (state.Phase != "case" || state.CaseState is null || state.CurrentCaseId is null)
            { Fail("no case is active"); return false; }
            var caseDef = _campaign.Cases[state.CurrentCaseId];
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
                _openDialogueNpc = choiceId["dialogue:open:".Length..];
                _dialogueSceneId = state.CaseState.CurrentSceneId;
                LastMessage = DialogueGreeting(_openDialogueNpc);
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

            JsonElement choice = default;
            if (state.CaseState.PendingReroll is null)
            {
                choice = CaseEngine.GetAvailableChoices(caseDef, state.CaseState)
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
            }
            else
            {
                var scene = caseDef.GetProperty("scenes").GetProperty(state.CaseState.CurrentSceneId);
                foreach (var entry in scene.GetProperty("choices").EnumerateArray())
                {
                    if (entry.GetProperty("id").GetString() == choiceId)
                    {
                        choice = entry;
                        break;
                    }
                }
                if (choice.ValueKind != JsonValueKind.Object) { Fail("choice is not available"); return false; }
            }

            int? roll = null;
            int? target = null;
            var assistants = 0;
            if (choice.ValueKind == JsonValueKind.Object && choice.TryGetProperty("skill_check", out var skill) && skill.ValueKind == JsonValueKind.Object)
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
                StartBattle(MapForEncounter(state.CurrentCaseId, encounter), encounter.AdversaryIds, "case", LastMessage);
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
        catch (Exception ex) { Fail(ex.Message); return false; }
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
                StartBattle(MapForEncounter(state.CurrentCaseId, encounter), encounter.AdversaryIds, "case", LastMessage);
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
        catch (Exception ex) { Fail(ex.Message); return false; }
    }

    public void ContinueFromCase()
    {
        LastError = "";
        var state = CampaignState;
        if (state is null) { GoTitle(); return; }
        if (state.CaseState is { Completed: true })
        {
            Campaign.SettleCompletedCase(_campaign, state);
            ClearPausedScene();
            SyncPartySeals();
        }
        if (state.Completed || state.Phase is "epilogue" or "complete") Screen = ShellScreen.Epilogue;
        else if (state.Phase == "downtime") Screen = ShellScreen.Hub;
        else Screen = ShellScreen.Case;
    }

    public bool UpgradeSafehouse()
    {
        try
        {
            var hub = RequireHub();
            var next = NextTier(hub.SafehouseTier) ?? throw new InvalidOperationException("safe house is already at the highest tier");
            Downtime.UpgradeSafehouse(hub, next.GetProperty("id").GetString()!, _downtime);
            LastMessage = $"Safe house raised to {next.GetProperty("name").GetString()}.";
            LastError = "";
            return true;
        }
        catch (Exception ex) { Fail(ex.Message); return false; }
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
        catch (Exception ex) { Fail(ex.Message); return false; }
    }

    public bool AssignDowntime(string memberId, string actionId, string? factionId = null, string? skillId = null)
    {
        try
        {
            var state = RequireCampaign();
            if (state.Phase == "downtime")
                Campaign.AssignCampaignDowntime(state, memberId, actionId, factionId, skillId);
            else
                Downtime.AssignDowntimeAction(state.Hub, memberId, actionId, factionId, skillId, _downtime);
            LastMessage = $"{memberId} assigned to {Pretty(actionId)}.";
            LastError = "";
            return true;
        }
        catch (Exception ex) { Fail(ex.Message); return false; }
    }

    public bool AssignAllDowntime(string actionId = "recuperate")
    {
        try
        {
            var hub = RequireHub();
            foreach (var member in hub.ListMembers())
            {
                var snapshot = SnapshotOf(member);
                if (snapshot.Dead || !SaveLoad.Bool(member, "active", true)) continue;
                AssignDowntime(SaveLoad.Str(member, "id"), actionId, actionId == "cultivate_contacts" ? "lanternate_curia" : null);
            }
            return LastError.Length == 0;
        }
        catch (Exception ex) { Fail(ex.Message); return false; }
    }

    public bool ResolveDowntime()
    {
        try
        {
            var state = RequireCampaign();
            if (state.Phase != "downtime") { Fail("the retinue is not in downtime"); return false; }
            foreach (var member in state.Hub.ListMembers())
            {
                var snapshot = SnapshotOf(member);
                var id = SaveLoad.Str(member, "id");
                if (snapshot.Dead || !SaveLoad.Bool(member, "active", true)) continue;
                if (!state.Hub.Assignments.ContainsKey(id))
                    Campaign.AssignCampaignDowntime(state, id, "recuperate");
            }
            var result = Campaign.ResolveCampaignDowntime(_campaign, state);
            ClearPausedSceneIfCaseChanged();
            LastMessage = $"Downtime cycle {result.GetValueOrDefault("cycle")} resolved.";
            LastError = "";
            Screen = state.Phase == "case" ? ShellScreen.Case : Screen;
            return true;
        }
        catch (Exception ex) { Fail(ex.Message); return false; }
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
        _pausedSceneId = CampaignState.CaseState?.CurrentSceneId;
        _pausedCaseId = CampaignState.CurrentCaseId;
        Screen = ShellScreen.Hub;
    }

    public void CloseSave()
    {
        Screen = _saveReturn is ShellScreen.Save or ShellScreen.Load ? ShellScreen.Hub : _saveReturn;
        LastError = "";
    }

    public void OpenSave()
    {
        if (Party is null) { Fail("nothing to save"); return; }
        _saveReturn = Screen is ShellScreen.Save or ShellScreen.Load ? _saveReturn : Screen;
        _pendingOverwriteSlot = "";
        Screen = ShellScreen.Save;
        LastError = "";
    }

    public bool SaveGame(string slotName = "emberreach", bool overwrite = true)
    {
        try
        {
            if (Party is null) { Fail("nothing to save"); return false; }
            if (!overwrite && ListSaveSlots().Contains(slotName))
            {
                _pendingOverwriteSlot = slotName;
                Fail($"Slot {slotName} already holds a save. Confirm overwrite to replace it.");
                return false;
            }
            _pendingOverwriteSlot = "";
            WriteBattleWounds();
            SyncPartySeals();
            var investigation = CampaignState is null
                ? SaveLoad.DefaultInvestigationState()
                : Downtime.InvestigationPatch(CampaignState.Hub);
            var campaignBlob = CampaignState is null
                ? SaveLoad.DefaultCampaignSection()
                : SaveLoad.ParseObject(Campaign.ExportCampaignProgressJson(CampaignState));
            var shellBlob = new Dictionary<string, object?>
            {
                ["shell_screen"] = Screen.ToString(),
                ["seed"] = Seed,
                ["battle_return"] = _battleReturn,
                ["skirmish_only"] = _skirmishOnly,
                ["encounter_json"] = Encounter is null ? null : TacticalLoop.SerializeEncounter(Encounter),
                ["paused_scene_id"] = _pausedSceneId,
                ["paused_case_id"] = _pausedCaseId,
                ["introduced_members"] = _introducedMembers.ToList(),
                ["battle_member_ids"] = _battleMemberIds.ToDictionary(pair => pair.Key, pair => (object?)pair.Value),
                ["clip_ammo"] = _clipAmmo.ToDictionary(pair => pair.Key, pair => (object?)pair.Value),
                ["battle_serial"] = _battleSerial,
            };
            if (_rng.State is uint rngState)
                shellBlob["rng_state"] = (long)rngState;
            else
                shellBlob["rng_calls"] = _rng.Calls;
            var envelope = SaveLoad.SerializeSave(
                CampaignState?.CampaignId ?? "skirmish",
                slotName,
                DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ"),
                party: Party,
                investigationState: investigation,
                worldFlags: CampaignState?.CampaignFlags,
                encounterLog: [],
                campaign: campaignBlob,
                shell: shellBlob);
            var saved = SaveLoad.SaveSlot(SaveDirectory, slotName, envelope);
            if (saved.GetValueOrDefault("ok") is not true)
            { Fail(Convert.ToString(saved.GetValueOrDefault("error")) ?? "save failed"); return false; }
            LastMessage = $"Saved slot {slotName}.";
            LastError = "";
            if (Screen == ShellScreen.Save)
                Screen = _saveReturn;
            return true;
        }
        catch (Exception ex) { Fail(ex.Message); return false; }
    }

    public bool LoadGame(string slotName = "emberreach")
    {
        var previousParty = Party;
        var previousCampaign = CampaignState;
        var previousEncounter = Encounter;
        var previousScreen = Screen;
        var previousSeed = Seed;
        var previousRng = _rng;
        var previousSerial = _battleSerial;
        var previousClip = _clipAmmo.ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.Ordinal);
        var previousMap = _battleMemberIds.ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.Ordinal);
        var previousIntroduced = _introducedMembers.ToHashSet(StringComparer.Ordinal);
        var previousPaused = _pausedSceneId;
        var previousPausedCase = _pausedCaseId;
        var previousSkirmish = _skirmishOnly;
        var previousReturn = _battleReturn;
        try
        {
            var loaded = SaveLoad.LoadSlot(SaveDirectory, slotName);
            if (loaded.GetValueOrDefault("ok") is not true)
            { Fail(Convert.ToString(loaded.GetValueOrDefault("error")) ?? "load failed"); return false; }
            var nextParty = (CellParty)loaded["party"]!;
            foreach (var member in nextParty.Members)
                EnsureFieldIssue(member.Snapshot);
            var payload = (Dictionary<string, object?>)loaded["payload"]!;
            var progress = payload["campaign"] as Dictionary<string, object?>;
            if (progress is not null && !progress.ContainsKey("campaign_id"))
                progress = null;
            var shellBlob = payload["shell"] as Dictionary<string, object?>;
            if (shellBlob is not null && shellBlob.Count == 0)
                shellBlob = null;
            if (progress is null || shellBlob is null)
            {
                var log = payload["encounter_log"] as List<object?> ?? [];
                progress ??= log.OfType<Dictionary<string, object?>>().FirstOrDefault(entry => entry.ContainsKey("campaign_id"));
                shellBlob ??= log.OfType<Dictionary<string, object?>>().FirstOrDefault(entry => entry.ContainsKey("shell_screen"));
            }
            CampaignRunState? nextCampaign = null;
            if (progress is not null)
            {
                var json = SaveLoad.CanonicalJson(progress);
                nextCampaign = Campaign.ImportCampaignProgressJson(json, _dataDir);
            }
            ValidateLoadedCatalogRefs(nextParty, nextCampaign);
            Party = nextParty;
            CampaignState = nextCampaign;
            if (CampaignState is not null)
                CampaignState.Hub.AttachParty(nextParty);
            Encounter = null;
            _battleMemberIds.Clear();
            RestoreRng(shellBlob);
            RestoreClipAmmo(shellBlob);
            if (nextCampaign is not null)
            {
                SyncPartySeals();
                RestoreLoadedScreen(shellBlob);
            }
            else
            {
                RestoreLoadedScreen(shellBlob);
                if (Screen is ShellScreen.Title or ShellScreen.Load)
                    Screen = Encounter is null ? ShellScreen.Title : ShellScreen.Battle;
            }
            LastMessage = $"Loaded slot {slotName}.";
            LastError = "";
            return true;
        }
        catch (Exception ex)
        {
            Party = previousParty;
            CampaignState = previousCampaign;
            Encounter = previousEncounter;
            Screen = previousScreen;
            Seed = previousSeed;
            _rng = previousRng;
            _battleSerial = previousSerial;
            _clipAmmo.Clear();
            foreach (var pair in previousClip) _clipAmmo[pair.Key] = pair.Value;
            _battleMemberIds.Clear();
            foreach (var pair in previousMap) _battleMemberIds[pair.Key] = pair.Value;
            _introducedMembers.Clear();
            foreach (var id in previousIntroduced) _introducedMembers.Add(id);
            _pausedSceneId = previousPaused;
            _pausedCaseId = previousPausedCase;
            _skirmishOnly = previousSkirmish;
            _battleReturn = previousReturn;
            Fail(ex.Message);
            return false;
        }
    }

    public List<string> ListSaveSlots()
    {
        var listed = SaveLoad.ListSlots(SaveDirectory);
        if (listed.GetValueOrDefault("slots") is List<object?> slots)
            return slots.Select(s => Convert.ToString(s) ?? "").Where(s => s.Length > 0).ToList();
        return [];
    }

    public void BeginPendingAction(string action)
    {
        _pendingBattleAction = action;
        LastError = "";
    }

    public bool ClickTile(int x, int y)
    {
        try
        {
            var encounter = Encounter ?? throw new InvalidOperationException("no encounter");
            _selectedX = x;
            _selectedY = y;
            var occupant = encounter.Board.UnitAt(x, y);
            if (occupant is not null) _selectedTargetId = occupant.Id;
            if (_pendingBattleAction is "half_move" or "full_move" or "disengage")
                return ExecuteBattle(_pendingBattleAction, x, y, null);
            if (_pendingBattleAction == "attack" && occupant is not null)
                return ExecuteBattle("standard_attack", null, null, occupant.Id);
            return true;
        }
        catch (Exception ex) { Fail(ex.Message); return false; }
    }

    public bool SelectTarget(string unitId)
    {
        try
        {
            var encounter = Encounter ?? throw new InvalidOperationException("no encounter");
            if (!encounter.Combatants.TryGetValue(unitId, out var combatant) || !combatant.Alive || combatant.Wounds <= 0)
            { Fail("that target is not available"); return false; }
            _selectedTargetId = unitId;
            var unit = encounter.Board.GetUnit(unitId);
            _selectedX = unit.X;
            _selectedY = unit.Y;
            LastError = "";
            LastMessage = $"Target selected: {Callsigns(encounter).GetValueOrDefault(unitId, unitId)} ({UnitName(combatant)}).";
            return true;
        }
        catch (Exception ex) { Fail(ex.Message); return false; }
    }

    public bool HalfMove(int x, int y) => ExecuteBattle("half_move", x, y, null);
    public bool FullMove(int x, int y) => ExecuteBattle("full_move", x, y, null);
    public bool Disengage(int x, int y) => ExecuteBattle("disengage", x, y, null);
    public bool Aim() => ExecuteBattle("aim_half", null, null, null);
    public bool Attack(string? targetId = null)
    {
        var id = targetId ?? _selectedTargetId ?? NearestEnemyId();
        if (!TargetIsLivingFoe(id))
            id = NearestEnemyId();
        if (!string.IsNullOrEmpty(id))
            _selectedTargetId = id;
        return ExecuteBattle("standard_attack", null, null, id);
    }
    public bool Reload() => ExecuteBattle("reload", null, null, null);
    public bool DefensiveStance() => ExecuteBattle("defensive_stance", null, null, null);
    public bool EndTurn() => ExecuteBattle("end_turn", null, null, null);
    public string? SelectedTargetId => _selectedTargetId;

    public List<(int X, int Y)> ReachableMoveTiles()
    {
        var tiles = new List<(int X, int Y)>();
        if (Encounter is null || Screen != ShellScreen.Battle) return tiles;
        var battle = Battle();
        if (!battle.PlayerTurn || battle.PendingReaction || battle.Status != "active") return tiles;
        var current = TacticalLoop.CurrentCombatant(Encounter);
        if (current is null || !current.Alive || current.Wounds <= 0) return tiles;
        var budget = current.HalfActionsLeft >= 2
            ? MoveBudget(current, "full_move")
            : current.HalfActionsLeft >= 1 ? MoveBudget(current, "half_move") : 0;
        if (budget <= 0) return tiles;
        foreach (var tile in TacticalGrid.ReachableTiles(Encounter.Board, current.Id, _maps, budget))
        {
            if (tile.X == current.X && tile.Y == current.Y) continue;
            tiles.Add((tile.X, tile.Y));
        }
        return tiles;
    }

    public List<string> AttackableEnemyIds()
    {
        var ids = new List<string>();
        if (Encounter is null || Screen != ShellScreen.Battle) return ids;
        var battle = Battle();
        if (!battle.PlayerTurn || battle.PendingReaction || battle.Status != "active") return ids;
        var current = TacticalLoop.CurrentCombatant(Encounter);
        if (current is null || !current.Alive || current.Wounds <= 0) return ids;
        var origin = Encounter.Board.GetUnit(current.Id);
        foreach (var combatant in Encounter.Combatants.Values)
        {
            if (!combatant.Alive || combatant.Wounds <= 0) continue;
            if (TacticalLoop.IsPlayerFaction(combatant.Faction, _turnOrder)) continue;
            var unit = Encounter.Board.GetUnit(combatant.Id);
            var dist = TacticalGrid.ChebyshevDistance(origin.X, origin.Y, unit.X, unit.Y);
            var los = dist <= 1 || TacticalGrid.HasLineOfSight(Encounter.Board, origin.X, origin.Y, unit.X, unit.Y, _maps);
            if (los && dist <= Math.Max(1, current.WeaponRange))
                ids.Add(combatant.Id);
        }
        return ids;
    }

    public Dictionary<string, (int Ammo, int Clip, bool Melee)> UnitAmmo()
    {
        var ammo = new Dictionary<string, (int Ammo, int Clip, bool Melee)>(StringComparer.Ordinal);
        if (Encounter is null) return ammo;
        foreach (var combatant in Encounter.Combatants.Values)
        {
            var melee = combatant.WeaponRange <= 1 || combatant.WeaponClip <= 0;
            ammo[combatant.Id] = (combatant.Ammo, combatant.WeaponClip, melee);
        }
        return ammo;
    }

    public bool TryMoveTo(int x, int y)
    {
        try
        {
            var encounter = Encounter ?? throw new InvalidOperationException("no encounter");
            StepAiUntilPlayer();
            if (encounter.Status != "active") return FinishBattleIfOver();
            if (encounter.PendingReaction is not null) { Fail("resolve the waiting reaction first"); return false; }
            var current = TacticalLoop.CurrentCombatant(encounter);
            if (current is null || !TacticalLoop.IsPlayerFaction(current.Faction, _turnOrder))
            { Fail("not your turn"); return false; }
            var occupant = encounter.Board.UnitAt(x, y);
            if (occupant is not null) { Fail("that tile is occupied"); return false; }
            var halfBudget = MoveBudget(current, "half_move");
            var fullBudget = MoveBudget(current, "full_move");
            var halfReach = TacticalGrid.ReachableTiles(encounter.Board, current.Id, _maps, halfBudget)
                .Any(tile => tile.X == x && tile.Y == y);
            var fullReach = TacticalGrid.ReachableTiles(encounter.Board, current.Id, _maps, fullBudget)
                .Any(tile => tile.X == x && tile.Y == y);
            if (current.HalfActionsLeft >= 1 && halfReach)
                return HalfMove(x, y);
            if (current.HalfActionsLeft >= 2 && fullReach)
                return FullMove(x, y);
            Fail("that tile is out of reach");
            return false;
        }
        catch (Exception ex) { Fail(ex.Message); return false; }
    }

    public bool StepAi()
    {
        try
        {
            var encounter = Encounter ?? throw new InvalidOperationException("no encounter");
            if (encounter.Status != "active") return FinishBattleIfOver();
            TacticalLoop.AdvanceIfCurrentDown(encounter, _turnOrder, _maps);
            var current = TacticalLoop.CurrentCombatant(encounter);
            if (current is null) return FinishBattleIfOver();
            if (!current.Alive || current.Wounds <= 0)
            {
                TacticalLoop.AdvanceIfCurrentDown(encounter, _turnOrder, _maps);
                return FinishBattleIfOver() || StepAiUntilPlayer();
            }
            if (TacticalLoop.IsPlayerFaction(current.Faction, _turnOrder)) return true;
            if (encounter.PendingReaction is not null) return true;
            TacticalLoop.RunAiTurn(encounter, _turnOrder, _maps, _bestiary);
            if (encounter.PendingReaction is not null) return true;
            return FinishBattleIfOver() || StepAiUntilPlayer();
        }
        catch (Exception ex) { Fail(ex.Message); return false; }
    }

    public bool StepAiUntilPlayer()
    {
        var guard = 0;
        while (Encounter is { Status: "active" } encounter && guard++ < 32)
        {
            TacticalLoop.AdvanceIfCurrentDown(encounter, _turnOrder, _maps);
            var current = TacticalLoop.CurrentCombatant(encounter);
            if (current is null) break;
            if (!current.Alive || current.Wounds <= 0) continue;
            if (TacticalLoop.IsPlayerFaction(current.Faction, _turnOrder)) return true;
            if (encounter.PendingReaction is not null) return true;
            TacticalLoop.RunAiTurn(encounter, _turnOrder, _maps, _bestiary);
            if (encounter.PendingReaction is not null) return true;
        }
        return FinishBattleIfOver();
    }

    public bool AutoFight(int maxTurns = 80)
    {
        var guard = 0;
        while (Encounter is { Status: "active" } && guard++ < maxTurns)
        {
            StepAiUntilPlayer();
            if (Encounter is not { Status: "active" }) break;
            if (Encounter.PendingReaction is not null)
            {
                AutoResolveReaction();
                continue;
            }
            var battle = Battle();
            if (!battle.PlayerTurn) continue;
            var enemy = NearestEnemyId();
            if (enemy is not null)
            {
                var encounter = Encounter!;
                var actor = TacticalLoop.CurrentCombatant(encounter);
                if (actor is null || !actor.Alive || actor.Wounds <= 0)
                {
                    TacticalLoop.AdvanceIfCurrentDown(encounter, _turnOrder, _maps);
                    continue;
                }
                var actorUnit = encounter.Board.GetUnit(actor.Id);
                var enemyUnit = encounter.Board.GetUnit(enemy);
                var dist = TacticalGrid.ChebyshevDistance(actorUnit.X, actorUnit.Y, enemyUnit.X, enemyUnit.Y);
                var los = TacticalGrid.HasLineOfSight(encounter.Board, actorUnit.X, actorUnit.Y, enemyUnit.X, enemyUnit.Y, _maps);
                var canShoot = dist <= Math.Max(1, actor.WeaponRange) && (dist <= 1 || los);
                if (canShoot && actor.HalfActionsLeft >= 1)
                {
                    if (actor.WeaponSpent && actor.WeaponRange > 1)
                        Reload();
                    else
                    {
                        Attack(enemy);
                        actor = TacticalLoop.CurrentCombatant(Encounter!);
                        if (actor is not null && Encounter is { Status: "active" } && actor.HalfActionsLeft >= 1 && actor.Alive && actor.Wounds > 0)
                        {
                            if (actor.WeaponSpent && actor.WeaponRange > 1) Reload();
                            else Attack(enemy);
                        }
                    }
                }
                else
                {
                    var step = BestStepToward(actor.Id, enemyUnit.X, enemyUnit.Y);
                    if (step is { } dest) HalfMove(dest.X, dest.Y);
                }
            }
            if (Encounter is { Status: "active" } && Battle().PlayerTurn)
                EndTurn();
        }
        return Encounter is { Status: "victory" or "defeat" or "retreated" };
    }

    public void StartHubSkirmish()
    {
        if (Party is null) { Fail("no retinue"); return; }
        _skirmishOnly = false;
        StartBattle("pier_nine_warehouse", ["gutter_knife_pack", "ash_broker_runner"], "hub",
            "A Safe House drill spills onto the warehouse grid.");
    }

    public void LeaveBattle()
    {
        FinishBattleIfOver();
        WriteBattleWounds();
        var status = Encounter?.Status;
        if (_skirmishOnly) { Screen = ShellScreen.Title; Encounter = null; _battleMemberIds.Clear(); return; }
        if (_battleReturn == "case")
        {
            if (CampaignState?.CaseState is { PendingEncounter: not null } caseState && status == "victory")
                CaseEngine.ResolvePendingEncounter(caseState, "victory");
            Screen = CampaignState?.Phase == "downtime" ? ShellScreen.Hub
                : CampaignState?.Completed == true ? ShellScreen.Epilogue
                : ShellScreen.Case;
        }
        else if (_battleReturn == "hub") Screen = ShellScreen.Hub;
        else Screen = ShellScreen.Title;
        Encounter = null;
        _battleMemberIds.Clear();
    }

    public bool EnterPendingEncounter()
    {
        try
        {
            LastError = "";
            var state = RequireCampaign();
            if (state.CaseState?.PendingEncounter is not { } encounter)
            { Fail("no encounter is pending"); return false; }
            StartBattle(MapForEncounter(state.CurrentCaseId, encounter), encounter.AdversaryIds, "case", LastMessage, retryPending: true);
            if (!string.IsNullOrEmpty(LastError) || Encounter is null)
                return false;
            return true;
        }
        catch (Exception ex) { Fail(ex.Message); return false; }
    }

    public void ReturnFromEpilogue() => GoTitle();

    bool ExecuteBattle(string actionId, int? x, int? y, string? targetId)
    {
        try
        {
            var encounter = Encounter ?? throw new InvalidOperationException("no encounter");
            StepAiUntilPlayer();
            if (encounter.Status != "active") return FinishBattleIfOver();
            if (encounter.PendingReaction is not null) { Fail("resolve the waiting reaction first"); return false; }
            TacticalLoop.ExecuteAction(encounter, actionId, _turnOrder, _maps, x, y, targetId);
            _pendingBattleAction = "";
            LastError = "";
            LastMessage = Pretty(actionId);
            if (actionId == "end_turn") StepAiUntilPlayer();
            return FinishBattleIfOver() || true;
        }
        catch (Exception ex) { Fail(ex.Message); return false; }
    }

    void StartBattle(string mapId, IReadOnlyList<string> adversaryIds, string returnTo, string intro = "", bool retryPending = false)
    {
        var map = TacticalGrid.GetMap(mapId, _maps);
        var combatants = new List<LoopCombatant>();
        _unitNames.Clear();
        var playerSpawns = map.GetProperty("spawns").GetProperty("lanternate").EnumerateArray().ToList();
        var foeSpawns = map.GetProperty("spawns").GetProperty("opposition").EnumerateArray().ToList();
        var partyMembers = (Party?.Members ?? []).Where(member => member.Active && member.Snapshot.Wounds > 0 && !member.Snapshot.Incapacitated).ToList();
        if (partyMembers.Count == 0)
        {
            Fail("No acolyte can take the grid. Recuperate the fallen at the Safe House before the next fight.");
            return;
        }
        _battleMemberIds.Clear();
        _leadUnitId = "";
        var playerCount = Math.Min(playerSpawns.Count, partyMembers.Count);
        for (var i = 0; i < playerCount; i++)
        {
            var spawn = playerSpawns[i];
            var member = i < partyMembers.Count ? partyMembers[i] : partyMembers.LastOrDefault();
            var combatant = PlayerCombatant(spawn, member, i);
            combatants.Add(combatant);
            if (member is not null)
                _battleMemberIds[combatant.Id] = member.Id;
            _unitNames[combatant.Id] = member?.Name ?? member?.Snapshot.Name ?? $"Acolyte {i + 1}";
            if (i == 0) _leadUnitId = combatant.Id;
        }
        var foes = adversaryIds.Count > 0 ? adversaryIds.ToList() : ["gutter_knife_pack"];
        var foeCount = Math.Min(foeSpawns.Count, Math.Max(1, foes.Count));
        for (var i = 0; i < foeCount; i++)
        {
            var spawn = foeSpawns[i];
            var templateId = foes[Math.Min(i, foes.Count - 1)];
            var combatant = FoeCombatant(spawn, templateId, i);
            combatants.Add(combatant);
            _unitNames[combatant.Id] = FoeName(templateId);
        }
        if (retryPending) _battleSerial++;
        Encounter = TacticalLoop.StartTacticalEncounter(mapId, combatants, Seed + (CampaignState?.ChapterIndex ?? 0) + _battleSerial, _turnOrder, _maps);
        Encounter.InteractivePlayerReactions = true;
        _battleReturn = returnTo;
        _battleIntro = string.IsNullOrWhiteSpace(intro) ? LastMessage : intro;
        _pendingBattleAction = "";
        _selectedTargetId = null;
        _shellLog.Clear();
        if (!string.IsNullOrWhiteSpace(_battleIntro))
            _shellLog.Add(_battleIntro);
        Screen = ShellScreen.Battle;
        StepAiUntilPlayer();
        _selectedTargetId ??= NearestEnemyId();
        FinishBattleIfOver();
    }

    LoopCombatant PlayerCombatant(JsonElement spawn, PartyMember? member, int index)
    {
        var snap = member?.Snapshot ?? new MemberSnapshot { Name = $"Acolyte {index + 1}", Characteristics = CharIds.ToDictionary(id => id, _ => 35), MaxWounds = 10, Wounds = 10 };
        var chars = snap.Characteristics;
        var weapon = FindWeapon(snap);
        ParseDamage(weapon is { } armed ? armed.GetProperty("damage").GetString() ?? "1d5" : "1d5", out var sides, out var bonus);
        var rangeBand = weapon is { } ranged ? ranged.GetProperty("range_band").GetString() ?? "melee" : "melee";
        var byLocation = LocationArmourOf(snap);
        return new LoopCombatant
        {
            Id = spawn.GetProperty("id").GetString() ?? $"acolyte_{index + 1}",
            Faction = "lanternate",
            Agility = chars.GetValueOrDefault("agil", 35),
            Ws = chars.GetValueOrDefault("ws", 35),
            Bs = chars.GetValueOrDefault("bs", 35),
            Tgh = chars.GetValueOrDefault("tgh", 35),
            Wp = chars.GetValueOrDefault("wp", 35),
            Wounds = Math.Max(0, snap.Wounds),
            WoundsMax = Math.Max(1, snap.MaxWounds),
            Armour = byLocation.GetValueOrDefault("body", snap.ArmourRating),
            ArmourByLocation = byLocation,
            WeaponDamageSides = sides,
            WeaponBonus = bonus,
            WeaponPen = weapon is { } armedPen ? armedPen.GetProperty("penetration").GetInt32() : 0,
            WeaponRange = RangeForBand(rangeBand),
            WeaponClip = weapon is { } clipWeapon ? CombatClip(clipWeapon) : 0,
            Ammo = StartingAmmo(member, weapon),
            ReloadActions = weapon is { } reloadWeapon ? CombatReloadActions(reloadWeapon) : 2,
            Talents = [.. snap.Talents],
            X = spawn.GetProperty("x").GetInt32(),
            Y = spawn.GetProperty("y").GetInt32(),
            Facing = spawn.TryGetProperty("facing", out var facing) ? facing.GetString() ?? "n" : "n",
        };
    }

    LoopCombatant FoeCombatant(JsonElement spawn, string templateId, int index)
    {
        var template = Bestiary.GetAdversary(templateId, _bestiary);
        var chars = template.Characteristics;
        var weapon = template.Weapons.FirstOrDefault();
        ParseDamage(weapon?.Damage ?? "1d10", out var sides, out var bonus);
        var range = RangeForBand(weapon?.RangeBand ?? "melee");
        var byLocation = new Dictionary<string, int>(template.ArmourByLocation, StringComparer.Ordinal);
        var armour = byLocation.GetValueOrDefault("body");
        return new LoopCombatant
        {
            Id = spawn.GetProperty("id").GetString() ?? $"foe_{index + 1}",
            Faction = "opposition",
            Agility = chars.GetValueOrDefault("agil", 30),
            Ws = chars.GetValueOrDefault("ws", 30),
            Bs = chars.GetValueOrDefault("bs", 25),
            Tgh = chars.GetValueOrDefault("tgh", 30),
            Wp = chars.GetValueOrDefault("wp", 25),
            Wounds = Math.Max(1, template.Wounds),
            WoundsMax = Math.Max(1, template.Wounds),
            Armour = armour,
            ArmourByLocation = byLocation,
            WeaponDamageSides = sides,
            WeaponBonus = bonus,
            WeaponPen = weapon?.Penetration ?? 0,
            WeaponRange = range,
            WeaponClip = range > 1 ? 8 : 0,
            Ammo = range > 1 ? 8 : 0,
            ReloadActions = 2,
            AiRole = template.AiRole,
            TemplateId = template.Id,
            X = spawn.GetProperty("x").GetInt32(),
            Y = spawn.GetProperty("y").GetInt32(),
            Facing = spawn.TryGetProperty("facing", out var facing) ? facing.GetString() ?? "s" : "s",
        };
    }

    bool FinishBattleIfOver()
    {
        if (Encounter is null) return false;
        if (Encounter.Status is "victory" or "defeat" or "retreated")
        {
            WriteBattleWounds();
            LastMessage = Encounter.Status == "victory"
                ? "VICTORY — All hostiles neutralized!"
                : "DEFEAT — Fall back to regroup";
            return true;
        }
        return false;
    }

    void CommitRecruit()
    {
        if (string.IsNullOrWhiteSpace(_draft.Name)) throw new InvalidOperationException("name is required");
        if (_draft.HomeworldId is null || _draft.BackgroundId is null || _draft.CareerId is null)
            throw new InvalidOperationException("homeworld, background, and career are required");
        if (_draft.SkillChoice is null || _draft.TalentChoice is null)
            throw new InvalidOperationException("skill and talent choices are required");
        if (string.IsNullOrWhiteSpace(_draft.LoadoutId))
            throw new InvalidOperationException("starting equipment is required");
        if (_draft.StatMode == "rolled" && _draft.Characteristics.Count == 0)
            RollCharacteristics();
        if (_draft.OmenRoll is null) RollOmenPackage();
        Dictionary<string, int>? allocations = _draft.StatMode == "point_buy" ? _draft.PointBuy : null;
        var built = CharGen.BuildCharacter(
            _chargenCatalog, _draft.Name, _draft.HomeworldId, _draft.BackgroundId, _draft.CareerId, _draft.StatMode,
            allocations, seed: Seed + _recruits.Count, talentChoice: _draft.TalentChoice, skillChoice: _draft.SkillChoice,
            woundsRoll: _draft.WoundsRoll, sparksRoll: _draft.SparksRoll, omenRoll: _draft.OmenRoll,
            loadoutId: _draft.LoadoutId);
        if (_recruits.Count > 0 && _draft.Step >= 7)
            _recruits[^1] = built;
        else
            _recruits.Add(built);
        LastMessage = $"{built.Member.Name} is sworn in.";
    }

    bool CanAdvanceCharGen() => _draft.Step switch
    {
        0 => !string.IsNullOrWhiteSpace(_draft.Name),
        1 => _draft.HomeworldId is not null,
        2 => _draft.BackgroundId is not null,
        3 => _draft.CareerId is not null,
        4 => _draft.StatMode == "rolled" || PointBuyRemaining() == 0,
        5 => _draft.SkillChoice is not null && _draft.TalentChoice is not null,
        6 => true,
        7 => !string.IsNullOrWhiteSpace(_draft.LoadoutId),
        8 => _recruits.Count > 0,
        _ => false,
    };

    int PointBuyBudget() =>
        _chargenCatalog.Root.GetProperty("rules").GetProperty("point_buy_free_points").GetInt32();

    int PointBuyRemaining()
    {
        var spent = CharIds.Sum(id => _draft.PointBuy.GetValueOrDefault(id));
        return PointBuyBudget() - spent;
    }

    void ResetPointBuy()
    {
        _draft.PointBuy = CharIds.ToDictionary(id => id, _ => 0);
        var leftover = PointBuyBudget();
        foreach (var id in CharIds)
        {
            var give = Math.Min(8, leftover);
            _draft.PointBuy[id] = give;
            leftover -= give;
        }
        if (leftover > 0) _draft.PointBuy["ws"] += leftover;
    }

    string BuildCharGenSummary()
    {
        if (_recruits.Count == 0 && _draft.Characteristics.Count == 0) return "";
        var chars = _draft.Characteristics.Count > 0
            ? string.Join("  ", CharIds.Select(id => $"{CharLabel(id)} {_draft.Characteristics.GetValueOrDefault(id)}"))
            : "";
        if (_draft.OmenRoll is int omen)
        {
            var omenRow = CharGen.LookupOmen(omen, _chargenCatalog);
            var omenName = omenRow.GetProperty("name").GetString() ?? "";
            var omenDesc = FormatOmenText(omenRow);
            var maxWounds = PreviewMaxWounds();
            var woundsBit = maxWounds is int total
                ? $"Wounds roll +{_draft.WoundsRoll} → {total} max wounds"
                : $"Wounds roll +{_draft.WoundsRoll}";
            var omenBit = string.IsNullOrEmpty(omenDesc) ? $"Omen: {omenName}" : $"Omen: {omenName} — {omenDesc}";
            chars = string.IsNullOrEmpty(chars)
                ? omenBit
                : chars + $"  ·  {woundsBit}  ·  Lantern-Sparks {_draft.SparksRoll}  ·  {omenBit}";
        }
        return chars;
    }

    int? PreviewMaxWounds()
    {
        if (_draft.HomeworldId is null || _draft.WoundsRoll is not int roll || _draft.OmenRoll is not int omen)
            return null;
        var homeworld = ById(_chargenCatalog.Root.GetProperty("homeworlds"), _draft.HomeworldId);
        var omenRow = CharGen.LookupOmen(omen, _chargenCatalog);
        var wounds = homeworld.GetProperty("wounds_base").GetInt32() + roll
            + (omenRow.TryGetProperty("wounds_delta", out var delta) ? delta.GetInt32() : 0);
        return Math.Max(1, wounds);
    }

    string BaselineGearNote()
    {
        var ids = new List<string>();
        void AddFrom(string catalog, string? id)
        {
            if (string.IsNullOrEmpty(id)) return;
            var row = ById(_chargenCatalog.Root.GetProperty(catalog), id);
            foreach (var gearId in StrList(row, "starting_gear"))
                if (!ids.Contains(gearId)) ids.Add(gearId);
        }
        AddFrom("homeworlds", _draft.HomeworldId);
        AddFrom("backgrounds", _draft.BackgroundId);
        AddFrom("careers", _draft.CareerId);
        var names = ids.Select(id => GearById(id)?.GetProperty("name").GetString() ?? Pretty(id)).ToList();
        if (names.Count == 0)
            return "Baseline Lanternate issue from homeworld, background, and career stays in the kit beside the loadout you choose.";
        return "Baseline Lanternate issue already in the kit: " + string.Join(", ", names) + ". Those items stay beside the loadout you choose.";
    }

    CellParty BuildParty(List<CharGenResult> recruits)
    {
        var party = Lanternfall.Core.Party.NewParty(Math.Max(4, recruits.Count), 0, "Emberreach retinue");
        for (var i = 0; i < recruits.Count; i++)
        {
            var snap = recruits[i].Member;
            Lanternfall.Core.Party.AddMember(party, new PartyMember
            {
                Id = MemberId(snap.Name, i),
                Name = snap.Name,
                Role = snap.CareerId,
                FormationSlot = i == 0 ? "front" : i == 1 ? "mid" : "rear",
                Snapshot = snap,
            });
        }
        return party;
    }

    int LeadTarget(string characteristic, string skillId)
    {
        var lead = LeadSnapshot();
        return lead.Characteristics.GetValueOrDefault(characteristic) + lead.Skills.GetValueOrDefault(skillId);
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
        var subtletyNow = state.CaseState?.Subtlety;
        if (subtletyNow is int after && cluesBefore is not null)
        {
            // Subtlety is already applied; report the live value when the last message mentioned a shift.
        }
        if (state.CaseState is not null)
        {
            var last = state.CaseState.StepLog.LastOrDefault();
            if (last is not null)
            {
                var delta = SubtletyDeltaForChoice(caseDef, last);
                if (delta != 0)
                {
                    var verb = delta > 0 ? "rose" : "fell";
                    narrative += $" Subtlety {verb} by {Math.Abs(delta)} after that choice, and is now {state.CaseState.Subtlety}.";
                }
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
        return Math.Max(0, lead.FateCurrent);
    }

    void SpendLeadSpark()
    {
        if (Party?.LeaderId is string leader && Party.MemberById(leader) is { } member)
        {
            member.Snapshot.FateCurrent = Math.Max(0, member.Snapshot.FateCurrent - 1);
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
        CampaignState ?? throw new InvalidOperationException("no campaign is active");

    JsonElement? NextTier(string currentId)
    {
        var current = Downtime.TierById(_downtime, currentId);
        var rank = current.GetProperty("rank").GetInt32();
        foreach (var tier in _downtime.Root.GetProperty("safehouse_tiers").EnumerateArray())
            if (tier.GetProperty("rank").GetInt32() == rank + 1)
                return tier;
        return null;
    }

    static string MapForCase(string? caseId) => caseId switch
    {
        "cinder_choir" => "st_vael_cloister",
        "lantern_vault" => "sealed_lantern_vault",
        _ => "pier_nine_warehouse",
    };

    string MapForEncounter(string? caseId, CaseEncounter encounter)
    {
        if (!string.IsNullOrEmpty(encounter.MapId)) return encounter.MapId;
        if (string.Equals(encounter.ConflictId, "unlight_shrine", StringComparison.Ordinal))
            return "shrine_under_pier";
        return MapForCase(caseId);
    }

    int RollD100() => _rng.Next(1, 101);

    bool TargetIsLivingFoe(string? unitId)
    {
        if (Encounter is null || string.IsNullOrEmpty(unitId)) return false;
        if (!Encounter.Combatants.TryGetValue(unitId, out var combatant)) return false;
        if (!combatant.Alive || combatant.Wounds <= 0) return false;
        var current = TacticalLoop.CurrentCombatant(Encounter);
        return current is null || combatant.Faction != current.Faction;
    }

    string? NearestEnemyId()
    {
        if (Encounter is null) return null;
        var current = TacticalLoop.CurrentCombatant(Encounter);
        if (current is null) return null;
        var origin = Encounter.Board.GetUnit(current.Id);
        return Encounter.Combatants.Values
            .Where(c => c.Alive && c.Wounds > 0 && c.Faction != current.Faction)
            .OrderBy(c => TacticalGrid.ChebyshevDistance(origin.X, origin.Y, Encounter.Board.GetUnit(c.Id).X, Encounter.Board.GetUnit(c.Id).Y))
            .ThenBy(c => c.Id, StringComparer.Ordinal)
            .Select(c => c.Id)
            .FirstOrDefault();
    }

    (int X, int Y)? BestCoverStep(string unitId)
    {
        if (Encounter is null) return null;
        var actor = Encounter.Combatants.GetValueOrDefault(unitId);
        if (actor is null || !actor.Alive || actor.Wounds <= 0) return null;
        var budget = MoveBudget(actor, "half_move");
        var tiles = TacticalGrid.ReachableTiles(Encounter.Board, unitId, _maps, budget)
            .Where(t => t.Cost > 0 && Encounter.Board.Tiles[t.Y][t.X] is "low_cover" or "high_cover")
            .OrderBy(t => t.Cost).ThenBy(t => t.Y).ThenBy(t => t.X)
            .ToList();
        if (tiles.Count == 0) return null;
        return (tiles[0].X, tiles[0].Y);
    }

    (int X, int Y)? BestStepToward(string unitId, int destX, int destY)
    {
        if (Encounter is null) return null;
        var actor = Encounter.Combatants.GetValueOrDefault(unitId);
        if (actor is null || !actor.Alive || actor.Wounds <= 0) return null;
        var budget = MoveBudget(actor, "half_move");
        var tiles = TacticalGrid.ReachableTiles(Encounter.Board, unitId, _maps, budget)
            .Where(t => t.Cost > 0)
            .OrderBy(t => TacticalGrid.ChebyshevDistance(t.X, t.Y, destX, destY))
            .ThenBy(t => t.Y).ThenBy(t => t.X)
            .ToList();
        if (tiles.Count == 0) return null;
        return (tiles[0].X, tiles[0].Y);
    }

    void Fail(string message)
    {
        LastError = message;
        LastMessage = message;
    }

    static List<ShellOption> Options(JsonElement array) =>
        array.EnumerateArray().Select(entry => new ShellOption
        {
            Id = entry.GetProperty("id").GetString()!,
            Label = entry.GetProperty("name").GetString() ?? entry.GetProperty("id").GetString()!,
            Detail = entry.TryGetProperty("description", out var desc) ? desc.GetString() ?? "" : "",
        }).ToList();

    static JsonElement ById(JsonElement array, string id) =>
        array.EnumerateArray().First(entry => entry.GetProperty("id").GetString() == id);

    static List<string> StrList(JsonElement obj, string key) =>
        obj.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.Array
            ? value.EnumerateArray().Select(v => v.GetString()!).ToList()
            : [];

    static MemberSnapshot SnapshotOf(Dictionary<string, object?> member)
    {
        if (member.TryGetValue("snapshot", out var snap) && snap is Dictionary<string, object?> dict)
            return MemberSnapshot.FromDict(dict);
        return MemberSnapshot.FromDict(member);
    }

    static string MemberId(string name, int index)
    {
        var slug = Regex.Replace(name.ToLowerInvariant(), "[^a-z0-9]+", "_").Trim('_');
        if (string.IsNullOrEmpty(slug)) slug = "acolyte";
        return $"{slug}_{index + 1}";
    }

    static string Pretty(string id) => string.Join(" ", id.Split('_', StringSplitOptions.RemoveEmptyEntries)
        .Select(part => char.ToUpperInvariant(part[0]) + part[1..]));

    Dictionary<string, string> Callsigns(TacticalEncounterState encounter)
    {
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        var allyIndex = 1;
        var foeIndex = 0;
        var leadId = _leadUnitId;
        if (string.IsNullOrEmpty(leadId))
        {
            leadId = encounter.Combatants.Values
                .Where(c => TacticalLoop.IsPlayerFaction(c.Faction, _turnOrder))
                .Select(c => c.Id)
                .FirstOrDefault() ?? "";
        }
        foreach (var id in encounter.InitiativeOrder.Concat(encounter.Combatants.Keys).Distinct(StringComparer.Ordinal))
        {
            if (!encounter.Combatants.TryGetValue(id, out var combatant) || map.ContainsKey(id))
                continue;
            if (TacticalLoop.IsPlayerFaction(combatant.Faction, _turnOrder))
            {
                if (id == leadId) map[id] = "YOU";
                else
                {
                    allyIndex++;
                    map[id] = $"A{allyIndex}";
                }
            }
            else
            {
                foeIndex++;
                map[id] = $"E{foeIndex}";
            }
        }
        return map;
    }

    string UnitName(LoopCombatant combatant) =>
        _unitNames.GetValueOrDefault(combatant.Id, string.IsNullOrEmpty(combatant.TemplateId) ? combatant.Id : Pretty(combatant.TemplateId));

    string FoeName(string templateId)
    {
        try { return Bestiary.GetAdversary(templateId, _bestiary).Name; }
        catch { return Pretty(templateId); }
    }

    static (string Kind, int Ap) CoverInfo(string terrain) => terrain switch
    {
        "high_cover" => ("High Cover", 4),
        "low_cover" => ("Low Cover", 2),
        "impassable" => ("Wall", 0),
        "difficult" => ("Difficult", 0),
        "hazard" => ("Hazard", 0),
        _ => ("Open", 0),
    };

    static string TileTooltip(ShellTile tile, bool reachable)
    {
        var cover = tile.CoverAp > 0 ? $"{tile.CoverKind} (+{tile.CoverAp} AP)" : tile.CoverKind;
        var head = $"({tile.X}, {tile.Y}) · {cover}";
        if (tile.UnitId is not null)
        {
            var occupied = $"Occupied by {tile.Callsign}: {tile.UnitName} ({tile.Wounds}/{tile.MaxWounds} Wounds)";
            if (tile.IsTarget) occupied += " [TARGET]";
            if (tile.Active) occupied += " [ACTIVE]";
            return $"{head} · {occupied}";
        }
        if (tile.Terrain == "impassable")
            return $"{head} · blocks movement and line of sight";
        if (reachable)
            return $"{head} · Click to move here";
        return head;
    }

    List<string> CurrentTurnLog(TacticalEncounterState encounter, Dictionary<string, string> callsigns)
    {
        var start = 0;
        for (var i = encounter.CombatLog.Count - 1; i >= 0; i--)
        {
            if (Convert.ToString(encounter.CombatLog[i].GetValueOrDefault("type")) == "begin_turn")
            {
                start = i;
                break;
            }
        }
        var lines = encounter.CombatLog.Skip(start).Select(entry => FormatLog(encounter, callsigns, entry)).Where(line => line.Length > 0).ToList();
        if (start == 0)
            lines.InsertRange(0, _shellLog);
        var header = lines.FirstOrDefault(line => line.Contains(" takes a turn.", StringComparison.Ordinal));
        var rest = lines.Where(line => !line.Contains(" takes a turn.", StringComparison.Ordinal)).ToList();
        var ordered = NewestActionBlocksFirst(rest);
        if (!string.IsNullOrEmpty(header))
            ordered.Insert(0, header);
        return ordered;
    }

    static List<string> NewestActionBlocksFirst(List<string> lines)
    {
        var blocks = new List<List<string>>();
        List<string>? current = null;
        foreach (var line in lines)
        {
            if (StartsActionBlock(line) || current is null)
            {
                current = [line];
                blocks.Add(current);
            }
            else
            {
                current.Add(line);
            }
        }
        blocks.Reverse();
        return blocks.SelectMany(block => block).ToList();
    }

    static bool StartsActionBlock(string line) =>
        line.Contains(" uses ", StringComparison.Ordinal)
        || line.Contains(" moves to ", StringComparison.Ordinal)
        || line.Contains(" disengages to ", StringComparison.Ordinal)
        || line.StartsWith("The fight begins", StringComparison.Ordinal);

    string FormatLog(TacticalEncounterState encounter, Dictionary<string, string> callsigns, Dictionary<string, object?> entry)
    {
        string Tag(string? unitId)
        {
            if (string.IsNullOrEmpty(unitId) || !encounter.Combatants.TryGetValue(unitId, out var combatant))
                return unitId ?? "Someone";
            var callsign = callsigns.GetValueOrDefault(unitId, unitId);
            return $"{callsign} ({UnitName(combatant)})";
        }

        var type = Convert.ToString(entry.GetValueOrDefault("type")) ?? "event";
        switch (type)
        {
            case "encounter_start":
                return "The fight begins. Initiative is set.";
            case "begin_turn":
            {
                var unitId = Convert.ToString(entry.GetValueOrDefault("unit_id"));
                var round = Convert.ToString(entry.GetValueOrDefault("round")) ?? encounter.RoundNumber.ToString();
                return $"Round {round}: {Tag(unitId)} takes a turn.";
            }
            case "action":
            {
                var unitId = Convert.ToString(entry.GetValueOrDefault("unit_id"));
                var action = Convert.ToString(entry.GetValueOrDefault("action_id")) ?? "";
                if (action is "half_move" or "full_move" or "disengage")
                {
                    if (unitId is not null && encounter.Combatants.ContainsKey(unitId))
                    {
                        var unit = encounter.Board.GetUnit(unitId);
                        var (coverKind, _) = CoverInfo(encounter.Board.Tiles[unit.Y][unit.X]);
                        var verb = action == "disengage" ? "disengages to" : "moves to";
                        return $"{Tag(unitId)} {verb} ({unit.X}, {unit.Y}) [{coverKind}].";
                    }
                }
                var actionLabel = action is "standard_attack" ? "Attack" : Pretty(action);
                return $"{Tag(unitId)} uses {actionLabel}.";
            }
            case "incoming_attack":
            {
                var attacker = Convert.ToString(entry.GetValueOrDefault("attacker_id"));
                var defender = Convert.ToString(entry.GetValueOrDefault("defender_id"));
                var kind = Convert.ToString(entry.GetValueOrDefault("kind")) == "melee" ? "strikes" : "fires at";
                return $"{Tag(attacker)} {kind} {Tag(defender)} — HIT! Choose Dodge, Parry, or Take the Hit.";
            }
            case "attack":
            case "opportunity_attack":
            {
                var attacker = Convert.ToString(entry.GetValueOrDefault("attacker_id"));
                var defender = Convert.ToString(entry.GetValueOrDefault("defender_id"));
                var hit = LogBool(entry, "hit");
                var damage = LogInt(entry, "damage_dealt");
                var wounds = LogInt(entry, "defender_wounds");
                var maxWounds = defender is not null && encounter.Combatants.TryGetValue(defender, out var foe) ? foe.WoundsMax : wounds;
                var kind = Convert.ToString(entry.GetValueOrDefault("kind")) == "melee" ? "strikes" : "fires at";
                var weapon = WeaponNameFor(encounter, attacker);
                var cover = LogInt(entry, "cover_ap");
                var armour = LogInt(entry, "armour");
                var soak = LogInt(entry, "soak");
                var why = AttackWhy(entry, hit);
                if (!hit)
                    return $"{Tag(attacker)} {kind} {Tag(defender)} with {weapon} — MISS{why}.";
                var raw = LogInt(entry, "damage_roll");
                if (raw <= 0) raw = damage + soak;
                var mitigation = $" Rolled {raw} damage before soak; soak {soak} (Toughness, armour {armour}, cover {cover}); {damage} wounds after soak.";
                return $"{Tag(attacker)} {kind} {Tag(defender)} with {weapon} — HIT{why}!{mitigation} {wounds}/{maxWounds} Wounds left.";
            }
            case "reaction":
            {
                var unitId = Convert.ToString(entry.GetValueOrDefault("unit_id"));
                var reaction = Pretty(Convert.ToString(entry.GetValueOrDefault("reaction")) ?? "reaction");
                var success = entry.GetValueOrDefault("success") is true;
                return $"{Tag(unitId)} tries to {reaction.ToLowerInvariant()} — {(success ? "SUCCESS" : "FAIL")}.";
            }
            case "hazard_tick":
            {
                var unitId = Convert.ToString(entry.GetValueOrDefault("unit_id"));
                var damage = Convert.ToInt32(entry.GetValueOrDefault("damage") ?? 0);
                return $"{Tag(unitId)} is caught in a hazard for {damage} damage.";
            }
            case "condition_tick":
            {
                var unitId = Convert.ToString(entry.GetValueOrDefault("unit_id"));
                var condition = Pretty(Convert.ToString(entry.GetValueOrDefault("condition")) ?? "condition");
                return $"{Tag(unitId)} suffers {condition}.";
            }
            case "power":
            {
                var unitId = Convert.ToString(entry.GetValueOrDefault("unit_id"));
                var targetId = Convert.ToString(entry.GetValueOrDefault("target_id"));
                var hit = entry.GetValueOrDefault("hit") is true;
                var damage = Convert.ToInt32(entry.GetValueOrDefault("damage_dealt") ?? 0);
                return hit
                    ? $"{Tag(unitId)} lashes {Tag(targetId)} with a power — HIT! {damage} damage."
                    : $"{Tag(unitId)} lashes {Tag(targetId)} with a power — MISS!";
            }
            case "encounter_end":
                return "";
            case "retreated":
                return "The retinue falls back from the grid.";
            default:
                return Pretty(type);
        }
    }

    static void ParseDamage(string expression, out int sides, out int bonus)
    {
        sides = 10;
        bonus = 0;
        var match = Regex.Match(expression ?? "", @"(\d*)d(\d+)([+-]\d+)?", RegexOptions.IgnoreCase);
        if (!match.Success) return;
        sides = int.Parse(match.Groups[2].Value);
        if (match.Groups[3].Success) bonus = int.Parse(match.Groups[3].Value);
    }

    static int MoveBudget(LoopCombatant combatant, string action)
    {
        var half = Math.Max(1, Dice.CharacteristicBonus(combatant.Agility));
        return action == "full_move" ? half * 2 : half;
    }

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

    void WriteBattleWounds()
    {
        if (Encounter is null || Party is null) return;
        foreach (var combatant in Encounter.Combatants.Values.Where(c => TacticalLoop.IsPlayerFaction(c.Faction, _turnOrder)))
        {
            if (!_battleMemberIds.TryGetValue(combatant.Id, out var memberId)) continue;
            var member = Party.MemberById(memberId);
            if (member is null) continue;
            member.Snapshot.Wounds = Math.Max(0, combatant.Wounds);
            _clipAmmo[memberId] = Math.Max(0, combatant.Ammo);
        }
    }

    void ValidateLoadedCatalogRefs(CellParty party, CampaignRunState? campaign)
    {
        var knownItems = KnownItemIds();
        foreach (var member in party.Members)
        {
            foreach (var itemId in member.Snapshot.Inventory.Concat(member.Snapshot.Gear).Concat(member.Snapshot.EquippedGear).Concat(member.Snapshot.EquippedArmour))
            {
                if (string.IsNullOrWhiteSpace(itemId)) continue;
                if (!knownItems.Contains(itemId))
                    throw new InvalidOperationException($"unknown inventory id '{itemId}'");
            }
            if (!string.IsNullOrEmpty(member.Snapshot.EquippedWeapon) && !knownItems.Contains(member.Snapshot.EquippedWeapon))
                throw new InvalidOperationException($"unknown weapon id '{member.Snapshot.EquippedWeapon}'");
        }
        if (campaign?.CaseState is { } caseState && !string.IsNullOrEmpty(campaign.CurrentCaseId)
            && _campaign.Cases.TryGetValue(campaign.CurrentCaseId, out var caseDef))
        {
            if (!caseDef.GetProperty("scenes").TryGetProperty(caseState.CurrentSceneId, out _))
                throw new InvalidOperationException($"unknown scene id '{caseState.CurrentSceneId}'");
            var clues = KnownClueIds();
            foreach (var clueId in caseState.CluesFound)
                if (!clues.Contains(clueId))
                    throw new InvalidOperationException($"unknown clue id '{clueId}'");
        }
    }

    HashSet<string> KnownClueIds()
    {
        var clues = new HashSet<string>(StringComparer.Ordinal);
        foreach (var loaded in _campaign.Cases.Values)
        {
            if (loaded.TryGetProperty("clues", out var clueMap) && clueMap.ValueKind == JsonValueKind.Object)
                foreach (var clue in clueMap.EnumerateObject())
                    clues.Add(clue.Name);
            if (!loaded.TryGetProperty("scenes", out var scenes) || scenes.ValueKind != JsonValueKind.Object) continue;
            foreach (var scene in scenes.EnumerateObject())
            {
                if (!scene.Value.TryGetProperty("choices", out var choices) || choices.ValueKind != JsonValueKind.Array) continue;
                foreach (var choice in choices.EnumerateArray())
                {
                    foreach (var blobName in new[] { "effects", "on_success", "on_failure" })
                    {
                        if (!choice.TryGetProperty(blobName, out var blob) || blob.ValueKind != JsonValueKind.Object) continue;
                        if (!blob.TryGetProperty("add_clues", out var added) || added.ValueKind != JsonValueKind.Array) continue;
                        foreach (var clue in added.EnumerateArray())
                            if (clue.ValueKind == JsonValueKind.String) clues.Add(clue.GetString()!);
                    }
                }
            }
        }
        CollectBonusClues(_campaign.Root, clues);
        return clues;
    }

    static void CollectBonusClues(JsonElement element, HashSet<string> clues)
    {
        if (element.ValueKind == JsonValueKind.Object)
        {
            if (element.TryGetProperty("bonus_clues", out var bonus) && bonus.ValueKind == JsonValueKind.Array)
                foreach (var clue in bonus.EnumerateArray())
                    if (clue.ValueKind == JsonValueKind.String) clues.Add(clue.GetString()!);
            foreach (var prop in element.EnumerateObject())
                CollectBonusClues(prop.Value, clues);
        }
        else if (element.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in element.EnumerateArray())
                CollectBonusClues(item, clues);
        }
    }

    HashSet<string> KnownItemIds()
    {
        var ids = new HashSet<string>(StringComparer.Ordinal);
        void AddArray(JsonElement root, string key)
        {
            if (!root.TryGetProperty(key, out var array) || array.ValueKind != JsonValueKind.Array) return;
            foreach (var entry in array.EnumerateArray())
                if (entry.TryGetProperty("id", out var id) && id.ValueKind == JsonValueKind.String)
                    ids.Add(id.GetString()!);
        }
        AddArray(_gameData["weapons"], "weapons");
        AddArray(_gameData["gear"], "gear");
        AddArray(_gameData["armour"], "armour");
        foreach (var catalog in new[] { "homeworlds", "backgrounds", "careers", "starting_loadouts" })
        {
            if (!_chargenCatalog.Root.TryGetProperty(catalog, out var rows) || rows.ValueKind != JsonValueKind.Array) continue;
            foreach (var row in rows.EnumerateArray())
            {
                foreach (var key in new[] { "starting_gear", "gear", "weapons", "armour" })
                {
                    if (!row.TryGetProperty(key, out var list) || list.ValueKind != JsonValueKind.Array) continue;
                    foreach (var item in list.EnumerateArray())
                        if (item.ValueKind == JsonValueKind.String) ids.Add(item.GetString()!);
                }
            }
        }
        return ids;
    }

    void RestoreLoadedScreen(Dictionary<string, object?>? shellBlob)
    {
        _skirmishOnly = shellBlob is not null && SaveLoad.Bool(shellBlob, "skirmish_only", false);
        _battleReturn = shellBlob is null ? "case" : SaveLoad.Str(shellBlob, "battle_return", "case");
        _pausedSceneId = shellBlob is null ? _pausedSceneId : SaveLoad.Str(shellBlob, "paused_scene_id", _pausedSceneId ?? "");
        _pausedCaseId = shellBlob is null ? _pausedCaseId : SaveLoad.Str(shellBlob, "paused_case_id", _pausedCaseId ?? "");
        RestoreIntroduced(shellBlob);
        var encounterJson = shellBlob is null ? "" : SaveLoad.Str(shellBlob, "encounter_json");
        if (!string.IsNullOrEmpty(encounterJson))
        {
            Encounter = TacticalLoop.DeserializeEncounter(encounterJson, _turnOrder, _maps);
            RemapBattleMembers(shellBlob);
            Screen = ShellScreen.Battle;
            return;
        }
        if (CampaignState?.CaseState?.PendingEncounter is not null)
        {
            Screen = ShellScreen.Case;
            return;
        }
        var saved = shellBlob is null ? "" : SaveLoad.Str(shellBlob, "shell_screen");
        if (Enum.TryParse<ShellScreen>(saved, out var screen) && screen is not ShellScreen.Load)
        {
            if (screen == ShellScreen.Battle)
                screen = CampaignState?.CaseState?.PendingEncounter is not null ? ShellScreen.Case
                    : CampaignState?.Phase == "downtime" ? ShellScreen.Hub
                    : CampaignState is null ? ShellScreen.Title
                    : ShellScreen.Case;
            if (screen == ShellScreen.Case && (CampaignState?.CaseState is null || CampaignState.CurrentCaseId is null))
            {
                screen = CampaignState is null ? ShellScreen.Title
                    : CampaignState.Completed || CampaignState.Phase is "epilogue" or "complete" ? ShellScreen.Epilogue
                    : ShellScreen.Hub;
            }
            Screen = screen;
            ClearPausedSceneIfCaseChanged();
            return;
        }
        if (CampaignState is null) { Screen = ShellScreen.Title; return; }
        Screen = CampaignState.Completed || CampaignState.Phase is "epilogue" or "complete" ? ShellScreen.Epilogue
            : CampaignState.Phase == "downtime" ? ShellScreen.Hub
            : ShellScreen.Case;
    }

    void RemapBattleMembers(Dictionary<string, object?>? shellBlob = null)
    {
        _battleMemberIds.Clear();
        if (Encounter is null || Party is null) return;
        _unitNames.Clear();
        _leadUnitId = "";
        if (shellBlob?.GetValueOrDefault("battle_member_ids") is Dictionary<string, object?> savedMap)
        {
            foreach (var pair in savedMap)
            {
                var memberId = Convert.ToString(pair.Value) ?? "";
                if (string.IsNullOrEmpty(memberId) || Party.MemberById(memberId) is not { } mapped) continue;
                _battleMemberIds[pair.Key] = memberId;
                _unitNames[pair.Key] = mapped.Name;
                if (string.IsNullOrEmpty(_leadUnitId)) _leadUnitId = pair.Key;
            }
        }
        if (_battleMemberIds.Count == 0)
        {
            var players = Encounter.Combatants.Values.Where(c => TacticalLoop.IsPlayerFaction(c.Faction, _turnOrder)).ToList();
            var roster = Party.Members.Where(member => member.Active).ToList();
            if (roster.Count == 0) roster = Party.Members;
            for (var i = 0; i < players.Count && i < roster.Count; i++)
            {
                _battleMemberIds[players[i].Id] = roster[i].Id;
                _unitNames[players[i].Id] = roster[i].Name;
                if (i == 0) _leadUnitId = players[i].Id;
            }
        }
        foreach (var combatant in Encounter.Combatants.Values.Where(c => !TacticalLoop.IsPlayerFaction(c.Faction, _turnOrder)))
            _unitNames[combatant.Id] = string.IsNullOrEmpty(combatant.TemplateId) ? combatant.Id : FoeName(combatant.TemplateId);
    }

    JsonElement? FindWeapon(MemberSnapshot snap)
    {
        var preferred = new List<string>();
        if (!string.IsNullOrEmpty(snap.EquippedWeapon)) preferred.Add(snap.EquippedWeapon);
        preferred.AddRange(snap.EquippedGear.Concat(snap.Gear).Concat(snap.Inventory));
        foreach (var itemId in preferred)
        {
            foreach (var weapon in _gameData["weapons"].GetProperty("weapons").EnumerateArray())
                if (weapon.GetProperty("id").GetString() == itemId)
                    return weapon;
        }
        return null;
    }

    Dictionary<string, int> LocationArmourOf(MemberSnapshot snap)
    {
        if (snap.ArmourByLocation.Count > 0)
            return new Dictionary<string, int>(snap.ArmourByLocation, StringComparer.Ordinal);
        if (snap.EquippedArmour.Count > 0)
        {
            var character = new Character
            {
                Name = snap.Name,
                HomeworldId = snap.HomeworldId,
                CareerId = snap.CareerId,
                Characteristics = new Dictionary<string, int>(snap.Characteristics),
                Skills = new Dictionary<string, int>(snap.Skills),
                EquippedArmour = [.. snap.EquippedArmour],
                Inventory = [.. snap.Inventory],
                ArmourRating = snap.ArmourRating,
            };
            return Equipment.ComputeLocationArmour(character, _gameData);
        }
        var rating = snap.ArmourRating;
        return Equipment.HitLocations.ToDictionary(location => location, _ => rating, StringComparer.Ordinal);
    }

    int RangeForBand(string band)
    {
        if (band == "melee") return 1;
        foreach (var entry in _maps.GetProperty("range_bands").EnumerateArray())
        {
            var id = entry.GetProperty("id").GetString();
            if (id == band || (band == "normal" && id == "standard"))
                return entry.GetProperty("max_distance").GetInt32();
        }
        return band == "short" ? 6 : band == "long" ? 24 : 12;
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
        catch { return Party?.Members.FirstOrDefault()?.Snapshot.FateCurrent ?? 0; }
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
        return Party.Members.FirstOrDefault(member => member.Name == "Acolyte Bren" && member.Id != leadId);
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

    static string FormatOmenText(JsonElement omenRow)
    {
        var description = omenRow.TryGetProperty("description", out var omenDesc) ? omenDesc.GetString() ?? "" : "";
        var bits = new List<string>();
        if (omenRow.TryGetProperty("characteristic_modifiers", out var mods) && mods.ValueKind == JsonValueKind.Object)
        {
            foreach (var prop in mods.EnumerateObject())
            {
                var value = prop.Value.GetInt32();
                if (value == 0) continue;
                bits.Add($"{(value > 0 ? "+" : "")}{value} {OmenCharLabel(prop.Name)}");
            }
        }
        if (omenRow.TryGetProperty("wounds_delta", out var wounds) && wounds.GetInt32() != 0)
            bits.Add($"{(wounds.GetInt32() > 0 ? "+" : "")}{wounds.GetInt32()} wounds");
        if (omenRow.TryGetProperty("sparks_delta", out var sparks) && sparks.GetInt32() != 0)
            bits.Add($"{(sparks.GetInt32() > 0 ? "+" : "")}{sparks.GetInt32()} Lantern-Sparks");
        if (omenRow.TryGetProperty("corruption", out var corr) && corr.GetInt32() != 0)
            bits.Add($"+{corr.GetInt32()} Hollow-Taint");
        if (omenRow.TryGetProperty("insanity", out var ins) && ins.GetInt32() != 0)
            bits.Add($"+{ins.GetInt32()} Mental Fracture");
        var mechanics = bits.Count == 0 ? "" : " (" + string.Join(", ", bits) + ")";
        if (string.IsNullOrEmpty(description)) return mechanics.Trim();
        return description + mechanics;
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
        : seals == 1 ? "Lanternate Seal: badge of office, 1 formal invocation remaining. Presenting it opens doors and spends Subtlety."
        : $"Lanternate Seal: badge of office, {seals} formal invocations remaining. Presenting it opens doors and spends Subtlety.";

    void OfferBren()
    {
        if (Party is null) return;
        if (BrenMember() is not null) return;
        if (Party.Members.Count >= 4) return;
        var built = CharGen.GenerateRandomAcolyte(_chargenCatalog, "Acolyte Bren", Seed + 3);
        Lanternfall.Core.Party.AddMember(Party, new PartyMember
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
        LastMessage = "Magister Ivelle assigns Acolyte Bren as the retinue's field acolyte. Choose whether he walks with you or keeps the Safe House.";
    }

    bool SetBrenAccompanying(bool accompany)
    {
        OfferBren();
        var bren = BrenMember();
        if (bren is null) { Fail("Acolyte Bren is not assigned to this retinue"); return false; }
        bren.Active = accompany;
        LastMessage = accompany
            ? "Acolyte Bren checks his field kit and falls in with the retinue."
            : "Acolyte Bren stays at the Safe House to keep the grate and the lamp.";
        LastError = "";
        Screen = ShellScreen.Case;
        return true;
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

    public void OpenLoadout(string? memberId = null)
    {
        _loadoutReturn = Screen is ShellScreen.Loadout ? _loadoutReturn : Screen;
        _loadoutMemberId = memberId ?? Party?.Members.FirstOrDefault()?.Id ?? "";
        Screen = ShellScreen.Loadout;
        LastError = "";
    }

    public void CloseLoadout()
    {
        Screen = _loadoutReturn is ShellScreen.Loadout ? ShellScreen.Hub : _loadoutReturn;
    }

    public LoadoutView Loadout()
    {
        if (Party is null) throw new InvalidOperationException("no retinue");
        if (string.IsNullOrEmpty(_loadoutMemberId) || Party.MemberById(_loadoutMemberId) is null)
            _loadoutMemberId = Party.Members[0].Id;
        var member = Party.MemberById(_loadoutMemberId)!;
        var snap = member.Snapshot;
        var view = new LoadoutView
        {
            MemberId = member.Id,
            MemberName = member.Name,
            Summary = LoadoutSummary(snap) + BaselineIssueSuffix(snap),
            ReturnLabel = _loadoutReturn == ShellScreen.Battle ? "Return to the grid" : _loadoutReturn == ShellScreen.Case ? "Return to the case" : "Return to the Safe House",
        };
        foreach (var row in Party.Members)
            view.Party.Add(new ShellPartyRow { Id = row.Id, Name = row.Name, Role = row.Snapshot.CareerRankTitle, Active = row.Active, Wounds = row.Snapshot.Wounds, MaxWounds = row.Snapshot.MaxWounds });
        foreach (var itemId in snap.Inventory.Concat(snap.Gear).Distinct())
        {
            if (WeaponById(itemId) is { } weapon)
            {
                view.Weapons.Add(new ShellOption
                {
                    Id = itemId,
                    Label = weapon.GetProperty("name").GetString() ?? itemId,
                    Detail = (snap.EquippedWeapon == itemId ? "Equipped. " : "") + WeaponDetail(weapon),
                    Enabled = snap.EquippedWeapon != itemId,
                });
            }
            else if (ArmourById(itemId) is { } armour)
            {
                view.Armour.Add(new ShellOption
                {
                    Id = itemId,
                    Label = armour.GetProperty("name").GetString() ?? itemId,
                    Detail = $"AP {armour.GetProperty("ap").GetInt32()} · {string.Join(", ", armour.GetProperty("locations").EnumerateArray().Select(v => v.GetString()))}",
                    Enabled = !snap.EquippedArmour.Contains(itemId),
                });
            }
            else
            {
                var gear = GearById(itemId);
                var uses = snap.ConsumableUses.GetValueOrDefault(itemId);
                view.Gear.Add(new ShellOption
                {
                    Id = itemId,
                    Label = gear?.GetProperty("name").GetString() ?? Pretty(itemId),
                    Detail = gear is { } spec && spec.TryGetProperty("description", out var desc) ? desc.GetString() ?? "" : "",
                });
                if (gear is { } consumable && consumable.TryGetProperty("consumable", out var flag) && flag.GetBoolean())
                    view.Consumables.Add(new ShellOption { Id = itemId, Label = $"Use {consumable.GetProperty("name").GetString()}", Detail = $"{Math.Max(uses, 1)} use(s) ready", Enabled = uses != 0 });
            }
        }
        return view;
    }

    public bool EquipWeapon(string memberId, string weaponId)
    {
        try
        {
            var snap = RequireMember(memberId).Snapshot;
            if (!snap.Inventory.Contains(weaponId) && !snap.Gear.Contains(weaponId)) { Fail("that weapon is not in inventory"); return false; }
            if (WeaponById(weaponId) is null) { Fail("unknown weapon"); return false; }
            snap.EquippedWeapon = weaponId;
            if (!snap.EquippedGear.Contains(weaponId)) snap.EquippedGear.Add(weaponId);
            LastMessage = $"Readied {WeaponById(weaponId)!.Value.GetProperty("name").GetString()}.";
            LastError = "";
            return true;
        }
        catch (Exception ex) { Fail(ex.Message); return false; }
    }

    public bool EquipArmourPiece(string memberId, string armourId)
    {
        try
        {
            var snap = RequireMember(memberId).Snapshot;
            var character = CharacterFromSnapshot(snap);
            var result = Equipment.EquipArmour(character, armourId, _gameData);
            if (!result.Ok) { Fail(result.Reason ?? "cannot equip that armour"); return false; }
            snap.EquippedArmour = [.. character.EquippedArmour];
            snap.ArmourByLocation = new Dictionary<string, int>(character.ArmourByLocation);
            snap.ArmourRating = character.ArmourRating;
            if (!snap.Inventory.Contains(armourId)) snap.Inventory.Add(armourId);
            LastMessage = $"Equipped {ArmourById(armourId)?.GetProperty("name").GetString() ?? armourId}.";
            LastError = "";
            return true;
        }
        catch (Exception ex) { Fail(ex.Message); return false; }
    }

    public bool UseConsumable(string memberId, string gearId)
    {
        try
        {
            var member = RequireMember(memberId);
            var snap = member.Snapshot;
            var character = CharacterFromSnapshot(snap);
            var result = Equipment.UseConsumableGear(new ShellRng(_rng), character, gearId, _gameData);
            if (!result.Ok) { Fail(result.Reason ?? "cannot use that item"); return false; }
            snap.Wounds = character.Wounds;
            snap.ConsumableUses = new Dictionary<string, int>(character.ConsumableUses);
            snap.Conditions = new Dictionary<string, int>(character.Conditions);
            if (Encounter is not null && _battleMemberIds.FirstOrDefault(kv => kv.Value == memberId).Key is { } unitId
                && Encounter.Combatants.TryGetValue(unitId, out var combatant))
                combatant.Wounds = snap.Wounds;
            LastMessage = $"{member.Name} uses {GearById(gearId)?.GetProperty("name").GetString() ?? gearId} and recovers {result.Healed} wound(s).";
            LastError = "";
            return true;
        }
        catch (Exception ex) { Fail(ex.Message); return false; }
    }

    public bool ResolveReaction(string choice)
    {
        try
        {
            var encounter = Encounter ?? throw new InvalidOperationException("no encounter");
            if (encounter.PendingReaction is null) { Fail("no reaction is waiting"); return false; }
            TacticalLoop.ResolvePendingReaction(encounter, choice, _turnOrder);
            LastError = "";
            LastMessage = choice == "take_hit" ? "You take the hit." : Pretty(choice);
            StepAiUntilPlayer();
            return FinishBattleIfOver() || true;
        }
        catch (Exception ex) { Fail(ex.Message); return false; }
    }

    void AutoResolveReaction()
    {
        var encounter = Encounter;
        if (encounter?.PendingReaction is null) return;
        var kind = Convert.ToString(encounter.PendingReaction.GetValueOrDefault("kind"));
        if (kind is null && encounter.PendingReaction.GetValueOrDefault("kind") is System.Text.Json.JsonElement el)
            kind = el.GetString();
        ResolveReaction(kind == "melee" ? "parry" : "dodge");
    }

    string ActionBudgetText(LoopCombatant? current)
    {
        if (current is null) return "";
        var halves = current.HalfActionsLeft;
        var full = halves >= 2 ? "or 1 Full" : "no Full Action left";
        var reaction = current.ReactionAvailable ? "Ready" : "Spent";
        return $"Actions left: {halves} Half ({full}) | Reaction: {reaction}";
    }

    List<ShellBattleAction> BattleActions(BattleView view, LoopCombatant? current)
    {
        var halves = current?.HalfActionsLeft ?? 0;
        var player = view.PlayerTurn && !view.PendingReaction && view.Status == "active";
        ShellBattleAction Make(string id, string label, string cost, int need, string blocked)
        {
            var emptyClip = id == "attack" && current is { WeaponSpent: true, WeaponRange: > 1 };
            var enabled = player && halves >= need && !emptyClip;
            return new ShellBattleAction
            {
                Id = id,
                Label = $"{label} [{cost}]",
                Cost = cost,
                Enabled = enabled,
                Reason = enabled ? "" : (!player ? "not your turn" : emptyClip ? blocked : halves < need ? blocked : ""),
            };
        }
        return
        [
            Make("attack", current is { WeaponSpent: true, WeaponRange: > 1 } ? "Attack (reload first)" : "Attack", "Half", 1, current is { WeaponSpent: true, WeaponRange: > 1 } ? "clip empty — Reload first" : "needs 1 Half Action"),
            Make("aim", "Aim", "Half", 1, "needs 1 Half Action"),
            Make("half_move", "Half Move", "Half", 1, "needs 1 Half Action"),
            Make("full_move", "Full Move", "Full", 2, "needs 1 Full Action"),
            Make("reload", "Reload", current is not null && TacticalLoop.ReloadCost(current) == 1 ? "Half" : "Full", current is not null ? TacticalLoop.ReloadCost(current) : 2, current is not null && TacticalLoop.ReloadCost(current) == 1 ? "needs 1 Half Action" : "needs 1 Full Action"),
            Make("stance", "Stance", "Full", 2, "needs 1 Full Action"),
            Make("disengage", "Disengage", "Half", 1, "needs 1 Half Action"),
            Make("end_turn", "End Turn", "Free", 0, ""),
        ];
    }

    static string PendingKind(TacticalEncounterState encounter)
    {
        if (encounter.PendingReaction is null) return "";
        var value = encounter.PendingReaction.GetValueOrDefault("kind");
        if (value is JsonElement el) return el.GetString() ?? "";
        return Convert.ToString(value) ?? "";
    }

    string ReactionPromptText(TacticalEncounterState encounter)
    {
        if (encounter.PendingReaction is null) return "";
        var attacker = Convert.ToString(encounter.PendingReaction.GetValueOrDefault("attacker_id"));
        var defender = Convert.ToString(encounter.PendingReaction.GetValueOrDefault("defender_id"));
        if (encounter.PendingReaction.GetValueOrDefault("attacker_id") is JsonElement a) attacker = a.GetString();
        if (encounter.PendingReaction.GetValueOrDefault("defender_id") is JsonElement d) defender = d.GetString();
        var callsigns = Callsigns(encounter);
        var atk = attacker is not null && encounter.Combatants.TryGetValue(attacker, out var ac) ? $"{callsigns.GetValueOrDefault(attacker, attacker)} ({UnitName(ac)})" : "A hostile";
        var def = defender is not null && encounter.Combatants.TryGetValue(defender, out var dc) ? $"{callsigns.GetValueOrDefault(defender, defender)} ({UnitName(dc)})" : "you";
        return $"{atk} hits {def}. Choose a Reaction.";
    }

    string CurrentLoadoutSummary(LoopCombatant? current, LoopCombatant? ammoSource = null)
    {
        string summary;
        if (current is null || !_battleMemberIds.TryGetValue(current.Id, out var memberId))
            summary = LeadLoadoutSummary();
        else
        {
            var member = Party?.MemberById(memberId);
            summary = member is null ? LeadLoadoutSummary() : LoadoutSummary(member.Snapshot);
        }
        var unit = ammoSource ?? current;
        if (unit is not null && unit.WeaponRange > 1 && unit.WeaponClip > 0)
            summary += $"  ·  Ammo: {unit.Ammo}/{unit.WeaponClip}";
        return summary;
    }

    string LeadLoadoutSummary()
    {
        var lead = Party?.Members.FirstOrDefault(m => m.Active) ?? Party?.Members.FirstOrDefault();
        return lead is null ? "" : LoadoutSummary(lead.Snapshot);
    }

    string LoadoutSummary(MemberSnapshot snap)
    {
        var weapon = FindWeapon(snap);
        var weaponText = weapon is { } armed
            ? $"{armed.GetProperty("name").GetString()} · {armed.GetProperty("damage").GetString()} · pen {armed.GetProperty("penetration").GetInt32()} · range {armed.GetProperty("range_band").GetString()} · {string.Join(", ", armed.GetProperty("traits").EnumerateArray().Select(v => v.GetString()))}"
            : "Unarmed · 1d5 · melee";
        var armour = snap.EquippedArmour.Count == 0 ? "no armour" : string.Join(", ", snap.EquippedArmour.Select(id => ArmourById(id)?.GetProperty("name").GetString() ?? id));
        var ap = snap.ArmourByLocation.GetValueOrDefault("body", snap.ArmourRating);
        var kit = snap.Inventory.Contains("field_apothecary_kit") || snap.Gear.Contains("field_apothecary_kit")
            ? $"Field Apothecary Kit ({snap.ConsumableUses.GetValueOrDefault("field_apothecary_kit", 3)} uses)"
            : "no med-pack";
        return $"Weapon: {weaponText}  ·  Armour: {armour} (Body AP {ap})  ·  {kit}";
    }

    static string BaselineIssueSuffix(MemberSnapshot snap)
    {
        var names = new List<string>();
        foreach (var id in new[] { "case_ledger", "far_glass" })
        {
            if (snap.Inventory.Contains(id) || snap.Gear.Contains(id))
                names.Add(id == "case_ledger" ? "Case Ledger" : "Far-Glass");
        }
        return names.Count == 0 ? "" : "  ·  Baseline Lanternate issue: " + string.Join(", ", names);
    }

    void EnsureFieldIssue(MemberSnapshot snap)
    {
        if (FindWeapon(snap) is not null && snap.EquippedArmour.Count > 0) return;
        foreach (var item in new[] { "enforcer_rifle", "combat_stick", "padded_hab_vest", "field_apothecary_kit" })
        {
            if (!snap.Inventory.Contains(item)) snap.Inventory.Add(item);
            if (!snap.Gear.Contains(item)) snap.Gear.Add(item);
        }
        if (string.IsNullOrEmpty(snap.EquippedWeapon)) snap.EquippedWeapon = "enforcer_rifle";
        if (snap.EquippedArmour.Count == 0) snap.EquippedArmour.Add("padded_hab_vest");
        if (snap.ArmourRating <= 0) snap.ArmourRating = 2;
        if (!snap.ArmourByLocation.ContainsKey("body")) snap.ArmourByLocation["body"] = 2;
        if (!snap.ConsumableUses.ContainsKey("field_apothecary_kit")) snap.ConsumableUses["field_apothecary_kit"] = 3;
    }

    PartyMember RequireMember(string memberId) =>
        Party?.MemberById(memberId) ?? throw new InvalidOperationException("unknown member");

    Character CharacterFromSnapshot(MemberSnapshot snap) => new()
    {
        Name = snap.Name,
        HomeworldId = snap.HomeworldId,
        CareerId = snap.CareerId,
        Characteristics = new Dictionary<string, int>(snap.Characteristics),
        Skills = new Dictionary<string, int>(snap.Skills),
        Wounds = snap.Wounds,
        MaxWounds = snap.MaxWounds,
        Inventory = [.. snap.Inventory],
        EquippedArmour = [.. snap.EquippedArmour],
        EquippedGear = [.. snap.EquippedGear],
        ConsumableUses = new Dictionary<string, int>(snap.ConsumableUses),
        Conditions = new Dictionary<string, int>(snap.Conditions),
        ArmourRating = snap.ArmourRating,
        ArmourByLocation = new Dictionary<string, int>(snap.ArmourByLocation),
    };

    static string WeaponDetail(JsonElement weapon)
    {
        var traits = weapon.TryGetProperty("traits", out var traitEl)
            ? string.Join(", ", traitEl.EnumerateArray().Select(v => v.GetString()))
            : "";
        var range = weapon.GetProperty("range_band").GetString() ?? "";
        var modes = range == "melee"
            ? "melee"
            : weapon.TryGetProperty("rof", out var rof) && rof.ValueKind == JsonValueKind.Object
                ? $"single {rof.GetProperty("single").GetInt32()} / semi {rof.GetProperty("semi").GetInt32()} / full {rof.GetProperty("full").GetInt32()}"
                : "";
        var traitText = string.IsNullOrWhiteSpace(traits) ? "" : traits;
        return string.Join(" · ", new[] { weapon.GetProperty("damage").GetString(), $"pen {weapon.GetProperty("penetration").GetInt32()}", $"range {range}", traitText, modes }.Where(part => !string.IsNullOrWhiteSpace(part)));
    }

    JsonElement? WeaponById(string id)
    {
        foreach (var weapon in _gameData["weapons"].GetProperty("weapons").EnumerateArray())
            if (weapon.GetProperty("id").GetString() == id) return weapon;
        return null;
    }

    JsonElement? ArmourById(string id)
    {
        foreach (var armour in _gameData["armour"].GetProperty("armour").EnumerateArray())
            if (armour.GetProperty("id").GetString() == id) return armour;
        return null;
    }

    JsonElement? GearById(string id)
    {
        foreach (var gear in _gameData["gear"].GetProperty("gear").EnumerateArray())
            if (gear.GetProperty("id").GetString() == id) return gear;
        return null;
    }

    string WeaponNameFor(TacticalEncounterState encounter, string? unitId)
    {
        if (unitId is null || !encounter.Combatants.TryGetValue(unitId, out var combatant)) return "a weapon";
        if (_battleMemberIds.TryGetValue(unitId, out var memberId) && Party?.MemberById(memberId) is { } member)
        {
            var weapon = FindWeapon(member.Snapshot);
            if (weapon is { } armed) return armed.GetProperty("name").GetString() ?? "a weapon";
        }
        if (!string.IsNullOrEmpty(combatant.TemplateId))
        {
            try { return Bestiary.GetAdversary(combatant.TemplateId, _bestiary).Weapons.FirstOrDefault()?.Name ?? "a weapon"; }
            catch { return "a weapon"; }
        }
        return combatant.WeaponRange <= 1 ? "a blade" : "a firearm";
    }

    static int LogInt(Dictionary<string, object?> entry, string key)
    {
        var value = entry.GetValueOrDefault(key);
        if (value is JsonElement el) return el.ValueKind == JsonValueKind.Number ? el.GetInt32() : 0;
        try { return Convert.ToInt32(value ?? 0); } catch { return 0; }
    }

    static bool LogBool(Dictionary<string, object?> entry, string key)
    {
        var value = entry.GetValueOrDefault(key);
        if (value is JsonElement el) return el.ValueKind == JsonValueKind.True;
        return value is true;
    }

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

    static int CombatClip(JsonElement weapon) => weapon.TryGetProperty("clip", out var clip) && clip.ValueKind == JsonValueKind.Number ? clip.GetInt32() : 0;

    static int CombatReloadActions(JsonElement weapon) => weapon.TryGetProperty("reload_actions", out var reload) && reload.ValueKind == JsonValueKind.Number
        ? Math.Max(1, reload.GetInt32()) : 2;

    static string AttackWhy(Dictionary<string, object?> entry, bool hit)
    {
        var bits = new List<string>();
        var range = Convert.ToString(entry.GetValueOrDefault("range_band"));
        if (!string.IsNullOrEmpty(range) && range is not "standard")
            bits.Add(range.Replace('_', ' ') + " range");
        if (LogInt(entry, "cover_ap") > 0) bits.Add("cover");
        if (LogInt(entry, "aim_bonus") > 0) bits.Add("Aim bonus");
        if (LogBool(entry, "dodged")) bits.Add("dodged");
        if (LogBool(entry, "parried")) bits.Add("parried");
        if (bits.Count == 0) return hit ? "" : " — the shot went wide";
        return " (" + string.Join(", ", bits) + ")";
    }

    static string OmenCharLabel(string id) => id switch
    {
        "ws" => "Weapon Skill",
        "bs" => "Ballistic Skill",
        "str" => "Strength",
        "tgh" => "Toughness",
        "agil" => "Agility",
        "int" => "Intelligence",
        "per" => "Perception",
        "wp" => "Willpower",
        "fel" => "Fellowship",
        _ => id,
    };

    static string CharLabel(string id) => id switch
    {
        "ws" => "Weapon Skill (WS)",
        "bs" => "Ballistic Skill (BS)",
        "str" => "Strength (STR)",
        "tgh" => "Toughness (TGH)",
        "agil" => "Agility (AGIL)",
        "int" => "Intelligence (INT)",
        "per" => "Perception (PER)",
        "wp" => "Willpower (WP)",
        "fel" => "Fellowship (FEL)",
        _ => id.ToUpperInvariant(),
    };

    string TalentLabel(string id)
    {
        foreach (var talent in _gameData["talents"].GetProperty("talents").EnumerateArray())
            if (talent.GetProperty("id").GetString() == id)
                return talent.GetProperty("name").GetString() ?? Pretty(id);
        return Pretty(id);
    }

    string TalentHelp(string id)
    {
        foreach (var talent in _gameData["talents"].GetProperty("talents").EnumerateArray())
            if (talent.GetProperty("id").GetString() == id)
                return talent.TryGetProperty("description", out var desc) ? desc.GetString() ?? "" : "";
        return "";
    }

    string SkillHelp(string id)
    {
        foreach (var skill in _gameData["skills"].GetProperty("skills").EnumerateArray())
            if (skill.GetProperty("id").GetString() == id)
                return skill.TryGetProperty("description", out var desc) ? desc.GetString() ?? "" : "";
        return "";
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

    int StartingAmmo(PartyMember? member, JsonElement? weapon)
    {
        var clip = weapon is { } armed ? CombatClip(armed) : 0;
        if (member is null || clip <= 0) return clip;
        if (_clipAmmo.TryGetValue(member.Id, out var remaining))
            return Math.Clamp(remaining, 0, clip);
        return clip;
    }

    void RestoreRng(Dictionary<string, object?>? shellBlob)
    {
        if (shellBlob is null) return;
        if (shellBlob.ContainsKey("seed"))
            Seed = SaveLoad.Int(shellBlob, "seed", Seed);
        if (shellBlob.ContainsKey("rng_state"))
        {
            _rng = new ShellLcg(SaveLoad.UInt(shellBlob, "rng_state"));
        }
        else
        {
            var legacy = new CountingRandom(Seed);
            var calls = SaveLoad.Int(shellBlob, "rng_calls", 0);
            if (calls < 0 || calls > SaveLoad.MaxRngCalls)
                throw new InvalidOperationException($"rng_calls must be 0..{SaveLoad.MaxRngCalls}");
            legacy.Skip(calls);
            _rng = legacy;
        }
        _battleSerial = SaveLoad.Int(shellBlob, "battle_serial", 0);
    }

    void RestoreClipAmmo(Dictionary<string, object?>? shellBlob)
    {
        _clipAmmo.Clear();
        if (shellBlob?.GetValueOrDefault("clip_ammo") is Dictionary<string, object?> saved)
        {
            foreach (var pair in saved)
                _clipAmmo[pair.Key] = Convert.ToInt32(pair.Value ?? 0);
        }
    }

    void RestoreIntroduced(Dictionary<string, object?>? shellBlob)
    {
        if (shellBlob?.GetValueOrDefault("introduced_members") is List<object?> introduced)
        {
            _introducedMembers.Clear();
            foreach (var item in introduced)
                if (Convert.ToString(item) is { Length: > 0 } memberId)
                    _introducedMembers.Add(memberId);
        }
        else if (Party is not null && _introducedMembers.Count == 0)
        {
            foreach (var member in Party.Members)
                _introducedMembers.Add(member.Id);
        }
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
        var influence = debrief.InfluenceReward + record.InfluenceDelta;
        var factionLine = factionBits.Count == 0 ? "Faction standing holds." : "Faction standing: " + string.Join(", ", factionBits) + ".";
        var partyCount = Math.Max(1, state.Hub.ListMembers().Count);
        var xpEach = debrief.XpReward;
        var xpTotal = xpEach * partyCount;
        return string.Join("\n", new[]
        {
            debrief.Summary,
            $"Influence {(influence >= 0 ? "+" : "")}{influence} from this case's close and any commendations earned along the way.",
            $"Subtlety settles at {record.Subtlety} because the case carried that cover into the ending.",
            $"Heat {(heatDelta >= 0 ? "+" : "")}{heatDelta} from how loudly the ending landed on the harbour.",
            $"Hollow-Taint {(record.CorruptionDelta >= 0 ? "+" : "")}{record.CorruptionDelta} and Mental Fracture {(record.InsanityDelta >= 0 ? "+" : "")}{record.InsanityDelta} from what the case asked of the retinue.",
            $"XP +{xpEach} to each acolyte. Retinue XP +{xpTotal}.",
            factionLine,
            "Continue to the Safe House to apply these changes.",
        });
    }

    static string DialogueGreeting(string npc) => npc switch
    {
        "Magister Ivelle" => "Ivelle does not rise. The warrant stays under her hand. \"Ask what you need. The harbour will not wait on courtesy.\"",
        _ => $"{npc} looks up from the work at hand. \"What do you need to know?\"",
    };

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

    static int SubtletyDeltaForChoice(JsonElement caseDef, CaseStepLogEntry last)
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
                    && blob.TryGetProperty("subtlety_delta", out var skillDelta))
                    return skillDelta.GetInt32();
                return 0;
            }
            if (choice.TryGetProperty("effects", out blob) && blob.ValueKind == JsonValueKind.Object
                && blob.TryGetProperty("subtlety_delta", out var delta))
                return delta.GetInt32();
            if (choice.TryGetProperty("subtlety_delta", out var top))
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

    sealed class CharGenDraft
    {
        public int Step { get; set; }
        public string Name { get; set; } = "";
        public string? HomeworldId { get; set; }
        public string? BackgroundId { get; set; }
        public string? CareerId { get; set; }
        public string StatMode { get; set; } = "rolled";
        public string? SkillChoice { get; set; }
        public string? TalentChoice { get; set; }
        public Dictionary<string, int> Characteristics { get; set; } = [];
        public Dictionary<string, int> PointBuy { get; set; } = [];
        public int? WoundsRoll { get; set; }
        public int? SparksRoll { get; set; }
        public int? OmenRoll { get; set; }
        public string? LoadoutId { get; set; }
    }
}

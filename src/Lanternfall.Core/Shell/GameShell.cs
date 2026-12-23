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
        "Skill and Talent", "Omen", "Retinue",
    ];
    static readonly string[] CompanionNames = ["Acolyte Bren", "Acolyte Sera", "Acolyte Holt"];

    readonly string _dataDir;
    readonly CharGenCatalog _chargenCatalog;
    readonly DowntimeCatalog _downtime;
    readonly CampaignCatalog _campaign;
    readonly BestiaryCatalog _bestiary;
    readonly TurnOrderCatalog _turnOrder;
    readonly JsonElement _maps;
    readonly JsonElement _weapons;
    readonly GameData _gameData;
    readonly Random _rng;

    public ShellScreen Screen { get; private set; } = ShellScreen.Title;
    public string LastError { get; private set; } = "";
    public string LastMessage { get; private set; } = "";
    public int Seed { get; }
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
    readonly List<string> _shellLog = [];
    readonly Dictionary<string, string> _battleMemberIds = new(StringComparer.Ordinal);

    public GameShell(string? dataDir = null, int seed = 42, string? saveDirectory = null)
    {
        _dataDir = dataDir ?? CaseEngine.DefaultDataDir();
        Seed = seed;
        _rng = new Random(seed);
        SaveDirectory = saveDirectory ?? Path.Combine(Path.GetTempPath(), "lanternfall-saves");
        _chargenCatalog = CharGen.LoadChargenData(Path.Combine(_dataDir, "chargen.json"));
        _downtime = Downtime.LoadDowntime(Path.Combine(_dataDir, "downtime.json"));
        _bestiary = Bestiary.LoadBestiary(Path.Combine(_dataDir, "bestiary.json"));
        _campaign = Campaign.LoadCampaign(Path.Combine(_dataDir, "campaigns", "emberreach_arc.json"), _dataDir, _bestiary);
        _turnOrder = TacticalLoop.LoadTurnOrder(Path.Combine(_dataDir, "turn_order.json"));
        _maps = TacticalGrid.LoadTacticalMaps(Path.Combine(_dataDir, "tactical_maps.json"));
        using (var weaponsDoc = JsonDocument.Parse(File.ReadAllText(Path.Combine(_dataDir, "weapons.json"))))
            _weapons = weaponsDoc.RootElement.Clone();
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
                Role = r.Member.CareerRankTitle,
                Wounds = r.Member.Wounds,
                MaxWounds = r.Member.MaxWounds,
                Corruption = r.Member.Corruption,
                Insanity = r.Member.Insanity,
            }).ToList(),
        };
        if (_draft.BackgroundId is not null)
        {
            var background = ById(_chargenCatalog.Root.GetProperty("backgrounds"), _draft.BackgroundId);
            view.Skills = StrList(background, "skill_options").Select(id => new ShellOption { Id = id, Label = Pretty(id) }).ToList();
            view.Talents = StrList(background, "talent_options").Select(id => new ShellOption { Id = id, Label = Pretty(id) }).ToList();
        }
        if (_draft.OmenRoll is int omen)
            view.OmenName = CharGen.LookupOmen(omen, _chargenCatalog).GetProperty("name").GetString() ?? "";
        view.CanAdvance = CanAdvanceCharGen();
        view.CanFinish = _recruits.Count > 0;
        view.Summary = BuildCharGenSummary();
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
        };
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
        foreach (var member in hub.Members)
        {
            var snapshot = SnapshotOf(member);
            var id = SaveLoad.Str(member, "id");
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
            });
        }
        foreach (var upgrade in _downtime.Root.GetProperty("upgrades").EnumerateArray())
        {
            var id = upgrade.GetProperty("id").GetString()!;
            view.Upgrades.Add(new ShellOption
            {
                Id = id,
                Label = upgrade.GetProperty("name").GetString() ?? id,
                Detail = $"Influence {upgrade.GetProperty("influence_cost").GetInt32()} · min {upgrade.GetProperty("min_tier").GetString()}",
                Enabled = !hub.Upgrades.Contains(id),
            });
        }
        foreach (var action in _downtime.Root.GetProperty("actions").EnumerateArray())
        {
            view.Actions.Add(new ShellOption
            {
                Id = action.GetProperty("id").GetString()!,
                Label = action.GetProperty("name").GetString() ?? action.GetProperty("id").GetString()!,
                Detail = action.TryGetProperty("description", out var desc) ? desc.GetString() ?? "" : "",
            });
        }
        return view;
    }

    public CaseView Case()
    {
        var state = RequireCampaign();
        if (state.CaseState is null || state.CurrentCaseId is null)
            throw new InvalidOperationException("no active case");
        var caseDef = _campaign.Cases[state.CurrentCaseId];
        var scene = caseDef.GetProperty("scenes").GetProperty(state.CaseState.CurrentSceneId);
        var view = new CaseView
        {
            CaseId = state.CurrentCaseId,
            CaseTitle = caseDef.GetProperty("title").GetString() ?? state.CurrentCaseId,
            SceneId = state.CaseState.CurrentSceneId,
            SceneTitle = scene.GetProperty("title").GetString() ?? state.CaseState.CurrentSceneId,
            Prose = scene.GetProperty("text").GetString() ?? "",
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
        };
        if (state.CaseState.Debrief is { } debrief)
            view.EndingTitle = debrief.Summary;
        foreach (var choice in CaseEngine.GetAvailableChoices(caseDef, state.CaseState))
        {
            var entry = new ShellCaseChoice
            {
                Id = choice.GetProperty("id").GetString()!,
                Label = choice.GetProperty("label").GetString() ?? choice.GetProperty("id").GetString()!,
            };
            if (choice.TryGetProperty("skill_check", out var skill) && skill.ValueKind == JsonValueKind.Object)
            {
                entry.NeedsTest = true;
                var skillId = skill.TryGetProperty("skill", out var skillEl) ? skillEl.GetString() ?? "" : "";
                var characteristic = skill.TryGetProperty("characteristic", out var charEl) ? charEl.GetString() ?? "" : "";
                entry.Requirement = SkillLabel(skillId, characteristic);
            }
            view.Choices.Add(entry);
        }
        return view;
    }

    public BattleView Battle()
    {
        var encounter = Encounter ?? throw new InvalidOperationException("no active encounter");
        var map = TacticalGrid.GetMap(encounter.MapId, _maps);
        var current = TacticalLoop.CurrentCombatant(encounter);
        var view = new BattleView
        {
            MapId = encounter.MapId,
            MapName = map.GetProperty("name").GetString() ?? encounter.MapId,
            Width = encounter.Board.Width,
            Height = encounter.Board.Height,
            Status = encounter.Status,
            Round = encounter.RoundNumber,
            CurrentUnitId = current?.Id ?? "",
            PlayerTurn = current is not null && TacticalLoop.IsPlayerFaction(current.Faction, _turnOrder) && encounter.Status == "active",
            HalfActionsLeft = current?.HalfActionsLeft ?? 0,
            PendingAction = _pendingBattleAction,
            CombatLog = encounter.CombatLog.Select(FormatLog).Concat(_shellLog).TakeLast(40).ToList(),
        };
        HashSet<(int X, int Y)> reachable = [];
        if (current is not null && view.PlayerTurn && _pendingBattleAction is "half_move" or "full_move" or "disengage")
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
                var tile = new ShellTile
                {
                    X = x,
                    Y = y,
                    Terrain = terrain,
                    UnitId = unit?.Id,
                    UnitLabel = combatant is null ? null : ShortLabel(combatant),
                    Faction = combatant?.Faction,
                    Wounds = combatant?.Wounds ?? 0,
                    MaxWounds = combatant?.WoundsMax ?? 0,
                    Cover = terrain is "low_cover" or "high_cover",
                    Reachable = reachable.Contains((x, y)),
                    Selected = _selectedX == x && _selectedY == y,
                };
                if (current is not null && unit is not null && unit.Id != current.Id)
                    tile.HasLos = TacticalGrid.HasLineOfSight(encounter.Board, encounter.Board.GetUnit(current.Id).X, encounter.Board.GetUnit(current.Id).Y, x, y, _maps);
                view.Tiles.Add(tile);
            }
        }
        foreach (var id in encounter.InitiativeOrder)
        {
            var combatant = encounter.Combatants[id];
            view.Initiative.Add(new ShellInitiativeRow
            {
                UnitId = id,
                Label = ShortLabel(combatant),
                Faction = combatant.Faction,
                Initiative = combatant.Initiative,
                Current = current?.Id == id,
                Alive = combatant.Alive && combatant.Wounds > 0,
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
            if (_draft.Step == 6)
            {
                CommitRecruit();
                _draft.Step = 7;
                return true;
            }
            _draft.Step = Math.Min(7, _draft.Step + 1);
            LastError = "";
            return true;
        }
        catch (Exception ex) { Fail(ex.Message); return false; }
    }

    public void BackCharGen()
    {
        if (_draft.Step == 7 && _recruits.Count > 0)
        {
            _recruits.RemoveAt(_recruits.Count - 1);
            _draft.Step = 0;
            return;
        }
        if (_draft.Step == 0 && _recruits.Count > 0)
        {
            _draft.Step = 7;
            return;
        }
        _draft.Step = Math.Max(0, _draft.Step - 1);
    }

    public void AddCompanion()
    {
        if (_recruits.Count == 0) { Fail("create the lead acolyte first"); return; }
        if (_recruits.Count >= 4) { Fail("the retinue is full"); return; }
        var name = CompanionNames[Math.Min(_recruits.Count - 1, CompanionNames.Length - 1)];
        var built = CharGen.GenerateRandomAcolyte(_chargenCatalog, name, Seed + 17 * (_recruits.Count + 1));
        _recruits.Add(built);
        LastMessage = $"{built.Member.Name} joins the cell.";
        LastError = "";
    }

    public bool FinishCharGen()
    {
        try
        {
            if (_recruits.Count == 0) CommitRecruit();
            if (_recruits.Count == 1) AddCompanion();
            Party = BuildParty(_recruits);
            var seals = _recruits.Sum(r => Convert.ToInt32(r.Summary.GetValueOrDefault("starting_seals") ?? 0));
            Party.Seals = seals;
            var hub = Downtime.CreateHub(Party, new Dictionary<string, object?> { ["subtlety"] = 50, ["heat"] = 0 },
                "emberreach_arc", Seed, 40, _downtime);
            CampaignState = Campaign.StartCampaign(_campaign, hub, 50, seals, Seed, 40, Party, "emberreach_arc", _dataDir);
            SyncPartySeals();
            Screen = ShellScreen.Case;
            LastMessage = "The Emberreach Arc opens on Pier Nine.";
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
            StartBattle("pier_nine_warehouse", ["gutter_knife_pack", "ash_broker_runner"], "title");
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
            var choice = CaseEngine.GetAvailableChoices(caseDef, state.CaseState)
                .FirstOrDefault(c => c.GetProperty("id").GetString() == choiceId);
            if (choice.ValueKind != JsonValueKind.Object) { Fail("choice is not available"); return false; }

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
            var result = Campaign.ApplyCampaignChoice(_campaign, state, choiceId, roll, target, assistants);
            SyncPartySeals();
            LastMessage = FormatCaseOutcome(caseDef, state, cluesBefore, result);
            if (result.GetValueOrDefault("settled") is Dictionary<string, object?>)
            {
                Screen = state.Phase == "epilogue" || state.Completed ? ShellScreen.Epilogue : ShellScreen.Hub;
                LastError = "";
                return true;
            }
            if (state.CaseState.PendingEncounter is { } pending)
            {
                StartBattle(MapForCase(state.CurrentCaseId), pending.AdversaryIds, "case");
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
        var state = CampaignState;
        if (state is null) { GoTitle(); return; }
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
            foreach (var member in hub.Members)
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
            if (state.Phase != "downtime") { Fail("the cell is not in downtime"); return false; }
            foreach (var member in state.Hub.Members)
            {
                var snapshot = SnapshotOf(member);
                var id = SaveLoad.Str(member, "id");
                if (snapshot.Dead || !SaveLoad.Bool(member, "active", true)) continue;
                if (!state.Hub.Assignments.ContainsKey(id))
                    Campaign.AssignCampaignDowntime(state, id, "recuperate");
            }
            var result = Campaign.ResolveCampaignDowntime(_campaign, state);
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
        Screen = ShellScreen.Hub;
    }

    public bool SaveGame(string slotName = "emberreach")
    {
        try
        {
            if (Party is null) { Fail("nothing to save"); return false; }
            WriteBattleWounds();
            SyncPartySeals();
            if (CampaignState is not null)
                Downtime.ApplyHubToParty(CampaignState.Hub, Party);
            var investigation = CampaignState is null
                ? SaveLoad.DefaultInvestigationState()
                : Downtime.InvestigationPatch(CampaignState.Hub);
            var log = new List<object?>();
            if (CampaignState is not null)
                log.Add(SaveLoad.ParseObject(Campaign.ExportCampaignProgressJson(CampaignState)));
            log.Add(new Dictionary<string, object?>
            {
                ["shell_screen"] = Screen.ToString(),
                ["seed"] = Seed,
                ["battle_return"] = _battleReturn,
                ["skirmish_only"] = _skirmishOnly,
                ["encounter_json"] = Encounter is null ? null : TacticalLoop.SerializeEncounter(Encounter),
            });
            var envelope = SaveLoad.SerializeSave(
                CampaignState?.CampaignId ?? "skirmish",
                slotName,
                DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ"),
                party: Party,
                investigationState: investigation,
                worldFlags: CampaignState?.CampaignFlags,
                encounterLog: log);
            var saved = SaveLoad.SaveSlot(SaveDirectory, slotName, envelope);
            if (saved.GetValueOrDefault("ok") is not true)
            { Fail(Convert.ToString(saved.GetValueOrDefault("error")) ?? "save failed"); return false; }
            LastMessage = $"Saved slot {slotName}.";
            LastError = "";
            return true;
        }
        catch (Exception ex) { Fail(ex.Message); return false; }
    }

    public bool LoadGame(string slotName = "emberreach")
    {
        try
        {
            var loaded = SaveLoad.LoadSlot(SaveDirectory, slotName);
            if (loaded.GetValueOrDefault("ok") is not true)
            { Fail(Convert.ToString(loaded.GetValueOrDefault("error")) ?? "load failed"); return false; }
            Party = (CellParty)loaded["party"]!;
            var payload = (Dictionary<string, object?>)loaded["payload"]!;
            var log = payload["encounter_log"] as List<object?> ?? [];
            var progress = log.OfType<Dictionary<string, object?>>().FirstOrDefault(entry => entry.ContainsKey("campaign_id"));
            var shellBlob = log.OfType<Dictionary<string, object?>>().FirstOrDefault(entry => entry.ContainsKey("shell_screen"));
            Encounter = null;
            _battleMemberIds.Clear();
            if (progress is not null)
            {
                var json = SaveLoad.CanonicalJson(progress);
                CampaignState = Campaign.ImportCampaignProgressJson(json, _dataDir);
                SyncPartySeals();
                RestoreLoadedScreen(shellBlob);
            }
            else
            {
                CampaignState = null;
                RestoreLoadedScreen(shellBlob);
                if (Screen is ShellScreen.Title or ShellScreen.Load)
                    Screen = Encounter is null ? ShellScreen.Title : ShellScreen.Battle;
            }
            LastMessage = $"Loaded slot {slotName}.";
            LastError = "";
            return true;
        }
        catch (Exception ex) { Fail(ex.Message); return false; }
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

    public bool HalfMove(int x, int y) => ExecuteBattle("half_move", x, y, null);
    public bool FullMove(int x, int y) => ExecuteBattle("full_move", x, y, null);
    public bool Disengage(int x, int y) => ExecuteBattle("disengage", x, y, null);
    public bool Aim() => ExecuteBattle("aim_half", null, null, null);
    public bool Attack(string? targetId = null) => ExecuteBattle("standard_attack", null, null, targetId ?? _selectedTargetId ?? NearestEnemyId());
    public bool Reload() => ExecuteBattle("reload", null, null, null);
    public bool DefensiveStance() => ExecuteBattle("defensive_stance", null, null, null);
    public bool EndTurn() => ExecuteBattle("end_turn", null, null, null);
    public string? SelectedTargetId => _selectedTargetId;

    public bool StepAi()
    {
        try
        {
            var encounter = Encounter ?? throw new InvalidOperationException("no encounter");
            if (encounter.Status != "active") return FinishBattleIfOver();
            var current = TacticalLoop.CurrentCombatant(encounter);
            if (current is null) return FinishBattleIfOver();
            if (TacticalLoop.IsPlayerFaction(current.Faction, _turnOrder)) return true;
            TacticalLoop.RunAiTurn(encounter, _turnOrder, _maps);
            return FinishBattleIfOver() || StepAiUntilPlayer();
        }
        catch (Exception ex) { Fail(ex.Message); return false; }
    }

    public bool StepAiUntilPlayer()
    {
        var guard = 0;
        while (Encounter is { Status: "active" } encounter && guard++ < 32)
        {
            var current = TacticalLoop.CurrentCombatant(encounter);
            if (current is null) break;
            if (TacticalLoop.IsPlayerFaction(current.Faction, _turnOrder)) return true;
            TacticalLoop.RunAiTurn(encounter, _turnOrder, _maps);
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
            var battle = Battle();
            if (!battle.PlayerTurn) continue;
            var enemy = NearestEnemyId();
            if (enemy is not null)
            {
                var encounter = Encounter!;
                var actor = TacticalLoop.CurrentCombatant(encounter)!;
                var actorUnit = encounter.Board.GetUnit(actor.Id);
                var enemyUnit = encounter.Board.GetUnit(enemy);
                var dist = TacticalGrid.ChebyshevDistance(actorUnit.X, actorUnit.Y, enemyUnit.X, enemyUnit.Y);
                if (dist <= Math.Max(1, actor.WeaponRange) && actor.HalfActionsLeft >= 1)
                {
                    if (actor.WeaponSpent && actor.WeaponRange > 1)
                        Reload();
                    else
                        Attack(enemy);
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
        StartBattle("pier_nine_warehouse", ["gutter_knife_pack", "ash_broker_runner"], "hub");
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
            var state = RequireCampaign();
            if (state.CaseState?.PendingEncounter is not { } encounter)
            { Fail("no encounter is pending"); return false; }
            StartBattle(MapForCase(state.CurrentCaseId), encounter.AdversaryIds, "case");
            LastError = "";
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
            TacticalLoop.ExecuteAction(encounter, actionId, _turnOrder, _maps, x, y, targetId);
            _pendingBattleAction = "";
            LastError = "";
            LastMessage = Pretty(actionId);
            if (actionId == "end_turn") StepAiUntilPlayer();
            return FinishBattleIfOver() || true;
        }
        catch (Exception ex) { Fail(ex.Message); return false; }
    }

    void StartBattle(string mapId, IReadOnlyList<string> adversaryIds, string returnTo)
    {
        var map = TacticalGrid.GetMap(mapId, _maps);
        var combatants = new List<LoopCombatant>();
        var playerSpawns = map.GetProperty("spawns").GetProperty("lanternate").EnumerateArray().ToList();
        var foeSpawns = map.GetProperty("spawns").GetProperty("opposition").EnumerateArray().ToList();
        var partyMembers = Party?.Members ?? [];
        _battleMemberIds.Clear();
        for (var i = 0; i < playerSpawns.Count; i++)
        {
            var spawn = playerSpawns[i];
            var member = i < partyMembers.Count ? partyMembers[i] : partyMembers.LastOrDefault();
            var combatant = PlayerCombatant(spawn, member, i);
            combatants.Add(combatant);
            if (member is not null)
                _battleMemberIds[combatant.Id] = member.Id;
        }
        var foes = adversaryIds.Count > 0 ? adversaryIds : ["gutter_knife_pack", "unlight_initiate"];
        for (var i = 0; i < foeSpawns.Count; i++)
        {
            var spawn = foeSpawns[i];
            var templateId = foes[Math.Min(i, foes.Count - 1)];
            combatants.Add(FoeCombatant(spawn, templateId, i));
        }
        Encounter = TacticalLoop.StartTacticalEncounter(mapId, combatants, Seed + (CampaignState?.ChapterIndex ?? 0), _turnOrder, _maps);
        _battleReturn = returnTo;
        _pendingBattleAction = "";
        _selectedTargetId = null;
        Screen = ShellScreen.Battle;
        StepAiUntilPlayer();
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
            Wounds = Math.Max(1, snap.Wounds),
            WoundsMax = Math.Max(1, snap.MaxWounds),
            Armour = byLocation.GetValueOrDefault("body", snap.ArmourRating),
            ArmourByLocation = byLocation,
            WeaponDamageSides = sides,
            WeaponBonus = bonus,
            WeaponPen = weapon is { } armedPen ? armedPen.GetProperty("penetration").GetInt32() : 0,
            WeaponRange = RangeForBand(rangeBand),
            Talents = [.. snap.Talents],
            X = spawn.GetProperty("x").GetInt32(),
            Y = spawn.GetProperty("y").GetInt32(),
            Facing = spawn.TryGetProperty("facing", out var facing) ? facing.GetString() ?? "n" : "n",
        };
    }

    LoopCombatant FoeCombatant(JsonElement spawn, string templateId, int index)
    {
        AdversaryTemplate template;
        try { template = Bestiary.GetAdversary(templateId, _bestiary); }
        catch { template = Bestiary.GetAdversary("gutter_knife_pack", _bestiary); }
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
            LastMessage = Encounter.Status == "victory" ? "Victory. The field is quiet." : $"The fight ends in {Encounter.Status}.";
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
        if (_draft.StatMode == "rolled" && _draft.Characteristics.Count == 0)
            RollCharacteristics();
        if (_draft.OmenRoll is null) RollOmenPackage();
        Dictionary<string, int>? allocations = _draft.StatMode == "point_buy" ? _draft.PointBuy : null;
        var built = CharGen.BuildCharacter(
            _chargenCatalog, _draft.Name, _draft.HomeworldId, _draft.BackgroundId, _draft.CareerId, _draft.StatMode,
            allocations, seed: Seed + _recruits.Count, talentChoice: _draft.TalentChoice, skillChoice: _draft.SkillChoice,
            woundsRoll: _draft.WoundsRoll, sparksRoll: _draft.SparksRoll, omenRoll: _draft.OmenRoll);
        _recruits.Add(built);
        LastMessage = $"{built.Member.Name} is sworn in.";
        _draft = new CharGenDraft { Name = "", Step = 0 };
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
        7 => _recruits.Count > 0,
        _ => false,
    };

    int PointBuyRemaining()
    {
        var spent = CharIds.Sum(id => _draft.PointBuy.GetValueOrDefault(id));
        return 60 - spent;
    }

    void ResetPointBuy()
    {
        _draft.PointBuy = CharIds.ToDictionary(id => id, _ => 0);
        var leftover = 60;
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
            ? string.Join("  ", CharIds.Select(id => $"{id.ToUpperInvariant()} {_draft.Characteristics.GetValueOrDefault(id)}"))
            : "";
        return chars;
    }

    CellParty BuildParty(List<CharGenResult> recruits)
    {
        var party = Lanternfall.Core.Party.NewParty(Math.Max(4, recruits.Count), 0, "Emberreach cell");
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
        if (CampaignState?.Hub.Members.Count > 0)
            return SnapshotOf(CampaignState.Hub.Members[0]);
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

    int RollD100() => _rng.Next(1, 101);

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

    (int X, int Y)? BestStepToward(string unitId, int destX, int destY)
    {
        if (Encounter is null) return null;
        var actor = Encounter.Combatants.GetValueOrDefault(unitId);
        var budget = actor is null ? (int?)null : MoveBudget(actor, "half_move");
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

    static string ShortLabel(LoopCombatant combatant)
    {
        var tag = combatant.Faction == "lanternate" ? "L" : "X";
        return $"{tag}{combatant.Wounds}";
    }

    static string FormatLog(Dictionary<string, object?> entry)
    {
        var type = Convert.ToString(entry.GetValueOrDefault("type")) ?? "event";
        var unit = Convert.ToString(entry.GetValueOrDefault("unit_id")) ?? "";
        var action = Convert.ToString(entry.GetValueOrDefault("action_id")) ?? "";
        return string.Join(" ", new[] { type, unit, action }.Where(s => s.Length > 0));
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
        if (CampaignState is not null)
            Party.Seals = CampaignState.Seals;
        else if (CampaignState?.CaseState is { } caseState)
            Party.Seals = caseState.Seals;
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
            if (CampaignState?.Hub.MemberById(memberId) is { } hubMember)
            {
                var snapshot = SnapshotOf(hubMember);
                snapshot.Wounds = member.Snapshot.Wounds;
                hubMember["snapshot"] = snapshot.ToDict();
                hubMember["wounds"] = snapshot.Wounds;
            }
        }
    }

    void RestoreLoadedScreen(Dictionary<string, object?>? shellBlob)
    {
        _skirmishOnly = shellBlob is not null && SaveLoad.Bool(shellBlob, "skirmish_only", false);
        _battleReturn = shellBlob is null ? "case" : SaveLoad.Str(shellBlob, "battle_return", "case");
        var encounterJson = shellBlob is null ? "" : SaveLoad.Str(shellBlob, "encounter_json");
        if (!string.IsNullOrEmpty(encounterJson))
        {
            Encounter = TacticalLoop.DeserializeEncounter(encounterJson, _turnOrder, _maps);
            RemapBattleMembers();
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
            Screen = screen;
            return;
        }
        if (CampaignState is null) { Screen = ShellScreen.Title; return; }
        Screen = CampaignState.Completed || CampaignState.Phase is "epilogue" or "complete" ? ShellScreen.Epilogue
            : CampaignState.Phase == "downtime" ? ShellScreen.Hub
            : ShellScreen.Case;
    }

    void RemapBattleMembers()
    {
        _battleMemberIds.Clear();
        if (Encounter is null || Party is null) return;
        var players = Encounter.InitiativeOrder
            .Select(id => Encounter.Combatants[id])
            .Where(c => TacticalLoop.IsPlayerFaction(c.Faction, _turnOrder))
            .ToList();
        if (players.Count == 0)
            players = Encounter.Combatants.Values.Where(c => TacticalLoop.IsPlayerFaction(c.Faction, _turnOrder)).ToList();
        for (var i = 0; i < players.Count && i < Party.Members.Count; i++)
            _battleMemberIds[players[i].Id] = Party.Members[i].Id;
    }

    JsonElement? FindWeapon(MemberSnapshot snap)
    {
        foreach (var itemId in snap.EquippedGear.Concat(snap.Gear).Concat(snap.Inventory))
        {
            foreach (var weapon in _weapons.GetProperty("weapons").EnumerateArray())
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
    }
}

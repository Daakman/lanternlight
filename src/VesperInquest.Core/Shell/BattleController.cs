using System.Text.Json;
using System.Text.RegularExpressions;

namespace VesperInquest.Core;

public sealed partial class GameShell
{
    /// <summary>Owns tactical encounter setup, turn flow, reactions, auto-fight,
    /// combatant construction, and battle-log formatting for <see cref="GameShell"/>.</summary>
    sealed class BattleController
    {
        readonly GameShell _host;

        public TacticalEncounterState? Encounter { get; set; }
        internal string PendingBattleAction = "";
        internal string? SelectedTargetIdValue;
        internal int? SelectedX;
        internal int? SelectedY;
        internal bool SkirmishOnly;
        internal string BattleReturn = "case";
        internal string BattleIntro = "";
        internal string LeadUnitId = "";
        internal readonly Dictionary<string, string> UnitNames = new(StringComparer.Ordinal);
        internal readonly List<string> ShellLog = [];
        internal readonly Dictionary<string, string> BattleMemberIds = new(StringComparer.Ordinal);
        internal readonly Dictionary<string, int> ClipAmmo = new(StringComparer.Ordinal);
        internal int BattleSerial;
        internal readonly List<string> WipeFighterIds = [];
        internal bool PendingWipeRecovery;

        public BattleController(GameShell host) => _host = host;

        string _pendingBattleAction
        {
            get => PendingBattleAction;
            set => PendingBattleAction = value;
        }
        string? _selectedTargetId
        {
            get => SelectedTargetIdValue;
            set => SelectedTargetIdValue = value;
        }
        int? _selectedX
        {
            get => SelectedX;
            set => SelectedX = value;
        }
        int? _selectedY
        {
            get => SelectedY;
            set => SelectedY = value;
        }
        bool _skirmishOnly
        {
            get => SkirmishOnly;
            set => SkirmishOnly = value;
        }
        string _battleReturn
        {
            get => BattleReturn;
            set => BattleReturn = value;
        }
        string _battleIntro
        {
            get => BattleIntro;
            set => BattleIntro = value;
        }
        string _leadUnitId
        {
            get => LeadUnitId;
            set => LeadUnitId = value;
        }
        Dictionary<string, string> _unitNames => UnitNames;
        List<string> _shellLog => ShellLog;
        Dictionary<string, string> _battleMemberIds => BattleMemberIds;
        Dictionary<string, int> _clipAmmo => ClipAmmo;
        int _battleSerial
        {
            get => BattleSerial;
            set => BattleSerial = value;
        }

        internal void ResetForNewCampaign()
        {
            Encounter = null;
            SkirmishOnly = false;
            WipeFighterIds.Clear();
            PendingWipeRecovery = false;
            ClipAmmo.Clear();
            BattleSerial = 0;
            BattleMemberIds.Clear();
            UnitNames.Clear();
            SelectedTargetIdValue = null;
            PendingBattleAction = "";
            ShellLog.Clear();
            SelectedX = null;
            SelectedY = null;
        }

        internal void ClearEncounter()
        {
            Encounter = null;
            BattleMemberIds.Clear();
        }

        internal void SyncMemberWoundsFromBattle(string memberId)
        {
            if (Encounter is null || _host.Party is null) return;
            if (BattleMemberIds.FirstOrDefault(kv => kv.Value == memberId).Key is not { } unitId) return;
            if (!Encounter.Combatants.TryGetValue(unitId, out var combatant)) return;
            var member = _host.Party.MemberById(memberId);
            if (member is null) return;
            member.Snapshot.Wounds = Math.Max(0, combatant.Wounds);
            if (combatant.MaxCriticalDamage > 0)
                member.Snapshot.MaxCriticalDamage = combatant.MaxCriticalDamage;
            member.Snapshot.CriticalDamage = combatant.Dead
                ? Math.Max(combatant.CriticalDamage, member.Snapshot.MaxCriticalDamage)
                : Math.Max(0, combatant.CriticalDamage);
            SyncBattleConditions(member.Snapshot, combatant);
        }

        static void SyncBattleConditions(MemberSnapshot snapshot, LoopCombatant combatant)
        {
            Conditions.EnsureConditionState(snapshot);
            foreach (var conditionId in TacticalLoop.RequiredConditions)
            {
                if (combatant.Conditions.Contains(conditionId))
                    snapshot.Conditions[conditionId] = Math.Max(1, snapshot.Conditions.GetValueOrDefault(conditionId));
                else
                    snapshot.Conditions.Remove(conditionId);
            }
        }

        internal void ApplyConsumableWounds(string memberId, int wounds)
        {
            if (Encounter is not null && BattleMemberIds.FirstOrDefault(kv => kv.Value == memberId).Key is { } unitId
                && Encounter.Combatants.TryGetValue(unitId, out var combatant))
            {
                combatant.Wounds = wounds;
                var member = _host.Party?.MemberById(memberId);
                if (member is not null)
                {
                    foreach (var conditionId in TacticalLoop.RequiredConditions)
                    {
                        if (member.Snapshot.Conditions.ContainsKey(conditionId)) continue;
                        combatant.Conditions.Remove(conditionId);
                        combatant.ConditionRounds.Remove(conditionId);
                    }
                }
                TacticalLoop.RefreshLife(Encounter, combatant);
                TacticalLoop.RefreshStatus(Encounter, _host._turnOrder);
                RefreshSustainedEffects();
            }
        }

        public BattleView Battle()
        {
            var encounter = Encounter ?? throw new ShellRuleException("no_encounter", "no active encounter");
            TacticalLoop.AdvanceIfCurrentDown(encounter, _host._turnOrder, _host._maps);
            var map = TacticalGrid.GetMap(encounter.MapId, _host._maps);
            var current = TacticalLoop.CurrentCombatant(encounter);
            if (current is not null && (!current.Alive || current.Wounds <= 0))
                current = null;
            var callsigns = Callsigns(encounter);
            var enemiesRemaining = encounter.Combatants.Values.Count(c => c.Alive && c.Wounds > 0 && !TacticalLoop.IsPlayerFaction(c.Faction, _host._turnOrder));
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
                PlayerTurn = current is not null && TacticalLoop.IsPlayerFaction(current.Faction, _host._turnOrder) && encounter.Status == "active",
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
                    : "Fall back to the Safe House";
            view.StatusBanner = encounter.Status switch
            {
                "victory" => "VICTORY — All hostiles neutralized!",
                "defeat" => "DEFEAT — Fall back to the Safe House",
                "retreated" => "DEFEAT — Fall back to the Safe House",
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
            view.CombatHelp = "Half actions spend one pip; a Full action spends two. Single, Volley, and Sweep are firing modes: one shot, a short burst, or a long burst. Reaction: Ready means you can Dodge or Parry. Stance braces. Disengage leaves melee. Aim improves the next shot.";
            view.ReactionPrompt = view.PendingReaction ? ReactionPromptText(encounter) : "";
            view.Actions = BattleActions(view, current);
            view.EnemyTurnLabel = current is null
                ? "Run Enemy Turn"
                : $"Run Enemy Turn ({view.CurrentCallsign}: {view.CurrentName})";

            HashSet<(int X, int Y)> reachable = [];
            if (current is not null && current.Alive && current.Wounds > 0 && view.PlayerTurn && _pendingBattleAction is "half_move" or "full_move" or "disengage"
                && TacticalLoop.CanMove(current, _host._turnOrder))
            {
                var budget = MoveBudget(current, _pendingBattleAction);
                foreach (var tile in TacticalGrid.ReachableTiles(encounter.Board, current.Id, _host._maps, budget))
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
                    var isAlly = combatant is not null && TacticalLoop.IsPlayerFaction(combatant.Faction, _host._turnOrder);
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
                        tile.HasLos = TacticalGrid.HasLineOfSight(encounter.Board, encounter.Board.GetUnit(current.Id).X, encounter.Board.GetUnit(current.Id).Y, x, y, _host._maps);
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
                var isFoe = !TacticalLoop.IsPlayerFaction(combatant.Faction, _host._turnOrder);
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

        public void BeginPendingAction(string action)
        {
            _pendingBattleAction = action;
            _host.LastError = "";
        }

        public bool ClickTile(int x, int y)
        {
            try
            {
                var encounter = Encounter ?? throw new ShellRuleException("no_encounter", "no encounter");
                _selectedX = x;
                _selectedY = y;
                var occupant = encounter.Board.UnitAt(x, y);
                if (occupant is not null) _selectedTargetId = occupant.Id;
                if (_pendingBattleAction is "half_move" or "full_move" or "disengage")
                    return ExecuteBattle(_pendingBattleAction, x, y, null);
                if (_pendingBattleAction.StartsWith("use_power:", StringComparison.Ordinal) && occupant is not null)
                    return UsePower(_pendingBattleAction["use_power:".Length..], occupant.Id);
                if (_pendingBattleAction is "attack" or "semi_burst" or "full_burst" && occupant is not null)
                {
                    if (!TargetIsLivingFoe(occupant.Id))
                    {
                        _host.Fail("that target is not available");
                        return false;
                    }
                    var shot = _pendingBattleAction == "attack" ? "standard_attack" : _pendingBattleAction;
                    return ExecuteBattle(shot, null, null, occupant.Id);
                }
                return true;
            }
            catch (ShellRuleException ex) { _host.Fail(ex.Message); return false; }
            catch (TacticalLoopException ex) { _host.Fail(ex.Message); return false; }
            catch (TacticalGridException ex) { _host.Fail(ex.Message); return false; }
            catch (BestiaryException ex) { _host.Fail(ex.Message); return false; }
        }

        public bool SelectTarget(string unitId)
        {
            try
            {
                var encounter = Encounter ?? throw new ShellRuleException("no_encounter", "no encounter");
                if (!encounter.Combatants.TryGetValue(unitId, out var combatant) || !combatant.Alive || combatant.Wounds <= 0)
                { _host.Fail("that target is not available"); return false; }
                _selectedTargetId = unitId;
                var unit = encounter.Board.GetUnit(unitId);
                _selectedX = unit.X;
                _selectedY = unit.Y;
                _host.LastError = "";
                _host.LastMessage = $"Target selected: {Callsigns(encounter).GetValueOrDefault(unitId, unitId)} ({UnitName(combatant)}).";
                return true;
            }
            catch (ShellRuleException ex) { _host.Fail(ex.Message); return false; }
            catch (TacticalGridException ex) { _host.Fail(ex.Message); return false; }
        }

        public bool HalfMove(int x, int y) => ExecuteBattle("half_move", x, y, null);

        public bool FullMove(int x, int y) => ExecuteBattle("full_move", x, y, null);

        public bool Disengage(int x, int y) => ExecuteBattle("disengage", x, y, null);

        public bool Aim() => ExecuteBattle("aim_half", null, null, null);

        public bool Attack(string? targetId = null)
        {
            if (!string.IsNullOrEmpty(targetId) && !TargetIsLivingFoe(targetId))
            {
                _host.Fail("that target is not available");
                return false;
            }
            if (Encounter is null)
                return ExecuteBattle("standard_attack", null, null, targetId);
            var id = targetId ?? _selectedTargetId ?? NearestEnemyId();
            if (!TargetIsLivingFoe(id))
                id = NearestEnemyId();
            if (string.IsNullOrEmpty(id) || (string.IsNullOrEmpty(targetId) && AttackableEnemyIds().Count == 0))
            {
                _host.Fail("No hostile is in range.");
                return false;
            }
            if (!string.IsNullOrEmpty(id))
                _selectedTargetId = id;
            return ExecuteBattle("standard_attack", null, null, id);
        }

        public bool SemiBurst(string? targetId = null)
        {
            if (!string.IsNullOrEmpty(targetId) && !TargetIsLivingFoe(targetId))
            {
                _host.Fail("that target is not available");
                return false;
            }
            if (string.IsNullOrEmpty(targetId) && Encounter is not null && AttackableEnemyIds().Count == 0)
            {
                _host.Fail("No hostile is in range.");
                return false;
            }
            var id = targetId ?? _selectedTargetId ?? NearestEnemyId();
            if (!TargetIsLivingFoe(id))
                id = NearestEnemyId();
            if (!string.IsNullOrEmpty(id))
                _selectedTargetId = id;
            return ExecuteBattle("semi_burst", null, null, id);
        }

        public bool FullBurst(string? targetId = null)
        {
            if (!string.IsNullOrEmpty(targetId) && !TargetIsLivingFoe(targetId))
            {
                _host.Fail("that target is not available");
                return false;
            }
            if (string.IsNullOrEmpty(targetId) && Encounter is not null && AttackableEnemyIds().Count == 0)
            {
                _host.Fail("No hostile is in range.");
                return false;
            }
            var id = targetId ?? _selectedTargetId ?? NearestEnemyId();
            if (!TargetIsLivingFoe(id))
                id = NearestEnemyId();
            if (!string.IsNullOrEmpty(id))
                _selectedTargetId = id;
            return ExecuteBattle("full_burst", null, null, id);
        }

        public bool Reload() => ExecuteBattle("reload", null, null, null);

        public bool ClearJam() => ExecuteBattle("clear_jam", null, null, null);

        public bool DefensiveStance() => ExecuteBattle("defensive_stance", null, null, null);

        public bool EndTurn() => ExecuteBattle("end_turn", null, null, null);

        public bool UsePower(string? powerId = null, string? targetId = null)
        {
            try
            {
                var encounter = Encounter ?? throw new ShellRuleException("no_encounter", "no encounter");
                StepAiUntilPlayer();
                if (encounter.Status != "active") return FinishBattleIfOver();
                if (encounter.PendingReaction is not null) { _host.Fail("resolve the waiting reaction first"); return false; }
                var current = TacticalLoop.CurrentCombatant(encounter) ?? throw new ShellRuleException("no_actor", "no current combatant");
                if (!TacticalLoop.IsPlayerFaction(current.Faction, _host._turnOrder))
                { _host.Fail("not your turn"); return false; }
                if (!_battleMemberIds.TryGetValue(current.Id, out var memberId) || _host.Party?.MemberById(memberId) is not { } member)
                { _host.Fail("no channeler is acting"); return false; }
                if (string.IsNullOrWhiteSpace(powerId))
                { _host.Fail("choose a power to focus"); return false; }
                var chosen = powerId;
                if (!member.Snapshot.KnownPowers.Contains(chosen))
                { _host.Fail("that power is not known"); return false; }
                if (!TryPower(chosen, out var power))
                { _host.Fail("unknown power"); return false; }
                var cost = power.GetProperty("action_cost").GetString() == "full" ? 2 : 1;
                if (current.HalfActionsLeft < cost)
                { _host.Fail(cost == 2 ? "needs 1 Full Action" : "needs 1 Half Action"); return false; }
                var hostile = PowerIsHostile(power);
                var selfOnly = PowerSelfOnly(power);
                if (string.IsNullOrWhiteSpace(targetId))
                    targetId = hostile ? _selectedTargetId : current.Id;
                if (string.IsNullOrWhiteSpace(targetId) || !encounter.Combatants.TryGetValue(targetId, out var chosenTarget) || chosenTarget.Dead)
                { _host.Fail(hostile ? "choose a living foe" : "choose a living ally"); return false; }
                if (hostile && !TargetIsLivingFoe(targetId))
                { _host.Fail("choose a living foe"); return false; }
                if (!hostile && (selfOnly ? chosenTarget.Id != current.Id : chosenTarget.Faction != current.Faction || !chosenTarget.Alive))
                { _host.Fail(selfOnly ? "that power can be focused only on yourself" : "choose a living ally"); return false; }
                LoopCombatant? foe = hostile ? chosenTarget : null;
                MemberSnapshot? targetSnap = SnapshotForPowerTarget(chosenTarget);
                var result = Powers.FocusPower(_host.MakeShellRng(), member.Snapshot, chosen, _host._gameData, "unrestrained", target: targetSnap);
                if (!result.Ok)
                { _host.Fail(string.IsNullOrWhiteSpace(result.Reason) ? "that power cannot be focused" : result.Reason); return false; }
                current.HalfActionsLeft -= cost;
                current.Wounds = member.Snapshot.Wounds;
                current.Fatigue = member.Snapshot.Fatigue;
                current.Conditions = member.Snapshot.Conditions.Keys.Where(id => id != "downed").Distinct(StringComparer.Ordinal).ToList();
                foreach (var pair in member.Snapshot.Conditions)
                    current.ConditionRounds[pair.Key] = Math.Max(1, pair.Value);
                var resisted = result.Opposed is { Resisted: true };
                var landed = result.Success && !resisted;
                if (landed && result.Damage > 0 && foe is not null && !foe.Dead)
                {
                    foe.Wounds = Math.Max(0, foe.Wounds - result.Damage);
                    if (foe.Wounds <= 0)
                    {
                        foe.Alive = false;
                        if (!foe.Conditions.Contains("downed")) foe.Conditions.Add("downed");
                    }
                }
                if (landed)
                    ApplyPowerEffects(power, current, chosenTarget, result.DegreesOfSuccess);
                if (landed && result.Healing > 0)
                {
                    current.Wounds = member.Snapshot.Wounds;
                    if (targetSnap is not null && chosenTarget.Id != current.Id && _battleMemberIds.TryGetValue(chosenTarget.Id, out var healId)
                        && _host.Party?.MemberById(healId) is { } healed)
                    {
                        chosenTarget.Wounds = healed.Snapshot.Wounds;
                        chosenTarget.Alive = chosenTarget.Wounds > 0 && !chosenTarget.Dead;
                    }
                }
                RefreshSustainedEffects();
                if (current.Wounds <= 0)
                {
                    current.Alive = false;
                    if (!current.Conditions.Contains("downed")) current.Conditions.Add("downed");
                }
                TacticalLoop.RefreshStatus(encounter, _host._turnOrder);
                WriteBattleWounds();
                _pendingBattleAction = "";
                _host.LastError = "";
                _host.LastMessage = !result.Success
                    ? $"{member.Name} fails to focus {power.GetProperty("name").GetString()}."
                    : resisted
                        ? $"{member.Name} focuses {power.GetProperty("name").GetString()}, but the target holds."
                        : $"{member.Name} focuses {power.GetProperty("name").GetString()}.";
                if (result.Peril is not null)
                    _host.LastMessage += " The Hollow answers.";
                return FinishBattleIfOver() || true;
            }
            catch (ShellRuleException ex) { _host.Fail(ex.Message); return false; }
            catch (TacticalLoopException ex) { _host.Fail(ex.Message); return false; }
        }

        static bool PowerIsHostile(JsonElement power)
        {
            if (PowerSelfOnly(power)) return false;
            if (power.TryGetProperty("opposed_characteristic", out var opposed) && opposed.ValueKind == JsonValueKind.String)
                return true;
            if (power.TryGetProperty("damage_expr", out var damage) && damage.ValueKind == JsonValueKind.String)
                return true;
            if (!power.TryGetProperty("effects", out var effects) || effects.ValueKind != JsonValueKind.Object)
                return false;
            return effects.TryGetProperty("blinds_rounds", out _)
                || effects.TryGetProperty("fear_rating", out _)
                || effects.TryGetProperty("decoy", out _)
                || effects.TryGetProperty("reveals_intent", out _);
        }

        static bool PowerSelfOnly(JsonElement power) =>
            power.TryGetProperty("effects", out var effects)
            && effects.ValueKind == JsonValueKind.Object
            && effects.TryGetProperty("self_only", out var self)
            && self.ValueKind == JsonValueKind.True;

        MemberSnapshot SnapshotForPowerTarget(LoopCombatant combatant)
        {
            if (_battleMemberIds.TryGetValue(combatant.Id, out var memberId) && _host.Party?.MemberById(memberId) is { } member)
                return member.Snapshot;
            return new MemberSnapshot
            {
                Name = combatant.Id,
                Characteristics = new Dictionary<string, int>
                {
                    ["tgh"] = combatant.Tgh,
                    ["wp"] = combatant.Wp,
                    ["per"] = combatant.Wp,
                    ["agil"] = combatant.Agility,
                    ["mel"] = combatant.Melee,
                    ["mrk"] = combatant.Marksmanship,
                },
                Wounds = combatant.Wounds,
                MaxWounds = combatant.WoundsMax,
            };
        }

        void ApplyPowerEffects(JsonElement power, LoopCombatant caster, LoopCombatant target, int degrees)
        {
            if (!power.TryGetProperty("effects", out var effects) || effects.ValueKind != JsonValueKind.Object)
                return;
            if (effects.TryGetProperty("blinds_rounds", out var blinds) && blinds.ValueKind == JsonValueKind.Number)
            {
                var rounds = blinds.GetInt32();
                if (effects.TryGetProperty("scales_blinds_with_dos", out var scale) && scale.ValueKind == JsonValueKind.True)
                    rounds += Math.Max(0, degrees);
                if (!target.Conditions.Contains("blinded"))
                    target.Conditions.Add("blinded");
                target.ConditionRounds["blinded"] = Math.Max(1, rounds);
            }
            if (effects.TryGetProperty("fear_rating", out _))
            {
                if (!target.Conditions.Contains("stunned"))
                    target.Conditions.Add("stunned");
                target.ConditionRounds["stunned"] = Math.Max(1, target.ConditionRounds.GetValueOrDefault("stunned"));
            }
            if (effects.TryGetProperty("clears_stun", out var clears) && clears.ValueKind == JsonValueKind.True)
            {
                target.Conditions.Remove("stunned");
                target.ConditionRounds.Remove("stunned");
            }
            if (effects.TryGetProperty("stops_bleeding", out var stops) && stops.ValueKind == JsonValueKind.True)
            {
                target.Conditions.Remove("bleeding");
                target.ConditionRounds.Remove("bleeding");
            }
            _ = caster;
        }

        internal void RefreshSustainedEffects()
        {
            if (Encounter is null || _host.Party is null) return;
            foreach (var pair in _battleMemberIds)
            {
                var member = _host.Party.MemberById(pair.Value);
                if (member is null || !Encounter.Combatants.TryGetValue(pair.Key, out var combatant)) continue;
                if (combatant.Dead || combatant.Wounds <= 0)
                    member.Snapshot.SustainedPowers.Clear();
                ApplySustainedPowerEffects(combatant, member);
            }
        }

        public bool EndSustainedPower(string powerId)
        {
            try
            {
                var encounter = Encounter ?? throw new ShellRuleException("no_encounter", "no encounter");
                var current = TacticalLoop.CurrentCombatant(encounter) ?? throw new ShellRuleException("no_actor", "no current combatant");
                if (!_battleMemberIds.TryGetValue(current.Id, out var memberId) || _host.Party?.MemberById(memberId) is not { } member)
                { _host.Fail("no channeler is acting"); return false; }
                if (!member.Snapshot.SustainedPowers.Remove(powerId))
                { _host.Fail("that power is not being sustained"); return false; }
                ApplySustainedPowerEffects(current, member);
                _host.LastError = "";
                _host.LastMessage = $"{member.Name} lets {PowerLabel(powerId)} fade.";
                return true;
            }
            catch (ShellRuleException ex) { _host.Fail(ex.Message); return false; }
        }

        string PowerLabel(string powerId) => TryPower(powerId, out var power) ? power.GetProperty("name").GetString() ?? powerId : powerId;

        void ApplySustainedPowerEffects(LoopCombatant combatant, PartyMember member)
        {
            StripSustainedEffects(combatant);
            if (combatant.Dead || combatant.Wounds <= 0)
            {
                member.Snapshot.SustainedPowers.Clear();
                return;
            }
            foreach (var powerId in member.Snapshot.SustainedPowers.ToList())
            {
                if (!TryPower(powerId, out var power) || !power.TryGetProperty("effects", out var effects) || effects.ValueKind != JsonValueKind.Object)
                    continue;
                if (effects.TryGetProperty("armour_bonus", out var armour) && armour.ValueKind == JsonValueKind.Number)
                {
                    var bonus = armour.GetInt32();
                    combatant.Conditions.Add("sustained_armour_" + powerId);
                    combatant.Armour += bonus;
                    foreach (var location in combatant.ArmourByLocation.Keys.ToList())
                        combatant.ArmourByLocation[location] += bonus;
                }
                var veil = 0;
                if (effects.TryGetProperty("concealment_bonus", out var concealment) && concealment.ValueKind == JsonValueKind.Number)
                    veil = concealment.GetInt32();
                else if (effects.TryGetProperty("stealth_bonus", out var stealth) && stealth.ValueKind == JsonValueKind.Number)
                    veil = stealth.GetInt32();
                else if (effects.TryGetProperty("disguise", out var disguise) && disguise.ValueKind == JsonValueKind.True)
                    veil = 10;
                if (veil > 0)
                {
                    combatant.Conditions.Add("sustained_veil_" + powerId);
                    combatant.SustainedDefenceBonus += veil;
                }
            }
        }

        void StripSustainedEffects(LoopCombatant combatant)
        {
            foreach (var mark in combatant.Conditions.Where(id => id.StartsWith("sustained_armour_", StringComparison.Ordinal)).ToList())
            {
                var powerId = mark["sustained_armour_".Length..];
                if (TryPower(powerId, out var power) && power.TryGetProperty("effects", out var effects)
                    && effects.TryGetProperty("armour_bonus", out var armour) && armour.ValueKind == JsonValueKind.Number)
                {
                    var bonus = armour.GetInt32();
                    combatant.Armour = Math.Max(0, combatant.Armour - bonus);
                    foreach (var location in combatant.ArmourByLocation.Keys.ToList())
                        combatant.ArmourByLocation[location] = Math.Max(0, combatant.ArmourByLocation[location] - bonus);
                }
                combatant.Conditions.Remove(mark);
            }
            combatant.Conditions.RemoveAll(id => id.StartsWith("sustained_veil_", StringComparison.Ordinal));
            combatant.SustainedDefenceBonus = 0;
        }

        bool TryPower(string powerId, out JsonElement power)
        {
            foreach (var item in _host._gameData["powers"].GetProperty("powers").EnumerateArray())
            {
                if (item.GetProperty("id").GetString() == powerId)
                {
                    power = item;
                    return true;
                }
            }
            power = default;
            return false;
        }

        internal void RestoreBurnedMember(string memberId)
        {
            if (Encounter is null || _host.Party?.MemberById(memberId) is not { } member) return;
            foreach (var pair in _battleMemberIds)
            {
                if (pair.Value != memberId) continue;
                if (!Encounter.Combatants.TryGetValue(pair.Key, out var combatant)) continue;
                combatant.Wounds = Math.Max(1, member.Snapshot.Wounds);
                combatant.Dead = false;
                combatant.Alive = true;
                combatant.CriticalDamage = member.Snapshot.CriticalDamage;
                combatant.Conditions.Remove("downed");
            }
            TacticalLoop.RefreshStatus(Encounter, _host._turnOrder);
        }

        internal void SyncCombatantGearFromParty()
        {
            if (Encounter is null || _host.Party is null) return;
            foreach (var pair in _battleMemberIds)
            {
                var member = _host.Party.MemberById(pair.Value);
                if (member is null || !Encounter.Combatants.TryGetValue(pair.Key, out var combatant)) continue;
                var rebuilt = PlayerCombatant(
                    JsonSerializer.SerializeToElement(new Dictionary<string, object?>
                    {
                        ["id"] = combatant.Id,
                        ["x"] = combatant.X,
                        ["y"] = combatant.Y,
                    }),
                    member,
                    0);
                combatant.Armour = rebuilt.Armour;
                combatant.ArmourByLocation = rebuilt.ArmourByLocation;
                combatant.WeaponDamageCount = rebuilt.WeaponDamageCount;
                combatant.WeaponDamageSides = rebuilt.WeaponDamageSides;
                combatant.WeaponBonus = rebuilt.WeaponBonus;
                combatant.WeaponPen = rebuilt.WeaponPen;
                combatant.WeaponDamageType = rebuilt.WeaponDamageType;
                combatant.WeaponRange = rebuilt.WeaponRange;
                combatant.WeaponClip = rebuilt.WeaponClip;
                combatant.ReloadActions = rebuilt.ReloadActions;
                combatant.WeaponRofSingle = rebuilt.WeaponRofSingle;
                combatant.WeaponRofSemi = rebuilt.WeaponRofSemi;
                combatant.WeaponRofFull = rebuilt.WeaponRofFull;
                combatant.WeaponTraits = rebuilt.WeaponTraits;
                if (combatant.WeaponClip > 0)
                    combatant.Ammo = Math.Clamp(combatant.Ammo, 0, combatant.WeaponClip);
                else
                    combatant.Ammo = 0;
                combatant.Conditions.RemoveAll(id => id.StartsWith("sustained_armour_", StringComparison.Ordinal) || id.StartsWith("sustained_veil_", StringComparison.Ordinal));
                combatant.SustainedDefenceBonus = 0;
                ApplySustainedPowerEffects(combatant, member);
            }
        }

        public string? SelectedTargetId => _selectedTargetId;

        public List<(int X, int Y)> ReachableMoveTiles()
        {
            var tiles = new List<(int X, int Y)>();
            if (Encounter is null || _host.Screen != ShellScreen.Battle) return tiles;
            var battle = Battle();
            if (!battle.PlayerTurn || battle.PendingReaction || battle.Status != "active") return tiles;
            var current = TacticalLoop.CurrentCombatant(Encounter);
            if (current is null || !current.Alive || current.Wounds <= 0 || !TacticalLoop.CanMove(current, _host._turnOrder)) return tiles;
            var pending = _pendingBattleAction;
            var budget = pending is "half_move" or "full_move" or "disengage"
                ? (current.HalfActionsLeft >= (pending == "full_move" ? 2 : 1) ? MoveBudget(current, pending) : 0)
                : current.HalfActionsLeft >= 2
                    ? MoveBudget(current, "full_move")
                    : current.HalfActionsLeft >= 1 ? MoveBudget(current, "half_move") : 0;
            if (budget <= 0) return tiles;
            foreach (var tile in TacticalGrid.ReachableTiles(Encounter.Board, current.Id, _host._maps, budget))
                tiles.Add((tile.X, tile.Y));
            return tiles;
        }

        public List<string> AttackableEnemyIds()
        {
            var ids = new List<string>();
            if (Encounter is null || _host.Screen != ShellScreen.Battle) return ids;
            var battle = Battle();
            if (!battle.PlayerTurn || battle.PendingReaction || battle.Status != "active") return ids;
            var current = TacticalLoop.CurrentCombatant(Encounter);
            if (current is null || !current.Alive || current.Wounds <= 0) return ids;
            var origin = Encounter.Board.GetUnit(current.Id);
            foreach (var combatant in Encounter.Combatants.Values)
            {
                if (!combatant.Alive || combatant.Wounds <= 0) continue;
                if (TacticalLoop.IsPlayerFaction(combatant.Faction, _host._turnOrder)) continue;
                var unit = Encounter.Board.GetUnit(combatant.Id);
                var dist = TacticalGrid.ChebyshevDistance(origin.X, origin.Y, unit.X, unit.Y);
                var los = dist <= 1 || TacticalGrid.HasLineOfSight(Encounter.Board, origin.X, origin.Y, unit.X, unit.Y, _host._maps);
                if (los && dist <= Math.Max(1, current.WeaponRange))
                    ids.Add(combatant.Id);
            }
            return ids;
        }

        // Same in-range / line-of-sight predicate as AttackableEnemyIds, without
        // the Battle() round-trip (Battle() builds its actions through BattleActions).
        bool HasAttackableTarget(LoopCombatant current, bool burst)
        {
            if (Encounter is null) return false;
            var origin = Encounter.Board.GetUnit(current.Id);
            foreach (var combatant in Encounter.Combatants.Values)
            {
                if (!combatant.Alive || combatant.Wounds <= 0) continue;
                if (TacticalLoop.IsPlayerFaction(combatant.Faction, _host._turnOrder)) continue;
                var unit = Encounter.Board.GetUnit(combatant.Id);
                var dist = TacticalGrid.ChebyshevDistance(origin.X, origin.Y, unit.X, unit.Y);
                if (burst && dist <= _host._turnOrder.Rules.Combat.MeleeRange) continue;
                var los = dist <= 1 || TacticalGrid.HasLineOfSight(Encounter.Board, origin.X, origin.Y, unit.X, unit.Y, _host._maps);
                if (los && dist <= Math.Max(1, current.WeaponRange))
                    return true;
            }
            return false;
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
                var encounter = Encounter ?? throw new ShellRuleException("no_encounter", "no encounter");
                StepAiUntilPlayer();
                if (encounter.Status != "active") return FinishBattleIfOver();
                if (encounter.PendingReaction is not null) { _host.Fail("resolve the waiting reaction first"); return false; }
                var current = TacticalLoop.CurrentCombatant(encounter);
                if (current is null || !TacticalLoop.IsPlayerFaction(current.Faction, _host._turnOrder))
                { _host.Fail("not your turn"); return false; }
                if (!TacticalLoop.CanMove(current, _host._turnOrder)) return false;
                var occupant = encounter.Board.UnitAt(x, y);
                if (occupant is not null) { _host.Fail("that tile is occupied"); return false; }
                if (_pendingBattleAction == "disengage")
                    return Disengage(x, y);
                var halfBudget = MoveBudget(current, "half_move");
                var fullBudget = MoveBudget(current, "full_move");
                var halfReach = TacticalGrid.ReachableTiles(encounter.Board, current.Id, _host._maps, halfBudget)
                    .Any(tile => tile.X == x && tile.Y == y);
                var fullReach = TacticalGrid.ReachableTiles(encounter.Board, current.Id, _host._maps, fullBudget)
                    .Any(tile => tile.X == x && tile.Y == y);
                if (current.HalfActionsLeft >= 1 && halfReach)
                    return HalfMove(x, y);
                if (current.HalfActionsLeft >= 2 && fullReach)
                    return FullMove(x, y);
                _host.Fail("that tile is out of reach");
                return false;
            }
            catch (ShellRuleException ex) { _host.Fail(ex.Message); return false; }
            catch (TacticalLoopException ex) { _host.Fail(ex.Message); return false; }
            catch (TacticalGridException ex) { _host.Fail(ex.Message); return false; }
            catch (BestiaryException ex) { _host.Fail(ex.Message); return false; }
        }

        public bool StepAi()
        {
            try
            {
                var encounter = Encounter ?? throw new ShellRuleException("no_encounter", "no encounter");
                if (encounter.Status != "active") return FinishBattleIfOver();
                TacticalLoop.AdvanceIfCurrentDown(encounter, _host._turnOrder, _host._maps);
                var current = TacticalLoop.CurrentCombatant(encounter);
                if (current is null) return FinishBattleIfOver();
                if (!current.Alive || current.Wounds <= 0)
                {
                    TacticalLoop.AdvanceIfCurrentDown(encounter, _host._turnOrder, _host._maps);
                    return FinishBattleIfOver() || StepAiUntilPlayer();
                }
                if (TacticalLoop.IsPlayerFaction(current.Faction, _host._turnOrder)) return true;
                if (encounter.PendingReaction is not null) return true;
                TacticalLoop.RunAiTurn(encounter, _host._turnOrder, _host._maps, _host._bestiary);
                RefreshSustainedEffects();
                if (encounter.PendingReaction is not null) return true;
                return FinishBattleIfOver() || StepAiUntilPlayer();
            }
            catch (ShellRuleException ex) { _host.Fail(ex.Message); return false; }
            catch (TacticalLoopException ex) { _host.Fail(ex.Message); return false; }
            catch (TacticalGridException ex) { _host.Fail(ex.Message); return false; }
            catch (BestiaryException ex) { _host.Fail(ex.Message); return false; }
        }

        public bool StepAiUntilPlayer()
        {
            var guard = 0;
            while (Encounter is { Status: "active" } encounter && guard++ < 32)
            {
                TacticalLoop.AdvanceIfCurrentDown(encounter, _host._turnOrder, _host._maps);
                var current = TacticalLoop.CurrentCombatant(encounter);
                if (current is null) break;
                if (!current.Alive || current.Wounds <= 0) continue;
                if (TacticalLoop.IsPlayerFaction(current.Faction, _host._turnOrder)) return true;
                if (encounter.PendingReaction is not null) return true;
                TacticalLoop.RunAiTurn(encounter, _host._turnOrder, _host._maps, _host._bestiary);
                RefreshSustainedEffects();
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
                        TacticalLoop.AdvanceIfCurrentDown(encounter, _host._turnOrder, _host._maps);
                        continue;
                    }
                    var actorUnit = encounter.Board.GetUnit(actor.Id);
                    var enemyUnit = encounter.Board.GetUnit(enemy);
                    var dist = TacticalGrid.ChebyshevDistance(actorUnit.X, actorUnit.Y, enemyUnit.X, enemyUnit.Y);
                    var los = TacticalGrid.HasLineOfSight(encounter.Board, actorUnit.X, actorUnit.Y, enemyUnit.X, enemyUnit.Y, _host._maps);
                    var canShoot = dist <= Math.Max(1, actor.WeaponRange) && (dist <= 1 || los);
                    if (canShoot && actor.HalfActionsLeft >= 1)
                    {
                        if (actor.Jammed && actor.WeaponRange > 1)
                            ClearJam();
                        else if (actor.WeaponSpent && actor.WeaponRange > 1)
                            Reload();
                        else
                        {
                            Attack(enemy);
                            actor = TacticalLoop.CurrentCombatant(Encounter!);
                            if (actor is not null && Encounter is { Status: "active" } && actor.HalfActionsLeft >= 1 && actor.Alive && actor.Wounds > 0)
                            {
                                if (actor.Jammed && actor.WeaponRange > 1) ClearJam();
                                else if (actor.WeaponSpent && actor.WeaponRange > 1) Reload();
                                else
                                {
                                    var next = TargetIsLivingFoe(enemy) ? enemy : NearestEnemyId();
                                    if (!string.IsNullOrEmpty(next))
                                        Attack(next);
                                }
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
            if (_host.Party is null) { _host.Fail("no retinue"); return; }
            _skirmishOnly = false;
            StartBattle(_host._shellContent.SkirmishMapId("hub"), _host._shellContent.SkirmishEnemyIds("hub"), "hub",
                _host._shellContent.SkirmishBriefing("hub"));
        }

        public void LeaveBattle()
        {
            FinishBattleIfOver();
            WriteBattleWounds();
            RecordWipeIfNeeded();
            var status = Encounter?.Status;
            if (_skirmishOnly) { _host.Screen = ShellScreen.Title; Encounter = null; _battleMemberIds.Clear(); return; }
            if (_battleReturn == "case")
            {
                if (_host.CampaignState?.CaseState is { PendingEncounter: not null } caseState && status == "victory")
                    CaseEngine.ResolvePendingEncounter(caseState, "victory");
                _host.Screen = _host.CampaignState?.Phase == "downtime" ? ShellScreen.Hub
                    : _host.CampaignState?.Completed == true ? ShellScreen.Epilogue
                    : ShellScreen.Case;
            }
            else if (_battleReturn == "hub") _host.Screen = ShellScreen.Hub;
            else _host.Screen = ShellScreen.Title;
            Encounter = null;
            _battleMemberIds.Clear();
            if (_host.Screen == ShellScreen.Hub)
                _host.RecoverWipedRetinue();
            _host.OfferSparksSurvival();
        }

        internal void RecordWipeIfNeeded()
        {
            if (Encounter is null || _host.Party is null) return;
            if (Encounter.Status is not ("defeat" or "retreated")) return;
            var fighters = _battleMemberIds.Values.Distinct(StringComparer.Ordinal).ToList();
            if (fighters.Count == 0) return;
            if (fighters.Any(id =>
            {
                var member = _host.Party.MemberById(id);
                return member is not null && member.Snapshot.Wounds > 0 && !member.Snapshot.Dead;
            }))
                return;
            WipeFighterIds.Clear();
            WipeFighterIds.AddRange(fighters);
            PendingWipeRecovery = true;
        }

        public bool EnterPendingEncounter()
        {
            try
            {
                _host.LastError = "";
                var state = _host.RequireCampaign();
                if (state.CaseState?.PendingEncounter is not { } encounter)
                { _host.Fail("no encounter is pending"); return false; }
                StartBattle(_host.MapForEncounter(state.CurrentCaseId, encounter), encounter.AdversaryIds, "case", _host.LastMessage, retryPending: true);
                if (!string.IsNullOrEmpty(_host.LastError) || Encounter is null)
                    return false;
                return true;
            }
            catch (ShellRuleException ex) { _host.Fail(ex.Message); return false; }
            catch (TacticalLoopException ex) { _host.Fail(ex.Message); return false; }
            catch (TacticalGridException ex) { _host.Fail(ex.Message); return false; }
            catch (BestiaryException ex) { _host.Fail(ex.Message); return false; }
        }

        internal bool ExecuteBattle(string actionId, int? x, int? y, string? targetId)
        {
            try
            {
                var encounter = Encounter ?? throw new ShellRuleException("no_encounter", "no encounter");
                StepAiUntilPlayer();
                if (encounter.Status != "active") return FinishBattleIfOver();
                if (encounter.PendingReaction is not null) { _host.Fail("resolve the waiting reaction first"); return false; }
                TacticalLoop.ExecuteAction(encounter, actionId, _host._turnOrder, _host._maps, x, y, targetId);
                RefreshSustainedEffects();
                _pendingBattleAction = "";
                _host.LastError = "";
                _host.LastMessage = Pretty(actionId);
                if (actionId == "end_turn") StepAiUntilPlayer();
                return FinishBattleIfOver() || true;
            }
            catch (ShellRuleException ex) { _host.Fail(ex.Message); return false; }
            catch (TacticalLoopException ex) { _host.Fail(ex.Message); return false; }
            catch (TacticalGridException ex) { _host.Fail(ex.Message); return false; }
            catch (BestiaryException ex) { _host.Fail(ex.Message); return false; }
        }

        internal void StartBattle(string mapId, IReadOnlyList<string> adversaryIds, string returnTo, string intro = "", bool retryPending = false)
        {
            var map = TacticalGrid.GetMap(mapId, _host._maps);
            var combatants = new List<LoopCombatant>();
            _unitNames.Clear();
            var playerSpawns = map.GetProperty("spawns").GetProperty("lanternate").EnumerateArray().ToList();
            var foeSpawns = map.GetProperty("spawns").GetProperty("opposition").EnumerateArray().ToList();
            var partyMembers = (_host.Party?.Members ?? []).Where(member => member.Active && member.Snapshot.Wounds > 0 && !member.Snapshot.Incapacitated).ToList();
            if (partyMembers.Count == 0)
            {
                var anyDead = (_host.Party?.Members ?? []).Any(member => member.Active && member.Snapshot.Dead);
                _host.Fail(anyDead
                    ? "No acolyte can take the grid. Return to the Safe House before the next fight. Downed fighters recover at 1 wound. The Dead stay dead unless a Lantern-Spark is burned."
                    : "No acolyte can take the grid. Return to the Safe House, where the fallen get back up at 1 wound, before the next fight.");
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
                combatant.Conditions.RemoveAll(id => id.StartsWith("sustained_armour_", StringComparison.Ordinal) || id.StartsWith("sustained_veil_", StringComparison.Ordinal));
                combatant.SustainedDefenceBonus = 0;
                if (member is not null) ApplySustainedPowerEffects(combatant, member);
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
            Encounter = TacticalLoop.StartTacticalEncounter(mapId, combatants, _host.Seed + (_host.CampaignState?.ChapterIndex ?? 0) + _battleSerial, _host._turnOrder, _host._maps);
            Encounter.InteractivePlayerReactions = true;
            _battleReturn = returnTo;
            _battleIntro = string.IsNullOrWhiteSpace(intro) ? _host.LastMessage : intro;
            _pendingBattleAction = "";
            _selectedTargetId = null;
            _shellLog.Clear();
            if (!string.IsNullOrWhiteSpace(_battleIntro))
                _shellLog.Add(_battleIntro);
            _host.Screen = ShellScreen.Battle;
            StepAiUntilPlayer();
            _selectedTargetId ??= NearestEnemyId();
            FinishBattleIfOver();
        }

        internal LoopCombatant PlayerCombatant(JsonElement spawn, PartyMember? member, int index)
        {
            var snap = member?.Snapshot ?? new MemberSnapshot { Name = $"Acolyte {index + 1}", Characteristics = CharIds.ToDictionary(id => id, _ => 35), MaxWounds = 10, Wounds = 10 };
            var chars = snap.Characteristics;
            var weapon = _host._loadout.FindWeapon(snap);
            ParseDamage(weapon is { } armed ? armed.GetProperty("damage").GetString() ?? "1d5" : "1d5", out var count, out var sides, out var bonus);
            var rangeBand = weapon is { } ranged ? ranged.GetProperty("range_band").GetString() ?? "melee" : "melee";
            var byLocation = _host.LocationArmourOf(snap);
            foreach (var location in TacticalLoop.HitLocations)
                byLocation.TryAdd(location, snap.ArmourRating);
            return new LoopCombatant
            {
                Id = spawn.GetProperty("id").GetString() ?? $"acolyte_{index + 1}",
                Faction = "lanternate",
                Agility = chars.GetValueOrDefault("agil", 35),
                Melee = chars.GetValueOrDefault("mel", 35),
                Marksmanship = chars.GetValueOrDefault("mrk", 35),
                Tgh = chars.GetValueOrDefault("tgh", 35),
                Wp = chars.GetValueOrDefault("wp", 35),
                Wounds = Math.Max(0, snap.Wounds),
                WoundsMax = Math.Max(1, snap.MaxWounds),
                Fatigue = Math.Max(0, snap.Fatigue),
                Conditions = snap.Conditions.Keys.Where(id => !string.IsNullOrWhiteSpace(id)).Distinct(StringComparer.Ordinal).OrderBy(id => id, StringComparer.Ordinal).ToList(),
                ConditionRounds = snap.Conditions.Where(pair => pair.Value > 0).ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.Ordinal),
                CriticalDamage = Math.Max(0, snap.CriticalDamage),
                MaxCriticalDamage = snap.MaxCriticalDamage > 0 ? snap.MaxCriticalDamage : TacticalLoop.MaxCriticalDamage(),
                Dead = snap.Dead,
                Alive = snap.Wounds > 0 && !snap.Dead,
                Armour = byLocation.GetValueOrDefault("body", snap.ArmourRating),
                ArmourByLocation = byLocation,
                WeaponDamageCount = count,
                WeaponDamageSides = sides,
                WeaponBonus = bonus,
                WeaponPen = weapon is { } armedPen ? armedPen.GetProperty("penetration").GetInt32() : 0,
                WeaponDamageType = CombatDamageType(weapon),
                WeaponRange = RangeForBand(rangeBand),
                WeaponClip = weapon is { } clipWeapon ? CombatClip(clipWeapon) : 0,
                Ammo = StartingAmmo(member, weapon),
                ReloadActions = TalentRules.Owns(snap, _host._gameData, "swift_chamber")
                    ? Math.Max(1, TalentRules.EffectInt(snap, _host._gameData, "reload_actions"))
                    : weapon is { } reloadWeapon ? CombatReloadActions(reloadWeapon) : 2,
                WeaponRofSingle = weapon is { } rofWeapon ? CombatRof(rofWeapon, "single") : 0,
                WeaponRofSemi = weapon is { } semiWeapon ? CombatRof(semiWeapon, "semi") : 0,
                WeaponRofFull = weapon is { } fullWeapon ? CombatRof(fullWeapon, "full") : 0,
                WeaponTraits = weapon is { } traitWeapon ? CombatTraits(traitWeapon) : [],
                Talents = [.. snap.Talents],
                X = spawn.GetProperty("x").GetInt32(),
                Y = spawn.GetProperty("y").GetInt32(),
                Facing = spawn.TryGetProperty("facing", out var facing) ? facing.GetString() ?? "n" : "n",
            };
        }

        internal LoopCombatant FoeCombatant(JsonElement spawn, string templateId, int index)
        {
            var template = Bestiary.GetAdversary(templateId, _host._bestiary);
            var chars = template.Characteristics;
            var weapon = template.Weapons.FirstOrDefault();
            ParseDamage(weapon?.Damage ?? "1d10", out var count, out var sides, out var bonus);
            var range = RangeForBand(weapon?.RangeBand ?? "melee");
            var byLocation = new Dictionary<string, int>(StringComparer.Ordinal);
            if (template.ArmourByLocation.Count > 0)
            {
                foreach (var location in TacticalLoop.HitLocations)
                    byLocation[location] = template.ArmourByLocation.GetValueOrDefault(location);
            }
            else
            {
                byLocation = TacticalLoop.UniformLocationArmour(0);
            }
            var armour = byLocation.GetValueOrDefault("body");
            return new LoopCombatant
            {
                Id = spawn.GetProperty("id").GetString() ?? $"foe_{index + 1}",
                Faction = "opposition",
                Agility = chars.GetValueOrDefault("agil", 30),
                Melee = chars.GetValueOrDefault("mel", 30),
                Marksmanship = chars.GetValueOrDefault("mrk", 25),
                Tgh = chars.GetValueOrDefault("tgh", 30),
                Wp = chars.GetValueOrDefault("wp", 25),
                Wounds = Math.Max(1, template.Wounds),
                WoundsMax = Math.Max(1, template.Wounds),
                Armour = armour,
                ArmourByLocation = byLocation,
                WeaponDamageCount = count,
                WeaponDamageSides = sides,
                WeaponBonus = bonus,
                WeaponPen = weapon?.Penetration ?? 0,
                WeaponDamageType = TacticalLoop.NormalizeDamageType(weapon?.DamageType),
                WeaponRange = range,
                WeaponClip = range > 1 ? 8 : 0,
                Ammo = range > 1 ? 8 : 0,
                ReloadActions = 2,
                WeaponRofSingle = range > 1 ? 1 : 0,
                WeaponRofSemi = 0,
                WeaponRofFull = 0,
                WeaponTraits = weapon?.Traits is { Count: > 0 } foeTraits ? [.. foeTraits] : [],
                AiRole = template.AiRole,
                TemplateId = template.Id,
                X = spawn.GetProperty("x").GetInt32(),
                Y = spawn.GetProperty("y").GetInt32(),
                Facing = spawn.TryGetProperty("facing", out var facing) ? facing.GetString() ?? "s" : "s",
            };
        }

        internal bool FinishBattleIfOver()
        {
            if (Encounter is null) return false;
            if (Encounter.Status is "victory" or "defeat" or "retreated")
            {
                WriteBattleWounds();
                _host.LastMessage = Encounter.Status == "victory"
                    ? "VICTORY — All hostiles neutralized!"
                    : "DEFEAT — Fall back to the Safe House";
                return true;
            }
            return false;
        }

        internal bool TargetIsLivingFoe(string? unitId)
        {
            if (Encounter is null || string.IsNullOrEmpty(unitId)) return false;
            if (!Encounter.Combatants.TryGetValue(unitId, out var combatant)) return false;
            if (!combatant.Alive || combatant.Wounds <= 0) return false;
            var current = TacticalLoop.CurrentCombatant(Encounter);
            return current is null || combatant.Faction != current.Faction;
        }

        internal string? NearestEnemyId()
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

        internal (int X, int Y)? BestCoverStep(string unitId)
        {
            if (Encounter is null) return null;
            var actor = Encounter.Combatants.GetValueOrDefault(unitId);
            if (actor is null || !actor.Alive || actor.Wounds <= 0) return null;
            var budget = MoveBudget(actor, "half_move");
            var tiles = TacticalGrid.ReachableTiles(Encounter.Board, unitId, _host._maps, budget)
                .Where(t => t.Cost > 0 && Encounter.Board.Tiles[t.Y][t.X] is "low_cover" or "high_cover")
                .OrderBy(t => t.Cost).ThenBy(t => t.Y).ThenBy(t => t.X)
                .ToList();
            if (tiles.Count == 0) return null;
            return (tiles[0].X, tiles[0].Y);
        }

        internal (int X, int Y)? BestStepToward(string unitId, int destX, int destY)
        {
            if (Encounter is null) return null;
            var actor = Encounter.Combatants.GetValueOrDefault(unitId);
            if (actor is null || !actor.Alive || actor.Wounds <= 0) return null;
            var budget = MoveBudget(actor, "half_move");
            var tiles = TacticalGrid.ReachableTiles(Encounter.Board, unitId, _host._maps, budget)
                .Where(t => t.Cost > 0)
                .OrderBy(t => TacticalGrid.ChebyshevDistance(t.X, t.Y, destX, destY))
                .ThenBy(t => t.Y).ThenBy(t => t.X)
                .ToList();
            if (tiles.Count == 0) return null;
            return (tiles[0].X, tiles[0].Y);
        }

        internal Dictionary<string, string> Callsigns(TacticalEncounterState encounter)
        {
            var map = new Dictionary<string, string>(StringComparer.Ordinal);
            var allyIndex = 1;
            var foeIndex = 0;
            var leadId = _leadUnitId;
            if (string.IsNullOrEmpty(leadId))
            {
                leadId = encounter.Combatants.Values
                    .Where(c => TacticalLoop.IsPlayerFaction(c.Faction, _host._turnOrder))
                    .Select(c => c.Id)
                    .FirstOrDefault() ?? "";
            }
            foreach (var id in encounter.InitiativeOrder.Concat(encounter.Combatants.Keys).Distinct(StringComparer.Ordinal))
            {
                if (!encounter.Combatants.TryGetValue(id, out var combatant) || map.ContainsKey(id))
                    continue;
                if (TacticalLoop.IsPlayerFaction(combatant.Faction, _host._turnOrder))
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

        internal string UnitName(LoopCombatant combatant) =>
            _unitNames.GetValueOrDefault(combatant.Id, string.IsNullOrEmpty(combatant.TemplateId) ? combatant.Id : Pretty(combatant.TemplateId));

        internal string FoeName(string templateId)
        {
            try { return Bestiary.GetAdversary(templateId, _host._bestiary).Name; }
            catch (BestiaryException) { return Pretty(templateId); }
        }

        internal static (string Kind, int Ap) CoverInfo(string terrain) => terrain switch
        {
            "high_cover" => ("High Cover", 4),
            "low_cover" => ("Low Cover", 2),
            "impassable" => ("Wall", 0),
            "difficult" => ("Difficult", 0),
            "hazard" => ("Hazard", 0),
            _ => ("Open", 0),
        };

        internal static string TileTooltip(ShellTile tile, bool reachable)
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

        internal List<string> CurrentTurnLog(TacticalEncounterState encounter, Dictionary<string, string> callsigns)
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

        internal static List<string> NewestActionBlocksFirst(List<string> lines)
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

        internal static bool StartsActionBlock(string line) =>
            line.Contains(" uses ", StringComparison.Ordinal)
            || line.Contains(" moves to ", StringComparison.Ordinal)
            || line.Contains(" disengages to ", StringComparison.Ordinal)
            || line.StartsWith("The fight begins", StringComparison.Ordinal);

        internal string FormatLog(TacticalEncounterState encounter, Dictionary<string, string> callsigns, Dictionary<string, object?> entry)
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
                    var actionLabel = action is "standard_attack" ? "Attack"
                        : action is "semi_burst" ? "Volley"
                        : action is "full_burst" ? "Sweep"
                        : action is "clear_jam" ? "Clear Jam"
                        : Pretty(action);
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
                    var armour = entry.ContainsKey("location_ap") ? LogInt(entry, "location_ap") : LogInt(entry, "armour");
                    var soak = LogInt(entry, "soak");
                    var why = AttackWhy(entry, hit);
                    if (LogBool(entry, "jammed"))
                        return $"{Tag(attacker)} {kind} {Tag(defender)} with {weapon} — JAMMED. Clear Jam before firing again.";
                    if (!hit)
                        return $"{Tag(attacker)} {kind} {Tag(defender)} with {weapon} — MISS{why}.";
                    var raw = LogInt(entry, "damage_roll");
                    if (raw <= 0) raw = damage + soak;
                    var locationId = Convert.ToString(entry.GetValueOrDefault("hit_location")) ?? "";
                    var locationName = string.IsNullOrEmpty(locationId) ? "" : Pretty(locationId);
                    var locationBit = string.IsNullOrEmpty(locationName) ? "" : $" to the {locationName}";
                    var armourBit = string.IsNullOrEmpty(locationName)
                        ? $"armour {armour}"
                        : $"armour {armour} on {locationName}";
                    var mitigation = $" Rolled {raw} damage before soak; soak {soak} (Toughness, {armourBit}, cover {cover}); {damage} wounds after soak.";
                    var hits = LogInt(entry, "hits");
                    var burstBit = hits > 1 ? $" {hits} hits" : "";
                    var extra = BurstDetailText(entry);
                    var critical = CriticalInjuryText(entry);
                    return $"{Tag(attacker)} {kind} {Tag(defender)} with {weapon} — HIT{why}{locationBit}{burstBit}!{mitigation}{extra}{critical} {wounds}/{maxWounds} Wounds left.";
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
                    var damage = LogInt(entry, "damage");
                    return $"{Tag(unitId)} is caught in a hazard for {damage} damage.";
                }
                case "condition_tick":
                {
                    var unitId = Convert.ToString(entry.GetValueOrDefault("unit_id"));
                    var condition = Pretty(Convert.ToString(entry.GetValueOrDefault("condition")) ?? "condition");
                    return $"{Tag(unitId)} suffers {condition}.";
                }
                case "clear_jam":
                {
                    var unitId = Convert.ToString(entry.GetValueOrDefault("unit_id"));
                    return $"{Tag(unitId)} clears a weapon jam.";
                }
                case "power":
                {
                    var unitId = Convert.ToString(entry.GetValueOrDefault("unit_id"));
                    var targetId = Convert.ToString(entry.GetValueOrDefault("target_id"));
                    var hit = entry.GetValueOrDefault("hit") is true;
                    var damage = LogInt(entry, "damage_dealt");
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

        internal static void ParseDamage(string expression, out int count, out int sides, out int bonus)
        {
            count = 1;
            sides = 10;
            bonus = 0;
            var match = Regex.Match(expression ?? "", @"(\d*)d(\d+)([+-]\d+)?", RegexOptions.IgnoreCase);
            if (!match.Success) return;
            if (match.Groups[1].Success && match.Groups[1].Value.Length > 0)
                count = Math.Max(1, int.Parse(match.Groups[1].Value));
            sides = int.Parse(match.Groups[2].Value);
            if (match.Groups[3].Success) bonus = int.Parse(match.Groups[3].Value);
        }

        internal static int MoveBudget(LoopCombatant combatant, string action)
        {
            var half = Math.Max(1, Dice.CharacteristicBonus(combatant.Agility));
            return action == "full_move" ? half * 2 : half;
        }

        internal void WriteBattleWounds()
        {
            RefreshSustainedEffects();
            if (Encounter is null || _host.Party is null) return;
            foreach (var combatant in Encounter.Combatants.Values.Where(c => TacticalLoop.IsPlayerFaction(c.Faction, _host._turnOrder)))
            {
                if (!_battleMemberIds.TryGetValue(combatant.Id, out var memberId)) continue;
                var member = _host.Party.MemberById(memberId);
                if (member is null) continue;
                member.Snapshot.Wounds = Math.Max(0, combatant.Wounds);
                if (combatant.MaxCriticalDamage > 0)
                    member.Snapshot.MaxCriticalDamage = combatant.MaxCriticalDamage;
                member.Snapshot.CriticalDamage = combatant.Dead
                    ? Math.Max(combatant.CriticalDamage, member.Snapshot.MaxCriticalDamage)
                    : Math.Max(0, combatant.CriticalDamage);
                member.Snapshot.Fatigue = Math.Max(0, combatant.Fatigue);
                Conditions.EnsureConditionState(member.Snapshot);
                member.Snapshot.Conditions.Clear();
                foreach (var conditionId in combatant.Conditions)
                {
                    if (string.IsNullOrWhiteSpace(conditionId) || conditionId == "downed") continue;
                    member.Snapshot.Conditions[conditionId] = Math.Max(1, combatant.ConditionRounds.GetValueOrDefault(conditionId));
                }
                _clipAmmo[memberId] = Math.Max(0, combatant.Ammo);
            }
        }

        internal void RemapBattleMembers(Dictionary<string, object?>? shellBlob = null)
        {
            _battleMemberIds.Clear();
            if (Encounter is null || _host.Party is null) return;
            _unitNames.Clear();
            _leadUnitId = "";
            if (shellBlob?.GetValueOrDefault("battle_member_ids") is Dictionary<string, object?> savedMap)
            {
                foreach (var pair in savedMap)
                {
                    var memberId = Convert.ToString(pair.Value) ?? "";
                    if (string.IsNullOrEmpty(memberId) || _host.Party.MemberById(memberId) is not { } mapped) continue;
                    _battleMemberIds[pair.Key] = memberId;
                    _unitNames[pair.Key] = mapped.Name;
                    if (string.IsNullOrEmpty(_leadUnitId)) _leadUnitId = pair.Key;
                }
            }
            if (_battleMemberIds.Count == 0)
            {
                var players = Encounter.Combatants.Values.Where(c => TacticalLoop.IsPlayerFaction(c.Faction, _host._turnOrder)).ToList();
                var roster = _host.Party.Members.Where(member => member.Active).ToList();
                if (roster.Count == 0) roster = _host.Party.Members;
                for (var i = 0; i < players.Count && i < roster.Count; i++)
                {
                    _battleMemberIds[players[i].Id] = roster[i].Id;
                    _unitNames[players[i].Id] = roster[i].Name;
                    if (i == 0) _leadUnitId = players[i].Id;
                }
            }
            foreach (var combatant in Encounter.Combatants.Values.Where(c => !TacticalLoop.IsPlayerFaction(c.Faction, _host._turnOrder)))
                _unitNames[combatant.Id] = string.IsNullOrEmpty(combatant.TemplateId) ? combatant.Id : FoeName(combatant.TemplateId);
        }

        internal int RangeForBand(string band)
        {
            if (band == "melee") return 1;
            foreach (var entry in _host._maps.GetProperty("range_bands").EnumerateArray())
            {
                var id = entry.GetProperty("id").GetString();
                if (id == band || (band == "normal" && id == "standard"))
                    return entry.GetProperty("max_distance").GetInt32();
            }
            return band == "short" ? 6 : band == "long" ? 24 : 12;
        }

        public bool ResolveReaction(string choice)
        {
            try
            {
                var encounter = Encounter ?? throw new ShellRuleException("no_encounter", "no encounter");
                if (encounter.PendingReaction is null) { _host.Fail("no reaction is waiting"); return false; }
                TacticalLoop.ResolvePendingReaction(encounter, choice, _host._turnOrder);
                RefreshSustainedEffects();
                _host.LastError = "";
                _host.LastMessage = choice == "take_hit" ? "You take the hit." : Pretty(choice);
                StepAiUntilPlayer();
                return FinishBattleIfOver() || true;
            }
            catch (ShellRuleException ex) { _host.Fail(ex.Message); return false; }
            catch (TacticalLoopException ex) { _host.Fail(ex.Message); return false; }
            catch (TacticalGridException ex) { _host.Fail(ex.Message); return false; }
            catch (BestiaryException ex) { _host.Fail(ex.Message); return false; }
        }

        internal void AutoResolveReaction()
        {
            var encounter = Encounter;
            if (encounter?.PendingReaction is null) return;
            var kind = encounter.PendingReaction.Kind;
            ResolveReaction(kind == "melee" ? "parry" : "dodge");
        }

        internal string ActionBudgetText(LoopCombatant? current)
        {
            if (current is null) return "";
            var halves = current.HalfActionsLeft;
            var full = halves >= 2 ? "or 1 Full" : "no Full Action left";
            var reaction = current.ReactionAvailable ? "Ready" : "Spent";
            return $"Actions left: {halves} Half ({full}) | Reaction: {reaction}";
        }

        internal List<ShellBattleAction> BattleActions(BattleView view, LoopCombatant? current)
        {
            var halves = current?.HalfActionsLeft ?? 0;
            var player = view.PlayerTurn && !view.PendingReaction && view.Status == "active";
            ShellBattleAction Make(string id, string label, string cost, int need, string blocked)
            {
                var emptyClip = id is "attack" or "semi_burst" or "full_burst" && current is { WeaponSpent: true, WeaponRange: > 1 };
                var jammed = id is "attack" or "semi_burst" or "full_burst" && current is { Jammed: true, WeaponRange: > 1 };
                var noMagazine = id == "reload" && current is { WeaponRange: <= 1 };
                var noSemi = id == "semi_burst" && current is not null && current.WeaponRofSemi <= 0;
                var noFull = id == "full_burst" && current is not null && current.WeaponRofFull <= 0;
                var noTarget = id is "attack" or "semi_burst" or "full_burst" && current is not null && !HasAttackableTarget(current, id is "semi_burst" or "full_burst");
                var cannotMove = id is "half_move" or "full_move" or "disengage" && current is not null && !TacticalLoop.CanMove(current, _host._turnOrder);
                var enabled = player && halves >= need && !emptyClip && !jammed && !noMagazine && !noSemi && !noFull && !noTarget && !cannotMove
                    && (id != "clear_jam" || current is { Jammed: true });
                var reason = enabled ? ""
                    : !player ? "not your turn"
                    : jammed ? "weapon jammed — Clear Jam first"
                    : emptyClip ? blocked
                    : noMagazine ? "weapon has no magazine"
                    : noSemi || noFull ? "weapon cannot use that firing mode"
                    : noTarget ? "no hostile is in range"
                    : cannotMove ? "cannot move"
                    : id == "clear_jam" && current is not { Jammed: true } ? "weapon is not jammed"
                    : id == "clear_jam" && halves < need ? "no actions left"
                    : halves < need ? blocked : "";
                return new ShellBattleAction
                {
                    Id = id,
                    Label = $"{label} [{cost}]",
                    Cost = cost,
                    Enabled = enabled,
                    Reason = reason,
                };
            }
            var attackLabel = current is { Jammed: true, WeaponRange: > 1 } ? "Attack (clear jam first)"
                : current is { WeaponSpent: true, WeaponRange: > 1 } ? "Attack (reload first)"
                : "Attack";
            var attackBlock = current is { Jammed: true, WeaponRange: > 1 } ? "weapon jammed — Clear Jam first"
                : current is { WeaponSpent: true, WeaponRange: > 1 } ? "clip empty — Reload first"
                : "needs 1 Half Action";
            IEnumerable<ShellBattleAction> SustainActions(LoopCombatant? actor, bool playerTurn)
            {
                if (actor is null || !_battleMemberIds.TryGetValue(actor.Id, out var memberId))
                    yield break;
                var member = _host.Party?.MemberById(memberId);
                if (member is null) yield break;
                foreach (var powerId in member.Snapshot.SustainedPowers)
                {
                    yield return new ShellBattleAction
                    {
                        Id = "end_sustain:" + powerId,
                        Label = "Drop " + PowerLabel(powerId),
                        Cost = "Free",
                        Enabled = playerTurn,
                        Reason = playerTurn ? "" : "not your turn",
                    };
                }
            }

            IEnumerable<ShellBattleAction> PowerActions(LoopCombatant? actor, bool playerTurn, int halfActions)
            {
                if (actor is null || !_battleMemberIds.TryGetValue(actor.Id, out var memberId))
                    yield break;
                var member = _host.Party?.MemberById(memberId);
                if (member is null || member.Snapshot.KnownPowers.Count == 0)
                    yield break;
                foreach (var powerId in member.Snapshot.KnownPowers)
                {
                    if (!TryPower(powerId, out var power)) continue;
                    var full = power.GetProperty("action_cost").GetString() == "full";
                    var cost = full ? 2 : 1;
                    var enabled = playerTurn && halfActions >= cost;
                    var name = power.GetProperty("name").GetString() ?? powerId;
                    yield return new ShellBattleAction
                    {
                        Id = "use_power:" + powerId,
                        Label = "Focus " + name + (full ? " [Full]" : " [Half]"),
                        Cost = full ? "Full" : "Half",
                        Enabled = enabled,
                        Reason = enabled ? "" : !playerTurn ? "not your turn" : full ? "needs 1 Full Action" : "needs 1 Half Action",
                    };
                }
            }
            return
            [
                Make("attack", attackLabel, "Half", 1, attackBlock),
                Make("semi_burst", "Volley", "Half", 1, attackBlock),
                Make("full_burst", "Sweep", "Full", 2, current is { Jammed: true, WeaponRange: > 1 } ? "weapon jammed — Clear Jam first" : current is { WeaponSpent: true, WeaponRange: > 1 } ? "clip empty — Reload first" : "needs 1 Full Action"),
                Make("clear_jam", "Clear Jam", "Half", 1, "needs 1 Half Action"),
                Make("aim", "Aim", "Half", 1, "needs 1 Half Action"),
                Make("half_move", "Half Move", "Half", 1, "needs 1 Half Action"),
                Make("full_move", "Full Move", "Full", 2, "needs 1 Full Action"),
                Make("reload", "Reload", current is not null && TacticalLoop.ReloadCost(current) == 1 ? "Half" : "Full", current is not null ? TacticalLoop.ReloadCost(current) : 2, current is not null && TacticalLoop.ReloadCost(current) == 1 ? "needs 1 Half Action" : "needs 1 Full Action"),
                Make("stance", "Stance", "Full", 2, "needs 1 Full Action"),
                Make("disengage", "Disengage", "Half", 1, "needs 1 Half Action"),
                ..PowerActions(current, player, halves),
                ..SustainActions(current, player),
                Make("end_turn", "End Turn", "Free", 0, ""),
            ];
        }

        internal static string PendingKind(TacticalEncounterState encounter)
        {
            if (encounter.PendingReaction is null) return "";
            return encounter.PendingReaction.Kind;
        }

        internal string ReactionPromptText(TacticalEncounterState encounter)
        {
            if (encounter.PendingReaction is null) return "";
            var attacker = encounter.PendingReaction.AttackerId;
            var defender = encounter.PendingReaction.DefenderId;
            var callsigns = Callsigns(encounter);
            var atk = attacker is not null && encounter.Combatants.TryGetValue(attacker, out var ac) ? $"{callsigns.GetValueOrDefault(attacker, attacker)} ({UnitName(ac)})" : "A hostile";
            var def = defender is not null && encounter.Combatants.TryGetValue(defender, out var dc) ? $"{callsigns.GetValueOrDefault(defender, defender)} ({UnitName(dc)})" : "you";
            return $"{atk} hits {def}. Choose a Reaction.";
        }

        internal string CurrentLoadoutSummary(LoopCombatant? current, LoopCombatant? ammoSource = null)
        {
            string summary;
            if (current is null || !_battleMemberIds.TryGetValue(current.Id, out var memberId))
                summary = _host._loadout.LeadLoadoutSummary();
            else
            {
                var member = _host.Party?.MemberById(memberId);
                summary = member is null ? _host._loadout.LeadLoadoutSummary() : _host._loadout.LoadoutSummary(member.Snapshot);
            }
            var unit = ammoSource ?? current;
            if (unit is not null && unit.WeaponRange > 1 && unit.WeaponClip > 0)
                summary += $"  ·  Ammo: {unit.Ammo}/{unit.WeaponClip}";
            if (unit is { Jammed: true })
                summary += "  ·  JAMMED";
            return summary;
        }

        internal string WeaponNameFor(TacticalEncounterState encounter, string? unitId)
        {
            if (unitId is null || !encounter.Combatants.TryGetValue(unitId, out var combatant)) return "a weapon";
            if (_battleMemberIds.TryGetValue(unitId, out var memberId) && _host.Party?.MemberById(memberId) is { } member)
            {
                var weapon = _host._loadout.FindWeapon(member.Snapshot);
                if (weapon is { } armed) return armed.GetProperty("name").GetString() ?? "a weapon";
            }
            if (!string.IsNullOrEmpty(combatant.TemplateId))
            {
                try { return Bestiary.GetAdversary(combatant.TemplateId, _host._bestiary).Weapons.FirstOrDefault()?.Name ?? "a weapon"; }
                catch (BestiaryException) { return "a weapon"; }
            }
            return combatant.WeaponRange <= 1 ? "a blade" : "a firearm";
        }

        internal static int LogInt(Dictionary<string, object?> entry, string key)
        {
            var value = entry.GetValueOrDefault(key);
            if (value is JsonElement el) return el.ValueKind == JsonValueKind.Number ? el.GetInt32() : 0;
            try { return Convert.ToInt32(value ?? 0); }
            catch (FormatException) { return 0; }
            catch (InvalidCastException) { return 0; }
            catch (OverflowException) { return 0; }
        }

        internal static bool LogBool(Dictionary<string, object?> entry, string key)
        {
            var value = entry.GetValueOrDefault(key);
            if (value is JsonElement el) return el.ValueKind == JsonValueKind.True;
            return value is true;
        }

        internal static int CombatClip(JsonElement weapon) => weapon.TryGetProperty("clip", out var clip) && clip.ValueKind == JsonValueKind.Number ? clip.GetInt32() : 0;

        internal static int CombatRof(JsonElement weapon, string mode)
        {
            if (weapon.TryGetProperty("rof", out var rof) && rof.ValueKind == JsonValueKind.Object
                && rof.TryGetProperty(mode, out var value) && value.ValueKind == JsonValueKind.Number)
                return value.GetInt32();
            return mode == "single" ? 1 : 0;
        }

        internal static string CombatDamageType(JsonElement? weapon)
        {
            if (weapon is { } armed && armed.TryGetProperty("damage_type", out var value) && value.ValueKind == JsonValueKind.String)
                return TacticalLoop.NormalizeDamageType(value.GetString());
            return TacticalLoop.DefaultDamageType;
        }

        internal static List<string> CombatTraits(JsonElement weapon)
        {
            if (!weapon.TryGetProperty("traits", out var traits) || traits.ValueKind != JsonValueKind.Array)
                return [];
            return traits.EnumerateArray().Select(v => v.GetString() ?? "").Where(v => v.Length > 0).ToList();
        }

        internal static string BurstDetailText(Dictionary<string, object?> entry)
        {
            if (entry.GetValueOrDefault("hit_details") is not System.Collections.IEnumerable details)
                return "";
            var primaryId = Convert.ToString(entry.GetValueOrDefault("defender_id")) ?? "";
            var bits = new List<string>();
            foreach (var item in details)
            {
                if (item is Dictionary<string, object?> row)
                {
                    var location = Pretty(Convert.ToString(row.GetValueOrDefault("location")) ?? "");
                    // A Sweep can spill extra hits onto adjacent foes; name
                    // the struck unit so the log shows every target hit.
                    // Primary-target hits stay unprefixed, as before.
                    var targetId = Convert.ToString(row.GetValueOrDefault("target_id")) ?? "";
                    bits.Add(string.IsNullOrEmpty(targetId) || targetId == primaryId
                        ? $"{location} {LogInt(row, "damage_dealt")}"
                        : $"{targetId}: {location} {LogInt(row, "damage_dealt")}");
                }
            }
            return bits.Count > 1 ? " Hits: " + string.Join("; ", bits) + "." : "";
        }

        internal static string CriticalInjuryText(Dictionary<string, object?> entry)
        {
            if (entry.GetValueOrDefault("critical_injuries") is not System.Collections.IEnumerable injuries)
                return "";
            var bits = new List<string>();
            foreach (var item in injuries)
            {
                if (item is Dictionary<string, object?> row)
                {
                    var bandLabel = Convert.ToString(row.GetValueOrDefault("band_label")) ?? "";
                    var location = Pretty(Convert.ToString(row.GetValueOrDefault("location")) ?? "");
                    var description = Convert.ToString(row.GetValueOrDefault("description")) ?? "";
                    var rider = Convert.ToString(row.GetValueOrDefault("rider")) ?? "";
                    var parts = new List<string>();
                    if (!string.IsNullOrWhiteSpace(bandLabel))
                        parts.Add(string.IsNullOrWhiteSpace(location) ? bandLabel : $"{bandLabel} ({location})");
                    else if (!string.IsNullOrWhiteSpace(location))
                        parts.Add(location);
                    if (!string.IsNullOrWhiteSpace(description))
                        parts.Add(description);
                    if (!string.IsNullOrWhiteSpace(rider))
                        parts.Add("Also: " + Pretty(rider) + ".");
                    if (row.GetValueOrDefault("fatal") is true || row.GetValueOrDefault("instant_death") is true)
                        parts.Add("The injury is fatal.");
                    if (parts.Count > 0)
                        bits.Add(string.Join(" ", parts));
                }
            }
            return bits.Count == 0 ? "" : " Wound Severity — " + string.Join(" ", bits);
        }

        internal static int CombatReloadActions(JsonElement weapon) => weapon.TryGetProperty("reload_actions", out var reload) && reload.ValueKind == JsonValueKind.Number
            ? Math.Max(1, reload.GetInt32()) : 2;

        internal static string AttackWhy(Dictionary<string, object?> entry, bool hit)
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

        internal int StartingAmmo(PartyMember? member, JsonElement? weapon)
        {
            var clip = weapon is { } armed ? CombatClip(armed) : 0;
            if (member is null || clip <= 0) return clip;
            if (_clipAmmo.TryGetValue(member.Id, out var remaining))
                return Math.Clamp(remaining, 0, clip);
            return clip;
        }

        internal void RestoreClipAmmo(Dictionary<string, object?>? shellBlob)
        {
            _clipAmmo.Clear();
            if (shellBlob?.GetValueOrDefault("clip_ammo") is Dictionary<string, object?> saved)
            {
                foreach (var pair in saved)
                    _clipAmmo[pair.Key] = Convert.ToInt32(pair.Value ?? 0);
            }
        }
    }
}

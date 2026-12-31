using Godot;
using VesperInquest.Core;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

public partial class Game2D : Node2D
{
    bool _powerPickerOpen;
    public bool PowerPickerOpen => _powerPickerOpen;

    Dictionary<string, string> UnitStatus()
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        if (_shell.Encounter is null) return result;
        foreach (var combatant in _shell.Encounter.Combatants.Values)
        {
            var bits = new List<string>();
            if (combatant.Conditions.Contains("stunned")) bits.Add("Stunned");
            if (combatant.Fatigue > 0 || combatant.Conditions.Contains("fatigued")) bits.Add("Fatigue");
            if (combatant.Conditions.Contains("bleeding")) bits.Add("Blood Loss");
            if (combatant.Conditions.Contains("prone")) bits.Add("Prone");
            if (combatant.Conditions.Contains("downed") || combatant.Wounds <= 0) bits.Add("Downed");
            if (combatant.Jammed) bits.Add("Jammed");
            if (bits.Count > 0) result[combatant.Id] = string.Join(", ", bits);
        }
        return result;
    }

    public void ClickTarget(string unitId)
    {
        _shell.SelectTarget(unitId);
        var pending = _shell.Battle().PendingAction;
        if (pending.StartsWith("use_power:", StringComparison.Ordinal))
            _shell.UsePower(pending["use_power:".Length..], unitId);
        else if (_shell.Screen == ShellScreen.Battle
            && BattleTargetClick.ShouldAttack(_shell.Battle(), _shell.AttackableEnemyIds(), unitId))
            _shell.Attack(unitId);
        Render();
    }

    string? AttackTarget()
    {
        var attackable = _shell.AttackableEnemyIds();
        if (attackable.Count == 0) return null;
        var selected = _shell.SelectedTargetId;
        return selected is not null && attackable.Contains(selected) ? selected : attackable[0];
    }

    bool CanFieldAcolyte() =>
        _shell.Party?.Members.Any(member => member.Active && member.Snapshot.Wounds > 0 && !member.Snapshot.Incapacitated) == true;

    string ConfrontationLabel() =>
        CanFieldAcolyte() ? "Enter the confrontation" : "Retinue down: recover at the Safe House";

    public void PressHotbar(string actionId)
    {
        switch (actionId)
        {
            case "attack":
            {
                var target = AttackTarget();
                if (target is not null)
                    _shell.Attack(target);
                else
                    _shell.Attack();
                break;
            }
            case "semi_burst":
                _shell.SemiBurst(_shell.SelectedTargetId);
                break;
            case "full_burst":
                _shell.FullBurst(_shell.SelectedTargetId);
                break;
            case "aim":
                _shell.Aim();
                break;
            case "reload":
                _shell.Reload();
                break;
            case "clear_jam":
                _shell.ClearJam();
                break;
            case "stance":
            case "overwatch":
                _shell.DefensiveStance();
                break;
            case "disengage":
                _shell.BeginPendingAction("disengage");
                break;
            case "use_power":
                _shell.UsePower();
                break;
            case "focus_power":
                _powerPickerOpen = !_powerPickerOpen;
                break;
            case "cancel_power_picker":
                _powerPickerOpen = false;
                break;
            default:
                if (actionId.StartsWith("use_power:", StringComparison.Ordinal))
                {
                    _powerPickerOpen = false;
                    _shell.BeginPendingAction(actionId);
                }
                else if (actionId.StartsWith("end_sustain:", StringComparison.Ordinal))
                    _shell.EndSustainedPower(actionId["end_sustain:".Length..]);
                break;
            case "end_turn":
                _shell.EndTurn();
                break;
        }
        Render();
    }

    public void ResolveBoardReaction(string choice)
    {
        _shell.ResolveReaction(choice);
        Render();
    }

    void OnBoardTile(int x, int y)
    {
        if (_hud.TransitionVisible) return;
        if (_shell.Screen != ShellScreen.Battle)
        {
            OnExploreTile(x, y);
            return;
        }
        var battle = _shell.Battle();
        if (battle.PendingReaction || battle.Status != "active") return;
        var tile = battle.Tiles.FirstOrDefault(t => t.X == x && t.Y == y);
        var reachable = _shell.ReachableMoveTiles();
        if (battle.PendingAction == "disengage")
        {
            if (reachable.Any(t => t.X == x && t.Y == y))
                _shell.Disengage(x, y);
            Render();
            return;
        }
        if (tile?.IsFoe == true && tile.UnitId is string foe)
        {
            ClickTarget(foe);
            return;
        }
        if (battle.PendingAction is "attack" or "semi_burst" or "full_burst")
            return;
        if (reachable.Any(t => t.X == x && t.Y == y))
            _shell.TryMoveTo(x, y);
        else if (battle.PendingAction is not ("half_move" or "full_move" or "disengage"))
            _shell.ClickTile(x, y);
        Render();
    }

    void ShowCombatTransition()
    {
        var battleReady = _shell.Case();
        var names = string.Join(", ", RetinueRows().Select((row, i) => (i == 0 ? "YOU" : i.ToString()) + " " + row.Name));
        var narrative = string.IsNullOrEmpty(battleReady.OutcomeNarrative) ? battleReady.Prose : battleReady.OutcomeNarrative;
        _hud.Visible = true;
        _hud.SetExplorationChrome(true);
        _hud.ClearBattleResult();
        var canField = CanFieldAcolyte();
        if (!canField)
            narrative = string.IsNullOrEmpty(narrative)
                ? "Return to the Safe House to recover."
                : narrative + "\n\nReturn to the Safe House to recover.";
        _hud.ShowTransition(
            narrative,
            "Defeat all hostile combatants",
            names,
            "Half cover · Full cover · Wall · Open ground",
            "Retinue: " + names,
            ConfrontationLabel(),
            canField);
        _combatArmed = true;
    }

    void MaybeShowBattleIntro()
    {
        var view = _shell.Battle();
        var introKey = view.MapId + ":" + _battleSerial;
        if (_battleIntroKey != introKey)
        {
            _battleIntroKey = introKey;
            _battleIntroConfirmed = false;
        }
        if (_battleIntroConfirmed)
        {
            _hud.HideTransition();
            return;
        }
        var callsigns = string.Join(", ", view.Roster.Select(row => $"{row.Callsign} {row.Name}"));
        var legend = view.Legend.Count == 0 ? "Half cover · Full cover · Wall" : string.Join(" · ", view.Legend);
        var roster = string.Join(" · ", view.Roster.Select(row => $"{row.Callsign} {row.Wounds}/{row.MaxWounds}"));
        _hud.ShowTransition(
            string.IsNullOrEmpty(view.Intro) ? "The retinue takes the grid." : view.Intro,
            view.Objective,
            callsigns,
            legend,
            roster);
    }

    void EnterArmedCombat()
    {
        if (_shell.Screen == ShellScreen.Battle)
        {
            _battleIntroConfirmed = true;
            _hud.HideTransition();
            Render();
            return;
        }
        _hud.HideTransition();
        _combatArmed = false;
        _shell.EnterPendingEncounter();
        Render();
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
        var board = IsoBoardView.FromBattle(view, _shell.ReachableMoveTiles(), _shell.AttackableEnemyIds(), _shell.UnitAmmo(), _hoverX, _hoverY);
        var hoverTile = _hoverX is int hx && _hoverY is int hy ? board.TileAt(hx, hy) : null;
        _board.Bind(board);
        _board.SetHover(_hoverX, _hoverY);
        _hud.Bind(view, hoverTile?.HoverText ?? _board.HoverText, UnitStatus());
        _hud.ShowPowerPicker(_powerPickerOpen ? view.Actions.Where(action => action.Id.StartsWith("use_power:", StringComparison.Ordinal)).ToList() : []);
        _camera.SetBoard(view.Width, view.Height);
        var key = $"{view.CurrentUnitId}:{view.Round}:{view.Status}";
        if (key != _lastBoardKey)
        {
            _lastBoardKey = key;
            var focus = view.Tiles.FirstOrDefault(t => t.UnitId == view.CurrentUnitId)
                ?? view.Tiles.FirstOrDefault(t => t.IsAlly);
            if (focus is not null)
                _camera.FocusTile(focus.X, focus.Y);
        }
    }
}

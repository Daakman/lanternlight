using Godot;
using VesperInquest.Core;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

public partial class Game2D : Node2D
{
    void RenderExploration()
    {
        var retinue = RetinueRows();
        IsoRoomView view;
        CaseView? caseView = null;
        if (_shell.Screen == ShellScreen.Hub || _exploreSafehouse)
        {
            var room = IsoRoomCatalog.Resolve(_isoRooms, null, null, "Safe House", safehouse: true);
            view = IsoRoomCatalog.BuildSafehouseView(room, SafehouseRetinueRows());
        }
        else if (_shell.CampaignState?.CurrentCaseId is string caseId && _shell.CampaignState.CaseState is not null)
        {
            caseView = _shell.Case();
            var sceneId = caseView.SceneId;
            var title = caseView.SceneTitle;
            var room = IsoRoomCatalog.Resolve(_isoRooms, caseId, sceneId, title, safehouse: false);
            var choices = caseView.Choices.Select(choice => new IsoRoomChoice
            {
                Id = choice.Id,
                Label = choice.Label,
                Travels = choice.Travels,
                Destination = choice.Destination,
                IsReroll = choice.IsReroll,
            }).ToList();
            if (caseView.Choices.Count == 0 && !caseView.PendingEncounter)
            {
                choices.Add(new IsoRoomChoice
                {
                    Id = "continue_from_case",
                    Label = "Continue",
                });
            }
            view = IsoRoomCatalog.BuildCaseView(room, retinue, choices, caseView.InDialogue ? caseView.DialogueNpc : null);
        }
        else
        {
            var room = IsoRoomCatalog.Resolve(_isoRooms, null, null, "Safe House", safehouse: true);
            view = IsoRoomCatalog.BuildSafehouseView(room, SafehouseRetinueRows());
        }
        SyncExploreActors(view);
        _explore.SelectedActorId = _walkerId;
        _explore.Bind(view);
        ApplyWalkVisual();
        _explore.SetHover(_hoverX, _hoverY);
        _camera.SetBoard(view.Width, view.Height);
        var focus = view.Actors.FirstOrDefault(actor => actor.Kind == "retinue") ?? view.Actors.FirstOrDefault();
        if (focus is not null)
            // Instant, not a lerp: exploration renders are discrete, and a
            // drifting camera moves label plates between the rect capture
            // and the pixel check that verifies them.
            _camera.FocusTile(focus.X, focus.Y, instant: true);
        FillExplorationHud(view, caseView);
        _explore.SetDrawerAvoid(_exploreHud.OutcomeVisible ? _exploreHud.OutcomeRect : null);
        if (caseView is { PendingEncounter: true })
            ShowCombatTransition();
        else
            _hud.HideTransition();
    }

    void FillExplorationHud(IsoRoomView view, CaseView? caseView)
    {
        var inDialogue = caseView is { InDialogue: true };
        var hubView = _shell.Screen == ShellScreen.Hub ? _shell.Hub() : null;
        var status = "";
        if (hubView is not null)
        {
            var hub = hubView;
            status = hub.ResourceLine;
            if (!string.IsNullOrEmpty(_shell.LastError))
                status = string.IsNullOrEmpty(status) ? _shell.LastError : status + "  ·  " + _shell.LastError;
            _exploreHud.BindChrome(hub.SafehouseName, status);
        }
        else if (caseView is not null)
        {
            status = $"Discretion {caseView.Discretion}  ·  Lantern-Sparks {caseView.LanternSparks}";
            if (!string.IsNullOrEmpty(_shell.LastError))
                status = string.IsNullOrEmpty(status) ? _shell.LastError : status + "  ·  " + _shell.LastError;
            _exploreHud.BindChrome(caseView.SceneTitle, status);
        }
        else
            _exploreHud.BindChrome(view.Name, status);

        ClearBox(_exploreHud.JournalBody);
        ClearBox(_exploreHud.ConversationBody);
        ClearBox(_exploreHud.OutcomeBody);
        ClearBox(_exploreHud.OutcomeActions);
        ClearBox(_exploreHud.StationBody);
        ClearBox(_exploreHud.MenuBody);

        if (_journalOpen)
            FillJournal(caseView);
        _exploreHud.SetJournalVisible(_journalOpen);

        if (inDialogue && caseView is not null)
            FillConversation(caseView);
        _exploreHud.SetConversationVisible(inDialogue);

        if (_shell.Screen == ShellScreen.Hub && _stationOpen)
            RenderInto(_exploreHud.StationBody, RenderHub);
        _exploreHud.SetStationVisible(_shell.Screen == ShellScreen.Hub && _stationOpen);

        if (_menuOpen)
            FillMenu();
        else
            ClearBox(_exploreHud.MenuBody);
        _exploreHud.SetMenuVisible(_menuOpen);

        var outcome = CurrentOutcome(caseView);
        var confrontationUp = caseView is { PendingEncounter: true };
        var showOutcome = !inDialogue && !confrontationUp && !string.IsNullOrEmpty(outcome) && !_outcomeDismissed;
        if (showOutcome)
            FillOutcome(caseView, outcome);
        _exploreHud.SetOutcomeVisible(showOutcome);
        var recoverReroll = !inDialogue
            && _outcomeDismissed
            && caseView is { PendingReroll: true }
            && caseView.Choices.Any(choice => choice.IsReroll);
        _exploreHud.SetRerollRecoverVisible(recoverReroll);

        if (_popupPick is not null && !inDialogue)
            ShowActionPopup(_popupPick);
        else
            _exploreHud.HidePopup();

        var drawerText = showOutcome ? outcome : "";
        var dismissedOutcome = _outcomeDismissed && !string.IsNullOrEmpty(outcome)
            && (string.Equals(_shell.LastMessage, outcome, StringComparison.Ordinal)
                || outcome.Contains(_shell.LastMessage, StringComparison.Ordinal)
                || _shell.LastMessage.Contains(outcome, StringComparison.Ordinal));
        var hideDialogueRerollNotice = inDialogue && caseView is { PendingReroll: true };
        // A load or a new campaign bumps the core arrival revision; drop
        // local tracking so the arrival is re-evaluated from the restored
        // state instead of keeping stale UI state for the same scene.
        if (_arrivalRevision != _shell.ArrivalRevision)
        {
            _arrivalRevision = _shell.ArrivalRevision;
            _arrivalKey = "";
            _arrivalSceneId = "";
            _arrivalBaselineMessage = "";
            _arrivalPending = false;
            _arrivalShown = false;
            _arrivalDismissed = false;
        }
        var arrival = ArrivalText(hubView, caseView);
        var arrivalScene = ArrivalSceneId(hubView, caseView);
        if (arrival is { } arrived && arrived.Key != _arrivalKey)
        {
            _arrivalKey = arrived.Key;
            _arrivalSceneId = arrivalScene;
            _arrivalBaselineMessage = _shell.LastMessage;
            // A restored dismissal for this exact scene suppresses the
            // banner; any other scene (or no record) is a fresh arrival.
            _arrivalDismissed = !string.IsNullOrEmpty(arrivalScene)
                && string.Equals(_shell.ArrivalSceneId, arrivalScene, StringComparison.Ordinal)
                && _shell.ArrivalDismissed;
            _arrivalPending = !_arrivalDismissed;
            _arrivalShown = false;
            if (!_arrivalDismissed) SyncArrivalState(false);
        }
        var arrivalHandled = false;
        if (_arrivalPending && arrival is { } current && current.Key == _arrivalKey
            && !string.IsNullOrEmpty(current.Text) && !inDialogue && !confrontationUp)
        {
            // Arrival text from the case scene / Safe House data, shown in
            // the click-through notice banner until Dismiss or Escape. The
            // LastMessage present now is the baseline: only a genuinely
            // newer message replaces the banner.
            _arrivalPending = false;
            _arrivalShown = true;
            _arrivalDismissed = false;
            _arrivalBaselineMessage = _shell.LastMessage;
            _exploreHud.ShowNotice(current.Text);
            _noticeUntilMs = 0;
            SyncArrivalState(false);
            arrivalHandled = true;
        }
        else if (_arrivalShown && arrival is { } sticky && sticky.Key == _arrivalKey
            && !string.IsNullOrEmpty(sticky.Text) && !inDialogue && !confrontationUp)
        {
            var newerMessage = !string.Equals(_shell.LastMessage, _arrivalBaselineMessage, StringComparison.Ordinal)
                && !IsSaveConfirmation(_shell.LastMessage);
            if (newerMessage)
            {
                // A newer message replaces the banner; mark the arrival
                // dismissed so it does not come back for this scene.
                _arrivalShown = false;
                _arrivalDismissed = true;
                SyncArrivalState(true);
            }
            else
            {
                // Same arrival, same baseline message (or a save
                // confirmation): keep the banner through drawer closes,
                // tile clicks, save round trips, and UI refreshes.
                _exploreHud.ShowNotice(sticky.Text);
                _noticeUntilMs = 0;
                arrivalHandled = true;
            }
        }
        else if (_arrivalShown && (inDialogue || confrontationUp))
        {
            // Hide temporarily; dialogue or a confrontation without a new
            // message should not silently dismiss the arrival banner.
            _arrivalShown = false;
            var newerMessage = !string.Equals(_shell.LastMessage, _arrivalBaselineMessage, StringComparison.Ordinal)
                && !IsSaveConfirmation(_shell.LastMessage);
            if (newerMessage)
            {
                _arrivalDismissed = true;
                SyncArrivalState(true);
            }
            else
                _arrivalPending = true;
        }
        if (!arrivalHandled)
        {
            if (!confrontationUp
                && !hideDialogueRerollNotice
                && !dismissedOutcome
                && !string.IsNullOrEmpty(_shell.LastMessage)
                && !string.Equals(_shell.LastMessage, drawerText, StringComparison.Ordinal)
                && (string.IsNullOrEmpty(drawerText) || !drawerText.Contains(_shell.LastMessage, StringComparison.Ordinal)))
            {
                _arrivalShown = false;
                _exploreHud.ShowNotice(_shell.LastMessage);
                _noticeUntilMs = 0;
            }
            else if (_noticeUntilMs == 0)
            {
                _arrivalShown = false;
                _exploreHud.HideNotice();
            }
        }
    }

    static string ArrivalSceneId(HubView? hubView, CaseView? caseView)
    {
        if (caseView is not null && !string.IsNullOrEmpty(caseView.SceneId))
            return caseView.SceneId;
        if (hubView is not null && !string.IsNullOrEmpty(hubView.SafehouseName))
            return "hub:" + hubView.SafehouseName;
        return "";
    }

    // Saving writes "Saved slot ..." as LastMessage, but a save (like
    // merely opening the save screen) must not discard an undismissed
    // arrival banner on its own.
    static bool IsSaveConfirmation(string message) =>
        message.StartsWith("Saved slot ", StringComparison.Ordinal);

    /// <summary>Existing scene/room arrival text for the notice banner:
    /// the case scene's prose, or the Safe House place description.</summary>
    static (string Key, string Text)? ArrivalText(HubView? hubView, CaseView? caseView)
    {
        if (caseView is not null && !string.IsNullOrEmpty(caseView.Prose))
            return ($"case:{caseView.SceneId}:{caseView.Prose}", caseView.Prose);
        if (hubView is not null && !string.IsNullOrEmpty(hubView.Description))
            return ($"hub:{hubView.SafehouseName}:{hubView.Description}", hubView.Description);
        return null;
    }

    void FillJournal(CaseView? caseView)
    {
        if (_shell.Screen == ShellScreen.Hub)
        {
            var hub = _shell.Hub();
            _exploreHud.JournalBody.AddChild(MakeLabel(hub.SafehouseName, 16, Gold));
            _exploreHud.JournalBody.AddChild(MakeWrap(hub.Description));
            _exploreHud.JournalBody.AddChild(MakeWrap(hub.SwayNote));
            if (!string.IsNullOrEmpty(hub.CompanionNote))
                _exploreHud.JournalBody.AddChild(MakeWrap(hub.CompanionNote));
            return;
        }
        if (caseView is null) return;
        _exploreHud.JournalBody.AddChild(MakeLabel(caseView.CaseTitle, 16, Gold));
        _exploreHud.JournalBody.AddChild(MakeLabel(caseView.SceneTitle, 14, Parchment));
        _exploreHud.JournalBody.AddChild(MakeWrap(caseView.Prose));
        _exploreHud.JournalBody.AddChild(MakeLabel($"Clues: {(caseView.Clues.Count == 0 ? "none" : string.Join(", ", caseView.Clues))}", 12, Muted));
    }

    void FillConversation(CaseView view)
    {
        _exploreHud.ConversationBody.AddChild(MakeLabel($"Conversation with {view.DialogueNpc}", 16, Gold));
        if (!string.IsNullOrEmpty(view.DialoguePrompt))
            _exploreHud.ConversationBody.AddChild(MakeWrap(view.DialoguePrompt));
        var outcome = string.IsNullOrEmpty(view.OutcomeNarrative) ? view.LastResult : view.OutcomeNarrative;
        if (!string.IsNullOrEmpty(outcome) && outcome != view.DialoguePrompt)
            _exploreHud.ConversationBody.AddChild(MakeWrap(outcome));
        foreach (var choice in view.Choices)
        {
            var id = choice.Id;
            var label = ChoiceButtonLabel(choice);
            _exploreHud.ConversationBody.AddChild(MakeButton(label, () => { _shell.ChooseCase(id); Render(); }, choice.Enabled));
        }
        if (!view.Choices.Any(choice => choice.Id == "dialogue:close"))
            _exploreHud.ConversationBody.AddChild(MakeButton("Finish speaking / Step back", () => { _shell.ChooseCase("dialogue:close"); Render(); }));
    }

    void FillOutcome(CaseView? caseView, string outcome)
    {
        _exploreHud.OutcomeBody.AddChild(MakeLabel(caseView is { Completed: true } ? "Case ending" : "What unfolded", 15, Gold));
        _exploreHud.OutcomeBody.AddChild(MakeWrap(outcome));
        if (caseView is { PendingReroll: true })
        {
            var reroll = caseView.Choices.FirstOrDefault(choice => choice.IsReroll);
            if (reroll is not null)
            {
                var id = reroll.Id;
                _exploreHud.OutcomeActions.AddChild(MakeButton(reroll.Label, () => { _shell.ChooseCase(id); Render(); }, reroll.Enabled));
            }
        }
        if (caseView is { PendingEncounter: true })
        {
            _exploreHud.OutcomeActions.AddChild(MakeButton(ConfrontationLabel(), EnterArmedCombat, CanFieldAcolyte()));
        }
        if (caseView is not null && caseView.Choices.Count == 0 && !caseView.PendingEncounter)
            _exploreHud.OutcomeActions.AddChild(MakeButton("Continue", () => { _shell.ContinueFromCase(); Render(); }));
        _exploreHud.OutcomeActions.AddChild(MakeButton("Close", () => { _outcomeDismissed = true; Render(); }));
    }

    void FillMenu()
    {
        if (_shell.Screen == ShellScreen.Case)
            _exploreHud.MenuBody.AddChild(MakeButton("Safe House", () => { _menuOpen = false; _shell.OpenHub(); Render(); }));
        if (_shell.Screen == ShellScreen.Hub)
        {
            var hub = _shell.Hub();
            _exploreHud.MenuBody.AddChild(MakeButton(hub.LeaveLabel, () => { _menuOpen = false; _shell.LeaveSafehouse(); Render(); }, hub.CanLeave));
        }
        _exploreHud.MenuBody.AddChild(MakeButton("Save Game", () => { _menuOpen = false; _shell.OpenSave(); Render(); }));
        _exploreHud.MenuBody.AddChild(MakeButton("Inspect Loadout", () => { _menuOpen = false; _shell.OpenLoadout(); Render(); }));
        if (_shell.Screen == ShellScreen.Hub)
            _exploreHud.MenuBody.AddChild(MakeButton("Spend Experience", () => { _menuOpen = false; _shell.OpenSpendXp(); Render(); }));
        _exploreHud.MenuBody.AddChild(MakeButton("Return to Title", () => { _menuOpen = false; _shell.GoTitle(); Render(); }));
        _exploreHud.MenuBody.AddChild(MakeButton("Close", () => { _menuOpen = false; Render(); }));
    }

    string CurrentOutcome(CaseView? caseView)
    {
        if (caseView is null) return "";
        var outcome = string.IsNullOrEmpty(caseView.OutcomeNarrative) ? caseView.LastResult : caseView.OutcomeNarrative;
        var key = caseView.SceneId + "|" + outcome + "|" + caseView.PendingReroll;
        if (key != _outcomeKey)
        {
            _outcomeKey = key;
            _outcomeDismissed = false;
        }
        return outcome;
    }

    List<(string Id, string Name, string Role)> RetinueRows()
    {
        if (_shell.Party is null) return [];
        return _shell.Party.Members
            .Where(member => member.Active)
            .Select(member => (member.Id, string.IsNullOrEmpty(member.Name) ? member.Snapshot.Name : member.Name, member.Role))
            .ToList();
    }

    List<(string Id, string Name, string Role)> SafehouseRetinueRows()
    {
        if (_shell.Party is null) return [];
        return _shell.Party.Members
            .OrderByDescending(member => member.Active)
            .Select(member => (member.Id, string.IsNullOrEmpty(member.Name) ? member.Snapshot.Name : member.Name, member.Role))
            .ToList();
    }

    void OnExploreTile(int x, int y)
    {
        if (!_explore.Visible) return;
        OnExplorePick(new IsoRoomPick
        {
            X = x,
            Y = y,
            InteractableId = _explore.View.InteractableAt(x, y)?.Id,
            ActorId = _explore.View.Actors.FirstOrDefault(actor => actor.X == x && actor.Y == y)?.Id,
            HoverLabel = IsoRoomCatalog.HoverLabelFor(_explore.View, x, y),
        });
    }

    void OnExplorePick(IsoRoomPick pick)
    {
        if (!_explore.Visible) return;
        if (_hud.TransitionVisible) return;
        if (_shell.Screen == ShellScreen.Case && _shell.Case().InDialogue)
            return;
        if (_exploreHud.PopupVisible)
        {
            _popupPick = null;
            _exploreHud.HidePopup();
            Render();
            return;
        }
        HandleExplorePick(pick);
    }

    void HandleExplorePick(IsoRoomPick pick)
    {
        var view = _explore.View;
        var walker = WalkerActor(view);
        var decision = ExplorePickDecider.Decide(view, pick, walker, ActionsForPick(pick).Count > 0, ExploreWalking);
        switch (decision.Action)
        {
            case ExplorePickAction.QueuePick:
                // A click during a walk retargets it once the current step ends.
                _queuedPick = pick;
                break;
            case ExplorePickAction.ShowNotice when decision.Message is string message:
                ShowExploreNotice(message);
                break;
            case ExplorePickAction.OpenPopup:
                OpenExplorePopup(pick);
                break;
            case ExplorePickAction.WalkToInteract when walker is not null && decision.Destination is { } approach:
                _pendingInteract = pick;
                BeginWalk(walker, approach.X, approach.Y);
                break;
            case ExplorePickAction.WalkTo when walker is not null && decision.Destination is { } target:
                BeginWalk(walker, target.X, target.Y);
                break;
            case ExplorePickAction.None:
                break;
        }
    }

    void ShowExploreNotice(string text)
    {
        // A transient tile note must not clobber an undismissed arrival
        // banner; the banner owns the notice band until it is dismissed.
        if (_arrivalShown || _arrivalPending) return;
        _exploreHud.ShowNotice(text);
        _noticeUntilMs = Time.GetTicksMsec() + 1600;
    }

    void TickExploreNotice()
    {
        if (_noticeUntilMs > 0 && Time.GetTicksMsec() >= _noticeUntilMs)
        {
            _noticeUntilMs = 0;
            if (_exploreHud.NoticeText != _shell.LastMessage)
                _exploreHud.HideNotice();
        }
    }

    void OpenExplorePopup(IsoRoomPick pick)
    {
        var actions = ActionsForPick(pick);
        if (actions.Count == 0) return;
        _outcomeDismissed = true;
        _popupPick = pick;
        var centre = IsoMath.TileToScreen(pick.X, pick.Y);
        _popupAnchor = _explore.GetGlobalTransformWithCanvas() * new Vector2(centre.X, centre.Y);
        Render();
    }

    IsoRoomActor? WalkerActor(IsoRoomView view)
    {
        if (!string.IsNullOrEmpty(_walkerId))
        {
            var selected = view.Actors.FirstOrDefault(actor => actor.Id == _walkerId);
            if (selected is not null) return selected;
        }
        return view.Actors.FirstOrDefault(actor => actor.Kind == "retinue");
    }

    void SyncExploreActors(IsoRoomView view)
    {
        if (_exploreRoomId != view.RoomId)
        {
            _exploreRoomId = view.RoomId;
            _explorePos.Clear();
            _walkPath.Clear();
            _walkStep = 0;
            _walkT = 0;
            _pendingInteract = null;
            _queuedPick = null;
            _walkerId = "";
        }
        var live = new HashSet<string>(view.Actors.Select(actor => actor.Id), StringComparer.Ordinal);
        foreach (var id in _explorePos.Keys.Where(id => !live.Contains(id)).ToList())
            _explorePos.Remove(id);
        foreach (var actor in view.Actors)
        {
            if (!_explorePos.ContainsKey(actor.Id))
                _explorePos[actor.Id] = (actor.X, actor.Y);
            var pos = _explorePos[actor.Id];
            actor.X = pos.X;
            actor.Y = pos.Y;
            var tile = view.TileAt(pos.X, pos.Y);
            if (tile is not null)
            {
                tile.ActorId = actor.Id;
                tile.ActorLabel = actor.Name;
            }
        }
        // The freshly built view stamps actors at their spawn tiles, so a
        // walker that has moved still leaves its spawn stamp behind. Clear
        // any stamp whose actor is no longer standing on that tile.
        foreach (var tile in view.Tiles)
        {
            if (string.IsNullOrEmpty(tile.ActorId)) continue;
            if (!view.Actors.Any(actor => actor.Id == tile.ActorId && actor.X == tile.X && actor.Y == tile.Y))
            {
                tile.ActorId = null;
                tile.ActorLabel = null;
            }
        }
        if (string.IsNullOrEmpty(_walkerId) || view.Actors.All(actor => actor.Id != _walkerId))
            _walkerId = view.Actors.FirstOrDefault(actor => actor.Kind == "retinue")?.Id ?? "";
    }

    void BeginWalk(IsoRoomActor walker, int destX, int destY)
    {
        var path = IsoExploreMove.FindPath(_explore.View, walker.X, walker.Y, destX, destY, walker.Id);
        if (path.Count <= 1)
        {
            if (_pendingInteract is { } pending)
            {
                _pendingInteract = null;
                OpenExplorePopup(pending);
            }
            return;
        }
        _walkPath.Clear();
        _walkPath.AddRange(path);
        _walkStep = 0;
        _walkT = 0;
        _walkerId = walker.Id;
    }

    void TickExploreWalk(float delta)
    {
        if (_walkPath.Count == 0 || string.IsNullOrEmpty(_walkerId)) return;
        _walkT += delta * 6f;
        while (_walkT >= 1f && _walkStep < _walkPath.Count - 1)
        {
            _walkT -= 1f;
            _walkStep++;
            var tile = _walkPath[_walkStep];
            _explorePos[_walkerId] = tile;
            if (_queuedPick is not null)
            {
                var queued = _queuedPick;
                _queuedPick = null;
                _pendingInteract = null;
                _walkPath.Clear();
                _walkStep = 0;
                _walkT = 0;
                Render();
                HandleExplorePick(queued);
                return;
            }
        }
        if (_walkStep >= _walkPath.Count - 1)
        {
            var dest = _walkPath[^1];
            _explorePos[_walkerId] = dest;
            _walkPath.Clear();
            _walkStep = 0;
            _walkT = 0;
            var pending = _pendingInteract;
            _pendingInteract = null;
            Render();
            if (pending is not null)
                OpenExplorePopup(pending);
            return;
        }
        ApplyWalkVisual();
    }

    void ApplyWalkVisual()
    {
        if (_walkPath.Count == 0 || string.IsNullOrEmpty(_walkerId) || _walkStep >= _walkPath.Count - 1)
            return;
        var from = _walkPath[_walkStep];
        var to = _walkPath[_walkStep + 1];
        var a = IsoMath.TileToScreen(from.X, from.Y);
        var b = IsoMath.TileToScreen(to.X, to.Y);
        var t = Mathf.Clamp(_walkT, 0f, 1f);
        _explore.SetActorScreenPosition(_walkerId, new Vector2(a.X + (b.X - a.X) * t, a.Y + (b.Y - a.Y) * t));
    }

    List<(string Label, Action Run, bool Enabled)> ActionsForPick(IsoRoomPick pick)
    {
        var actions = new List<(string Label, Action Run, bool Enabled)>();
        foreach (var item in _explore.View.InteractablesAt(pick.X, pick.Y))
        {
            if (!string.IsNullOrEmpty(item.Action))
            {
                var action = item.Action;
                var label = item.Label;
                actions.Add((label, () => RunSafehouseAction(action), true));
                continue;
            }
            if (!string.IsNullOrEmpty(item.ChoiceId) && _shell.Screen == ShellScreen.Case)
            {
                var choice = _shell.Case().Choices.FirstOrDefault(row => row.Id == item.ChoiceId);
                var id = item.ChoiceId;
                var label = choice is null ? item.Label : ChoiceButtonLabel(choice);
                actions.Add((label, () =>
                {
                    if (id == "continue_from_case") _shell.ContinueFromCase();
                    else _shell.ChooseCase(id);
                    _popupPick = null;
                    Render();
                }, choice?.Enabled ?? true));
            }
            else if (!string.IsNullOrEmpty(item.Label) && item.Kind == "npc" && _shell.Screen == ShellScreen.Case)
            {
                var speak = _shell.Case().Choices.FirstOrDefault(choice =>
                    choice.Label.Contains(item.Label, StringComparison.OrdinalIgnoreCase)
                    || choice.Id.StartsWith("dialogue:open:", StringComparison.Ordinal) && choice.Label.Contains(item.Label, StringComparison.OrdinalIgnoreCase));
                if (speak is not null)
                {
                    var id = speak.Id;
                    actions.Add((speak.Label, () => { _shell.ChooseCase(id); _popupPick = null; Render(); }, speak.Enabled));
                }
            }
        }
        var actor = _explore.View.Actors.FirstOrDefault(row => row.X == pick.X && row.Y == pick.Y && row.Kind == "npc")
            ?? _explore.View.Actors.FirstOrDefault(row => row.Id == pick.ActorId && row.Kind == "npc");
        if (actor is not null && _shell.Screen == ShellScreen.Case)
        {
            if (actor.Name.Contains("Acolyte Bren", StringComparison.OrdinalIgnoreCase))
            {
                foreach (var duty in _shell.Case().Choices.Where(choice =>
                             choice.Id is "take_bren_along" or "leave_bren_at_safehouse" or "dialogue:open:Acolyte Bren"))
                {
                    var id = duty.Id;
                    actions.Add((duty.Label, () => { _shell.ChooseCase(id); _popupPick = null; Render(); }, duty.Enabled));
                }
            }
            else if (actions.Count == 0)
            {
                var speak = _shell.Case().Choices.FirstOrDefault(choice =>
                    choice.Label.Contains(actor.Name, StringComparison.OrdinalIgnoreCase)
                    || choice.Id == "dialogue:open:" + actor.Name);
                if (speak is not null)
                {
                    var id = speak.Id;
                    actions.Add((speak.Label, () => { _shell.ChooseCase(id); _popupPick = null; Render(); }, speak.Enabled));
                }
            }
        }
        return actions
            .GroupBy(row => row.Label, StringComparer.Ordinal)
            .Select(group => group.First())
            .ToList();
    }

    void ShowActionPopup(IsoRoomPick pick)
    {
        ClearBox(_exploreHud.PopupBody);
        var title = string.IsNullOrWhiteSpace(pick.HoverLabel) ? "Actions" : pick.HoverLabel;
        _exploreHud.PopupBody.AddChild(MakeLabel(title, 14, Gold));
        foreach (var action in ActionsForPick(pick))
        {
            var run = action.Run;
            _exploreHud.PopupBody.AddChild(MakeButton(action.Label, () =>
            {
                _popupPick = null;
                _exploreHud.HidePopup();
                run();
            }, action.Enabled));
        }
        _exploreHud.PopupBody.AddChild(MakeButton("Close", () => { _popupPick = null; _exploreHud.HidePopup(); Render(); }));
        _exploreHud.ShowPopup(_popupAnchor, GetViewport().GetVisibleRect().Size);
    }

    void CloseStationPanel()
    {
        _stationOpen = false;
        Render();
    }

    void RunSafehouseAction(string action)
    {
        switch (action)
        {
            case "loadout": _shell.OpenLoadout(); break;
            case "spend_xp": _shell.OpenSpendXp(); break;
            case "save": _shell.OpenSave(); break;
            case "leave": _shell.LeaveSafehouse(); break;
            case "downtime":
                _shell.OpenHub();
                _stationOpen = true;
                break;
        }
        Render();
    }
}

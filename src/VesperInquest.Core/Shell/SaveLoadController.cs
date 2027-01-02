using System.Text.Json;

namespace VesperInquest.Core;

public sealed partial class GameShell
{
    /// <summary>Owns save slot listing, save/load menu state, v2 payload
    /// assembly and restoration, RNG restore, and load-time catalog checks
    /// for <see cref="GameShell"/>.</summary>
    sealed class SaveLoadController
    {
        readonly GameShell _host;
        ShellScreen _saveReturn = ShellScreen.Hub;
        string _pendingOverwriteSlot = "";
        readonly List<string> _loadNotices = [];

        public SaveLoadController(GameShell host) => _host = host;

        public void OpenLoad()
        {
            _host.Screen = ShellScreen.Load;
            _host.LastError = "";
        }

        public void CloseSave()
        {
            _host.Screen = _saveReturn is ShellScreen.Save or ShellScreen.Load ? ShellScreen.Hub : _saveReturn;
            _host.LastError = "";
        }

        public void OpenSave()
        {
            if (_host.Party is null) { _host.Fail("nothing to save"); return; }
            _saveReturn = _host.Screen is ShellScreen.Save or ShellScreen.Load ? _saveReturn : _host.Screen;
            _pendingOverwriteSlot = "";
            _host.Screen = ShellScreen.Save;
            _host.LastError = "";
        }

        public bool SaveGame(string slotName = "emberreach", bool overwrite = true)
        {
            try
            {
                if (_host.Party is null) { _host.Fail("nothing to save"); return false; }
                if (!overwrite && ListSaveSlots().Contains(slotName))
                {
                    _pendingOverwriteSlot = slotName;
                    _host.Fail($"Slot {slotName} already holds a save. Confirm overwrite to replace it.");
                    return false;
                }
                _pendingOverwriteSlot = "";
                _host._battle.WriteBattleWounds();
                _host.SyncPartySeals();
                var investigation = _host.CampaignState is null
                    ? SaveLoad.DefaultInvestigationState()
                    : Downtime.InvestigationPatch(_host.CampaignState.Hub);
                var campaignBlob = _host.CampaignState is null
                    ? SaveLoad.DefaultCampaignSection()
                    : SaveLoad.ParseObject(Campaign.ExportCampaignProgressJson(_host.CampaignState));
                var persistScreen = _host.Screen is ShellScreen.Save or ShellScreen.Load ? _saveReturn : _host.Screen;
                var shellBlob = new Dictionary<string, object?>
                {
                    ["shell_screen"] = persistScreen.ToString(),
                    ["seed"] = _host.Seed,
                    ["battle_return"] = _host._battle.BattleReturn,
                    ["skirmish_only"] = _host._battle.SkirmishOnly,
                    ["encounter_json"] = _host.Encounter is null ? null : TacticalLoop.SerializeEncounter(_host.Encounter),
                    ["paused_scene_id"] = _host._pausedSceneId,
                    ["paused_case_id"] = _host._pausedCaseId,
                    ["introduced_members"] = _host._introducedMembers.ToList(),
                    ["battle_member_ids"] = _host._battle.BattleMemberIds.ToDictionary(pair => pair.Key, pair => (object?)pair.Value),
                    ["clip_ammo"] = _host._battle.ClipAmmo.ToDictionary(pair => pair.Key, pair => (object?)pair.Value),
                    ["battle_serial"] = _host._battle.BattleSerial,
                    ["wipe_fighter_ids"] = _host._battle.WipeFighterIds.ToList(),
                    ["pending_wipe_recovery"] = _host._battle.PendingWipeRecovery,
                    ["bren_duty_decided"] = _host.BrenDutyDecided,
                    ["arrival_dismissed"] = _host.ArrivalDismissed,
                    ["arrival_scene_id"] = _host.ArrivalSceneId,
                    ["sparks_declined"] = _host.SparksDeclinedIds.ToList(),
                    ["pending_sparks_member"] = _host.PendingSparksMemberIdValue,
                    ["requisition_tried"] = _host.RequisitionTriedIds.ToList(),
                    ["requisition_case_id"] = _host.RequisitionCaseId,
                };
                if (_host._rng.State is uint rngState)
                    shellBlob["rng_state"] = (long)rngState;
                else
                    shellBlob["rng_calls"] = _host._rng.Calls;
                var envelope = SaveLoad.SerializeSave(
                    _host.CampaignState?.CampaignId ?? "skirmish",
                    slotName,
                    DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ"),
                    party: _host.Party,
                    investigationState: investigation,
                    worldFlags: _host.CampaignState?.CampaignFlags,
                    encounterLog: [],
                    campaign: campaignBlob,
                    shell: shellBlob);
                var saved = SaveLoad.SaveSlot(_host.SaveDirectory, slotName, envelope);
                if (saved.GetValueOrDefault("ok") is not true)
                { _host.Fail(Convert.ToString(saved.GetValueOrDefault("error")) ?? "save failed"); return false; }
                _host.LastMessage = $"Saved slot {slotName}.";
                _host.LastError = "";
                if (_host.Screen == ShellScreen.Save)
                    _host.Screen = _saveReturn;
                return true;
            }
            catch (SaveLoadException ex) { _host.Fail(ex.Message); return false; }
        }

        public bool LoadGame(string slotName = "emberreach")
        {
            var previousParty = _host.Party;
            var previousCampaign = _host.CampaignState;
            var previousEncounter = _host._battle.Encounter;
            var previousScreen = _host.Screen;
            var previousSeed = _host.Seed;
            var previousRng = _host._rng;
            var previousSerial = _host._battle.BattleSerial;
            var previousClip = _host._battle.ClipAmmo.ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.Ordinal);
            var previousMap = _host._battle.BattleMemberIds.ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.Ordinal);
            var previousIntroduced = _host._introducedMembers.ToHashSet(StringComparer.Ordinal);
            var previousPaused = _host._pausedSceneId;
            var previousPausedCase = _host._pausedCaseId;
            var previousSkirmish = _host._battle.SkirmishOnly;
            var previousReturn = _host._battle.BattleReturn;
            var previousBrenDutyDecided = _host.BrenDutyDecided;
            var previousArrivalScene = _host.ArrivalSceneId;
            var previousArrivalDismissed = _host.ArrivalDismissed;
            var previousArrivalRevision = _host.ArrivalRevision;
            _loadNotices.Clear();
            try
            {
                var loaded = SaveLoad.LoadSlot(_host.SaveDirectory, slotName);
                if (loaded.GetValueOrDefault("ok") is not true)
                { _host.Fail(Convert.ToString(loaded.GetValueOrDefault("error")) ?? "load failed"); return false; }
                var nextParty = (RetinueParty)loaded["party"]!;
                foreach (var member in nextParty.Members)
                {
                    if (member.Snapshot.Inventory.Count == 0 && member.Snapshot.Gear.Count == 0)
                        _host._loadout.EnsureFieldIssue(member.Snapshot);
                }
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
                    nextCampaign = Campaign.ImportCampaignProgressJson(json, _host._dataDir);
                }
                ValidateLoadedCatalogRefs(nextParty, nextCampaign);
                var nextSeed = _host.Seed;
                IShellRandom nextRng = _host._rng;
                var nextSerial = _host._battle.BattleSerial;
                ParseRng(shellBlob, ref nextSeed, ref nextRng, ref nextSerial);
                ParseClipAmmo(shellBlob);
                var nextBrenDutyDecided = shellBlob is null || SaveLoad.Bool(shellBlob, "bren_duty_decided", true);
                // Optional arrival fields: old saves lack them entirely, so
                // presence distinguishes "saved while visible/dismissed"
                // from "no record". Parse before mutating anything so a
                // malformed value fails before state is applied.
                var hasArrivalField = shellBlob is not null && shellBlob.ContainsKey("arrival_dismissed");
                var savedArrivalDismissed = hasArrivalField && SaveLoad.Bool(shellBlob!, "arrival_dismissed", false);
                var savedArrivalScene = hasArrivalField ? SaveLoad.Str(shellBlob!, "arrival_scene_id", "") : "";
                var encounterJson = shellBlob is null ? "" : SaveLoad.Str(shellBlob, "encounter_json");
                TacticalEncounterState? nextEncounter = null;
                if (!string.IsNullOrEmpty(encounterJson))
                    nextEncounter = TacticalLoop.DeserializeEncounter(encounterJson, _host._turnOrder, _host._maps, _host._dataDir);

                _host.Party = nextParty;
                _host.CampaignState = nextCampaign;
                if (_host.CampaignState is not null)
                    _host.CampaignState.Hub.AttachParty(nextParty);
                _host.ResetSessionState();
                _host._battle.ResetForNewCampaign();
                _host.Seed = nextSeed;
                _host._rng = nextRng;
                _host._battle.BattleSerial = nextSerial;
                _host.RestoreBrenDutyDecided(nextBrenDutyDecided);
                RestoreArrivalState(hasArrivalField, savedArrivalDismissed, savedArrivalScene);
                _host._battle.RestoreClipAmmo(shellBlob);
                if (nextEncounter is not null)
                    _host._battle.Encounter = nextEncounter;
                if (nextCampaign is not null)
                {
                    _host.SyncPartySeals();
                    RestoreLoadedScreen(shellBlob);
                }
                else
                {
                    RestoreLoadedScreen(shellBlob);
                    if (_host.Screen is ShellScreen.Title or ShellScreen.Load)
                        _host.Screen = _host.Encounter is null ? ShellScreen.Title : ShellScreen.Battle;
                }
                _host.LastMessage = _loadNotices.Count == 0
                    ? $"Loaded slot {slotName}."
                    : $"Loaded slot {slotName}. " + string.Join(" ", _loadNotices);
                _host.LastError = "";
                return true;
            }
            catch (SaveLoadException ex) { return FailLoad(ex); }
            catch (CampaignException ex) { return FailLoad(ex); }
            catch (CaseEngineException ex) { return FailLoad(ex); }
            catch (DowntimeException ex) { return FailLoad(ex); }
            catch (PartyException ex) { return FailLoad(ex); }
            catch (TacticalLoopException ex) { return FailLoad(ex); }
            catch (TacticalGridException ex) { return FailLoad(ex); }
            catch (JsonException ex) { return FailLoad(ex); }
            catch (FormatException ex) { return FailLoad(ex); }
            catch (InvalidCastException ex) { return FailLoad(ex); }
            catch (OverflowException ex) { return FailLoad(ex); }
            catch (InvalidOperationException ex) { return FailLoad(ex); }
            catch (KeyNotFoundException ex) { return FailLoad(ex); }
            catch (ArgumentException ex) { return FailLoad(ex); }
            catch (IOException ex) { return FailLoad(ex); }

            bool FailLoad(Exception ex)
            {
                _host.Party = previousParty;
                _host.CampaignState = previousCampaign;
                _host._battle.Encounter = previousEncounter;
                _host.RestoreScreen(previousScreen);
                _host.Seed = previousSeed;
                _host._rng = previousRng;
                _host._battle.BattleSerial = previousSerial;
                _host._battle.ClipAmmo.Clear();
                foreach (var pair in previousClip) _host._battle.ClipAmmo[pair.Key] = pair.Value;
                _host._battle.BattleMemberIds.Clear();
                foreach (var pair in previousMap) _host._battle.BattleMemberIds[pair.Key] = pair.Value;
                _host._introducedMembers.Clear();
                foreach (var id in previousIntroduced) _host._introducedMembers.Add(id);
                _host._pausedSceneId = previousPaused;
                _host._pausedCaseId = previousPausedCase;
                _host._battle.SkirmishOnly = previousSkirmish;
                _host._battle.BattleReturn = previousReturn;
                _host.RestoreBrenDutyDecided(previousBrenDutyDecided);
                _host.RollbackArrivalState(previousArrivalScene, previousArrivalDismissed, previousArrivalRevision);
                _host.Fail(ex.Message);
                return false;
            }
        }

        /// <summary>Restores the persisted arrival state. With the optional
        /// fields present, keep the saved dismissed/visible decision for the
        /// saved scene. Without them (old saves), suppress the arrival for
        /// the scene being loaded only, so a different scene still shows
        /// its own arrival.</summary>
        void RestoreArrivalState(bool hasArrivalField, bool savedDismissed, string savedScene)
        {
            if (hasArrivalField)
            {
                _host.RestoreArrivalState(savedScene, savedDismissed);
                return;
            }
            var loadedScene = LoadedSceneId();
            _host.RestoreArrivalState(loadedScene, !string.IsNullOrEmpty(loadedScene));
        }

        string LoadedSceneId()
        {
            if (_host.CampaignState?.CaseState is not null
                && !string.IsNullOrEmpty(_host.CampaignState.CaseState.CurrentSceneId))
                return _host.CampaignState.CaseState.CurrentSceneId;
            if (_host.CampaignState is not null)
            {
                try { return "hub:" + _host.Hub().SafehouseName; }
                catch (InvalidOperationException) { return ""; }
                catch (ArgumentException) { return ""; }
            }
            return "";
        }

        public List<string> ListSaveSlots()
        {
            var listed = SaveLoad.ListSlots(_host.SaveDirectory);
            if (listed.GetValueOrDefault("slots") is List<object?> slots)
                return slots.Select(s => Convert.ToString(s) ?? "").Where(s => s.Length > 0).ToList();
            return [];
        }

        void ValidateLoadedCatalogRefs(RetinueParty party, CampaignRunState? campaign)
        {
            var knownItems = KnownItemIds();
            foreach (var member in party.Members)
            {
                foreach (var itemId in member.Snapshot.Inventory.Concat(member.Snapshot.Gear).Concat(member.Snapshot.EquippedGear).Concat(member.Snapshot.EquippedArmour))
                {
                    if (string.IsNullOrWhiteSpace(itemId)) continue;
                    if (!knownItems.Contains(itemId))
                        throw new SaveLoadException("unknown_inventory", $"unknown inventory id '{itemId}'");
                }
                if (!string.IsNullOrEmpty(member.Snapshot.EquippedWeapon) && !knownItems.Contains(member.Snapshot.EquippedWeapon))
                    throw new SaveLoadException("unknown_weapon", $"unknown weapon id '{member.Snapshot.EquippedWeapon}'");
                var owned = member.Snapshot.Inventory.Concat(member.Snapshot.Gear).ToHashSet(StringComparer.Ordinal);
                if (!string.IsNullOrEmpty(member.Snapshot.EquippedWeapon) && !owned.Contains(member.Snapshot.EquippedWeapon))
                {
                    var weaponId = member.Snapshot.EquippedWeapon;
                    _loadNotices.Add($"{member.Name} had equipped weapon '{weaponId}' that is not in inventory or gear, so it was unequipped.");
                    member.Snapshot.EquippedWeapon = "";
                    member.Snapshot.EquippedGear.Remove(weaponId);
                }
                var unequippedArmour = false;
                foreach (var armourId in member.Snapshot.EquippedArmour.ToList())
                {
                    if (string.IsNullOrWhiteSpace(armourId) || owned.Contains(armourId)) continue;
                    Equipment.UnequipArmour(member.Snapshot, armourId, _host._gameData);
                    unequippedArmour = true;
                    _loadNotices.Add($"{member.Name} had equipped armour '{armourId}' that is not in inventory or gear, so it was unequipped.");
                }
                if (unequippedArmour)
                    Equipment.SyncCharacterArmour(member.Snapshot, _host._gameData);
            }
            if (!string.IsNullOrEmpty(campaign?.CurrentCaseId) && !_host._campaign.Cases.ContainsKey(campaign.CurrentCaseId))
                throw new SaveLoadException("unknown_case", $"unknown case id '{campaign.CurrentCaseId}'");
            if (campaign?.CaseState is { } caseState && !string.IsNullOrEmpty(campaign.CurrentCaseId)
                && _host._campaign.Cases.TryGetValue(campaign.CurrentCaseId, out var caseDef))
            {
                if (!caseDef.GetProperty("scenes").TryGetProperty(caseState.CurrentSceneId, out _))
                    throw new SaveLoadException("unknown_scene", $"unknown scene id '{caseState.CurrentSceneId}'");
                var clues = KnownClueIds();
                foreach (var clueId in caseState.CluesFound)
                    if (!clues.Contains(clueId))
                        throw new SaveLoadException("unknown_clue", $"unknown clue id '{clueId}'");
            }
        }

        HashSet<string> KnownClueIds()
        {
            var clues = new HashSet<string>(StringComparer.Ordinal);
            foreach (var loaded in _host._campaign.Cases.Values)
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
            CollectBonusClues(_host._campaign.Root, clues);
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
            AddArray(_host._gameData["weapons"], "weapons");
            AddArray(_host._gameData["gear"], "gear");
            AddArray(_host._gameData["armour"], "armour");
            foreach (var catalog in new[] { "homeworlds", "backgrounds", "careers", "starting_loadouts" })
            {
                if (!_host._chargenCatalog.Root.TryGetProperty(catalog, out var rows) || rows.ValueKind != JsonValueKind.Array) continue;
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
            _host._battle.SkirmishOnly = shellBlob is not null && SaveLoad.Bool(shellBlob, "skirmish_only", false);
            _host._battle.BattleReturn = shellBlob is null ? "case" : SaveLoad.Str(shellBlob, "battle_return", "case");
            _host._battle.WipeFighterIds.Clear();
            _host._battle.PendingWipeRecovery = shellBlob is not null && SaveLoad.Bool(shellBlob, "pending_wipe_recovery", false);
            if (shellBlob?.GetValueOrDefault("wipe_fighter_ids") is List<object?> wipeIds)
            {
                foreach (var id in wipeIds)
                {
                    var memberId = Convert.ToString(id) ?? "";
                    if (memberId.Length > 0) _host._battle.WipeFighterIds.Add(memberId);
                }
            }
            _host._pausedSceneId = shellBlob is null ? "" : SaveLoad.Str(shellBlob, "paused_scene_id", "");
            _host._pausedCaseId = shellBlob is null ? "" : SaveLoad.Str(shellBlob, "paused_case_id", "");
            RestoreIntroduced(shellBlob);
            var declined = new List<string>();
            var declinedRows = shellBlob?.GetValueOrDefault("sparks_declined") as List<object?>
                ?? shellBlob?.GetValueOrDefault("fate_declined") as List<object?>;
            if (declinedRows is not null)
                declined.AddRange(declinedRows.Select(item => Convert.ToString(item) ?? "").Where(id => id.Length > 0));
            var pendingSparks = shellBlob is null ? null : SaveLoad.Str(shellBlob, "pending_sparks_member", SaveLoad.Str(shellBlob, "pending_fate_member", ""));
            _host.RestoreSparksState(declined, string.IsNullOrEmpty(pendingSparks) ? null : pendingSparks);
            var tried = new List<string>();
            if (shellBlob?.GetValueOrDefault("requisition_tried") is List<object?> triedRows)
                tried.AddRange(triedRows.Select(item => Convert.ToString(item) ?? "").Where(id => id.Length > 0));
            var requisitionCase = shellBlob is null ? null : SaveLoad.Str(shellBlob, "requisition_case_id", "");
            _host.RestoreRequisitionState(tried, string.IsNullOrEmpty(requisitionCase) ? null : requisitionCase);
            var encounterJson = shellBlob is null ? "" : SaveLoad.Str(shellBlob, "encounter_json");
            if (!string.IsNullOrEmpty(encounterJson))
            {
                _host._battle.Encounter = TacticalLoop.DeserializeEncounter(encounterJson, _host._turnOrder, _host._maps, _host._dataDir);
                _host._battle.RemapBattleMembers(shellBlob);
                _host._battle.SyncCombatantGearFromParty();
                _host._battle.RefreshSustainedEffects();
                _host.Screen = ShellScreen.Battle;
                return;
            }
            if (_host.CampaignState?.CaseState?.PendingEncounter is not null)
            {
                _host.Screen = ShellScreen.Case;
                return;
            }
            var saved = shellBlob is null ? "" : SaveLoad.Str(shellBlob, "shell_screen");
            if (Enum.TryParse<ShellScreen>(saved, out var screen) && screen is not ShellScreen.Load)
            {
                if (screen == ShellScreen.Save)
                    screen = _host.CampaignState?.CaseState is not null && _host.CampaignState.CurrentCaseId is not null
                        ? ShellScreen.Case
                        : _host.CampaignState is null ? ShellScreen.Title
                        : ShellScreen.Hub;
                if (screen == ShellScreen.Battle)
                    screen = _host.CampaignState?.CaseState?.PendingEncounter is not null ? ShellScreen.Case
                        : _host.CampaignState?.Phase == "downtime" ? ShellScreen.Hub
                        : _host.CampaignState is null ? ShellScreen.Title
                        : ShellScreen.Case;
                if (screen == ShellScreen.Case && (_host.CampaignState?.CaseState is null || _host.CampaignState.CurrentCaseId is null))
                {
                    screen = _host.CampaignState is null ? ShellScreen.Title
                        : _host.CampaignState.Completed || _host.CampaignState.Phase is "epilogue" or "complete" ? ShellScreen.Epilogue
                        : ShellScreen.Hub;
                }
                _host.Screen = screen;
                _host.ClearPausedSceneIfCaseChanged();
                return;
            }
            if (_host.CampaignState is null) { _host.Screen = ShellScreen.Title; return; }
            _host.Screen = _host.CampaignState.Completed || _host.CampaignState.Phase is "epilogue" or "complete" ? ShellScreen.Epilogue
                : _host.CampaignState.Phase == "downtime" ? ShellScreen.Hub
                : ShellScreen.Case;
        }

        void ParseRng(Dictionary<string, object?>? shellBlob, ref int seed, ref IShellRandom rng, ref int battleSerial)
        {
            if (shellBlob is null) return;
            if (shellBlob.ContainsKey("seed"))
                seed = SaveLoad.Int(shellBlob, "seed", seed);
            if (shellBlob.ContainsKey("rng_state"))
            {
                rng = new ShellLcg(SaveLoad.UInt(shellBlob, "rng_state"));
            }
            else
            {
                var legacy = new CountingRandom(seed);
                var calls = SaveLoad.Int(shellBlob, "rng_calls", 0);
                if (calls < 0 || calls > SaveLoad.MaxRngCalls)
                    throw new SaveLoadException("invalid_save", $"rng_calls must be 0..{SaveLoad.MaxRngCalls}", "payload.shell.rng_calls");
                legacy.Skip(calls);
                rng = legacy;
            }
            if (shellBlob.ContainsKey("battle_serial"))
                battleSerial = SaveLoad.Int(shellBlob, "battle_serial", 0);
        }

        static void ParseClipAmmo(Dictionary<string, object?>? shellBlob)
        {
            if (shellBlob?.GetValueOrDefault("clip_ammo") is not Dictionary<string, object?> saved) return;
            foreach (var pair in saved)
                _ = SaveLoad.ToInt32(pair.Value ?? 0, pair.Key);
        }

        void RestoreIntroduced(Dictionary<string, object?>? shellBlob)
        {
            if (shellBlob?.GetValueOrDefault("introduced_members") is List<object?> introduced)
            {
                _host._introducedMembers.Clear();
                foreach (var item in introduced)
                    if (Convert.ToString(item) is { Length: > 0 } memberId)
                        _host._introducedMembers.Add(memberId);
            }
            else if (_host.Party is not null && _host._introducedMembers.Count == 0)
            {
                foreach (var member in _host.Party.Members)
                    _host._introducedMembers.Add(member.Id);
            }
        }
    }
}

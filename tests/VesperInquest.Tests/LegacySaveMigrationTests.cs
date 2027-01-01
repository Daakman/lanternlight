using System.Text.Json;
using VesperInquest.Core;

static class LegacySaveMigrationTests
{
    public static List<(string Name, Action Body)> RunAll()
    {
        var tests = new List<(string, Action)>();
        void Test(string name, Action body) => tests.Add((name, body));

        Dictionary<string, object?> LegacySnapshot(string name, string homeworld, int maxWounds, int wounds) => new()
        {
            ["name"] = name,
            ["homeworld_id"] = homeworld,
            ["career_id"] = "pyre_warden",
            ["characteristics"] = new Dictionary<string, object?> { ["ws"] = 40, ["bs"] = 40, ["str"] = 30, ["tgh"] = 30, ["agil"] = 40, ["int"] = 30, ["per"] = 30, ["wp"] = 30, ["fel"] = 30 },
            ["skills"] = new Dictionary<string, object?>(),
            ["talents"] = new List<object?>(),
            ["traits"] = new List<object?>(),
            ["gear"] = new List<object?>(),
            ["max_wounds"] = maxWounds,
            ["wounds"] = wounds,
            ["critical_damage"] = 0,
            ["max_critical_damage"] = 10,
            ["corruption"] = 2,
            ["insanity"] = 7,
            ["xp"] = 0,
            ["armour_rating"] = 0,
            ["psychic"] = false,
            ["xp_total"] = 0,
            ["xp_spent"] = 0,
            ["career_rank"] = 1,
            ["career_rank_title"] = "",
            ["blights"] = new List<object?>(),
            ["disorders"] = new List<object?>(),
            ["lost_to_hollow"] = false,
            ["mind_shattered"] = false,
            ["channel_rating"] = 0,
            ["known_powers"] = new List<object?>(),
            ["sustained_powers"] = new List<object?>(),
            ["fate_max"] = 3,
            ["fate_current"] = 1,
            ["fatigue"] = 0,
            ["conditions"] = new Dictionary<string, object?>(),
            ["inventory"] = new List<object?>(),
            ["equipped_armour"] = new List<object?>(),
            ["equipped_gear"] = new List<object?>(),
            ["crowns"] = 0,
            ["influence"] = 41,
        };

        Dictionary<string, object?> LegacyParty() => new()
        {
            ["max_size"] = 4,
            ["members"] = new List<object?>
            {
                new Dictionary<string, object?>
                {
                    ["id"] = "vale",
                    ["name"] = "Acolyte Vale",
                    ["role"] = "pyre_warden",
                    ["formation_slot"] = "front",
                    ["active"] = true,
                    ["snapshot"] = LegacySnapshot("Acolyte Vale", "feral_world", 12, 9),
                },
                new Dictionary<string, object?>
                {
                    ["id"] = "ren",
                    ["name"] = "Ren Odo",
                    ["role"] = "case_scribe",
                    ["formation_slot"] = "rear",
                    ["active"] = true,
                    ["snapshot"] = new Dictionary<string, object?>
                    {
                        ["name"] = "Ren Odo",
                        ["homeworld_id"] = "voidborn",
                        ["career_id"] = "case_scribe",
                        ["characteristics"] = new Dictionary<string, object?> { ["ws"] = 30, ["bs"] = 30, ["str"] = 30, ["tgh"] = 30, ["agil"] = 30, ["int"] = 40, ["per"] = 40, ["wp"] = 40, ["fel"] = 30 },
                        ["skills"] = new Dictionary<string, object?>(),
                        ["talents"] = new List<object?>(),
                        ["traits"] = new List<object?>(),
                        ["gear"] = new List<object?>(),
                        ["max_wounds"] = 11,
                        ["wounds"] = 11,
                        ["critical_damage"] = 0,
                        ["max_critical_damage"] = 10,
                        ["corruption"] = 0,
                        ["insanity"] = 3,
                        ["xp"] = 0,
                        ["armour_rating"] = 0,
                        ["psychic"] = false,
                        ["xp_total"] = 0,
                        ["xp_spent"] = 0,
                        ["career_rank"] = 1,
                        ["career_rank_title"] = "",
                        ["blights"] = new List<object?>(),
                        ["disorders"] = new List<object?>(),
                        ["lost_to_hollow"] = false,
                        ["mind_shattered"] = false,
                        ["channel_rating"] = 0,
                        ["known_powers"] = new List<object?>(),
                        ["sustained_powers"] = new List<object?>(),
                        ["fate"] = 2,
                        ["fatigue"] = 0,
                        ["conditions"] = new Dictionary<string, object?>(),
                        ["inventory"] = new List<object?>(),
                        ["equipped_armour"] = new List<object?>(),
                        ["equipped_gear"] = new List<object?>(),
                        ["crowns"] = 0,
                        ["influence"] = 33,
                    },
                },
            },
            ["leader_id"] = "vale",
            ["seals"] = 2,
            ["shared_stash"] = new List<object?>(),
            ["notes"] = "",
            ["flags"] = new List<object?>(),
        };

        Dictionary<string, object?> LegacyInvestigation() => new()
        {
            ["case_id"] = "unrung_watch",
            ["clock"] = 2,
            ["clues"] = new List<object?>(),
            ["leads"] = new List<object?>(),
            ["heat_events"] = new List<object?>(),
            ["heat"] = 1,
            ["conclusion_lead_id"] = "",
            ["required_lead_ids"] = new List<object?>(),
            ["subtlety"] = 33,
            ["influence"] = new Dictionary<string, object?> { ["vale"] = 30, ["ren"] = 28 },
        };

        Dictionary<string, object?> LegacyV1Envelope()
        {
            var payload = new Dictionary<string, object?>
            {
                ["party"] = LegacyParty(),
                ["investigation_state"] = LegacyInvestigation(),
                ["world_flags"] = new List<object?> { "visited_docks" },
                ["encounter_log"] = new List<object?>
                {
                    new Dictionary<string, object?> { ["id"] = "dock_fight", ["rounds"] = 3, ["insanity_delta"] = 5 },
                    new Dictionary<string, object?> { ["campaign_id"] = "emberreach_arc", ["current_case_id"] = "unrung_watch", ["phase"] = "case", ["cell_insanity"] = 7, ["cell_corruption"] = 4 },
                    new Dictionary<string, object?> { ["shell_screen"] = "Hub", ["seed"] = 42, ["rng_calls"] = 3, ["rng_state"] = 12345 },
                },
            };
            return new Dictionary<string, object?>
            {
                ["schema_version"] = 1,
                ["campaign_id"] = "emberreach_arc",
                ["slot_name"] = "legacy_slot",
                ["saved_at_utc"] = "2026-12-20T00:00:00Z",
                ["checksum"] = SaveLoad.PayloadChecksum(payload),
                ["payload"] = payload,
            };
        }

        Test("legacy v1 save migrates fate, insanity, subtlety, influence, and homeworlds", () =>
        {
            var loaded = SaveLoad.DeserializeSave(LegacyV1Envelope());
            Eq(2, SaveLoad.Int(loaded, "schema_version"));
            var party = (RetinueParty)loaded["party"]!;
            Eq(2, party.Members.Count);

            var vale = party.MemberById("vale")!;
            Eq("bracken_world", vale.Snapshot.HomeworldId);
            Eq(7, vale.Snapshot.Fracture);
            Eq(3, vale.Snapshot.SparksMax);
            Eq(1, vale.Snapshot.SparksCurrent);
            Eq(41, vale.Snapshot.Sway);
            Eq(2, vale.Snapshot.Corruption);

            var ren = party.MemberById("ren")!;
            Eq("shipborn", ren.Snapshot.HomeworldId);
            Eq(3, ren.Snapshot.Fracture);
            Eq(2, ren.Snapshot.SparksMax);
            Eq(2, ren.Snapshot.SparksCurrent);
            Eq(33, ren.Snapshot.Sway);

            var payload = (Dictionary<string, object?>)loaded["payload"]!;
            var investigation = (Dictionary<string, object?>)payload["investigation_state"]!;
            Eq(33, SaveLoad.Int(investigation, "discretion"));
            True(!investigation.ContainsKey("subtlety"), "subtlety key migrated away");
            var sway = (Dictionary<string, object?>)investigation["sway"]!;
            Eq(30, Convert.ToInt32(sway["vale"]));
            True(!investigation.ContainsKey("influence"), "influence key migrated away");

            var campaign = (Dictionary<string, object?>)payload["campaign"]!;
            Eq(7, SaveLoad.Int(campaign, "retinue_fracture"));
            Eq(4, SaveLoad.Int(campaign, "retinue_corruption"));
            True(!campaign.ContainsKey("cell_insanity"), "cell_insanity key migrated away");

            var log = ((List<object?>)payload["encounter_log"]!).Cast<Dictionary<string, object?>>().ToList();
            Eq(1, log.Count);
            Eq(5, SaveLoad.Int(log[0], "fracture_delta"));
            True(!log[0].ContainsKey("insanity_delta"), "insanity_delta key migrated away");
        });

        Test("legacy v2 save with old keys is migrated after checksum verification", () =>
        {
            var payload = new Dictionary<string, object?>
            {
                ["party"] = LegacyParty(),
                ["investigation_state"] = LegacyInvestigation(),
                ["world_flags"] = new List<object?>(),
                ["encounter_log"] = new List<object?>(),
                ["campaign"] = new Dictionary<string, object?>(),
                ["shell"] = new Dictionary<string, object?>(),
            };
            var envelope = new Dictionary<string, object?>
            {
                ["schema_version"] = 2,
                ["campaign_id"] = "emberreach_arc",
                ["slot_name"] = "legacy_v2",
                ["saved_at_utc"] = "2026-12-20T00:00:00Z",
                ["checksum"] = SaveLoad.PayloadChecksum(payload),
                ["payload"] = payload,
            };
            var loaded = SaveLoad.DeserializeSave(envelope);
            var vale = ((RetinueParty)loaded["party"]!).MemberById("vale")!;
            Eq("bracken_world", vale.Snapshot.HomeworldId);
            Eq(7, vale.Snapshot.Fracture);
            Eq(3, vale.Snapshot.SparksMax);
            Eq(1, vale.Snapshot.SparksCurrent);
            Eq(41, vale.Snapshot.Sway);
            var investigation = (Dictionary<string, object?>)((Dictionary<string, object?>)loaded["payload"]!)["investigation_state"]!;
            Eq(33, SaveLoad.Int(investigation, "discretion"));
            True(!investigation.ContainsKey("subtlety"), "subtlety key migrated away");
        });

        Test("MemberSnapshot.FromDict reads legacy fate, insanity, influence, and homeworld ids", () =>
        {
            var snap = MemberSnapshot.FromDict(new Dictionary<string, object?>
            {
                ["name"] = "Old Vale",
                ["homeworld_id"] = "feral_world",
                ["fate_max"] = 4,
                ["fate_current"] = 2,
                ["insanity"] = 9,
                ["influence"] = 55,
                ["max_wounds"] = 12,
                ["wounds"] = 12,
            });
            Eq("bracken_world", snap.HomeworldId);
            Eq(4, snap.SparksMax);
            Eq(2, snap.SparksCurrent);
            Eq(9, snap.Fracture);
            Eq(55, snap.Sway);

            var pool = MemberSnapshot.FromDict(new Dictionary<string, object?>
            {
                ["name"] = "Pool",
                ["homeworld_id"] = "voidborn",
                ["fate_points"] = 3,
                ["max_wounds"] = 10,
                ["wounds"] = 10,
            });
            Eq("shipborn", pool.HomeworldId);
            Eq(3, pool.SparksMax);
            Eq(3, pool.SparksCurrent);

            var plain = MemberSnapshot.FromDict(new Dictionary<string, object?>
            {
                ["name"] = "Plain",
                ["fate"] = 2,
                ["max_wounds"] = 10,
                ["wounds"] = 10,
            });
            Eq(2, plain.SparksMax);
            Eq(2, plain.SparksCurrent);
        });

        Test("Sparks.ReadSparks prefers new keys and falls back to legacy pools", () =>
        {
            var (max, current) = Sparks.ReadSparks(new Dictionary<string, object?> { ["sparks_max"] = 3, ["sparks_current"] = 1, ["fate_max"] = 9 });
            Eq(3, max);
            Eq(1, current);

            var legacy = Sparks.ReadSparks(new Dictionary<string, object?> { ["fate_max"] = 4, ["fate_current"] = 2 });
            Eq(4, legacy.SparksMax);
            Eq(2, legacy.SparksCurrent);

            var points = Sparks.ReadSparks(new Dictionary<string, object?> { ["fate_points"] = 5 });
            Eq(5, points.SparksMax);
            Eq(5, points.SparksCurrent);
        });

        Test("legacy cell ids migrate to retinue ids on load", () =>
        {
            var payload = new Dictionary<string, object?>
            {
                ["party"] = LegacyParty(),
                ["investigation_state"] = LegacyInvestigation(),
                ["world_flags"] = new List<object?> { "pier_nine_cell_named", "choir_cell_named" },
                ["encounter_log"] = new List<object?>(),
                ["campaign"] = new Dictionary<string, object?>
                {
                    ["case_progress"] = new Dictionary<string, object?>
                    {
                        ["current_scene_id"] = "cell_exposed",
                        ["ending_id"] = "cell_exposed",
                        ["flags"] = new List<object?> { "pier_nine_cell_named" },
                        ["visited_scenes"] = new List<object?> { "cell_exposed" },
                        ["resolved_choices"] = new Dictionary<string, object?>
                        {
                            ["cell_exposed"] = new List<object?> { "ask_if_cell_burns" },
                        },
                        ["pending_encounter"] = new Dictionary<string, object?>
                        {
                            ["encounter_id"] = "exposed_cell",
                            ["conflict_id"] = "exposed_cell",
                            ["adversary_ids"] = new List<object?>(),
                            ["difficulty"] = "standard",
                        },
                    },
                    ["completed_endings"] = new List<object?>
                    {
                        new Dictionary<string, object?> { ["case_id"] = "ash_ledger", ["ending_id"] = "cell_exposed" },
                    },
                    ["campaign_flags"] = new List<object?> { "choir_cell_named" },
                    ["epilogue"] = new Dictionary<string, object?> { ["id"] = "cell_burned_vault" },
                    ["step_log"] = new List<object?>
                    {
                        new Dictionary<string, object?> { ["epilogue_id"] = "cell_burned" },
                    },
                },
                ["shell"] = new Dictionary<string, object?>(),
            };
            var envelope = new Dictionary<string, object?>
            {
                ["schema_version"] = 2,
                ["campaign_id"] = "emberreach_arc",
                ["slot_name"] = "legacy_cell_ids",
                ["saved_at_utc"] = "2026-12-20T00:00:00Z",
                ["checksum"] = SaveLoad.PayloadChecksum(payload),
                ["payload"] = payload,
            };
            var loadedPayload = (Dictionary<string, object?>)SaveLoad.DeserializeSave(envelope)["payload"]!;
            True(((List<object?>)loadedPayload["world_flags"]!).Contains("pier_nine_retinue_named"), "world flag migrated");
            True(((List<object?>)loadedPayload["world_flags"]!).Contains("choir_retinue_named"), "choir flag migrated");
            var campaign = (Dictionary<string, object?>)loadedPayload["campaign"]!;
            var progress = (Dictionary<string, object?>)campaign["case_progress"]!;
            Eq("retinue_exposed", SaveLoad.Str(progress, "current_scene_id"));
            Eq("retinue_exposed", SaveLoad.Str(progress, "ending_id"));
            True(((List<object?>)progress["flags"]!).Contains("pier_nine_retinue_named"), "case flag migrated");
            var resolved = (Dictionary<string, object?>)progress["resolved_choices"]!;
            True(resolved.ContainsKey("retinue_exposed"), "resolved scene key migrated");
            True(((List<object?>)resolved["retinue_exposed"]!).Contains("ask_if_retinue_burns"), "resolved choice migrated");
            var pending = (Dictionary<string, object?>)progress["pending_encounter"]!;
            Eq("retinue_exposed", SaveLoad.Str(pending, "encounter_id"));
            Eq("retinue_exposed", SaveLoad.Str(pending, "conflict_id"));
            var endings = ((List<object?>)campaign["completed_endings"]!).Cast<Dictionary<string, object?>>().ToList();
            Eq("retinue_exposed", SaveLoad.Str(endings[0], "ending_id"));
            True(((List<object?>)campaign["campaign_flags"]!).Contains("choir_retinue_named"), "campaign flag migrated");
            Eq("retinue_burned_vault", SaveLoad.Str((Dictionary<string, object?>)campaign["epilogue"]!, "id"));
            var stepLog = ((List<object?>)campaign["step_log"]!).Cast<Dictionary<string, object?>>().ToList();
            Eq("retinue_burned", SaveLoad.Str(stepLog[0], "epilogue_id"));

            // Direct progress import (no envelope) migrates the same ids.
            var restored = CaseEngine.ImportCaseProgressJson(
                "{\"case_id\":\"ash_ledger\",\"current_scene_id\":\"cell_exposed\",\"ending_id\":\"cell_exposed\"," +
                "\"flags\":[\"pier_nine_cell_named\"],\"visited_scenes\":[\"cell_exposed\"]," +
                "\"resolved_choices\":{\"cell_exposed\":[\"ask_if_cell_burns\"]}," +
                "\"pending_encounter\":{\"encounter_id\":\"exposed_cell\",\"conflict_id\":\"exposed_cell\",\"adversary_ids\":[],\"difficulty\":\"standard\"}," +
                "\"resolved_encounters\":[\"exposed_cell\"],\"resolved_conflicts\":[\"exposed_cell\"]," +
                "\"rerolled_choices\":[\"ask_if_cell_burns\"]}");
            Eq("retinue_exposed", restored.CurrentSceneId);
            Eq("retinue_exposed", restored.EndingId);
            True(restored.Flags.Contains("pier_nine_retinue_named"), "direct import flag migrated");
            True(restored.ResolvedChoices.ContainsKey("retinue_exposed"), "direct import resolved key migrated");
            True(restored.ResolvedChoices["retinue_exposed"].Contains("ask_if_retinue_burns"), "direct import choice migrated");
            Eq("retinue_exposed", restored.PendingEncounter!.EncounterId);
            Eq("retinue_exposed", restored.PendingEncounter.ConflictId);
            True(restored.ResolvedEncounters.Contains("retinue_exposed"), "direct import encounter migrated");
            True(restored.RerolledChoices.Contains("ask_if_retinue_burns"), "direct import rerolled choice migrated");
        });

        Test("legacy v1 save migrates ws, bs, and fel characteristic keys to mel, mrk, and prs", () =>
        {
            var loaded = SaveLoad.DeserializeSave(LegacyV1Envelope());
            var party = (RetinueParty)loaded["party"]!;

            var vale = party.MemberById("vale")!;
            Eq(40, vale.Snapshot.Characteristics["mel"]);
            Eq(40, vale.Snapshot.Characteristics["mrk"]);
            Eq(30, vale.Snapshot.Characteristics["prs"]);
            True(!vale.Snapshot.Characteristics.ContainsKey("ws"), "ws migrated away");
            True(!vale.Snapshot.Characteristics.ContainsKey("bs"), "bs migrated away");
            True(!vale.Snapshot.Characteristics.ContainsKey("fel"), "fel migrated away");

            var ren = party.MemberById("ren")!;
            Eq(30, ren.Snapshot.Characteristics["mel"]);
            Eq(30, ren.Snapshot.Characteristics["mrk"]);
            Eq(30, ren.Snapshot.Characteristics["prs"]);
            True(!ren.Snapshot.Characteristics.ContainsKey("ws"), "ren ws migrated away");

            var serializedParty = (Dictionary<string, object?>)((Dictionary<string, object?>)loaded["payload"]!)["party"]!;
            var valeDict = ((List<object?>)serializedParty["members"]!).Cast<Dictionary<string, object?>>().First(member => SaveLoad.Str(member, "id") == "vale");
            var valeSnapshot = (Dictionary<string, object?>)valeDict["snapshot"]!;
            var valeChars = (Dictionary<string, object?>)valeSnapshot["characteristics"]!;
            True(valeChars.ContainsKey("mel") && valeChars.ContainsKey("mrk") && valeChars.ContainsKey("prs"), "serialized characteristics use new ids");
            True(!valeChars.ContainsKey("ws") && !valeChars.ContainsKey("bs") && !valeChars.ContainsKey("fel"), "serialized characteristics drop old ids");
        });

        Test("MemberSnapshot.FromDict normalizes legacy characteristic ids and new keys win", () =>
        {
            var snap = MemberSnapshot.FromDict(new Dictionary<string, object?>
            {
                ["name"] = "Old Keys",
                ["characteristics"] = new Dictionary<string, object?> { ["ws"] = 41, ["bs"] = 42, ["fel"] = 43 },
                ["characteristic_advances"] = new Dictionary<string, object?> { ["ws"] = 1, ["mrk"] = 2 },
                ["max_wounds"] = 12,
                ["wounds"] = 12,
            });
            Eq(41, snap.Characteristics["mel"]);
            Eq(42, snap.Characteristics["mrk"]);
            Eq(43, snap.Characteristics["prs"]);
            True(!snap.Characteristics.ContainsKey("ws"), "ws normalized away");
            Eq(1, snap.CharacteristicAdvances["mel"]);
            Eq(2, snap.CharacteristicAdvances["mrk"]);

            var both = MemberSnapshot.FromDict(new Dictionary<string, object?>
            {
                ["name"] = "Both Keys",
                ["characteristics"] = new Dictionary<string, object?> { ["ws"] = 10, ["mel"] = 20, ["bs"] = 11, ["mrk"] = 21 },
                ["max_wounds"] = 12,
                ["wounds"] = 12,
            });
            Eq(20, both.Characteristics["mel"]);
            Eq(21, both.Characteristics["mrk"]);
        });

        Test("legacy shell fate keys migrate to sparks keys on load", () =>
        {
            var payload = new Dictionary<string, object?>
            {
                ["party"] = LegacyParty(),
                ["investigation_state"] = LegacyInvestigation(),
                ["world_flags"] = new List<object?>(),
                ["encounter_log"] = new List<object?>(),
                ["campaign"] = new Dictionary<string, object?>(),
                ["shell"] = new Dictionary<string, object?>
                {
                    ["fate_declined"] = new List<object?> { "vale" },
                    ["pending_fate_member"] = "ren",
                },
            };
            var envelope = new Dictionary<string, object?>
            {
                ["schema_version"] = 2,
                ["campaign_id"] = "emberreach_arc",
                ["slot_name"] = "legacy_shell_keys",
                ["saved_at_utc"] = "2026-12-20T00:00:00Z",
                ["checksum"] = SaveLoad.PayloadChecksum(payload),
                ["payload"] = payload,
            };
            var loadedPayload = (Dictionary<string, object?>)SaveLoad.DeserializeSave(envelope)["payload"]!;
            var shell = (Dictionary<string, object?>)loadedPayload["shell"]!;
            True(((List<object?>)shell["sparks_declined"]!).Contains("vale"), "fate_declined migrated");
            Eq("ren", SaveLoad.Str(shell, "pending_sparks_member"));
            True(!shell.ContainsKey("fate_declined"), "fate_declined migrated away");
            True(!shell.ContainsKey("pending_fate_member"), "pending_fate_member migrated away");
        });

        Test("legacy tactical ws, bs, ws_bonus, and total_bs_modifier keys still load", () =>
        {
            var combatant = LoopCombatant.FromJson(JsonSerializer.SerializeToElement(new Dictionary<string, object?>
            {
                ["id"] = "legacy", ["faction"] = "opposition", ["agility"] = 20,
                ["ws"] = 33, ["bs"] = 44, ["tgh"] = 20,
                ["wounds"] = 8, ["wounds_max"] = 8, ["armour"] = 0,
                ["weapon_damage_sides"] = 10, ["weapon_bonus"] = 0, ["weapon_pen"] = 0, ["weapon_range"] = 1,
            }));
            Eq(33, combatant.Melee);
            Eq(44, combatant.Marksmanship);

            var pending = PendingReactionState.FromJson(JsonSerializer.SerializeToElement(new Dictionary<string, object?>
            {
                ["attacker_id"] = "a", ["defender_id"] = "d", ["ws_bonus"] = 5, ["total_bs_modifier"] = -3,
            }));
            Eq(5, pending.MeleeBonus);
            Eq(-3, pending.TotalMarksmanshipModifier);

            var pendingDict = PendingReactionState.FromDictionary(new Dictionary<string, object?>
            {
                ["attacker_id"] = "a", ["defender_id"] = "d", ["ws_bonus"] = 6, ["total_bs_modifier"] = 2,
            });
            Eq(6, pendingDict.MeleeBonus);
            Eq(2, pendingDict.TotalMarksmanshipModifier);

            var current = PendingReactionState.FromJson(JsonSerializer.SerializeToElement(new Dictionary<string, object?>
            {
                ["attacker_id"] = "a", ["defender_id"] = "d", ["mel_bonus"] = 7, ["ws_bonus"] = 99,
                ["total_mrk_modifier"] = 4, ["total_bs_modifier"] = -9,
            }));
            Eq(7, current.MeleeBonus);
            Eq(4, current.TotalMarksmanshipModifier);
        });

        Test("legacy tactical critical_injuries without band or rider migrate to the Wound Severity track", () =>
        {
            var combatant = LoopCombatant.FromJson(JsonSerializer.SerializeToElement(new Dictionary<string, object?>
            {
                ["id"] = "legacy", ["faction"] = "opposition", ["agility"] = 20,
                ["mel"] = 20, ["mrk"] = 20, ["tgh"] = 20,
                ["wounds"] = 0, ["wounds_max"] = 8, ["armour"] = 0,
                ["weapon_damage_sides"] = 10, ["weapon_bonus"] = 0, ["weapon_pen"] = 0, ["weapon_range"] = 1,
                ["critical_damage"] = 5, ["max_critical_damage"] = 10,
                ["hit_location"] = "head",
                ["critical_injuries"] = new List<object?>
                {
                    new Dictionary<string, object?>
                    {
                        ["severity"] = 5, ["location"] = "head", ["damage_type"] = "energy",
                        ["description"] = "A legacy head entry.", ["instant_death"] = false,
                        ["effects"] = new Dictionary<string, object?> { ["stunned_rounds"] = 2, ["bleeding"] = false, ["limb_disabled"] = false, ["fatigue"] = 1 },
                    },
                    new Dictionary<string, object?>
                    {
                        ["severity"] = 2, ["location"] = "body", ["damage_type"] = "impact",
                        ["description"] = "A legacy body entry.", ["instant_death"] = false,
                    },
                },
            }));
            Eq(5, combatant.CriticalDamage);
            Eq(2, combatant.CriticalInjuries.Count);
            Eq("maimed", SaveLoad.Str(combatant.CriticalInjuries[0], "band"));
            Eq("Maimed", SaveLoad.Str(combatant.CriticalInjuries[0], "band_label"));
            Eq("burning", SaveLoad.Str(combatant.CriticalInjuries[0], "rider"));
            Eq("staggered", SaveLoad.Str(combatant.CriticalInjuries[1], "band"));
            True(combatant.CriticalInjuries[1].ContainsKey("rider"), "impact rider migrated as a present null");
            True(combatant.CriticalInjuries[1]["rider"] is null, "impact has no rider");
        });

        Test("legacy party snapshots with overflow critical_damage and legacy crit fields load clamped", () =>
        {
            var snap = MemberSnapshot.FromDict(new Dictionary<string, object?>
            {
                ["name"] = "Old Scarred", ["max_wounds"] = 12, ["wounds"] = 0,
                ["critical_damage"] = 14, ["max_critical_damage"] = 10,
                ["hit_location"] = "head",
                ["critical_injuries"] = new List<object?>
                {
                    new Dictionary<string, object?> { ["severity"] = 10, ["location"] = "head", ["damage_type"] = "impact", ["instant_death"] = true },
                },
            });
            Eq(10, snap.CriticalDamage);
            True(snap.Dead, "overflow past the cap loads as dead, not as an error");

            var party = LegacyParty();
            var valeMember = (Dictionary<string, object?>)((List<object?>)party["members"]!)[0]!;
            var valeSnapshot = (Dictionary<string, object?>)valeMember["snapshot"]!;
            valeSnapshot["critical_damage"] = 12;
            var payload = new Dictionary<string, object?>
            {
                ["party"] = party,
                ["investigation_state"] = LegacyInvestigation(),
                ["world_flags"] = new List<object?>(),
                ["encounter_log"] = new List<object?>(),
                ["campaign"] = new Dictionary<string, object?>(),
                ["shell"] = new Dictionary<string, object?>(),
            };
            var envelope = new Dictionary<string, object?>
            {
                ["schema_version"] = 2,
                ["campaign_id"] = "emberreach_arc",
                ["slot_name"] = "legacy_crit",
                ["saved_at_utc"] = "2026-12-20T00:00:00Z",
                ["checksum"] = SaveLoad.PayloadChecksum(payload),
                ["payload"] = payload,
            };
            var loaded = SaveLoad.DeserializeSave(envelope);
            var vale = ((RetinueParty)loaded["party"]!).MemberById("vale")!;
            Eq(10, vale.Snapshot.CriticalDamage);
        });

        return tests;
    }

    static void Eq<T>(T expected, T actual, string what = "")
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
            throw new InvalidOperationException($"{what} expected {expected}, got {actual}");
    }

    static void True(bool condition, string what = "")
    {
        if (!condition) throw new InvalidOperationException(what is { Length: > 0 } w ? w : "expected true");
    }
}

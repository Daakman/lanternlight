using System.Text.Json;
using System.Text.RegularExpressions;

namespace Lanternfall.Core;

public sealed partial class GameShell
{
    /// <summary>Owns character creation flow, draft state, option builders,
    /// rolling/allocation/confirmation helpers, and chargen view construction
    /// for <see cref="GameShell"/>.</summary>
    sealed class CharGenController
    {
        static readonly string[] CharGenSteps =
        [
            "Name", "Homeworld", "Background", "Career", "Characteristics",
            "Skill and Talent", "Omen", "Starting Equipment", "Retinue",
        ];

        readonly GameShell _host;
        CharGenDraft _draft = new();
        readonly List<CharGenResult> _recruits = [];

        public CharGenController(GameShell host) => _host = host;

        internal void ResetForNewCampaign()
        {
            _draft = new CharGenDraft { Name = _host._shellContent.DefaultLeadName };
            _recruits.Clear();
        }

        internal void PrepareQuickSkirmish()
        {
            _recruits.Clear();
            foreach (var recruit in _host._shellContent.SkirmishRecruits("title"))
                _recruits.Add(CharGen.GenerateRandomAcolyte(_host._chargenCatalog, recruit.Name, _host.Seed + recruit.SeedOffset));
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
                CanRollOmenPackage = !_draft.OmenPackageRolled,
                Homeworlds = Options(_host._chargenCatalog.Root.GetProperty("homeworlds")),
                Backgrounds = Options(_host._chargenCatalog.Root.GetProperty("backgrounds")),
                Careers = Options(_host._chargenCatalog.Root.GetProperty("careers")),
                Recruits = _recruits.Select((r, i) => new ShellPartyRow
                {
                    Id = MemberId(r.Member.Name, i),
                    Name = r.Member.Name,
                    Role = _host.CareerDisplayName(r.Member.CareerId, r.Member.CareerRankTitle),
                    Wounds = r.Member.Wounds,
                    MaxWounds = r.Member.MaxWounds,
                    Corruption = r.Member.Corruption,
                    Insanity = r.Member.Insanity,
                }).ToList(),
            };
            if (_draft.BackgroundId is not null)
            {
                var background = ById(_host._chargenCatalog.Root.GetProperty("backgrounds"), _draft.BackgroundId);
                view.Skills = StrList(background, "skill_options").Select(id => new ShellOption { Id = id, Label = _host.SkillLabel(id, ""), Detail = SkillHelp(id) }).ToList();
                view.Talents = StrList(background, "talent_options").Select(id => new ShellOption { Id = id, Label = TalentLabel(id), Detail = TalentHelp(id) }).ToList();
            }
            if (_draft.OmenRoll is int omen)
            {
                var omenRow = CharGen.LookupOmen(omen, _host._chargenCatalog);
                view.OmenName = omenRow.GetProperty("name").GetString() ?? "";
                view.OmenDescription = FormatOmenText(omenRow);
            }
            view.BaselineGearNote = BaselineGearNote();
            if (_host._chargenCatalog.Root.TryGetProperty("starting_loadouts", out var loadouts) && loadouts.ValueKind == JsonValueKind.Array)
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

        public void SetCharGenName(string name)
        {
            _draft.Name = name?.Trim() ?? "";
            _host.LastError = "";
        }

        public void SelectHomeworld(string id) { _draft.HomeworldId = id; _host.LastError = ""; }
        public void SelectBackground(string id)
        {
            _draft.BackgroundId = id;
            _draft.SkillChoice = null;
            _draft.TalentChoice = null;
            _host.LastError = "";
        }
        public void SelectCareer(string id) { _draft.CareerId = id; _host.LastError = ""; }
        public void SetStatMode(string mode)
        {
            _draft.StatMode = mode is "point_buy" ? "point_buy" : "rolled";
            if (_draft.StatMode == "point_buy" && _draft.PointBuy.Count == 0)
                ResetPointBuy();
            _host.LastError = "";
        }
        public void SelectSkill(string id) { _draft.SkillChoice = id; _host.LastError = ""; }
        public void SelectTalent(string id) { _draft.TalentChoice = id; _host.LastError = ""; }
        public void SelectLoadout(string id) { _draft.LoadoutId = id; _host.LastError = ""; }

        public void RollCharacteristics()
        {
            if (_draft.HomeworldId is null) { _host.Fail("choose a homeworld first"); return; }
            _draft.RollSeed = _host.Seed + _recruits.Count + _draft.Step;
            var rolled = CharGen.RollCharacteristics(_host._chargenCatalog, _draft.HomeworldId, _draft.RollSeed.Value);
            _draft.Characteristics = new Dictionary<string, int>((Dictionary<string, int>)rolled["characteristics"]!);
            _draft.StatMode = "rolled";
            _host.LastMessage = "Characteristics rolled.";
            _host.LastError = "";
        }

        public void SetPointBuy(string characteristic, int points)
        {
            if (!CharIds.Contains(characteristic)) { _host.Fail("unknown characteristic"); return; }
            _draft.PointBuy[characteristic] = Math.Clamp(points, 0, 15);
            _draft.StatMode = "point_buy";
            if (_draft.HomeworldId is not null && PointBuyRemaining() == 0)
            {
                try
                {
                    var bought = CharGen.AllocatePointBuy(_host._chargenCatalog, _draft.PointBuy, _draft.HomeworldId);
                    _draft.Characteristics = new Dictionary<string, int>((Dictionary<string, int>)bought["characteristics"]!);
                    _host.LastError = "";
                }
                catch (CharGenException ex) { _host.Fail(ex.Message); }
            }
        }

        public void RollOmenPackage()
        {
            if (_draft.OmenPackageRolled)
            {
                _host.Fail("Wounds, Lantern-Sparks, and omen can each be rolled only once.");
                return;
            }
            _draft.WoundsRoll = _host._rng.Next(1, 6);
            _draft.SparksRoll = _host._rng.Next(1, 11);
            _draft.OmenRoll = _host._rng.Next(1, 101);
            _draft.OmenPackageRolled = true;
            _host.LastMessage = $"Wounds {_draft.WoundsRoll}, Lantern-Sparks {_draft.SparksRoll}, omen {_draft.OmenRoll}.";
            _host.LastError = "";
        }

        public bool AdvanceCharGen()
        {
            try
            {
                if (!CanAdvanceCharGen()) { _host.Fail("complete this step first"); return false; }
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
                _host.LastError = "";
                return true;
            }
            catch (CharGenException ex) { _host.Fail(ex.Message); return false; }
            catch (ShellRuleException ex) { _host.Fail(ex.Message); return false; }
        }

        public void BackCharGen()
        {
            if (_draft.Step == 8 && _recruits.Count > 0)
            {
                _draft.Step = 7;
                return;
            }
            if (_draft.Step == 0)
            {
                if (_recruits.Count > 0)
                    _draft.Step = 8;
                return;
            }
            _draft.Step = Math.Max(0, _draft.Step - 1);
        }

        public void AddCompanion()
        {
            if (_recruits.Count == 0) { _host.Fail("create the lead acolyte first"); return; }
            if (_recruits.Count >= 4) { _host.Fail("the retinue is full"); return; }
            _host.Fail("companions join after they are introduced in the case, starting with Acolyte Bren at the Magister's briefing");
        }

        public bool FinishCharGen()
        {
            try
            {
                if (_host.CampaignState is not null || _host.Screen != ShellScreen.CharGen)
                {
                    _host.Fail("character creation is already finished");
                    return false;
                }
                if (_recruits.Count == 0 || _draft.Step == 7) CommitRecruit();
                var party = BuildParty(_recruits);
                _host.Party = party;
                foreach (var member in party.Members)
                {
                    _host._loadout.EnsureFieldIssue(member.Snapshot);
                    _host._introducedMembers.Add(member.Id);
                }
                _host.OfferBren();
                var seals = Math.Max(1, _recruits.Sum(r => Convert.ToInt32(r.Summary.GetValueOrDefault("starting_seals") ?? 0)));
                party.Seals = seals;
                var hub = Downtime.CreateHub(party, new Dictionary<string, object?> { ["subtlety"] = 50, ["heat"] = 0 },
                    "emberreach_arc", _host.Seed, 40, _host._downtime);
                _host.CampaignState = Campaign.StartCampaign(_host._campaign, hub, 50, seals, _host.Seed, 40, party, "emberreach_arc", _host._dataDir);
                _host.ClearPausedScene();
                _host.SyncPartySeals();
                _host.Screen = ShellScreen.Case;
                _host.LastMessage = "The Emberreach Arc opens in the Magister's Study.";
                _host.LastError = "";
                return true;
            }
            catch (CharGenException ex) { _host.Fail(ex.Message); return false; }
            catch (PartyException ex) { _host.Fail(ex.Message); return false; }
            catch (DowntimeException ex) { _host.Fail(ex.Message); return false; }
            catch (CampaignException ex) { _host.Fail(ex.Message); return false; }
            catch (ShellRuleException ex) { _host.Fail(ex.Message); return false; }
        }

        internal CellParty BuildParty() => BuildParty(_recruits);

        void CommitRecruit()
        {
            if (string.IsNullOrWhiteSpace(_draft.Name)) throw new ShellRuleException("chargen_incomplete", "name is required");
            if (_draft.HomeworldId is null || _draft.BackgroundId is null || _draft.CareerId is null)
                throw new ShellRuleException("chargen_incomplete", "homeworld, background, and career are required");
            if (_draft.SkillChoice is null || _draft.TalentChoice is null)
                throw new ShellRuleException("chargen_incomplete", "skill and talent choices are required");
            if (string.IsNullOrWhiteSpace(_draft.LoadoutId))
                throw new ShellRuleException("chargen_incomplete", "starting equipment is required");
            if (_draft.StatMode == "rolled" && _draft.Characteristics.Count == 0)
                RollCharacteristics();
            if (_draft.OmenRoll is null) RollOmenPackage();
            Dictionary<string, int>? allocations = _draft.StatMode == "point_buy" ? _draft.PointBuy : null;
            var built = CharGen.BuildCharacter(
                _host._chargenCatalog, _draft.Name, _draft.HomeworldId, _draft.BackgroundId, _draft.CareerId, _draft.StatMode,
                allocations, seed: _draft.RollSeed ?? (_host.Seed + _recruits.Count), talentChoice: _draft.TalentChoice, skillChoice: _draft.SkillChoice,
                woundsRoll: _draft.WoundsRoll, sparksRoll: _draft.SparksRoll, omenRoll: _draft.OmenRoll,
                loadoutId: _draft.LoadoutId);
            TalentRules.ApplyStartingTalentEffects(built.Member, _host._gameData);
            if (_recruits.Count > 0 && _draft.Step >= 7)
                _recruits[^1] = built;
            else
                _recruits.Add(built);
            _host.LastMessage = $"{built.Member.Name} is sworn in.";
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
            _host._chargenCatalog.Root.GetProperty("rules").GetProperty("point_buy_free_points").GetInt32();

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
                var omenRow = CharGen.LookupOmen(omen, _host._chargenCatalog);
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
            var homeworld = ById(_host._chargenCatalog.Root.GetProperty("homeworlds"), _draft.HomeworldId);
            var omenRow = CharGen.LookupOmen(omen, _host._chargenCatalog);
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
                var row = ById(_host._chargenCatalog.Root.GetProperty(catalog), id);
                foreach (var gearId in StrList(row, "starting_gear"))
                    if (!ids.Contains(gearId)) ids.Add(gearId);
            }
            AddFrom("homeworlds", _draft.HomeworldId);
            AddFrom("backgrounds", _draft.BackgroundId);
            AddFrom("careers", _draft.CareerId);
            var names = ids.Select(id => _host._loadout.GearById(id)?.GetProperty("name").GetString() ?? Pretty(id)).ToList();
            if (names.Count == 0)
                return "Baseline Lanternate issue from homeworld, background, and career stays in the kit beside the loadout you choose.";
            return "Baseline Lanternate issue already in the kit: " + string.Join(", ", names) + ". Those items stay beside the loadout you choose.";
        }

        static CellParty BuildParty(List<CharGenResult> recruits)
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

        static string MemberId(string name, int index)
        {
            var slug = Regex.Replace(name.ToLowerInvariant(), "[^a-z0-9]+", "_").Trim('_');
            if (string.IsNullOrEmpty(slug)) slug = "acolyte";
            return $"{slug}_{index + 1}";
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
            foreach (var talent in _host._gameData["talents"].GetProperty("talents").EnumerateArray())
                if (talent.GetProperty("id").GetString() == id)
                    return talent.GetProperty("name").GetString() ?? Pretty(id);
            return Pretty(id);
        }

        string TalentHelp(string id)
        {
            foreach (var talent in _host._gameData["talents"].GetProperty("talents").EnumerateArray())
                if (talent.GetProperty("id").GetString() == id)
                    return talent.TryGetProperty("description", out var desc) ? desc.GetString() ?? "" : "";
            return "";
        }

        string SkillHelp(string id)
        {
            foreach (var skill in _host._gameData["skills"].GetProperty("skills").EnumerateArray())
                if (skill.GetProperty("id").GetString() == id)
                    return skill.TryGetProperty("description", out var desc) ? desc.GetString() ?? "" : "";
            return "";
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
            public bool OmenPackageRolled { get; set; }
            public string? LoadoutId { get; set; }
            public int? RollSeed { get; set; }
        }
    }
}

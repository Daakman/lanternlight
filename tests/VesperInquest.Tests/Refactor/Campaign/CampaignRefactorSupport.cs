using System.Text.Json;
using VesperInquest.Core;

static class CampaignRefactorSupport
{
    public static string DataDir => TestPaths.FindDataDir();

    public static GameData Rules => GameData.LoadFromDirectory(DataDir);

    public static DowntimeCatalog Catalog => Downtime.LoadDowntime(Path.Combine(DataDir, "downtime.json"));

    public static JsonElement AshLedger => CaseEngine.LoadCase(Path.Combine(DataDir, "cases", "ash_ledger.json"));

    public static CampaignCatalog Emberreach => Campaign.LoadCampaign(dataDir: DataDir);

    public static void CEq<T>(T expected, T actual, string what = "")
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
            throw new InvalidOperationException($"{what} expected {expected}, got {actual}");
    }

    public static void CTrue(bool condition, string what = "")
    {
        if (!condition)
            throw new InvalidOperationException(what.Length > 0 ? what : "expected true");
    }

    public static void CSeq(IEnumerable<string> expected, IEnumerable<string> actual, string what = "")
    {
        var left = expected.ToList();
        var right = actual.ToList();
        if (!left.SequenceEqual(right))
            throw new InvalidOperationException($"{what} expected [{string.Join(",", left)}], got [{string.Join(",", right)}]");
    }

    public static void CThrowsCase(Action body, string code)
    {
        try { body(); }
        catch (CaseEngineException ex) when (ex.Code == code) { return; }
        throw new InvalidOperationException($"expected CaseEngineException {code}");
    }

    public static void CThrowsCampaign(Action body, string code)
    {
        try { body(); }
        catch (CampaignException ex) when (ex.Code == code) { return; }
        throw new InvalidOperationException($"expected CampaignException {code}");
    }

    public static void CThrowsDowntime(Action body, string code)
    {
        try { body(); }
        catch (DowntimeException ex) when (ex.Code == code) { return; }
        throw new InvalidOperationException($"expected DowntimeException {code}");
    }

    public static List<string> ChoiceIds(JsonElement caseDef, CaseRunState state) =>
        CaseEngine.GetAvailableChoices(caseDef, state).Select(choice => choice.GetProperty("id").GetString()!).ToList();

    public static JsonElement Parse(string json) => JsonDocument.Parse(json).RootElement.Clone();

    public static Dictionary<string, object?> Member(
        string id,
        string name,
        int sway = 25,
        int tgh = 35,
        int per = 38,
        int wp = 42,
        int intel = 40,
        int prs = 36,
        int wounds = 12,
        int fatigue = 0,
        int crit = 0,
        int corruption = 0,
        int fracture = 0,
        int xp = 400,
        bool dead = false,
        bool lost = false,
        bool shattered = false,
        bool active = true)
    {
        return new Dictionary<string, object?>
        {
            ["id"] = id,
            ["name"] = name,
            ["role"] = "acolyte",
            ["formation_slot"] = "mid",
            ["active"] = active,
            ["snapshot"] = new Dictionary<string, object?>
            {
                ["name"] = name,
                ["career_id"] = "case_scribe",
                ["homeworld_id"] = "lantern_archive",
                ["max_wounds"] = 12,
                ["wounds"] = wounds,
                ["fatigue"] = fatigue,
                ["critical_damage"] = dead ? 10 : crit,
                ["max_critical_damage"] = 10,
                ["corruption"] = corruption,
                ["fracture"] = fracture,
                ["xp"] = xp,
                ["xp_total"] = xp,
                ["xp_spent"] = 0,
                ["career_rank"] = 1,
                ["sway"] = sway,
                ["lost_to_hollow"] = lost,
                ["mind_shattered"] = shattered,
                ["characteristics"] = new Dictionary<string, object?>
                {
                    ["mel"] = 35, ["mrk"] = 35, ["str"] = 30, ["tgh"] = tgh, ["agil"] = 35,
                    ["int"] = intel, ["per"] = per, ["wp"] = wp, ["prs"] = prs,
                },
                ["skills"] = new Dictionary<string, object?>
                {
                    ["awareness"] = 10, ["mettle"] = 10, ["resistance"] = 10, ["lore_fall"] = 10,
                    ["artifice"] = 10, ["diplomacy"] = 10, ["wits"] = 10, ["interrogation"] = 10,
                    ["sleight_of_hand"] = 10, ["lore_hollow"] = 10,
                },
                ["talents"] = new List<object?>(),
                ["inventory"] = new List<object?>(),
            },
        };
    }

    public static CampaignHubState Hub(params Dictionary<string, object?>[] members) =>
        Downtime.CreateHub(members.Cast<object?>().ToList(), campaignId: "emberreach_arc", seed: 42, sway: 40, data: Catalog);

    public static MemberSnapshot Snapshot(Dictionary<string, object?> member) =>
        MemberSnapshot.FromDict((Dictionary<string, object?>)member["snapshot"]!);

    public static uint CycleSeed(CampaignHubState hub)
    {
        const uint mask = 4294967295u;
        var mixed = ((uint)hub.Seed & mask) ^ Lcg.Fnv1a32(hub.CampaignId);
        mixed ^= (((uint)hub.Cycle & mask) * 2246822519u) & mask;
        return mixed & mask;
    }

    public static uint MeterSeed(CampaignHubState hub) =>
        ((uint)hub.Seed) ^ Lcg.Fnv1a32($"{hub.CampaignId}:{hub.Cycle}:case_meters");

    public static int TwoDraw(IRng rng) => rng.RandInt(0, 9) * 10 + rng.RandInt(1, 10);

    public static JsonElement GateCase() => Parse(
        """
        {
          "id": "gate_case",
          "title": "Gate Case",
          "start_scene": "hub",
          "scenes": {
            "hub": {
              "id": "hub",
              "title": "Hub",
              "text": "A quiet room.",
              "text_variants": [
                "skip-me",
                { "requires_flags": ["ready"], "text": "Flag text." },
                { "requires_clues": ["mark"], "forbids_flags": ["blocked"], "text": "Clue text." }
              ],
              "choices": [
                { "id": "need_flag", "label": "Need flag", "next_scene": "hub", "requires_flags": ["ready"] },
                { "id": "forbid_flag", "label": "Forbid flag", "next_scene": "hub", "forbids_flags": ["blocked"] },
                { "id": "need_clue", "label": "Need clue", "next_scene": "hub", "requires_clues": ["mark"] },
                { "id": "forbid_clue", "label": "Forbid clue", "next_scene": "hub", "forbids_clues": ["spoiled"] },
                { "id": "need_disc", "label": "Need discretion", "next_scene": "hub", "min_discretion": 60 },
                { "id": "need_seals", "label": "Need seals", "next_scene": "hub", "min_seals": 1 },
                { "id": "need_heat", "label": "Need heat", "next_scene": "hub", "min_heat": 5 },
                { "id": "cap_heat", "label": "Cap heat", "next_scene": "hub", "max_heat": 3 },
                { "id": "mark_ready", "label": "Mark ready", "next_scene": "hub", "effects": { "add_flags": ["ready"], "add_clues": ["mark"], "discretion_delta": 20, "heat_delta": 9 } },
                {
                  "id": "probe_check",
                  "label": "Probe check",
                  "skill_check": { "skill": "awareness", "modifier": 5 },
                  "on_success": { "next_scene": "hub", "text": "Probe held." },
                  "on_failure": { "next_scene": "hub", "text": "Probe slipped." }
                },
                {
                  "id": "open_fight",
                  "label": "Open fight",
                  "next_scene": "hub",
                  "effects": {
                    "encounter": {
                      "encounter_id": "gate_knives",
                      "adversary_ids": ["gutter_knife_pack"],
                      "conflict_id": "gate_floor"
                    }
                  }
                },
                {
                  "id": "skill_fight",
                  "label": "Skill fight",
                  "skill_check": { "skill": "awareness", "modifier": 0 },
                  "on_success": { "next_scene": "hub", "text": "Held." },
                  "on_failure": {
                    "next_scene": "hub",
                    "text": "Knives.",
                    "encounter": {
                      "encounter_id": "gate_knives",
                      "adversary_ids": ["gutter_knife_pack"],
                      "conflict_id": "gate_floor"
                    }
                  }
                },
                { "id": "leave", "label": "Leave", "next_scene": "end" }
              ]
            },
            "end": {
              "id": "end",
              "title": "End",
              "text": "Done.",
              "ending": true,
              "choices": [],
              "debrief": { "xp_reward": 10, "sway_reward": 1, "ending_tier": "clean", "summary": "Closed." }
            }
          }
        }
        """);

    public static CaseRunState AtPier(JsonElement caseDef)
    {
        var state = CaseEngine.StartCase(caseDef);
        CaseEngine.ApplyChoice(caseDef, state, "depart_for_pier_nine");
        return state;
    }

    public static CaseRunState AtTally(JsonElement caseDef)
    {
        var state = AtPier(caseDef);
        CaseEngine.ApplyChoice(caseDef, state, "take_quiet_brief");
        CaseEngine.ApplyChoice(caseDef, state, "search_pilings", 20, 50);
        CaseEngine.ApplyChoice(caseDef, state, "follow_ash_stain");
        return state;
    }

    public static void PlayAshClean(CampaignCatalog campaign, CampaignRunState state, bool settleOnComplete = true)
    {
        void Step(string id, int? roll = null, int? target = null, int assistants = 0)
        {
            if (state.CaseState?.PendingEncounter is not null)
                CaseEngine.ResolvePendingEncounter(state.CaseState, "victory");
            Campaign.ApplyCampaignChoice(campaign, state, id, roll, target, assistants, settleOnComplete: settleOnComplete);
        }
        Step("depart_for_pier_nine");
        Step("take_quiet_brief");
        Step("search_pilings", 20, 50);
        Step("follow_ash_stain");
        Step("decode_ash_ledger", 48, 40, 1);
        Step("tally_to_warehouse");
        Step("infiltrate_stacks", 25, 45);
        Step("warehouse_to_shrine");
        Step("read_rite", 30, 45);
        Step("shrine_to_confrontation");
        Step("quiet_purge");
    }
}

sealed class CampaignScriptRng : IRng
{
    readonly Queue<int> _values;
    public int Calls { get; private set; }
    public List<(int Min, int Max, int Value)> Draws { get; } = [];

    public CampaignScriptRng(params int[] values) => _values = new Queue<int>(values);

    public int RandInt(int minInclusive, int maxInclusive)
    {
        if (_values.Count == 0)
            throw new InvalidOperationException("scripted RNG exhausted");
        var value = _values.Dequeue();
        if (value < minInclusive || value > maxInclusive)
            throw new InvalidOperationException($"stub {value} outside [{minInclusive},{maxInclusive}]");
        Calls++;
        Draws.Add((minInclusive, maxInclusive, value));
        return value;
    }
}

sealed class CampaignMeterRng : IRng
{
    public uint State { get; set; }
    public int Calls { get; private set; }
    public CampaignMeterRng(uint seed) => State = seed;

    public int RandInt(int minInclusive, int maxInclusive)
    {
        if (maxInclusive < minInclusive)
            throw new CampaignException("invalid_rng", "randint bounds are inverted");
        State = Lcg.LcgNext(State);
        Calls++;
        return Lcg.RangeInclusive(State, minInclusive, maxInclusive);
    }
}

namespace VesperInquest.Core;

public sealed partial class GameShell
{
    /// <summary>Owns Safe House XP spending: member selection, advance lists,
    /// purchases, and the Spend Experience view for <see cref="GameShell"/>.</summary>
    sealed class ProgressionController
    {
        readonly GameShell _host;
        string _memberId = "";
        ShellScreen _returnScreen = ShellScreen.Hub;

        public ProgressionController(GameShell host) => _host = host;

        public void OpenSpendXp(string? memberId = null)
        {
            if (_host.CampaignState is null) { _host.Fail("no campaign"); return; }
            _returnScreen = _host.Screen is ShellScreen.SpendXp ? _returnScreen : _host.Screen;
            _memberId = memberId ?? FirstIntroducedId() ?? "";
            _host.Screen = ShellScreen.SpendXp;
            _host.LastError = "";
        }

        public void CloseSpendXp()
        {
            _host.Screen = _returnScreen is ShellScreen.SpendXp ? ShellScreen.Hub : _returnScreen;
            _host.LastError = "";
        }

        public SpendXpView SpendXp()
        {
            var hub = _host.RequireHub();
            var members = IntroducedMembers(hub);
            if (members.Count == 0) throw new ShellRuleException("no_retinue", "no retinue");
            if (string.IsNullOrEmpty(_memberId) || members.All(member => SaveLoad.Str(member, "id") != _memberId))
                _memberId = SaveLoad.Str(members[0], "id");
            var selected = members.First(member => SaveLoad.Str(member, "id") == _memberId);
            var snapshot = SnapshotOf(selected);
            Progression.EnsureProgressionState(snapshot, _host._gameData);
            var view = new SpendXpView
            {
                MemberId = _memberId,
                MemberName = SaveLoad.Str(selected, "name", snapshot.Name),
                XpAvailable = snapshot.XpAvailable,
                XpTotal = snapshot.XpTotal,
                CareerRankTitle = snapshot.CareerRankTitle,
                Summary = $"{SaveLoad.Str(selected, "name", snapshot.Name)} has {snapshot.XpAvailable} XP to spend. Lifetime XP {snapshot.XpTotal}. Rank {snapshot.CareerRank}: {snapshot.CareerRankTitle}.",
                ReturnLabel = "Return to the Safe House",
            };
            foreach (var member in members)
            {
                var snap = SnapshotOf(member);
                view.Party.Add(new ShellPartyRow
                {
                    Id = SaveLoad.Str(member, "id"),
                    Name = SaveLoad.Str(member, "name", snap.Name),
                    Role = snap.CareerRankTitle,
                    Active = SaveLoad.Bool(member, "active", true),
                    Wounds = snap.Wounds,
                    MaxWounds = snap.MaxWounds,
                    Corruption = snap.Corruption,
                    Fracture = snap.Fracture,
                });
            }
            Dictionary<string, object> listing;
            try { listing = Downtime.ListMemberAdvances(hub, _memberId, _host._gameData); }
            catch (DowntimeException ex) { throw new ShellRuleException(ex.Code, ex.Message); }
            foreach (var row in Rows(listing, "characteristics"))
            {
                var id = Convert.ToString(row.GetValueOrDefault("id")) ?? "";
                var cost = CostOf(row);
                view.Characteristics.Add(new ShellOption
                {
                    Id = id,
                    Label = CharacteristicDisplayName(id),
                    Detail = AdvanceDetail(row, cost, "characteristic"),
                    Enabled = Eligible(row),
                });
            }
            foreach (var row in Rows(listing, "skills"))
            {
                var id = Convert.ToString(row.GetValueOrDefault("id")) ?? "";
                var cost = CostOf(row);
                view.Skills.Add(new ShellOption
                {
                    Id = id,
                    Label = Pretty(id),
                    Detail = AdvanceDetail(row, cost, "skill"),
                    Enabled = Eligible(row),
                });
            }
            foreach (var row in Rows(listing, "talents"))
            {
                var id = Convert.ToString(row.GetValueOrDefault("id")) ?? "";
                var cost = CostOf(row);
                var name = Convert.ToString(row.GetValueOrDefault("name")) ?? Pretty(id);
                view.Talents.Add(new ShellOption
                {
                    Id = id,
                    Label = name,
                    Detail = AdvanceDetail(row, cost, "talent"),
                    Enabled = Eligible(row),
                });
            }
            return view;
        }

        public bool BuyAdvance(string memberId, string kind, string advanceId)
        {
            try
            {
                var result = Downtime.SpendMemberXp(_host.RequireHub(), memberId, kind, advanceId, _host._gameData);
                var cost = Convert.ToInt32(result.GetValueOrDefault("cost") ?? 0);
                var displayName = kind == "characteristic" ? CharacteristicDisplayName(advanceId) : Pretty(advanceId);
                _host.LastMessage = $"{displayName} purchased for {cost} XP. {Convert.ToInt32(result.GetValueOrDefault("xp_available") ?? 0)} XP remains.";
                _host.LastError = "";
                _memberId = memberId;
                return true;
            }
            catch (DowntimeException ex) { _host.Fail(ex.Message); return false; }
            catch (ShellRuleException ex) { _host.Fail(ex.Message); return false; }
        }

        List<Dictionary<string, object?>> IntroducedMembers(CampaignHubState hub)
        {
            var members = new List<Dictionary<string, object?>>();
            foreach (var member in hub.ListMembers())
            {
                var snapshot = SnapshotOf(member);
                var id = SaveLoad.Str(member, "id");
                if (_host.IsIntroducedMember(id, SaveLoad.Str(member, "name", snapshot.Name)))
                    members.Add(member);
            }
            return members;
        }

        string? FirstIntroducedId()
        {
            if (_host.CampaignState is null) return null;
            return IntroducedMembers(_host.CampaignState.Hub).Select(member => SaveLoad.Str(member, "id")).FirstOrDefault();
        }

        static List<Dictionary<string, object?>> Rows(Dictionary<string, object> listing, string key)
        {
            if (!listing.TryGetValue(key, out var raw) || raw is not List<Dictionary<string, object?>> rows)
                return [];
            return rows;
        }

        static bool Eligible(Dictionary<string, object?> row) =>
            row.GetValueOrDefault("eligible") is true;

        static int CostOf(Dictionary<string, object?> row) =>
            row.GetValueOrDefault("cost") is null ? 0 : Convert.ToInt32(row["cost"]);

        static string AdvanceDetail(Dictionary<string, object?> row, int cost, string kind)
        {
            var reason = Convert.ToString(row.GetValueOrDefault("reason")) ?? "";
            var bits = new List<string>();
            if (cost > 0)
                bits.Add($"Costs {cost} XP.");
            if (kind == "characteristic" && row.GetValueOrDefault("tier") is string tier && tier.Length > 0)
                bits.Add($"Next step: {tier}.");
            if (kind == "skill" && row.GetValueOrDefault("next_tier_name") is string skillTier && skillTier.Length > 0)
                bits.Add($"Next training: {skillTier}.");
            if (!Eligible(row) && reason.Length > 0)
                bits.Add(reason);
            return bits.Count == 0 ? "Unavailable." : string.Join(" ", bits);
        }

        static MemberSnapshot SnapshotOf(Dictionary<string, object?> member)
        {
            if (member.TryGetValue("snapshot", out var snap) && snap is Dictionary<string, object?> dict)
                return MemberSnapshot.FromDict(dict);
            return MemberSnapshot.FromDict(member);
        }

        static string Pretty(string id) => string.Join(" ", id.Split('_', StringSplitOptions.RemoveEmptyEntries)
            .Select(part => char.ToUpperInvariant(part[0]) + part[1..]));
    }
}

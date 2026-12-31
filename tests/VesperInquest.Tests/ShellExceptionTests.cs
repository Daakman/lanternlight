using VesperInquest.Core;

/// <summary>
/// Task 8d: GameShell and its extracted controllers catch typed domain
/// exceptions and <see cref="ShellRuleException"/> instead of swallowing
/// every <see cref="Exception"/>.
/// </summary>
static class ShellExceptionTests
{
    public static List<(string Name, Action Body)> RunAll()
    {
        var tests = new List<(string, Action)>();
        void Test(string name, Action body) => tests.Add((name, body));

        string SaveDir() => Path.Combine(Path.GetTempPath(), "vesperinquest-shell-ex-" + Guid.NewGuid().ToString("N"));
        GameShell Fresh(string? saveDir = null) => new(TestPaths.FindDataDir(), seed: 42, saveDirectory: saveDir ?? SaveDir());

        void FinishWizard(GameShell shell, string name = "Acolyte Vale")
        {
            shell.StartNewCampaign();
            shell.SetCharGenName(name);
            True(shell.AdvanceCharGen());
            shell.SelectHomeworld("lantern_archive");
            True(shell.AdvanceCharGen());
            shell.SelectBackground("archive_copyist");
            True(shell.AdvanceCharGen());
            shell.SelectCareer("case_scribe");
            True(shell.AdvanceCharGen());
            shell.SetStatMode("rolled");
            shell.RollCharacteristics();
            True(shell.AdvanceCharGen());
            var gen = shell.CharGenScreen();
            shell.SelectSkill(gen.Skills[0].Id);
            shell.SelectTalent(gen.Talents[0].Id);
            True(shell.AdvanceCharGen());
            shell.RollOmenPackage();
            True(shell.AdvanceCharGen());
            shell.SelectLoadout("enforcer_kit");
            True(shell.AdvanceCharGen());
            True(shell.FinishCharGen());
            True(shell.ChooseCase("take_bren_along"), shell.LastError);
        }

        Test("ShellRuleException is a typed InvalidOperationException", () =>
        {
            var ex = new ShellRuleException("no_campaign", "no campaign is active");
            True(ex is InvalidOperationException);
            Eq("no_campaign", ex.Code);
            Eq("no campaign is active", ex.Message);
        });

        Test("missing campaign still becomes a shell notice", () =>
        {
            var shell = Fresh();
            True(!shell.ChooseCase("search_pilings"));
            Eq("no campaign is active", shell.LastError);
            True(!shell.UpgradeSafehouse());
            Eq("no campaign is active", shell.LastError);
            True(!shell.AssignDowntime("acolyte_vale_1", "recuperate"));
            Eq("no campaign is active", shell.LastError);
        });

        Test("battle actions without an encounter still become a shell notice", () =>
        {
            var shell = Fresh();
            True(!shell.ClickTile(0, 0));
            Eq("no encounter", shell.LastError);
            True(!shell.SelectTarget("nobody"));
            Eq("no encounter", shell.LastError);
            True(!shell.Attack());
            Eq("no encounter", shell.LastError);
            True(!shell.ResolveReaction("dodge"));
            Eq("no encounter", shell.LastError);
        });

        Test("incomplete chargen still becomes a shell notice", () =>
        {
            var shell = Fresh();
            shell.StartNewCampaign();
            shell.SetCharGenName("");
            True(!shell.FinishCharGen());
            Eq("name is required", shell.LastError);
        });

        Test("unknown loadout member still becomes a shell notice", () =>
        {
            var dir = SaveDir();
            try
            {
                var shell = Fresh(dir);
                FinishWizard(shell);
                True(!shell.EquipWeapon("missing_member", "enforcer_rifle"));
                Eq("unknown member", shell.LastError);
                True(!shell.EquipArmourPiece("missing_member", "padded_hab_vest"));
                Eq("unknown member", shell.LastError);
                True(!shell.UseConsumable("missing_member", "field_apothecary_kit"));
                Eq("unknown member", shell.LastError);
            }
            finally
            {
                if (Directory.Exists(dir)) Directory.Delete(dir, true);
            }
        });

        Test("downtime rule errors still become a shell notice", () =>
        {
            var dir = SaveDir();
            try
            {
                var shell = Fresh(dir);
                FinishWizard(shell);
                True(!shell.AssignDowntime("missing_member", "recuperate"));
                True(shell.LastError.Length > 0, shell.LastError);
                True(!shell.InstallUpgrade("not_a_real_upgrade"));
                True(shell.LastError.Length > 0, shell.LastError);
            }
            finally
            {
                if (Directory.Exists(dir)) Directory.Delete(dir, true);
            }
        });

        Test("tactical rule errors still become a shell notice", () =>
        {
            var dir = SaveDir();
            try
            {
                var shell = Fresh(dir);
                FinishWizard(shell);
                shell.QuickSkirmish();
                True(shell.Screen == ShellScreen.Battle, shell.LastError);
                shell.StepAiUntilPlayer();
                True(!shell.ResolveReaction("dodge"));
                Eq("no reaction is waiting", shell.LastError);
            }
            finally
            {
                if (Directory.Exists(dir)) Directory.Delete(dir, true);
            }
        });

        Test("corrupt load still fails closed with a notice", () =>
        {
            var dir = SaveDir();
            try
            {
                var shell = Fresh(dir);
                FinishWizard(shell);
                True(shell.SaveGame("emberreach"));
                var before = shell.Party!.Members[0].Name;
                File.WriteAllText(Path.Combine(dir, "emberreach.json"), "{not a save}");
                True(!shell.LoadGame("emberreach"));
                True(shell.LastError.Length > 0, shell.LastError);
                Eq(before, shell.Party!.Members[0].Name);
            }
            finally
            {
                if (Directory.Exists(dir)) Directory.Delete(dir, true);
            }
        });

        Test("unknown catalog ids in a save still fail closed with a notice", () =>
        {
            var dir = SaveDir();
            try
            {
                var shell = Fresh(dir);
                FinishWizard(shell);
                True(shell.SaveGame("emberreach"));
                var path = Path.Combine(dir, "emberreach.json");
                var loaded = SaveLoad.LoadSlot(dir, "emberreach");
                True(loaded.GetValueOrDefault("ok") is true, Convert.ToString(loaded.GetValueOrDefault("error")) ?? "load failed");
                var party = (RetinueParty)loaded["party"]!;
                party.Members[0].Snapshot.Inventory.Add("not_a_catalog_item");
                var payload = (Dictionary<string, object?>)loaded["payload"]!;
                var rewritten = SaveLoad.SerializeSave(
                    Convert.ToString(loaded["campaign_id"]) ?? "emberreach_arc",
                    "emberreach",
                    Convert.ToString(loaded["saved_at_utc"]) ?? "2026-01-01T00:00:00Z",
                    party: party,
                    investigationState: payload["investigation_state"] as Dictionary<string, object?>,
                    worldFlags: (payload["world_flags"] as List<object?>)?.Select(v => Convert.ToString(v) ?? ""),
                    encounterLog: payload["encounter_log"] as List<object?>,
                    campaign: payload["campaign"] as Dictionary<string, object?>,
                    shell: payload["shell"] as Dictionary<string, object?>);
                File.WriteAllText(path, SaveLoad.CanonicalJson(rewritten));
                var before = shell.Party!.Members[0].Name;
                True(!shell.LoadGame("emberreach"));
                Eq("unknown inventory id 'not_a_catalog_item'", shell.LastError);
                Eq(before, shell.Party!.Members[0].Name);
            }
            finally
            {
                if (Directory.Exists(dir)) Directory.Delete(dir, true);
            }
        });

        Test("unknown armour id is no longer swallowed as a notice", () =>
        {
            var dir = SaveDir();
            try
            {
                var shell = Fresh(dir);
                FinishWizard(shell);
                var lead = shell.Party!.Members[0];
                True(!shell.EquipArmourPiece(lead.Id, "not_a_real_armour"), "unknown armour was accepted");
                True(shell.LastError.Contains("unknown armour", StringComparison.OrdinalIgnoreCase), shell.LastError);
            }
            finally
            {
                if (Directory.Exists(dir)) Directory.Delete(dir, true);
            }
        });

        Test("unknown consumable id is no longer swallowed as a notice", () =>
        {
            var dir = SaveDir();
            try
            {
                var shell = Fresh(dir);
                FinishWizard(shell);
                var lead = shell.Party!.Members[0];
                True(!shell.UseConsumable(lead.Id, "not_a_real_gear"), "unknown consumable was accepted");
                True(shell.LastError.Contains("unknown gear", StringComparison.OrdinalIgnoreCase), shell.LastError);
            }
            finally
            {
                if (Directory.Exists(dir)) Directory.Delete(dir, true);
            }
        });

        Test("view builders throw ShellRuleException for missing state", () =>
        {
            var shell = Fresh();
            Throws<ShellRuleException>(() => shell.Case());
            Throws<ShellRuleException>(() => shell.Battle());
            Throws<ShellRuleException>(() => shell.Loadout());
            Throws<ShellRuleException>(() => shell.Hub());
        });

        Test("Shell sources contain zero broad catch Exception blocks", () =>
        {
            var shellDir = Path.Combine(TestPaths.FindRepoRoot(), "src", "VesperInquest.Core", "Shell");
            True(Directory.Exists(shellDir), shellDir);
            var hits = new List<string>();
            foreach (var file in Directory.GetFiles(shellDir, "*.cs"))
            {
                var lines = File.ReadAllLines(file);
                for (var i = 0; i < lines.Length; i++)
                {
                    if (lines[i].Contains("catch (Exception", StringComparison.Ordinal))
                        hits.Add($"{Path.GetFileName(file)}:{i + 1}:{lines[i].Trim()}");
                }
            }
            True(hits.Count == 0, "broad catch (Exception) remains: " + string.Join(" | ", hits));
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

    static void Throws<TException>(Action body) where TException : Exception
    {
        try { body(); }
        catch (TException) { return; }
        throw new InvalidOperationException($"expected {typeof(TException).Name}");
    }
}

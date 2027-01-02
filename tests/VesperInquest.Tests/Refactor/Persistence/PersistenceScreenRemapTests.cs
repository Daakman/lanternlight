using VesperInquest.Core;

static class PersistenceScreenRemapTests
{
    public static List<(string Name, Action Body)> RunAll()
    {
        var tests = new List<(string, Action)>();
        void Test(string name, Action body) => tests.Add((name, body));

        GameShell LoadWithScreen(string dir, string slot, string screen)
        {
            PersistenceTestSupport.WriteMutatedSlot(dir, slot, envelope =>
            {
                PersistenceTestSupport.ShellOf(envelope)["shell_screen"] = screen;
                PersistenceTestSupport.ShellOf(envelope)["encounter_json"] = null;
            });
            var loaded = PersistenceTestSupport.Fresh(dir, 42);
            PersistenceTestSupport.True(loaded.LoadGame(slot), loaded.LastError);
            return loaded;
        }

        Test("Persistence-INV-32 preserved bug B36, fix later: encounter_json restores Battle", () =>
        {
            var dir = PersistenceTestSupport.TempDir("b36");
            try
            {
                var shell = PersistenceTestSupport.Fresh(dir, 42);
                PersistenceTestSupport.FinishLead(shell);
                shell.StartHubSkirmish();
                PersistenceTestSupport.True(shell.SaveGame("battle"), shell.LastError);
                var blob = PersistenceTestSupport.ShellOf(PersistenceTestSupport.ReadEnvelope(dir, "battle"));
                PersistenceTestSupport.True(!string.IsNullOrEmpty(SaveLoad.Str(blob, "encounter_json")));
                PersistenceTestSupport.Eq("Battle", SaveLoad.Str(blob, "shell_screen"));
                var loaded = PersistenceTestSupport.Fresh(dir, 42);
                PersistenceTestSupport.True(loaded.LoadGame("battle"), loaded.LastError);
                PersistenceTestSupport.Eq(ShellScreen.Battle, loaded.Screen);
                PersistenceTestSupport.True(loaded.Encounter is not null);
                PersistenceTestSupport.Eq(shell.Encounter!.Status, loaded.Encounter!.Status);
                PersistenceTestSupport.Eq(shell.Encounter.Combatants.Count, loaded.Encounter.Combatants.Count);
                PersistenceTestSupport.Eq(shell.Encounter.TurnIndex, loaded.Encounter.TurnIndex);
            }
            finally { PersistenceTestSupport.Cleanup(dir); }
        });

        Test("Persistence-INV-33 pending encounter without encounter_json remaps to Case", () =>
        {
            var dir = PersistenceTestSupport.TempDir("inv33");
            try
            {
                var shell = PersistenceTestSupport.Fresh(dir, 42);
                PersistenceTestSupport.FinishLead(shell);
                PersistenceTestSupport.WalkWarehouseFight(shell);
                PersistenceTestSupport.ForceWarehouseDefeat(shell, killLead: false);
                PersistenceTestSupport.True(shell.SaveGame("pending"), shell.LastError);
                var blob = PersistenceTestSupport.ShellOf(PersistenceTestSupport.ReadEnvelope(dir, "pending"));
                PersistenceTestSupport.True(blob["encounter_json"] is null
                    || string.IsNullOrEmpty(SaveLoad.Str(blob, "encounter_json")));
                var loaded = PersistenceTestSupport.Fresh(dir, 42);
                PersistenceTestSupport.True(loaded.LoadGame("pending"), loaded.LastError);
                PersistenceTestSupport.Eq(ShellScreen.Case, loaded.Screen);
            }
            finally { PersistenceTestSupport.Cleanup(dir); }
        });

        Test("Persistence-INV-34 preserved bug B37, fix later: screen remap table", () =>
        {
            var dir = PersistenceTestSupport.TempDir("b37");
            try
            {
                var shell = PersistenceTestSupport.Fresh(dir, 42);
                PersistenceTestSupport.FinishLead(shell);
                PersistenceTestSupport.True(shell.SaveGame("case"), shell.LastError);

                PersistenceTestSupport.Eq(ShellScreen.Case, LoadWithScreen(dir, "case", "Save").Screen);
                PersistenceTestSupport.True(shell.SaveGame("case"), shell.LastError);
                PersistenceTestSupport.Eq(ShellScreen.Case, LoadWithScreen(dir, "case", "Load").Screen);
                PersistenceTestSupport.True(shell.SaveGame("case"), shell.LastError);
                PersistenceTestSupport.Eq(ShellScreen.Case, LoadWithScreen(dir, "case", "Battle").Screen);
                PersistenceTestSupport.True(shell.SaveGame("case"), shell.LastError);
                PersistenceTestSupport.Eq(ShellScreen.Case, LoadWithScreen(dir, "case", "Case").Screen);
                PersistenceTestSupport.True(shell.SaveGame("case"), shell.LastError);
                PersistenceTestSupport.Eq(ShellScreen.Case, LoadWithScreen(dir, "case", "NotAScreen").Screen);
                PersistenceTestSupport.True(shell.SaveGame("case"), shell.LastError);
                PersistenceTestSupport.Eq(ShellScreen.Hub, LoadWithScreen(dir, "case", "Hub").Screen);

                shell.OpenHub();
                PersistenceTestSupport.True(shell.SaveGame("hub"), shell.LastError);
                PersistenceTestSupport.Eq(ShellScreen.Case, LoadWithScreen(dir, "hub", "Save").Screen);
            }
            finally { PersistenceTestSupport.Cleanup(dir); }
        });

        Test("Persistence-INV-34 B37 downtime Battle remaps to Hub and Case without case becomes Hub", () =>
        {
            var dir = PersistenceTestSupport.TempDir("down");
            try
            {
                var shell = PersistenceTestSupport.Fresh(dir, 42);
                PersistenceTestSupport.FinishLead(shell);
                foreach (var choice in new[]
                {
                    "depart_for_pier_nine", "take_quiet_brief", "search_pilings", "follow_ash_stain", "decode_ash_ledger",
                    "tally_to_warehouse", "infiltrate_stacks", "warehouse_to_shrine", "read_rite",
                    "shrine_to_confrontation", "quiet_purge",
                })
                    PersistenceTestSupport.Choose(shell, choice);
                if (shell.Screen == ShellScreen.Case && shell.CampaignState?.CaseState is { Completed: true })
                    shell.ContinueFromCase();
                PersistenceTestSupport.Eq("downtime", shell.CampaignState!.Phase);
                PersistenceTestSupport.True(shell.SaveGame("down"), shell.LastError);
                PersistenceTestSupport.Eq(ShellScreen.Hub, LoadWithScreen(dir, "down", "Battle").Screen);
                PersistenceTestSupport.True(shell.SaveGame("down"), shell.LastError);
                PersistenceTestSupport.Eq(ShellScreen.Hub, LoadWithScreen(dir, "down", "Save").Screen);
                PersistenceTestSupport.True(shell.SaveGame("down"), shell.LastError);
                PersistenceTestSupport.Eq(ShellScreen.Hub, LoadWithScreen(dir, "down", "Case").Screen);
            }
            finally { PersistenceTestSupport.Cleanup(dir); }
        });

        Test("Persistence-QuickSkirmish save writes campaign_id skirmish and load restores Battle", () =>
        {
            var dir = PersistenceTestSupport.TempDir("skirm");
            try
            {
                var shell = PersistenceTestSupport.Fresh(dir, 42);
                shell.QuickSkirmish();
                PersistenceTestSupport.Eq(ShellScreen.Battle, shell.Screen);
                PersistenceTestSupport.True(shell.SaveGame("skirm"), shell.LastError);
                var envelope = PersistenceTestSupport.ReadEnvelope(dir, "skirm");
                PersistenceTestSupport.Eq("skirmish", SaveLoad.Str(envelope, "campaign_id"));
                var loaded = PersistenceTestSupport.Fresh(dir, 42);
                PersistenceTestSupport.True(loaded.LoadGame("skirm"), loaded.LastError);
                PersistenceTestSupport.Eq(ShellScreen.Battle, loaded.Screen);
                PersistenceTestSupport.True(loaded.CampaignState is null);
            }
            finally { PersistenceTestSupport.Cleanup(dir); }
        });

        return tests;
    }
}

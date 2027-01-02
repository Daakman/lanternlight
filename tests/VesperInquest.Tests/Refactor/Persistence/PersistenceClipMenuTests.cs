using VesperInquest.Core;

static class PersistenceClipMenuTests
{
    public static List<(string Name, Action Body)> RunAll()
    {
        var tests = new List<(string, Action)>();
        void Test(string name, Action body) => tests.Add((name, body));

        Test("Persistence-preserved bug B47, fix later: clip_ammo persists separately from encounter combatant ammo", () =>
        {
            var dir = PersistenceTestSupport.TempDir("b47");
            try
            {
                var shell = PersistenceTestSupport.Fresh(dir, 42);
                PersistenceTestSupport.FinishLead(shell);
                shell.StartHubSkirmish();
                PersistenceTestSupport.Eq(ShellScreen.Battle, shell.Screen);
                if (shell.Battle().PlayerTurn)
                    shell.Attack();
                PersistenceTestSupport.True(shell.SaveGame("clip"), shell.LastError);
                var blob = PersistenceTestSupport.ShellOf(PersistenceTestSupport.ReadEnvelope(dir, "clip"));
                PersistenceTestSupport.True(blob["clip_ammo"] is Dictionary<string, object?>);
                var clip = (Dictionary<string, object?>)blob["clip_ammo"]!;
                PersistenceTestSupport.True(clip.Count >= 1, "clip_ammo written on the shell blob");
                var encounterJson = SaveLoad.Str(blob, "encounter_json");
                PersistenceTestSupport.True(encounterJson.Contains("ammo", StringComparison.Ordinal));
                var loaded = PersistenceTestSupport.Fresh(dir, 42);
                PersistenceTestSupport.True(loaded.LoadGame("clip"), loaded.LastError);
                PersistenceTestSupport.True(loaded.SaveGame("clip_b"), loaded.LastError);
                var again = (Dictionary<string, object?>)PersistenceTestSupport.ShellOf(
                    PersistenceTestSupport.ReadEnvelope(dir, "clip_b"))["clip_ammo"]!;
                PersistenceTestSupport.Eq(SaveLoad.CanonicalJson(clip), SaveLoad.CanonicalJson(again));
            }
            finally { PersistenceTestSupport.Cleanup(dir); }
        });

        Test("Persistence-INV-48 named slots, default emberreach, default overwrite true", () =>
        {
            PersistenceTestSupport.Eq("slot_1,slot_2,slot_3", string.Join(",", GameShell.NamedSaveSlots));
            var dir = PersistenceTestSupport.TempDir("slots");
            try
            {
                var shell = PersistenceTestSupport.Fresh(dir, 42);
                PersistenceTestSupport.FinishLead(shell);
                PersistenceTestSupport.True(shell.SaveGame(), shell.LastError);
                PersistenceTestSupport.True(File.Exists(Path.Combine(dir, "emberreach.json")));
                PersistenceTestSupport.True(shell.SaveGame("emberreach"), shell.LastError);
                PersistenceTestSupport.Eq("Saved slot emberreach.", shell.LastMessage);
                PersistenceTestSupport.True(shell.SaveGame("slot_1", overwrite: false), shell.LastError);
                PersistenceTestSupport.True(!shell.SaveGame("slot_1", overwrite: false));
                PersistenceTestSupport.Eq(
                    "Slot slot_1 already holds a save. Confirm overwrite to replace it.",
                    shell.LastError);
                PersistenceTestSupport.True(shell.SaveGame("slot_1", overwrite: true), shell.LastError);
                var listed = shell.ListSaveSlots();
                PersistenceTestSupport.True(listed.Contains("emberreach"));
                PersistenceTestSupport.True(listed.Contains("slot_1"));
            }
            finally { PersistenceTestSupport.Cleanup(dir); }
        });

        Test("Persistence-OpenSave without party fails nothing to save; OpenLoad CloseSave restore Hub from Title path", () =>
        {
            var dir = PersistenceTestSupport.TempDir("menu");
            try
            {
                var shell = PersistenceTestSupport.Fresh(dir, 42);
                shell.OpenSave();
                PersistenceTestSupport.Eq("nothing to save", shell.LastError);
                PersistenceTestSupport.Eq(ShellScreen.Title, shell.Screen);
                shell.OpenLoad();
                PersistenceTestSupport.Eq(ShellScreen.Load, shell.Screen);
                PersistenceTestSupport.Eq("", shell.LastError);

                PersistenceTestSupport.FinishLead(shell);
                PersistenceTestSupport.Eq(ShellScreen.Case, shell.Screen);
                shell.OpenSave();
                PersistenceTestSupport.Eq(ShellScreen.Save, shell.Screen);
                shell.OpenSave();
                PersistenceTestSupport.Eq(ShellScreen.Save, shell.Screen);
                shell.CloseSave();
                PersistenceTestSupport.Eq(ShellScreen.Case, shell.Screen);
                shell.OpenLoad();
                shell.CloseSave();
                PersistenceTestSupport.Eq(ShellScreen.Case, shell.Screen);
            }
            finally { PersistenceTestSupport.Cleanup(dir); }
        });

        Test("Persistence-INV-39 save and load do not change rng_state", () =>
        {
            var dir = PersistenceTestSupport.TempDir("draws");
            try
            {
                var shell = PersistenceTestSupport.Fresh(dir, 42);
                PersistenceTestSupport.FinishLead(shell);
                PersistenceTestSupport.True(shell.SaveGame("a"), shell.LastError);
                PersistenceTestSupport.True(shell.SaveGame("b"), shell.LastError);
                var a = PersistenceTestSupport.ShellOf(PersistenceTestSupport.ReadEnvelope(dir, "a"))["rng_state"];
                var b = PersistenceTestSupport.ShellOf(PersistenceTestSupport.ReadEnvelope(dir, "b"))["rng_state"];
                PersistenceTestSupport.Eq(Convert.ToInt64(a), Convert.ToInt64(b));
                var loaded = PersistenceTestSupport.Fresh(dir, 7);
                PersistenceTestSupport.True(loaded.LoadGame("a"), loaded.LastError);
                PersistenceTestSupport.True(loaded.SaveGame("c"), loaded.LastError);
                var c = PersistenceTestSupport.ShellOf(PersistenceTestSupport.ReadEnvelope(dir, "c"))["rng_state"];
                PersistenceTestSupport.Eq(Convert.ToInt64(a), Convert.ToInt64(c));
            }
            finally { PersistenceTestSupport.Cleanup(dir); }
        });

        Test("Persistence-INV-01 Core assembly has no Godot reference", () =>
        {
            var core = typeof(SaveLoad).Assembly;
            foreach (var name in core.GetReferencedAssemblies())
            {
                PersistenceTestSupport.True(
                    name.Name is null || !name.Name.Contains("Godot", StringComparison.OrdinalIgnoreCase),
                    name.Name ?? "");
            }
            PersistenceTestSupport.True(typeof(LegacySaveDirectoryMigration).Assembly == core);
            PersistenceTestSupport.True(typeof(SaveLoadException).Assembly == core);
        });

        Test("Persistence-ListSaveSlots ignores a missing directory and returns empty", () =>
        {
            var dir = PersistenceTestSupport.TempDir("empty-list");
            var shell = PersistenceTestSupport.Fresh(dir, 42);
            PersistenceTestSupport.Cleanup(dir);
            PersistenceTestSupport.Eq(0, shell.ListSaveSlots().Count);
        });

        return tests;
    }
}

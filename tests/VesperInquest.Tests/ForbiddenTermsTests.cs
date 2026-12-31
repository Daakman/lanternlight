using System.Text.RegularExpressions;

static class ForbiddenTermsTests
{
    // The 37 forbidden terms (Pass 2b, plus "40k"). Every player-facing and
    // rules-facing surface in data/, src/, godot/ (all *.cs, plus
    // project.godot), design/, CLAUDE.md, and README.md must use Vesper
    // Inquest's own names instead. tests/ is deliberately NOT scanned:
    // this file itself lists the terms, and LegacySaveMigrationTests holds
    // pre-rename fixtures on purpose.
    //
    // Matching: case-insensitive, word-boundary safe (lookbehind/lookahead
    // against ASCII alphanumerics so substrings inside unrelated words do
    // not count, and `_`/`-` count as boundaries), tolerant of spaces,
    // hyphens, or underscores between words of a phrase, and tolerant of a
    // trailing "s"/"es" plural on the last word. Single tokens such as
    // "40k" therefore match "40k", "40K", "_40k", and "40k-thing", but
    // not "140k" (the preceding digit is alphanumeric) or "40kb".
    //
    // Documented exceptions (kept minimal and explicit). There is no
    // identifier, namespace, or project-file exception for "lanternfall":
    // namespaces, assemblies, project/file names, and project.godot
    // already use VesperInquest, so every such occurrence is flagged.
    // "Lanternlight" needs no exception at all: it is current lore (the
    // god-figure in design/03-ip-and-naming.md), not the pre-rename
    // working title, and it is not a forbidden term. Scene .tscn files
    // are not scanned either: their uid values are engine-generated
    // identifiers, not player-facing text, and the uid://lanternfall_*
    // values still load (see the Pass 4 Godot check).
    //  1. Legacy env-var fallback prefix: "lanternfall" is allowed only
    //     on the single fallback-prefix declaration in VesperEnvironment
    //     (src/VesperInquest.Playtester/FuzzSupport.cs), which reads the
    //     pre-rename prefix when the VESPER_ name is unset or empty; see
    //     IsAllowedLegacyEnvFallbackLine. Every other occurrence — an
    //     env var read, a namespace, prose naming the old working
    //     title, a bare quoted "Lanternfall", or
    //     `config/name="Lanternfall"` in project.godot — is flagged.
    //     The old launcher name is not allowed; the launcher is now
    //     "Launch Vesper Inquest.bat".
    //  2. Legacy-migration maps in src/VesperInquest.Core/SaveLoad.cs:
    //     the LegacyKeyRenames and LegacyIdRenames dictionaries and
    //     NormalizeHomeworldId. Those lines exist solely to read saves
    //     written before the rename; all other code must use current
    //     names, so old stat names such as "weapon skill",
    //     "ballistic skill", "fellowship", "feral world", and "voidborn"
    //     are flagged everywhere outside these ranges. (Party.cs still
    //     falls back to legacy "fracture"/"influence" keys, which are
    //     not forbidden terms.)
    //  3. design/03-ip-and-naming.md and design/IP-PROVENANCE.md carry no
    //     exception: they were cleaned to original-content phrasing.
    //  4. Legacy save-directory constant: the previous project directory
    //     name is allowed only on the single declaration of
    //     LegacyProjectDirectoryName in
    //     src/VesperInquest.Core/LegacySaveDirectoryMigration.cs. That
    //     constant locates pre-rename saves so they can be copied once;
    //     no prose, comment, or other code may use the old name.
    //  5. "cell" is scanned separately, and only in player-facing data and
    //     docs (data/**/*.json, design/*.md, README.md, CLAUDE.md) — never
    //     in code, where grid/board cells are legitimate. The party sense
    //     (the retinue) must be written as "retinue"; party-sense ids
    //     such as the old cell_exposed have been renamed. The only
    //     allowances are the room and technical uses in AllowedCell below.
    // The single-line allowances (1 and 4) excuse only "lanternfall" on
    // that one line: any other forbidden term on the same line, and any
    // second "lanternfall" occurrence on it, is still flagged.
    static readonly string[] ForbiddenTerms =
    [
        "warhammer", "dark heresy", "games workshop", "bolter", "lasgun",
        "psyker", "warp", "chaos", "imperium", "inquisitor", "adeptus",
        "servitor", "ork", "eldar", "tyranid", "astartes", "autogun",
        "dataslate", "tech-use", "medicae",
        "weapon skill", "ballistic skill", "fellowship", "feral world",
        "voidborn", "death world", "underhive", "hab-block", "fettered",
        "unfettered", "perils of the", "subtlety", "ubiquitous",
        "near unique", "faithful interpretation", "lanternfall", "40k",
    ];

    // Allowances for "cell" in the player-facing scan, counted per line
    // and subtracted from the raw match count. Room uses only, plus one
    // technical power-cell loot tag; anything else — including
    // underscore/hyphen-joined party-sense identifiers — is flagged.
    //  - the choir-master's room (data/cases/cinder_choir.json), written
    //    with the possessive or as "the narrow cell behind the loft";
    //  - "audit cells", the sealed offices at data/downtime.json:108;
    //  - "lumen_cell", a technical power-cell loot tag in
    //    data/bestiary.json, not the party.
    static readonly Regex[] AllowedCell =
    [
        new(@"choir-master's cells?", RegexOptions.IgnoreCase),
        new(@"narrow cells? behind the loft", RegexOptions.IgnoreCase),
        new(@"audit cells?", RegexOptions.IgnoreCase),
        new(@"\blumen_cells?\b", RegexOptions.IgnoreCase),
    ];

    public static List<(string Name, Action Body)> RunAll()
    {
        var tests = new List<(string, Action)>();
        void Test(string name, Action body) => tests.Add((name, body));

        Test("repo-wide forbidden terms absent from data, src, godot, CLAUDE, design, and README", () =>
        {
            var root = TestPaths.FindRepoRoot();
            var hits = new List<string>();
            foreach (var file in EnumerateScannedFiles(root))
            {
                var lines = File.ReadAllLines(file);
                var relative = Path.GetRelativePath(root, file).Replace('\\', '/');
                var legacyRanges = LegacyMigrationRanges(file, lines);
                for (var i = 0; i < lines.Length; i++)
                {
                    if (legacyRanges.Any(range => i >= range.Start && i <= range.End))
                        continue;
                    // Single-line legacy allowances excuse only
                    // "lanternfall"; other terms on the line still count.
                    var lanternfallAllowed =
                        IsAllowedLegacyDirectoryNameLine(file, lines[i]) ||
                        IsAllowedLegacyEnvFallbackLine(file, lines[i]);
                    foreach (var term in TermHits(lines[i], lanternfallAllowed))
                        hits.Add($"{relative}:{i + 1} [{term}] {lines[i].Trim()}");
                }
            }
            True(hits.Count == 0,
                "forbidden terms found:\n" + string.Join("\n", hits.Take(50)));
        });

        Test("player-facing cell wording absent from data, design, README, and CLAUDE", () =>
        {
            var root = TestPaths.FindRepoRoot();
            var hits = new List<string>();
            foreach (var file in EnumerateCellScannedFiles(root))
            {
                var relative = Path.GetRelativePath(root, file).Replace('\\', '/');
                var lines = File.ReadAllLines(file);
                for (var i = 0; i < lines.Length; i++)
                    if (UnallowedCellCount(lines[i]) > 0)
                        hits.Add($"{relative}:{i + 1} [cell] {lines[i].Trim()}");
            }
            True(hits.Count == 0,
                "player-facing cell wording found:\n" + string.Join("\n", hits.Take(50)));
        });

        Test("forbidden-term matcher flags renamed forms and spares neighbours", () =>
        {
            True(PatternFor("weapon skill").IsMatch("Weapon Skill"), "weapon skill");
            True(PatternFor("weapon skill").IsMatch("weapon_skill"), "weapon_skill");
            True(PatternFor("weapon skill").IsMatch("weapon-skill"), "weapon-skill");
            True(PatternFor("feral world").IsMatch("feral worlds"), "feral worlds plural");
            True(PatternFor("perils of the").IsMatch("Perils of the Fall"), "perils of the fall");
            True(PatternFor("hab-block").IsMatch("hab-block"), "hab-block");
            True(PatternFor("near unique").IsMatch("near-unique"), "near-unique");
            True(PatternFor("ubiquitous").IsMatch("UBIQUITOUS"), "ubiquitous case");
            True(!PatternFor("ork").IsMatch("the work of the fork"), "work/fork spare ork");
            True(!PatternFor("cell").IsMatch("RetinueParty"), "RetinueParty spare cell");
            True(PatternFor("lanternfall").IsMatch("Lanternfall.Core"), "lanternfall raw");
            Eq(1, UnallowedLanternfallCount("namespace Lanternfall.Core;"), "old namespace flagged");
            Eq(1, UnallowedLanternfallCount("using Lanternfall.Core;"), "old using flagged");
            Eq(0, UnallowedLanternfallCount("namespace VesperInquest.Core;"), "new namespace has no old name");
            Eq(0, UnallowedLanternfallCount("using VesperInquest.Core;"), "new using has no old name");
            Eq(1, UnallowedLanternfallCount("Launch Lanternfall Game.bat"), "old launcher flagged");
            Eq(0, UnallowedLanternfallCount("Launch Vesper Inquest.bat"), "new launcher has no old name");
            Eq(1, UnallowedLanternfallCount("// Lanternfall was the old name"), "prose lanternfall flagged");
            Eq(1, UnallowedLanternfallCount("config/name=\"Lanternfall\""), "old game title in config/name flagged");
            Eq(1, UnallowedLanternfallCount("project/assembly_name=\"Lanternfall\""), "old assembly name in project.godot flagged");
            Eq(0, UnallowedLanternfallCount("project/assembly_name=\"VesperInquest\""), "new assembly name has no old name");
            Eq(1, UnallowedLanternfallCount("""if (self.GetName().Name == "Lanternfall") return;"""), "old assembly name check flagged");
            Eq(0, UnallowedLanternfallCount("""if (self.GetName().Name == "VesperInquest") return;"""), "new assembly name check has no old name");
            Eq(1, UnallowedLanternfallCount("LANTERNFALL_FUZZ_STRICT"), "renamed env var flagged outside the fallback declaration");
            True(IsAllowedLegacyEnvFallbackLine("src/VesperInquest.Playtester/FuzzSupport.cs",
                "    const string LegacyPrefix = \"LANTERNFALL_\";"), "fallback prefix declaration allowed");
            True(!IsAllowedLegacyEnvFallbackLine("src/VesperInquest.Playtester/Program.cs",
                "    const string LegacyPrefix = \"LANTERNFALL_\";"), "fallback declaration allowed only in FuzzSupport.cs");
            True(!IsAllowedLegacyEnvFallbackLine("src/VesperInquest.Playtester/FuzzSupport.cs",
                "    var value = read(\"LANTERNFALL_FUZZ_STRICT\");"), "direct legacy env read flagged");
            True(!IsAllowedLegacyEnvFallbackLine("src/VesperInquest.Playtester/FuzzSupport.cs",
                "    // LANTERNFALL_FUZZ_STRICT was the old name"), "prose legacy env name flagged");
            // The allowance is the bare prefix declaration only: a full
            // legacy variable name, or a second occurrence on the line,
            // is not the fallback declaration.
            True(!IsAllowedLegacyEnvFallbackLine("src/VesperInquest.Playtester/FuzzSupport.cs",
                "    const string LegacyPrefix = \"LANTERNFALL_FUZZ_STRICT\";"), "full legacy var name is not the bare prefix");
            True(!IsAllowedLegacyEnvFallbackLine("src/VesperInquest.Playtester/FuzzSupport.cs",
                "    const string LegacyPrefix = \"LANTERNFALL_\"; // LANTERNFALL_ again"), "second lanternfall token defeats the allowance");
            True(!IsAllowedLegacyEnvFallbackLine("src/VesperInquest.Playtester/FuzzSupport.cs",
                "    const string NewPrefix = \"LANTERNFALL_\";"), "allowance requires the LegacyPrefix name");
            Eq(1, UnallowedLanternfallCount("""var name = "Lanternfall";"""), "bare quoted lanternfall flagged");
            True(IsAllowedLegacyDirectoryNameLine("src/VesperInquest.Core/LegacySaveDirectoryMigration.cs",
                "    public const string LegacyProjectDirectoryName = \"Lanternfall\";"), "legacy directory constant allowed");
            True(!IsAllowedLegacyDirectoryNameLine("src/VesperInquest.Core/LegacySaveDirectoryMigration.cs",
                "// Lanternfall was the old name"), "prose in migration file flagged");
            True(!IsAllowedLegacyDirectoryNameLine("src/VesperInquest.Core/SaveLoad.cs",
                "    public const string LegacyProjectDirectoryName = \"Lanternfall\";"), "constant allowed only in migration file");
            True(!IsAllowedLegacyDirectoryNameLine("src/VesperInquest.Core/LegacySaveDirectoryMigration.cs",
                "    public const string LegacyProjectDirectoryName = \"Lanternfall\"; // Lanternfall again"), "second lanternfall token defeats the allowance");
            True(!IsAllowedLegacyDirectoryNameLine("src/VesperInquest.Core/LegacySaveDirectoryMigration.cs",
                "    public const string LegacyProjectDirectoryName = \"lanternfall\";"), "lowercase directory name is not the constant");
            // The single-line allowances excuse only "lanternfall":
            // another forbidden term on the same line is still a hit,
            // and without the allowance the prefix line itself is a hit.
            Eq(0, TermHits("    const string LegacyPrefix = \"LANTERNFALL_\";", lanternfallAllowed: true).Count,
                "allowed fallback line has no hits");
            True(TermHits("    const string LegacyPrefix = \"LANTERNFALL_\"; // weapon skill", lanternfallAllowed: true)
                    .Contains("weapon skill"), "other forbidden term on an allowed line still flagged");
            Eq(1, TermHits("    const string LegacyPrefix = \"LANTERNFALL_\";", lanternfallAllowed: false).Count,
                "fallback line is a hit without the allowance");
        });

        Test("Lanternlight is current lore and old stat names stay forbidden outside the migration maps", () =>
        {
            // No exception is needed for Lanternlight: it is not a
            // forbidden term, and lore lines produce no lanternfall hit.
            True(!ForbiddenTerms.Contains("lanternlight", StringComparer.OrdinalIgnoreCase), "lanternlight not forbidden");
            True(ForbiddenTerms.Contains("lanternfall"), "lanternfall is forbidden");
            Eq(0, UnallowedLanternfallCount("The Lanternlight is kept behind locked chapel doors."), "Lanternlight lore spared");
            Eq(0, UnallowedLanternfallCount("Lanternlight dies at the rim of the well."), "Lanternlight lore spared (2)");
            Eq(0, TermHits("Lanternlight channeling uses Willpower tests.", lanternfallAllowed: false).Count,
                "Lanternlight lore line has no forbidden hits");

            // Old stat names are forbidden terms, in every joined form.
            foreach (var (term, joined) in new[]
            {
                ("weapon skill", "weapon_skill"), ("ballistic skill", "ballistic-skill"),
                ("fellowship", "fellowship_penalty"), ("feral world", "feral_world"),
                ("voidborn", "voidborn"), ("death world", "death-world"),
                ("underhive", "underhive"), ("hab-block", "hab_block"),
                ("fettered", "fettered"), ("unfettered", "unfettered"),
                ("subtlety", "subtlety"), ("perils of the", "perils_of_the_fall"),
            })
            {
                True(PatternFor(term).IsMatch(joined), $"{term} matches {joined}");
                True(TermHits(joined, lanternfallAllowed: false).Contains(term), $"{term} is a hit outside the migration maps");
            }

            // Only the three SaveLoad.cs migration maps get ranges, each
            // ending at its "};"; the following line is not covered and
            // other files get no ranges at all.
            var sample = new[]
            {
                "    static readonly Dictionary<string, string> LegacyKeyRenames = new()",
                "        [\"fellowship_penalty\"] = \"presence_penalty\",",
                "    };",
                "        [\"fellowship\"] = \"presence\",",
                "    static readonly Dictionary<string, string> LegacyIdRenames = new()",
                "        [\"cell_exposed\"] = \"retinue_exposed\",",
                "    };",
                "    internal static string NormalizeHomeworldId(string homeworldId) => homeworldId switch",
                "        \"feral_world\" => \"bracken_world\",",
                "        _ => homeworldId,",
                "    };",
                "        \"feral_world\" => \"bracken_world\",",
            };
            var ranges = LegacyMigrationRanges("src/VesperInquest.Core/SaveLoad.cs", sample);
            Eq(3, ranges.Count, "three migration-map ranges in SaveLoad.cs");
            Eq((0, 2), ranges[0], "LegacyKeyRenames range ends at its closing brace");
            Eq((4, 6), ranges[1], "LegacyIdRenames range ends at its closing brace");
            Eq((7, 10), ranges[2], "NormalizeHomeworldId range ends at its closing brace");
            True(!ranges.Any(range => range.Start <= 3 && range.End >= 3), "line after LegacyKeyRenames is not covered");
            True(!ranges.Any(range => range.Start <= 11 && range.End >= 11), "line after NormalizeHomeworldId is not covered");
            Eq(0, LegacyMigrationRanges("src/VesperInquest.Core/Party.cs", sample).Count,
                "no migration ranges outside SaveLoad.cs");
            Eq(0, LegacyMigrationRanges("src/VesperInquest.Core/SaveLoad.cs",
                new[] { "    \"weapon_skill\" = \"mel\"," }).Count, "no range without a migration-map marker");
        });

        Test("40k matcher catches joined forms and spares unrelated numbers", () =>
        {
            True(PatternFor("40k").IsMatch("40k"), "40k");
            True(PatternFor("40k").IsMatch("40K"), "40K case");
            True(PatternFor("40k").IsMatch("40k_something"), "40k underscore-joined");
            True(PatternFor("40k").IsMatch("something_40k"), "underscore-joined 40k");
            True(PatternFor("40k").IsMatch("40k-thing"), "40k hyphen-joined");
            True(PatternFor("40k").IsMatch("the 40k universe"), "40k in prose");
            True(!PatternFor("40k").IsMatch("140k"), "140k spared");
            True(!PatternFor("40k").IsMatch("240K"), "240K spared");
            True(!PatternFor("40k").IsMatch("40kb"), "40kb spared");
            True(!PatternFor("40k").IsMatch("k40"), "k40 spared");
            True(!PatternFor("40k").IsMatch("40"), "bare 40 spared");
        });

        Test("cell matcher catches the party sense and spares neighbours", () =>
        {
            True(PatternFor("cell").IsMatch("the cell is exposed"), "party-sense cell");
            True(PatternFor("cell").IsMatch("the retinue cell"), "party-sense retinue cell");
            True(PatternFor("cell").IsMatch("cells"), "cells plural");
            True(PatternFor("cell").IsMatch("cell_exposed"), "underscore-joined cell_exposed");
            True(PatternFor("cell").IsMatch("exposed_cell"), "underscore-joined exposed_cell");
            True(PatternFor("cell").IsMatch("cell-burned"), "hyphen-joined cell-burned");
            True(!PatternFor("cell").IsMatch("cellar"), "cellar spared");
            True(!PatternFor("cell").IsMatch("cancel"), "cancel spared");
            True(!PatternFor("cell").IsMatch("RetinueParty"), "RetinueParty spared");
            True(!PatternFor("cell").IsMatch("InvestigationState"), "InvestigationState spared");
            Eq(0, UnallowedCellCount("the choir-master's cell"), "choir-master's cell room allowed");
            Eq(0, UnallowedCellCount("Choir-Master's Cell"), "Choir-Master's Cell title allowed");
            Eq(0, UnallowedCellCount("A narrow cell behind the loft holds the choir-master"), "narrow cell behind the loft allowed");
            Eq(0, UnallowedCellCount("audit cells, and keep the ledgers"), "audit cells allowed");
            Eq(0, UnallowedCellCount("\"lumen_cell\""), "lumen_cell technical allowed");
            Eq(0, UnallowedCellCount("a rented coal cellar"), "cellar allowed");
            True(UnallowedCellCount("the cell is exposed") > 0, "party-sense cell flagged");
            True(UnallowedCellCount("cell_exposed") > 0, "party-sense id flagged");
        });

        Test("scan roots include CLAUDE.md, godot/project.godot, and godot harness files outside Scripts", () =>
        {
            var root = TestPaths.FindRepoRoot();
            var scanned = EnumerateScannedFiles(root)
                .Select(file => Path.GetRelativePath(root, file).Replace('\\', '/'))
                .ToList();
            True(scanned.Contains("CLAUDE.md"), "CLAUDE.md scanned: " + string.Join(", ", scanned));
            True(scanned.Contains("godot/project.godot"), "godot/project.godot scanned");
            True(scanned.Contains("godot/Game2DRealInputHarness.cs"), "godot/Game2DRealInputHarness.cs scanned");
            True(scanned.Contains("godot/Game2DUiHarness.cs"), "godot/Game2DUiHarness.cs scanned");
            True(scanned.Contains("godot/ShellUiHarness.cs"), "godot/ShellUiHarness.cs scanned");
            True(scanned.Contains("godot/Scripts/Shell.cs"), "godot/Scripts still scanned");
            True(!scanned.Any(file => file.Contains("/bin/") || file.Contains("/obj/") || file.Contains("/.godot/")),
                "build output excluded: " + string.Join(", ", scanned.Where(f => f.Contains("/bin/") || f.Contains("/obj/") || f.Contains("/.godot/"))));
            True(!scanned.Any(file => file.StartsWith("tests/", StringComparison.Ordinal)), "tests excluded from forbidden scan");

            // Same scanning logic as the repo-wide test, applied to the
            // newly included files: a lanternfall hit in any of these
            // files would be caught by the main test.
            foreach (var relative in new[] { "CLAUDE.md", "godot/project.godot", "godot/Game2DRealInputHarness.cs", "godot/Game2DUiHarness.cs", "godot/ShellUiHarness.cs" })
            {
                foreach (var line in File.ReadAllLines(Path.Combine(root, relative.Replace('/', Path.DirectorySeparatorChar))))
                {
                    Eq(0, UnallowedLanternfallCount(line), $"{relative}: {line.Trim()}");
                }
            }
            Eq(1, UnallowedLanternfallCount("// Lanternfall was the old name"), "prose lanternfall in a harness file would be flagged");

            var cellScanned = EnumerateCellScannedFiles(root)
                .Select(file => Path.GetRelativePath(root, file).Replace('\\', '/'))
                .ToList();
            True(cellScanned.Contains("CLAUDE.md"), "CLAUDE.md cell-scanned");
            True(cellScanned.Contains("README.md"), "README.md cell-scanned");
            True(cellScanned.Contains("design/00-decisions.md"), "design/*.md cell-scanned");
            True(cellScanned.Contains("data/downtime.json"), "data/**/*.json cell-scanned");
            True(cellScanned.Contains("data/cases/cinder_choir.json"), "nested data/**/*.json cell-scanned");
            True(!cellScanned.Any(file => file.EndsWith(".cs", StringComparison.OrdinalIgnoreCase)),
                "code is not cell-scanned: " + string.Join(", ", cellScanned.Where(f => f.EndsWith(".cs", StringComparison.OrdinalIgnoreCase))));
            True(!cellScanned.Any(file => file.StartsWith("src/", StringComparison.Ordinal) || file.StartsWith("godot/", StringComparison.Ordinal)),
                "src and godot are not cell-scanned");
        });

        Test("renamed env vars appear only on the fallback-prefix declaration in scanned files", () =>
        {
            var root = TestPaths.FindRepoRoot();
            var legacyEnv = new Regex(@"\bLANTERNFALL_[A-Z0-9_]*\b");
            var hits = new List<string>();
            var fallbackLines = 0;
            foreach (var file in EnumerateScannedFiles(root))
            {
                var relative = Path.GetRelativePath(root, file).Replace('\\', '/');
                var lines = File.ReadAllLines(file);
                for (var i = 0; i < lines.Length; i++)
                {
                    if (!legacyEnv.IsMatch(lines[i])) continue;
                    if (IsAllowedLegacyEnvFallbackLine(file, lines[i])) { fallbackLines++; continue; }
                    hits.Add($"{relative}:{i + 1} {lines[i].Trim()}");
                }
            }
            True(hits.Count == 0,
                "legacy env prefix outside the fallback declaration:\n" + string.Join("\n", hits.Take(20)));
            Eq(1, fallbackLines, "exactly one fallback-prefix declaration keeps the old prefix readable");
        });

        return tests;
    }

    // Forbidden terms present on one line. When lanternfallAllowed is
    // true (one of the two single-line legacy declarations), only the
    // "lanternfall" term is excused; every other term is still reported.
    static List<string> TermHits(string line, bool lanternfallAllowed)
    {
        var hits = new List<string>();
        foreach (var term in ForbiddenTerms)
        {
            if (term == "lanternfall" && lanternfallAllowed) continue;
            if (PatternFor(term).IsMatch(line)) hits.Add(term);
        }
        return hits;
    }

    // Documented exception 4: only the constant declaration line in
    // LegacySaveDirectoryMigration.cs may name the previous project
    // directory. Everything else in that file, and the same line
    // anywhere else, is still flagged. The line must carry exactly one
    // "lanternfall" occurrence, so a second one cannot hide behind the
    // allowance.
    static bool IsAllowedLegacyDirectoryNameLine(string file, string line)
    {
        if (!file.EndsWith("src/VesperInquest.Core/LegacySaveDirectoryMigration.cs", StringComparison.OrdinalIgnoreCase) &&
            !file.EndsWith(Path.Combine("src", "VesperInquest.Core", "LegacySaveDirectoryMigration.cs"), StringComparison.OrdinalIgnoreCase))
            return false;
        return line.Contains("const string LegacyProjectDirectoryName", StringComparison.Ordinal)
            && line.Contains("\"Lanternfall\"", StringComparison.Ordinal)
            && PatternFor("lanternfall").Matches(line).Count == 1;
    }

    // Documented exception 1: only the LegacyPrefix declaration in
    // VesperEnvironment may carry the pre-rename prefix. That single
    // line is the fallback read for renamed environment variables; the
    // same token on any other line, in any other file, is flagged. The
    // declaration must use the bare prefix ("LANTERNFALL_"), not a full
    // legacy variable name, and carry exactly one occurrence.
    static bool IsAllowedLegacyEnvFallbackLine(string file, string line)
    {
        if (!file.EndsWith("src/VesperInquest.Playtester/FuzzSupport.cs", StringComparison.OrdinalIgnoreCase) &&
            !file.EndsWith(Path.Combine("src", "VesperInquest.Playtester", "FuzzSupport.cs"), StringComparison.OrdinalIgnoreCase))
            return false;
        return line.Contains("const string LegacyPrefix", StringComparison.Ordinal)
            && line.Contains("\"LANTERNFALL_\"", StringComparison.Ordinal)
            && PatternFor("lanternfall").Matches(line).Count == 1;
    }

    static int UnallowedLanternfallCount(string line) =>
        PatternFor("lanternfall").Matches(line).Count;

    static int UnallowedCellCount(string line)
    {
        var count = PatternFor("cell").Matches(line).Count;
        return count - AllowedCell.Sum(re => re.Matches(line).Count);
    }

    static Regex PatternFor(string term)
    {
        var words = term.Split([' ', '-'], StringSplitOptions.RemoveEmptyEntries);
        var parts = words.Select((word, index) =>
            index == words.Length - 1 ? Regex.Escape(word) + "(?:s|es)?" : Regex.Escape(word));
        return new Regex("(?<![A-Za-z0-9])" + string.Join("[ _-]+", parts) + "(?![A-Za-z0-9])",
            RegexOptions.IgnoreCase);
    }

    static IEnumerable<string> EnumerateScannedFiles(string root)
    {
        var files = new List<string>();
        files.AddRange(Directory.EnumerateFiles(
            Path.Combine(root, "data"), "*.json", SearchOption.AllDirectories));
        files.AddRange(WalkCs(Path.Combine(root, "src")));
        // All of godot/**/*.cs, not just godot/Scripts: the harness files
        // at the godot root and the playtest drivers are reader-facing
        // surfaces too. WalkCs excludes bin/, obj/, and .godot/.
        files.AddRange(WalkCs(Path.Combine(root, "godot")));
        files.AddRange(Directory.EnumerateFiles(
            Path.Combine(root, "design"), "*.md", SearchOption.AllDirectories));
        files.Add(Path.Combine(root, "README.md"));
        files.Add(Path.Combine(root, "CLAUDE.md"));
        files.Add(Path.Combine(root, "godot", "project.godot"));
        files.Sort(StringComparer.Ordinal);
        return files;
    }

    // "cell" is scanned only where a player or reader can see it: the
    // data the game loads and the docs. Code is excluded because grid
    // and board cells are legitimate there.
    static IEnumerable<string> EnumerateCellScannedFiles(string root)
    {
        var files = new List<string>();
        files.AddRange(Directory.EnumerateFiles(
            Path.Combine(root, "data"), "*.json", SearchOption.AllDirectories));
        files.AddRange(Directory.EnumerateFiles(
            Path.Combine(root, "design"), "*.md", SearchOption.TopDirectoryOnly));
        files.Add(Path.Combine(root, "README.md"));
        files.Add(Path.Combine(root, "CLAUDE.md"));
        files.Sort(StringComparer.Ordinal);
        return files;
    }

    static IEnumerable<string> WalkCs(string dir)
    {
        if (!Directory.Exists(dir)) yield break;
        foreach (var file in Directory.EnumerateFiles(dir, "*.cs", SearchOption.TopDirectoryOnly))
            yield return file;
        foreach (var sub in Directory.EnumerateDirectories(dir))
        {
            if (Path.GetFileName(sub) is "bin" or "obj" or ".godot")
                continue;
            foreach (var nested in WalkCs(sub))
                yield return nested;
        }
    }

    // Line ranges (0-based, inclusive) in SaveLoad.cs that may contain
    // pre-rename literals: the LegacyKeyRenames and LegacyIdRenames
    // dictionaries and NormalizeHomeworldId. Each range ends at the
    // first following line whose trimmed text is "};", so the line
    // after a map is not covered. Empty for every other file, which is
    // what keeps old stat names flagged outside the migration maps.
    static List<(int Start, int End)> LegacyMigrationRanges(string file, string[] lines)
    {
        var ranges = new List<(int, int)>();
        if (!file.EndsWith("src/VesperInquest.Core/SaveLoad.cs", StringComparison.OrdinalIgnoreCase) &&
            !file.EndsWith(Path.Combine("src", "VesperInquest.Core", "SaveLoad.cs"), StringComparison.OrdinalIgnoreCase))
            return ranges;
        for (var i = 0; i < lines.Length; i++)
        {
            if (lines[i].Contains("Dictionary<string, string> LegacyKeyRenames", StringComparison.Ordinal) ||
                lines[i].Contains("Dictionary<string, string> LegacyIdRenames", StringComparison.Ordinal) ||
                lines[i].Contains("internal static string NormalizeHomeworldId", StringComparison.Ordinal))
            {
                var end = i;
                while (end < lines.Length && lines[end].Trim() != "};") end++;
                if (end < lines.Length)
                    ranges.Add((i, end));
                i = end;
            }
        }
        return ranges;
    }

    static void True(bool condition, string what = "")
    {
        if (!condition) throw new InvalidOperationException(what is { Length: > 0 } w ? w : "expected true");
    }

    static void Eq<T>(T expected, T actual, string what = "")
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
            throw new InvalidOperationException($"{what} expected {expected}, got {actual}");
    }
}

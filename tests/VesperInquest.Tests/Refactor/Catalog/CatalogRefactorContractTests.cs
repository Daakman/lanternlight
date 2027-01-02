using VesperInquest.Core;

/// <summary>Catalog-INV-51, 52: contract defaults, LightlyWounded, snapshot round-trips.</summary>
static class CatalogRefactorContractTests
{
    public static List<(string Name, Action Body)> Collect()
    {
        var tests = new List<(string, Action)>();
        void Test(string name, Action body) => tests.Add((name, body));

        Test("Catalog-INV-51 LightlyWounded hardcodes CriticalDamage < 5", () =>
        {
            var light = new MemberSnapshot { Wounds = 3, MaxWounds = 4, CriticalDamage = 4, MaxCriticalDamage = 10 };
            var edge = new MemberSnapshot { Wounds = 3, MaxWounds = 4, CriticalDamage = 5, MaxCriticalDamage = 10 };
            var full = new MemberSnapshot { Wounds = 4, MaxWounds = 4, CriticalDamage = 0, MaxCriticalDamage = 10 };
            var down = new MemberSnapshot { Wounds = 0, MaxWounds = 4, CriticalDamage = 0, MaxCriticalDamage = 10 };
            var dead = new MemberSnapshot { Wounds = 3, MaxWounds = 4, CriticalDamage = 10, MaxCriticalDamage = 10 };
            CatalogRefactorAssert.True(light.LightlyWounded);
            CatalogRefactorAssert.True(!edge.LightlyWounded);
            CatalogRefactorAssert.True(!full.LightlyWounded);
            CatalogRefactorAssert.True(!down.LightlyWounded);
            CatalogRefactorAssert.True(!dead.LightlyWounded);
            CatalogRefactorAssert.True(dead.Dead);
            CatalogRefactorAssert.True(down.Incapacitated);
            CatalogRefactorAssert.Eq(5, GameData.LoadFromDirectory(CatalogRefactorTemp.DataDir)["combat"]
                .GetProperty("critical_damage").GetProperty("severe_threshold").GetInt32());
        });

        Test("Catalog-INV-52 MemberSnapshot, PartyMember, RetinueParty, LoopCombatant, and views keep defaults", () =>
        {
            var member = new MemberSnapshot();
            CatalogRefactorAssert.Eq("", member.Name);
            CatalogRefactorAssert.Eq("", member.HomeworldId);
            CatalogRefactorAssert.Eq("", member.CareerId);
            CatalogRefactorAssert.Eq("", member.CareerRankTitle);
            CatalogRefactorAssert.Eq("", member.EquippedWeapon);
            CatalogRefactorAssert.Eq(1, member.MaxWounds);
            CatalogRefactorAssert.Eq(1, member.Wounds);
            CatalogRefactorAssert.Eq(0, member.CriticalDamage);
            CatalogRefactorAssert.Eq(10, member.MaxCriticalDamage);
            CatalogRefactorAssert.Eq(1, member.CareerRank);
            CatalogRefactorAssert.Eq(2, member.SparksMax);
            CatalogRefactorAssert.Eq(2, member.SparksCurrent);
            CatalogRefactorAssert.Eq(25, member.Sway);
            CatalogRefactorAssert.Eq(0, member.XpAvailable);
            CatalogRefactorAssert.True(!member.Psychic && !member.LostToHollow && !member.MindShattered);
            CatalogRefactorAssert.True(!member.Dead && !member.Incapacitated && !member.LightlyWounded);
            CatalogRefactorAssert.Eq(0, member.Characteristics.Count);
            CatalogRefactorAssert.Eq(0, member.Disorders.Count);

            var partyMember = new PartyMember();
            CatalogRefactorAssert.Eq("acolyte", partyMember.Role);
            CatalogRefactorAssert.Eq("mid", partyMember.FormationSlot);
            CatalogRefactorAssert.True(partyMember.Active);
            CatalogRefactorAssert.Eq("", partyMember.Id);

            var retinue = new RetinueParty();
            CatalogRefactorAssert.Eq(4, retinue.MaxSize);
            CatalogRefactorAssert.Eq(4, Party.DefaultPartySize);
            CatalogRefactorAssert.Eq(0, retinue.Members.Count);
            CatalogRefactorAssert.True(retinue.LeaderId is null);
            CatalogRefactorAssert.Eq(0, retinue.Seals);

            var unit = new LoopCombatant();
            CatalogRefactorAssert.Eq("impact", unit.WeaponDamageType);
            CatalogRefactorAssert.Eq("impact", TacticalLoop.DefaultDamageType);
            CatalogRefactorAssert.Eq(2, unit.ReloadActions);
            CatalogRefactorAssert.Eq(30, unit.Wp);
            CatalogRefactorAssert.Eq(10, unit.MaxCriticalDamage);
            CatalogRefactorAssert.Eq("n", unit.Facing);
            CatalogRefactorAssert.True(unit.Alive);
            CatalogRefactorAssert.Eq(2, unit.HalfActionsLeft);
            CatalogRefactorAssert.True(unit.ReactionAvailable);
            CatalogRefactorAssert.Eq(1, unit.WeaponDamageCount);

            CatalogRefactorAssert.Eq("Vesper Inquest", new TitleView().Title);
            CatalogRefactorAssert.Eq("The Emberreach Arc", new TitleView().Subtitle);
            CatalogRefactorAssert.Eq("rolled", new CharGenView().StatMode);
            CatalogRefactorAssert.True(new CharGenView().CanRollOmenPackage);
            CatalogRefactorAssert.Eq("Launch Next Case", new HubView().LaunchLabel);
            CatalogRefactorAssert.Eq("Leave the Safe House and return to the case", new HubView().LeaveLabel);
            CatalogRefactorAssert.True(new HubView().CanLeave);
            CatalogRefactorAssert.Eq("active", new BattleView().Status);
            CatalogRefactorAssert.Eq("Return to Case", new BattleView().LeaveLabel);
            CatalogRefactorAssert.Eq("open", new ShellTile().Terrain);
            CatalogRefactorAssert.Eq("Open", new ShellTile().CoverKind);
            CatalogRefactorAssert.Eq("Return to the Safe House", new SpendXpView().ReturnLabel);
            CatalogRefactorAssert.Eq("Back", new LoadoutView().ReturnLabel);
            CatalogRefactorAssert.Eq(ShellScreen.Title, ShellScreen.Title);
            CatalogRefactorAssert.Eq(0, (int)ShellScreen.Title);
            CatalogRefactorAssert.Eq(10, (int)ShellScreen.Requisition);

            var encounter = new CaseEncounter();
            CatalogRefactorAssert.Eq("", encounter.EncounterId);
            CatalogRefactorAssert.Eq("standard", encounter.Difficulty);
            CatalogRefactorAssert.Eq("", encounter.MapId);
            CatalogRefactorAssert.Eq("", encounter.ConflictId);

            var grid = new GridUnit();
            CatalogRefactorAssert.Eq("n", grid.Facing);
            CatalogRefactorAssert.True(grid.Alive);
            CatalogRefactorAssert.True(grid.Fighting);
            CatalogRefactorAssert.Eq("", new TacticalBoard().MapId);
            CatalogRefactorAssert.Eq("active", new TacticalEncounterState().Status);
        });

        Test("Catalog-INV-52 snapshot and combatant contract round-trips keep field values", () =>
        {
            var snap = new MemberSnapshot
            {
                Name = "Probe",
                HomeworldId = "spire_city",
                CareerId = "lanternate_watcher",
                MaxWounds = 8,
                Wounds = 5,
                CriticalDamage = 2,
                SparksMax = 3,
                SparksCurrent = 1,
                Sway = 40,
                Characteristics = new Dictionary<string, int> { ["mel"] = 35 },
            };
            var restored = MemberSnapshot.FromDict(snap.ToDict());
            CatalogRefactorAssert.Eq("Probe", restored.Name);
            CatalogRefactorAssert.Eq("spire_city", restored.HomeworldId);
            CatalogRefactorAssert.Eq(8, restored.MaxWounds);
            CatalogRefactorAssert.Eq(5, restored.Wounds);
            CatalogRefactorAssert.Eq(2, restored.CriticalDamage);
            CatalogRefactorAssert.Eq(3, restored.SparksMax);
            CatalogRefactorAssert.Eq(1, restored.SparksCurrent);
            CatalogRefactorAssert.Eq(40, restored.Sway);
            CatalogRefactorAssert.Eq(35, restored.Characteristics["mel"]);
            CatalogRefactorAssert.True(restored.LightlyWounded);

            var noop = snap.TakeDamage(0);
            CatalogRefactorAssert.Eq(0, noop.WoundsLost);
            CatalogRefactorAssert.Eq(0, noop.CriticalGained);
            CatalogRefactorAssert.Eq(5, snap.Wounds);

            var party = new RetinueParty
            {
                LeaderId = "lead",
                Seals = 2,
                Members = [new PartyMember { Id = "lead", Name = "Probe", Snapshot = snap }],
            };
            var partyBack = RetinueParty.FromDict(party.ToDict());
            CatalogRefactorAssert.Eq(4, partyBack.MaxSize);
            CatalogRefactorAssert.Eq("lead", partyBack.LeaderId);
            CatalogRefactorAssert.Eq(2, partyBack.Seals);
            CatalogRefactorAssert.Eq(1, partyBack.Members.Count);
            CatalogRefactorAssert.Eq("Probe", partyBack.Members[0].Name);
            CatalogRefactorAssert.Eq("acolyte", partyBack.Members[0].Role);

            var combatant = new LoopCombatant { Id = "u1", Faction = "lanternate", Wounds = 6, WoundsMax = 6, Agility = 30 };
            using var doc = System.Text.Json.JsonDocument.Parse(
                System.Text.Json.JsonSerializer.Serialize(combatant.ToDictionary()));
            var combatantBack = LoopCombatant.FromJson(doc.RootElement.Clone());
            CatalogRefactorAssert.Eq("u1", combatantBack.Id);
            CatalogRefactorAssert.Eq("lanternate", combatantBack.Faction);
            CatalogRefactorAssert.Eq(6, combatantBack.Wounds);
            CatalogRefactorAssert.Eq("impact", combatantBack.WeaponDamageType);
            CatalogRefactorAssert.Eq(30, combatantBack.Wp);
            CatalogRefactorAssert.Eq("n", combatantBack.Facing);
        });

        return tests;
    }
}

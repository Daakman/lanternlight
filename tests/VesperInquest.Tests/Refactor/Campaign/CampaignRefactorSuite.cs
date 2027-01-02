static class CampaignRefactorSuite
{
    public static List<(string Name, Action Body)> RunAll()
    {
        var tests = new List<(string Name, Action Body)>();
        tests.AddRange(CampaignCaseAvailabilityTests.RunAll());
        tests.AddRange(CampaignCaseTestRerollTests.RunAll());
        tests.AddRange(CampaignCaseEffectsExportTests.RunAll());
        tests.AddRange(CampaignCatalogStartTests.RunAll());
        tests.AddRange(CampaignSettleEpilogueTests.RunAll());
        tests.AddRange(CampaignExportImportTests.RunAll());
        tests.AddRange(CampaignDowntimeHubTests.RunAll());
        tests.AddRange(CampaignDowntimeCycleTests.RunAll());
        tests.AddRange(CampaignInvestigationTests.RunAll());
        tests.AddRange(CampaignPreservedBugTests.RunAll());
        return tests;
    }
}

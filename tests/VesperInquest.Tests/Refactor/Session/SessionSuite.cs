/// <summary>Stage 4 Session characterization suite. One registration point for the console runner.</summary>
static class SessionSuite
{
    public static List<(string Name, Action Body)> RunAll()
    {
        var tests = new List<(string, Action)>();
        tests.AddRange(SessionTransitionTests.RunAll());
        tests.AddRange(SessionCampaignFlowTests.RunAll());
        tests.AddRange(SessionRngCaseTests.RunAll());
        tests.AddRange(SessionWipeSparksTests.RunAll());
        tests.AddRange(SessionArrivalRequisitionTests.RunAll());
        tests.AddRange(SessionViewSyncTests.RunAll());
        tests.AddRange(SessionContractTests.RunAll());
        return tests;
    }
}

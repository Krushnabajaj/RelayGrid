using RelayGrid.FailureSimulator.Domain;

namespace RelayGrid.UnitTests.FailureSimulator;

public sealed class ScenarioSummaryTests
{
    private static readonly ScenarioParameters FailTwice = new() { N = 2, Status = 503 };

    [Fact]
    public void Fail_first_n_that_behaved_as_configured_matches()
    {
        var summary = ScenarioSummary.Build(ScenarioMode.FailFirstN, FailTwice, 4, [Done(1, 503), Done(2, 503), Done(3, 200), Done(4, 200)]);

        Assert.Equal(4, summary.Received);
        Assert.Equal(4, summary.Counted);
        Assert.Equal(new Dictionary<string, int> { ["200"] = 2, ["503"] = 2 }, summary.ActualOutcomes);
        Assert.Equal(summary.ActualOutcomes, summary.ExpectedOutcomes);
        Assert.Equal(0, summary.Mismatched);
        Assert.True(summary.MatchesExpected);
        Assert.Equal("200", summary.NextExpectedOutcome);
        Assert.StartsWith("The first 2 requests get 503", summary.Expected, StringComparison.Ordinal);
    }

    [Fact]
    public void A_wrong_answer_is_counted_as_a_mismatch()
    {
        var summary = ScenarioSummary.Build(ScenarioMode.FailFirstN, FailTwice, 2, [Done(1, 503), Done(2, 200)]);

        Assert.Equal(1, summary.Mismatched);
        Assert.False(summary.MatchesExpected);
        Assert.Equal(new Dictionary<string, int> { ["503"] = 2 }, summary.ExpectedOutcomes);
        Assert.Equal("200", summary.NextExpectedOutcome);
    }

    [Fact]
    public void Rejected_signatures_and_pending_requests_are_reported_separately()
    {
        RequestOutcomeRow[] rows =
        [
            new(null, 401, 3),          // bad signature: no sequence number
            Done(1, 503),
            new(2, 503, null),          // still being held
        ];

        var summary = ScenarioSummary.Build(ScenarioMode.FailFirstN, FailTwice, 2, rows);

        Assert.Equal(3, summary.Received);
        Assert.Equal(1, summary.RejectedSignatures);
        Assert.Equal(2, summary.Counted);
        Assert.Equal(1, summary.Pending);
        Assert.Equal(new Dictionary<string, int> { ["503"] = 1 }, summary.ActualOutcomes);
        Assert.True(summary.MatchesExpected);
    }

    [Fact]
    public void Timeout_expects_the_client_to_give_up()
    {
        var parameters = new ScenarioParameters { HoldMs = 35_000 };

        var summary = ScenarioSummary.Build(ScenarioMode.Timeout, parameters, 2, [new(1, null, 10_000), Done(2, 200)]);

        Assert.Equal(new Dictionary<string, int> { [Outcomes.NoResponse] = 1, ["200"] = 1 }, summary.ActualOutcomes);
        Assert.Equal(new Dictionary<string, int> { [Outcomes.NoResponse] = 2 }, summary.ExpectedOutcomes);
        Assert.Equal(1, summary.Mismatched); // the client that waited 35 s did not time out as expected
    }

    [Fact]
    public void Random_flaky_has_no_expectation_even_before_any_request()
    {
        var parameters = new ScenarioParameters { Percent = 50, Status = 500 };

        var empty = ScenarioSummary.Build(ScenarioMode.FlakyPercent, parameters, 0, []);
        var some = ScenarioSummary.Build(ScenarioMode.FlakyPercent, parameters, 1, [Done(1, 500)]);

        Assert.Null(empty.ExpectedOutcomes);
        Assert.Null(empty.MatchesExpected);
        Assert.Null(some.ExpectedOutcomes);
        Assert.Null(some.Mismatched);
        Assert.Null(some.NextExpectedOutcome);
        Assert.Equal(1, some.ActualOutcomes["500"]);
    }

    [Fact]
    public void An_empty_scenario_matches_trivially_and_predicts_the_first_answer()
    {
        var summary = ScenarioSummary.Build(ScenarioMode.StatusSequence, new ScenarioParameters { Statuses = [500, 200] }, 0, []);

        Assert.Equal(0, summary.Received);
        Assert.Empty(summary.ActualOutcomes);
        Assert.True(summary.MatchesExpected);
        Assert.Equal("500", summary.NextExpectedOutcome);
    }

    private static RequestOutcomeRow Done(int sequence, int status) => new(sequence, status, 1);
}

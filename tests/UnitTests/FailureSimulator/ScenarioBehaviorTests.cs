using RelayGrid.FailureSimulator.Domain;

namespace RelayGrid.UnitTests.FailureSimulator;

public sealed class ScenarioBehaviorTests
{
    [Fact]
    public void Always_ok_answers_200_immediately()
    {
        for (var sequence = 1; sequence <= 5; sequence++)
        {
            Assert.Equal(new ResponsePlan(200, TimeSpan.Zero, false, null), Decide(ScenarioMode.AlwaysOk, new ScenarioParameters(), sequence));
        }
    }

    [Fact]
    public void Always_fail_answers_its_status_with_retry_after()
    {
        var parameters = new ScenarioParameters { Status = 503, RetryAfterSeconds = 7 };

        Assert.Equal(new ResponsePlan(503, TimeSpan.Zero, false, 7), Decide(ScenarioMode.AlwaysFail, parameters, 1));
        Assert.Equal(new ResponsePlan(503, TimeSpan.Zero, false, 7), Decide(ScenarioMode.AlwaysFail, parameters, 1000));
    }

    [Fact]
    public void Fail_first_n_fails_exactly_n_requests_then_succeeds_without_retry_after()
    {
        var parameters = new ScenarioParameters { N = 3, Status = 502, RetryAfterSeconds = 2 };

        var plans = Enumerable.Range(1, 6).Select(n => Decide(ScenarioMode.FailFirstN, parameters, n)).ToList();

        Assert.Equal([502, 502, 502, 200, 200, 200], plans.Select(p => p.Status));
        Assert.Equal([2, 2, 2, null, null, null], plans.Select(p => p.RetryAfterSeconds));
    }

    [Fact]
    public void Seeded_flaky_is_a_fixed_function_of_the_sequence_and_never_uses_the_random_source()
    {
        var parameters = new ScenarioParameters { Percent = 50, Status = 500, Seed = 42 };

        var first = Enumerable.Range(1, 20).Select(n => ScenarioBehavior.Decide(ScenarioMode.FlakyPercent, parameters, n, new ThrowingRandom()).Status).ToList();
        var second = Enumerable.Range(1, 20).Select(n => ScenarioBehavior.Decide(ScenarioMode.FlakyPercent, parameters, n, new ThrowingRandom()).Status).ToList();

        // Pinned (computed independently): changing the algorithm would silently change every seeded demo.
        Assert.Equal([500, 200, 200, 200, 200, 200, 500, 500, 500, 200, 500, 500, 200, 200, 200, 500, 200, 200, 500, 500], first);
        Assert.Equal(first, second);
    }

    [Fact]
    public void Seeded_roll_matches_reference_values()
    {
        Assert.Equal([13, 91, 58, 64, 50, 62, 25, 8, 5, 74], Enumerable.Range(1, 10).Select(n => ScenarioBehavior.SeededRoll(42, n)));
        Assert.Equal([52, 54, 85, 90, 53], Enumerable.Range(1, 5).Select(n => ScenarioBehavior.SeededRoll(-7, n)));
    }

    [Fact]
    public void Seeded_flaky_fails_close_to_the_requested_share()
    {
        var parameters = new ScenarioParameters { Percent = 30, Status = 500, Seed = 42 };

        var failures = Enumerable.Range(1, 10_000).Count(n => Decide(ScenarioMode.FlakyPercent, parameters, n).Status == 500);

        Assert.Equal(3056, failures); // pinned; about 30 %
    }

    [Theory]
    [InlineData(0, 200)]
    [InlineData(100, 503)]
    public void Flaky_at_0_or_100_percent_is_deterministic_without_a_seed(int percent, int status)
    {
        var parameters = new ScenarioParameters { Percent = percent, Status = 503 };

        Assert.All(Enumerable.Range(1, 50), n => Assert.Equal(status, Decide(ScenarioMode.FlakyPercent, parameters, n).Status));
        Assert.Equal(status.ToString(System.Globalization.CultureInfo.InvariantCulture), ScenarioBehavior.ExpectedOutcome(ScenarioMode.FlakyPercent, parameters, 1));
    }

    [Fact]
    public void Unseeded_flaky_rolls_the_random_source_and_has_no_expected_outcome()
    {
        var parameters = new ScenarioParameters { Percent = 40, Status = 500 };

        Assert.Equal(500, ScenarioBehavior.Decide(ScenarioMode.FlakyPercent, parameters, 1, new FixedRandom(39)).Status);
        Assert.Equal(200, ScenarioBehavior.Decide(ScenarioMode.FlakyPercent, parameters, 1, new FixedRandom(40)).Status);
        Assert.Null(ScenarioBehavior.ExpectedOutcome(ScenarioMode.FlakyPercent, parameters, 1));
    }

    [Fact]
    public void Slow_waits_then_answers_200()
    {
        var plan = Decide(ScenarioMode.Slow, new ScenarioParameters { DelayMs = 1500 }, 1);

        Assert.Equal(new ResponsePlan(200, TimeSpan.FromMilliseconds(1500), false, null), plan);
        Assert.Equal("200", ScenarioBehavior.ExpectedOutcome(ScenarioMode.Slow, new ScenarioParameters { DelayMs = 1500 }, 1));
    }

    [Fact]
    public void Timeout_holds_the_request_and_expects_no_response()
    {
        var parameters = new ScenarioParameters { HoldMs = 35_000 };

        Assert.Equal(new ResponsePlan(200, TimeSpan.FromSeconds(35), true, null), Decide(ScenarioMode.Timeout, parameters, 1));
        Assert.Equal(Outcomes.NoResponse, ScenarioBehavior.ExpectedOutcome(ScenarioMode.Timeout, parameters, 1));
    }

    [Fact]
    public void Status_sequence_answers_in_order_then_repeats_the_last()
    {
        var parameters = new ScenarioParameters { Statuses = [500, 503, 429, 200], RetryAfterSeconds = 1 };

        var plans = Enumerable.Range(1, 7).Select(n => Decide(ScenarioMode.StatusSequence, parameters, n)).ToList();

        Assert.Equal([500, 503, 429, 200, 200, 200, 200], plans.Select(p => p.Status));
        Assert.Equal([1, 1, 1, null, null, null, null], plans.Select(p => p.RetryAfterSeconds));
    }

    [Fact]
    public void A_single_status_sequence_repeats_forever() =>
        Assert.All(Enumerable.Range(1, 5), n => Assert.Equal(410, Decide(ScenarioMode.StatusSequence, new ScenarioParameters { Statuses = [410] }, n).Status));

    [Fact]
    public void Sequence_numbers_start_at_one() =>
        Assert.Throws<ArgumentOutOfRangeException>(() => Decide(ScenarioMode.AlwaysOk, new ScenarioParameters(), 0));

    [Theory]
    [InlineData(ScenarioMode.FailFirstN, "The first 3 requests get 503, then every request gets 200. Failure responses carry Retry-After: 5.")]
    [InlineData(ScenarioMode.AlwaysFail, "Every request gets 503. Failure responses carry Retry-After: 5.")]
    [InlineData(ScenarioMode.FlakyPercent, "About 30% of requests get 503, the rest 200 (deterministic, seed 9). Failure responses carry Retry-After: 5.")]
    public void Describe_states_the_behaviour_in_one_sentence(ScenarioMode mode, string expected)
    {
        var parameters = new ScenarioParameters { N = 3, Percent = 30, Seed = 9, Status = 503, RetryAfterSeconds = 5 };

        Assert.Equal(expected, ScenarioBehavior.Describe(mode, parameters));
    }

    [Fact]
    public void Describe_status_sequence_lists_the_statuses() =>
        Assert.Equal(
            "Requests get 500, 503, 200 in that order, then 200 for every later request.",
            ScenarioBehavior.Describe(ScenarioMode.StatusSequence, new ScenarioParameters { Statuses = [500, 503, 200] }));

    private static ResponsePlan Decide(ScenarioMode mode, ScenarioParameters parameters, int sequence) =>
        ScenarioBehavior.Decide(mode, parameters, sequence, new ThrowingRandom());

    private sealed class ThrowingRandom : Random
    {
        public override int Next(int maxValue) => throw new InvalidOperationException("The random source must not be used.");
    }

    private sealed class FixedRandom(int value) : Random
    {
        public override int Next(int maxValue) => value;
    }
}

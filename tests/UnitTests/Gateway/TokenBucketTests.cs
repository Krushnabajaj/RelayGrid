using Microsoft.Extensions.Time.Testing;
using RelayGrid.Gateway.RateLimiting;

namespace RelayGrid.UnitTests.Gateway;

/// <summary>Token-bucket arithmetic, driven by a fake clock through the in-process store (the Redis script mirrors it).</summary>
public sealed class TokenBucketTests
{
    private readonly FakeTimeProvider _clock = new(new DateTimeOffset(2026, 10, 20, 12, 0, 0, TimeSpan.Zero));

    private static BucketSpec Spec(double rate = 2, int burst = 5, string key = "t1") => new("tenant", key, rate, burst);

    [Fact]
    public void A_new_bucket_allows_a_full_burst_then_refuses()
    {
        var buckets = new InProcessTokenBuckets(_clock);

        for (var i = 0; i < 5; i++)
        {
            var d = buckets.Acquire([Spec()]);
            Assert.True(d.Allowed);
            Assert.Equal(4 - i, d.Outcomes[0].Remaining, precision: 6);
        }

        var refused = buckets.Acquire([Spec()]);
        Assert.False(refused.Allowed);
        Assert.Equal(0, refused.Outcomes[0].Remaining, precision: 6);
    }

    [Fact]
    public void Tokens_refill_at_the_configured_rate()
    {
        var buckets = new InProcessTokenBuckets(_clock);
        Drain(buckets, Spec());

        _clock.Advance(TimeSpan.FromMilliseconds(499));
        Assert.False(buckets.Acquire([Spec()]).Allowed); // 0.998 tokens

        _clock.Advance(TimeSpan.FromMilliseconds(1));
        Assert.True(buckets.Acquire([Spec()]).Allowed); // 1 token at 2/s after 500 ms
        Assert.False(buckets.Acquire([Spec()]).Allowed);
    }

    [Fact]
    public void Refill_never_exceeds_the_burst()
    {
        var buckets = new InProcessTokenBuckets(_clock);
        Drain(buckets, Spec());

        _clock.Advance(TimeSpan.FromHours(1));
        var d = buckets.Acquire([Spec()]);

        Assert.Equal(4, d.Outcomes[0].Remaining, precision: 6);
    }

    [Fact]
    public void Retry_after_is_the_time_until_the_next_token()
    {
        var buckets = new InProcessTokenBuckets(_clock);
        Drain(buckets, Spec(rate: 0.5));

        _clock.Advance(TimeSpan.FromMilliseconds(500)); // 0.25 tokens
        var refused = buckets.Acquire([Spec(rate: 0.5)]);

        Assert.False(refused.Allowed);
        Assert.Equal(1_500_000, refused.Outcomes[0].RetryAfterMicros); // 0.75 tokens at 0.5/s
        Assert.Equal(2, refused.RetryAfterSeconds);
    }

    [Fact]
    public void Full_after_reports_when_the_bucket_is_full_again()
    {
        var d = new InProcessTokenBuckets(_clock).Acquire([Spec(rate: 2, burst: 5)]);

        Assert.Equal(500_000, d.Outcomes[0].FullAfterMicros); // one token used, 2/s
        Assert.Equal(3, Spec(rate: 2, burst: 5).WindowSeconds);
    }

    [Fact]
    public void Several_buckets_are_charged_all_or_nothing()
    {
        var buckets = new InProcessTokenBuckets(_clock);
        var tenant = Spec(burst: 10, key: "tenant");
        var key = new BucketSpec("key-write", "key", 1, 2);

        Assert.True(buckets.Acquire([tenant, key]).Allowed);
        Assert.True(buckets.Acquire([tenant, key]).Allowed);
        var refused = buckets.Acquire([tenant, key]);

        Assert.False(refused.Allowed);
        Assert.True(refused.Outcomes[0].Allowed);
        Assert.False(refused.Outcomes[1].Allowed);
        Assert.Equal("key-write", refused.Limiting!.Value.Spec.Name);
        // The refused request did not consume a tenant token.
        Assert.Equal(8, buckets.Acquire([tenant]).Outcomes[0].Remaining + 1, precision: 6);
    }

    [Fact]
    public void Buckets_are_independent_per_key()
    {
        var buckets = new InProcessTokenBuckets(_clock);
        Drain(buckets, Spec(key: "a"));

        Assert.True(buckets.Acquire([Spec(key: "b")]).Allowed);
    }

    [Fact]
    public void Pure_math_treats_a_missing_state_as_a_full_bucket_and_ignores_clock_going_backwards()
    {
        Assert.Equal(7, TokenBucket.Refill(null, 123, 1, 7));
        Assert.Equal(3, TokenBucket.Refill(new BucketState(3, 5_000_000), 4_000_000, 10, 7));
    }

    [Fact]
    public void Decisions_from_the_fallback_are_marked_degraded()
    {
        Assert.True(new InProcessTokenBuckets(_clock).Acquire([Spec()]).Degraded);
    }

    private static void Drain(InProcessTokenBuckets buckets, BucketSpec spec)
    {
        while (buckets.Acquire([spec]).Allowed)
        {
        }
    }
}

/// <summary>
/// Every Redis caller falls back on the same failures. A cancelled command (what the driver surfaces around a
/// reconnect) must count as transient: on 2026-10-24 it reached the exception handler as a 500 instead.
/// </summary>
public sealed class RedisFailuresTests
{
    public static TheoryData<Exception> Transient() =>
    [
        new StackExchange.Redis.RedisException("reconnecting"),
        new StackExchange.Redis.RedisTimeoutException(StackExchange.Redis.CommandFlags.None, "slow", StackExchange.Redis.CommandStatus.Unknown),
        new TimeoutException(),
        new TaskCanceledException(),
        new OperationCanceledException(),
    ];

    [Theory]
    [MemberData(nameof(Transient))]
    public void Driver_timeouts_and_cancellations_are_transient(Exception exception) =>
        Assert.True(RelayGrid.Gateway.Redis.RedisFailures.IsTransient(exception));

    [Theory]
    [InlineData(typeof(InvalidOperationException))]
    [InlineData(typeof(ArgumentException))]
    public void Programming_errors_are_not_hidden_by_the_fallback(Type exceptionType) =>
        Assert.False(RelayGrid.Gateway.Redis.RedisFailures.IsTransient((Exception)Activator.CreateInstance(exceptionType)!));
}

using System.Text.Json;
using RelayGrid.WebhookService.Domain;

namespace RelayGrid.UnitTests.WebhookService;

public sealed class DeliveryLifecycleTests
{
    private static readonly DateTimeOffset Now = new(2026, 10, 20, 9, 0, 0, TimeSpan.Zero);

    public static TheoryData<DeliveryState, DeliveryState> Valid => new()
    {
        { DeliveryState.Pending, DeliveryState.Succeeded },
        { DeliveryState.Pending, DeliveryState.Retrying },
        { DeliveryState.Pending, DeliveryState.Failed },
        { DeliveryState.Pending, DeliveryState.DeadLettered },
        { DeliveryState.Pending, DeliveryState.Cancelled },
        { DeliveryState.Retrying, DeliveryState.Retrying },
        { DeliveryState.Retrying, DeliveryState.Succeeded },
        { DeliveryState.Retrying, DeliveryState.Failed },
        { DeliveryState.Retrying, DeliveryState.DeadLettered },
        { DeliveryState.Retrying, DeliveryState.Cancelled },
        { DeliveryState.Failed, DeliveryState.Pending },
        { DeliveryState.DeadLettered, DeliveryState.Pending },
    };

    [Theory]
    [MemberData(nameof(Valid))]
    public void Allows_documented_transitions(DeliveryState from, DeliveryState to) =>
        Assert.True(DeliveryStates.CanTransition(from, to));

    [Fact]
    public void Rejects_every_transition_not_documented()
    {
        var valid = Valid.Select(row => row.Data).ToHashSet();
        var all = Enum.GetValues<DeliveryState>();
        var rejected = 0;
        foreach (var from in all)
        {
            foreach (var to in all)
            {
                if (!valid.Contains((from, to)))
                {
                    Assert.False(DeliveryStates.CanTransition(from, to), $"{from} -> {to} should be rejected");
                    rejected++;
                }
            }
        }

        Assert.Equal((all.Length * all.Length) - valid.Count, rejected);
    }

    [Fact]
    public void Invalid_transition_throws_and_leaves_state_unchanged()
    {
        var delivery = NewDelivery();
        delivery.TransitionTo(DeliveryState.Succeeded, Now);

        var error = Assert.Throws<InvalidDeliveryTransitionException>(() => delivery.TransitionTo(DeliveryState.Retrying, Now));

        Assert.Equal(DeliveryState.Succeeded, delivery.State);
        Assert.Equal("A delivery cannot move from succeeded to retrying.", error.Message);
    }

    [Fact]
    public void Terminal_states_record_completion_and_replay_starts_a_new_generation()
    {
        var delivery = NewDelivery();
        delivery.TransitionTo(DeliveryState.Retrying, Now);
        Assert.Null(delivery.CompletedAt);

        delivery.TransitionTo(DeliveryState.DeadLettered, Now.AddMinutes(5));
        Assert.Equal(Now.AddMinutes(5), delivery.CompletedAt);

        delivery.TransitionTo(DeliveryState.Pending, Now.AddMinutes(10));
        Assert.Equal(DeliveryState.Pending, delivery.State);
        Assert.Equal(1, delivery.ReplayGeneration);
        Assert.Equal(0, delivery.AttemptCount);
        Assert.Null(delivery.CompletedAt);
    }

    [Theory]
    [InlineData(new DeliveryState[0], EventStatus.NoSubscribers)]
    [InlineData(new[] { DeliveryState.Pending }, EventStatus.InProgress)]
    [InlineData(new[] { DeliveryState.Succeeded, DeliveryState.Retrying }, EventStatus.InProgress)]
    [InlineData(new[] { DeliveryState.Succeeded, DeliveryState.Succeeded }, EventStatus.Delivered)]
    [InlineData(new[] { DeliveryState.Succeeded, DeliveryState.Cancelled }, EventStatus.Delivered)]
    [InlineData(new[] { DeliveryState.Succeeded, DeliveryState.DeadLettered }, EventStatus.PartiallyFailed)]
    [InlineData(new[] { DeliveryState.Failed, DeliveryState.DeadLettered }, EventStatus.Failed)]
    [InlineData(new[] { DeliveryState.Failed, DeliveryState.Cancelled }, EventStatus.Failed)]
    [InlineData(new[] { DeliveryState.Cancelled }, EventStatus.Cancelled)]
    public void Event_status_is_derived_from_deliveries(DeliveryState[] states, EventStatus expected) =>
        Assert.Equal(expected, EventStatuses.Derive(states));

    [Theory]
    [InlineData("a")]
    [InlineData("550e8400-e29b-41d4-a716-446655440000")]
    [InlineData("order-7731:paid/v2")]
    public void Accepts_visible_ascii_idempotency_keys(string key) => Assert.True(Idempotency.IsValidKey(key));

    [Theory]
    [InlineData("")]
    [InlineData("has space")]
    [InlineData("tab\tkey")]
    [InlineData("ünicode")]
    public void Rejects_other_idempotency_keys(string key) => Assert.False(Idempotency.IsValidKey(key));

    [Fact]
    public void Rejects_idempotency_keys_over_255_characters() =>
        Assert.False(Idempotency.IsValidKey(new string('k', 256)));

    [Fact]
    public void Request_hash_ignores_whitespace_but_not_values_key_order_or_type()
    {
        var a = Hash("invoice.paid", "{\"id\":1,\"total\":5}");

        Assert.Equal(a, Hash("invoice.paid", "{ \"id\" : 1,\n  \"total\": 5 }"));
        Assert.NotEqual(a, Hash("invoice.paid", "{\"id\":1,\"total\":6}"));
        Assert.NotEqual(a, Hash("invoice.paid", "{\"total\":5,\"id\":1}"));
        Assert.NotEqual(a, Hash("invoice.void", "{\"id\":1,\"total\":5}"));
        Assert.NotEqual(a, Convert.ToHexString(Idempotency.RequestHash("invoice.paid", Parse("{\"id\":1,\"total\":5}"), Now)));
    }

    [Fact]
    public void Accepted_event_keeps_payload_verbatim_and_defaults_occurred_at()
    {
        const string payload = "{ \"b\": 1,   \"a\": [2, 3] }";
        var evt = WebhookEvent.Accept(Guid.CreateVersion7(), "order.created", payload, null, null, null, Now);

        Assert.Equal(payload, evt.Payload);
        Assert.Equal(System.Text.Encoding.UTF8.GetByteCount(payload), evt.PayloadBytes);
        Assert.Equal(32, evt.PayloadSha256.Length);
        Assert.Equal(evt.AcceptedAt, evt.OccurredAt);
        Assert.Throws<ArgumentException>(() => WebhookEvent.Accept(Guid.CreateVersion7(), "*", payload, null, null, null, Now));
    }

    private static Delivery NewDelivery()
    {
        var evt = WebhookEvent.Accept(Guid.CreateVersion7(), "invoice.paid", "{}", null, null, null, Now);
        return Delivery.Create(evt, Guid.CreateVersion7(), Now);
    }

    private static string Hash(string type, string json) => Convert.ToHexString(Idempotency.RequestHash(type, Parse(json), null));

    private static JsonElement Parse(string json)
    {
        using var doc = JsonDocument.Parse(json);
        return doc.RootElement.Clone();
    }
}

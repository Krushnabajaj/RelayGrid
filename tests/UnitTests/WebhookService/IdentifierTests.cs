using RelayGrid.WebhookService.Api;
using RelayGrid.WebhookService.Domain;

namespace RelayGrid.UnitTests.WebhookService;

public sealed class IdentifierTests
{
    [Fact]
    public void Prefixed_id_round_trips()
    {
        var id = Guid.CreateVersion7();
        var text = PrefixedId.Format(PrefixedId.Endpoint, id);

        Assert.StartsWith("ep_", text, StringComparison.Ordinal);
        Assert.Equal(35, text.Length);
        Assert.True(PrefixedId.TryParse(PrefixedId.Endpoint, text, out var parsed));
        Assert.Equal(id, parsed);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("ep_123")]
    [InlineData("sub_0193f1c2a7b84c3d9e0f112233445566")] // wrong prefix
    [InlineData("ep-0193f1c2a7b84c3d9e0f112233445566")]  // wrong separator
    [InlineData("ep_0193f1c2-a7b8-4c3d-9e0f-112233445566")]
    [InlineData("ep_zz93f1c2a7b84c3d9e0f112233445566")]
    public void Prefixed_id_rejects_malformed_values(string? value) =>
        Assert.False(PrefixedId.TryParse(PrefixedId.Endpoint, value, out _));

    [Theory]
    [InlineData("invoice.paid")]
    [InlineData("order")]
    [InlineData("order.line_item.created")]
    [InlineData("v2.payment.refunded")]
    [InlineData("*")]
    public void Event_type_accepts_dotted_lowercase_names(string name) => Assert.True(EventTypeName.IsValid(name));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("Invoice.Paid")]
    [InlineData("invoice..paid")]
    [InlineData(".invoice")]
    [InlineData("invoice.")]
    [InlineData("invoice paid")]
    [InlineData("invoice.*")]
    public void Event_type_rejects_other_shapes(string? name) => Assert.False(EventTypeName.IsValid(name));

    [Fact]
    public void Event_type_rejects_names_over_100_characters() =>
        Assert.False(EventTypeName.IsValid(new string('a', 101)));

    [Fact]
    public void Cursor_round_trips()
    {
        var cursor = new Cursor(new DateTimeOffset(2026, 10, 19, 12, 30, 0, TimeSpan.Zero).AddTicks(1230), Guid.CreateVersion7());
        Assert.True(Cursor.TryDecode(cursor.Encode(), out var decoded));
        Assert.Equal(cursor, decoded);
    }

    [Theory]
    [InlineData("")]
    [InlineData("not-base64!")]
    [InlineData("MTIzNA")]                 // "1234": no separator
    [InlineData("LTE6MDAwMDAwMDAwMDAw")]   // negative ticks
    public void Cursor_rejects_garbage(string value) => Assert.False(Cursor.TryDecode(value, out _));
}

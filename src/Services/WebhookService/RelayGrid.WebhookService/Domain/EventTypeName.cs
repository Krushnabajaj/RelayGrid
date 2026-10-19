using System.Text.RegularExpressions;

namespace RelayGrid.WebhookService.Domain;

/// <summary>Event type names such as <c>invoice.paid</c>; <c>*</c> subscribes to every type.</summary>
public static partial class EventTypeName
{
    public const string Wildcard = "*";
    public const int MaxLength = 100;

    public static bool IsValid(string? value) =>
        value is not null
        && value.Length <= MaxLength
        && (value == Wildcard || Pattern().IsMatch(value));

    [GeneratedRegex("^[a-z0-9]+(\\.[a-z0-9_]+)*$", RegexOptions.CultureInvariant)]
    private static partial Regex Pattern();
}

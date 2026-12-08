namespace RelayGrid.FailureSimulator.Domain;

/// <summary>
/// Public ids look like <c>scn_0193f1c2…</c>: a type prefix plus the UUID in 32 hex digits, the same scheme as the
/// Webhook Service. Storage stays a plain uuid.
/// </summary>
public static class PrefixedId
{
    public const string Scenario = "scn";
    public const string ReceivedRequest = "rcv";

    public static string Format(string prefix, Guid id) => $"{prefix}_{id:N}";

    public static bool TryParse(string prefix, string? value, out Guid id)
    {
        id = Guid.Empty;
        return value is not null
            && value.Length == prefix.Length + 1 + 32
            && value.StartsWith(prefix + "_", StringComparison.Ordinal)
            && Guid.TryParseExact(value.AsSpan(prefix.Length + 1), "N", out id);
    }
}

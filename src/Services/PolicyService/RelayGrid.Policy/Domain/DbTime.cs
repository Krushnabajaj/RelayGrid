namespace RelayGrid.Policy.Domain;

/// <summary>
/// PostgreSQL stores timestamps with microsecond precision; .NET ticks are 100 ns. Truncating up front keeps the
/// value returned when a row is created identical to the one read back later (same rule as the Webhook Service).
/// </summary>
public static class DbTime
{
    public static DateTimeOffset Truncate(DateTimeOffset value)
    {
        var utc = value.ToUniversalTime();
        return utc.AddTicks(-(utc.Ticks % 10));
    }

    public static DateTimeOffset UtcNow(this TimeProvider clock) => Truncate(clock.GetUtcNow());
}

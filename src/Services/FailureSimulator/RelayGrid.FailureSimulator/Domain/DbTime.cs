namespace RelayGrid.FailureSimulator.Domain;

/// <summary>
/// PostgreSQL stores timestamps with microsecond precision; .NET ticks are 100 ns. Truncating up front
/// keeps the value returned by POST identical to the one later read back by GET (and stable in cursors).
/// </summary>
public static class DbTime
{
    public static DateTimeOffset Truncate(DateTimeOffset value)
    {
        var utc = value.ToUniversalTime();
        return utc.AddTicks(-(utc.Ticks % 10));
    }
}

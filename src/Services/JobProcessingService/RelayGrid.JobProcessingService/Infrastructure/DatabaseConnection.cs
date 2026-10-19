using System.Data.Common;
using Npgsql;

namespace RelayGrid.JobProcessingService.Infrastructure;

internal static class DatabaseConnection
{
    public const string Name = "Jobs";
    public const string PasswordVariable = "RG_JOBS_DB_PASSWORD";

    /// <summary>
    /// Reads <c>ConnectionStrings:Jobs</c>. If it has no password, <c>RG_JOBS_DB_PASSWORD</c> (as written to
    /// .env by scripts/setup/init-env.sh) is used, so passwords never need to live in appsettings files.
    /// </summary>
    /// <summary>
    /// Pool size unless the connection string sets one. Npgsql's default (100) lets two services alone exhaust
    /// PostgreSQL's default max_connections (100) under load (error 53300); with a bound, a burst waits briefly for a
    /// pooled connection instead (docs/PERFORMANCE_RESULTS.md).
    /// </summary>
    public const int DefaultMaxPoolSize = 30;

    public static string Resolve(IConfiguration configuration)
    {
        var raw = configuration.GetConnectionString(Name);
        if (string.IsNullOrWhiteSpace(raw))
        {
            throw new InvalidOperationException(
                $"ConnectionStrings:{Name} is not configured. Set it (or ConnectionStrings__{Name}) to a PostgreSQL connection string for role rg_jobs; see docs/DEPLOYMENT.md.");
        }

        var builder = new NpgsqlConnectionStringBuilder(raw);
        if (string.IsNullOrEmpty(builder.Password) && configuration[PasswordVariable] is { Length: > 0 } password)
        {
            builder.Password = password;
        }

        var explicitKeys = new DbConnectionStringBuilder { ConnectionString = raw }.Keys.Cast<string>();
        if (!explicitKeys.Any(k => k.Replace(" ", "", StringComparison.Ordinal) is var key
            && (key.Equals("MaximumPoolSize", StringComparison.OrdinalIgnoreCase) || key.Equals("MaxPoolSize", StringComparison.OrdinalIgnoreCase))))
        {
            builder.MaxPoolSize = DefaultMaxPoolSize;
        }

        return builder.ConnectionString;
    }
}

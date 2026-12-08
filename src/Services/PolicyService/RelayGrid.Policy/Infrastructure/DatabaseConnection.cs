using Microsoft.Extensions.Configuration;
using System.Data.Common;
using Npgsql;

namespace RelayGrid.Policy.Infrastructure;

internal static class DatabaseConnection
{
    public const string Name = "Policy";
    public const string PasswordVariable = "RG_POLICY_DB_PASSWORD";

    /// <summary>
    /// Reads <c>ConnectionStrings:Policy</c>. If it has no password, <c>RG_POLICY_DB_PASSWORD</c> (as written to
    /// .env by scripts/setup/init-env.sh) is used, so passwords never need to live in appsettings files.
    /// </summary>
    /// <summary>
    /// Pool size unless the connection string sets one. Npgsql's default (100) lets a few services exhaust PostgreSQL's
    /// default max_connections (100) under load (error 53300); with a bound, a burst waits briefly instead.
    /// </summary>
    public const int DefaultMaxPoolSize = 30;

    public static string Resolve(IConfiguration configuration)
    {
        var raw = configuration.GetConnectionString(Name);
        if (string.IsNullOrWhiteSpace(raw))
        {
            throw new InvalidOperationException(
                $"ConnectionStrings:{Name} is not configured. Set it (or ConnectionStrings__{Name}) to a PostgreSQL connection string for role rg_policy; see docs/worklog/gateway.md.");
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

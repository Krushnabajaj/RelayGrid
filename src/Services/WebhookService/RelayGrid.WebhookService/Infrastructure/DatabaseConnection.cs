using Npgsql;

namespace RelayGrid.WebhookService.Infrastructure;

internal static class DatabaseConnection
{
    public const string Name = "Webhooks";
    public const string PasswordVariable = "RG_WEBHOOKS_DB_PASSWORD";

    /// <summary>
    /// Reads <c>ConnectionStrings:Webhooks</c>. If it has no password, <c>RG_WEBHOOKS_DB_PASSWORD</c> (as written to
    /// .env by scripts/setup/init-env.sh) is used, so passwords never need to live in appsettings files.
    /// </summary>
    public static string Resolve(IConfiguration configuration)
    {
        var raw = configuration.GetConnectionString(Name);
        if (string.IsNullOrWhiteSpace(raw))
        {
            throw new InvalidOperationException(
                $"ConnectionStrings:{Name} is not configured. Set it (or ConnectionStrings__{Name}) to a PostgreSQL connection string for role rg_webhooks; see docs/DEPLOYMENT.md.");
        }

        var builder = new NpgsqlConnectionStringBuilder(raw);
        if (string.IsNullOrEmpty(builder.Password) && configuration[PasswordVariable] is { Length: > 0 } password)
        {
            builder.Password = password;
        }

        return builder.ConnectionString;
    }
}

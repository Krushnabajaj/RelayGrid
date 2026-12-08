using System.Globalization;
using Microsoft.EntityFrameworkCore;
using RelayGrid.Policy.Domain;
using RelayGrid.Policy.Infrastructure;
using RelayGrid.Policy.Services;

namespace RelayGrid.Gateway;

/// <summary>
/// Command-line modes of the Gateway executable (they run and exit; the web server does not start):
/// <list type="bullet">
/// <item><c>migrate</c>: applies the Policy module's EF Core migrations as rg_policy.</item>
/// <item><c>create-tenant &lt;name&gt;</c>: Development only. Creates a standard tenant and prints its first API key.</item>
/// <item><c>set-policy &lt;tenant-id&gt; [--rate-per-sec N] [--burst N] [--daily-quota N] [--max-payload-bytes N]</c>: changes limits (audited).</item>
/// </list>
/// </summary>
internal static class GatewayCommands
{
    public static readonly string[] Names = ["migrate", "create-tenant", "set-policy"];

    public static string? Find(string[] args) =>
        args.FirstOrDefault(a => Names.Contains(a, StringComparer.OrdinalIgnoreCase))?.ToLowerInvariant();

    public static async Task<int> RunAsync(WebApplication app, string command, string[] args)
    {
        await using var scope = app.Services.CreateAsyncScope();
        var services = scope.ServiceProvider;
        switch (command)
        {
            case "migrate":
                // Migrations are a separate deployment step, never run implicitly at start-up (as in the Webhook Service).
                await services.GetRequiredService<PolicyDbContext>().Database.MigrateAsync();
                app.Logger.LogInformation("Policy module migrations applied.");
                return 0;

            case "create-tenant":
                if (!app.Environment.IsDevelopment())
                {
                    await Console.Error.WriteLineAsync("create-tenant is a Development-only convenience. Set ASPNETCORE_ENVIRONMENT=Development.");
                    return 2;
                }

                var name = ArgumentAfter(args, command);
                if (string.IsNullOrWhiteSpace(name) || name.Length > Tenant.MaxNameLength)
                {
                    await Console.Error.WriteLineAsync($"Usage: dotnet run -- create-tenant <name>   (name: 1-{Tenant.MaxNameLength} characters)");
                    return 2;
                }

                var created = await services.GetRequiredService<TenantService>().CreateStandardAsync(name.Trim(), AuditContext.Cli, CancellationToken.None);
                Console.WriteLine($"""

                    Created standard tenant '{created.Tenant.Name}'
                      Tenant id : {created.Tenant.Id}
                      Key id    : {KeyIds.Format(created.Key.Key.Id)}
                      Scopes    : {string.Join(' ', created.Key.Key.Scopes)}
                      API key   : {created.Key.Plaintext}

                    The API key is shown once and is not stored; keep it somewhere safe. Try:
                      curl -H "Authorization: Bearer {created.Key.Plaintext}" http://localhost:5100/v1/policy

                    """);
                return 0;

            case "set-policy":
                if (!Guid.TryParse(ArgumentAfter(args, command), out var tenantId))
                {
                    await Console.Error.WriteLineAsync("Usage: dotnet run -- set-policy <tenant-id> [--rate-per-sec N] [--burst N] [--daily-quota N] [--max-payload-bytes N]");
                    return 2;
                }

                var change = new PolicyChange(
                    Option(args, "--rate-per-sec") is { } r ? double.Parse(r, CultureInfo.InvariantCulture) : null,
                    Option(args, "--burst") is { } b ? int.Parse(b, CultureInfo.InvariantCulture) : null,
                    Option(args, "--daily-quota") is { } q ? int.Parse(q, CultureInfo.InvariantCulture) : null,
                    Option(args, "--max-payload-bytes") is { } m ? int.Parse(m, CultureInfo.InvariantCulture) : null);
                if (change.RateLimitPerSec is <= 0 || change.Burst is < 1 || change.DailyEventQuota is < 0 || change.MaxPayloadBytes is < 1)
                {
                    await Console.Error.WriteLineAsync("Rates and sizes must be positive.");
                    return 2;
                }

                var policy = await services.GetRequiredService<TenantService>().UpdatePolicyAsync(tenantId, change, AuditContext.Cli, CancellationToken.None);
                if (policy is null)
                {
                    await Console.Error.WriteLineAsync($"Tenant {tenantId} has no policy (unknown tenant?).");
                    return 1;
                }

                Console.WriteLine($"Policy for {tenantId}: {policy.RateLimitPerSec}/s, burst {policy.Burst}, {policy.DailyEventQuota} events/day, {policy.MaxPayloadBytes} bytes max. Other Gateway instances apply it within 30 s.");
                return 0;

            default:
                return 2;
        }
    }

    private static string? ArgumentAfter(string[] args, string command)
    {
        var index = Array.FindIndex(args, a => a.Equals(command, StringComparison.OrdinalIgnoreCase));
        return index >= 0 && index + 1 < args.Length ? args[index + 1] : null;
    }

    private static string? Option(string[] args, string name)
    {
        var index = Array.FindIndex(args, a => a.Equals(name, StringComparison.OrdinalIgnoreCase));
        return index >= 0 && index + 1 < args.Length ? args[index + 1] : null;
    }
}

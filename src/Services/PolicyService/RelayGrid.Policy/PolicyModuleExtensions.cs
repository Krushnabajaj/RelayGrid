using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using RelayGrid.Policy.Infrastructure;
using RelayGrid.Policy.Services;

namespace RelayGrid.Policy;

public static class PolicyModuleExtensions
{
    /// <summary>
    /// Registers the Policy module: <see cref="PolicyDbContext"/> (as rg_policy; password from <c>RG_POLICY_DB_PASSWORD</c>
    /// when the connection string has none), key verification with its cache, key/tenant services, the hourly sandbox
    /// cleanup, and a readiness check on PostgreSQL. Register an <see cref="IKeyRevocationBus"/> first to share
    /// revocations between instances.
    /// </summary>
    public static IServiceCollection AddPolicyModule(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<PolicyOptions>().Bind(configuration.GetSection(PolicyOptions.Section));
        var connectionString = DatabaseConnection.Resolve(configuration);
        services.AddDbContext<PolicyDbContext>(options => PolicyDbContext.Configure(options, connectionString));
        services.TryAddSingleton(TimeProvider.System);
        services.TryAddSingleton<IKeyRevocationBus, LocalOnlyRevocationBus>();
        services.AddSingleton<ApiKeyAuthenticator>();
        services.AddScoped<ApiKeyService>();
        services.AddScoped<TenantService>();
        services.AddHostedService<SandboxCleanupService>();
        services.AddHealthChecks().AddDbContextCheck<PolicyDbContext>("postgres", tags: ["ready"]);
        return services;
    }
}

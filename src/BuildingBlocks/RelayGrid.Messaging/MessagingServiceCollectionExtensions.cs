using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using RelayGrid.Contracts;
using RelayGrid.Messaging.Consuming;
using RelayGrid.Messaging.Outbox;

namespace RelayGrid.Messaging;

public static class MessagingServiceCollectionExtensions
{
    /// <summary>RabbitMQ connection and publisher. The password falls back to <c>RABBITMQ_PASSWORD</c> (from .env).</summary>
    public static IServiceCollection AddRabbitMq(this IServiceCollection services, IConfiguration configuration, string clientName)
    {
        services.AddOptions<RabbitMqOptions>()
            .Bind(configuration.GetSection(RabbitMqOptions.Section))
            .PostConfigure(o =>
            {
                o.ClientName = clientName;
                if (string.IsNullOrEmpty(o.Password) && configuration["RABBITMQ_PASSWORD"] is { Length: > 0 } password)
                {
                    o.Password = password;
                }

                if (configuration["RABBITMQ_USER"] is { Length: > 0 } user && o.Username == "guest")
                {
                    o.Username = user;
                }
            });
        services.AddSingleton<RabbitMqConnection>();
        services.AddSingleton<IMessagePublisher, RabbitMqPublisher>();
        services.AddHealthChecks().Add(new HealthCheckRegistration(
            "rabbitmq",
            sp => new RabbitMqHealthCheck(sp.GetRequiredService<RabbitMqConnection>()),
            failureStatus: HealthStatus.Degraded,
            tags: ["ready"]));
        return services;
    }

    /// <summary>
    /// Wakes the relay after commits and runs it. Call <c>AddOutboxInterceptor</c> on the DbContext options too.
    /// </summary>
    public static IServiceCollection AddOutboxRelay<TContext>(this IServiceCollection services, IConfiguration configuration)
        where TContext : DbContext
    {
        services.AddOptions<OutboxRelayOptions>().Bind(configuration.GetSection(OutboxRelayOptions.Section));
        services.AddSingleton<OutboxSignal>();
        services.AddSingleton<OutboxCommitInterceptor>();
        services.AddHostedService<OutboxRelay<TContext>>();
        return services;
    }

    public static DbContextOptionsBuilder AddOutboxInterceptor(this DbContextOptionsBuilder options, IServiceProvider services) =>
        options.AddInterceptors(services.GetRequiredService<OutboxCommitInterceptor>());

    public static IServiceCollection AddMessageConsumer<TContext, TMessage, THandler>(this IServiceCollection services, string queue, string consumerName, ushort concurrency = 1)
        where TContext : DbContext
        where TMessage : class, IIntegrationMessage
        where THandler : class, IMessageHandler<TMessage>
    {
        services.AddScoped<THandler>();
        services.TryAddScoped<AfterCommit>();
        services.AddSingleton(new ConsumerOptions<TMessage>(queue, consumerName, concurrency));
        services.AddHostedService<MessageConsumer<TContext, TMessage, THandler>>();
        return services;
    }
}

/// <summary>Degraded (not unhealthy) when the broker is unreachable: the outbox keeps the service useful meanwhile.</summary>
internal sealed class RabbitMqHealthCheck(RabbitMqConnection connection) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default) =>
        connection.IsOpen || await connection.TryConnectAsync(TimeSpan.FromSeconds(3), cancellationToken)
            ? HealthCheckResult.Healthy("Connected to RabbitMQ.")
            : new HealthCheckResult(context.Registration.FailureStatus, "Not connected to RabbitMQ; messages wait in the outbox.");
}

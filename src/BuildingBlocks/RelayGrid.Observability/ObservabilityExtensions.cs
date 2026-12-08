using System.Diagnostics;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Npgsql;
using OpenTelemetry.Logs;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;

namespace RelayGrid.Observability;

public static partial class ObservabilityExtensions
{
    public const string CorrelationHeader = "X-Correlation-Id";

    /// <summary>
    /// OpenTelemetry traces, metrics and logs for a RelayGrid service. Telemetry is always produced in-process (so trace
    /// ids appear in logs and attempt records), but it is exported only when <c>OTEL_EXPORTER_OTLP_ENDPOINT</c> is set,
    /// for example to the local Grafana stack (<c>docker compose --profile observability up</c>). With no endpoint
    /// configured, nothing is sent anywhere.
    /// </summary>
    /// <param name="additionalMeters">Other meters the service owns (the Gateway's rate-limit meter), exported with RelayGrid's own.</param>
    public static WebApplicationBuilder AddRelayGridObservability(this WebApplicationBuilder builder, string serviceName, params string[] additionalMeters)
    {
        var exportTo = builder.Configuration["OTEL_EXPORTER_OTLP_ENDPOINT"];
        var export = !string.IsNullOrWhiteSpace(exportTo);
        var version = typeof(ObservabilityExtensions).Assembly.GetName().Version?.ToString() ?? "1.0.0";

        builder.Logging.AddOpenTelemetry(logging =>
        {
            logging.IncludeScopes = true;
            logging.IncludeFormattedMessage = true;
            if (export)
            {
                logging.AddOtlpExporter();
            }
        });

        var otel = builder.Services.AddOpenTelemetry()
            .ConfigureResource(resource => resource
                .AddService(serviceName, serviceNamespace: "relaygrid", serviceVersion: version)
                .AddAttributes([new("deployment.environment.name", builder.Environment.EnvironmentName)]))
            .WithTracing(tracing =>
            {
                tracing
                    .AddSource(RelayGridTelemetry.Name)
                    .AddAspNetCoreInstrumentation(o =>
                    {
                        // Health probes would drown out real traffic.
                        o.Filter = context => !context.Request.Path.StartsWithSegments("/health", StringComparison.OrdinalIgnoreCase);
                    })
                    .AddHttpClientInstrumentation(o => o.RecordException = true)
                    .AddNpgsql();
                if (export)
                {
                    tracing.AddOtlpExporter();
                }
            })
            .WithMetrics(metrics =>
            {
                metrics
                    .AddMeter([RelayGridTelemetry.Name, .. additionalMeters])
                    .AddAspNetCoreInstrumentation()
                    .AddHttpClientInstrumentation();
                if (export)
                {
                    metrics.AddOtlpExporter();
                }
            });
        _ = otel;
        return builder;
    }

    /// <summary>
    /// Reads <c>X-Correlation-Id</c> (or uses the trace id when absent or malformed), echoes it on the response, tags the
    /// current span, and adds it to the logging scope so every log line of the request can be found by it.
    /// </summary>
    public static IApplicationBuilder UseRelayGridCorrelation(this IApplicationBuilder app) => app.Use(async (context, next) =>
    {
        var supplied = context.Request.Headers[CorrelationHeader].ToString();
        var correlationId = IsValidCorrelationId(supplied)
            ? supplied
            : Activity.Current?.TraceId.ToHexString() ?? Guid.NewGuid().ToString("N");
        context.Response.Headers[CorrelationHeader] = correlationId;
        Activity.Current?.SetTag("relaygrid.correlation_id", correlationId);
        var logger = context.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger("RelayGrid.Correlation");
        using (logger.BeginScope(new Dictionary<string, object> { ["CorrelationId"] = correlationId }))
        {
            await next(context);
        }
    });

    /// <summary>Only short, plain ids are echoed back (no header injection, no log forging).</summary>
    internal static bool IsValidCorrelationId(string? value) => value is { Length: > 0 and <= 64 } && SafeId().IsMatch(value);

    [GeneratedRegex("^[A-Za-z0-9._:-]+$")]
    private static partial Regex SafeId();
}

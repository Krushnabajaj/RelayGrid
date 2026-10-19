using Microsoft.AspNetCore.Diagnostics;
using Npgsql;

namespace RelayGrid.WebhookService.Api;

/// <summary>
/// If PostgreSQL can't be reached, nothing was stored, so the honest answer is 503 with Retry-After, never 202
/// and never a bare 500. Clients retry with the same Idempotency-Key and can't create duplicates.
/// </summary>
internal sealed class DatabaseUnavailableExceptionHandler(IProblemDetailsService problemDetails, ILogger<DatabaseUnavailableExceptionHandler> logger) : IExceptionHandler
{
    public const int RetryAfterSeconds = 5;

    public async ValueTask<bool> TryHandleAsync(HttpContext httpContext, Exception exception, CancellationToken cancellationToken)
    {
        if (!IsDatabaseUnavailable(exception))
        {
            return false;
        }

        logger.LogWarning(exception, "Database unavailable while handling {Method} {Path}", httpContext.Request.Method, httpContext.Request.Path);
        httpContext.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
        httpContext.Response.Headers.RetryAfter = RetryAfterSeconds.ToString(System.Globalization.CultureInfo.InvariantCulture);
        return await problemDetails.TryWriteAsync(new ProblemDetailsContext
        {
            HttpContext = httpContext,
            Exception = exception,
            ProblemDetails =
            {
                Status = StatusCodes.Status503ServiceUnavailable,
                Title = "Temporarily unavailable",
                Detail = $"RelayGrid could not reach its database, so nothing was stored. Retry in {RetryAfterSeconds} seconds with the same Idempotency-Key.",
            },
        });
    }

    internal static bool IsDatabaseUnavailable(Exception exception)
    {
        for (var e = exception; e is not null; e = e.InnerException)
        {
            // PostgresException is an error *reported by* a reachable server; only treat it as an outage if transient.
            if (e is NpgsqlException npgsql && (npgsql is not PostgresException || npgsql.IsTransient))
            {
                return true;
            }

            if (e is TimeoutException or System.Net.Sockets.SocketException)
            {
                return true;
            }
        }

        return false;
    }
}

using Microsoft.AspNetCore.Diagnostics;
using Npgsql;

namespace RelayGrid.FailureSimulator.Api;

/// <summary>
/// If PostgreSQL can't be reached, the honest answer is 503 with Retry-After, never a bare 500. For the hook endpoint
/// that is also what a real receiver in trouble would say, so the sender simply retries.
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
                Detail = $"The simulator could not reach its database, so nothing was recorded. Retry in {RetryAfterSeconds} seconds.",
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

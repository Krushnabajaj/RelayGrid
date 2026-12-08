using Microsoft.AspNetCore.Diagnostics;
using RelayGrid.Gateway.Edge;

namespace RelayGrid.Gateway.Api;

/// <summary>
/// Turns request-reading failures (malformed JSON, a body over the size limit while streaming) into 400/413
/// Problem Details instead of 500, consistently in every environment.
/// </summary>
internal sealed class BadRequestExceptionHandler(IProblemDetailsService problemDetails) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext httpContext, Exception exception, CancellationToken cancellationToken)
    {
        if (exception is not BadHttpRequestException badRequest)
        {
            return false;
        }

        httpContext.Response.StatusCode = badRequest.StatusCode;
        return await problemDetails.TryWriteAsync(new ProblemDetailsContext
        {
            HttpContext = httpContext,
            Exception = exception,
            ProblemDetails =
            {
                Status = badRequest.StatusCode,
                Title = badRequest.StatusCode == StatusCodes.Status413PayloadTooLarge ? "Request body too large" : "Request could not be read",
                Detail = badRequest.StatusCode == StatusCodes.Status413PayloadTooLarge
                    ? $"The limit for this API is {httpContext.Items[BodyLimitMiddleware.ItemKey] ?? BodyLimitMiddleware.ManagementBytes} bytes."
                    : "The request body is missing or is not valid JSON for this operation.",
            },
        });
    }
}

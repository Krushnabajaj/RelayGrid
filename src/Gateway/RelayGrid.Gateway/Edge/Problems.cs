namespace RelayGrid.Gateway.Edge;

/// <summary>Writes RFC 9457 Problem Details from middleware (through IProblemDetailsService, so traceId and correlationId are included).</summary>
public static class Problems
{
    public static Task WriteAsync(HttpContext context, int status, string title, string detail, IDictionary<string, object?>? extensions = null) =>
        TypedResults.Problem(statusCode: status, title: title, detail: detail, extensions: extensions).ExecuteAsync(context);
}

using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using RelayGrid.FailureSimulator.Domain;
using RelayGrid.FailureSimulator.Infrastructure;
using RelayGrid.Outbound;

namespace RelayGrid.FailureSimulator.Api;

/// <summary>
/// Scenario management (tenant-scoped). Unknown, foreign and expired ids all return 404, never 403, so a caller can't
/// probe for other tenants' scenarios. Scenarios are immutable: create a new one to change behaviour.
/// </summary>
internal static class ScenariosApi
{
    public const int DefaultPageSize = 50;
    public const int MaxPageSize = 100;

    public static RouteGroupBuilder MapScenariosApi(this RouteGroupBuilder v1)
    {
        var scenarios = v1.MapGroup("/simulator/scenarios").WithTags("Scenarios");
        scenarios.MapPost("/", CreateScenario);
        scenarios.MapGet("/", ListScenarios);
        scenarios.MapGet("/{id}", GetScenario);
        scenarios.MapDelete("/{id}", DeleteScenario);
        scenarios.MapGet("/{id}/requests", ListRequests);
        return v1;
    }

    private static async Task<Results<Created<ScenarioResponse>, ValidationProblem, ProblemHttpResult>> CreateScenario(
        CreateScenarioRequest request, HttpContext http, SimulatorDbContext db, TenantContext tenant, IOptions<SimulatorOptions> options, TimeProvider clock, CancellationToken ct)
    {
        var errors = new Dictionary<string, string[]>();
        var parameters = Validate(request, errors, out var mode, out var verify, out var secret);
        if (errors.Count > 0)
        {
            return TypedResults.ValidationProblem(errors);
        }

        var now = clock.GetUtcNow();
        var active = await db.Scenarios.CountAsync(s => s.ExpiresAt > now, ct);
        if (active >= Scenario.MaxActivePerTenant)
        {
            return TypedResults.Problem(
                statusCode: StatusCodes.Status409Conflict,
                title: "Too many scenarios",
                detail: $"A tenant can have at most {Scenario.MaxActivePerTenant} active scenarios. Delete some, or wait for them to expire (24 hours after creation).");
        }

        var scenario = Scenario.Create(tenant.TenantId, request.Name!, mode, parameters!, verify, secret, now);
        db.Scenarios.Add(scenario);
        await db.SaveChangesAsync(ct);

        var response = ScenarioResponse.From(scenario, HookBaseUrl(http, options)) with { SigningSecret = scenario.SigningSecret };
        return TypedResults.Created($"/v1/simulator/scenarios/{response.Id}", response);
    }

    private static async Task<Results<Ok<Page<ScenarioResponse>>, ValidationProblem>> ListScenarios(
        HttpContext http, SimulatorDbContext db, IOptions<SimulatorOptions> options, TimeProvider clock, int? limit, string? cursor, CancellationToken ct)
    {
        if (ValidatePaging(limit, cursor, out var pageSize, out var after) is { } problem)
        {
            return problem;
        }

        var now = clock.GetUtcNow();
        var query = db.Scenarios.AsNoTracking().Where(s => s.ExpiresAt > now);
        if (cursor is not null)
        {
            query = query.Where(s => EF.Functions.LessThan(
                ValueTuple.Create(s.CreatedAt, s.Id),
                ValueTuple.Create(after.CreatedAt, after.Id)));
        }

        var rows = await query
            .OrderByDescending(s => s.CreatedAt)
            .ThenByDescending(s => s.Id)
            .Take(pageSize + 1)
            .ToListAsync(ct);

        var hasMore = rows.Count > pageSize;
        var page = hasMore ? rows[..pageSize] : rows;
        var next = hasMore ? new Cursor(page[^1].CreatedAt, page[^1].Id).Encode() : null;
        var baseUrl = HookBaseUrl(http, options);
        return TypedResults.Ok(new Page<ScenarioResponse>(page.ConvertAll(s => ScenarioResponse.From(s, baseUrl)), next));
    }

    private static async Task<Results<Ok<ScenarioResponse>, NotFound>> GetScenario(
        string id, HttpContext http, SimulatorDbContext db, IOptions<SimulatorOptions> options, TimeProvider clock, CancellationToken ct)
    {
        var scenario = await FindScenario(db, id, clock.GetUtcNow(), ct);
        return scenario is null ? TypedResults.NotFound() : TypedResults.Ok(ScenarioResponse.From(scenario, HookBaseUrl(http, options)));
    }

    private static async Task<Results<NoContent, NotFound>> DeleteScenario(string id, SimulatorDbContext db, TimeProvider clock, CancellationToken ct)
    {
        if (!PrefixedId.TryParse(PrefixedId.Scenario, id, out var scenarioId))
        {
            return TypedResults.NotFound();
        }

        // Received requests are removed with it (ON DELETE CASCADE). The tenant query filter applies to ExecuteDelete too.
        var now = clock.GetUtcNow();
        var deleted = await db.Scenarios.Where(s => s.Id == scenarioId && s.ExpiresAt > now).ExecuteDeleteAsync(ct);
        return deleted == 0 ? TypedResults.NotFound() : TypedResults.NoContent();
    }

    private static async Task<Results<Ok<ReceivedRequestsPage>, NotFound, ValidationProblem>> ListRequests(
        string id, SimulatorDbContext db, TimeProvider clock, int? limit, string? cursor, CancellationToken ct)
    {
        var scenario = await FindScenario(db, id, clock.GetUtcNow(), ct);
        if (scenario is null)
        {
            return TypedResults.NotFound();
        }

        if (ValidatePaging(limit, cursor, out var pageSize, out var after) is { } problem)
        {
            return problem;
        }

        var requests = db.ReceivedRequests.AsNoTracking().Where(r => r.ScenarioId == scenario.Id);

        // The summary covers every request of the scenario (bounded by its 24-hour life); only three small columns are read.
        var outcomes = await requests
            .Select(r => new RequestOutcomeRow(r.Sequence, r.RespondedStatus, r.RespondedAfterMs))
            .ToListAsync(ct);
        var summary = ScenarioSummary.Build(scenario.Mode, scenario.Params, scenario.ReceivedCount, outcomes);

        var pageQuery = requests;
        if (cursor is not null)
        {
            pageQuery = pageQuery.Where(r => EF.Functions.LessThan(
                ValueTuple.Create(r.ReceivedAt, r.Id),
                ValueTuple.Create(after.CreatedAt, after.Id)));
        }

        var rows = await pageQuery
            .OrderByDescending(r => r.ReceivedAt)
            .ThenByDescending(r => r.Id)
            .Take(pageSize + 1)
            .ToListAsync(ct);

        var hasMore = rows.Count > pageSize;
        var page = hasMore ? rows[..pageSize] : rows;
        var next = hasMore ? new Cursor(page[^1].ReceivedAt, page[^1].Id).Encode() : null;
        var items = page.ConvertAll(r => new ReceivedRequestResponse(
            PrefixedId.Format(PrefixedId.ReceivedRequest, r.Id),
            r.WebhookId,
            r.ReceivedAt,
            r.Sequence,
            r.SignatureValid,
            r.Sequence is null ? Outcomes.ForStatus(r.RespondedStatus ?? StatusCodes.Status401Unauthorized) : new RequestOutcomeRow(r.Sequence, r.RespondedStatus, r.RespondedAfterMs).Outcome,
            r.Sequence is { } sequence ? ScenarioBehavior.ExpectedOutcome(scenario.Mode, scenario.Params, sequence) : null,
            r.RespondedStatus,
            r.RespondedAfterMs,
            r.BodyBytes));
        return TypedResults.Ok(new ReceivedRequestsPage(summary, items, next));
    }

    /// <summary>Validates a create request. Returns the normalised parameters; sets <paramref name="errors"/> on failure.</summary>
    internal static ScenarioParameters? Validate(
        CreateScenarioRequest request, Dictionary<string, string[]> errors, out ScenarioMode mode, out bool verify, out string? secret)
    {
        secret = null;
        if (string.IsNullOrWhiteSpace(request.Name) || request.Name.Trim().Length > Scenario.MaxNameLength)
        {
            errors["name"] = [$"Give the scenario a name of 1 to {Scenario.MaxNameLength} characters."];
        }

        ScenarioParameters? parameters = null;
        if (ScenarioModes.TryParse(request.Mode, out mode))
        {
            parameters = ScenarioParameters.Parse(mode, request.Params, errors);
        }
        else
        {
            errors["mode"] = [$"Use one of: {string.Join(", ", ScenarioModes.Names)}."];
        }

        verify = request.VerifySignature ?? request.SigningSecret is not null;
        if (verify)
        {
            if (request.SigningSecret is null)
            {
                secret = StandardWebhooks.GenerateSecret();
            }
            else if (StandardWebhooks.IsValidSecret(request.SigningSecret))
            {
                secret = request.SigningSecret;
            }
            else
            {
                errors["signingSecret"] = [
                    $"Use a Standard Webhooks secret: {StandardWebhooks.SecretPrefix} followed by base64 of at least 24 random bytes. Omit it to have one generated."];
            }
        }
        else if (request.SigningSecret is not null)
        {
            errors["signingSecret"] = ["A signing secret is only used with verifySignature: true."];
        }

        return parameters;
    }

    private static ValidationProblem? ValidatePaging(int? limit, string? cursor, out int pageSize, out Cursor after)
    {
        pageSize = limit ?? DefaultPageSize;
        after = default;
        var errors = new Dictionary<string, string[]>();
        if (pageSize is < 1 or > MaxPageSize)
        {
            errors["limit"] = [$"Use a limit between 1 and {MaxPageSize}."];
        }

        if (cursor is not null && !Cursor.TryDecode(cursor, out after))
        {
            errors["cursor"] = ["This cursor is not valid. Use the nextCursor value from a previous page."];
        }

        return errors.Count > 0 ? TypedResults.ValidationProblem(errors) : null;
    }

    private static Task<Scenario?> FindScenario(SimulatorDbContext db, string id, DateTimeOffset now, CancellationToken ct) =>
        PrefixedId.TryParse(PrefixedId.Scenario, id, out var guid)
            ? db.Scenarios.AsNoTracking().FirstOrDefaultAsync(s => s.Id == guid && s.ExpiresAt > now, ct)
            : Task.FromResult<Scenario?>(null);

    private static string HookBaseUrl(HttpContext http, IOptions<SimulatorOptions> options) =>
        options.Value.PublicBaseUrl is { Length: > 0 } configured
            ? configured
            : $"{http.Request.Scheme}://{http.Request.Host}{http.Request.PathBase}";
}

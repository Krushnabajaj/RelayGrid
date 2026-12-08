using System.Text.Json;
using System.Text.Json.Serialization;
using RelayGrid.FailureSimulator.Domain;

namespace RelayGrid.FailureSimulator.Api;

// Public API contracts (v1). Request fields are nullable so missing values become validation errors, not 500s.

/// <summary>
/// <c>verifySignature</c> defaults to true when a <c>signingSecret</c> is given. With <c>verifySignature: true</c> and no
/// secret, the simulator generates one and returns it once, in the creation response.
/// </summary>
public sealed record CreateScenarioRequest(string? Name, string? Mode, JsonElement? Params, bool? VerifySignature, string? SigningSecret);

public sealed record ScenarioResponse(
    string Id,
    string Name,
    string Mode,
    ScenarioParameters Params,
    bool VerifySignature,
    string HookUrl,
    string Expected,
    int ReceivedCount,
    DateTimeOffset CreatedAt,
    DateTimeOffset ExpiresAt)
{
    /// <summary>Only in the creation response; never returned again.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? SigningSecret { get; init; }

    public static ScenarioResponse From(Scenario s, string hookBaseUrl) => new(
        PrefixedId.Format(PrefixedId.Scenario, s.Id),
        s.Name,
        ScenarioModes.ToName(s.Mode),
        s.Params,
        s.VerifySignature,
        HooksApi.HookUrl(hookBaseUrl, s.Id),
        ScenarioBehavior.Describe(s.Mode, s.Params),
        s.ReceivedCount,
        s.CreatedAt,
        s.ExpiresAt);
}

/// <summary>One received request: metadata only, the body is never stored.</summary>
/// <param name="Outcome">"200", "503", "401" (bad signature), "no_response" (client gave up) or "pending" (still held).</param>
/// <param name="ExpectedOutcome">What the scenario should answer this request; null when rejected or when the mode is random.</param>
public sealed record ReceivedRequestResponse(
    string Id,
    string? WebhookId,
    DateTimeOffset ReceivedAt,
    int? Sequence,
    bool? SignatureValid,
    string Outcome,
    string? ExpectedOutcome,
    int? RespondedStatus,
    int? RespondedAfterMs,
    int BodyBytes);

/// <summary>A page of received requests (newest first) plus the expected-vs-actual summary over all of them.</summary>
public sealed record ReceivedRequestsPage(ScenarioSummary Summary, IReadOnlyList<ReceivedRequestResponse> Data, string? NextCursor);

/// <summary>A page of results. Pass <see cref="NextCursor"/> as <c>cursor</c> to get the next (older) page; null means no more.</summary>
public sealed record Page<T>(IReadOnlyList<T> Data, string? NextCursor);

/// <summary>The body the hook endpoint answers with (except for statuses that can't have a body, such as 204).</summary>
public sealed record HookResponse(string Scenario, int Sequence, int Status);

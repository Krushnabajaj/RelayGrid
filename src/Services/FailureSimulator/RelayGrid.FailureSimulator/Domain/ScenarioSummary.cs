namespace RelayGrid.FailureSimulator.Domain;

/// <summary>The fields of a received request the summary needs (a projection, so bodies or ids are never loaded).</summary>
public readonly record struct RequestOutcomeRow(int? Sequence, int? RespondedStatus, int? RespondedAfterMs)
{
    /// <summary>"503", <see cref="Outcomes.NoResponse"/> or <see cref="Outcomes.Pending"/>.</summary>
    public string Outcome => RespondedStatus is not { } status
        ? Outcomes.NoResponse
        : RespondedAfterMs is null ? Outcomes.Pending : Outcomes.ForStatus(status);
}

/// <summary>Expected outcome versus what the scenario actually answered so far.</summary>
/// <param name="Expected">One sentence describing the scenario's behaviour.</param>
/// <param name="Received">Every request recorded, including those rejected for their signature.</param>
/// <param name="RejectedSignatures">Requests answered 401 before the mode decision (not counted below).</param>
/// <param name="Counted">Requests that reached the mode decision.</param>
/// <param name="Pending">Counted requests still being held (slow or timeout mode).</param>
/// <param name="ActualOutcomes">Finished counted requests by outcome ("200", "503", "no_response").</param>
/// <param name="ExpectedOutcomes">What those same requests should have got; null when the mode is random.</param>
/// <param name="Mismatched">Finished requests whose outcome differs from the expected one; null when random.</param>
/// <param name="NextExpectedOutcome">What the next request will get; null when random.</param>
public sealed record ScenarioSummary(
    string Expected,
    int Received,
    int RejectedSignatures,
    int Counted,
    int Pending,
    IReadOnlyDictionary<string, int> ActualOutcomes,
    IReadOnlyDictionary<string, int>? ExpectedOutcomes,
    int? Mismatched,
    string? NextExpectedOutcome)
{
    public bool? MatchesExpected => Mismatched is { } m ? m == 0 : null;

    public static ScenarioSummary Build(ScenarioMode mode, ScenarioParameters parameters, int countedSoFar, IEnumerable<RequestOutcomeRow> rows)
    {
        ArgumentNullException.ThrowIfNull(rows);
        var actual = new SortedDictionary<string, int>(StringComparer.Ordinal);
        var expected = new SortedDictionary<string, int>(StringComparer.Ordinal);
        // Determinism is a property of the mode and its parameters, not of individual requests.
        var deterministic = ScenarioBehavior.ExpectedOutcome(mode, parameters, 1) is not null;
        int received = 0, rejected = 0, counted = 0, pending = 0, mismatched = 0;

        foreach (var row in rows)
        {
            received++;
            if (row.Sequence is not { } sequence)
            {
                rejected++;
                continue;
            }

            counted++;
            var outcome = row.Outcome;
            if (outcome == Outcomes.Pending)
            {
                pending++;
                continue;
            }

            Increment(actual, outcome);
            if (deterministic && ScenarioBehavior.ExpectedOutcome(mode, parameters, sequence) is { } wanted)
            {
                Increment(expected, wanted);
                mismatched += wanted == outcome ? 0 : 1;
            }
        }

        return new ScenarioSummary(
            ScenarioBehavior.Describe(mode, parameters),
            received,
            rejected,
            counted,
            pending,
            actual,
            deterministic ? expected : null,
            deterministic ? mismatched : null,
            ScenarioBehavior.ExpectedOutcome(mode, parameters, countedSoFar + 1));
    }

    private static void Increment(SortedDictionary<string, int> counts, string key) =>
        counts[key] = counts.GetValueOrDefault(key) + 1;
}

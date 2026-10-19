namespace RelayGrid.WebhookService.Domain;

/// <summary>Named retry policies (ARCHITECTURE.md §9.2). The schedule itself is applied by the Job Service.</summary>
public enum RetryPolicyName
{
    Standard,
    DemoFast,
}

public static class RetryPolicies
{
    public const string StandardName = "standard";
    public const string DemoFastName = "demo-fast";

    public static string ToName(RetryPolicyName policy) => policy switch
    {
        RetryPolicyName.Standard => StandardName,
        RetryPolicyName.DemoFast => DemoFastName,
        _ => throw new ArgumentOutOfRangeException(nameof(policy), policy, null),
    };

    public static bool TryParse(string? name, out RetryPolicyName policy)
    {
        switch (name)
        {
            case StandardName: policy = RetryPolicyName.Standard; return true;
            case DemoFastName: policy = RetryPolicyName.DemoFast; return true;
            default: policy = default; return false;
        }
    }

    public static RetryPolicyName Parse(string name) =>
        TryParse(name, out var policy) ? policy : throw new FormatException($"Unknown retry policy '{name}'.");
}

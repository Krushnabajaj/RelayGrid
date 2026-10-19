using System.Text.RegularExpressions;

namespace RelayGrid.UnitTests.Architecture;

/// <summary>
/// Guards a mistake that leaked deliveries across tenants during development (caught by DeliveriesApiTests):
/// in EF Core a bare <c>IgnoreQueryFilters()</c> on any source disables every filter in the whole query, the tenant
/// filter included. Public API code may only bypass named filters such as soft-delete.
/// </summary>
public sealed partial class TenantIsolationRulesTests
{
    [Fact]
    public void Public_api_code_never_ignores_all_query_filters()
    {
        var root = FindRepositoryRoot();
        var apiFiles = Directory.GetFiles(Path.Combine(root, "src", "Services"), "*.cs", SearchOption.AllDirectories)
            .Where(f => f.Contains($"{Path.DirectorySeparatorChar}Api{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            .Where(f => !f.EndsWith("InternalApi.cs", StringComparison.Ordinal)) // service-to-service, checks ownership explicitly
            .ToList();

        Assert.NotEmpty(apiFiles);
        var offenders = apiFiles.Where(f => BareIgnore().IsMatch(File.ReadAllText(f))).Select(Path.GetFileName).ToList();
        Assert.True(offenders.Count == 0, $"Bare IgnoreQueryFilters() in public API code: {string.Join(", ", offenders)}. Use IgnoreQueryFilters([<named filter>]).");
    }

    private static string FindRepositoryRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "RelayGrid.slnx")))
        {
            dir = dir.Parent;
        }

        return dir?.FullName ?? throw new InvalidOperationException("Repository root (RelayGrid.slnx) not found.");
    }

    [GeneratedRegex(@"IgnoreQueryFilters\(\s*\)")]
    private static partial Regex BareIgnore();
}

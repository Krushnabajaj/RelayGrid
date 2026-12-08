using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace RelayGrid.Policy.Infrastructure;

/// <summary>Used only by <c>dotnet ef migrations add</c>; it never opens a connection.</summary>
internal sealed class DesignTimeDbContextFactory : IDesignTimeDbContextFactory<PolicyDbContext>
{
    public PolicyDbContext CreateDbContext(string[] args)
    {
        var options = new DbContextOptionsBuilder<PolicyDbContext>();
        PolicyDbContext.Configure(options, "Host=localhost;Database=relaygrid;Username=rg_policy");
        return new PolicyDbContext(options.Options);
    }
}

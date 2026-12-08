using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace RelayGrid.FailureSimulator.Infrastructure;

/// <summary>Used only by <c>dotnet ef migrations add</c>; it never opens a connection.</summary>
internal sealed class DesignTimeDbContextFactory : IDesignTimeDbContextFactory<SimulatorDbContext>
{
    public SimulatorDbContext CreateDbContext(string[] args)
    {
        var options = new DbContextOptionsBuilder<SimulatorDbContext>();
        SimulatorDbContext.Configure(options, "Host=localhost;Database=relaygrid;Username=rg_simulator");
        return new SimulatorDbContext(options.Options, new TenantContext());
    }
}

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace RelayGrid.JobProcessingService.Infrastructure;

/// <summary>
/// Used by <c>dotnet ef</c>. Points at the RelayGrid Compose database (port 55432), never at another PostgreSQL that
/// may be running on 5432. <c>migrations add</c> never connects; <c>migrations remove</c> does.
/// </summary>
internal sealed class DesignTimeDbContextFactory : IDesignTimeDbContextFactory<JobsDbContext>
{
    public JobsDbContext CreateDbContext(string[] args)
    {
        var options = new DbContextOptionsBuilder<JobsDbContext>();
        JobsDbContext.Configure(options, "Host=127.0.0.1;Port=55432;Database=relaygrid;Username=rg_jobs");
        return new JobsDbContext(options.Options, new TenantContext());
    }
}

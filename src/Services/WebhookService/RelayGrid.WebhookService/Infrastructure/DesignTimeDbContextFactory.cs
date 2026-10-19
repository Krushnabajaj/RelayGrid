using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace RelayGrid.WebhookService.Infrastructure;

/// <summary>
/// Used by <c>dotnet ef</c>. Points at the RelayGrid Compose database (port 55432), never at another PostgreSQL that
/// may be running on 5432. <c>migrations add</c> never connects; <c>migrations remove</c> does.
/// </summary>
internal sealed class DesignTimeDbContextFactory : IDesignTimeDbContextFactory<WebhooksDbContext>
{
    public WebhooksDbContext CreateDbContext(string[] args)
    {
        var options = new DbContextOptionsBuilder<WebhooksDbContext>();
        WebhooksDbContext.Configure(options, "Host=127.0.0.1;Port=55432;Database=relaygrid;Username=rg_webhooks");
        return new WebhooksDbContext(options.Options, new TenantContext());
    }
}

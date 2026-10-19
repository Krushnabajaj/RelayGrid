using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace RelayGrid.WebhookService.Infrastructure;

/// <summary>Used only by <c>dotnet ef migrations add</c>; it never opens a connection.</summary>
internal sealed class DesignTimeDbContextFactory : IDesignTimeDbContextFactory<WebhooksDbContext>
{
    public WebhooksDbContext CreateDbContext(string[] args)
    {
        var options = new DbContextOptionsBuilder<WebhooksDbContext>();
        WebhooksDbContext.Configure(options, "Host=localhost;Database=relaygrid;Username=rg_webhooks");
        return new WebhooksDbContext(options.Options, new TenantContext());
    }
}

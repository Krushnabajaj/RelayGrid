using System.Net;
using System.Net.Sockets;
using RelayGrid.Outbound;

namespace RelayGrid.UnitTests.Outbound;

/// <summary>The connect-time guard, exercised with a fake DNS resolver so rebinding and private answers are deterministic.</summary>
public sealed class SsrfGuardTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData("10.0.0.5")]
    [InlineData("169.254.169.254")]
    [InlineData("127.0.0.1")]
    [InlineData("::1")]
    [InlineData("::ffff:192.168.1.1")]
    public async Task Hostname_resolving_to_a_blocked_address_is_refused_before_connecting(string address)
    {
        using var client = ClientResolvingTo(IPAddress.Parse(address));

        var error = await Assert.ThrowsAsync<HttpRequestException>(() => client.GetAsync("https://rebinding.example.test/hook", Ct));

        Assert.IsType<DestinationBlockedException>(error.InnerException ?? error, exactMatch: false);
    }

    [Fact]
    public async Task Literal_private_ip_in_the_url_is_refused()
    {
        using var client = new HttpClient(SsrfGuard.CreateHandler(new OutboundOptions()));

        var error = await Assert.ThrowsAsync<HttpRequestException>(() => client.GetAsync("https://10.1.2.3/hook", Ct));

        Assert.IsType<DestinationBlockedException>(error.InnerException ?? error, exactMatch: false);
    }

    [Fact]
    public async Task Allow_listed_development_host_may_reach_loopback()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        var accept = listener.AcceptTcpClientAsync(Ct).AsTask();
        using var client = new HttpClient(SsrfGuard.CreateHandler(new OutboundOptions { AllowInsecureHosts = ["localhost"] }, (_, _) => Task.FromResult(new[] { IPAddress.Loopback })))
        {
            Timeout = TimeSpan.FromSeconds(2),
        };

        _ = client.GetAsync($"http://localhost:{port}/hook", Ct);
        using var accepted = await accept.WaitAsync(TimeSpan.FromSeconds(5), Ct);

        Assert.True(accepted.Connected);
    }

    [Fact]
    public void Plain_http_is_only_allowed_for_listed_hosts()
    {
        var options = new OutboundOptions { AllowInsecureHosts = ["localhost"] };
        Assert.True(SsrfGuard.IsSchemeAllowed(new Uri("https://api.example.com"), options));
        Assert.True(SsrfGuard.IsSchemeAllowed(new Uri("http://localhost:5103/hooks/x"), options));
        Assert.False(SsrfGuard.IsSchemeAllowed(new Uri("http://api.example.com"), options));
    }

    [Fact]
    public void Handler_never_follows_redirects() =>
        Assert.False(SsrfGuard.CreateHandler(new OutboundOptions()).AllowAutoRedirect);

    private static HttpClient ClientResolvingTo(params IPAddress[] addresses) =>
        new(SsrfGuard.CreateHandler(new OutboundOptions(), (_, _) => Task.FromResult(addresses)));
}

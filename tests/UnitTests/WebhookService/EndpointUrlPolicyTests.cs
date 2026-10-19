using RelayGrid.WebhookService.Domain;

namespace RelayGrid.UnitTests.WebhookService;

public sealed class EndpointUrlPolicyTests
{
    private static readonly EndpointUrlPolicy Policy = new(new EndpointUrlPolicyOptions());

    [Theory]
    [InlineData("https://api.example.com/hooks")]
    [InlineData("https://api.example.com:8443/hooks?source=relaygrid")]
    [InlineData("https://93.184.215.14/hooks")]
    [InlineData("https://[2606:4700:4700::1111]/hooks")]
    [InlineData("https://bücher.example/hooks")]
    public void Accepts_public_https_urls(string url)
    {
        Assert.Null(Policy.Validate(url, out var uri));
        Assert.NotNull(uri);
    }

    [Theory]
    [InlineData(null, "Enter the endpoint URL.")]
    [InlineData("  ", "Enter the endpoint URL.")]
    [InlineData("/relative/path", "absolute https URL")]
    [InlineData("ftp://example.com/hooks", "absolute https URL")]
    [InlineData("file:///etc/passwd", "absolute https URL")]
    [InlineData("http://api.example.com/hooks", "Use https://")]
    [InlineData("https://user:secret@api.example.com/hooks", "username and password")]
    [InlineData("https://api.example.com/hooks#frag", "#fragment")]
    [InlineData("https://localhost/hooks", "local machine")]
    [InlineData("https://app.localhost/hooks", "local machine")]
    [InlineData("https://api.example.com:22/hooks", "Use port 443 or 8443")]
    public void Rejects_with_a_helpful_message(string? url, string expected)
    {
        var error = Policy.Validate(url, out var uri);
        Assert.NotNull(error);
        Assert.Contains(expected, error, StringComparison.Ordinal);
        Assert.Null(uri);
    }

    [Theory]
    [InlineData("https://127.0.0.1/hooks")]
    [InlineData("https://10.1.2.3/hooks")]
    [InlineData("https://172.16.0.1/hooks")]
    [InlineData("https://192.168.1.10/hooks")]
    [InlineData("https://169.254.169.254/latest/meta-data")] // cloud metadata
    [InlineData("https://100.64.0.1/hooks")]                // carrier-grade NAT
    [InlineData("https://0.0.0.0/hooks")]
    [InlineData("https://[::1]/hooks")]
    [InlineData("https://[fd00::1]/hooks")]
    [InlineData("https://[fe80::1]/hooks")]
    [InlineData("https://[::ffff:10.0.0.1]/hooks")]         // IPv4-mapped IPv6
    [InlineData("https://2130706433/hooks")]                // 127.0.0.1 written as a decimal integer
    [InlineData("https://0x7f.0.0.1/hooks")]                // 127.0.0.1 with a hex octet
    public void Rejects_private_and_reserved_ip_literals(string url)
    {
        var error = Policy.Validate(url, out _);
        Assert.Equal("This address is private or reserved. Use a public https URL.", error);
    }

    [Fact]
    public void Rejects_urls_longer_than_the_limit()
    {
        var url = "https://api.example.com/" + new string('a', EndpointUrlPolicy.MaxLength);
        Assert.Contains("at most 2048", Policy.Validate(url, out _), StringComparison.Ordinal);
    }

    [Fact]
    public void Allow_listed_development_host_may_use_http_and_any_port()
    {
        var policy = new EndpointUrlPolicy(new EndpointUrlPolicyOptions { AllowInsecureHosts = ["localhost"] });
        Assert.Null(policy.Validate("http://localhost:5199/hooks/abc", out var uri));
        Assert.Equal(5199, uri!.Port);
    }

    [Fact]
    public void Allow_list_does_not_extend_to_other_hosts()
    {
        var policy = new EndpointUrlPolicy(new EndpointUrlPolicyOptions { AllowInsecureHosts = ["localhost"] });
        Assert.NotNull(policy.Validate("http://127.0.0.1:5199/hooks", out _));
    }
}

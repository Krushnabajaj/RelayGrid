using System.Net;
using RelayGrid.WebhookService.Domain;

namespace RelayGrid.UnitTests.WebhookService;

public sealed class BlockedAddressRangesTests
{
    [Theory]
    [InlineData("0.0.0.0")]
    [InlineData("10.255.255.255")]
    [InlineData("100.127.255.255")]
    [InlineData("127.0.0.1")]
    [InlineData("169.254.169.254")]
    [InlineData("172.31.255.255")]
    [InlineData("192.168.0.1")]
    [InlineData("198.19.0.1")]
    [InlineData("224.0.0.1")]
    [InlineData("255.255.255.255")]
    [InlineData("::")]
    [InlineData("::1")]
    [InlineData("::ffff:192.168.0.1")]
    [InlineData("64:ff9b::a00:1")]
    [InlineData("2001:db8::1")]
    [InlineData("2002:c0a8:1::1")]
    [InlineData("fc00::1")]
    [InlineData("fdff:ffff::1")]
    [InlineData("fe80::1")]
    [InlineData("ff02::1")]
    public void Blocks_non_public_addresses(string address) =>
        Assert.True(BlockedAddressRanges.IsBlocked(IPAddress.Parse(address)));

    [Theory]
    [InlineData("1.1.1.1")]
    [InlineData("8.8.8.8")]
    [InlineData("100.63.255.255")]  // just below 100.64.0.0/10
    [InlineData("100.128.0.0")]     // just above it
    [InlineData("172.15.255.255")]  // just below 172.16.0.0/12
    [InlineData("172.32.0.0")]      // just above it
    [InlineData("2606:4700:4700::1111")]
    [InlineData("::ffff:8.8.8.8")]
    public void Allows_public_addresses(string address) =>
        Assert.False(BlockedAddressRanges.IsBlocked(IPAddress.Parse(address)));
}

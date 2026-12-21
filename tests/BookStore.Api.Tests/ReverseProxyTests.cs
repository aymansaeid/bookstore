using System.Net;
using BookStore.Api.Extensions;
using FluentAssertions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;

namespace BookStore.Api.Tests;

/// The rate limiter counts per IP. If the API sees the proxy's IP instead of the
/// visitor's, ten checkouts a minute block the whole shop.
public class ReverseProxyTests
{
    private static async Task<string> SeenIpAsync(string sender, string? header, params (string Key, string Value)[] settings)
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Configuration.AddInMemoryCollection(settings.ToDictionary(s => s.Key, s => (string?)s.Value));
        builder.Services.AddReverseProxySupport(builder.Configuration);

        await using var app = builder.Build();
        app.Use((context, next) =>
        {
            context.Connection.RemoteIpAddress = IPAddress.Parse(sender);
            return next();
        });
        app.UseReverseProxySupport();
        app.Run(context => context.Response.WriteAsync(context.Connection.RemoteIpAddress!.ToString()));
        await app.StartAsync();

        var request = new HttpRequestMessage(HttpMethod.Get, "/");
        if (header is not null)
            request.Headers.Add("CF-Connecting-IP", header);

        return await (await app.GetTestClient().SendAsync(request)).Content.ReadAsStringAsync();
    }

    private static readonly (string, string) DockerNetwork = ("ReverseProxy:KnownNetworks:0", "172.30.0.0/24");

    [Theory]
    [InlineData("172.30.0.10")]
    [InlineData("::ffff:172.30.0.10")] // how Kestrel reports IPv4 on a dual-stack socket
    public async Task ProxyInTheDockerNetwork_IsTrusted(string proxy) =>
        (await SeenIpAsync(proxy, "85.105.1.2", DockerNetwork)).Should().Be("85.105.1.2");

    [Fact]
    public async Task IPv6Visitors_AreRecognised() =>
        (await SeenIpAsync("172.30.0.10", "2a02:ff0::7", DockerNetwork)).Should().Be("2a02:ff0::7");

    [Fact]
    public async Task UnknownSender_CantChooseItsOwnIp() =>
        (await SeenIpAsync("203.0.113.9", "1.1.1.1", DockerNetwork)).Should().Be("203.0.113.9");

    [Fact]
    public async Task LocalDevelopment_StillWorksWithoutSettings() =>
        (await SeenIpAsync("127.0.0.1", "85.105.1.2")).Should().Be("85.105.1.2");

    [Theory]
    [InlineData("172.30.0.0")]
    [InlineData("0.0.0.0/0")]
    [InlineData("docker")]
    public async Task BadNetwork_StopsTheAppAtStartup(string network)
    {
        var act = () => SeenIpAsync("172.30.0.10", null, ("ReverseProxy:KnownNetworks:0", network));
        await act.Should().ThrowAsync<InvalidOperationException>().WithMessage("*KnownNetworks*");
    }
}

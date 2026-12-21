using System.Net;
using Microsoft.AspNetCore.HttpOverrides;

namespace BookStore.Api.Extensions;

/// Who is allowed to tell us the visitor's real IP.
public sealed class ReverseProxyOptions
{
    public const string SectionName = "ReverseProxy";

    /// The header carrying the visitor's IP. Cloudflare overwrites
    /// CF-Connecting-IP on every request, so a visitor can't fake it as long as
    /// the server is only reachable THROUGH Cloudflare (tunnel or firewall).
    public string ClientIpHeader { get; init; } = "CF-Connecting-IP";

    /// Single proxy addresses, e.g. "172.30.0.10".
    public string[] KnownProxies { get; init; } = [];

    /// Networks in CIDR form, e.g. the Docker network "172.30.0.0/24".
    public string[] KnownNetworks { get; init; } = [];
}

/// Without this, every visitor behind Docker looks like one IP (the proxy
/// container), and "10 checkouts per minute per IP" becomes 10 for the whole shop.
public static class ReverseProxyExtensions
{
    public static IServiceCollection AddReverseProxySupport(this IServiceCollection services, IConfiguration configuration)
    {
        var proxy = configuration.GetSection(ReverseProxyOptions.SectionName).Get<ReverseProxyOptions>()
                    ?? new ReverseProxyOptions();

        // Parsed here, not lazily: a typo must stop the app at startup, not
        // silently put every customer in one rate-limit bucket.
        var proxies = proxy.KnownProxies.Select(ParseAddress).ToList();
        var networks = proxy.KnownNetworks.Select(ParseNetwork).ToList();

        services.Configure<ForwardedHeadersOptions>(options =>
        {
            options.ForwardedHeaders = ForwardedHeaders.XForwardedFor;
            options.ForwardedForHeaderName = proxy.ClientIpHeader;

            // Added to the loopback defaults, so local development keeps working.
            foreach (var address in proxies)
                options.KnownProxies.Add(address);
            foreach (var network in networks)
                options.KnownIPNetworks.Add(network);
        });

        return services;
    }

    public static IApplicationBuilder UseReverseProxySupport(this WebApplication app)
    {
        app.UseForwardedHeaders();

        var header = app.Configuration.GetSection(ReverseProxyOptions.SectionName)
            .Get<ReverseProxyOptions>()?.ClientIpHeader ?? new ReverseProxyOptions().ClientIpHeader;
        var warned = 0;

        // The middleware above removes the header once it trusts the sender. Still
        // there means the proxy isn't listed: say so once, clearly, in the logs.
        return app.Use((context, next) =>
        {
            if (context.Request.Headers.ContainsKey(header) && Interlocked.Exchange(ref warned, 1) == 0)
            {
                app.Logger.LogWarning(
                    "{Header} arrived from {RemoteIp}, which is not a trusted proxy, so it was ignored and all visitors " +
                    "behind it share one rate limit. If that is your reverse proxy, add it to ReverseProxy:KnownNetworks.",
                    header, context.Connection.RemoteIpAddress);
            }

            return next();
        });
    }

    private static IPAddress ParseAddress(string value) =>
        IPAddress.TryParse(value, out var address)
            ? address
            : throw new InvalidOperationException($"ReverseProxy:KnownProxies: '{value}' is not an IP address.");

    private static System.Net.IPNetwork ParseNetwork(string value)
    {
        if (!System.Net.IPNetwork.TryParse(value, out var network))
            throw new InvalidOperationException(
                $"ReverseProxy:KnownNetworks: '{value}' is not a network like 172.30.0.0/24.");

        // Trusting every address would let any visitor pick their own IP.
        return network.PrefixLength > 0
            ? network
            : throw new InvalidOperationException("ReverseProxy:KnownNetworks must not trust the whole internet (/0).");
    }
}

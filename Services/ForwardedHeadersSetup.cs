using System.Net;
using Microsoft.AspNetCore.HttpOverrides;

namespace Monitoring.Blazor.Services;

public static class ForwardedHeadersSetup
{
    public static void Configure(ForwardedHeadersOptions options, IConfiguration configuration)
    {
        options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
        options.ForwardLimit = 1;

        var configuredProxyIps = configuration["Monitoring:TrustedProxyIps"];
        if (string.IsNullOrWhiteSpace(configuredProxyIps))
        {
            return;
        }

        foreach (var value in configuredProxyIps.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (!IPAddress.TryParse(value, out var address))
            {
                throw new InvalidOperationException(
                    $"Monitoring:TrustedProxyIps contains an invalid IP address: '{value}'.");
            }

            options.KnownProxies.Add(address);
        }
    }
}

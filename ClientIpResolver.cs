using System.Net;
using System.Net.Sockets;

namespace KeyFlare;

public sealed class ClientIpResolver
{
    // Cloudflare's published origin-facing networks: https://www.cloudflare.com/ips/
    private static readonly IPNetwork[] Cloudflare = """
        173.245.48.0/20 103.21.244.0/22 103.22.200.0/22 103.31.4.0/22 141.101.64.0/18
        108.162.192.0/18 190.93.240.0/20 188.114.96.0/20 197.234.240.0/22 198.41.128.0/17
        162.158.0.0/15 104.16.0.0/13 104.24.0.0/14 172.64.0.0/13 131.0.72.0/22
        2400:cb00::/32 2606:4700::/32 2803:f800::/32 2405:b500::/32 2405:8100::/32
        2a06:98c0::/29 2c0f:f248::/32
        """.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Select(IPNetwork.Parse).ToArray();

    private readonly HashSet<IPAddress> trustedProxies = [];

    public ClientIpResolver(IConfiguration config)
    {
        foreach (var entry in config.GetSection("KeyFlare:TrustedProxies").GetChildren())
        {
            if (ReadAddress(entry.Value) is not { } address)
                throw new InvalidOperationException($"'{entry.Path}' must contain a single proxy IP address.");

            trustedProxies.Add(address);
        }
    }

    public IPAddress? Resolve(IPAddress? peer, IHeaderDictionary headers)
    {
        if (peer is null) return null;
        peer = Normalize(peer);
        bool trustedProxy = trustedProxies.Contains(peer);
        if ((trustedProxy || Cloudflare.Any(network => network.Contains(peer))) &&
            ReadHeader(headers, "CF-Connecting-IP") is { } cloudflareClient)
        {
            if (cloudflareClient.AddressFamily == AddressFamily.InterNetwork && cloudflareClient.GetAddressBytes()[0] >= 240 &&
                ReadHeader(headers, "CF-Connecting-IPv6") is { AddressFamily: AddressFamily.InterNetworkV6 } ipv6)
                return ipv6;

            return cloudflareClient;
        }

        return trustedProxy ? ReadHeader(headers, "X-Real-IP") ?? peer : peer;
    }

    private static IPAddress? ReadHeader(IHeaderDictionary headers, string name)
    {
        var values = headers[name];
        return values.Count == 1 ? ReadAddress(values[0]) : null;
    }

    private static IPAddress? ReadAddress(string? value) =>
        value is not null && value.IndexOfAny([',', '[', ']', '%']) < 0 && IPAddress.TryParse(value.Trim(), out var address)
            ? Normalize(address) : null;

    private static IPAddress Normalize(IPAddress address) => address.IsIPv4MappedToIPv6 ? address.MapToIPv4() : address;
}

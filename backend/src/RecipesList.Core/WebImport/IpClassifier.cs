using System.Net;
using System.Net.Sockets;

namespace RecipesList.Core.WebImport;

/// <summary>
/// Decides whether the server may connect to an address when it fetches a user-supplied URL (PROJECT §4.8, an SSRF
/// guard). IPv4 uses a deny list of every special-purpose range; IPv6 is an allow list of global unicast, so anything
/// not known to be public (loopback, unspecified, ULA, link-local, multicast, NAT64, IPv4-compatible) is refused.
/// IPv4-mapped IPv6 addresses are judged as the IPv4 address they carry.
/// </summary>
public static class IpClassifier
{
    // RFC 6890 and friends. Network address and prefix length.
    private static readonly (uint Network, int Bits)[] BlockedV4 =
    [
        (V4(0, 0, 0, 0), 8), // "this network", including the unspecified address
        (V4(10, 0, 0, 0), 8), // private
        (V4(100, 64, 0, 0), 10), // CGNAT
        (V4(127, 0, 0, 0), 8), // loopback
        (V4(169, 254, 0, 0), 16), // link-local, including 169.254.169.254 (cloud metadata)
        (V4(172, 16, 0, 0), 12), // private
        (V4(192, 0, 0, 0), 24), // IETF protocol assignments
        (V4(192, 0, 2, 0), 24), // documentation
        (V4(192, 31, 196, 0), 24), // AS112
        (V4(192, 52, 193, 0), 24), // AMT
        (V4(192, 88, 99, 0), 24), // 6to4 relay anycast
        (V4(192, 168, 0, 0), 16), // private
        (V4(192, 175, 48, 0), 24), // AS112
        (V4(198, 18, 0, 0), 15), // benchmarking
        (V4(198, 51, 100, 0), 24), // documentation
        (V4(203, 0, 113, 0), 24), // documentation
        (V4(224, 0, 0, 0), 4), // multicast
        (V4(240, 0, 0, 0), 4), // reserved, including broadcast
    ];

    /// <summary>True only for an address that is routable on the public internet.</summary>
    public static bool IsPublic(IPAddress address)
    {
        ArgumentNullException.ThrowIfNull(address);
        var plain = address.IsIPv4MappedToIPv6 ? address.MapToIPv4() : address;
        return plain.AddressFamily switch
        {
            AddressFamily.InterNetwork => IsPublicV4(plain.GetAddressBytes()),
            AddressFamily.InterNetworkV6 => IsPublicV6(plain.GetAddressBytes()),
            _ => false,
        };
    }

    private static bool IsPublicV4(byte[] b)
    {
        var value = V4(b[0], b[1], b[2], b[3]);
        foreach (var (network, bits) in BlockedV4)
        {
            var mask = uint.MaxValue << (32 - bits);
            if ((value & mask) == network)
            {
                return false;
            }
        }

        return true;
    }

    private static bool IsPublicV6(byte[] b)
    {
        // Global unicast is 2000::/3; everything else is special-purpose.
        if ((b[0] & 0xE0) != 0x20)
        {
            return false;
        }

        var first = (b[0] << 8) | b[1];
        var second = (b[2] << 8) | b[3];

        // 2001::/23 (IETF special purpose, includes Teredo), 2001:db8::/32 (documentation),
        // 2002::/16 (6to4, carries an IPv4 address), 3fff::/20 (documentation).
        var ietf = first == 0x2001 && second < 0x0200;
        var documentation = first == 0x2001 && second == 0x0DB8;
        var sixToFour = first == 0x2002;
        var documentation2 = first == 0x3FFF && second < 0x1000;
        return !(ietf || documentation || sixToFour || documentation2);
    }

    private static uint V4(byte a, byte b, byte c, byte d) => ((uint)a << 24) | ((uint)b << 16) | ((uint)c << 8) | d;
}

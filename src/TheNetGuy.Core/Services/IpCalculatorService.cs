using System.Net;
using System.Net.Sockets;
using System.Numerics;
using System.Text;
using TheNetGuy.Core.Models;

namespace TheNetGuy.Core.Services;

public static class IpCalculatorService
{
    public static uint ToUInt32(IPAddress ip)
    {
        var b = ip.GetAddressBytes();
        return ((uint)b[0] << 24) | ((uint)b[1] << 16) | ((uint)b[2] << 8) | b[3];
    }

    public static IPAddress FromUInt32(uint value)
        => new([(byte)(value >> 24), (byte)(value >> 16), (byte)(value >> 8), (byte)value]);

    public static int MaskToPrefixLength(IPAddress mask)
    {
        uint v = ToUInt32(mask);
        int count = 0;
        while ((v & 0x80000000) != 0)
        {
            count++;
            v <<= 1;
        }
        return count;
    }

    public static IPAddress PrefixLengthToMask(int prefix)
    {
        prefix = Math.Clamp(prefix, 0, 32);
        uint mask = prefix == 0 ? 0 : uint.MaxValue << (32 - prefix);
        return FromUInt32(mask);
    }

    public static IPAddress GetNetworkAddress(IPAddress ip, int prefix)
    {
        uint mask = prefix == 0 ? 0 : uint.MaxValue << (32 - prefix);
        return FromUInt32(ToUInt32(ip) & mask);
    }

    public static IPv4CalculationResult CalculateIPv4(string inputIp, int? explicitPrefix = null)
    {
        var raw = inputIp.Trim();
        int prefix = explicitPrefix ?? 24;

        if (raw.Contains('/'))
        {
            var parts = raw.Split('/');
            raw = parts[0].Trim();
            if (parts.Length == 2 && int.TryParse(parts[1].Trim(), out var parsedPrefix))
                prefix = parsedPrefix;
        }

        if (!IPAddress.TryParse(raw, out var ip) || ip.AddressFamily != AddressFamily.InterNetwork)
            return new IPv4CalculationResult { IsValid = false, Error = "Invalid IPv4 address." };

        if (prefix is < 0 or > 32)
            return new IPv4CalculationResult { IsValid = false, Error = "Prefix length must be between /0 and /32." };

        uint ipVal = ToUInt32(ip);
        uint maskVal = prefix == 0 ? 0 : uint.MaxValue << (32 - prefix);
        uint wildcardVal = ~maskVal;
        uint netVal = ipVal & maskVal;
        uint bcastVal = netVal | wildcardVal;

        ulong total = prefix == 0 ? (1UL << 32) : (1UL << (32 - prefix));
        ulong usable = prefix switch
        {
            32 => 1,
            31 => 2, // RFC 3021 Point-to-Point
            _ => total - 2
        };

        uint firstHost = prefix >= 31 ? netVal : netVal + 1;
        uint lastHost = prefix >= 31 ? bcastVal : bcastVal - 1;

        var firstOctet = ip.GetAddressBytes()[0];
        var ipClass = firstOctet switch
        {
            < 128 => "Class A",
            < 192 => "Class B",
            < 224 => "Class C",
            < 240 => "Class D (Multicast)",
            _ => "Class E (Reserved)"
        };

        return new IPv4CalculationResult
        {
            IsValid = true,
            InputIp = ip.ToString(),
            PrefixLength = prefix,
            CidrNotation = $"{FromUInt32(netVal)}/{prefix}",
            SubnetMask = FromUInt32(maskVal).ToString(),
            WildcardMask = FromUInt32(wildcardVal).ToString(),
            NetworkAddress = FromUInt32(netVal).ToString(),
            BroadcastAddress = FromUInt32(bcastVal).ToString(),
            FirstUsableHost = FromUInt32(firstHost).ToString(),
            LastUsableHost = FromUInt32(lastHost).ToString(),
            TotalAddresses = total,
            UsableHosts = usable,
            IpClass = ipClass,
            AddressScope = ClassifyIPv4Scope(ip),
            IpBinary = FormatBinaryDotted(ipVal),
            MaskBinary = FormatBinaryDotted(maskVal),
            NetworkBinary = FormatBinaryDotted(netVal),
            IpHex = $"0x{ipVal:X8}",
            IpDecimal = ipVal
        };
    }

    public static List<SubnetSplitEntry> SplitIPv4Subnet(string baseCidr, int newPrefix, int maxSubnets = 256)
    {
        var baseCalc = CalculateIPv4(baseCidr);
        if (!baseCalc.IsValid || newPrefix <= baseCalc.PrefixLength || newPrefix > 32)
            return [];

        uint baseNet = ToUInt32(IPAddress.Parse(baseCalc.NetworkAddress));
        int delta = newPrefix - baseCalc.PrefixLength;
        long totalSubnets = delta >= 31 ? maxSubnets : Math.Min(1L << delta, maxSubnets);
        ulong step = 1UL << (32 - newPrefix);

        var list = new List<SubnetSplitEntry>((int)totalSubnets);
        for (long i = 0; i < totalSubnets; i++)
        {
            uint net = (uint)(baseNet + (ulong)i * step);
            uint bcast = (uint)(net + step - 1);
            uint first = newPrefix >= 31 ? net : net + 1;
            uint last = newPrefix >= 31 ? bcast : bcast - 1;
            ulong usable = newPrefix == 32 ? 1 : newPrefix == 31 ? 2 : step - 2;

            list.Add(new SubnetSplitEntry
            {
                Index = (int)i + 1,
                Cidr = $"{FromUInt32(net)}/{newPrefix}",
                Network = FromUInt32(net).ToString(),
                FirstHost = FromUInt32(first).ToString(),
                LastHost = FromUInt32(last).ToString(),
                Broadcast = FromUInt32(bcast).ToString(),
                UsableHosts = usable
            });
        }
        return list;
    }

    public static IPv6CalculationResult CalculateIPv6(string inputIp, int? explicitPrefix = null)
    {
        var raw = inputIp.Trim();
        int prefix = explicitPrefix ?? 64;

        if (raw.Contains('/'))
        {
            var parts = raw.Split('/');
            raw = parts[0].Trim();
            if (parts.Length == 2 && int.TryParse(parts[1].Trim(), out var parsedPrefix))
                prefix = parsedPrefix;
        }

        if (!IPAddress.TryParse(raw, out var ip) || ip.AddressFamily != AddressFamily.InterNetworkV6)
            return new IPv6CalculationResult { IsValid = false, Error = "Invalid IPv6 address." };

        if (prefix is < 0 or > 128)
            return new IPv6CalculationResult { IsValid = false, Error = "Prefix length must be between /0 and /128." };

        var bytes = ip.GetAddressBytes();
        BigInteger addrVal = new BigInteger(bytes, isUnsigned: true, isBigEndian: true);
        BigInteger allOnes = (BigInteger.One << 128) - 1;
        BigInteger hostBits = prefix == 128 ? BigInteger.Zero : (BigInteger.One << (128 - prefix)) - 1;
        BigInteger maskVal = allOnes ^ hostBits;

        BigInteger firstVal = addrVal & maskVal;
        BigInteger lastVal = firstVal | hostBits;

        var firstIp = BigIntToIPv6(firstVal);
        var lastIp = BigIntToIPv6(lastVal);
        int hostBitCount = 128 - prefix;
        string totalDisplay = hostBitCount <= 64
            ? (BigInteger.One << hostBitCount).ToString("N0")
            : $"2^{hostBitCount} ({(BigInteger.One << hostBitCount):E2})";

        return new IPv6CalculationResult
        {
            IsValid = true,
            CompressedAddress = ip.ToString(),
            ExpandedAddress = ExpandIPv6(bytes),
            PrefixLength = prefix,
            NetworkPrefix = $"{firstIp}/{prefix}",
            FirstAddress = firstIp.ToString(),
            LastAddress = lastIp.ToString(),
            TotalAddressesDisplay = totalDisplay,
            AddressScope = ClassifyIPv6Scope(ip, bytes),
            ReverseDnsZone = DnsLookupService.ToReverseDnsName(ip)
        };
    }

    private static string ClassifyIPv4Scope(IPAddress ip)
    {
        var b = ip.GetAddressBytes();
        if (b[0] == 10 || (b[0] == 172 && b[1] is >= 16 and <= 31) || (b[0] == 192 && b[1] == 168))
            return "Private (RFC 1918)";
        if (b[0] == 127) return "Loopback (RFC 1122)";
        if (b[0] == 169 && b[1] == 254) return "Link-Local / APIPA (RFC 3927)";
        if (b[0] == 100 && b[1] is >= 64 and <= 127) return "Shared / CGNAT (RFC 6598)";
        if (b[0] is >= 224 and <= 239) return "Multicast (RFC 5771)";
        if (b[0] == 0) return "This Network (RFC 1122)";
        if (b[0] >= 240) return "Reserved";
        return "Public / Global Unicast";
    }

    private static string ClassifyIPv6Scope(IPAddress ip, byte[] b)
    {
        if (IPAddress.IsLoopback(ip)) return "Loopback (::1)";
        if (ip.IsIPv6LinkLocal) return "Link-Local (fe80::/10)";
        if (ip.IsIPv6Multicast) return "Multicast (ff00::/8)";
        if ((b[0] & 0xFE) == 0xFC) return "Unique Local / ULA (fc00::/7)";
        if ((b[0] & 0xE0) == 0x20) return "Global Unicast (2000::/3)";
        if (b.All(x => x == 0)) return "Unspecified (::)";
        return "Special / Reserved";
    }

    private static string FormatBinaryDotted(uint value)
        => string.Join(".",
            Convert.ToString((byte)(value >> 24), 2).PadLeft(8, '0'),
            Convert.ToString((byte)(value >> 16), 2).PadLeft(8, '0'),
            Convert.ToString((byte)(value >> 8), 2).PadLeft(8, '0'),
            Convert.ToString((byte)value, 2).PadLeft(8, '0'));

    private static string ExpandIPv6(byte[] b)
    {
        var sb = new StringBuilder(39);
        for (int i = 0; i < 16; i += 2)
        {
            if (i > 0) sb.Append(':');
            sb.AppendFormat("{0:x2}{1:x2}", b[i], b[i + 1]);
        }
        return sb.ToString();
    }

    private static IPAddress BigIntToIPv6(BigInteger val)
    {
        var raw = val.ToByteArray(isUnsigned: true, isBigEndian: true);
        var buf = new byte[16];
        int copyLen = Math.Min(raw.Length, 16);
        Buffer.BlockCopy(raw, raw.Length - copyLen, buf, 16 - copyLen, copyLen);
        return new IPAddress(buf);
    }
}

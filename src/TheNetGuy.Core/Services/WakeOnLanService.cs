using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using TheNetGuy.Core.Models;

namespace TheNetGuy.Core.Services;

public sealed class WakeOnLanService
{
    public static byte[] BuildMagicPacket(string macAddress, string? secureOnPassword = null)
    {
        var hex = OuiLookupService.NormalizeHexOnly(macAddress);
        if (hex.Length != 12)
            throw new ArgumentException($"Invalid MAC address '{macAddress}'. Expected 12 hex characters.");

        var macBytes = new byte[6];
        for (int i = 0; i < 6; i++)
            macBytes[i] = Convert.ToByte(hex.Substring(i * 2, 2), 16);

        byte[]? passBytes = null;
        if (!string.IsNullOrWhiteSpace(secureOnPassword))
        {
            var passHex = OuiLookupService.NormalizeHexOnly(secureOnPassword);
            if (passHex.Length is 8 or 12)
            {
                passBytes = new byte[passHex.Length / 2];
                for (int i = 0; i < passBytes.Length; i++)
                    passBytes[i] = Convert.ToByte(passHex.Substring(i * 2, 2), 16);
            }
        }

        var packet = new byte[6 + 16 * 6 + (passBytes?.Length ?? 0)];
        // 6 bytes of 0xFF sync stream
        for (int i = 0; i < 6; i++)
            packet[i] = 0xFF;

        // 16 repetitions of target MAC address
        for (int r = 0; r < 16; r++)
            Buffer.BlockCopy(macBytes, 0, packet, 6 + r * 6, 6);

        if (passBytes is not null)
            Buffer.BlockCopy(passBytes, 0, packet, 102, passBytes.Length);

        return packet;
    }

    public async Task<int> SendMagicPacketAsync(
        string macAddress,
        string broadcastAddress = "255.255.255.255",
        int port = 9,
        string? secureOnPassword = null,
        CancellationToken ct = default)
    {
        var packet = BuildMagicPacket(macAddress, secureOnPassword);
        var targetIp = IPAddress.TryParse(broadcastAddress.Trim(), out var parsed)
            ? parsed
            : IPAddress.Broadcast;

        int sentCount = 0;
        var endpoint = new IPEndPoint(targetIp, Math.Clamp(port, 1, 65535));

        // Send via each active IPv4 interface to guarantee broadcast reaches the right NIC on multi-homed Windows PCs
        var localIps = NetworkInterface.GetAllNetworkInterfaces()
            .Where(n => n.OperationalStatus == OperationalStatus.Up &&
                        n.NetworkInterfaceType != NetworkInterfaceType.Loopback)
            .SelectMany(n => n.GetIPProperties().UnicastAddresses)
            .Where(u => u.Address.AddressFamily == AddressFamily.InterNetwork)
            .Select(u => u.Address)
            .Distinct()
            .ToList();

        if (localIps.Count == 0)
            localIps.Add(IPAddress.Any);

        foreach (var localIp in localIps)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                using var udp = new UdpClient(new IPEndPoint(localIp, 0));
                udp.EnableBroadcast = true;
                await udp.SendAsync(packet, packet.Length, endpoint);
                sentCount++;
            }
            catch { /* skip virtual/non-broadcast interfaces */ }
        }

        return sentCount;
    }

    public async Task<int> WakeDeviceAsync(WolDevice device, CancellationToken ct = default)
    {
        var count = await SendMagicPacketAsync(
            device.MacAddress,
            string.IsNullOrWhiteSpace(device.BroadcastAddress) ? "255.255.255.255" : device.BroadcastAddress,
            device.Port <= 0 ? 9 : device.Port,
            device.SecureOnPassword,
            ct);
        device.LastWokenAt = DateTime.Now;
        return count;
    }
}

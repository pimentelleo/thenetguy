using System.IO.Compression;
using System.Reflection;
using System.Text;

namespace TheNetGuy.Core.Services;

public sealed class OuiLookupService
{
    private readonly Lazy<Dictionary<string, string>> _database;

    public OuiLookupService()
    {
        _database = new Lazy<Dictionary<string, string>>(LoadDatabase, LazyThreadSafetyMode.ExecutionAndPublication);
    }

    public int EntryCount => _database.Value.Count;

    public string LookupVendor(string? macAddress)
    {
        if (string.IsNullOrWhiteSpace(macAddress))
            return string.Empty;

        var hex = NormalizeHexOnly(macAddress);
        if (hex.Length < 6)
            return string.Empty;

        var prefix = hex[..6];
        if (_database.Value.TryGetValue(prefix, out var vendor))
            return vendor;

        // Check locally administered bit (bit 1 of first octet) — randomized MACs on iOS/Android/Windows
        if (byte.TryParse(prefix[..2], System.Globalization.NumberStyles.HexNumber, null, out var firstByte))
        {
            if ((firstByte & 0x02) != 0 && (firstByte & 0x01) == 0)
                return "Private / Randomized MAC";
        }

        return "Unknown";
    }

    public static string NormalizeMac(string? macAddress)
    {
        var hex = NormalizeHexOnly(macAddress);
        if (hex.Length != 12)
            return macAddress?.Trim().ToUpperInvariant() ?? string.Empty;

        return $"{hex[0..2]}:{hex[2..4]}:{hex[4..6]}:{hex[6..8]}:{hex[8..10]}:{hex[10..12]}";
    }

    public static string NormalizeHexOnly(string? macAddress)
    {
        if (string.IsNullOrWhiteSpace(macAddress))
            return string.Empty;

        var sb = new StringBuilder(12);
        foreach (var c in macAddress)
        {
            if (Uri.IsHexDigit(c))
                sb.Append(char.ToUpperInvariant(c));
        }
        return sb.ToString();
    }

    private static Dictionary<string, string> LoadDatabase()
    {
        var dict = new Dictionary<string, string>(42000, StringComparer.OrdinalIgnoreCase);
        var assembly = Assembly.GetExecutingAssembly();
        using var stream = assembly.GetManifestResourceStream("TheNetGuy.Core.Resources.oui.txt.gz");
        if (stream is null)
            return dict;

        using var gzip = new GZipStream(stream, CompressionMode.Decompress);
        using var reader = new StreamReader(gzip, Encoding.UTF8);
        string? line;
        while ((line = reader.ReadLine()) is not null)
        {
            var tab = line.IndexOf('\t');
            if (tab == 6 && tab + 1 < line.Length)
            {
                dict[line[..6]] = line[(tab + 1)..];
            }
        }
        return dict;
    }
}

using System.Reflection;
using System.Text;
using System.Text.Json;

namespace TheNetGuy.Core.Services;

public static class ExportService
{
    private static readonly JsonSerializerOptions PrettyJson = new() { WriteIndented = true };

    public static string ToJson<T>(T data) => JsonSerializer.Serialize(data, PrettyJson);

    public static string ToCsv<T>(IEnumerable<T> items)
    {
        var list = items.ToList();
        var props = typeof(T)
            .GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(p => p.CanRead && IsScalar(p.PropertyType))
            .ToArray();

        var sb = new StringBuilder();
        sb.AppendLine(string.Join(",", props.Select(p => EscapeCsv(p.Name))));

        foreach (var item in list)
        {
            var values = props.Select(p => EscapeCsv(p.GetValue(item)?.ToString() ?? string.Empty));
            sb.AppendLine(string.Join(",", values));
        }

        return sb.ToString();
    }

    public static string ToPlainText<T>(IEnumerable<T> items, string title)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"=== {title} ({DateTime.Now:yyyy-MM-dd HH:mm:ss}) ===");
        sb.AppendLine();

        var props = typeof(T)
            .GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(p => p.CanRead && IsScalar(p.PropertyType))
            .ToArray();

        foreach (var item in items)
        {
            var parts = props
                .Select(p => (p.Name, Value: p.GetValue(item)?.ToString()))
                .Where(x => !string.IsNullOrWhiteSpace(x.Value))
                .Select(x => $"{x.Name}: {x.Value}");
            sb.AppendLine(string.Join(" | ", parts));
        }

        return sb.ToString();
    }

    public static void WriteExport<T>(string filePath, IEnumerable<T> items, string title)
    {
        var ext = Path.GetExtension(filePath).ToLowerInvariant();
        var content = ext switch
        {
            ".json" => ToJson(items.ToList()),
            ".csv" => ToCsv(items),
            _ => ToPlainText(items, title)
        };
        File.WriteAllText(filePath, content, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
    }

    private static bool IsScalar(Type t)
    {
        var u = Nullable.GetUnderlyingType(t) ?? t;
        return u.IsPrimitive || u.IsEnum || u == typeof(string) || u == typeof(decimal)
               || u == typeof(DateTime) || u == typeof(DateTimeOffset) || u == typeof(Guid);
    }

    private static string EscapeCsv(string value)
    {
        if (value.Contains(',') || value.Contains('"') || value.Contains('\n') || value.Contains('\r'))
            return $"\"{value.Replace("\"", "\"\"")}\"";
        return value;
    }
}

using System.Text.Json;
using System.Text.Json.Serialization;

namespace DesktopHardwareMonitor;

internal sealed record QuotaWindow(double UsedPercent, DateTimeOffset? ResetAt)
{
    [JsonIgnore]
    internal DateTimeOffset? ObservedAt { get; init; }
    public string Display()
    {
        if (!double.IsFinite(UsedPercent) || UsedPercent is < 0 or > 100) return "—";
        if (ResetAt is not { } reset) return $"{UsedPercent:0.#}% 已用";
        var left = reset - DateTimeOffset.Now;
        if (left <= TimeSpan.Zero) return "待更新";
        var time = left.TotalDays >= 1 ? $"{(int)left.TotalDays}天{left.Hours}小时" :
            left.TotalHours >= 1 ? $"{(int)left.TotalHours}小时{left.Minutes}分" :
            $"{Math.Max(1, (int)Math.Ceiling(left.TotalMinutes))}分";
        return $"{UsedPercent:0.#}% · {time}";
    }
}

internal sealed record AiQuotaEntry(QuotaWindow? Short, QuotaWindow? Week, DateTimeOffset? UpdatedAt = null);

internal static class AiQuotaService
{
    internal static readonly string[] Providers = ["Antigravity", "ChatGPT / Codex", "Gemini", "Claude"];
    private static readonly string DirectoryPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DesktopHardwareMonitor");
    private static readonly string ManualPath = Path.Combine(DirectoryPath, "ai-quotas.json");
    private static readonly string ClaudePath = Path.Combine(DirectoryPath, "claude-usage.json");
    private static readonly string AntigravityPath = Path.Combine(DirectoryPath, "antigravity-usage.json");

    internal static Dictionary<string, AiQuotaEntry> ReadManual(string? path = null)
    {
        try
        {
            return JsonSerializer.Deserialize<Dictionary<string, AiQuotaEntry>>(File.ReadAllText(path ?? ManualPath)) ?? [];
        }
        catch (FileNotFoundException) { return []; }
        catch (DirectoryNotFoundException) { return []; }
    }

    internal static void SaveManual(Dictionary<string, AiQuotaEntry> entries, string? path = null)
        => WriteSnapshot(path ?? ManualPath, entries);

    private static void WriteSnapshot<T>(string destination, T data)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
        string temporary = destination + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temporary, JsonSerializer.Serialize(data));
            File.Move(temporary, destination, overwrite: true);
        }
        finally
        {
            File.Delete(temporary);
        }
    }

    internal static AiQuotaEntry? ReadClaude() => ReadStatusLine(ClaudePath);

    internal static AiQuotaEntry? ReadAntigravity() => ReadStatusLine(AntigravityPath);

    internal static void CaptureStatusLine(string provider, string payload, string? outputPath = null,
        string? fiveHourBucket = null, string weeklyBucket = "gemini-weekly")
    {
        using var document = JsonDocument.Parse(payload);
        var root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object) return;
        QuotaWindow? shortWindow;
        QuotaWindow? week;
        if (provider == "claude")
        {
            if (!root.TryGetProperty("rate_limits", out var limits)) return;
            shortWindow = ReadStatusWindow(limits, "five_hour");
            week = ReadStatusWindow(limits, "seven_day");
        }
        else
        {
            if (!root.TryGetProperty("product", out var product) || product.ValueKind != JsonValueKind.String ||
                product.GetString() != "antigravity" || !root.TryGetProperty("quota", out var buckets) ||
                buckets.ValueKind != JsonValueKind.Object) return;
            week = ReadAntigravityBucket(buckets, weeklyBucket);
            shortWindow = fiveHourBucket is not null
                ? ReadAntigravityBucket(buckets, fiveHourBucket)
                : weeklyBucket.EndsWith("-weekly", StringComparison.Ordinal)
                    ? new[] { "5h", "5-hour", "5-hours", "five-hour" }
                        .Select(suffix => ReadAntigravityBucket(buckets, weeklyBucket[..^6] + suffix))
                        .FirstOrDefault(quota => quota is not null)
                    : null;
        }

        if (shortWindow is null && week is null) return;
        var rates = new Dictionary<string, object>();
        if (shortWindow is not null) rates["five_hour"] = StatusWindow(shortWindow);
        if (week is not null) rates["seven_day"] = StatusWindow(week);
        WriteSnapshot(outputPath ?? (provider == "claude" ? ClaudePath : AntigravityPath), new { rate_limits = rates });
    }

    private static object StatusWindow(QuotaWindow quota) =>
        new { used_percentage = quota.UsedPercent, resets_at = quota.ResetAt?.ToUnixTimeSeconds() };

    private static QuotaWindow? ReadAntigravityBucket(JsonElement buckets, string name)
    {
        if (!buckets.TryGetProperty(name, out var bucket) || bucket.ValueKind != JsonValueKind.Object ||
            (bucket.TryGetProperty("disabled", out var disabled) && disabled.ValueKind == JsonValueKind.True) ||
            !bucket.TryGetProperty("remaining_fraction", out var value) || value.ValueKind != JsonValueKind.Number ||
            !value.TryGetDouble(out double remaining) || !double.IsFinite(remaining) || remaining is < 0 or > 1)
            return null;
        DateTimeOffset? reset = null;
        if (bucket.TryGetProperty("reset_time", out var time) && time.ValueKind == JsonValueKind.String &&
            time.TryGetDateTimeOffset(out var parsed)) reset = parsed;
        return new(Math.Round(100 * (1 - remaining), 2), reset);
    }

    private static AiQuotaEntry? ReadStatusLine(string path)
    {
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(path));
            if (!doc.RootElement.TryGetProperty("rate_limits", out var rates)) return null;
            return new(ReadStatusWindow(rates, "five_hour"), ReadStatusWindow(rates, "seven_day"),
                File.GetLastWriteTimeUtc(path));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException)
        {
            return null;
        }
    }

    private static QuotaWindow? ReadStatusWindow(JsonElement rates, string name)
    {
        if (rates.ValueKind != JsonValueKind.Object || !rates.TryGetProperty(name, out var window) ||
            window.ValueKind != JsonValueKind.Object ||
            !window.TryGetProperty("used_percentage", out var used) || used.ValueKind != JsonValueKind.Number ||
            !used.TryGetDouble(out double percent) || !double.IsFinite(percent) || percent is < 0 or > 100)
            return null;
        DateTimeOffset? reset = null;
        if (window.TryGetProperty("resets_at", out var at) && at.ValueKind == JsonValueKind.Number &&
            at.TryGetInt64(out long unix) && unix is > 0 and <= 253402300799)
            reset = DateTimeOffset.FromUnixTimeSeconds(unix);
        return new(percent, reset);
    }
}

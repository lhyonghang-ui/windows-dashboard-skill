using System.Text.Json;

namespace DesktopHardwareMonitor;

internal sealed record QuotaWindow(double UsedPercent, DateTimeOffset? ResetAt)
{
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

    internal static Dictionary<string, AiQuotaEntry> ReadManual()
    {
        try
        {
            return JsonSerializer.Deserialize<Dictionary<string, AiQuotaEntry>>(File.ReadAllText(ManualPath)) ?? [];
        }
        catch (FileNotFoundException) { return []; }
        catch (DirectoryNotFoundException) { return []; }
    }

    internal static void SaveManual(Dictionary<string, AiQuotaEntry> entries)
    {
        Directory.CreateDirectory(DirectoryPath);
        string temporary = ManualPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temporary, JsonSerializer.Serialize(entries));
            File.Move(temporary, ManualPath, overwrite: true);
        }
        finally
        {
            File.Delete(temporary);
        }
    }

    internal static AiQuotaEntry? ReadClaude()
    {
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(ClaudePath));
            if (!doc.RootElement.TryGetProperty("rate_limits", out var rates)) return null;
            return new(ReadClaudeWindow(rates, "five_hour"), ReadClaudeWindow(rates, "seven_day"),
                File.GetLastWriteTimeUtc(ClaudePath));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException)
        {
            return null;
        }
    }

    private static QuotaWindow? ReadClaudeWindow(JsonElement rates, string name)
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

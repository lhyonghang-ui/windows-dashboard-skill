using System.Text;
using System.Text.Json;

namespace DesktopHardwareMonitor;

internal sealed record DailyTokens(string Label, long Total);
internal sealed class CodexUsageSnapshot
{
    public bool Available { get; init; }
    public string WindowLabel { get; init; } = "套餐额度";
    public double UsedPercent { get; init; }
    public string ResetText { get; init; } = "--";
    public long CurrentTotal { get; init; }
    public long TodayTotal { get; init; }
    public IReadOnlyList<DailyTokens> SevenDays { get; init; } = [];
    public QuotaWindow? FiveHour { get; init; }
    public QuotaWindow? Week { get; init; }
    public DateTimeOffset? UpdatedAt { get; init; }
}

internal sealed class CodexUsageService
{
    private readonly string _root = Environment.GetEnvironmentVariable("CODEX_HOME") is { Length: > 0 } home
        ? home : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".codex");
    private DateTime _historyDate;
    private List<DailyTokens> _history = [];

    public CodexUsageSnapshot Read()
    {
        var today = DateTime.Today; var todayFiles = DayFiles(today).ToList();
        var recent = Directory.Exists(Path.Combine(_root, "sessions")) ? Directory.EnumerateFiles(Path.Combine(_root, "sessions"), "*.jsonl", SearchOption.AllDirectories).Select(p => new FileInfo(p)).OrderByDescending(f => f.LastWriteTimeUtc).Take(12).ToList() : [];
        TokenEvent? latest = null;
        foreach (var file in recent) { var item = ReadLatest(file.FullName); if (item is not null && (latest is null || item.Timestamp > latest.Timestamp)) latest = item; }
        long todayTotal = 0; foreach (var file in todayFiles) todayTotal += ReadLatest(file)?.TotalTokens ?? 0;
        if (_historyDate != today)
        {
            _historyDate = today; _history = [];
            for (var offset = 6; offset >= 1; offset--) { var day = today.AddDays(-offset); long total = 0; foreach (var file in DayFiles(day)) total += ReadLatest(file)?.TotalTokens ?? 0; _history.Add(new DailyTokens(day.ToString("M/d"), total)); }
        }
        return new CodexUsageSnapshot
        {
            Available = latest is not null,
            WindowLabel = latest?.WindowMinutes switch { 300 => "5 小时额度", 10080 => "每周额度", > 0 => $"{latest.WindowMinutes} 分钟额度", _ => "套餐额度" },
            UsedPercent = latest?.UsedPercent ?? 0, ResetText = FormatReset(latest?.ResetsAt ?? 0), CurrentTotal = latest?.TotalTokens ?? 0, TodayTotal = todayTotal,
            SevenDays = _history.Append(new DailyTokens("今天", todayTotal)).ToList(),
            FiveHour = latest?.FiveHour,
            Week = latest?.Week,
            UpdatedAt = latest?.Timestamp
        };
    }

    private IEnumerable<string> DayFiles(DateTime day)
    {
        var path = Path.Combine(_root, "sessions", day.ToString("yyyy"), day.ToString("MM"), day.ToString("dd"));
        if (Directory.Exists(path)) foreach (var file in Directory.EnumerateFiles(path, "*.jsonl")) yield return file;
        var archive = Path.Combine(_root, "archived_sessions");
        if (Directory.Exists(archive)) foreach (var file in Directory.EnumerateFiles(archive, $"rollout-{day:yyyy-MM-dd}*.jsonl")) yield return file;
    }

    private static TokenEvent? ReadLatest(string path)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var size = (int)Math.Min(4 * 1024 * 1024, stream.Length); stream.Seek(-size, SeekOrigin.End); var buffer = new byte[size]; stream.ReadExactly(buffer);
            var lines = Encoding.UTF8.GetString(buffer).Split('\n');
            for (var i = lines.Length - 1; i >= 0; i--)
            {
                if (!lines[i].Contains("token_count", StringComparison.Ordinal)) continue;
                try
                {
                    using var doc = JsonDocument.Parse(lines[i]);
                    var root = doc.RootElement;
                    var payload = root.GetProperty("payload");
                    if (payload.GetProperty("type").GetString() != "token_count") continue;
                    var usage = payload.GetProperty("info").GetProperty("total_token_usage");
                    var token = new TokenEvent
                    {
                        Timestamp = root.GetProperty("timestamp").GetDateTimeOffset(),
                        TotalTokens = usage.GetProperty("total_tokens").GetInt64()
                    };
                    if (payload.TryGetProperty("rate_limits", out var limits) &&
                        limits.ValueKind == JsonValueKind.Object &&
                        limits.TryGetProperty("primary", out var primary) && primary.ValueKind == JsonValueKind.Object)
                    {
                        ReadQuota(primary, fallbackMinutes: 300, token);
                    }
                    if (limits.ValueKind == JsonValueKind.Object && limits.TryGetProperty("secondary", out var secondary) &&
                        secondary.ValueKind == JsonValueKind.Object)
                        ReadQuota(secondary, fallbackMinutes: 10080, token);
                    return token;
                }
                catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException or FormatException or OverflowException) { }
            }
        }
        catch { }
        return null;
    }

    private static void ReadQuota(JsonElement source, int fallbackMinutes, TokenEvent token)
    {
        if (!source.TryGetProperty("used_percent", out var used) || used.ValueKind != JsonValueKind.Number ||
            !used.TryGetDouble(out double percent) || !double.IsFinite(percent) || percent is < 0 or > 100) return;
        int minutes = source.TryGetProperty("window_minutes", out var period) && period.ValueKind == JsonValueKind.Number &&
            period.TryGetInt32(out int value) ? value : fallbackMinutes;
        long unix = source.TryGetProperty("resets_at", out var reset) && reset.ValueKind == JsonValueKind.Number &&
            reset.TryGetInt64(out long raw) && raw is > 0 and <= 253402300799 ? raw : 0;
        var quota = new QuotaWindow(percent, unix > 0 ? DateTimeOffset.FromUnixTimeSeconds(unix) : null);
        if (minutes == 300) token.FiveHour = quota;
        if (minutes == 10080) token.Week = quota;
        if (token.WindowMinutes > 0) return;
        token.WindowMinutes = minutes;
        token.UsedPercent = percent;
        token.ResetsAt = unix;
    }

    private static string FormatReset(long unix)
    {
        if (unix <= 0 || unix > 253402300799) return "--"; var left = DateTimeOffset.FromUnixTimeSeconds(unix) - DateTimeOffset.UtcNow;
        if (left.TotalSeconds <= 0) return "即将重置"; if (left.TotalDays >= 1) return $"{(int)left.TotalDays}天 {left.Hours}小时"; if (left.TotalHours >= 1) return $"{(int)left.TotalHours}小时 {left.Minutes}分"; return $"{Math.Max(1, (int)Math.Ceiling(left.TotalMinutes))}分钟";
    }
    private sealed class TokenEvent { public DateTimeOffset Timestamp { get; init; } public long TotalTokens { get; init; } public double UsedPercent { get; set; } public int WindowMinutes { get; set; } public long ResetsAt { get; set; } public QuotaWindow? FiveHour { get; set; } public QuotaWindow? Week { get; set; } }
}

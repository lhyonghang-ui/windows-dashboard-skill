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
    private readonly string _root;
    private DateTime _historyDate;
    private List<DailyTokens> _history = [];

    internal CodexUsageService(string? root = null)
    {
        _root = root ?? Environment.GetEnvironmentVariable("CODEX_HOME")
            ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".codex");
    }

    public CodexUsageSnapshot Read()
    {
        var today = DateTime.Today; var todayFiles = DayFiles(today).ToList();
        string sessions = Path.Combine(_root, "sessions");
        IEnumerable<string> active = Directory.Exists(sessions)
            ? Directory.EnumerateFiles(sessions, "*.jsonl", SearchOption.AllDirectories) : [];
        var recent = active.Concat(Enumerable.Range(0, 7).SelectMany(offset => DayFiles(today.AddDays(-offset))))
            .Distinct(StringComparer.OrdinalIgnoreCase).Select(p => new FileInfo(p))
            .OrderByDescending(f => f.LastWriteTimeUtc).Take(12).ToList();
        TokenEvent? latest = null;
        QuotaWindow? fiveHour = null;
        QuotaWindow? week = null;
        foreach (var file in recent)
        {
            var item = ReadLatest(file.FullName, readQuotas: true);
            if (item is null) continue;
            if (item.HasUsage && (latest is null || item.Timestamp > latest.Timestamp)) latest = item;
            fiveHour = NewestQuota(fiveHour, item.FiveHour);
            week = NewestQuota(week, item.Week);
        }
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
            FiveHour = fiveHour,
            Week = week,
            UpdatedAt = NewestQuota(fiveHour, week)?.ObservedAt
        };
    }

    private IEnumerable<string> DayFiles(DateTime day)
    {
        var path = Path.Combine(_root, "sessions", day.ToString("yyyy"), day.ToString("MM"), day.ToString("dd"));
        if (Directory.Exists(path)) foreach (var file in Directory.EnumerateFiles(path, "*.jsonl")) yield return file;
        var archive = Path.Combine(_root, "archived_sessions");
        if (Directory.Exists(archive)) foreach (var file in Directory.EnumerateFiles(archive, $"rollout-{day:yyyy-MM-dd}*.jsonl")) yield return file;
    }

    private static QuotaWindow? NewestQuota(QuotaWindow? first, QuotaWindow? second) =>
        first is null || second?.ObservedAt > first.ObservedAt ? second : first;

    private static TokenEvent? ReadLatest(string path, bool readQuotas = false)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var size = (int)Math.Min(4 * 1024 * 1024, stream.Length); stream.Seek(-size, SeekOrigin.End); var buffer = new byte[size]; stream.ReadExactly(buffer);
            var lines = Encoding.UTF8.GetString(buffer).Split('\n');
            TokenEvent? latestUsage = null;
            TokenEvent? latestQuota = null;
            QuotaWindow? fiveHour = null;
            QuotaWindow? week = null;
            for (var i = lines.Length - 1; i >= 0; i--)
            {
                if (!lines[i].Contains("token_count", StringComparison.Ordinal)) continue;
                try
                {
                    using var doc = JsonDocument.Parse(lines[i]);
                    var root = doc.RootElement;
                    var payload = root.GetProperty("payload");
                    if (payload.GetProperty("type").GetString() != "token_count") continue;
                    var time = root.GetProperty("timestamp").GetDateTimeOffset();
                    long? total = null;
                    if (payload.TryGetProperty("info", out var info) && info.ValueKind == JsonValueKind.Object &&
                        info.TryGetProperty("total_token_usage", out var usage) && usage.ValueKind == JsonValueKind.Object &&
                        usage.TryGetProperty("total_tokens", out var tokens) && tokens.ValueKind == JsonValueKind.Number &&
                        tokens.TryGetInt64(out long count)) total = count;
                    var token = new TokenEvent
                    {
                        Timestamp = time,
                        TotalTokens = total.GetValueOrDefault(),
                        HasUsage = total.HasValue
                    };
                    if (total.HasValue) latestUsage ??= token;
                    if (!readQuotas)
                    {
                        if (latestUsage is not null) return latestUsage;
                        continue;
                    }
                    if (payload.TryGetProperty("rate_limits", out var limits) &&
                        limits.ValueKind == JsonValueKind.Object &&
                        limits.TryGetProperty("primary", out var primary) && primary.ValueKind == JsonValueKind.Object)
                    {
                        ReadQuota(primary, fallbackMinutes: 300, token);
                    }
                    if (limits.ValueKind == JsonValueKind.Object && limits.TryGetProperty("secondary", out var secondary) &&
                        secondary.ValueKind == JsonValueKind.Object)
                        ReadQuota(secondary, fallbackMinutes: 10080, token);
                    if (token.FiveHour is not null || token.Week is not null) latestQuota ??= token;
                    fiveHour = NewestQuota(fiveHour, token.FiveHour);
                    week = NewestQuota(week, token.Week);
                    if (latestUsage is not null && fiveHour is not null && week is not null) break;
                }
                catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException or FormatException or OverflowException) { }
            }
            var latest = latestUsage ?? latestQuota;
            if (latest is not null)
            {
                latest.FiveHour = fiveHour;
                latest.Week = week;
            }
            return latest;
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
        var quota = new QuotaWindow(percent, unix > 0 ? DateTimeOffset.FromUnixTimeSeconds(unix) : null)
            { ObservedAt = token.Timestamp };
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
    private sealed class TokenEvent { public DateTimeOffset Timestamp { get; init; } public long TotalTokens { get; init; } public bool HasUsage { get; init; } public double UsedPercent { get; set; } public int WindowMinutes { get; set; } public long ResetsAt { get; set; } public QuotaWindow? FiveHour { get; set; } public QuotaWindow? Week { get; set; } }
}

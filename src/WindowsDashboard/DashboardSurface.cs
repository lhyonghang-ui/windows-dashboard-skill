using System.Drawing.Drawing2D;
using System.Drawing.Text;

namespace DesktopHardwareMonitor;

internal sealed record DashboardQuota(string Name, QuotaWindow? Short, QuotaWindow? Week, string Source);

internal sealed class DashboardSurface : Control
{
    internal const int DesignWidth = 1280;
    internal const int BaseHeight = 806;
    internal static readonly Color Background = Color.FromArgb(216, 229, 247);
    private static readonly Color Ink = Color.FromArgb(26, 42, 65);
    private static readonly Color Muted = Color.FromArgb(78, 98, 125);
    private static readonly Color Paper = Color.FromArgb(247, 250, 255);
    private static readonly Color Track = Color.FromArgb(221, 231, 244);
    private static readonly Color Blue = Color.FromArgb(55, 101, 175);
    private static readonly Color Orange = Color.FromArgb(222, 106, 58);
    private static readonly Color HeroWhite = Color.FromArgb(245, 250, 255);
    private static readonly Color HeroMuted = Color.FromArgb(195, 216, 243);
    private static readonly Color Lime = Color.FromArgb(226, 248, 130);
    private static readonly Color[] ProviderColors =
    [
        Color.FromArgb(54, 103, 191), Color.FromArgb(24, 126, 104),
        Color.FromArgb(103, 79, 186), Color.FromArgb(196, 92, 51)
    ];

    private readonly Dictionary<(int Size, bool Bold, bool Numeric), Font> fonts = [];
    private readonly Queue<float?> cpuHistory = new();
    private SensorSnapshot hardware = new();

    internal ActivitySnapshot? Activity { get; set; }
    internal CodexUsageSnapshot Codex { get; set; } = new();
    internal IReadOnlyList<DashboardQuota> Quotas { get; set; } = [];
    internal DateTime Clock { get; set; } = DateTime.Now;
    internal string Status { get; set; } = "正在读取";
    internal int DesignHeight => BaseHeight + Math.Max(0, (Activity?.Drives.Count ?? 0) - 3) * 25;

    internal DashboardSurface()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
            ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        AccessibleName = "综合数据监控仪表盘";
    }

    internal void SetHardware(SensorSnapshot snapshot)
    {
        hardware = snapshot;
        cpuHistory.Enqueue(snapshot.CpuLoad);
        if (cpuHistory.Count > 50) cpuHistory.Dequeue();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        Render(e.Graphics, ClientSize);
    }

    internal void Render(Graphics graphics, Size size)
    {
        if (size.Width <= 0 || size.Height <= 0) return;
        var state = graphics.Save();
        graphics.ScaleTransform(size.Width / (float)DesignWidth, size.Height / (float)DesignHeight);
        graphics.SmoothingMode = SmoothingMode.AntiAlias;
        graphics.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
        var frame = new RectangleF(0, 0, DesignWidth, DesignHeight);
        using (var background = new LinearGradientBrush(frame, Color.FromArgb(234, 241, 251),
            Color.FromArgb(174, 198, 231), 115f))
            graphics.FillRectangle(background, frame);
        DrawHeader(graphics);
        DrawHero(graphics);
        DrawHardware(graphics);
        DrawQuotas(graphics);
        DrawHistory(graphics);
        DrawCapacity(graphics);
        graphics.Restore(state);
    }

    private void DrawHeader(Graphics graphics)
    {
        Fill(graphics, new(24, 29, 43, 43), 14, Color.FromArgb(43, 75, 124));
        using var pulse = new Pen(HeroWhite, 1.8f) { LineJoin = LineJoin.Round, StartCap = LineCap.Round, EndCap = LineCap.Round };
        graphics.DrawLines(pulse, [new PointF(33, 51), new(39, 51), new(42, 43), new(46, 58), new(51, 47), new(54, 51), new(58, 51)]);
        Write(graphics, "综合数据监控", new(81, 29, 300, 42), 27, Ink, bold: true);
        var dotColor = Status == "实时更新" ? Color.FromArgb(36, 145, 114) : Orange;
        Fill(graphics, new(997, 47, 8, 8), 4, dotColor);
        Write(graphics, Status, new(1011, 39, 122, 24), 13, Muted);
        Write(graphics, Clock.ToString("HH:mm:ss"), new(850, 35, 132, 30), 21, Ink, align: StringAlignment.Far, numeric: true);
    }

    private void DrawHero(Graphics graphics)
    {
        RectangleF box = new(24, 89, 422, 340);
        using var mask = Round(box, 31);
        using var blue = new LinearGradientBrush(box, Color.FromArgb(62, 101, 154), Color.FromArgb(16, 34, 66), 62f);
        blue.InterpolationColors = new ColorBlend
        {
            Colors = [Color.FromArgb(105, 145, 199), Color.FromArgb(55, 89, 141), Color.FromArgb(20, 41, 76)],
            Positions = [0f, .45f, 1f]
        };
        graphics.FillPath(blue, mask);
        var state = graphics.Save();
        graphics.SetClip(mask, CombineMode.Intersect);
        using (var folds = new Pen(Color.FromArgb(31, 190, 220, 255), 1f))
        {
            for (int index = 0; index < 13; index++)
            {
                float offset = index * 11;
                graphics.DrawBezier(folds, 19, 333 + offset, 117, 292 + offset, 273, 105 + offset, 464, 111 + offset);
            }
        }
        graphics.Restore(state);

        Write(graphics, "处理器", new(49, 111, 190, 36), 23, HeroWhite, bold: true);
        Fill(graphics, new(358, 114, 59, 29), 14, Color.FromArgb(53, 226, 242, 255));
        Write(graphics, "CPU", new(358, 114, 59, 29), 13, HeroWhite, bold: true, align: StringAlignment.Center, numeric: true);

        const float cx = 235, cy = 253;
        var ring = new RectangleF(cx - 85, cy - 85, 170, 170);
        using var tick = new Pen(Color.FromArgb(130, HeroMuted), 1.15f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
        for (int index = 0; index <= 30; index++)
        {
            double angle = (140 + 260d * index / 30) * Math.PI / 180;
            float near = index % 5 == 0 ? 97 : 100;
            graphics.DrawLine(tick, cx + near * (float)Math.Cos(angle), cy + near * (float)Math.Sin(angle),
                cx + 105 * (float)Math.Cos(angle), cy + 105 * (float)Math.Sin(angle));
        }
        using var rail = new Pen(Color.FromArgb(70, HeroMuted), 7f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
        graphics.DrawArc(rail, ring, 140, 260);
        if (hardware.CpuLoad is > 0 and { } load)
        {
            using var fill = new Pen(Lime, 7f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
            float sweep = 260 * Math.Clamp(load, 0, 100) / 100;
            graphics.DrawArc(fill, ring, 140, sweep);
        }
        Write(graphics, Pct(hardware.CpuLoad), new(151, 210, 168, 77), 63, HeroWhite, align: StringAlignment.Center, numeric: true);
        Write(graphics, "实时占用", new(151, 285, 168, 25), 13, HeroMuted, align: StringAlignment.Center);
        Write(graphics, "0", new(128, 315, 30, 18), 11, HeroMuted, numeric: true);
        Write(graphics, "100", new(308, 315, 36, 18), 11, HeroMuted, align: StringAlignment.Far, numeric: true);
        Fill(graphics, new(41, 356, 388, 54), 16, Color.FromArgb(110, 15, 35, 67));
        HeroMetric(graphics, "温度", Temp(hardware.CpuTemp), 56, 95);
        HeroMetric(graphics, "功耗", hardware.CpuPower is float power ? $"{power:0} W" : "—", 166, 90);
        Write(graphics, "最近 1 分钟", new(275, 361, 130, 19), 11, HeroMuted);
        DrawCpuTrend(graphics, new(275, 382, 126, 16));
    }

    private void HeroMetric(Graphics graphics, string label, string value, int x, int width)
    {
        Write(graphics, label, new(x, 360, width, 19), 11, HeroMuted);
        Write(graphics, value, new(x, 378, width, 26), 21, HeroWhite, numeric: true);
    }

    private void DrawCpuTrend(Graphics graphics, RectangleF box)
    {
        if (cpuHistory.Count < 2)
        {
            using var line = new Pen(Color.FromArgb(105, HeroMuted), 1f);
            graphics.DrawLine(line, box.Left, box.Bottom, box.Right, box.Bottom);
            return;
        }
        using var trace = new Pen(Lime, 1.3f) { LineJoin = LineJoin.Round };
        PointF? previous = null;
        int index = 0;
        foreach (var value in cpuHistory)
        {
            float x = box.Right - (cpuHistory.Count - 1 - index++) * box.Width / 49;
            PointF? point = value is float load ? new(x, box.Bottom - box.Height * Math.Clamp(load, 0, 100) / 100) : null;
            if (point is { } end && previous is { } start) graphics.DrawLine(trace, start, end);
            previous = point;
        }
    }

    private void DrawHardware(Graphics graphics)
    {
        DrawPanel(graphics, new(461, 89, 389, 161));
        DrawPanel(graphics, new(863, 89, 393, 161));
        DrawPanel(graphics, new(461, 263, 389, 166));
        DrawPanel(graphics, new(863, 263, 393, 166));

        Write(graphics, "显卡 GPU", new(481, 103, 220, 26), 17, Ink, bold: true);
        Write(graphics, Pct(hardware.GpuLoad), new(481, 130, 147, 64), 47, Ink, numeric: true);
        Write(graphics, "核心占用", new(484, 198, 116, 20), 12, Muted);
        TinyRing(graphics, 773, 165, hardware.GpuLoad, Orange);
        CompactMetric(graphics, "温度", Temp(hardware.GpuTemp), 624, 133, 114);
        CompactMetric(graphics, "显存", Pct(hardware.GpuMemory), 624, 163, 114);
        CompactMetric(graphics, "风扇", Rpm(hardware.GpuFan), 624, 193, 114);

        Write(graphics, "内存与散热", new(883, 103, 220, 26), 17, Ink, bold: true);
        Write(graphics, Pct(hardware.MemoryLoad), new(883, 131, 147, 62), 47, Ink, numeric: true);
        string capacity = hardware.MemoryUsed is float used && hardware.MemoryTotal is float total
            ? $"{used:0.0} / {total:0.#} GB" : "—";
        Write(graphics, capacity, new(1033, 147, 200, 31), 23, Ink, align: StringAlignment.Far, numeric: true);
        Bar(graphics, new(885, 194, 347, 6), hardware.MemoryLoad, Blue);
        var fans = hardware.Fans;
        Write(graphics, $"风扇 1  {(fans.Count > 0 ? Rpm(fans[0].Rpm) : "—")}", new(884, 210, 172, 24), 12, Muted);
        Write(graphics, $"风扇 2  {(fans.Count > 1 ? Rpm(fans[1].Rpm) : "—")}", new(1057, 210, 175, 24), 12, Muted, align: StringAlignment.Far);

        Write(graphics, "存储活动", new(481, 277, 260, 26), 17, Ink, bold: true);
        double? usage = Activity is { DiskTotalBytes: > 0 } disks ? 100d * disks.DiskUsedBytes / disks.DiskTotalBytes : null;
        Write(graphics, Pct(usage), new(481, 311, 140, 54), 42, Ink, numeric: true);
        Write(graphics, "总容量已用", new(484, 368, 120, 18), 12, Muted);
        Bar(graphics, new(484, 398, 129, 5), usage, Blue);
        CompactMetric(graphics, "活动率", Pct(hardware.DiskLoad), 635, 312, 192);
        CompactMetric(graphics, "读取", Rate(hardware.DiskRead), 635, 342, 192);
        CompactMetric(graphics, "写入", Rate(hardware.DiskWrite), 635, 372, 192);

        Write(graphics, "网络活动", new(883, 277, 145, 26), 17, Ink, bold: true);
        Write(graphics, Activity?.NetworkName ?? "—", new(1030, 280, 202, 22), 12, Muted, align: StringAlignment.Far);
        Rule(graphics, 1059, 324, 1059, 405);
        Write(graphics, "↓ 下载", new(885, 320, 153, 25), 13, Blue, bold: true);
        Write(graphics, "↑ 上传", new(1079, 320, 153, 25), 13, Orange, bold: true);
        Write(graphics, Rate(Activity?.DownloadBytesPerSecond), new(883, 351, 163, 48), 30, Ink, numeric: true);
        Write(graphics, Rate(Activity?.UploadBytesPerSecond), new(1077, 351, 156, 48), 30, Ink, numeric: true);
    }

    private void TinyRing(Graphics graphics, int x, int y, float? load, Color color)
    {
        var box = new RectangleF(x - 29, y - 29, 58, 58);
        using var line = new Pen(Track, 4f);
        graphics.DrawArc(line, box, 140, 260);
        if (load is > 0 and { } percent)
        {
            using var fill = new Pen(color, 4f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
            graphics.DrawArc(fill, box, 140, 260 * Math.Clamp(percent, 0, 100) / 100);
        }
    }

    private void CompactMetric(Graphics graphics, string label, string value, int x, int y, int w)
    {
        Write(graphics, label, new(x, y, Math.Min(71, w), 23), 12, Muted);
        Write(graphics, value, new(x + 37, y, w - 37, 23), 15, Ink, align: StringAlignment.Far, numeric: true);
    }

    private void DrawQuotas(Graphics graphics)
    {
        Write(graphics, "AI 用量", new(25, 440, 170, 33), 23, Ink, bold: true);
        Write(graphics, "已用比例 · 距离重置", new(140, 444, 240, 28), 12, Muted);
        for (int index = 0; index < AiQuotaService.Providers.Length; index++)
        {
            int x = 24 + 310 * index;
            var name = AiQuotaService.Providers[index];
            var entry = Quotas.FirstOrDefault(item => item.Name == name);
            var accent = ProviderColors[index];
            int width = index == 3 ? 302 : 298;
            DrawPanel(graphics, new(x, 481, width, 128));
            Fill(graphics, new(x + 16, 498, 8, 8), 4, accent);
            Write(graphics, name, new(x + 31, 489, width - 49, 27), 17, Ink, bold: true, numeric: true);
            Rule(graphics, x + width / 2, 523, x + width / 2, 576);
            DrawQuotaWindow(graphics, name == "Gemini" ? "当前周期" : "5 小时", entry?.Short, x + 16, 525, 118, accent);
            DrawQuotaWindow(graphics, "周用量", entry?.Week, x + width / 2 + 13, 525, 119, accent);
            Write(graphics, entry?.Source ?? "暂无数据", new(x + 16, 579, width - 32, 21), 11, Muted);
        }
    }

    private void DrawQuotaWindow(Graphics graphics, string name, QuotaWindow? quota, int x, int y, int w, Color accent)
    {
        string display = quota?.Display() ?? "—";
        bool active = quota is not null && display.Contains('%');
        Write(graphics, name, new(x, y, w, 15), 11, Muted);
        Write(graphics, active ? $"{quota!.UsedPercent:0.#}%" : display, new(x, y + 13, 68, 28),
            active ? 22 : 17, Ink, numeric: active);
        Bar(graphics, new(x, y + 43, w, 3), active ? quota!.UsedPercent : null, accent);
        int separator = display.IndexOf(" · ", StringComparison.Ordinal);
        if (separator < 0) return;
        string time = display[(separator + 3)..];
        Write(graphics, time, new(x + 65, y + 20, w - 65, 17), 10, Muted, align: StringAlignment.Far);
    }

    private void DrawHistory(Graphics graphics)
    {
        int h = DesignHeight - 643;
        DrawPanel(graphics, new(24, 625, 624, h));
        Write(graphics, "Codex · 近 7 天 Token", new(43, 638, 273, 25), 16, Ink, bold: true);
        Write(graphics, $"当前任务  {(Codex.Available ? Tokens(Codex.CurrentTotal) : "—")}", new(322, 640, 137, 22), 12, Muted);
        Write(graphics, $"今日  {(Codex.SevenDays.Count > 0 ? Tokens(Codex.TodayTotal) : "—")}", new(468, 640, 154, 22), 12, Muted, align: StringAlignment.Far);
        if (Codex.SevenDays.Count == 0)
        {
            Write(graphics, "暂无用量记录", new(48, 682, 560, 50), 14, Muted, align: StringAlignment.Center);
            return;
        }
        const int bottom = 747;
        for (int index = 0; index < 3; index++) Rule(graphics, 47, bottom - 25 * index, 624, bottom - 25 * index);
        long max = Math.Max(1, Codex.SevenDays.Max(item => item.Total));
        int start = Math.Max(0, Codex.SevenDays.Count - 7);
        for (int index = start; index < Codex.SevenDays.Count; index++)
        {
            var data = Codex.SevenDays[index];
            float x = 54 + (index - start) * 82;
            float barHeight = data.Total <= 0 ? 2f : Math.Max(3, 51f * data.Total / max);
            bool last = index == Codex.SevenDays.Count - 1;
            Fill(graphics, new(x + 19, bottom - barHeight, 30, barHeight), Math.Min(4, barHeight / 2), last ? Orange : Color.FromArgb(103, 147, 208));
            Write(graphics, data.Label, new(x, bottom + 6, 68, 20), 11, Muted, align: StringAlignment.Center);
            if (data.Total > 0)
                Write(graphics, Tokens(data.Total), new(x, bottom - barHeight - 17, 68, 16), 10, Muted, align: StringAlignment.Center, numeric: true);
        }
    }

    private void DrawCapacity(Graphics graphics)
    {
        int h = DesignHeight - 643;
        DrawPanel(graphics, new(662, 625, 594, h));
        Write(graphics, "磁盘容量", new(683, 638, 250, 25), 16, Ink, bold: true);
        Write(graphics, "已用 / 总容量", new(1082, 640, 148, 22), 12, Muted, align: StringAlignment.Far);
        var disks = Activity?.Drives ?? [];
        if (disks.Count == 0)
        {
            Write(graphics, "暂无磁盘数据", new(684, 684, 545, 41), 14, Muted, align: StringAlignment.Center);
            return;
        }
        for (int index = 0; index < disks.Count; index++)
        {
            var disk = disks[index];
            int y = 674 + 25 * index;
            string type = disk.Kind switch { DriveKind.Ssd => "SSD", DriveKind.Hdd => "HDD", _ => "—" };
            Write(graphics, disk.Name, new(686, y, 45, 22), 15, Ink, bold: true, numeric: true);
            Write(graphics, type, new(738, y + 1, 57, 21), 11, Muted, numeric: true);
            Bar(graphics, new(805, y + 9, 212, 5), disk.TotalBytes > 0 ? 100d * disk.UsedBytes / disk.TotalBytes : null, Blue);
            Write(graphics, $"{SizeText(disk.UsedBytes)} / {SizeText(disk.TotalBytes)}",
                new(1034, y, 192, 22), 13, Ink, align: StringAlignment.Far, numeric: true);
        }
    }

    private void DrawPanel(Graphics graphics, RectangleF box)
    {
        var shadow = box;
        shadow.Offset(0, 4);
        Fill(graphics, shadow, 24, Color.FromArgb(25, 58, 92, 139));
        Fill(graphics, box, 24, Paper);
    }

    private static void Bar(Graphics graphics, RectangleF box, double? used, Color color)
    {
        Fill(graphics, box, box.Height / 2, Track);
        if (used is > 0 and { } percent)
        {
            float width = Math.Max(1, box.Width * (float)Math.Clamp(percent, 0, 100) / 100);
            Fill(graphics, new(box.X, box.Y, width, box.Height), Math.Min(width, box.Height) / 2, color);
        }
    }

    private static void Rule(Graphics graphics, float x1, float y1, float x2, float y2)
    {
        using var pen = new Pen(Track);
        graphics.DrawLine(pen, x1, y1, x2, y2);
    }

    private static void Fill(Graphics graphics, RectangleF bounds, float radius, Color color)
    {
        if (bounds.Width <= 0 || bounds.Height <= 0) return;
        using var shape = Round(bounds, radius);
        using var brush = new SolidBrush(color);
        graphics.FillPath(brush, shape);
    }

    internal static GraphicsPath Round(RectangleF box, float radius)
    {
        var path = new GraphicsPath();
        float d = Math.Min(radius * 2, Math.Min(box.Width, box.Height));
        path.AddArc(box.Left, box.Top, d, d, 180, 90);
        path.AddArc(box.Right - d, box.Top, d, d, 270, 90);
        path.AddArc(box.Right - d, box.Bottom - d, d, d, 0, 90);
        path.AddArc(box.Left, box.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    private void Write(Graphics graphics, string text, RectangleF box, int size, Color color,
        bool bold = false, StringAlignment align = StringAlignment.Near, bool numeric = false)
    {
        var key = (size, bold, numeric);
        if (!fonts.TryGetValue(key, out var font))
        {
            string family = numeric ? (size >= 39 ? "Segoe UI Light" : "Segoe UI") : "Microsoft YaHei UI";
            font = new Font(family, size, bold ? FontStyle.Bold : FontStyle.Regular, GraphicsUnit.Pixel);
            fonts.Add(key, font);
        }
        using var brush = new SolidBrush(color);
        using var format = new StringFormat
        {
            Alignment = align, LineAlignment = StringAlignment.Center,
            Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap
        };
        graphics.DrawString(text, font, brush, box, format);
    }

    private static string Pct(double? value) => value is { } number ? $"{number:0}%" : "—";
    private static string Temp(float? value) => value is { } number ? $"{number:0} °C" : "—";
    private static string Rpm(float? value) => value is { } number ? $"{number:0} RPM" : "—";
    private static string Rate(double? value) => value switch
    {
        >= 1073741824 => $"{value / 1073741824:0.0} GB/s",
        >= 1048576 => $"{value / 1048576:0.0} MB/s",
        >= 1024 => $"{value / 1024:0.0} KB/s",
        >= 0 => $"{value:0} B/s",
        _ => "—"
    };
    private static string Tokens(long n) => n >= 1_000_000 ? $"{n / 1_000_000d:0.##}M" : n >= 1000 ? $"{n / 1000d:0.#}K" : n.ToString("N0");
    private static string SizeText(long value) => value >= 1099511627776 ? $"{value / 1099511627776d:0.00} TB" : $"{value / 1073741824d:0} GB";

    protected override void Dispose(bool disposing)
    {
        if (disposing)
            foreach (var font in fonts.Values) font.Dispose();
        base.Dispose(disposing);
    }
}

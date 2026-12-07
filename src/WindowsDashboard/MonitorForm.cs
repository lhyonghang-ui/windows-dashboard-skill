using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Text.Json;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace DesktopHardwareMonitor;

internal sealed record DashboardQuota(string Name, QuotaWindow? Short, QuotaWindow? Week, string Source);

/// <summary>
/// The window: where it sits, docking and folding to an edge, the hotkey and the data. What it
/// shows is a web page (web/ in the repository, built into wwwroot) drawn by WebView2.
/// </summary>
internal sealed class MonitorForm : Form
{
    private const int HotkeyId = 0x4242, WsExTransparent = 0x20, GwlExStyle = -20;
    private const int DesignWidth = 1280, BaseHeight = 806;
    private const string PageHost = "dashboard.local";
    private static readonly Color PageBackground = Color.FromArgb(236, 236, 240);
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private readonly SensorService sensors = new();
    private readonly SystemActivityService activity = new();
    private readonly CodexUsageService codex = new();
    private readonly System.Windows.Forms.Timer timer = new() { Interval = 1200 };
    private readonly System.Windows.Forms.Timer dockTimer = new() { Interval = 60 };
    private readonly System.Windows.Forms.Timer revealTimer = new() { Interval = 8000 };
    private readonly WebView2 page = new() { Dock = DockStyle.Fill, DefaultBackgroundColor = PageBackground };
    private readonly Panel dockTab = new()
    {
        Dock = DockStyle.Fill, Visible = false, Cursor = Cursors.Hand,
        AccessibleName = "悬停展开监控面板", BackColor = Color.FromArgb(10, 132, 255)
    };
    private readonly Queue<float?> cpuHistory = new();
    private ToolStripMenuItem topMenu = null!, clickThroughMenu = null!, startupMenu = null!;
    private double layoutScale = 1;
    private Point moveStart;
    private bool dragging, clickThrough, hotkeyRegistered, refreshing, pageReady;
    private bool dragMoved, collapsed, pageBusy, revealed, autoStart;
    private ScreenEdge? dockEdge = ScreenEdge.Right;
    private Rectangle expandedBounds;
    private Rectangle dockArea;
    private string? dockScreenName;
    private long? pointerLeftAt;
    private int tick, driveCount = -1;
    private SensorSnapshot hardware = new();
    private ActivitySnapshot? system;
    private CodexUsageSnapshot codexUsage = new();
    private string status = "正在读取";
    private IReadOnlyList<DashboardQuota> quotas = [];
    private AiQuotaEntry? codexQuota;
    private AiQuotaEntry? claudeQuota;
    private AiQuotaEntry? antigravityQuota;
    private Dictionary<string, AiQuotaEntry> manualQuotas = [];
    private int manualQuotaRevision;

    private int DesignHeight => BaseHeight + Math.Max(0, (system?.Drives.Count ?? 0) - 3) * 25;

    public MonitorForm()
    {
        Text = "综合数据监控";
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        AutoScaleMode = AutoScaleMode.None;
        BackColor = PageBackground;
        TopMost = true;
        Controls.Add(page);
        Controls.Add(dockTab);
        BuildMenu();
        dockTab.ContextMenuStrip = ContextMenuStrip;
        dockTab.Paint += (_, e) =>
        {
            var box = dockTab.ClientRectangle;
            using var line = new Pen(Color.White, Math.Max(1f, DeviceDpi / 96f))
            {
                StartCap = LineCap.Round, EndCap = LineCap.Round
            };
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            if (dockEdge is ScreenEdge.Left or ScreenEdge.Right)
                e.Graphics.DrawLine(line, box.Width / 2f, box.Height * .30f, box.Width / 2f, box.Height * .70f);
            else
                e.Graphics.DrawLine(line, box.Width * .30f, box.Height / 2f, box.Width * .70f, box.Height / 2f);
        };
        DockRight(Screen.PrimaryScreen ?? Screen.FromPoint(Cursor.Position));
        DpiChanged += (_, _) => BeginInvoke(() => RefreshLayout());
        timer.Tick += async (_, _) => await RefreshAll();
        dockTimer.Tick += (_, _) =>
        {
            var pointer = Cursor.Position;
            bool tabHovered = false;
            if (collapsed && Bounds.Contains(pointer))
            {
                var hoveredWindow = WindowFromPoint(pointer);
                tabHovered = hoveredWindow == Handle || IsChild(Handle, hoveredWindow);
            }
            UpdateDock(pointer, Environment.TickCount64, tabHovered);
        };
        Shown += async (_, _) =>
        {
            hotkeyRegistered = RegisterHotKey(Handle, HotkeyId, 3, (uint)Keys.M);
            clickThroughMenu.Enabled = hotkeyRegistered;
            autoStart = StartupTask.IsEnabled();
            startupMenu.Checked = autoStart;
            // Should the page never say it has painted, show the window anyway.
            revealTimer.Tick += (_, _) => Reveal();
            revealTimer.Start();
            timer.Start();
            await StartPage();
            await RefreshAll(true);
        };
        FormClosed += (_, _) =>
        {
            timer.Dispose();
            dockTimer.Dispose();
            revealTimer.Dispose();
            UnregisterHotKey(Handle, HotkeyId);
            if (!refreshing) sensors.Dispose();
        };
    }

    /* ---------------- showing the window ---------------- */

    // The window is on screen from the start but cloaked (DWM draws nothing) until the page has
    // painted its first readings, so it never flashes an empty grey box.
    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        if (!revealed) SetCloaked(true);
    }

    private void Reveal()
    {
        if (revealed || IsDisposed) return;
        revealed = true;
        revealTimer.Stop();
        SetCloaked(false);
        pointerLeftAt = null;
        dockTimer.Start(); // folding to the edge starts only once the window can be seen
    }

    private void SetCloaked(bool cloaked)
    {
        int value = cloaked ? 1 : 0;
        DwmSetWindowAttribute(Handle, DwmwaCloak, ref value, sizeof(int)); // fails harmlessly where DWM can't
    }

    /// <summary>Starts this program again with administrator rights (Windows asks first), then quits this copy.</summary>
    private void RestartElevated()
    {
        if (hotkeyRegistered) UnregisterHotKey(Handle, HotkeyId);
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(Environment.ProcessPath!)
            {
                UseShellExecute = true, Verb = "runas"
            });
        }
        catch (System.ComponentModel.Win32Exception)
        {
            // Declined at the prompt: keep running as before.
            if (hotkeyRegistered) hotkeyRegistered = RegisterHotKey(Handle, HotkeyId, 3, (uint)Keys.M);
            return;
        }
        Close();
    }

    /* ---------------- the page ---------------- */

    private async Task StartPage()
    {
        string root = Path.Combine(AppContext.BaseDirectory, "wwwroot");
        if (!File.Exists(Path.Combine(root, "index.html")))
        {
            MessageBox.Show(this, "找不到界面文件 wwwroot\\index.html。\n请先在 web 目录运行 npm install 和 npm run build，再重新生成程序。",
                "综合数据监控", MessageBoxButtons.OK, MessageBoxIcon.Error);
            Close();
            return;
        }
        try
        {
            string data = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "DesktopHardwareMonitor", "WebView2");
            var environment = await CoreWebView2Environment.CreateAsync(null, data);
            await page.EnsureCoreWebView2Async(environment);
        }
        catch (Exception ex) when (ex is WebView2RuntimeNotFoundException or COMException or IOException or UnauthorizedAccessException)
        {
            MessageBox.Show(this, "这台电脑缺少 Microsoft Edge WebView2 运行时，界面无法显示。\n请从微软官网安装 “WebView2 Runtime” 后重试。\n\n" + ex.Message,
                "综合数据监控", MessageBoxButtons.OK, MessageBoxIcon.Error);
            Close();
            return;
        }
        var web = page.CoreWebView2;
        web.Settings.AreDefaultContextMenusEnabled = false;
        web.Settings.AreBrowserAcceleratorKeysEnabled = false;
        web.Settings.IsZoomControlEnabled = false;
        web.Settings.IsStatusBarEnabled = false;
        web.Settings.IsPinchZoomEnabled = false;
#if !DEBUG
        web.Settings.AreDevToolsEnabled = false;
#endif
        web.SetVirtualHostNameToFolderMapping(PageHost, root, CoreWebView2HostResourceAccessKind.Deny);
        // Links never open inside the dashboard.
        web.NewWindowRequested += (_, e) => e.Handled = true;
        web.NavigationStarting += (_, e) =>
        {
            if (!e.Uri.StartsWith($"https://{PageHost}/", StringComparison.OrdinalIgnoreCase)) e.Cancel = true;
        };
        web.WebMessageReceived += (_, e) => OnPageMessage(e.WebMessageAsJson);
        web.ProcessFailed += (_, _) => { pageReady = false; BeginInvoke(() => page.Reload()); };
        ApplyZoom();
        web.Navigate($"https://{PageHost}/index.html");
    }

    private void Post(object message)
    {
        if (!pageReady || page.CoreWebView2 is null) return;
        page.CoreWebView2.PostWebMessageAsJson(JsonSerializer.Serialize(message, Json));
    }

    private void OnPageMessage(string json)
    {
        JsonElement message;
        try { message = JsonDocument.Parse(json).RootElement; }
        catch (JsonException) { return; }
        switch (message.TryGetProperty("type", out var type) ? type.GetString() : null)
        {
            case "ready":
                pageReady = true;
                SendSettings();
                SendSnapshot();
                break;
            case "painted":
                BeginInvoke(Reveal);
                break;
            case "restartElevated":
                BeginInvoke(RestartElevated);
                break;
            case "dragStart":
                BeginInvoke(() =>
                {
                    // Hand the press to Windows as a press on a title bar: it moves the window.
                    if (MouseButtons != MouseButtons.Left) return;
                    ReleaseCapture();
                    SendMessage(Handle, WmNcLButtonDown, HtCaption, IntPtr.Zero);
                });
                break;
            case "busy":
                pageBusy = message.TryGetProperty("busy", out var busy) && busy.ValueKind == JsonValueKind.True;
                pointerLeftAt = null;
                break;
            case "saveQuotas":
                SaveQuotas(message);
                break;
            case "setting":
                if (message.TryGetProperty("key", out var key) && message.TryGetProperty("value", out var value))
                    ApplySetting(key.GetString(), value.ValueKind == JsonValueKind.True);
                break;
            case "dockRight":
                DockRight(CurrentDockScreen());
                break;
            case "close":
                BeginInvoke(Close);
                break;
        }
    }

    private void SendSettings() => Post(new
    {
        type = "settings",
        topMost = TopMost,
        clickThrough,
        clickThroughAvailable = hotkeyRegistered,
        autoStart,
        elevated = SensorService.IsElevated
    });

    private void SendSnapshot()
    {
        static double? N(float? v) => v is { } x && float.IsFinite(x) ? x : null;
        var h = hardware;
        Post(new
        {
            type = "snapshot",
            clock = DateTimeOffset.Now,
            status,
            hardware = new
            {
                cpuLoad = N(h.CpuLoad), cpuTemp = N(h.CpuTemp), cpuPower = N(h.CpuPower),
                gpuLoad = N(h.GpuLoad), gpuTemp = N(h.GpuTemp), gpuFan = N(h.GpuFan), gpuMemory = N(h.GpuMemory),
                memoryLoad = N(h.MemoryLoad), memoryUsed = N(h.MemoryUsed), memoryTotal = N(h.MemoryTotal),
                diskLoad = N(h.DiskLoad), diskRead = N(h.DiskRead), diskWrite = N(h.DiskWrite),
                fans = h.Fans.Where(f => float.IsFinite(f.Rpm)).Select(f => new { name = f.Name, rpm = f.Rpm })
            },
            cpuHistory = cpuHistory.Select(N),
            activity = system is { } s ? new
            {
                down = s.DownloadBytesPerSecond,
                up = s.UploadBytesPerSecond,
                diskTotal = s.DiskTotalBytes,
                diskUsed = s.DiskUsedBytes,
                network = s.NetworkName,
                drives = s.Drives.Select(d => new
                {
                    name = d.Name, total = d.TotalBytes, used = d.UsedBytes,
                    kind = d.Kind switch { DriveKind.Ssd => "SSD", DriveKind.Hdd => "HDD", _ => "" }
                })
            } : null,
            codex = new
            {
                available = codexUsage.Available,
                currentTotal = codexUsage.CurrentTotal,
                todayTotal = codexUsage.TodayTotal,
                sevenDays = codexUsage.SevenDays.Select(d => new { label = d.Label, total = d.Total })
            },
            quotas = quotas.Select(q => new { name = q.Name, @short = q.Short, week = q.Week, source = q.Source }),
            manual = manualQuotas.ToDictionary(p => p.Key, p => new { @short = p.Value.Short, week = p.Value.Week })
        });
    }

    private void SaveQuotas(JsonElement message)
    {
        var result = new Dictionary<string, AiQuotaEntry>();
        try
        {
            var entries = message.GetProperty("entries");
            foreach (string provider in AiQuotaService.Providers)
            {
                if (!entries.TryGetProperty(provider, out var entry)) continue;
                var shortQuota = ReadWindow(entry, "short");
                var weekQuota = ReadWindow(entry, "week");
                if (shortQuota is null && weekQuota is null) continue;
                var previous = manualQuotas.GetValueOrDefault(provider);
                result[provider] = new(shortQuota, weekQuota,
                    previous?.Short == shortQuota && previous?.Week == weekQuota ? previous?.UpdatedAt : DateTimeOffset.Now);
            }
        }
        catch (Exception ex) when (ex is InvalidOperationException or KeyNotFoundException or FormatException)
        {
            Post(new { type = "saveResult", ok = false, message = "请输入 0 到 100 之间的已用百分比。" });
            return;
        }
        try
        {
            AiQuotaService.SaveManual(result);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Post(new { type = "saveResult", ok = false, message = $"暂时无法保存额度，可以保留当前输入并重试。{ex.Message}" });
            return;
        }
        manualQuotaRevision++;
        manualQuotas = result;
        UpdateAiQuotas();
        SendSnapshot();
        Post(new { type = "saveResult", ok = true });
    }

    private static QuotaWindow? ReadWindow(JsonElement entry, string name)
    {
        if (!entry.TryGetProperty(name, out var window) || window.ValueKind == JsonValueKind.Null) return null;
        double percent = window.GetProperty("usedPercent").GetDouble();
        if (!double.IsFinite(percent) || percent is < 0 or > 100) throw new FormatException();
        DateTimeOffset? reset = window.TryGetProperty("resetAt", out var at) && at.ValueKind == JsonValueKind.String
            ? DateTimeOffset.Parse(at.GetString()!, System.Globalization.CultureInfo.InvariantCulture).ToLocalTime()
            : null;
        return new(percent, reset);
    }

    /* ---------------- window, docking ---------------- */

    private void ApplyZoom()
    {
        // The page is laid out 1280 px wide; zoom it to the window's size.
        if (page.CoreWebView2 is null) return;
        page.ZoomFactor = layoutScale / (DeviceDpi / 96d);
    }

    private void FitLayout(Rectangle workArea, bool alignRight)
    {
        const int margin = 12;
        int height = DesignHeight;
        double scale = Math.Max(.1, Math.Min(DeviceDpi / 96d,
            Math.Min((workArea.Width - margin * 2d) / DesignWidth, (workArea.Height - margin * 2d) / height)));
        int Px(int value) => (int)Math.Round(value * scale);
        var size = new Size(Math.Min(Px(DesignWidth), workArea.Width), Math.Min(Px(height), workArea.Height));
        if (Math.Abs(scale - layoutScale) > .0001)
        {
            layoutScale = scale;
            ApplyZoom();
        }
        Point proposed = alignRight ? new(workArea.Right - size.Width, workArea.Top + margin) :
            collapsed ? expandedBounds.Location : Location;
        expandedBounds = ScreenDock.Place(workArea, size, proposed, dockEdge, margin);
        dockArea = workArea;
        ApplyDockBounds();
    }

    private void FinishDrag()
    {
        if (!dragging) return;
        dragging = false;
        if (!dragMoved) return;
        var screen = Screen.FromPoint(Cursor.Position);
        dockEdge = ScreenDock.NearbyEdge(Bounds, screen.WorkingArea, Cursor.Position, PxForDpi(32));
        dockScreenName = dockEdge.HasValue ? screen.DeviceName : null;
        pointerLeftAt = null;
        FitLayout(screen.WorkingArea, false);
    }

    private void DockRight(Screen screen)
    {
        dockEdge = ScreenEdge.Right;
        dockScreenName = screen.DeviceName;
        pointerLeftAt = null;
        if (collapsed) SetCollapsed(false);
        FitLayout(screen.WorkingArea, true);
    }

    private Screen CurrentDockScreen() =>
        Screen.AllScreens.FirstOrDefault(screen => screen.DeviceName == dockScreenName) ??
        Screen.FromRectangle(expandedBounds);

    private void RefreshLayout()
    {
        if (IsDisposed || dragging) return;
        var screen = dockEdge.HasValue ? CurrentDockScreen() : Screen.FromControl(this);
        if (dockEdge.HasValue) dockScreenName = screen.DeviceName;
        FitLayout(screen.WorkingArea, false);
    }

    private void UpdateDock(Point pointer, long now, bool tabHovered)
    {
        if (!dockEdge.HasValue || dragging || WindowState == FormWindowState.Minimized) return;
        if (CurrentDockScreen().WorkingArea != dockArea) RefreshLayout();
        if (pageBusy || ContextMenuStrip?.Visible == true || clickThrough)
        {
            pointerLeftAt = null;
            return;
        }
        bool inside = Bounds.Contains(pointer) && (Region?.IsVisible(pointer.X - Left, pointer.Y - Top) ?? true);
        if (collapsed)
        {
            if (inside && tabHovered) SetCollapsed(false);
            return;
        }
        if (inside)
        {
            pointerLeftAt = null;
            return;
        }
        pointerLeftAt ??= now;
        if (now - pointerLeftAt >= 420) SetCollapsed(true);
    }

    private void SetCollapsed(bool hide)
    {
        if (collapsed == hide) return;
        collapsed = hide;
        pointerLeftAt = null;
        SuspendLayout();
        page.Visible = !hide;
        dockTab.Visible = hide;
        ApplyDockBounds();
        ResumeLayout();
    }

    private void ApplyDockBounds()
    {
        if (collapsed && dockEdge is { } edge)
            Bounds = ScreenDock.Tab(expandedBounds, edge, PxForDpi(9), PxForDpi(76));
        else
            Bounds = expandedBounds;
        UpdateWindowRegion();
    }

    private int PxForDpi(int value) => Math.Max(1, (int)Math.Round(value * DeviceDpi / 96d));

    private void UpdateWindowRegion()
    {
        if (Width < 2 || Height < 2) return;
        var old = Region;
        using var shape = Shapes.Round(ClientRectangle, collapsed ? Math.Min(Width, Height) / 2f : PxForDpi(23));
        Region = new Region(shape);
        old?.Dispose();
    }

    /* ---------------- data ---------------- */

    private async Task RefreshAll(bool force = false)
    {
        if (refreshing) return;
        refreshing = true;
        try
        {
            bool readCodex = force || tick++ % 7 == 0;
            int quotaRevision = manualQuotaRevision;
            var snapshot = await Task.Run(() =>
            {
                var hardware = sensors.Read();
                ActivitySnapshot? system = null;
                CodexUsageSnapshot? usage = null;
                try { system = activity.Read(); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Net.NetworkInformation.NetworkInformationException) { }
                if (readCodex)
                {
                    try { usage = codex.Read(); }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
                }
                Dictionary<string, AiQuotaEntry>? manual = null;
                AiQuotaEntry? claude = null;
                AiQuotaEntry? antigravity = null;
                if (readCodex)
                {
                    claude = AiQuotaService.ReadClaude();
                    antigravity = AiQuotaService.ReadAntigravity();
                    try { manual = AiQuotaService.ReadManual(); }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException) { }
                }
                return (hardware, system, usage, manual, claude, antigravity);
            });
            if (IsDisposed) return;
            hardware = snapshot.hardware;
            cpuHistory.Enqueue(hardware.CpuLoad);
            if (cpuHistory.Count > 50) cpuHistory.Dequeue();
            if (snapshot.system is { } current)
            {
                system = current;
                if (current.Drives.Count != driveCount)
                {
                    driveCount = current.Drives.Count;
                    RefreshLayout();
                }
            }
            if (readCodex)
            {
                codexUsage = snapshot.usage ?? new();
                codexQuota = new(snapshot.usage?.FiveHour, snapshot.usage?.Week, snapshot.usage?.UpdatedAt);
                claudeQuota = snapshot.claude;
                antigravityQuota = snapshot.antigravity;
                if (snapshot.manual is not null && quotaRevision == manualQuotaRevision)
                    manualQuotas = snapshot.manual;
            }
            UpdateAiQuotas();
            status = snapshot.system is null ? "部分数据不可用" : "实时更新";
            if (!collapsed) SendSnapshot();
        }
        finally
        {
            refreshing = false;
            if (IsDisposed) sensors.Dispose();
        }
    }

    private void UpdateAiQuotas()
    {
        var cards = new List<DashboardQuota>();
        foreach (var provider in AiQuotaService.Providers)
        {
            var manual = manualQuotas.GetValueOrDefault(provider);
            var automatic = provider switch
            {
                "ChatGPT / Codex" => codexQuota,
                "Claude" => claudeQuota,
                "Antigravity" => antigravityQuota,
                _ => null
            };
            var shortQuota = SelectWindow(automatic?.Short, automatic?.UpdatedAt, manual?.Short, manual?.UpdatedAt);
            var weekQuota = SelectWindow(automatic?.Week, automatic?.UpdatedAt, manual?.Week, manual?.UpdatedAt);
            string source = shortQuota.Auto || weekQuota.Auto
                ? (shortQuota.Manual || weekQuota.Manual ? "自动 / 手动" : "本机记录")
                : shortQuota.Manual || weekQuota.Manual ? "手动录入" : "暂无数据";
            DateTimeOffset? age = shortQuota.Auto || weekQuota.Auto ? automatic?.UpdatedAt : manual?.UpdatedAt;
            if (age is { } date) source += $" · {date.ToLocalTime():M/d HH:mm}";
            cards.Add(new(provider, shortQuota.Window, weekQuota.Window, source));
        }
        quotas = cards;
    }

    private static (QuotaWindow? Window, bool Auto, bool Manual) SelectWindow(
        QuotaWindow? automatic, DateTimeOffset? autoTime, QuotaWindow? manual, DateTimeOffset? manualTime)
    {
        if (manual is not null && (automatic is null || manualTime > (automatic.ObservedAt ?? autoTime)))
            return (manual, false, true);
        return automatic is null ? (null, false, false) : (automatic, true, false);
    }

    private void RequestQuotaEditor()
    {
        if (collapsed) SetCollapsed(false);
        Activate();
        Post(new { type = "openQuotaEditor" });
    }

    /* ---------------- settings ---------------- */

    /// <summary>The right-click menu of the folded tab; the page has the same choices in its own menu.</summary>
    private void BuildMenu()
    {
        var menu = new ContextMenuStrip();
        topMenu = new("始终置顶") { Checked = true };
        topMenu.Click += (_, _) => ApplySetting("topMost", !topMenu.Checked);
        clickThroughMenu = new("鼠标穿透") { Enabled = false };
        clickThroughMenu.Click += (_, _) => ApplySetting("clickThrough", !clickThroughMenu.Checked);
        startupMenu = new("开机启动（以管理员权限）");
        startupMenu.Click += (_, _) => ApplySetting("autoStart", !startupMenu.Checked);
        var edit = new ToolStripMenuItem("录入 AI 额度", null, (_, _) => RequestQuotaEditor());
        var reset = new ToolStripMenuItem("吸附到右上方", null, (_, _) => DockRight(CurrentDockScreen()));
        var exit = new ToolStripMenuItem("退出", null, (_, _) => Close());
        menu.Items.AddRange([topMenu, clickThroughMenu, startupMenu, reset, edit]);
        if (!SensorService.IsElevated)
            menu.Items.Add(new ToolStripMenuItem("以管理员身份重启", null, (_, _) => RestartElevated()));
        menu.Items.AddRange([new ToolStripSeparator(), exit]);
        ContextMenuStrip = menu;
    }

    private void ApplySetting(string? key, bool on)
    {
        switch (key)
        {
            case "topMost":
                TopMost = topMenu.Checked = on;
                break;
            case "clickThrough":
                if (hotkeyRegistered) SetClickThrough(on);
                break;
            case "autoStart":
                // Asks once (UAC); declining just leaves things as they were.
                StartupTask.Set(on);
                autoStart = StartupTask.IsEnabled();
                startupMenu.Checked = autoStart;
                break;
        }
        SendSettings();
    }

    private void SetClickThrough(bool on)
    {
        if (on && collapsed) SetCollapsed(false);
        clickThrough = clickThroughMenu.Checked = on;
        var style = GetWindowLong(Handle, GwlExStyle);
        SetWindowLong(Handle, GwlExStyle, on ? style | WsExTransparent : style & ~WsExTransparent);
    }

    protected override void WndProc(ref Message message)
    {
        switch (message.Msg)
        {
            case 0x0312 when message.WParam.ToInt32() == HotkeyId && clickThrough: // WM_HOTKEY
                ApplySetting("clickThrough", false);
                break;
            case 0x0231: // WM_ENTERSIZEMOVE: a drag from the page has begun.
                dragging = true;
                dragMoved = false;
                moveStart = Location;
                break;
            case 0x0232: // WM_EXITSIZEMOVE
                dragMoved = Location != moveStart;
                base.WndProc(ref message);
                FinishDrag();
                return;
        }
        base.WndProc(ref message);
    }

    private const int WmNcLButtonDown = 0xA1, DwmwaCloak = 13;
    private static readonly IntPtr HtCaption = 2;

    [DllImport("user32.dll")]static extern bool RegisterHotKey(IntPtr h,int id,uint mod,uint key);[DllImport("user32.dll")]static extern bool UnregisterHotKey(IntPtr h,int id);[DllImport("user32.dll")]static extern int GetWindowLong(IntPtr h,int n);[DllImport("user32.dll")]static extern int SetWindowLong(IntPtr h,int n,int v);
    [DllImport("user32.dll")] private static extern IntPtr WindowFromPoint(Point point);
    [DllImport("user32.dll")] private static extern bool IsChild(IntPtr parent, IntPtr window);
    [DllImport("user32.dll")] private static extern bool ReleaseCapture();
    [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);
    [DllImport("user32.dll")] private static extern IntPtr SendMessage(IntPtr window, int message, IntPtr wParam, IntPtr lParam);
}

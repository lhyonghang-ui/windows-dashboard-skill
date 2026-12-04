using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace DesktopHardwareMonitor;

internal sealed class MonitorForm : Form
{
    private const int HotkeyId = 0x4242, WsExTransparent = 0x20, GwlExStyle = -20;
    private readonly SensorService sensors = new();
    private readonly SystemActivityService activity = new();
    private readonly CodexUsageService codex = new();
    private readonly System.Windows.Forms.Timer timer = new() { Interval = 1200 };
    private readonly System.Windows.Forms.Timer dockTimer = new() { Interval = 60 };
    private readonly DashboardSurface dashboard = new() { Dock = DockStyle.Fill };
    private readonly Panel dockTab = new()
    {
        Dock = DockStyle.Fill, Visible = false, Cursor = Cursors.Hand,
        AccessibleName = "悬停展开监控面板", BackColor = Color.FromArgb(66, 100, 155)
    };
    private readonly Button editButton = MakeButton("录入额度", "录入 AI 额度");
    private readonly Button menuButton = MakeButton("•••", "窗口设置");
    private readonly Button closeButton = MakeButton("×", "退出");
    private ToolStripMenuItem clickThroughMenu = null!;
    private Font? compactButtonFont;
    private Font? iconButtonFont;
    private double buttonScale;
    private Point dragOrigin;
    private Point dragStart;
    private bool dragging, clickThrough, hotkeyRegistered, refreshing;
    private bool dragMoved, collapsed, editingQuota;
    private ScreenEdge? dockEdge = ScreenEdge.Right;
    private Rectangle expandedBounds;
    private Rectangle dockArea;
    private string? dockScreenName;
    private long? pointerLeftAt;
    private int tick, driveCount = -1;
    private AiQuotaEntry? codexQuota;
    private AiQuotaEntry? claudeQuota;
    private AiQuotaEntry? antigravityQuota;
    private Dictionary<string, AiQuotaEntry> manualQuotas = [];
    private int manualQuotaRevision;

    public MonitorForm()
    {
        Text = "综合数据监控";
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        AutoScaleMode = AutoScaleMode.None;
        BackColor = DashboardSurface.Background;
        TopMost = true;
        Controls.Add(dashboard);
        Controls.Add(dockTab);
        dashboard.Controls.AddRange([editButton, menuButton, closeButton]);
        BuildMenu();
        dashboard.ContextMenuStrip = ContextMenuStrip;
        dockTab.ContextMenuStrip = ContextMenuStrip;
        dockTab.Paint += (_, e) =>
        {
            var box = dockTab.ClientRectangle;
            using var line = new Pen(Color.FromArgb(196, 218, 249), Math.Max(1f, DeviceDpi / 96f))
            {
                StartCap = LineCap.Round, EndCap = LineCap.Round
            };
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            if (dockEdge is ScreenEdge.Left or ScreenEdge.Right)
                e.Graphics.DrawLine(line, box.Width / 2f, box.Height * .30f, box.Width / 2f, box.Height * .70f);
            else
                e.Graphics.DrawLine(line, box.Width * .30f, box.Height / 2f, box.Width * .70f, box.Height / 2f);
        };
        editButton.Click += (_, _) => RequestQuotaEditor();
        menuButton.Click += (_, _) => ContextMenuStrip!.Show(menuButton, new(0, menuButton.Height));
        closeButton.Click += (_, _) => Close();
        dashboard.MouseDown += (_, e) =>
        {
            if (e.Button != MouseButtons.Left) return;
            dragging = true;
            dragMoved = false;
            dragStart = dragOrigin = Cursor.Position;
            dashboard.Capture = true;
        };
        dashboard.MouseMove += (_, _) =>
        {
            if (!dragging) return;
            var position = Cursor.Position;
            if (!dragMoved && Math.Abs(position.X - dragStart.X) < 4 && Math.Abs(position.Y - dragStart.Y) < 4)
                return;
            dragMoved = true;
            Location = new(Left + position.X - dragOrigin.X, Top + position.Y - dragOrigin.Y);
            dragOrigin = position;
        };
        dashboard.MouseUp += (_, _) =>
        {
            FinishDrag();
            dashboard.Capture = false;
        };
        dashboard.MouseCaptureChanged += (_, _) => FinishDrag();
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
            timer.Start();
            dockTimer.Start();
            await RefreshAll(true);
        };
        FormClosed += (_, _) =>
        {
            timer.Dispose();
            dockTimer.Dispose();
            UnregisterHotKey(Handle, HotkeyId);
            if (!refreshing) sensors.Dispose();
            compactButtonFont?.Dispose();
            iconButtonFont?.Dispose();
        };
    }

    private static Button MakeButton(string text, string name)
    {
        var button = new Button
        {
            Text = text,
            AccessibleName = name,
            FlatStyle = FlatStyle.Flat,
            Cursor = Cursors.Hand,
            BackColor = Color.FromArgb(239, 245, 253),
            ForeColor = Color.FromArgb(34, 52, 78),
            UseVisualStyleBackColor = false
        };
        button.FlatAppearance.BorderSize = 0;
        button.FlatAppearance.MouseOverBackColor = Color.White;
        button.SizeChanged += (_, _) =>
        {
            if (button.Width < 2 || button.Height < 2) return;
            var old = button.Region;
            using var shape = DashboardSurface.Round(button.ClientRectangle, button.Height / 3f);
            button.Region = new Region(shape);
            old?.Dispose();
        };
        return button;
    }

    private void FitLayout(Rectangle workArea, bool alignRight)
    {
        const int margin = 12;
        int height = dashboard.DesignHeight;
        double scale = Math.Max(.1, Math.Min(DeviceDpi / 96d,
            Math.Min((workArea.Width - margin * 2d) / DashboardSurface.DesignWidth, (workArea.Height - margin * 2d) / height)));
        int Px(int value) => (int)Math.Round(value * scale);
        var size = new Size(Math.Min(Px(DashboardSurface.DesignWidth), workArea.Width),
            Math.Min(Px(height), workArea.Height));
        if (Math.Abs(scale - buttonScale) > .0001)
        {
            var oldText = compactButtonFont;
            var oldIcon = iconButtonFont;
            compactButtonFont = new("Microsoft YaHei UI", (float)(13 * scale), FontStyle.Bold, GraphicsUnit.Pixel);
            iconButtonFont = new("Segoe UI", (float)(17 * scale), FontStyle.Regular, GraphicsUnit.Pixel);
            editButton.Font = compactButtonFont;
            menuButton.Font = closeButton.Font = iconButtonFont;
            oldText?.Dispose();
            oldIcon?.Dispose();
            buttonScale = scale;
        }
        editButton.SetBounds(Px(1158), Px(442), Px(98), Px(30));
        menuButton.SetBounds(Px(1177), Px(34), Px(33), Px(31));
        closeButton.SetBounds(Px(1218), Px(34), Px(38), Px(31));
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
        if (editingQuota || ContextMenuStrip?.Visible == true || clickThrough)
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
        dashboard.Visible = !hide;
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
        using var shape = DashboardSurface.Round(ClientRectangle, collapsed ? Math.Min(Width, Height) / 2f : PxForDpi(23));
        Region = new Region(shape);
        old?.Dispose();
    }

    private async Task RefreshAll(bool force = false)
    {
        dashboard.Clock = DateTime.Now;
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
            dashboard.SetHardware(snapshot.hardware);
            if (snapshot.system is { } system)
            {
                dashboard.Activity = system;
                if (system.Drives.Count != driveCount)
                {
                    driveCount = system.Drives.Count;
                    RefreshLayout();
                }
            }
            if (readCodex)
            {
                dashboard.Codex = snapshot.usage ?? new();
                codexQuota = new(snapshot.usage?.FiveHour, snapshot.usage?.Week, snapshot.usage?.UpdatedAt);
                claudeQuota = snapshot.claude;
                antigravityQuota = snapshot.antigravity;
                if (snapshot.manual is not null && quotaRevision == manualQuotaRevision)
                    manualQuotas = snapshot.manual;
            }
            UpdateAiQuotas();
            dashboard.Status = snapshot.system is null ? "部分数据不可用" : "实时更新";
            dashboard.Invalidate();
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
        dashboard.Quotas = cards;
        dashboard.Invalidate();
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
        if (editingQuota) return;
        editingQuota = true;
        BeginInvoke(EditAiQuotas);
    }

    private void EditAiQuotas()
    {
        try
        {
            if (collapsed) SetCollapsed(false);
            using var editor = new QuotaEditor(manualQuotas, entries =>
            {
                AiQuotaService.SaveManual(entries);
                manualQuotaRevision++;
                manualQuotas = entries;
                UpdateAiQuotas();
            }) { TopMost = TopMost };
            editor.Shown += (_, _) => editor.Activate();
            editor.ShowDialog(this);
        }
        finally
        {
            editingQuota = false;
            pointerLeftAt = null;
        }
    }

    private void BuildMenu()
    {
        var menu = new ContextMenuStrip();
        var top = new ToolStripMenuItem("始终置顶") { Checked = true, CheckOnClick = true };
        top.CheckedChanged += (_, _) => TopMost = top.Checked;
        clickThroughMenu = new("鼠标穿透") { CheckOnClick = true, Enabled = false };
        clickThroughMenu.CheckedChanged += (_, _) => SetClickThrough(clickThroughMenu.Checked);
        var startup = new ToolStripMenuItem("开机启动") { Checked = IsAutoStart(), CheckOnClick = true };
        startup.Click += (_, _) =>
        {
            try { SetAutoStart(startup.Checked); }
            catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException)
            {
                startup.Checked = IsAutoStart();
                MessageBox.Show(this, "当前 Windows 权限无法更改开机启动。", "开机启动");
            }
        };
        var edit = new ToolStripMenuItem("录入 AI 额度", null, (_, _) => RequestQuotaEditor());
        var reset = new ToolStripMenuItem("吸附到右上方", null, (_, _) => DockRight(CurrentDockScreen()));
        var exit = new ToolStripMenuItem("退出", null, (_, _) => Close());
        menu.Items.AddRange([top, clickThroughMenu, startup, reset, edit, new ToolStripSeparator(), exit]);
        ContextMenuStrip = menu;
    }

    private void SetClickThrough(bool on)
    {
        if (on && collapsed) SetCollapsed(false);
        clickThrough = on;
        var style = GetWindowLong(Handle, GwlExStyle);
        SetWindowLong(Handle, GwlExStyle, on ? style | WsExTransparent : style & ~WsExTransparent);
    }

    protected override void WndProc(ref Message message)
    {
        if (message.Msg == 0x0312 && message.WParam.ToInt32() == HotkeyId && clickThrough)
            clickThroughMenu.Checked = false;
        base.WndProc(ref message);
    }

    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string StartupValue = "DesktopHardwareMonitor";

    private static bool IsAutoStart()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKey);
            return string.Equals(key?.GetValue(StartupValue) as string, $"\"{Environment.ProcessPath}\"",
                StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException)
        {
            return false;
        }
    }

    private static void SetAutoStart(bool on)
    {
        using var key = Registry.CurrentUser.CreateSubKey(RunKey);
        if (on) key.SetValue(StartupValue, $"\"{Environment.ProcessPath}\"");
        else key.DeleteValue(StartupValue, false);
    }

    [DllImport("user32.dll")]static extern bool RegisterHotKey(IntPtr h,int id,uint mod,uint key);[DllImport("user32.dll")]static extern bool UnregisterHotKey(IntPtr h,int id);[DllImport("user32.dll")]static extern int GetWindowLong(IntPtr h,int n);[DllImport("user32.dll")]static extern int SetWindowLong(IntPtr h,int n,int v);
    [DllImport("user32.dll")] private static extern IntPtr WindowFromPoint(Point point);
    [DllImport("user32.dll")] private static extern bool IsChild(IntPtr parent, IntPtr window);
}

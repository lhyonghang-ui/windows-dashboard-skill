namespace DesktopHardwareMonitor;

internal sealed class QuotaEditor : Form
{
    private readonly Dictionary<string, (WindowInput Short, WindowInput Week)> inputs = [];
    internal QuotaEditor(Dictionary<string, AiQuotaEntry> entries, Action<Dictionary<string, AiQuotaEntry>> saveEntries)
    {
        Text = "录入 AI 额度";
        StartPosition = FormStartPosition.CenterParent;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = false;
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new(610, 333);
        var help = new Label
        {
            Text = "填写官方用量页显示的已用百分比。重置时间可选，按这台电脑的本地时间填写。",
            AutoSize = true,
            Location = new(12, 13)
        };
        Controls.Add(help);
        Controls.Add(new Label { Text = "产品", Location = new(12, 49), AutoSize = true });
        Controls.Add(new Label { Text = "周期", Location = new(140, 49), AutoSize = true });
        Controls.Add(new Label { Text = "已用 %（留空表示无数据）", Location = new(235, 49), AutoSize = true });
        Controls.Add(new Label { Text = "重置时间（可选）", Location = new(410, 49), AutoSize = true });
        int y = 72;
        foreach (string provider in AiQuotaService.Providers)
        {
            var entry = entries.GetValueOrDefault(provider);
            Controls.Add(new Label { Text = provider, Location = new(12, y + 4), AutoSize = true });
            var shortInput = AddWindow(provider == "Gemini" ? "当前周期" : "5 小时", y, entry?.Short);
            var weekInput = AddWindow("周", y + 25, entry?.Week);
            inputs[provider] = (shortInput, weekInput);
            y += 53;
        }
        var save = new Button { Text = "保存", Location = new(420, 296), Size = new(80, 26) };
        var cancel = new Button { Text = "取消", DialogResult = DialogResult.Cancel, Location = new(510, 296), Size = new(80, 26) };
        save.Click += (_, _) =>
        {
            var result = new Dictionary<string, AiQuotaEntry>();
            foreach (var (provider, pair) in inputs)
            {
                if (!TryRead(pair.Short, out var shortQuota) || !TryRead(pair.Week, out var weekQuota)) return;
                if (shortQuota is not null || weekQuota is not null)
                {
                    var previous = entries.GetValueOrDefault(provider);
                    result[provider] = new(shortQuota, weekQuota,
                        previous?.Short == shortQuota && previous?.Week == weekQuota
                            ? previous?.UpdatedAt : DateTimeOffset.Now);
                }
            }
            try
            {
                saveEntries(result);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                MessageBox.Show(this, $"暂时无法保存额度。你可以保留当前输入并重试。\n\n{ex.Message}",
                    "额度保存失败", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            DialogResult = DialogResult.OK;
        };
        Controls.AddRange([save, cancel]);
        AcceptButton = save;
        CancelButton = cancel;
    }

    private WindowInput AddWindow(string label, int y, QuotaWindow? quota)
    {
        Controls.Add(new Label { Text = label, Location = new(140, y + 4), AutoSize = true });
        var percent = new TextBox { Text = quota?.UsedPercent.ToString("0.#") ?? "", Bounds = new(235, y, 80, 22) };
        var reset = new DateTimePicker
        {
            Format = DateTimePickerFormat.Custom, CustomFormat = "yyyy-MM-dd HH:mm",
            ShowCheckBox = true, Bounds = new(410, y, 172, 22)
        };
        DateTime? savedDate = quota?.ResetAt?.LocalDateTime;
        bool dateFits = savedDate >= reset.MinDate && savedDate <= reset.MaxDate;
        if (dateFits) reset.Value = savedDate!.Value;
        reset.Checked = dateFits;
        Controls.AddRange([percent, reset]);
        return new(percent, reset);
    }

    private bool TryRead(WindowInput input, out QuotaWindow? quota)
    {
        quota = null;
        if (string.IsNullOrWhiteSpace(input.Percent.Text)) return true;
        if (double.TryParse(input.Percent.Text, out double percent) && double.IsFinite(percent) && percent is >= 0 and <= 100)
        {
            quota = new(percent, input.Reset.Checked ? new DateTimeOffset(input.Reset.Value) : null);
            return true;
        }
        MessageBox.Show(this, "请输入 0 到 100 之间的已用百分比。", Text);
        input.Percent.Focus();
        return false;
    }

    private sealed record WindowInput(TextBox Percent, DateTimePicker Reset);
}

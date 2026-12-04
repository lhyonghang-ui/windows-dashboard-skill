namespace DesktopHardwareMonitor;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        if (args is ["--statusline", "claude" or "antigravity", ..])
        {
            try
            {
                AiQuotaService.CaptureStatusLine(args[1], Console.In.ReadToEnd(),
                    fiveHourBucket: args.Length > 2 ? args[2] : null,
                    weeklyBucket: args.Length > 3 ? args[3] : "gemini-weekly");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
            {
                Console.Error.WriteLine("Dashboard quota update unavailable.");
            }
            return;
        }
        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        Application.Run(new MonitorForm());
    }
}

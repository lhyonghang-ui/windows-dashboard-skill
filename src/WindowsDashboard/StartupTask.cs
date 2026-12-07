using System.ComponentModel;
using System.Diagnostics;
using System.Security;
using System.Security.Principal;
using System.Text;
using Microsoft.Win32;

namespace DesktopHardwareMonitor;

/// <summary>
/// Start at sign-in through Task Scheduler with the highest rights the user has: the CPU
/// temperature and power sensors need administrator rights, and a task gets them at every
/// sign-in without asking. Creating or removing the task asks once (UAC).
/// </summary>
internal static class StartupTask
{
    private const string TaskName = "DesktopHardwareMonitor";
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

    /// <summary>Whether the app starts at sign-in from where it is now.</summary>
    internal static bool IsEnabled()
    {
        string path = Environment.ProcessPath ?? "";
        if (string.Equals(TaskCommand(), path, StringComparison.OrdinalIgnoreCase)) return true;
        // The older way: a Run entry (no administrator rights at sign-in).
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKey);
            return string.Equals(key?.GetValue(TaskName) as string, $"\"{path}\"", StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is SecurityException or UnauthorizedAccessException or IOException)
        {
            return false;
        }
    }

    /// <summary>Turns start at sign-in on or off. False when the user declined the UAC prompt or it failed.</summary>
    internal static bool Set(bool on)
    {
        bool ok;
        if (on)
        {
            string file = Path.Combine(Path.GetTempPath(), $"DesktopHardwareMonitor-{Guid.NewGuid():N}.xml");
            try
            {
                File.WriteAllText(file, TaskXml(Environment.ProcessPath!), Encoding.Unicode);
                ok = RunElevated("schtasks.exe", $"/Create /TN \"{TaskName}\" /XML \"{file}\" /F");
            }
            finally
            {
                try { File.Delete(file); } catch (IOException) { }
            }
        }
        else
        {
            ok = !TaskExists() || RunElevated("schtasks.exe", $"/Delete /TN \"{TaskName}\" /F");
        }
        // Either way the Run entry goes: the task replaces it, and off means off.
        if (ok) RemoveRunEntry();
        return ok;
    }

    private static bool TaskExists() => TaskCommand() is not null;

    /// <summary>The program the task starts, read through Task Scheduler's own interface (Unicode, unlike schtasks' output); null when there is no task.</summary>
    private static string? TaskCommand()
    {
        try
        {
            var type = Type.GetTypeFromProgID("Schedule.Service");
            if (type is null) return null;
            dynamic service = Activator.CreateInstance(type)!;
            service.Connect();
            dynamic task = service.GetFolder("\\").GetTask(TaskName);
            foreach (dynamic action in task.Definition.Actions)
                if ((int)action.Type == 0) return (string)action.Path; // 0: start a program
            return "";
        }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or UnauthorizedAccessException or FileNotFoundException
            or Microsoft.CSharp.RuntimeBinder.RuntimeBinderException)
        {
            return null;
        }
    }

    private static void RemoveRunEntry()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKey, writable: true);
            key?.DeleteValue(TaskName, false);
        }
        catch (Exception ex) when (ex is SecurityException or UnauthorizedAccessException or IOException) { }
    }

    private static bool RunElevated(string file, string arguments)
    {
        try { return Run(file, arguments, elevate: !SensorService.IsElevated).Code == 0; }
        catch (Win32Exception) { return false; } // 1223: the user said no to UAC.
    }

    private static (int Code, string Output) Run(string file, string arguments, bool elevate)
    {
        // Only the shell can ask for elevation (UAC); a hidden window either way.
        var info = new ProcessStartInfo(file, arguments) { UseShellExecute = true, WindowStyle = ProcessWindowStyle.Hidden };
        if (elevate) info.Verb = "runas";
        using var process = Process.Start(info)!;
        process.WaitForExit(15000);
        return (process.HasExited ? process.ExitCode : -1, "");
    }

    private static string TaskXml(string exe)
    {
        string user = SecurityElement.Escape(WindowsIdentity.GetCurrent().Name);
        return $"""
            <?xml version="1.0" encoding="UTF-16"?>
            <Task version="1.2" xmlns="http://schemas.microsoft.com/windows/2004/02/mit/task">
              <RegistrationInfo>
                <Description>综合数据监控：登录后启动，并有权限读取 CPU 温度与功耗。</Description>
              </RegistrationInfo>
              <Triggers>
                <LogonTrigger>
                  <Enabled>true</Enabled>
                  <UserId>{user}</UserId>
                  <Delay>PT5S</Delay>
                </LogonTrigger>
              </Triggers>
              <Principals>
                <Principal id="Author">
                  <UserId>{user}</UserId>
                  <LogonType>InteractiveToken</LogonType>
                  <RunLevel>HighestAvailable</RunLevel>
                </Principal>
              </Principals>
              <Settings>
                <MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy>
                <DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>
                <StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>
                <ExecutionTimeLimit>PT0S</ExecutionTimeLimit>
                <Priority>7</Priority>
                <Enabled>true</Enabled>
              </Settings>
              <Actions Context="Author">
                <Exec>
                  <Command>{SecurityElement.Escape(exe)}</Command>
                </Exec>
              </Actions>
            </Task>
            """;
    }
}

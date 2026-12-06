using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Security;
using System.Text;
using Nexabode.Data;

namespace Nexabode.Services;

// The Windows scheduled task that starts "Nexabode.exe --notify-check" once a day, at the time chosen in Settings. That start shows the pop-up
// and quits, with no window, so the reminder arrives even when Nexabode is closed. The task belongs to the person
// signed in to Windows, needs no administrator rights, and runs a missed check when the computer is next available.
public static class DesktopReminderTask
{
    public const string TaskName = "Nexabode daily reminders";
    public const string CheckArgument = "--notify-check";

    private static string LogPath => Path.Combine(DatabaseKeyProvider.AppFolder, "notify-check.log");

    // Turns the daily check on, or moves it to a new time.
    public static (bool Ok, string Message) Enable(string time)
    {
        var exe = Environment.ProcessPath;
        if (string.IsNullOrWhiteSpace(exe)) return (false, "Nexabode could not find its own program file.");

        var xml = BuildXml(exe, DesktopReminderRules.NormalizeTime(time));
        var file = Path.Combine(Path.GetTempPath(), $"nexabode-task-{Guid.NewGuid():N}.xml");
        try
        {
            File.WriteAllText(file, xml, Encoding.Unicode);   // Task Scheduler reads this file as UTF-16
            var (code, output) = Run($"/Create /TN \"{TaskName}\" /XML \"{file}\" /F");
            return code == 0 ? (true, "") : (false, output);
        }
        catch (Exception ex) { return (false, ex.Message); }
        finally { try { File.Delete(file); } catch { } }
    }

    public static (bool Ok, string Message) Disable()
    {
        if (ReadXml() == null) return (true, "");   // nothing to remove
        var (code, output) = Run($"/Delete /TN \"{TaskName}\" /F");
        return code == 0 ? (true, "") : (false, output);
    }

    // The task as Windows has it now, or null when there is none.
    public static string? ReadXml()
    {
        var (code, output) = Run($"/Query /TN \"{TaskName}\" /XML");
        return code == 0 ? output : null;
    }

    // Called when Nexabode starts. If the program was moved or reinstalled, the task still points at the old place,
    // so it is pointed at this one. Runs off the screen's thread and never raises an error.
    public static void SyncInBackground()
    {
        Task.Run(() =>
        {
            try
            {
                var settings = AppSettings.Load();
                if (!settings.DesktopRemindersOn) return;
                var exe = Environment.ProcessPath;
                if (string.IsNullOrWhiteSpace(exe)) return;
                var xml = ReadXml();
                if (xml == null || !xml.Contains(SecurityElement.Escape(exe), StringComparison.OrdinalIgnoreCase))
                    Enable(settings.DesktopReminderTime);
            }
            catch { /* a reminder that cannot be refreshed must never stop Nexabode from starting */ }
        });
    }

    // What went wrong in a daily check (nobody is watching it run), kept in the data folder.
    public static void LogFailure(Exception ex)
    {
        try
        {
            Directory.CreateDirectory(DatabaseKeyProvider.AppFolder);
            File.WriteAllText(LogPath, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss}  {ex.GetType().Name}: {ex.Message}");
        }
        catch { }
    }

    private static string BuildXml(string exe, string time)
    {
        var user = SecurityElement.Escape(System.Security.Principal.WindowsIdentity.GetCurrent().Name);
        var start = $"{DateTime.Today:yyyy-MM-dd}T{time}:00";
        return $"""
            <?xml version="1.0" encoding="UTF-16"?>
            <Task version="1.2" xmlns="http://schemas.microsoft.com/windows/2004/02/mit/task">
              <RegistrationInfo>
                <Description>Shows Nexabode's daily Windows pop-up: payments due today, overdue payments and moves.</Description>
              </RegistrationInfo>
              <Triggers>
                <CalendarTrigger>
                  <StartBoundary>{start}</StartBoundary>
                  <Enabled>true</Enabled>
                  <ScheduleByDay><DaysInterval>1</DaysInterval></ScheduleByDay>
                </CalendarTrigger>
              </Triggers>
              <Principals>
                <Principal id="Author">
                  <UserId>{user}</UserId>
                  <LogonType>InteractiveToken</LogonType>
                  <RunLevel>LeastPrivilege</RunLevel>
                </Principal>
              </Principals>
              <Settings>
                <MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy>
                <DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>
                <StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>
                <StartWhenAvailable>true</StartWhenAvailable>
                <ExecutionTimeLimit>PT5M</ExecutionTimeLimit>
                <Enabled>true</Enabled>
              </Settings>
              <Actions Context="Author">
                <Exec>
                  <Command>{SecurityElement.Escape(exe)}</Command>
                  <Arguments>{CheckArgument}</Arguments>
                </Exec>
              </Actions>
            </Task>
            """;
    }

    private static (int Code, string Output) Run(string arguments)
    {
        var info = new ProcessStartInfo("schtasks.exe", arguments)
        {
            CreateNoWindow = true,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8
        };
        using var process = Process.Start(info);
        if (process == null) return (-1, "Windows Task Scheduler could not be started.");

        var output = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.ReadToEndAsync();
        if (!process.WaitForExit(15000))
        {
            try { process.Kill(); } catch { }
            return (-1, "Windows Task Scheduler did not answer in time.");
        }
        var text = (output.Result + " " + error.Result).Trim();
        return (process.ExitCode, text);
    }
}

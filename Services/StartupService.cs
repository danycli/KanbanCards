using Microsoft.Win32;
using System;
using System.IO;
using System.Security;

namespace KanbanCards.Services;

public interface IStartupService
{
    void SetStartup(bool startWithWindows);
}

public class StartupService : IStartupService
{
    private const string RunKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "KanbanCards";

    public void SetStartup(bool startWithWindows)
    {
        // A side-by-side instance must not replace or remove the installed app's startup entry.
        if (ApplicationDataPaths.IsOverridden) return;

        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKey, writable: true);
            if (key == null) return;

            if (!startWithWindows)
            {
                key.DeleteValue(ValueName, throwOnMissingValue: false);
                return;
            }

            var command = $"\"{Environment.ProcessPath}\"";
            if (!string.Equals(key.GetValue(ValueName) as string, command, StringComparison.OrdinalIgnoreCase))
                key.SetValue(ValueName, command);
        }
        catch (Exception ex) when (ex is SecurityException or UnauthorizedAccessException or IOException)
        {
            AppLog.Write($"[STARTUP] Could not update the Windows startup entry: {ex.Message}");
        }
    }
}

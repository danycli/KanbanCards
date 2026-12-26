using Microsoft.Win32;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace KanbanCards.Setup.Services;

public class InstallOptions
{
    public string InstallPath { get; set; } = InstallerEngine.GetDefaultInstallPath();
    public bool CreateDesktopShortcut { get; set; } = true;
    public bool CreateStartMenuShortcut { get; set; } = true;
    public bool StartWithWindows { get; set; } = true;
    public bool LaunchAfterInstall { get; set; } = true;
}

public class UninstallOptions
{
    public bool DeleteUserData { get; set; } = false;
}

public static class InstallerEngine
{
    public const string AppName = "Kanban Cards";
    public const string AppId = "KanbanCards";
    public const string AppExecutableName = "KanbanCards.exe";
    public const string UninstallerExecutableName = "uninstall.exe";
    public const string ManifestFileName = "installed-files.txt";
    public static string AppVersion
    {
        get
        {
            var version = typeof(InstallerEngine).Assembly.GetName().Version;
            return version == null ? "0.0.0" : $"{version.Major}.{version.Minor}.{Math.Max(0, version.Build)}";
        }
    }
    public const string Publisher = "danycli";
    public const string RepositoryUrl = "https://github.com/danycli/KanbanCards";

    public static string GetDefaultInstallPath()
    {
        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        return Path.Combine(localAppData, "Programs", AppId);
    }

    public static string GetUserDataPath()
    {
        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        return Path.Combine(localAppData, AppId);
    }

    public static string GetDesktopShortcutPath()
    {
        var desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
        return Path.Combine(desktop, $"{AppName}.lnk");
    }

    public static string GetStartMenuShortcutPath()
    {
        var programs = Environment.GetFolderPath(Environment.SpecialFolder.Programs);
        return Path.Combine(programs, $"{AppName}.lnk");
    }

    public static bool IsStartupEnabled()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run");
            return key?.GetValue(AppId) is string value && !string.IsNullOrWhiteSpace(value);
        }
        catch
        {
            return false;
        }
    }

    public static void StopRunningProcesses()
    {
        try
        {
            var processes = Process.GetProcessesByName("KanbanCards");
            foreach (var p in processes)
            {
                try
                {
                    p.Kill();
                    p.WaitForExit(1000);
                }
                catch { }
            }
        }
        catch { }
    }

    public static async Task InstallAsync(InstallOptions options, IProgress<(int percent, string message)>? progress = null)
    {
        progress?.Report((5, "Stopping active Kanban Cards instances..."));
        await Task.Run(StopRunningProcesses);

        var installDir = options.InstallPath;
        Directory.CreateDirectory(installDir);

        progress?.Report((15, "Extracting application files..."));
        await Task.Run(() => ExtractPayload(installDir, progress));

        progress?.Report((75, "Configuring uninstaller..."));
        await Task.Run(() => SetupUninstaller(installDir));

        progress?.Report((85, "Creating shortcuts and system registration..."));
        await Task.Run(() =>
        {
            var exePath = Path.Combine(installDir, AppExecutableName);

            // Desktop shortcut
            if (options.CreateDesktopShortcut)
            {
                ShortcutHelper.CreateShortcut(GetDesktopShortcutPath(), exePath);
            }
            else
            {
                ShortcutHelper.DeleteShortcut(GetDesktopShortcutPath());
            }

            // Start menu shortcut
            if (options.CreateStartMenuShortcut)
            {
                ShortcutHelper.CreateShortcut(GetStartMenuShortcutPath(), exePath);
            }
            else
            {
                ShortcutHelper.DeleteShortcut(GetStartMenuShortcutPath());
            }

            // Startup registration
            SetStartupRunKey(exePath, options.StartWithWindows);
            PersistStartupPreference(options.StartWithWindows);

            // Windows Add/Remove Programs registration
            RegisterInAddRemovePrograms(installDir, exePath);
        });

        progress?.Report((100, "Installation completed successfully!"));
    }

    public static async Task UninstallAsync(string installDir, UninstallOptions options, IProgress<(int percent, string message)>? progress = null)
    {
        progress?.Report((10, "Closing running instances..."));
        await Task.Run(StopRunningProcesses);

        progress?.Report((30, "Removing shortcuts..."));
        await Task.Run(() =>
        {
            ShortcutHelper.DeleteShortcut(GetDesktopShortcutPath());
            ShortcutHelper.DeleteShortcut(GetStartMenuShortcutPath());
            SetStartupRunKey(null, false);
            UnregisterFromAddRemovePrograms();
        });

        progress?.Report((60, "Removing application files..."));
        await Task.Run(() =>
        {
            RemoveInstalledFiles(installDir);
        });

        if (options.DeleteUserData)
        {
            progress?.Report((80, "Removing user settings and database..."));
            await Task.Run(() =>
            {
                var userData = GetUserDataPath();
                if (Directory.Exists(userData))
                {
                    try { Directory.Delete(userData, true); } catch { }
                }
            });
        }

        progress?.Report((100, "Uninstallation completed."));
    }

    /// <summary>
    /// Removes what setup put into the folder and nothing else. The folder is the user's choice,
    /// so it may be one that holds their own files as well.
    /// </summary>
    public static void RemoveInstalledFiles(string installDir)
    {
        if (!Directory.Exists(installDir)) return;

        var manifest = Path.Combine(installDir, ManifestFileName);
        var files = ReadManifest(installDir);
        if (files.Count == 0) files.UnionWith(ReadPayloadNames()); // Installed by a version that kept no list.
        files.Add(UninstallerExecutableName);

        var folders = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var file in files)
        {
            if (ResolveInside(installDir, file) is not { } path) continue;
            try { File.Delete(path); } catch { } // The running uninstaller cannot delete itself.
            for (var folder = Path.GetDirectoryName(path); folder != null && ResolveInside(installDir, folder) != null; folder = Path.GetDirectoryName(folder))
                folders.Add(folder);
        }
        try { File.Delete(manifest); } catch { }

        // Deepest first; a folder that still holds anything stays.
        foreach (var folder in folders.OrderByDescending(folder => folder.Length).Append(installDir))
        {
            try { Directory.Delete(folder, recursive: false); } catch { }
        }
    }

    /// <summary>Remembers what was installed, together with files an earlier version left behind.</summary>
    public static void WriteManifest(string installDir, IEnumerable<string> files)
    {
        var all = ReadManifest(installDir);
        all.UnionWith(files);
        File.WriteAllLines(Path.Combine(installDir, ManifestFileName), all.OrderBy(file => file, StringComparer.OrdinalIgnoreCase));
    }

    private static HashSet<string> ReadManifest(string installDir)
    {
        var path = Path.Combine(installDir, ManifestFileName);
        try
        {
            if (File.Exists(path))
                return File.ReadAllLines(path).Where(line => !string.IsNullOrWhiteSpace(line)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        }
        catch (IOException) { }
        return new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    }

    private static IEnumerable<string> ReadPayloadNames()
    {
        using var stream = OpenPayload();
        if (stream == null) return Array.Empty<string>();
        using var archive = new ZipArchive(stream, ZipArchiveMode.Read);
        return archive.Entries.Where(entry => entry.Name.Length > 0).Select(entry => entry.FullName).ToList();
    }

    /// <summary>Full path of a file below the folder, or null when the name points outside of it.</summary>
    private static string? ResolveInside(string folder, string name)
    {
        var root = Path.GetFullPath(folder).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        var path = Path.GetFullPath(Path.Combine(root, name));
        return path.StartsWith(root, StringComparison.OrdinalIgnoreCase) ? path : null;
    }

    private static Stream? OpenPayload()
    {
        var assembly = Assembly.GetExecutingAssembly();
        var name = assembly.GetManifestResourceNames().FirstOrDefault(n => n.EndsWith("app.zip", StringComparison.OrdinalIgnoreCase));
        return name == null ? null : assembly.GetManifestResourceStream(name);
    }

    private static void ExtractPayload(string targetDir, IProgress<(int percent, string message)>? progress)
    {
        using var stream = OpenPayload();

        if (stream != null)
        {
            using var archive = new ZipArchive(stream, ZipArchiveMode.Read);
            int total = archive.Entries.Count;
            int count = 0;

            foreach (var entry in archive.Entries)
            {
                count++;
                if (string.IsNullOrEmpty(entry.Name)) // Directory entry
                {
                    var dirPath = Path.Combine(targetDir, entry.FullName);
                    Directory.CreateDirectory(dirPath);
                    continue;
                }

                var fullPath = ResolveInside(targetDir, entry.FullName)
                    ?? throw new InvalidDataException($"The setup package contains an invalid path: {entry.FullName}");
                Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);
                entry.ExtractToFile(fullPath, overwrite: true);

                if (total > 0 && count % 5 == 0)
                {
                    int pct = 15 + (count * 55) / total;
                    progress?.Report((pct, $"Extracting: {entry.Name}"));
                }
            }
            WriteManifest(targetDir, archive.Entries.Where(entry => entry.Name.Length > 0).Select(entry => entry.FullName));
        }
        else
        {
            // Fallback for development if app.zip is not embedded: copy from published output
            var fallbackSources = new[]
            {
                Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, @"..\..\..\..\..\bin\Release\net8.0-windows\win-x64\publish")),
                Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, @"..\..\..\..\..\bin\Debug\net8.0-windows"))
            };

            foreach (var src in fallbackSources)
            {
                if (Directory.Exists(src) && File.Exists(Path.Combine(src, AppExecutableName)))
                {
                    CopyDirectory(src, targetDir);
                    WriteManifest(targetDir, Directory.GetFiles(src, "*", SearchOption.AllDirectories).Select(file => file.Substring(src.Length + 1)));
                    return;
                }
            }
            throw new InvalidOperationException("This setup file does not contain the application. Download it again.");
        }
    }

    private static void CopyDirectory(string sourceDir, string destinationDir)
    {
        Directory.CreateDirectory(destinationDir);
        foreach (var file in Directory.GetFiles(sourceDir))
        {
            var dest = Path.Combine(destinationDir, Path.GetFileName(file));
            File.Copy(file, dest, true);
        }
        foreach (var sub in Directory.GetDirectories(sourceDir))
        {
            var dest = Path.Combine(destinationDir, Path.GetFileName(sub));
            CopyDirectory(sub, dest);
        }
    }

    /// <summary>The running setup file. Works on .NET Framework, which has no Environment.ProcessPath.</summary>
    public static string? CurrentExecutable
    {
        get
        {
            using var process = Process.GetCurrentProcess();
            return process.MainModule?.FileName;
        }
    }

    private static void SetupUninstaller(string installDir)
    {
        try
        {
            // A release brings its own small uninstaller. Copying setup itself would store the whole app twice.
            if (ReadPayloadNames().Contains(UninstallerExecutableName, StringComparer.OrdinalIgnoreCase)) return;

            var currentExe = CurrentExecutable;
            if (!string.IsNullOrEmpty(currentExe) && File.Exists(currentExe))
            {
                var targetUninstaller = Path.Combine(installDir, UninstallerExecutableName);
                if (!string.Equals(currentExe, targetUninstaller, StringComparison.OrdinalIgnoreCase))
                {
                    File.Copy(currentExe, targetUninstaller, true);
                }
            }
        }
        catch { }
    }

    private static void SetStartupRunKey(string? targetExePath, bool enable)
    {
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run"); // A new Windows account has no such key yet.
            if (key != null)
            {
                if (enable && !string.IsNullOrEmpty(targetExePath))
                {
                    key.SetValue(AppId, $"\"{targetExePath}\"");
                }
                else
                {
                    key.DeleteValue(AppId, false);
                }
            }
        }
        catch { }
    }

    /// <summary>
    /// Changes one switch in the app's settings and leaves the rest as it is, or returns null when the text
    /// isn't a settings object. .NET Framework has no JSON library that setup could use without extra files.
    /// </summary>
    public static string? WithStartupPreference(string json, bool enabled)
    {
        var text = json.Trim();
        if (!text.StartsWith("{", StringComparison.Ordinal) || !text.EndsWith("}", StringComparison.Ordinal)) return null;

        var value = enabled ? "true" : "false";
        var existing = new Regex(@"(""StartWithWindows""\s*:\s*)(true|false|null)\b");
        if (existing.IsMatch(text)) return existing.Replace(text, "${1}" + value, 1);

        var rest = text.Substring(1).TrimStart();
        return "{\n  \"StartWithWindows\": " + value + (rest == "}" ? "\n}" : ",\n  " + rest);
    }

    private static void PersistStartupPreference(bool enabled)
    {
        var settingsPath = Path.Combine(GetUserDataPath(), "settings.json");
        var temporaryPath = settingsPath + ".setup.tmp";
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(settingsPath)!);
            var exists = File.Exists(settingsPath);
            if (WithStartupPreference(exists ? File.ReadAllText(settingsPath) : "{}", enabled) is not { } json) return;
            File.WriteAllText(temporaryPath, json);
            if (exists) File.Replace(temporaryPath, settingsPath, null);
            else File.Move(temporaryPath, settingsPath);
        }
        catch
        {
            try { if (File.Exists(temporaryPath)) File.Delete(temporaryPath); } catch { }
            // The Windows Run entry remains the effective setting if the JSON file can't be updated.
        }
    }

    private static void RegisterInAddRemovePrograms(string installDir, string exePath)
    {
        try
        {
            var uninstallerPath = Path.Combine(installDir, UninstallerExecutableName);
            using var key = Registry.CurrentUser.CreateSubKey($@"Software\Microsoft\Windows\CurrentVersion\Uninstall\{AppId}");
            if (key != null)
            {
                key.SetValue("DisplayName", AppName);
                key.SetValue("DisplayVersion", AppVersion);
                key.SetValue("Publisher", Publisher);
                key.SetValue("InstallLocation", installDir);
                key.SetValue("DisplayIcon", $"{exePath},0");
                key.SetValue("UninstallString", $"\"{uninstallerPath}\" --uninstall");
                key.SetValue("QuietUninstallString", $"\"{uninstallerPath}\" --uninstall /SILENT");
                key.SetValue("URLInfoAbout", RepositoryUrl);
                key.SetValue("NoModify", 1, RegistryValueKind.DWord);
                key.SetValue("NoRepair", 1, RegistryValueKind.DWord);
            }
        }
        catch { }
    }

    private static void UnregisterFromAddRemovePrograms()
    {
        try
        {
            Registry.CurrentUser.DeleteSubKeyTree($@"Software\Microsoft\Windows\CurrentVersion\Uninstall\{AppId}", false);
        }
        catch { }
    }
}

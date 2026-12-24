using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace KanbanCards.Services;

public static class ApplicationDataPaths
{
    private const string OverrideVariable = "KANBANCARDS_DATA_DIR";

    /// <summary>True for a side-by-side instance (development or tests) that must not touch the installed app's state.</summary>
    public static bool IsOverridden => !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(OverrideVariable));

    public static string DataDirectory
    {
        get
        {
            var overridePath = Environment.GetEnvironmentVariable(OverrideVariable);
            if (!string.IsNullOrWhiteSpace(overridePath))
                return Path.GetFullPath(overridePath);

            return Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "KanbanCards");
        }
    }

    public static string DatabasePath => Path.Combine(DataDirectory, "kanbancards.db");
    public static string BackupDirectory => Path.Combine(DataDirectory, "backups");

    /// <summary>Keeps instances with different data folders from treating each other as the same app.</summary>
    public static string InstanceSuffix => IsOverridden
        ? "_" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(DataDirectory.ToUpperInvariant())))[..12]
        : string.Empty;
}

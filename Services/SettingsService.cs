using System;
using System.IO;
using System.Text.Json;
using System.Threading;

namespace KanbanCards.Services;

public class AppSettings
{
    public const int MinEditorFontSize = 13;
    public const int MaxEditorFontSize = 22;

    public bool StartWithWindows { get; set; } = false;
    public bool LaunchMinimizedToTray { get; set; } = true;
    public bool ShowNotesOnDesktop { get; set; } = true;
    public bool EnableAnimations { get; set; } = true;
    public int AnimationSpeed { get; set; } = 50; // 0-100
    public string StackPosition { get; set; } = "Right";
    public bool AutoCheckForUpdates { get; set; } = true;
    public bool EnableReminders { get; set; } = true;
    public bool PlayReminderSound { get; set; } = true;
    public string ReminderSound { get; set; } = Services.ReminderSound.Default;
    public int EditorFontSize { get; set; } = 15;
    public bool CompactBoard { get; set; }
    public string? LastDismissedUpdateVersion { get; set; } = null;
    public DateTime? LastUpdateCheckTime { get; set; } = null;

    public AppSettings Clone() => (AppSettings)MemberwiseClone();

    /// <summary>Hand-edited or older files may hold values the UI cannot represent.</summary>
    internal AppSettings Normalize()
    {
        AnimationSpeed = Math.Clamp(AnimationSpeed, 0, 100);
        EditorFontSize = Math.Clamp(EditorFontSize, MinEditorFontSize, MaxEditorFontSize);
        ReminderSound = Services.ReminderSound.Normalize(ReminderSound);
        StackPosition = string.Equals(StackPosition, "Left", StringComparison.OrdinalIgnoreCase) ? "Left" : "Right";
        return this;
    }
}

public interface ISettingsService
{
    /// <summary>Returns a copy; changing it has no effect until it is saved.</summary>
    AppSettings LoadSettings();
    void SaveSettings(AppSettings settings);

    /// <summary>Changes only what <paramref name="change"/> touches, on top of the latest stored values.</summary>
    void UpdateSettings(Action<AppSettings> change)
    {
        var settings = LoadSettings();
        change(settings);
        SaveSettings(settings);
    }

    event Action? SettingsChanged;
}

public class SettingsService : ISettingsService
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };
    private readonly string _settingsFilePath;
    private readonly object _lock = new();
    private AppSettings? _cached;
    private (DateTime WrittenAt, long Length)? _cachedStamp;
    private bool _mainFileIsReadable;

    public event Action? SettingsChanged;

    public SettingsService() : this(Path.Join(
        ApplicationDataPaths.DataDirectory, "settings.json"))
    {
    }

    public SettingsService(string settingsFilePath)
    {
        _settingsFilePath = settingsFilePath;
    }

    public AppSettings LoadSettings()
    {
        lock (_lock) return Current().Clone();
    }

    public void SaveSettings(AppSettings settings)
    {
        lock (_lock)
        {
            Current(); // Refreshes whether the stored file is healthy enough to become the backup.
            Write(settings.Clone().Normalize());
        }
        SettingsChanged?.Invoke();
    }

    public void UpdateSettings(Action<AppSettings> change)
    {
        lock (_lock)
        {
            var settings = Current().Clone();
            change(settings);
            Write(settings.Normalize());
        }
        SettingsChanged?.Invoke();
    }

    private AppSettings Current()
    {
        var stamp = Stamp();
        if (_cached != null && stamp == _cachedStamp) return _cached;

        for (var attempt = 0; ; attempt++)
        {
            try
            {
                var fromFile = Read(_settingsFilePath);
                _mainFileIsReadable = fromFile != null;
                _cached = (fromFile ?? (stamp == null ? null : ReadBackup()) ?? new AppSettings()).Normalize();
                _cachedStamp = stamp;
                return _cached;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // A sync or antivirus tool can hold the file for a moment. That is not a reason to forget preferences.
                if (attempt < 3) { Thread.Sleep(30); continue; }
                AppLog.Write($"[SETTINGS] Could not read settings: {ex.Message}");
                _mainFileIsReadable = false;
                return _cached ?? (ReadBackup() ?? new AppSettings()).Normalize();
            }
        }
    }

    private void Write(AppSettings settings)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_settingsFilePath)!);
        var tempFile = _settingsFilePath + ".tmp";
        File.WriteAllText(tempFile, JsonSerializer.Serialize(settings, JsonOptions));

        // Only a readable file may replace the backup, or corruption would destroy both copies.
        if (_mainFileIsReadable && File.Exists(_settingsFilePath))
        {
            try { File.Copy(_settingsFilePath, _settingsFilePath + ".bak", overwrite: true); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                AppLog.Write($"[SETTINGS] Could not refresh the settings backup: {ex.Message}");
            }
        }

        File.Move(tempFile, _settingsFilePath, overwrite: true);
        _cached = settings;
        _cachedStamp = Stamp();
        _mainFileIsReadable = true;
    }

    private (DateTime, long)? Stamp()
    {
        var file = new FileInfo(_settingsFilePath);
        return file.Exists ? (file.LastWriteTimeUtc, file.Length) : null;
    }

    private AppSettings? ReadBackup()
    {
        try { return Read(_settingsFilePath + ".bak"); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>Returns null for a missing or damaged file; I/O problems are thrown because they may be temporary.</summary>
    private static AppSettings? Read(string path)
    {
        if (!File.Exists(path)) return null;
        try { return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(path)); }
        catch (JsonException) { return null; }
    }
}

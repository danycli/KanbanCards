using System;
using System.IO;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Input;
using KanbanCards.Services;

namespace KanbanCards.ViewModels;

public class SettingsViewModel : ViewModelBase
{
    private readonly ISettingsService _settingsService;
    private readonly IStartupService _startupService;
    private readonly IUpdateService _updateService;
    private readonly AppSettings _settings;
    private Action<AppSettings>? _pending;
    private CancellationTokenSource? _saveSoonCts;
    private string _saveError = string.Empty;
    private string _updateStatusText = string.Empty;
    private bool _isCheckingUpdates;

    public bool StartWithWindows
    {
        get => _settings.StartWithWindows;
        set
        {
            if (!Set(value, _settings.StartWithWindows, settings => settings.StartWithWindows = value)) return;
            _startupService.SetStartup(value);
        }
    }

    public bool LaunchMinimizedToTray
    {
        get => _settings.LaunchMinimizedToTray;
        set => Set(value, _settings.LaunchMinimizedToTray, settings => settings.LaunchMinimizedToTray = value);
    }

    public bool ShowNotesOnDesktop
    {
        get => _settings.ShowNotesOnDesktop;
        set => Set(value, _settings.ShowNotesOnDesktop, settings => settings.ShowNotesOnDesktop = value);
    }

    public bool EnableAnimations
    {
        get => _settings.EnableAnimations;
        set => Set(value, _settings.EnableAnimations, settings => settings.EnableAnimations = value);
    }

    public int AnimationSpeed
    {
        get => _settings.AnimationSpeed;
        set => SetSoon(Math.Clamp(value, 0, 100), _settings.AnimationSpeed, (settings, speed) => settings.AnimationSpeed = speed);
    }

    public int EditorFontSize
    {
        get => _settings.EditorFontSize;
        set => SetSoon(Math.Clamp(value, AppSettings.MinEditorFontSize, AppSettings.MaxEditorFontSize), _settings.EditorFontSize,
            (settings, size) => settings.EditorFontSize = size);
    }

    public bool IsStackPositionRight
    {
        get => _settings.StackPosition != "Left";
        set { if (value) SetStackPosition("Right"); }
    }

    public bool IsStackPositionLeft
    {
        get => _settings.StackPosition == "Left";
        set { if (value) SetStackPosition("Left"); }
    }

    public bool AutoCheckForUpdates
    {
        get => _settings.AutoCheckForUpdates;
        set => Set(value, _settings.AutoCheckForUpdates, settings => settings.AutoCheckForUpdates = value);
    }

    public bool EnableReminders
    {
        get => _settings.EnableReminders;
        set { if (Set(value, _settings.EnableReminders, settings => settings.EnableReminders = value)) OnPropertyChanged(nameof(CanChooseSound)); }
    }

    public bool PlayReminderSound
    {
        get => _settings.PlayReminderSound;
        set { if (Set(value, _settings.PlayReminderSound, settings => settings.PlayReminderSound = value)) OnPropertyChanged(nameof(CanChooseSound)); }
    }

    public bool CanChooseSound => EnableReminders && PlayReminderSound;
    public string[] ReminderSounds => Services.ReminderSound.Names;

    /// <summary>Choosing a sound plays it, because its name alone says little.</summary>
    public string ReminderSound
    {
        get => _settings.ReminderSound;
        set
        {
            if (value != null && Set(value, _settings.ReminderSound, settings => settings.ReminderSound = value)) Services.ReminderSound.Play(value);
        }
    }

    public ICommand PlaySoundCommand { get; }

    public bool CompactBoard
    {
        get => _settings.CompactBoard;
        set => Set(value, _settings.CompactBoard, settings => settings.CompactBoard = value);
    }

    public string SaveError { get => _saveError; private set => SetProperty(ref _saveError, value); }

    public string UpdateStatusText
    {
        get => _updateStatusText;
        set => SetProperty(ref _updateStatusText, value);
    }

    public bool IsCheckingUpdates
    {
        get => _isCheckingUpdates;
        set => SetProperty(ref _isCheckingUpdates, value);
    }

    public string AppVersion => $"v{_updateService.CurrentVersion}";

    public ICommand CheckForUpdatesCommand { get; }

    public SettingsViewModel(ISettingsService settingsService, IStartupService startupService, IUpdateService updateService)
    {
        _settingsService = settingsService;
        _startupService = startupService;
        _updateService = updateService;
        _settings = _settingsService.LoadSettings();

        PlaySoundCommand = new RelayCommand(_ => Services.ReminderSound.Play(ReminderSound));
        CheckForUpdatesCommand = new AsyncRelayCommand(async _ =>
        {
            if (IsCheckingUpdates) return;

            IsCheckingUpdates = true;
            UpdateStatusText = "Checking...";

            Models.UpdateInfo? result;
            try { result = await _updateService.CheckForUpdatesAsync(manual: true); }
            finally { IsCheckingUpdates = false; }

            if (result != null)
            {
                UpdateStatusText = $"Update Available: v{result.Version}";
                App.ShowUpdateNotice(_updateService, result);
            }
            else
            {
                UpdateStatusText = _updateService.StatusMessage ?? "You're on the latest version.";
                App.ShowUpToDateNotice(_updateService.CurrentVersion, _updateService.StatusMessage);
            }
        });
    }

    /// <summary>Writes a slider value that is still waiting for the user to stop moving it.</summary>
    public void Flush()
    {
        _saveSoonCts?.Cancel();
        _saveSoonCts = null;
        if (_pending == null) return;
        var pending = _pending;
        _pending = null;
        Store(pending);
    }

    private void SetStackPosition(string position)
    {
        if (!Set(position, _settings.StackPosition, settings => settings.StackPosition = position)) return;
        OnPropertyChanged(nameof(IsStackPositionLeft));
        OnPropertyChanged(nameof(IsStackPositionRight));
    }

    private bool Set<T>(T value, T current, Action<AppSettings> change, [CallerMemberName] string? propertyName = null)
    {
        if (Equals(value, current)) return false;
        change(_settings);
        Store(change);
        OnPropertyChanged(propertyName);
        return true;
    }

    /// <summary>A slider changes many times per second; only the value it settles on is written.</summary>
    private void SetSoon(int value, int current, Action<AppSettings, int> change, [CallerMemberName] string? propertyName = null)
    {
        if (value == current) return;
        change(_settings, value);
        OnPropertyChanged(propertyName);
        _pending += settings => change(settings, value);
        _saveSoonCts?.Cancel();
        _saveSoonCts = new CancellationTokenSource();
        _ = FlushSoonAsync(_saveSoonCts.Token);
    }

    private async Task FlushSoonAsync(CancellationToken token)
    {
        try { await Task.Delay(300, token); }
        catch (OperationCanceledException) { return; }
        Flush();
    }

    /// <summary>Changes only the edited preference, so values written elsewhere meanwhile are kept.</summary>
    private void Store(Action<AppSettings> change)
    {
        try
        {
            _settingsService.UpdateSettings(change);
            SaveError = string.Empty;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            AppLog.Write($"[SETTINGS] Could not save: {ex.Message}");
            SaveError = "This change could not be saved. Check that your disk is not full and try again.";
        }
    }
}

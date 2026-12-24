using KanbanCards.Models;
using KanbanCards.Views;
using System;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Threading;

namespace KanbanCards.Services;

public interface IReminderService
{
    void Start();
    void Stop();
}

/// <summary>
/// Shows due cards one at a time. A reminder stays on screen until it is answered, and only the answer is stored,
/// so one that was never seen (the app closed, the PC restarted) comes back on the next start.
/// </summary>
public sealed class ReminderService : IReminderService
{
    private readonly INoteService _notes;
    private readonly ISettingsService _settings;
    private readonly IFullScreenMonitorService? _fullScreenMonitor;
    private readonly IEditorService? _editor;
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(30) };
    private ReminderToast? _toast;
    private Note? _current;
    private bool _checking;
    private bool _isRunning;

    public ReminderService(INoteService notes, ISettingsService settings, IFullScreenMonitorService? fullScreenMonitor = null, IEditorService? editor = null)
    {
        _notes = notes;
        _settings = settings;
        _fullScreenMonitor = fullScreenMonitor;
        _editor = editor;
        _timer.Tick += (_, _) => _ = CheckAsync();
    }

    public void Start()
    {
        if (_isRunning) return;
        _isRunning = true;
        _notes.NotesChanged += CheckSoon;
        _settings.SettingsChanged += CheckSoon;
        if (_fullScreenMonitor != null) _fullScreenMonitor.FullScreenChanged += OnFullScreenChanged;
        _timer.Start();
        _ = CheckAsync();
    }

    public void Stop()
    {
        if (!_isRunning) return;
        _isRunning = false;
        _timer.Stop();
        _notes.NotesChanged -= CheckSoon;
        _settings.SettingsChanged -= CheckSoon;
        if (_fullScreenMonitor != null) _fullScreenMonitor.FullScreenChanged -= OnFullScreenChanged;
        _toast?.Close();
    }

    private void OnFullScreenChanged(object? sender, bool isFullScreen) => CheckSoon();
    private void CheckSoon() => UiThread.Post(() => _ = CheckAsync());

    private async Task CheckAsync()
    {
        if (_checking || !_isRunning) return;
        _checking = true;
        try
        {
            var allowed = _settings.LoadSettings().EnableReminders;
            var hidden = _fullScreenMonitor?.IsFullScreenActive == true;
            var now = DateTime.UtcNow;
            var due = allowed
                ? (await _notes.GetAllNotesAsync()).Where(note => ShouldShowReminder(note, now)).OrderBy(note => note.DueAt).ToList()
                : new();
            if (!_isRunning) return;

            // The card may have been finished, rescheduled or deleted while its reminder was on screen.
            if (_toast != null && due.All(note => note.Id != _current!.Id || note.DueAt != _current.DueAt)) _toast.Close();

            if (_toast != null)
            {
                if (hidden) _toast.Hide(); else if (!_toast.IsVisible) _toast.Show();
            }
            else if (!hidden && due.FirstOrDefault() is { } next)
            {
                ShowToast(next);
            }
        }
        catch (Exception ex) { AppLog.Write($"[REMINDER] Check failed: {ex.Message}"); }
        finally { _checking = false; }
    }

    private void ShowToast(Note note)
    {
        var toast = new ReminderToast(note);
        _toast = toast;
        _current = note;
        toast.Closed += async (_, _) =>
        {
            _toast = null;
            _current = null;
            if (toast.Answer == ReminderAnswer.None) return;
            try
            {
                var now = DateTime.UtcNow;
                await _notes.UpdateReminderStateAsync(note.Id, now, toast.Answer == ReminderAnswer.Snooze ? SnoozeEnd(now) : null);
                if (toast.Answer == ReminderAnswer.Open && await _notes.GetNoteAsync(note.Id) is { } latest)
                    _editor?.OpenEditor(latest, false);
            }
            catch (Exception ex) { AppLog.Write($"[REMINDER] Could not store the answer for card {note.Id}: {ex.Message}"); }
            CheckSoon();
        };
        ToastHost.Show(toast);
    }

    internal static bool ShouldShowReminder(Note note, DateTime utcNow) =>
        note.ReminderEnabled && !note.IsArchived && !note.IsDone && note.DueAt <= utcNow &&
        (note.ReminderSentAt == null || note.ReminderSnoozedUntil <= utcNow);

    internal static void Snooze(Note note, DateTime utcNow) => note.ReminderSnoozedUntil = SnoozeEnd(utcNow);

    private static DateTime SnoozeEnd(DateTime utcNow) => utcNow.AddMinutes(10);
}

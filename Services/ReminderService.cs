using KanbanCards.Models;
using KanbanCards.Views;
using System;
using System.Collections.Generic;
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
    private static readonly TimeSpan Pause = TimeSpan.FromSeconds(30);
    private readonly DispatcherTimer _timer = new() { Interval = Pause };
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
            var notes = allowed ? await _notes.GetAllNotesAsync() : new();
            var due = notes.Where(note => ShouldShowReminder(note, now)).OrderBy(note => note.DueAt).ToList();
            if (!_isRunning) return;
            _timer.Interval = NextCheck(notes, DateTime.UtcNow);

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
            if (toast.Answer == ReminderAnswer.None) { CheckSoon(); return; } // Its card changed; the next one may be waiting.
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
        var settings = _settings.LoadSettings();
        if (settings.PlayReminderSound) ReminderSound.Play(settings.ReminderSound);
    }

    /// <summary>The regular pause, or less when a reminder is due sooner, so it comes (and sounds) on the minute.</summary>
    internal static TimeSpan NextCheck(IEnumerable<Note> notes, DateTime utcNow)
    {
        var next = notes.Where(note => note.ReminderEnabled && !note.IsArchived && !note.IsDone)
            .Select(note => note.ReminderSentAt == null ? note.DueAt : note.ReminderSnoozedUntil)
            .Where(time => time > utcNow).Min();
        return next is { } time && time - utcNow < Pause ? time - utcNow + TimeSpan.FromMilliseconds(50) : Pause;
    }

    internal static bool ShouldShowReminder(Note note, DateTime utcNow) =>
        note.ReminderEnabled && !note.IsArchived && !note.IsDone && note.DueAt <= utcNow &&
        (note.ReminderSentAt == null || note.ReminderSnoozedUntil <= utcNow);

    internal static void Snooze(Note note, DateTime utcNow) => note.ReminderSnoozedUntil = SnoozeEnd(utcNow);

    private static DateTime SnoozeEnd(DateTime utcNow) => utcNow.AddMinutes(10);
}

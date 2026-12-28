using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Input;
using KanbanCards.Models;
using KanbanCards.Services;

namespace KanbanCards.ViewModels;

public enum DraftDecision { KeepEditing, Save, Discard }

public sealed record DueTimeOption(TimeSpan Time)
{
    public string Label => DateTime.Today.Add(Time).ToString("h:mm tt");
    public override string ToString() => Label;
}

/// <summary>
/// Edits a private copy of a card. An existing card is saved shortly after each change and again on close;
/// a new card is stored only when the user confirms it, so abandoned drafts never reach the board.
/// </summary>
public class NoteEditorViewModel : ViewModelBase, IDisposable
{
    internal const string TitleRequiredMessage = "Add a title before saving this card.";
    private const string SaveFailedMessage = "Could not save this card. Your text is still here; please try again.";
    private const int MaxTitleLength = 100;
    private static readonly TimeSpan AutosaveDelay = TimeSpan.FromMilliseconds(500);
    private static readonly TimeSpan DefaultDueTime = TimeSpan.FromHours(9);
    private static readonly DueTimeOption[] HalfHours =
        Enumerable.Range(0, 48).Select(slot => new DueTimeOption(TimeSpan.FromMinutes(slot * 30))).ToArray();

    private readonly INoteService _noteService;
    private readonly SemaphoreSlim _saveGate = new(1, 1);
    private readonly Note _note;
    private Note _saved;
    private bool _isNew;
    private bool _isDeleted;
    private bool _isDisposed;
    private bool _hasSavedOnce;
    private Note? _inFlight;
    private string _saveError = string.Empty;
    private string _saveStatus = string.Empty;
    private string _newChecklistItemText = string.Empty;
    private string _newTagText = string.Empty;
    private CancellationTokenSource? _autosaveCts;

    public Action? RequestClose { get; set; }

    /// <summary>Asked before a new card with content is closed without "Done". Without it, the draft is discarded.</summary>
    public Func<DraftDecision>? ConfirmDiscardDraft { get; set; }

    /// <summary>Asked before a stored card is deleted.</summary>
    public Func<bool>? ConfirmDelete { get; set; }

    public Note Note => _note;
    public bool IsNew => _isNew;

    /// <summary>True once the editor may go away: its content is stored, deleted or knowingly discarded.</summary>
    public bool IsCloseApproved { get; private set; }

    /// <summary>The card is gone from the board, or was a draft that nobody kept.</summary>
    public bool IsDeleted => _isDeleted;

    public string SaveError { get => _saveError; private set => SetProperty(ref _saveError, value); }
    public string SaveStatus { get => _saveStatus; private set => SetProperty(ref _saveStatus, value); }

    public string Title
    {
        get => _note.Title;
        set
        {
            if (_note.Title == value) return;
            _note.Title = value ?? string.Empty;
            if (!string.IsNullOrWhiteSpace(value)) SaveError = string.Empty;
            Changed();
        }
    }

    public string Description
    {
        get => _note.Description;
        set
        {
            if (_note.Description == value) return;
            _note.Description = value ?? string.Empty;
            Changed();
        }
    }

    public string Color
    {
        get => _note.Color;
        set
        {
            if (string.IsNullOrEmpty(value) || _note.Color == value) return;
            _note.Color = value;
            Changed();
        }
    }

    public int Priority
    {
        get => _note.Priority;
        set
        {
            if (_note.Priority == value || value is < 0 or > 2) return;
            _note.Priority = value;
            Changed();
        }
    }

    public NoteStatus[] StatusOptions { get; } = Enum.GetValues<NoteStatus>();

    /// <summary>The lane belongs to the board, so a stored card is moved there directly instead of with the text.</summary>
    public NoteStatus Status
    {
        get => _note.Status;
        set
        {
            if (_note.Status == value || !Enum.IsDefined(value)) return;
            var previous = _note.Status;
            _note.Status = value;
            OnPropertyChanged();
            if (!_isNew) _ = MoveAsync(value, previous);
        }
    }

    // ---- Due date and reminder ----

    public bool HasDueDate => _note.DueAt.HasValue;

    public DateTime? DueDate
    {
        get => LocalDue?.Date;
        set
        {
            if (value is not { } date) { SetDue(null); return; }
            if (LocalDue?.Date == date.Date) return;
            SetDue(date.Date + (LocalDue?.TimeOfDay ?? SuggestedTime(date.Date, DateTime.Now)));
        }
    }

    public DueTimeOption? DueTime
    {
        get => LocalDue is { } due ? new DueTimeOption(due.TimeOfDay) : null;
        set
        {
            if (value is null || LocalDue is not { } due || due.TimeOfDay == value.Time) return;
            SetDue(due.Date + value.Time);
        }
    }

    public IReadOnlyList<DueTimeOption> DueTimeOptions =>
        DueTime is { } current && !HalfHours.Contains(current)
            ? HalfHours.Append(current).OrderBy(option => option.Time).ToArray()
            : HalfHours;

    public bool ReminderEnabled
    {
        get => _note.ReminderEnabled;
        set
        {
            if (value && !HasDueDate) value = false;
            if (_note.ReminderEnabled == value) return;
            _note.ReminderEnabled = value;
            Changed();
            OnPropertyChanged(nameof(DueHint));
        }
    }

    public string DueHint => !HasDueDate ? string.Empty
        : _note.IsOverdue ? $"Overdue since {_note.DueInSentence}"
        : ReminderEnabled ? $"Reminder {_note.DueLabel}"
        : $"Due {_note.DueLabel}";

    public bool IsOverdue => _note.IsOverdue;

    private DateTime? LocalDue => _note.DueAt?.ToLocalTime();

    // ---- Tags and checklist ----

    public ObservableCollection<string> Tags { get; } = new();

    /// <summary>A comma finishes a tag while typing; whatever follows stays in the box.</summary>
    public string NewTagText
    {
        get => _newTagText;
        set
        {
            var text = value ?? string.Empty;
            var lastSeparator = text.LastIndexOfAny(new[] { ',', ';', '\n' });
            if (lastSeparator >= 0)
            {
                AddTags(text[..lastSeparator]);
                text = text[(lastSeparator + 1)..].TrimStart();
            }
            SetProperty(ref _newTagText, text);
            if (lastSeparator >= 0) OnPropertyChanged();
        }
    }

    public ObservableCollection<ChecklistItemViewModel> ChecklistItems { get; } = new();
    public string NewChecklistItemText { get => _newChecklistItemText; set => SetProperty(ref _newChecklistItemText, value ?? string.Empty); }
    public bool CanAddChecklistItem => ChecklistItems.Count < NoteContent.MaxChecklistSteps;
    public int ChecklistDoneCount => ChecklistItems.Count(item => item.IsDone);
    public bool HasChecklist => ChecklistItems.Count > 0;
    public double ChecklistProgress => HasChecklist ? 100.0 * ChecklistDoneCount / ChecklistItems.Count : 0;
    public string ChecklistSummary => !CanAddChecklistItem
        ? $"{ChecklistDoneCount} of {ChecklistItems.Count} · limit reached"
        : HasChecklist ? $"{ChecklistDoneCount} of {ChecklistItems.Count}" : string.Empty;

    public double EditorFontSize { get; }
    public double TitleFontSize => EditorFontSize + 5;

    public ICommand AddTagCommand { get; }
    public ICommand RemoveTagCommand { get; }
    public ICommand AddChecklistItemCommand { get; }
    public ICommand RemoveChecklistItemCommand { get; }
    public ICommand ClearDueDateCommand { get; }
    public ICommand OkCommand { get; }
    public ICommand DeleteCommand { get; }
    public ICommand CloseCommand { get; }

    public NoteEditorViewModel(INoteService noteService, Note note, bool isNew, ISettingsService? settingsService = null)
    {
        _noteService = noteService;
        _note = note.Clone();
        _saved = note.Clone();
        _isNew = isNew;
        EditorFontSize = Math.Clamp(settingsService?.LoadSettings().EditorFontSize ?? 15, AppSettings.MinEditorFontSize, AppSettings.MaxEditorFontSize);
        LoadLists();

        AddTagCommand = new RelayCommand(_ => CommitPendingTag());
        RemoveTagCommand = new RelayCommand(tag =>
        {
            if (tag is string text && Tags.Remove(text)) StoreTags();
        });
        AddChecklistItemCommand = new RelayCommand(_ => CommitPendingStep());
        RemoveChecklistItemCommand = new RelayCommand(item =>
        {
            if (item is not ChecklistItemViewModel row || !ChecklistItems.Remove(row)) return;
            row.PropertyChanged -= ChecklistItemChanged;
            StoreChecklist();
        });
        ClearDueDateCommand = new RelayCommand(_ => SetDue(null));
        OkCommand = new AsyncRelayCommand(_ => SaveAndCloseAsync());
        CloseCommand = new AsyncRelayCommand(async _ => { if (await TryApproveCloseAsync()) RequestClose?.Invoke(); });
        DeleteCommand = new AsyncRelayCommand(_ => DeleteAsync(), _ => SaveError = "Could not delete this card. Please try again.");

        _noteService.NoteDeleted += OnNoteDeleted;
        _noteService.NotesChanged += OnNotesChanged;
    }

    /// <summary>True for an untouched new card, which can be replaced or closed without asking.</summary>
    public bool IsPristineDraft => _isNew && !HasPendingInput && _note.HasSameEditableContent(_saved);

    public bool HasContent => HasPendingInput || new[] { _note.Title, _note.Description }.Any(text => !string.IsNullOrWhiteSpace(text)) ||
                              Tags.Count > 0 || ChecklistItems.Any(item => !string.IsNullOrWhiteSpace(item.Text));

    private bool HasPendingInput => !string.IsNullOrWhiteSpace(_newTagText) || !string.IsNullOrWhiteSpace(_newChecklistItemText);

    /// <summary>Puts a template or captured text into a new card that is still untouched.</summary>
    public void LoadDraft(Note draft)
    {
        if (!IsPristineDraft) return;
        _note.CopyFrom(draft);
        _saved = draft.Clone();
        LoadLists();
        OnPropertyChanged(string.Empty);
    }

    /// <summary>Saves everything still pending. Returns false when the card cannot be saved as it is.</summary>
    public async Task<bool> FlushAutosaveAsync()
    {
        CancelAutosave();
        await _saveGate.WaitAsync();
        try
        {
            do
            {
                if (_isDeleted) return true;
                CommitPendingTag();
                CommitPendingStep();
                CancelAutosave();
                if (!EnsureTitle())
                {
                    if (_isNew) return true; // Nothing was written, so there is nothing to keep.
                    SaveError = TitleRequiredMessage;
                    return false;
                }
                if (!await StoreAsync()) return false;
            } while (!_note.HasSameEditableContent(_saved)); // Typed while the save was running.
            return true;
        }
        finally { _saveGate.Release(); }
    }

    /// <summary>
    /// Last chance to keep text when Windows or the app is shutting down and nothing can be awaited any more.
    /// An edited draft is stored as a card, because there is no time left to ask.
    /// </summary>
    public void SaveBeforeShutdown()
    {
        CancelAutosave();
        if (_isDeleted || IsCloseApproved || _isDisposed) return;
        CommitPendingTag();
        CommitPendingStep();
        CancelAutosave();
        if (_note.HasSameEditableContent(_saved) || !EnsureTitle()) return;

        var snapshot = _note.Clone();
        if (_inFlight != null && (_isNew || snapshot.HasSameEditableContent(_inFlight))) return;
        try
        {
            var save = Task.Run(() => _isNew ? _noteService.CreateNoteAsync(snapshot) : _noteService.UpdateNoteAsync(snapshot));
            if (save.Wait(TimeSpan.FromSeconds(5))) IsCloseApproved = true;
            else AppLog.Write("[EDITOR] Saving before shutdown timed out.");
        }
        catch (AggregateException ex)
        {
            AppLog.Write($"[EDITOR] Saving before shutdown failed: {ex.GetBaseException().Message}");
        }
    }

    /// <summary>Saves, or asks about, whatever closing would lose. Returns whether the editor may close.</summary>
    public async Task<bool> TryApproveCloseAsync()
    {
        if (IsCloseApproved) return true;

        if (_isNew && _inFlight == null)
        {
            if (!IsPristineDraft && HasContent)
            {
                switch (ConfirmDiscardDraft?.Invoke() ?? DraftDecision.Discard)
                {
                    case DraftDecision.KeepEditing: return false;
                    case DraftDecision.Save when !await FlushAutosaveAsync(): return false;
                }
            }
        }
        else if (!await FlushAutosaveAsync())
        {
            return false;
        }

        return IsCloseApproved = true;
    }

    public void Dispose()
    {
        if (_isDisposed) return;
        _isDisposed = true;
        CancelAutosave();
        _noteService.NoteDeleted -= OnNoteDeleted;
        _noteService.NotesChanged -= OnNotesChanged;
    }

    private async Task SaveAndCloseAsync()
    {
        if (!await FlushAutosaveAsync()) return;
        IsCloseApproved = true;
        RequestClose?.Invoke();
    }

    private async Task DeleteAsync()
    {
        if (_isNew)
        {
            if (await TryApproveCloseAsync()) RequestClose?.Invoke();
            return;
        }
        if (ConfirmDelete?.Invoke() == false) return;

        CancelAutosave();
        await _noteService.DeleteNoteAsync(_note.Id);
        CloseAsDeleted();
    }

    private void OnNoteDeleted(int id)
    {
        if (!_isNew && id == _note.Id) UiThread.Post(CloseAsDeleted);
    }

    private void CloseAsDeleted()
    {
        if (_isDeleted || _isDisposed) return;
        _isDeleted = true;
        IsCloseApproved = true;
        CancelAutosave();
        RequestClose?.Invoke();
    }

    /// <summary>Follows lane changes made on the board while this editor is open.</summary>
    private void OnNotesChanged()
    {
        if (!_isNew) UiThread.Post(() => _ = RefreshStatusAsync());
    }

    private async Task RefreshStatusAsync()
    {
        try
        {
            if (_isDisposed || await _noteService.GetNoteAsync(_note.Id) is not { } stored || stored.Status == _note.Status) return;
            _note.Status = stored.Status;
            OnPropertyChanged(nameof(Status));
        }
        catch (Exception ex) { AppLog.Write($"[EDITOR] Could not refresh card {_note.Id}: {ex.Message}"); }
    }

    private async Task MoveAsync(NoteStatus status, NoteStatus previous)
    {
        try { await _noteService.UpdateNoteStatusAsync(_note.Id, status); }
        catch (Exception ex)
        {
            AppLog.Write($"[EDITOR] Could not move card {_note.Id}: {ex.Message}");
            _note.Status = previous;
            OnPropertyChanged(nameof(Status));
            SaveError = "Could not move this card. Please try again.";
        }
    }

    /// <summary>Marks the card as edited: refreshes the changed binding and schedules an autosave.</summary>
    private void Changed([System.Runtime.CompilerServices.CallerMemberName] string? propertyName = null)
    {
        OnPropertyChanged(propertyName);
        _ = AutosaveAsync();
    }

    private async Task AutosaveAsync()
    {
        CancelAutosave();
        if (_isNew || _isDeleted || _isDisposed) return;

        var cts = _autosaveCts = new CancellationTokenSource();
        try { await Task.Delay(AutosaveDelay, cts.Token); }
        catch (OperationCanceledException) { return; }

        await _saveGate.WaitAsync();
        try
        {
            // A blank title usually means the user is retyping it; closing asks for one if it stays blank.
            if (cts.IsCancellationRequested || _isDeleted || string.IsNullOrWhiteSpace(_note.Title)) return;
            await StoreAsync();
        }
        finally { _saveGate.Release(); }
    }

    private void CancelAutosave()
    {
        _autosaveCts?.Cancel();
        _autosaveCts?.Dispose();
        _autosaveCts = null;
    }

    /// <summary>Writes the current content once. Callers hold the save gate, so a new card is never created twice.</summary>
    private async Task<bool> StoreAsync()
    {
        var snapshot = _note.Clone();
        if (!_isNew && snapshot.HasSameEditableContent(_saved))
        {
            SaveError = string.Empty;
            return true;
        }

        _inFlight = snapshot;
        SaveStatus = "Saving…";
        try
        {
            if (_isNew)
            {
                var created = await _noteService.CreateNoteAsync(snapshot);
                _note.Id = created.Id;
                _isNew = false;
                OnPropertyChanged(nameof(IsNew));
            }
            else
            {
                await _noteService.UpdateNoteAsync(snapshot);
            }
            _saved = snapshot.Clone();
            _hasSavedOnce = true;
            SaveError = string.Empty;
            SaveStatus = "Saved";
            return true;
        }
        catch (Exception ex)
        {
            AppLog.Write($"[EDITOR] Failed to save card: {ex.Message}");
            SaveStatus = _hasSavedOnce ? "Not saved" : string.Empty;
            SaveError = SaveFailedMessage;
            return false;
        }
        finally { _inFlight = null; }
    }

    /// <summary>A card needs a title on the board. Without one, the first line of what was written becomes the title.</summary>
    private bool EnsureTitle()
    {
        if (!string.IsNullOrWhiteSpace(_note.Title)) return true;

        var lines = _note.Description.Replace("\r\n", "\n").Split('\n');
        var first = Array.FindIndex(lines, line => !string.IsNullOrWhiteSpace(line));
        if (first >= 0)
        {
            var line = lines[first].Trim();
            _note.Title = Shorten(line);
            if (_note.Title == line)
            {
                _note.Description = string.Join(Environment.NewLine, lines.Skip(first + 1)).TrimStart('\r', '\n');
                OnPropertyChanged(nameof(Description));
            }
        }
        else if (ChecklistItems.FirstOrDefault(item => !string.IsNullOrWhiteSpace(item.Text)) is { } step)
        {
            _note.Title = Shorten(step.Text.Trim());
        }
        else
        {
            return false;
        }
        OnPropertyChanged(nameof(Title));
        return true;
    }

    private static string Shorten(string line)
    {
        if (line.Length <= MaxTitleLength) return line;
        var cut = line.LastIndexOf(' ', MaxTitleLength - 2);
        return line[..(cut > MaxTitleLength / 2 ? cut : MaxTitleLength - 1)] + "…";
    }

    private void SetDue(DateTime? local)
    {
        var due = local is { } value ? DateTime.SpecifyKind(value, DateTimeKind.Local).ToUniversalTime() : (DateTime?)null;
        if (_note.DueAt == due) return;
        // Whoever adds a due date wants to hear about it; the box right below it turns that off again.
        if (_note.DueAt is null && due > DateTime.UtcNow) _note.ReminderEnabled = true;
        _note.DueAt = due;
        if (due is null) _note.ReminderEnabled = false;
        foreach (var name in new[] { nameof(DueDate), nameof(DueTimeOptions), nameof(DueTime), nameof(HasDueDate), nameof(ReminderEnabled), nameof(DueHint), nameof(IsOverdue) })
            OnPropertyChanged(name);
        _ = AutosaveAsync();
    }

    /// <summary>Nine in the morning, unless that has already passed today: then the next full hour.</summary>
    internal static TimeSpan SuggestedTime(DateTime date, DateTime now)
    {
        if (date.Date != now.Date || now.TimeOfDay < DefaultDueTime) return DefaultDueTime;
        return now.Hour >= 23 ? new TimeSpan(23, 59, 0) : TimeSpan.FromHours(now.Hour + 1);
    }

    private void LoadLists()
    {
        Tags.Clear();
        foreach (var tag in NoteContent.ReadTags(_note.TagsJson)) Tags.Add(tag);

        foreach (var item in ChecklistItems) item.PropertyChanged -= ChecklistItemChanged;
        ChecklistItems.Clear();
        foreach (var step in NoteContent.ReadChecklist(_note.ChecklistJson)) AddStep(step);
    }

    private void CommitPendingTag()
    {
        var text = _newTagText;
        if (string.IsNullOrWhiteSpace(text)) return;
        SetProperty(ref _newTagText, string.Empty, nameof(NewTagText));
        AddTags(text);
    }

    private void AddTags(string text)
    {
        var tags = NoteContent.NormalizeTags(Tags.Concat(NoteContent.ParseTags(text)));
        if (tags.Length == Tags.Count) return;
        foreach (var tag in tags.Skip(Tags.Count)) Tags.Add(tag);
        StoreTags();
    }

    private void StoreTags()
    {
        _note.TagsJson = NoteContent.WriteStrings(Tags);
        Changed(nameof(Note));
    }

    private void CommitPendingStep()
    {
        var text = _newChecklistItemText.Trim();
        if (text.Length == 0 || !CanAddChecklistItem) return;
        NewChecklistItemText = string.Empty;
        AddStep(new ChecklistStep(text, false));
        StoreChecklist();
    }

    private void AddStep(ChecklistStep step)
    {
        var item = new ChecklistItemViewModel { Text = step.Text, IsDone = step.IsDone };
        item.PropertyChanged += ChecklistItemChanged;
        ChecklistItems.Add(item);
    }

    private void ChecklistItemChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(ChecklistItemViewModel.Text) or nameof(ChecklistItemViewModel.IsDone)) StoreChecklist();
    }

    private void StoreChecklist()
    {
        _note.ChecklistJson = NoteContent.WriteChecklist(ChecklistItems
            .Where(item => !string.IsNullOrWhiteSpace(item.Text))
            .Select(item => new ChecklistStep(item.Text, item.IsDone)));
        foreach (var name in new[] { nameof(HasChecklist), nameof(CanAddChecklistItem), nameof(ChecklistProgress), nameof(ChecklistSummary), nameof(ChecklistDoneCount) })
            OnPropertyChanged(name);
        Changed(nameof(Note));
    }
}

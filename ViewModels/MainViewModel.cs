using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Input;
using System.Windows;
using KanbanCards.Models;
using KanbanCards.Services;

namespace KanbanCards.ViewModels;

public class MainViewModel : ViewModelBase
{
    private readonly INoteService _noteService;
    private readonly IEditorService _editorService;
    private readonly NoteDataTransferService _transferService;
    private readonly ISettingsService? _settingsService;
    private string _searchText = string.Empty;
    private int _totalNotesCount = 0;
    private bool _isArchiveView;
    private bool _isDataMenuOpen;
    private int _priorityFilter = -1;
    private int _dueFilter;
    private string _message = string.Empty;
    private CancellationTokenSource? _searchCts;
    private readonly SemaphoreSlim _loadSemaphore = new(1, 1);
    private int _loadsRequested;
    private int _loadsServed;

    // One live instance per card: every lane, the search result and the selection share it across reloads.
    private Dictionary<int, Note> _notesById = new();

    public ObservableCollection<Note> FilteredNotes { get; } = new();
    public ObservableCollection<Note> InboxNotes { get; } = new();
    public ObservableCollection<Note> NextNotes { get; } = new();
    public ObservableCollection<Note> DoingNotes { get; } = new();
    public ObservableCollection<Note> DoneNotes { get; } = new();
    public NoteStatus[] StatusOptions { get; } = Enum.GetValues<NoteStatus>();
    public bool CanReorder => string.IsNullOrWhiteSpace(SearchText) && PriorityFilter < 0 && DueFilter == 0 && !IsArchiveView;
    public bool IsArchiveView { get => _isArchiveView; set { if (SetProperty(ref _isArchiveView, value)) OnFilterChanged(); } }
    public int PriorityFilter { get => _priorityFilter; set { if (SetProperty(ref _priorityFilter, value)) OnFilterChanged(); } }
    public int DueFilter { get => _dueFilter; set { if (SetProperty(ref _dueFilter, value)) OnFilterChanged(); } }
    public bool HasActiveFilters => PriorityFilter >= 0 || DueFilter > 0 || HasSearchText;

    /// <summary>A problem the user should know about, shown above the lanes until the next successful action.</summary>
    public string Message { get => _message; private set { if (SetProperty(ref _message, value)) OnPropertyChanged(nameof(HasMessage)); } }
    public bool HasMessage => Message.Length > 0;
    public string ArchiveButtonText => IsArchiveView ? "Board" : "Archive";
    public bool IsDataMenuOpen { get => _isDataMenuOpen; set => SetProperty(ref _isDataMenuOpen, value); }
    public bool CompactBoard => _settingsService?.LoadSettings().CompactBoard ?? false;
    public Thickness CardContentMargin => CompactBoard ? new Thickness(8, 8, 8, 7) : new Thickness(12, 12, 12, 10);
    public string ReorderHint => CanReorder
        ? "Drag a card to move it  ·  Ctrl+↑/↓ reorders the selected card"
        : HasActiveFilters
            ? "Clear filters to rearrange cards"
            : "Restore a card to move it on the board";


    public bool IsEmpty => FilteredNotes.Count == 0 && string.IsNullOrWhiteSpace(SearchText);
    public bool IsSearchEmpty => FilteredNotes.Count == 0 && !string.IsNullOrWhiteSpace(SearchText);
    public bool HasSearchText => !string.IsNullOrEmpty(SearchText);
    public string EmptyTitle => HasSearchText ? "No cards match" : IsArchiveView ? "Archive is empty" : PriorityFilter >= 0 || DueFilter > 0 ? "No cards in this view" : "No cards yet";
    public string EmptyMessage => HasSearchText ? "Try another keyword or clear your search" : IsArchiveView ? "Archived cards stay here until you restore them" : PriorityFilter >= 0 || DueFilter > 0 ? "Adjust a filter to see more cards" : "Press Ctrl+N to add your first card";

    public string NoteCountText
    {
        get
        {
            if (_totalNotesCount == 0) return "0 cards";
            if (!string.IsNullOrWhiteSpace(SearchText) || PriorityFilter >= 0 || DueFilter > 0)
                return $"{FilteredNotes.Count} of {_totalNotesCount}";
            return _totalNotesCount == 1 ? "1 card" : $"{_totalNotesCount} cards";
        }
    }

    public string SearchText
    {
        get => _searchText;
        set
        {
            if (SetProperty(ref _searchText, value))
            {
                OnPropertyChanged(nameof(HasSearchText));
                NotifyFilterState();
                _searchCts?.Cancel();
                _searchCts?.Dispose();
                _searchCts = new CancellationTokenSource();
                _ = SearchSoonAsync(_searchCts.Token);
            }
        }
    }

    private async Task SearchSoonAsync(CancellationToken token)
    {
        try { await Task.Delay(180, token); }
        catch (OperationCanceledException) { return; }
        await LoadNotesAsync();
    }

    private void OnFilterChanged()
    {
        NotifyFilterState();
        _ = LoadNotesAsync();
    }

    private void NotifyFilterState()
    {
        foreach (var name in new[] { nameof(ArchiveButtonText), nameof(CanReorder), nameof(ReorderHint), nameof(HasActiveFilters), nameof(EmptyTitle), nameof(EmptyMessage) })
            OnPropertyChanged(name);
    }

    public ICommand LoadNotesCommand { get; }
    public ICommand AddNoteCommand { get; }
    public ICommand EditNoteCommand { get; }
    public ICommand DeleteNoteCommand { get; }
    public ICommand ClearSearchCommand { get; }
    public ICommand ClearFiltersCommand { get; }
    public ICommand TogglePinCommand { get; }
    public ICommand ToggleArchiveViewCommand { get; }
    public ICommand ToggleArchiveCommand { get; }
    public ICommand CreateTemplateCommand { get; }
    public ICommand ToggleDataMenuCommand { get; }

    public MainViewModel(INoteService noteService, IEditorService editorService, ISettingsService? settingsService = null)
    {
        _noteService = noteService;
        _editorService = editorService;
        _transferService = new NoteDataTransferService(noteService);
        _settingsService = settingsService;
        if (_settingsService != null) _settingsService.SettingsChanged += () => UiThread.Post(() =>
        {
            OnPropertyChanged(nameof(CardContentMargin));
            OnPropertyChanged(nameof(CompactBoard));
        });

        LoadNotesCommand = new AsyncRelayCommand(_ => LoadNotesAsync());
        AddNoteCommand = new RelayCommand(_ => AddNote());
        EditNoteCommand = new RelayCommand(note => { if (note is Note n) _editorService.OpenEditor(n, false); });
        DeleteNoteCommand = new AsyncRelayCommand(async note =>
        {
            if (note is Note n)
            {
                await _noteService.DeleteNoteAsync(n.Id);
            }
        }, _ => Message = "Could not delete the card. Please try again.");
        ClearSearchCommand = new RelayCommand(_ =>
        {
            _searchCts?.Cancel();
            _searchCts?.Dispose();
            _searchCts = null;
            SearchText = string.Empty;
            _ = LoadNotesAsync();
        });
        ClearFiltersCommand = new RelayCommand(_ =>
        {
            PriorityFilter = -1;
            DueFilter = 0;
            if (HasSearchText) ClearSearchCommand.Execute(null);
        });
        TogglePinCommand = new AsyncRelayCommand(async note =>
        {
            if (note is Note n)
                await TogglePinAsync(n);
        }, _ => Message = "Could not change the pin. Please try again.");
        ToggleArchiveViewCommand = new RelayCommand(_ => IsArchiveView = !IsArchiveView);
        ToggleArchiveCommand = new AsyncRelayCommand(async value =>
        {
            if (value is Note note)
                await _noteService.UpdateNoteArchiveAsync(note.Id, !note.IsArchived);
            await LoadNotesAsync();
        }, _ => Message = "Could not update the archive. Please try again.");
        CreateTemplateCommand = new RelayCommand(template => CreateFromTemplate(template?.ToString() ?? "idea"));
        ToggleDataMenuCommand = new RelayCommand(_ => IsDataMenuOpen = !IsDataMenuOpen);

        FilteredNotes.CollectionChanged += (s, e) =>
        {
            OnPropertyChanged(nameof(IsEmpty));
            OnPropertyChanged(nameof(IsSearchEmpty));
            OnPropertyChanged(nameof(NoteCountText));
            OnPropertyChanged(nameof(EmptyTitle));
            OnPropertyChanged(nameof(EmptyMessage));
        };


        _noteService.NotesChanged += () =>
        {
            if (Application.Current != null) UiThread.Post(() => _ = LoadNotesAsync());
        };

        _ = LoadNotesAsync();
    }

    /// <summary>
    /// Refreshes the board. Requests that arrive while a load is running are served together by the next one,
    /// so a move that raises several change events does not reload the board several times.
    /// </summary>
    public async Task LoadNotesAsync()
    {
        var request = Interlocked.Increment(ref _loadsRequested);
        await _loadSemaphore.WaitAsync();
        try
        {
            if (_loadsServed >= request) return;
            _loadsServed = Volatile.Read(ref _loadsRequested);
            ShowNotes(await _noteService.GetAllNotesAsync());
            Message = string.Empty;
        }
        catch (Exception ex)
        {
            AppLog.Write($"[BOARD] Could not load cards: {ex.Message}");
            Message = "Could not load your cards. They are still stored; reopen the board to try again.";
        }
        finally
        {
            _loadSemaphore.Release();
        }
    }

    /// <summary>Refreshes labels that depend on the clock, such as "Today" and overdue markers.</summary>
    public void RefreshTimeLabels()
    {
        foreach (var note in _notesById.Values) note.NotifyAllChanged();
    }

    private void ShowNotes(List<Note> loaded)
    {
        var allNotes = Canonicalize(loaded);
        _totalNotesCount = allNotes.Count(note => note.IsArchived == IsArchiveView);

        var terms = SearchText.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        var filtered = allNotes.Where(note =>
            note.IsArchived == IsArchiveView &&
            (PriorityFilter < 0 || note.Priority == PriorityFilter) &&
            MatchesDueFilter(note) &&
            Matches(note, terms)).ToList();

        // Reconciled in place, so filtering or moving a card doesn't rebuild every lane.
        Reconcile(FilteredNotes, filtered);
        foreach (var status in StatusOptions)
            Reconcile(LaneFor(status), filtered.Where(note => note.Status == status).ToList());

        OnPropertyChanged(nameof(IsEmpty));
        OnPropertyChanged(nameof(IsSearchEmpty));
        OnPropertyChanged(nameof(NoteCountText));
    }

    private List<Note> Canonicalize(List<Note> loaded)
    {
        var next = new Dictionary<int, Note>(loaded.Count);
        var result = new List<Note>(loaded.Count);
        foreach (var fresh in loaded)
        {
            var note = fresh;
            if (_notesById.TryGetValue(fresh.Id, out var known) && !ReferenceEquals(known, fresh))
            {
                if (!known.HasSameData(fresh)) known.CopyFrom(fresh);
                note = known;
            }
            next[note.Id] = note;
            result.Add(note);
        }
        _notesById = next;
        return result;
    }

    private bool MatchesDueFilter(Note note)
    {
        if (DueFilter == 0) return true;
        if (note.DueAt?.ToLocalTime().Date is not { } due) return false;
        return DueFilter switch
        {
            1 => due == DateTime.Today,
            2 => due > DateTime.Today && due <= DateTime.Today.AddDays(7),
            3 => note.IsOverdue,
            _ => true
        };
    }

    /// <summary>Every word has to appear somewhere on the card: title, text, tags or checklist.</summary>
    private static bool Matches(Note note, string[] terms)
    {
        if (terms.Length == 0) return true;
        var tags = NoteContent.ReadTags(note.TagsJson);
        var steps = NoteContent.ReadChecklist(note.ChecklistJson);
        return terms.All(term =>
            Has(note.Title, term) || Has(note.Description, term) ||
            tags.Any(tag => Has(tag, term.TrimStart('#'))) || steps.Any(step => Has(step.Text, term)));

        static bool Has(string? text, string term) => term.Length > 0 && text?.Contains(term, StringComparison.OrdinalIgnoreCase) == true;
    }

    private ObservableCollection<Note> LaneFor(NoteStatus status) => status switch
    {
        NoteStatus.Next => NextNotes,
        NoteStatus.Doing => DoingNotes,
        NoteStatus.Done => DoneNotes,
        _ => InboxNotes
    };

    public Task MoveNoteToStatusAsync(Note note, NoteStatus status) =>
        note == null || !Enum.IsDefined(status) || note.Status == status
            ? Task.CompletedTask
            : ChangeAsync(() => _noteService.UpdateNoteStatusAsync(note.Id, status));

    public Task TogglePinAsync(Note note) =>
        note == null ? Task.CompletedTask : ChangeAsync(() => _noteService.UpdateNotePinAsync(note.Id, !note.IsPinned));

    /// <summary>Puts a card into a lane, in front of <paramref name="beforeNoteId"/> or at the end.</summary>
    public Task MoveNoteToLaneAsync(Note note, NoteStatus status, int? beforeNoteId = null)
    {
        if (note == null || !Enum.IsDefined(status) || !CanReorder || beforeNoteId == note.Id)
            return Task.CompletedTask;

        var order = LaneFor(status).Where(item => item.Id != note.Id).Select(item => item.Id).ToList();
        var index = beforeNoteId is { } before ? order.IndexOf(before) : -1;
        order.Insert(index < 0 ? order.Count : index, note.Id);
        return ChangeAsync(() => _noteService.MoveNoteAsync(note.Id, status, order));
    }

    /// <summary>Moves a card one place up or down. Pinned cards stay above the others, so the two groups never mix.</summary>
    public Task MoveNoteInLaneAsync(Note note, int offset)
    {
        if (note == null || offset == 0 || !CanReorder) return Task.CompletedTask;

        var lane = LaneFor(note.Status).ToList();
        var index = lane.FindIndex(item => item.Id == note.Id);
        var target = index + Math.Sign(offset);
        if (index < 0 || target < 0 || target >= lane.Count || lane[target].IsPinned != note.IsPinned) return Task.CompletedTask;

        (lane[index], lane[target]) = (lane[target], lane[index]);
        return ChangeAsync(() => _noteService.ReorderNotesAsync(note.Status, lane.Select(item => item.Id).ToList()));
    }

    /// <summary>Applies a change and shows the stored result, also after a failure so the board never lies.</summary>
    private async Task ChangeAsync(Func<Task> change)
    {
        var failed = false;
        try { await change(); }
        catch (Exception ex)
        {
            AppLog.Write($"[BOARD] Change failed: {ex.Message}");
            failed = true;
        }
        await LoadNotesAsync();
        if (failed) Message = "Could not move the card. The board shows the last saved state.";
    }

    private static void Reconcile(ObservableCollection<Note> current, IReadOnlyList<Note> target)
    {
        var wanted = target.ToHashSet();
        for (var i = current.Count - 1; i >= 0; i--)
        {
            if (!wanted.Contains(current[i])) current.RemoveAt(i);
        }

        for (var i = 0; i < target.Count; i++)
        {
            if (i < current.Count && ReferenceEquals(current[i], target[i])) continue;
            var existing = current.IndexOf(target[i]);
            if (existing >= 0) current.Move(existing, i);
            else current.Insert(i, target[i]);
        }
    }

    private void AddNote()
    {
        _editorService.OpenEditor(new Note(), true);
    }

    public Task ExportJsonAsync(string path) => _transferService.ExportJsonAsync(path);
    public Task ExportMarkdownAsync(string path) => _transferService.ExportMarkdownAsync(path);
    public Task<NoteImportPreview> PreviewImportAsync(string path) => _transferService.PreviewImportAsync(path);
    public async Task<int> ImportJsonAsync(string path)
    {
        var count = await _transferService.ImportJsonAsync(path);
        await LoadNotesAsync();
        return count;
    }

    private void CreateFromTemplate(string template)
    {
        _editorService.OpenEditor(NoteTemplateFactory.Create(template), true);
    }
}

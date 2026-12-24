using KanbanCards.Models;
using KanbanCards.Services;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Input;
using System.Windows;

namespace KanbanCards.ViewModels;

public class NoteItem : ViewModelBase
{
    private Note _note = null!;
    public Note Note
    {
        get => _note;
        set { _note = value; OnPropertyChanged(); }
    }

    private int _slotIndex;
    public int SlotIndex
    {
        get => _slotIndex;
        set { _slotIndex = value; OnPropertyChanged(); }
    }

    private double _titleCanvasLeft;
    public double TitleCanvasLeft
    {
        get => _titleCanvasLeft;
        set { _titleCanvasLeft = value; OnPropertyChanged(); }
    }

    private double _titleMaxWidth = 230;
    public double TitleMaxWidth
    {
        get => _titleMaxWidth;
        set { _titleMaxWidth = value; OnPropertyChanged(); }
    }

    private int _zIndex;
    public int ZIndex
    {
        get => _zIndex;
        set { _zIndex = value; OnPropertyChanged(); }
    }

    private System.Windows.Thickness _collapsedMargin;
    public System.Windows.Thickness CollapsedMargin
    {
        get => _collapsedMargin;
        set { _collapsedMargin = value; OnPropertyChanged(); }
    }

    private System.Windows.Thickness _expandedMargin;
    public System.Windows.Thickness ExpandedMargin
    {
        get => _expandedMargin;
        set { _expandedMargin = value; OnPropertyChanged(); }
    }
}

public class EdgeStackViewModel : ViewModelBase
{
    private const int MaxVisible = 10;
    private readonly INoteService _noteService;
    private readonly IEditorService _editorService;
    private readonly ISettingsService _settingsService;
    private IReadOnlyList<Note> _allNotes = Array.Empty<Note>();
    private string _stackPosition = "Right";
    
    public ObservableCollection<NoteItem> VisibleNotes { get; } = new();

    /// <summary>Raised after cards were added, removed or re-slotted, so the window can place them again.</summary>
    public event Action? StackChanged;

    private bool _isExpanded;
    public bool IsExpanded
    {
        get => _isExpanded;
        set => SetProperty(ref _isExpanded, value);
    }

    private int _scrollOffset = 0;
    public int ScrollOffset => _scrollOffset;

    public bool ShowAddButton => !_allNotes.Any();

    public bool IsLeft => _stackPosition == "Left";
    public HorizontalAlignment StackAlignment => IsLeft ? HorizontalAlignment.Left : HorizontalAlignment.Right;
    public CornerRadius NoteCornerRadius => IsLeft ? new CornerRadius(0, 12, 12, 0) : new CornerRadius(12, 0, 0, 12);
    public Thickness NoteBorderThickness => IsLeft ? new Thickness(0, 1, 1, 1) : new Thickness(1, 1, 0, 1);
    public Point RenderTransformOrigin => IsLeft ? new Point(0, 0.5) : new Point(1, 0.5);
    public HorizontalAlignment PlusHorizontalAlignment => IsLeft ? HorizontalAlignment.Right : HorizontalAlignment.Left;
    public Thickness CollapsedAddMargin
    {
        get
        {
            int count = VisibleNotes.Count;
            int offset = count > 0 ? (48 - (count * 4)) : 48;
            return IsLeft
                ? new Thickness(-(280 - offset), 2, 0, 0)
                : new Thickness(0, 2, -(280 - offset), 0);
        }
    }

    public Thickness ExpandedAddMargin
    {
        get
        {
            int count = VisibleNotes.Count;
            int offset = count > 0 ? (280 - (count * 16)) : 280;
            return IsLeft
                ? new Thickness(-(280 - offset), 2, 0, 0)
                : new Thickness(0, 2, -(280 - offset), 0);
        }
    }

    public ICommand AddNoteCommand { get; }
    public ICommand EditNoteCommand { get; }

    public EdgeStackViewModel(INoteService noteService, IEditorService editorService, ISettingsService settingsService)
    {
        _noteService = noteService;
        _editorService = editorService;
        _settingsService = settingsService;
        _stackPosition = _settingsService.LoadSettings().StackPosition;

        AddNoteCommand = new RelayCommand(_ => AddNote());
        EditNoteCommand = new RelayCommand(obj => {
            if (obj is Note note) _editorService.OpenEditor(note, false);
        });
        
        _noteService.NotesChanged += () =>
        {
            if (Application.Current != null) UiThread.Post(() => _ = LoadNotesAsync());
        };

        _ = LoadNotesAsync();
    }

    public void ApplySettings(string stackPosition)
    {
        if (_stackPosition == stackPosition) return;
        _stackPosition = stackPosition;
        OnPropertyChanged(nameof(IsLeft));
        OnPropertyChanged(nameof(StackAlignment));
        OnPropertyChanged(nameof(NoteCornerRadius));
        OnPropertyChanged(nameof(NoteBorderThickness));
        OnPropertyChanged(nameof(RenderTransformOrigin));
        OnPropertyChanged(nameof(PlusHorizontalAlignment));
        UpdateVisibleNotes();
    }

    public async Task LoadNotesAsync()
    {
        try
        {
            _allNotes = (await _noteService.GetAllNotesAsync()).Where(note => !note.IsDone && !note.IsArchived).ToList();
        }
        catch (Exception ex)
        {
            AppLog.Write($"[EDGE STACK] Could not load cards: {ex.Message}");
            return; // Keep showing what is there.
        }
        _scrollOffset = Math.Clamp(_scrollOffset, 0, Math.Max(0, _allNotes.Count - MaxVisible));
        UpdateVisibleNotes();
    }

    public bool Scroll(int delta)
    {
        if (_allNotes.Count <= MaxVisible) return false;
        
        int oldOffset = _scrollOffset;
        _scrollOffset += delta;
        if (_scrollOffset < 0) _scrollOffset = 0;
        if (_scrollOffset > _allNotes.Count - MaxVisible) _scrollOffset = _allNotes.Count - MaxVisible;
        
        if (_scrollOffset == oldOffset) return false;
        UpdateVisibleNotes();
        return true;
    }

    public bool ResetScroll()
    {
        if (_scrollOffset == 0) return false;
        _scrollOffset = 0;
        UpdateVisibleNotes();
        return true;
    }

    private Thickness GetCollapsedMargin(int index) =>
        IsLeft
            ? new Thickness(-(280 - (48 - (index * 4))), 2, 0, 0)
            : new Thickness(0, 2, -(280 - (48 - (index * 4))), 0);

    private Thickness GetExpandedMargin(int index) =>
        IsLeft
            ? new Thickness(-(280 - (280 - (index * 16))), 2, 0, 0)
            : new Thickness(0, 2, -(280 - (280 - (index * 16))), 0);

    private double GetTitleCanvasLeft(int index) => IsLeft ? 20 + index * 16 : 16;

    private double GetTitleMaxWidth(int index) => IsLeft ? 260 - index * 16 : 264 - index * 16;

    private void UpdateVisibleNotes()
    {
        var toShow = _allNotes.Skip(_scrollOffset).Take(MaxVisible).ToList();

        // Slots are reused, so an open stack stays open while cards come and go.
        while (VisibleNotes.Count > toShow.Count) VisibleNotes.RemoveAt(VisibleNotes.Count - 1);
        for (var i = 0; i < toShow.Count; i++)
        {
            var item = i < VisibleNotes.Count ? VisibleNotes[i] : new NoteItem();
            item.Note = toShow[i];
            item.SlotIndex = i;
            item.ZIndex = 100 - i; // Upper cards overlap lower ones.
            item.TitleCanvasLeft = GetTitleCanvasLeft(i);
            item.TitleMaxWidth = GetTitleMaxWidth(i);
            item.CollapsedMargin = GetCollapsedMargin(i);
            item.ExpandedMargin = GetExpandedMargin(i);
            if (i == VisibleNotes.Count) VisibleNotes.Add(item);
        }

        OnPropertyChanged(nameof(CollapsedAddMargin));
        OnPropertyChanged(nameof(ExpandedAddMargin));
        OnPropertyChanged(nameof(ShowAddButton));
        OnPropertyChanged(nameof(ScrollOffset));
        OnPropertyChanged(nameof(HiddenCountText));
        StackChanged?.Invoke();
    }

    /// <summary>Tells how many cards the ten slots leave out.</summary>
    public string HiddenCountText => _allNotes.Count > MaxVisible ? $"{_allNotes.Count - MaxVisible} more, scroll to see" : string.Empty;

    private void AddNote()
    {
        _editorService.OpenEditor(new Note(), true);
    }
}

using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Input;
using KanbanCards.Models;
using KanbanCards.Services;

namespace KanbanCards.ViewModels;

public sealed record TrayTemplate(string Name, ICommand Command);

/// <summary>What the panel above the tray icon shows and starts.</summary>
public sealed class TrayMenuViewModel : ViewModelBase
{
    private readonly ISettingsService _settings;
    private string _summary = "Your board";

    /// <summary>Raised before a command does its work, so the panel is out of the way.</summary>
    public event Action? Chosen;

    public ICommand NewCardCommand { get; }
    public ICommand OpenBoardCommand { get; }
    public ICommand CaptureCommand { get; }
    public ICommand SettingsCommand { get; }
    public ICommand UpdateCommand { get; }
    public ICommand ExitCommand { get; }
    public IReadOnlyList<TrayTemplate> Templates { get; }
    public string Version { get; }

    public string Summary { get => _summary; private set => SetProperty(ref _summary, value); }

    public bool ShowNotesOnDesktop
    {
        get => _settings.LoadSettings().ShowNotesOnDesktop;
        set { _settings.UpdateSettings(settings => settings.ShowNotesOnDesktop = value); OnPropertyChanged(); }
    }

    public bool PlayReminderSound
    {
        get => _settings.LoadSettings().PlayReminderSound;
        set { _settings.UpdateSettings(settings => settings.PlayReminderSound = value); OnPropertyChanged(); }
    }

    public TrayMenuViewModel(ISettingsService settings, string version, Action newCard, Action openBoard, Action capture,
        Action openSettings, Action checkForUpdates, Action exit, Action<string> newFromTemplate)
    {
        _settings = settings;
        Version = $"v{version}";
        NewCardCommand = Command(newCard);
        OpenBoardCommand = Command(openBoard);
        CaptureCommand = Command(capture);
        SettingsCommand = Command(openSettings);
        UpdateCommand = Command(checkForUpdates);
        ExitCommand = Command(exit);
        Templates = NoteTemplateFactory.Templates.Select(template => new TrayTemplate(template.Name, Command(() => newFromTemplate(template.Id)))).ToArray();
    }

    private RelayCommand Command(Action action) => new(_ => { Chosen?.Invoke(); action(); });

    public void Summarize(IEnumerable<Note> notes)
    {
        var open = notes.Where(note => !note.IsArchived && !note.IsDone).ToList();
        var overdue = open.Count(note => note.IsOverdue);
        var today = open.Count(note => note.IsDueToday && !note.IsOverdue);
        Summary = string.Join(" · ", new[]
        {
            open.Count switch { 0 => "Nothing open", 1 => "1 open card", _ => $"{open.Count} open cards" },
            overdue > 0 ? $"{overdue} overdue" : string.Empty,
            today > 0 ? $"{today} due today" : string.Empty
        }.Where(part => part.Length > 0));
    }
}

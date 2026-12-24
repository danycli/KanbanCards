using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using KanbanCards.Data;
using KanbanCards.Models;
using KanbanCards.Services;
using KanbanCards.Setup.Services;
using KanbanCards.ViewModels;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace KanbanCards.Tests;

/// <summary>A real SQLite database in a temporary folder.</summary>
public sealed class TemporaryStore : IDbContextFactory<KanbanCardsDbContext>, IDisposable
{
    private readonly DbContextOptions<KanbanCardsDbContext> _options;
    public string Folder { get; } = Path.Combine(Path.GetTempPath(), "KanbanCardsTests", Guid.NewGuid().ToString("N"));
    public string DatabasePath => Path.Combine(Folder, "kanbancards.db");
    public NoteService Notes { get; }

    public TemporaryStore()
    {
        Directory.CreateDirectory(Folder);
        _options = new DbContextOptionsBuilder<KanbanCardsDbContext>()
            .UseSqlite(new SqliteConnectionStringBuilder { DataSource = DatabasePath, Pooling = false }.ToString()).Options;
        using var context = CreateDbContext();
        context.Database.Migrate();
        Notes = new NoteService(this);
    }

    public KanbanCardsDbContext CreateDbContext() => new(_options);
    public void Dispose() => Directory.Delete(Folder, recursive: true);
}

public sealed class NoteStorageTests : IDisposable
{
    private readonly TemporaryStore _store = new();
    private NoteService Notes => _store.Notes;
    public void Dispose() => _store.Dispose();

    private async Task<int> AddAsync(string title, NoteStatus status = NoteStatus.Inbox) =>
        (await Notes.CreateNoteAsync(new Note { Title = title, Status = status })).Id;

    private async Task<string[]> LaneAsync(NoteStatus status) =>
        (await Notes.GetAllNotesAsync()).Where(note => note.Status == status).Select(note => note.Title).ToArray();

    [Fact]
    public async Task NewAndMovedCards_GoToTheTopOfTheirLane()
    {
        await AddAsync("first");
        await AddAsync("second");
        var doing = await AddAsync("third", NoteStatus.Doing);
        Assert.Equal(new[] { "second", "first" }, await LaneAsync(NoteStatus.Inbox));

        await Notes.UpdateNoteStatusAsync(doing, NoteStatus.Inbox);
        Assert.Equal(new[] { "third", "second", "first" }, await LaneAsync(NoteStatus.Inbox));
    }

    [Fact]
    public async Task MoveNote_ChangesLaneAndOrderWithASingleNotification()
    {
        var a = await AddAsync("a");
        var b = await AddAsync("b", NoteStatus.Doing);
        var c = await AddAsync("c", NoteStatus.Doing);
        var notifications = 0;
        Notes.NotesChanged += () => notifications++;

        await Notes.MoveNoteAsync(a, NoteStatus.Doing, new[] { c, a, b });

        Assert.Equal(new[] { "c", "a", "b" }, await LaneAsync(NoteStatus.Doing));
        Assert.Equal(1, notifications);
    }

    [Fact]
    public async Task UnchangedSave_DoesNotTouchTheCardOrNotify()
    {
        var id = await AddAsync("same");
        var before = (await Notes.GetNoteAsync(id))!;
        var notifications = 0;
        Notes.NotesChanged += () => notifications++;

        await Notes.UpdateNoteAsync(before.Clone());

        Assert.Equal(before.UpdatedAt, (await Notes.GetNoteAsync(id))!.UpdatedAt);
        Assert.Equal(0, notifications);
    }

    [Fact]
    public async Task ReschedulingACard_MakesItsReminderFireAgain()
    {
        var note = await Notes.CreateNoteAsync(new Note { Title = "r", DueAt = DateTime.UtcNow.AddHours(-1), ReminderEnabled = true });
        Assert.True(ReminderService.ShouldShowReminder((await Notes.GetNoteAsync(note.Id))!, DateTime.UtcNow));

        await Notes.UpdateReminderStateAsync(note.Id, DateTime.UtcNow, null);
        var answered = (await Notes.GetNoteAsync(note.Id))!;
        Assert.False(ReminderService.ShouldShowReminder(answered, DateTime.UtcNow));

        answered.DueAt = DateTime.UtcNow.AddMinutes(-1);
        await Notes.UpdateNoteAsync(answered);
        Assert.True(ReminderService.ShouldShowReminder((await Notes.GetNoteAsync(note.Id))!, DateTime.UtcNow));
    }

    [Fact]
    public async Task SnoozedReminder_ReturnsAfterTheSnooze_AndDoneCardsStaySilent()
    {
        var now = DateTime.UtcNow;
        var note = await Notes.CreateNoteAsync(new Note { Title = "r", DueAt = now.AddHours(-1), ReminderEnabled = true });
        await Notes.UpdateReminderStateAsync(note.Id, now, now.AddMinutes(10));
        var snoozed = (await Notes.GetNoteAsync(note.Id))!;
        Assert.False(ReminderService.ShouldShowReminder(snoozed, now.AddMinutes(9)));
        Assert.True(ReminderService.ShouldShowReminder(snoozed, now.AddMinutes(11)));

        snoozed.Status = NoteStatus.Done;
        Assert.False(ReminderService.ShouldShowReminder(snoozed, now.AddMinutes(11)));
    }

    [Fact]
    public async Task DueTimes_KeepTheirUtcKindInTheDatabase()
    {
        var due = new DateTime(2027, 3, 1, 9, 0, 0, DateTimeKind.Local);
        var note = await Notes.CreateNoteAsync(new Note { Title = "t", DueAt = due.ToUniversalTime() });
        var stored = (await Notes.GetNoteAsync(note.Id))!.DueAt!.Value;
        Assert.Equal(DateTimeKind.Utc, stored.Kind);
        Assert.Equal(due, stored.ToLocalTime());
    }

    [Fact]
    public async Task ParallelChanges_AllArrive()
    {
        await Task.WhenAll(Enumerable.Range(0, 40).Select(i => Notes.CreateNoteAsync(new Note { Title = $"n{i}" })));
        var notes = await Notes.GetAllNotesAsync();
        Assert.Equal(40, notes.Count);
        Assert.Equal(40, notes.Select(note => note.SortOrder).Distinct().Count());
    }

    [Fact]
    public async Task DailyBackup_IsMadeOncePerDay_AndCanBeRestored()
    {
        await AddAsync("keep me");
        Assert.NotNull(DatabaseBackupService.CreateDailyBackup(_store.DatabasePath));
        Assert.Null(DatabaseBackupService.CreateDailyBackup(_store.DatabasePath));

        await Notes.DeleteNoteAsync((await Notes.GetAllNotesAsync()).Single().Id);
        DatabaseBackupService.RestoreLatestBackup(_store.DatabasePath);
        Assert.Equal("keep me", (await Notes.GetAllNotesAsync()).Single().Title);
    }
}

public sealed class EditorStateTests : IDisposable
{
    private readonly TemporaryStore _store = new();
    private NoteService Notes => _store.Notes;
    public void Dispose() => _store.Dispose();

    [Fact]
    public async Task Typing_DoesNotChangeTheBoardsCopyUntilSaved()
    {
        var note = await Notes.CreateNoteAsync(new Note { Title = "old" });
        using var editor = new NoteEditorViewModel(Notes, note, false);
        editor.Title = "new";
        Assert.Equal("old", note.Title);
        Assert.True(await editor.FlushAutosaveAsync());
        Assert.Equal("new", (await Notes.GetNoteAsync(note.Id))!.Title);
    }

    [Fact]
    public async Task Autosave_StoresTextWithoutAnyClick()
    {
        var note = await Notes.CreateNoteAsync(new Note { Title = "t" });
        using var editor = new NoteEditorViewModel(Notes, note, false);
        editor.Description = "typed";
        for (var i = 0; i < 50 && (await Notes.GetNoteAsync(note.Id))!.Description != "typed"; i++) await Task.Delay(100);
        Assert.Equal("typed", (await Notes.GetNoteAsync(note.Id))!.Description);
    }

    [Theory]
    [InlineData(DraftDecision.KeepEditing, false, 0)]
    [InlineData(DraftDecision.Discard, true, 0)]
    [InlineData(DraftDecision.Save, true, 1)]
    public async Task ClosingAnUnsavedDraft_FollowsTheAnswer(DraftDecision answer, bool closes, int stored)
    {
        using var editor = new NoteEditorViewModel(Notes, new Note(), true) { ConfirmDiscardDraft = () => answer };
        editor.Description = "Buy milk\nand eggs";
        Assert.Equal(closes, await editor.TryApproveCloseAsync());
        var notes = await Notes.GetAllNotesAsync();
        Assert.Equal(stored, notes.Count);
        if (stored == 1) Assert.Equal("Buy milk", notes[0].Title);
    }

    [Fact]
    public async Task ClosingAnUntouchedDraft_NeverAsks()
    {
        using var editor = new NoteEditorViewModel(Notes, new Note(), true) { ConfirmDiscardDraft = () => throw new InvalidOperationException("asked") };
        Assert.True(await editor.TryApproveCloseAsync());
    }

    [Fact]
    public async Task HalfTypedTagAndStep_AreSavedToo()
    {
        var note = await Notes.CreateNoteAsync(new Note { Title = "t" });
        using var editor = new NoteEditorViewModel(Notes, note, false);
        editor.NewTagText = "#home, garden,";
        editor.NewTagText = "later";
        editor.NewChecklistItemText = "water the plants";
        await editor.FlushAutosaveAsync();

        var stored = (await Notes.GetNoteAsync(note.Id))!;
        Assert.Equal(new[] { "home", "garden", "later" }, NoteContent.ReadTags(stored.TagsJson));
        Assert.Equal("water the plants", Assert.Single(NoteContent.ReadChecklist(stored.ChecklistJson)).Text);
    }

    [Fact]
    public async Task Shutdown_KeepsPendingEditsAndDrafts()
    {
        var note = await Notes.CreateNoteAsync(new Note { Title = "t" });
        using var editor = new NoteEditorViewModel(Notes, note, false);
        editor.Description = "last words";
        editor.SaveBeforeShutdown();
        using var draft = new NoteEditorViewModel(Notes, new Note(), true);
        draft.Title = "draft";
        draft.SaveBeforeShutdown();

        var stored = await Notes.GetAllNotesAsync();
        Assert.Equal("last words", stored.Single(n => n.Id == note.Id).Description);
        Assert.Contains(stored, n => n.Title == "draft");
    }

    [Fact]
    public async Task CardDeletedElsewhere_ClosesItsEditorAndIsNotRecreated()
    {
        var note = await Notes.CreateNoteAsync(new Note { Title = "t" });
        using var editor = new NoteEditorViewModel(Notes, note, false);
        var closed = false;
        editor.RequestClose += () => closed = true;
        editor.Description = "unsaved";
        await Notes.DeleteNoteAsync(note.Id);
        for (var i = 0; i < 20 && !closed; i++) await Task.Delay(50);
        Assert.True(closed);
        Assert.True(await editor.FlushAutosaveAsync());
        Assert.Empty(await Notes.GetAllNotesAsync());
    }

    [Fact]
    public async Task Reminder_NeedsADueDate_AndClearingTheDateTurnsItOff()
    {
        var note = await Notes.CreateNoteAsync(new Note { Title = "t" });
        using var editor = new NoteEditorViewModel(Notes, note, false);
        editor.ReminderEnabled = true;
        Assert.False(editor.ReminderEnabled);
        editor.DueDate = DateTime.Today.AddDays(1);
        editor.ReminderEnabled = true;
        Assert.True(editor.ReminderEnabled);
        editor.ClearDueDateCommand.Execute(null);
        await editor.FlushAutosaveAsync();
        var stored = (await Notes.GetNoteAsync(note.Id))!;
        Assert.Null(stored.DueAt);
        Assert.False(stored.ReminderEnabled);
    }
}

public sealed class BoardStateTests
{
    private static async Task<(MainViewModel Board, MockNoteService Notes)> BoardAsync(params Note[] notes)
    {
        var service = new MockNoteService();
        service.SetNotes(notes);
        var board = new MainViewModel(service, new MockEditorService());
        await board.LoadNotesAsync();
        return (board, service);
    }

    private static int[] Ids(IEnumerable<Note> notes) => notes.Select(note => note.Id).ToArray();

    [Theory]
    [InlineData("milk", new[] { 1 })]
    [InlineData("  MILK   shop ", new[] { 1 })]
    [InlineData("#errands", new[] { 1 })]
    [InlineData("eggs", new[] { 1 })]
    [InlineData("milk report", new int[0])]
    [InlineData("done", new int[0])] // Nothing on the cards says it; the storage format must not match.
    public async Task Search_LooksAtTextTagsAndSteps(string text, int[] expected)
    {
        var (board, _) = await BoardAsync(
            new Note { Id = 1, Title = "Shopping", Description = "Milk", TagsJson = "[\"errands\"]", ChecklistJson = "[\"[x] eggs\"]" },
            new Note { Id = 2, Title = "Report" });
        board.SearchText = text;
        await board.LoadNotesAsync();
        Assert.Equal(expected, Ids(board.FilteredNotes));
    }

    [Fact]
    public async Task OverdueFilter_LeavesOutFinishedCards()
    {
        var due = DateTime.UtcNow.AddDays(-2);
        var (board, _) = await BoardAsync(
            new Note { Id = 1, Title = "open", DueAt = due },
            new Note { Id = 2, Title = "finished", DueAt = due, Status = NoteStatus.Done });
        board.DueFilter = 3;
        await board.LoadNotesAsync();
        Assert.Equal(new[] { 1 }, Ids(board.FilteredNotes));
    }

    [Fact]
    public async Task Reordering_NeverMixesPinnedAndUnpinnedCards()
    {
        var (board, _) = await BoardAsync(
            new Note { Id = 1, Title = "pinned", IsPinned = true, SortOrder = 0 },
            new Note { Id = 2, Title = "b", SortOrder = 1 },
            new Note { Id = 3, Title = "c", SortOrder = 2 });
        await board.MoveNoteInLaneAsync(board.InboxNotes[1], -1);
        Assert.Equal(new[] { 1, 2, 3 }, Ids(board.InboxNotes));
        await board.MoveNoteInLaneAsync(board.InboxNotes[1], 1);
        Assert.Equal(new[] { 1, 3, 2 }, Ids(board.InboxNotes));
    }

    [Fact]
    public async Task MovedCard_IsTheSameObjectInItsNewLane()
    {
        var (board, _) = await BoardAsync(new Note { Id = 1, Title = "a" }, new Note { Id = 2, Title = "b", Status = NoteStatus.Doing });
        var card = board.InboxNotes[0];
        await board.MoveNoteToLaneAsync(card, NoteStatus.Doing, 2);
        Assert.Empty(board.InboxNotes);
        Assert.Same(card, board.DoingNotes[0]);
        Assert.Equal(new[] { 1, 2 }, Ids(board.DoingNotes));
    }
}

public sealed class SettingsStateTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "KanbanCardsTests", Guid.NewGuid().ToString("N"));
    public SettingsStateTests() => Directory.CreateDirectory(_folder);
    public void Dispose() => Directory.Delete(_folder, true);

    private sealed class NoStartup : IStartupService
    {
        public int Calls;
        public void SetStartup(bool enable) => Calls++;
    }

    [Fact]
    public void OpenSettings_DoNotOverwriteValuesChangedElsewhere()
    {
        ISettingsService service = new MockSettingsService();
        var viewModel = new SettingsViewModel(service, new NoStartup(), new UpdateService(service));
        service.UpdateSettings(settings => settings.StackPosition = "Left");
        viewModel.CompactBoard = true;
        Assert.Equal("Left", service.LoadSettings().StackPosition);
        Assert.True(service.LoadSettings().CompactBoard);
    }

    [Fact]
    public void Slider_IsWrittenOnce_AndNeverTouchesStartup()
    {
        ISettingsService service = new MockSettingsService();
        var startup = new NoStartup();
        var viewModel = new SettingsViewModel(service, startup, new UpdateService(service));
        var writes = 0;
        service.SettingsChanged += () => writes++;
        for (var speed = 51; speed <= 80; speed++) viewModel.AnimationSpeed = speed;
        viewModel.Flush();
        Assert.Equal(80, service.LoadSettings().AnimationSpeed);
        Assert.Equal(1, writes);
        Assert.Equal(0, startup.Calls);
    }

    [Fact]
    public void Uninstall_LeavesFilesItDidNotInstall()
    {
        void Write(string name) { var path = Path.Combine(_folder, name); Directory.CreateDirectory(Path.GetDirectoryName(path)!); File.WriteAllText(path, "x"); }
        var outside = _folder + "-outside.txt";
        File.WriteAllText(outside, "x");
        Write("KanbanCards.exe"); Write(@"runtimes\win\a.dll"); Write("my-thesis.docx"); Write(@"photos\cat.jpg");
        InstallerEngine.WriteManifest(_folder, new[] { "KanbanCards.exe", "runtimes/win/a.dll", @"..\" + Path.GetFileName(outside) });
        try
        {
            InstallerEngine.RemoveInstalledFiles(_folder);
            Assert.False(File.Exists(Path.Combine(_folder, "KanbanCards.exe")));
            Assert.False(Directory.Exists(Path.Combine(_folder, "runtimes")));
            Assert.True(File.Exists(Path.Combine(_folder, "my-thesis.docx")));
            Assert.True(File.Exists(Path.Combine(_folder, "photos", "cat.jpg")));
            Assert.True(File.Exists(outside));
        }
        finally { File.Delete(outside); }
    }
}

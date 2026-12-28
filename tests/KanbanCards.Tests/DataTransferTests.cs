using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using KanbanCards.Models;
using KanbanCards.Services;
using KanbanCards.ViewModels;
using Xunit;

namespace KanbanCards.Tests;

/// <summary>Export and import against real databases and real files.</summary>
public sealed class DataTransferTests : IDisposable
{
    private readonly TemporaryStore _source = new();
    private readonly TemporaryStore _target = new();
    private string File(string name) => Path.Combine(_source.Folder, name);
    public void Dispose() { _source.Dispose(); _target.Dispose(); }

    [Fact]
    public async Task Json_BringsEveryCardAndEveryFieldToAnotherComputer()
    {
        var due = new DateTime(2027, 3, 4, 15, 30, 0, DateTimeKind.Utc);
        await _source.Notes.CreateNoteAsync(new Note
        {
            Title = "Everything \"quoted\" ✨ 計画", Description = "one\r\ntwo\n\nthree", Color = "#CE93D8", Status = NoteStatus.Doing, Priority = 2,
            DueAt = due, ReminderEnabled = true, IsPinned = true, TagsJson = "[\"work\"]", ChecklistJson = "[\"[x] a\",\"[ ] b\"]"
        });
        var archived = await _source.Notes.CreateNoteAsync(new Note { Title = "Put away", Status = NoteStatus.Done });
        await _source.Notes.UpdateNoteArchiveAsync(archived.Id, true);
        // The same card twice is allowed on a board, so it has to survive the trip as well.
        await _source.Notes.CreateNoteAsync(new Note { Title = "Groceries" });
        await _source.Notes.CreateNoteAsync(new Note { Title = "Groceries" });

        await new NoteDataTransferService(_source.Notes).ExportJsonAsync(File("cards.json"));
        var transfer = new NoteDataTransferService(_target.Notes);
        Assert.Equal((4, 0), (await transfer.PreviewImportAsync(File("cards.json"))) is var preview ? (preview.NewNotes, preview.Duplicates) : default);
        Assert.Equal(4, await transfer.ImportJsonAsync(File("cards.json")));

        var before = await _source.Notes.GetAllNotesAsync();
        var after = await _target.Notes.GetAllNotesAsync();
        Assert.Equal(before.Select(note => note.Title), after.Select(note => note.Title));
        foreach (var (left, right) in before.Zip(after))
        {
            Assert.True(left.HasSameEditableContent(right), left.Title);
            Assert.Equal((left.Status, left.IsPinned, left.ArchivedAt, left.CreatedAt, left.UpdatedAt), (right.Status, right.IsPinned, right.ArchivedAt, right.CreatedAt, right.UpdatedAt));
        }
        Assert.Equal(due, after.Single(note => note.Priority == 2).DueAt);

        // A second import adds nothing; after one card is gone, exactly that card comes back.
        Assert.Equal(0, await transfer.ImportJsonAsync(File("cards.json")));
        await _target.Notes.DeleteNoteAsync(after.First(note => note.Title == "Groceries").Id);
        Assert.Equal(1, await transfer.ImportJsonAsync(File("cards.json")));
    }

    [Theory]
    [InlineData("not json at all")]
    [InlineData("[1,2,3]")]
    [InlineData("{\"Version\":1,\"Notes\":[null]}")]
    [InlineData("{\"Version\":1,\"Notes\":null}")]
    [InlineData("{\"Version\":1,\"Notes\":[{\"Title\":")]
    public async Task Import_ExplainsABadFileAndChangesNothing(string content)
    {
        await System.IO.File.WriteAllTextAsync(File("bad.json"), content);
        var transfer = new NoteDataTransferService(_target.Notes);
        var error = await Assert.ThrowsAsync<InvalidDataException>(() => transfer.PreviewImportAsync(File("bad.json")));
        Assert.DoesNotContain("LineNumber", error.Message);
        await Assert.ThrowsAsync<InvalidDataException>(() => transfer.ImportJsonAsync(File("bad.json")));
        Assert.Empty(await _target.Notes.GetAllNotesAsync());
    }

    [Fact]
    public async Task Import_NamesACardWithoutTitleAfterItsText()
    {
        await System.IO.File.WriteAllTextAsync(File("hand.json"), "{\"Version\":1,\"Notes\":[{\"Description\":\"Call Sam\\nabout lunch\"},{\"Title\":\" \"}]}");
        Assert.Equal(1, await new NoteDataTransferService(_target.Notes).ImportJsonAsync(File("hand.json")));
        Assert.Equal("Call Sam", (await _target.Notes.GetAllNotesAsync()).Single().Title);
    }

    [Fact]
    public async Task Markdown_WritesUnmistakableTimesInEveryLanguage()
    {
        await _source.Notes.CreateNoteAsync(new Note { Title = "Afternoon", Description = "a\nb\r\nc", DueAt = new DateTime(2027, 1, 2, 15, 30, 0, DateTimeKind.Local) });
        var culture = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = new CultureInfo("ar-SA"); // Another calendar and other clock markers.
            await new NoteDataTransferService(_source.Notes).ExportMarkdownAsync(File("cards.md"));
        }
        finally { CultureInfo.CurrentCulture = culture; }
        var text = await System.IO.File.ReadAllTextAsync(File("cards.md"));
        Assert.Contains("- Due: 2027-01-02 15:30", text);
        Assert.Equal(text.Count(c => c == '\n'), text.Split("\r\n").Length - 1);
    }

    [Fact]
    public async Task Export_ReportsAFolderItCannotWriteToAndLeavesNoTemporaryFile()
    {
        await _source.Notes.CreateNoteAsync(new Note { Title = "a" });
        var transfer = new NoteDataTransferService(_source.Notes);
        await transfer.ExportJsonAsync(File("locked.json"));
        using (System.IO.File.Open(File("locked.json"), FileMode.Open, FileAccess.Read, FileShare.None))
            Assert.True(await Record.ExceptionAsync(() => transfer.ExportJsonAsync(File("locked.json"))) is IOException or UnauthorizedAccessException);
        Assert.Empty(Directory.GetFiles(_source.Folder, "*.tmp"));
        await transfer.ExportJsonAsync(File("locked.json"));
    }

    [Fact]
    public async Task AddingADueDate_TurnsTheReminderOn_AndItCanBeTurnedOff()
    {
        var note = await _source.Notes.CreateNoteAsync(new Note { Title = "t" });
        using var editor = new NoteEditorViewModel(_source.Notes, note, false);
        editor.DueDate = DateTime.Today.AddDays(1);
        Assert.True(editor.ReminderEnabled);
        editor.ReminderEnabled = false;
        editor.DueDate = DateTime.Today.AddDays(2);
        Assert.False(editor.ReminderEnabled);
    }
}

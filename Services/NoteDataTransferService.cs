using KanbanCards.Data;
using KanbanCards.Models;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;

namespace KanbanCards.Services;

public sealed class NoteDataTransferService
{
    private const int FormatVersion = 1;
    private const long MaximumImportBytes = 100 * 1024 * 1024; // Any board this app can export has to fit.
    private readonly INoteService _notes;
    public NoteDataTransferService(INoteService notes) => _notes = notes;

    public async Task ExportJsonAsync(string path)
    {
        var document = new NoteExportDocument { Version = FormatVersion, ExportedAt = DateTime.UtcNow, Notes = await _notes.GetAllNotesAsync() };
        var json = JsonSerializer.Serialize(document, new JsonSerializerOptions { WriteIndented = true });
        await AtomicWriteAsync(path, json);
    }

    public async Task ExportMarkdownAsync(string path)
    {
        var notes = await _notes.GetAllNotesAsync();
        var markdown = new StringBuilder("# Kanban Cards export\n\n")
            .Append("Exported: ").AppendLine(DateTimeOffset.Now.ToString("yyyy-MM-dd HH:mm zzz", CultureInfo.InvariantCulture))
            .Append("Cards: ").AppendLine(notes.Count.ToString())
            .AppendLine();

        if (notes.Count == 0)
            markdown.AppendLine("_No cards to export._").AppendLine();

        foreach (var note in notes)
        {
            markdown.Append("## ").AppendLine(string.IsNullOrWhiteSpace(note.Title)
                ? "Untitled card"
                : note.Title.Replace("\r", " ").Replace("\n", " "));
            markdown.Append("- Lane: ").AppendLine(note.Status.ToString());
            markdown.Append("- Priority: ").AppendLine(note.PriorityLabel);
            markdown.Append("- Color: `").Append(note.Color).AppendLine("`");
            markdown.Append("- Pinned: ").AppendLine(note.IsPinned ? "Yes" : "No");
            if (note.DueAt is not null) markdown.Append("- Due: ").AppendLine(Local(note.DueAt.Value));
            if (note.ReminderEnabled) markdown.AppendLine("- Reminder: Enabled");
            if (note.IsArchived) markdown.AppendLine("- Archived: Yes");
            markdown.Append("- Created: ").AppendLine(Local(note.CreatedAt));
            markdown.Append("- Updated: ").AppendLine(Local(note.UpdatedAt));

            if (!string.IsNullOrWhiteSpace(note.Description))
                markdown.AppendLine().AppendLine(note.Description.TrimEnd()).AppendLine();

            var tags = NoteContent.ReadTags(note.TagsJson);
            if (tags.Length > 0)
                markdown.Append("Tags: ").AppendLine(string.Join(", ", tags));

            foreach (var step in NoteContent.ReadChecklist(note.ChecklistJson))
                markdown.Append("- [").Append(step.IsDone ? 'x' : ' ').Append("] ").AppendLine(step.Text);

            markdown.AppendLine("---").AppendLine();
        }
        // The texts of the cards and the lines around them may use different line endings.
        await AtomicWriteAsync(path, markdown.Replace("\r\n", "\n").Replace("\n", Environment.NewLine).ToString());
    }

    /// <summary>The same in every language: an AM/PM clock loses its marker where a culture has none.</summary>
    private static string Local(DateTime utc) => utc.ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);

    public async Task<int> ImportJsonAsync(string path)
    {
        var document = await ReadDocumentAsync(path);

        var imports = new List<Note>();
        foreach (var source in await FindNewNotesAsync(document))
        {
            imports.Add(new Note
            {
                Title = TitleOf(source), Description = source.Description ?? string.Empty,
                Color = IsHexColor(source.Color) ? source.Color : "#90CAF9",
                Status = Enum.IsDefined(source.Status) ? source.Status : NoteStatus.Inbox,
                SortOrder = source.SortOrder, IsPinned = source.IsPinned,
                Priority = source.Priority is >= 0 and <= 2 ? source.Priority : 0,
                DueAt = source.DueAt, ReminderEnabled = source.ReminderEnabled, ArchivedAt = source.ArchivedAt,
                ReminderSentAt = source.ReminderSentAt,
                ReminderSnoozedUntil = source.ReminderSnoozedUntil,
                CreatedAt = source.CreatedAt == default ? DateTime.UtcNow : source.CreatedAt,
                UpdatedAt = source.UpdatedAt == default ? DateTime.UtcNow : source.UpdatedAt,
                TagsJson = NoteContent.WriteStrings(NoteContent.ReadTags(source.TagsJson)),
                ChecklistJson = NoteContent.WriteChecklist(NoteContent.ReadChecklist(source.ChecklistJson))
            });
        }
        await _notes.ImportNotesAsync(imports);
        return imports.Count;
    }

    public async Task<NoteImportPreview> PreviewImportAsync(string path)
    {
        var document = await ReadDocumentAsync(path);
        var newNotes = await FindNewNotesAsync(document);
        return new NoteImportPreview(newNotes.Count, document.Notes.Count - newNotes.Count,
            string.Join(Environment.NewLine, newNotes.Take(5).Select(note => $"• {TitleOf(note)}")));
    }

    /// <summary>
    /// Leaves out what is already on the board. Two cards may share a title and text, so every card on the board
    /// accounts for one card in the file and no more; otherwise a full export would come back incomplete.
    /// </summary>
    private async Task<List<Note>> FindNewNotesAsync(NoteExportDocument document)
    {
        var onBoard = (await _notes.GetAllNotesAsync()).GroupBy(Key).ToDictionary(group => group.Key, group => group.Count());
        var result = new List<Note>();
        foreach (var note in document.Notes)
        {
            if (string.IsNullOrWhiteSpace(note.Title) && string.IsNullOrWhiteSpace(note.Description)) continue;
            var key = Key(note);
            if (onBoard.TryGetValue(key, out var left) && left > 0) onBoard[key] = left - 1;
            else result.Add(note);
        }
        return result;
    }

    private static async Task<NoteExportDocument> ReadDocumentAsync(string path)
    {
        var info = new FileInfo(path);
        if (!info.Exists || info.Length is <= 0 or > MaximumImportBytes) throw new InvalidDataException("The file is empty or larger than 100 MB.");
        await using var stream = File.OpenRead(path);
        NoteExportDocument? document;
        try { document = await JsonSerializer.DeserializeAsync<NoteExportDocument>(stream, new JsonSerializerOptions { MaxDepth = 32 }); }
        catch (JsonException) { throw new InvalidDataException("This file is damaged or is not a Kanban Cards export."); }
        if (document is null || document.Version != FormatVersion || document.Notes is null || document.Notes.Count > 100000)
            throw new InvalidDataException("This file is not a supported Kanban Cards export.");
        if (document.Notes.Any(note => note is null))
            throw new InvalidDataException("This export contains an invalid note entry.");
        return document;
    }

    private static string Key(Note note) => $"{TitleOf(note)}\n{note.Description?.Trim()}".Replace("\r\n", "\n").ToUpperInvariant();

    /// <summary>A hand-written file may leave the title out; its first line of text says what the card is.</summary>
    private static string TitleOf(Note note)
    {
        var title = string.IsNullOrWhiteSpace(note.Title) ? note.Description!.Trim().Split('\n')[0].Trim() : note.Title.Trim();
        return title.Length > 100 ? title[..99] + "…" : title;
    }
    private static bool IsHexColor(string? color) => color is { Length: 7 } && color[0] == '#' && color.Skip(1).All(Uri.IsHexDigit);

    private static async Task AtomicWriteAsync(string path, string contents)
    {
        var fullPath = Path.GetFullPath(path);
        var directory = Path.GetDirectoryName(fullPath)!;
        Directory.CreateDirectory(directory);
        var tempPath = Path.Combine(directory, $".{Path.GetFileName(fullPath)}.{Guid.NewGuid():N}.tmp");
        try
        {
            await File.WriteAllTextAsync(tempPath, contents, new UTF8Encoding(false));
            File.Move(tempPath, fullPath, true);
        }
        finally
        {
            try { File.Delete(tempPath); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }
}

public sealed class NoteExportDocument
{
    public int Version { get; set; }
    public DateTime ExportedAt { get; set; }
    public System.Collections.Generic.List<Note> Notes { get; set; } = new();
}

public sealed record NoteImportPreview(int NewNotes, int Duplicates, string SampleTitles);

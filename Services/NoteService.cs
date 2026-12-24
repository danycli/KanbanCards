using KanbanCards.Data;
using KanbanCards.Models;
using Microsoft.EntityFrameworkCore;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace KanbanCards.Services;

public interface INoteService
{
    Task<List<Note>> GetAllNotesAsync();
    Task<Note?> GetNoteAsync(int id);
    Task<Note> CreateNoteAsync(Note note);
    Task ImportNotesAsync(IReadOnlyCollection<Note> notes);
    /// <summary>Saves what the editor owns. Lane, order, pin, archive and reminder delivery state are left alone.</summary>
    Task UpdateNoteAsync(Note note);
    Task UpdateNoteStatusAsync(int id, NoteStatus status);
    Task UpdateNotePinAsync(int id, bool isPinned);
    Task UpdateNoteArchiveAsync(int id, bool archived);
    Task UpdateReminderStateAsync(int id, DateTime? sentAt, DateTime? snoozedUntil);
    Task ReorderNotesAsync(NoteStatus status, IReadOnlyList<int> orderedNoteIds);
    /// <summary>Moves a card into a lane and stores that lane's order as one change.</summary>
    Task MoveNoteAsync(int id, NoteStatus status, IReadOnlyList<int> orderedNoteIds);
    Task DeleteNoteAsync(int id);
    event Action NotesChanged;
    event Action<int> NoteDeleted;
}

public class NoteService : INoteService
{
    private readonly IDbContextFactory<KanbanCardsDbContext> _contextFactory;
    private readonly SemaphoreSlim _semaphore = new(1, 1);

    public event Action? NotesChanged;
    public event Action<int>? NoteDeleted;

    public NoteService(IDbContextFactory<KanbanCardsDbContext> contextFactory) => _contextFactory = contextFactory;

    public Task<List<Note>> GetAllNotesAsync() => RunAsync("load notes", context => context.Notes
        .AsNoTracking()
        .OrderByDescending(n => n.IsPinned)
        .ThenBy(n => n.SortOrder)
        .ThenByDescending(n => n.CreatedAt)
        .ThenByDescending(n => n.Id)
        .ToListAsync());

    public Task<Note?> GetNoteAsync(int id) => RunAsync($"load note {id}", context =>
        context.Notes.AsNoTracking().FirstOrDefaultAsync(n => n.Id == id));

    public async Task<Note> CreateNoteAsync(Note note)
    {
        await RunAsync("create note", async context =>
        {
            note.CreatedAt = DateTime.UtcNow;
            note.UpdatedAt = note.CreatedAt;
            note.SortOrder = await TopOfLaneAsync(context, note.Status, note.Id);
            context.Notes.Add(note);
            await context.SaveChangesAsync();
            return true;
        });
        NotesChanged?.Invoke();
        return note;
    }

    public async Task ImportNotesAsync(IReadOnlyCollection<Note> notes)
    {
        if (notes == null || notes.Count == 0) return;

        await RunAsync($"import {notes.Count} notes", async context =>
        {
            // One SaveChanges is one transaction, so an invalid note leaves the board unchanged.
            context.Notes.AddRange(notes);
            await context.SaveChangesAsync();
            return true;
        });
        NotesChanged?.Invoke();
    }

    public Task UpdateNoteAsync(Note note) => ModifyAsync(note.Id, "update", stored =>
    {
        if (stored.HasSameEditableContent(note)) return false;

        if (stored.DueAt != note.DueAt || stored.ReminderEnabled != note.ReminderEnabled)
        {
            stored.ReminderSentAt = null;
            stored.ReminderSnoozedUntil = null;
        }
        stored.Title = note.Title;
        stored.Description = note.Description;
        stored.Color = note.Color;
        stored.Priority = note.Priority;
        stored.DueAt = note.DueAt;
        stored.ReminderEnabled = note.ReminderEnabled;
        stored.TagsJson = note.TagsJson;
        stored.ChecklistJson = note.ChecklistJson;
        stored.UpdatedAt = DateTime.UtcNow;
        return true;
    });

    public async Task UpdateNoteStatusAsync(int id, NoteStatus status)
    {
        var changed = await RunAsync($"move note {id} to {status}", async context =>
        {
            var stored = await context.Notes.FindAsync(id);
            if (stored == null || stored.Status == status) return false;
            stored.SortOrder = await TopOfLaneAsync(context, status, id);
            stored.Status = status;
            stored.UpdatedAt = DateTime.UtcNow;
            return await SaveAsync(context, id);
        });
        if (changed) NotesChanged?.Invoke();
    }

    public Task UpdateNotePinAsync(int id, bool isPinned) => ModifyAsync(id, "pin", stored =>
    {
        if (stored.IsPinned == isPinned) return false;
        stored.IsPinned = isPinned;
        return true;
    });

    public Task UpdateNoteArchiveAsync(int id, bool archived) => ModifyAsync(id, "archive", stored =>
    {
        if (stored.IsArchived == archived) return false;
        stored.ArchivedAt = archived ? DateTime.UtcNow : null;
        stored.UpdatedAt = DateTime.UtcNow;
        return true;
    });

    public Task UpdateReminderStateAsync(int id, DateTime? sentAt, DateTime? snoozedUntil) => ModifyAsync(id, "remind", stored =>
    {
        if (stored.ReminderSentAt == sentAt && stored.ReminderSnoozedUntil == snoozedUntil) return false;
        stored.ReminderSentAt = sentAt;
        stored.ReminderSnoozedUntil = snoozedUntil;
        return true;
    });

    public async Task ReorderNotesAsync(NoteStatus status, IReadOnlyList<int> orderedNoteIds)
    {
        if (orderedNoteIds == null || orderedNoteIds.Count == 0) return;

        var changed = await RunAsync($"reorder {status}", async context =>
            await ApplyOrderAsync(context, status, orderedNoteIds) && await SaveAsync(context, 0));
        if (changed) NotesChanged?.Invoke();
    }

    public async Task MoveNoteAsync(int id, NoteStatus status, IReadOnlyList<int> orderedNoteIds)
    {
        var changed = await RunAsync($"move note {id} to {status}", async context =>
        {
            var stored = await context.Notes.FindAsync(id);
            if (stored == null) return false;
            var moved = stored.Status != status;
            if (moved)
            {
                stored.Status = status;
                stored.UpdatedAt = DateTime.UtcNow;
            }
            var reordered = await ApplyOrderAsync(context, status, orderedNoteIds);
            return (moved || reordered) && await SaveAsync(context, id);
        });
        if (changed) NotesChanged?.Invoke();
    }

    public async Task DeleteNoteAsync(int id)
    {
        var deleted = await RunAsync($"delete note {id}", async context =>
        {
            var stored = await context.Notes.FindAsync(id);
            if (stored == null) return false;
            context.Notes.Remove(stored);
            return await SaveAsync(context, id);
        });
        if (!deleted) return;
        NoteDeleted?.Invoke(id);
        NotesChanged?.Invoke();
    }

    private async Task ModifyAsync(int id, string operation, Func<Note, bool> change)
    {
        var changed = await RunAsync($"{operation} note {id}", async context =>
        {
            var stored = await context.Notes.FindAsync(id);
            return stored != null && change(stored) && await SaveAsync(context, id);
        });
        if (changed) NotesChanged?.Invoke();
    }

    /// <summary>
    /// Runs one short-lived context at a time, off the UI thread: SQLite's async API does its I/O synchronously.
    /// </summary>
    private async Task<T> RunAsync<T>(string operation, Func<KanbanCardsDbContext, Task<T>> work)
    {
        // The gate is released on a pool thread, so a shutdown save can wait on the UI thread without deadlocking.
        await _semaphore.WaitAsync().ConfigureAwait(false);
        try
        {
            return await Task.Run(async () =>
            {
                await using var context = await _contextFactory.CreateDbContextAsync();
                return await work(context);
            }).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            AppLog.Write($"[NOTES] Failed to {operation}: {ex.GetBaseException().Message}");
            throw;
        }
        finally
        {
            _semaphore.Release();
        }
    }

    private static async Task<bool> SaveAsync(KanbanCardsDbContext context, int id)
    {
        try
        {
            await context.SaveChangesAsync();
            return true;
        }
        catch (DbUpdateConcurrencyException ex)
        {
            AppLog.Write($"[NOTES] Note {id} was already removed: {ex.Message}");
            return false;
        }
    }

    private static async Task<int> TopOfLaneAsync(KanbanCardsDbContext context, NoteStatus status, int exceptId)
    {
        var top = await context.Notes
            .Where(note => note.Status == status && note.Id != exceptId && note.ArchivedAt == null)
            .Select(note => (int?)note.SortOrder)
            .MinAsync();
        return top is null ? 0 : top.Value - 1;
    }

    private static async Task<bool> ApplyOrderAsync(KanbanCardsDbContext context, NoteStatus status, IReadOnlyList<int> orderedNoteIds)
    {
        var changed = false;
        // Loading by id (not by lane) includes a card whose move into this lane is still unsaved.
        var byId = await context.Notes.Where(note => orderedNoteIds.Contains(note.Id)).ToDictionaryAsync(note => note.Id);
        for (var index = 0; index < orderedNoteIds.Count; index++)
        {
            if (!byId.TryGetValue(orderedNoteIds[index], out var note) || note.Status != status || note.SortOrder == index) continue;
            note.SortOrder = index;
            changed = true;
        }
        return changed;
    }
}

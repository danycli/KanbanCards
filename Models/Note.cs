using System;
using System.ComponentModel;
using System.ComponentModel.DataAnnotations.Schema;
using System.Linq;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace KanbanCards.Models;

/// <summary>
/// A card on the board. Dates are stored in UTC. The board keeps one instance per card and refreshes it
/// through <see cref="CopyFrom"/>; editors work on a <see cref="Clone"/> so typing never leaks into other views.
/// </summary>
public class Note : INotifyPropertyChanged
{
    public const string DefaultColor = "#90CAF9";

    public event PropertyChangedEventHandler? PropertyChanged;

    public int Id { get; set; }
    public string Title { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public string Color { get; set; } = DefaultColor;
    public NoteStatus Status { get; set; } = NoteStatus.Inbox;
    public int SortOrder { get; set; }
    public bool IsPinned { get; set; }
    public DateTime? ArchivedAt { get; set; }
    public int Priority { get; set; }
    public DateTime? DueAt { get; set; }
    public DateTime? ReminderSentAt { get; set; }
    public DateTime? ReminderSnoozedUntil { get; set; }
    public bool ReminderEnabled { get; set; }
    public string TagsJson { get; set; } = "[]";
    public string ChecklistJson { get; set; } = "[]";
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;

    [NotMapped, JsonIgnore] public bool IsArchived => ArchivedAt.HasValue;
    [NotMapped, JsonIgnore] public bool IsDone => Status == NoteStatus.Done;
    [NotMapped, JsonIgnore] public string PriorityLabel => Priority switch { 2 => "Urgent", 1 => "Important", _ => "Normal" };
    [NotMapped, JsonIgnore] public bool HasDescription => !string.IsNullOrWhiteSpace(Description);

    /// <summary>A due card stops being overdue once it is finished or put away.</summary>
    [NotMapped, JsonIgnore] public bool IsOverdue => DueAt is { } due && due < DateTime.UtcNow && !IsDone && !IsArchived;
    [NotMapped, JsonIgnore] public bool IsDueToday => DueAt is { } due && due.ToLocalTime().Date == DateTime.Today;
    [NotMapped, JsonIgnore] public string DueLabel => DueAt is { } due ? FormatDue(due.ToLocalTime(), DateTime.Now) : string.Empty;

    /// <summary>The due label for the middle of a sentence: "today 9:00 AM", but "Dec 24 9:00 AM".</summary>
    [NotMapped, JsonIgnore]
    public string DueInSentence => DueLabel.StartsWith("Tod") || DueLabel.StartsWith("Tom") || DueLabel.StartsWith("Yes")
        ? char.ToLowerInvariant(DueLabel[0]) + DueLabel[1..]
        : DueLabel;

    [NotMapped, JsonIgnore]
    public string ChecklistSummary
    {
        get
        {
            var steps = NoteContent.ReadChecklist(ChecklistJson);
            return steps.Length == 0 ? string.Empty : $"{steps.Count(step => step.IsDone)}/{steps.Length} steps";
        }
    }

    [NotMapped, JsonIgnore]
    public bool IsChecklistComplete
    {
        get
        {
            var steps = NoteContent.ReadChecklist(ChecklistJson);
            return steps.Length > 0 && steps.All(step => step.IsDone);
        }
    }

    [NotMapped, JsonIgnore] public string TagsLabel => string.Join(" · ", NoteContent.ReadTags(TagsJson));
    [NotMapped, JsonIgnore] public bool HasTags => TagsLabel.Length > 0;

    [NotMapped, JsonIgnore]
    public string DisplayTitle
    {
        get
        {
            var clean = SingleLineTitle;
            return clean.Length <= 20 ? clean : clean.Substring(0, 17) + "...";
        }
    }

    /// <summary>The whole title on one line; views trim it to the space they have.</summary>
    [NotMapped, JsonIgnore]
    public string SingleLineTitle => string.IsNullOrWhiteSpace(Title) ? string.Empty : Regex.Replace(Title, @"\s+", " ").Trim();

    /// <summary>One quiet line under the title on the edge stack: what needs attention first.</summary>
    [NotMapped, JsonIgnore]
    public string EdgeSubtitle
    {
        get
        {
            var parts = new[]
            {
                Status == NoteStatus.Inbox ? string.Empty : Status.ToString(),
                IsOverdue ? $"Overdue · {DueLabel}" : DueLabel,
                ChecklistSummary,
                Priority > 0 ? PriorityLabel : string.Empty
            };
            return string.Join("  ·  ", parts.Where(part => part.Length > 0).Take(2));
        }
    }

    [NotMapped, JsonIgnore]
    public string FormattedDate
    {
        get
        {
            var local = UpdatedAt.ToLocalTime();
            var now = DateTime.Now;
            if (local.Date == now.Date) return local.ToString("h:mm tt");
            return local.ToString(local.Year == now.Year ? "MMM d" : "MMM d, yyyy");
        }
    }

    internal static string FormatDue(DateTime due, DateTime now)
    {
        var days = (due.Date - now.Date).Days;
        var day = days switch
        {
            0 => "Today",
            1 => "Tomorrow",
            -1 => "Yesterday",
            > 1 and < 7 => due.ToString("ddd"),
            _ => due.ToString(due.Year == now.Year ? "MMM d" : "MMM d, yyyy")
        };
        return $"{day} {due:h:mm tt}";
    }

    public Note Clone()
    {
        var copy = new Note { Id = Id };
        copy.CopyFrom(this);
        return copy;
    }

    /// <summary>Takes over every stored value and refreshes bound views once.</summary>
    public void CopyFrom(Note source)
    {
        Title = source.Title;
        Description = source.Description;
        Color = source.Color;
        Status = source.Status;
        SortOrder = source.SortOrder;
        IsPinned = source.IsPinned;
        ArchivedAt = source.ArchivedAt;
        Priority = source.Priority;
        DueAt = source.DueAt;
        ReminderSentAt = source.ReminderSentAt;
        ReminderSnoozedUntil = source.ReminderSnoozedUntil;
        ReminderEnabled = source.ReminderEnabled;
        TagsJson = source.TagsJson;
        ChecklistJson = source.ChecklistJson;
        CreatedAt = source.CreatedAt;
        UpdatedAt = source.UpdatedAt;
        NotifyAllChanged();
    }

    /// <summary>Re-evaluates computed labels such as "Today" when time passes without a data change.</summary>
    public void NotifyAllChanged() => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(string.Empty));

    public bool HasSameData(Note other) =>
        Id == other.Id && HasSameEditableContent(other) && Status == other.Status && SortOrder == other.SortOrder &&
        IsPinned == other.IsPinned && ArchivedAt == other.ArchivedAt &&
        ReminderSentAt == other.ReminderSentAt && ReminderSnoozedUntil == other.ReminderSnoozedUntil &&
        CreatedAt == other.CreatedAt && UpdatedAt == other.UpdatedAt;

    /// <summary>Compares only what the note editor owns; lane, order, pin and archive state belong to the board.</summary>
    public bool HasSameEditableContent(Note other) =>
        Title == other.Title && Description == other.Description && Color == other.Color &&
        Priority == other.Priority && DueAt == other.DueAt && ReminderEnabled == other.ReminderEnabled &&
        TagsJson == other.TagsJson && ChecklistJson == other.ChecklistJson;
}

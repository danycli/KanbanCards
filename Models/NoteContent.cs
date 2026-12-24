using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace KanbanCards.Models;

public readonly record struct ChecklistStep(string Text, bool IsDone)
{
    public override string ToString() => $"[{(IsDone ? "x" : " ")}] {Text}";
}

/// <summary>
/// The one place that reads and writes the tag and checklist JSON stored on a note.
/// Malformed content is treated as empty instead of throwing into the UI.
/// </summary>
public static class NoteContent
{
    public const int MaxTags = 20;
    public const int MaxTagLength = 40;
    public const int MaxChecklistSteps = 30;

    // Keeps non-ASCII text readable in the database and exports (it is never written into HTML).
    private static readonly JsonSerializerOptions Options = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    public static string[] ReadStrings(string? json)
    {
        if (string.IsNullOrWhiteSpace(json) || json == "[]") return Array.Empty<string>();
        try
        {
            return (JsonSerializer.Deserialize<string?[]>(json) ?? Array.Empty<string?>())
                .Where(value => value is not null).Select(value => value!).ToArray();
        }
        catch (JsonException) { return Array.Empty<string>(); }
    }

    public static string WriteStrings(IEnumerable<string> values) => JsonSerializer.Serialize(values.ToArray(), Options);

    public static string[] ReadTags(string? json) => NormalizeTags(ReadStrings(json));

    public static string[] ParseTags(string? text) =>
        NormalizeTags((text ?? string.Empty).Split(new[] { ',', ';', '\n', '\r' }, StringSplitOptions.RemoveEmptyEntries));

    public static string[] NormalizeTags(IEnumerable<string> tags) => tags
        .Select(tag => tag.Trim().TrimStart('#').Trim())
        .Where(tag => tag.Length > 0)
        .Select(tag => tag.Length > MaxTagLength ? tag[..MaxTagLength] : tag)
        .Distinct(StringComparer.OrdinalIgnoreCase)
        .Take(MaxTags)
        .ToArray();

    public static ChecklistStep ParseStep(string? row)
    {
        var content = (row ?? string.Empty).Trim();
        var done = content.StartsWith("[x]", StringComparison.OrdinalIgnoreCase);
        if (done || content.StartsWith("[ ]", StringComparison.Ordinal)) content = content[3..].TrimStart();
        return new ChecklistStep(content, done);
    }

    public static ChecklistStep[] ReadChecklist(string? json) => ReadStrings(json).Select(ParseStep).ToArray();

    public static string WriteChecklist(IEnumerable<ChecklistStep> steps) => WriteStrings(steps.Select(step => step.ToString()));
}

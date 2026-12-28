using System;
using System.Linq;
using System.Media;
using System.Windows;

namespace KanbanCards.Services;

/// <summary>The app's own reminder sounds. They were composed for it and ship inside it; no Windows sound is used.</summary>
public static class ReminderSound
{
    public const string Default = "Glass";
    public static readonly string[] Names = { "Glass", "Marimba", "Breeze" };

    private static SoundPlayer? _player; // Kept, because a player that is collected stops in the middle.

    public static string Normalize(string? name) =>
        Names.FirstOrDefault(known => string.Equals(known, name, StringComparison.OrdinalIgnoreCase)) ?? Default;

    /// <summary>Plays in the background. A computer without sound output is no reason to miss the reminder itself.</summary>
    public static void Play(string? name)
    {
        try
        {
            var resource = Application.GetResourceStream(new Uri($"pack://application:,,,/KanbanCards;component/Resources/Sounds/{Normalize(name)}.wav"));
            _player?.Stop();
            _player?.Dispose();
            _player = new SoundPlayer(resource.Stream);
            _player.Load();
            _player.Play();
        }
        catch (Exception ex) { AppLog.Write($"[REMINDER] Could not play the sound: {ex.Message}"); }
    }
}

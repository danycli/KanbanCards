using System;
using System.Collections.Concurrent;
using System.IO;
using System.Text;
using System.Threading;

namespace KanbanCards.Services;

/// <summary>
/// The app's diagnostic log. Callers only queue a line; a timer writes batches so that logging
/// never blocks the UI thread. <see cref="Flush"/> writes what is queued before the process ends.
/// </summary>
public static class AppLog
{
    private const long MaximumBytes = 2 * 1024 * 1024;
    private const int MaximumQueuedLines = 5000;
    private static readonly ConcurrentQueue<string> Pending = new();
    private static readonly object WriteLock = new();
    private static readonly Timer FlushTimer = new(_ => Flush(), null, Timeout.Infinite, Timeout.Infinite);

    public static string FilePath => Path.Combine(ApplicationDataPaths.DataDirectory, "fullscreen_audit.log");

    public static void Write(string message)
    {
        if (Pending.Count >= MaximumQueuedLines) return;
        Pending.Enqueue($"[{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}] {message}");
        FlushTimer.Change(750, Timeout.Infinite);
    }

    public static void Flush()
    {
        lock (WriteLock)
        {
            if (Pending.IsEmpty) return;
            var batch = new StringBuilder();
            while (Pending.TryDequeue(out var line)) batch.AppendLine(line);
            try
            {
                var path = FilePath;
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                var file = new FileInfo(path);
                if (file.Exists && file.Length > MaximumBytes) File.Move(path, path + ".old", overwrite: true);
                File.AppendAllText(path, batch.ToString());
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Logging must never take the app down.
            }
        }
    }
}

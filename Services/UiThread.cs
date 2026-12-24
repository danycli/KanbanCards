using System;
using System.Windows;

namespace KanbanCards.Services;

/// <summary>Service events can arrive on any thread; view models change bound state on the UI thread only.</summary>
internal static class UiThread
{
    /// <summary>Queues work on the UI thread, or runs it directly where no application is running (tests).</summary>
    public static void Post(Action action)
    {
        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher == null) { action(); return; }
        if (!dispatcher.HasShutdownStarted) dispatcher.InvokeAsync(action);
    }
}

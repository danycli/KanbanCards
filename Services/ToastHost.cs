using System;
using System.Collections.Generic;
using System.Windows;

namespace KanbanCards.Services;

/// <summary>Stacks the app's corner notifications upwards from the bottom right so they never cover each other.</summary>
internal static class ToastHost
{
    private const double Edge = 10;
    private static readonly List<Window> Open = new();

    public static void Show(Window toast)
    {
        Open.Add(toast);
        toast.Closed += (_, _) => { Open.Remove(toast); Arrange(); };
        toast.IsVisibleChanged += (_, _) => Arrange();
        toast.SizeChanged += (_, _) => Arrange();
        // Off screen until measured, so it does not flash in the wrong corner.
        toast.WindowStartupLocation = WindowStartupLocation.Manual;
        toast.Left = SystemParameters.VirtualScreenLeft - 5000;
        toast.Show();
        Arrange();
    }

    private static void Arrange()
    {
        var area = SystemParameters.WorkArea;
        var bottom = area.Bottom - Edge;
        foreach (var toast in Open)
        {
            if (!toast.IsVisible || toast.ActualHeight <= 0) continue;
            toast.Left = Math.Max(area.Left, area.Right - toast.ActualWidth - Edge);
            toast.Top = Math.Max(area.Top, bottom - toast.ActualHeight);
            bottom = toast.Top;
        }
    }
}

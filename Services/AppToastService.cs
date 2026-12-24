using System;
using System.Windows;
using System.Windows.Threading;

namespace KanbanCards.Services;

/// <summary>Short confirmations in the corner. They close by themselves, or on click.</summary>
public static class AppToastService
{
    public static void Show(string title, string message, bool isSuccess = true)
    {
        var toast = new Views.MessageToast(title, message, isSuccess);
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(4) };
        timer.Tick += (_, _) =>
        {
            if (toast.IsMouseOver) return; // Someone is still reading it.
            timer.Stop();
            toast.Close();
        };
        toast.Closed += (_, _) => timer.Stop();
        ToastHost.Show(toast);
        timer.Start();
    }
}

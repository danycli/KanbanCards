using System;
using System.Runtime.ExceptionServices;
using System.Threading;

namespace KanbanCards.Tests;

/// <summary>Runs WPF code on its own STA thread and reports a failed assertion as a failed test instead of ending the process.</summary>
internal static class Sta
{
    public static void Run(Action test)
    {
        ExceptionDispatchInfo? failure = null;
        var thread = new Thread(() =>
        {
            try { test(); }
            catch (Exception ex) { failure = ExceptionDispatchInfo.Capture(ex); }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        failure?.Throw();
    }
}

using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Media;

namespace KanbanCards.Services;

/// <summary>Whether and how fast things move, following the app's own switch and the one in Windows.</summary>
public static class Motion
{
    /// <summary>Set once the app runs. Without it (in tests, for example) everything happens at once.</summary>
    internal static Func<AppSettings>? Preferences { get; set; }

    /// <summary>Off in tests, which have to see the animations on a build server that has them turned off.</summary>
    internal static bool FollowWindows { get; set; } = true;

    public static bool IsOn => (!FollowWindows || SystemParameters.ClientAreaAnimation) && Preferences?.Invoke() is { EnableAnimations: true };

    /// <summary>A duration at normal speed, adjusted to the chosen animation speed.</summary>
    public static TimeSpan Time(double milliseconds) =>
        MotionSystem.GetDuration(TimeSpan.FromMilliseconds(milliseconds), Preferences?.Invoke());
}

/// <summary>A value that is pulled to its target and swings a little past it, which is what makes things wobble.</summary>
internal sealed class Spring(double stiffness, double damping)
{
    private const double MaxStep = 1 / 240.0;

    public double Value { get; set; }
    public double Velocity { get; set; }
    public double Target { get; set; }

    /// <summary>Moves on by some seconds. Returns false once it has come to rest on its target.</summary>
    public bool Step(double seconds)
    {
        while (seconds > 0)
        {
            var step = Math.Min(seconds, MaxStep);
            Velocity += (stiffness * (Target - Value) - damping * Velocity) * step;
            Value += Velocity * step;
            seconds -= step;
        }
        if (Math.Abs(Target - Value) > 0.05 || Math.Abs(Velocity) > 2) return true;
        Value = Target;
        Velocity = 0;
        return false;
    }
}

/// <summary>Calls back once per drawn frame, and only while something is moving, so an idle app stays idle.</summary>
internal static class FrameLoop
{
    private static readonly List<Func<double, bool>> Running = new();
    private static TimeSpan _last;

    /// <param name="step">Gets the seconds since the last frame; returns whether it wants another one.</param>
    public static void Run(Func<double, bool> step)
    {
        if (Running.Contains(step)) return;
        Running.Add(step);
        if (Running.Count > 1) return;
        _last = TimeSpan.Zero;
        CompositionTarget.Rendering += OnFrame;
    }

    internal static int Count => Running.Count;

    private static void OnFrame(object? sender, EventArgs e)
    {
        var now = ((RenderingEventArgs)e).RenderingTime;
        if (now == _last) return; // WPF may raise the event twice for one frame.
        var seconds = _last == TimeSpan.Zero ? 1 / 60.0 : Math.Min((now - _last).TotalSeconds, 0.05);
        _last = now;
        foreach (var step in Running.ToArray())
        {
            var goOn = false;
            try { goOn = step(seconds); }
            catch (Exception ex) { AppLog.Write($"[MOTION] {ex.Message}"); }
            if (!goOn) Running.Remove(step);
        }
        if (Running.Count == 0) CompositionTarget.Rendering -= OnFrame;
    }
}

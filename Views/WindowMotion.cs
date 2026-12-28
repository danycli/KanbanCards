using System;
using System.ComponentModel;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using KanbanCards.Services;

namespace KanbanCards.Views;

/// <summary>Where a window comes from or goes to, relative to its place on the screen.</summary>
internal readonly record struct Pose(double X = 0, double Y = 0, double Scale = 1, double Angle = 0);

/// <summary>
/// Lets a see-through window (a note, a prompt, a notice) arrive, leave and swing while it is moved.
/// The window closes for real only after it has left; until then it no longer takes any input.
/// </summary>
internal sealed class WindowMotion
{
    private readonly Window _window;
    private readonly FrameworkElement _content;
    private readonly Spring _tilt = new(150, 9);
    private bool _hasLeft;
    private bool _isDragging;
    private double _lastLeft;
    private double _maxTilt;

    /// <summary>Set before closing when it should not look like an ordinary close.</summary>
    public Pose Exit { get; set; }
    public double ExitTime { get; set; } = 170;
    public bool IsLeaving { get; private set; }

    public WindowMotion(Window window, FrameworkElement content, Pose entrance, Pose exit)
    {
        _window = window;
        _content = content;
        Exit = exit;
        window.Loaded += (_, _) => Enter(entrance);
    }

    /// <summary>For windows that have nothing to ask or save before they close.</summary>
    public WindowMotion LeaveOnClosing()
    {
        _window.Closing += (_, e) => Leave(e);
        return this;
    }

    public void Enter(Pose from, double time = 300)
    {
        if (!Motion.IsOn) return;
        var rig = MotionRig.Of(_content);
        var ease = new BackEase { Amplitude = 0.45, EasingMode = EasingMode.EaseOut };
        // The resting place is the base value, so nothing is left behind even if an animation is cut short.
        void Play(IAnimatable target, DependencyProperty property, double start, double end) => target.BeginAnimation(property,
            new DoubleAnimation(start, end, Motion.Time(time)) { EasingFunction = ease, FillBehavior = FillBehavior.Stop });
        Play(rig.Scale, ScaleTransform.ScaleXProperty, from.Scale, 1);
        Play(rig.Scale, ScaleTransform.ScaleYProperty, from.Scale, 1);
        Play(rig.Tilt, RotateTransform.AngleProperty, from.Angle, 0);
        Play(rig.Shift, TranslateTransform.XProperty, from.X, 0);
        Play(rig.Shift, TranslateTransform.YProperty, from.Y, 0);
        _content.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, Motion.Time(time * 0.5)) { FillBehavior = FillBehavior.Stop });
    }

    /// <summary>Call while closing. Returns true when the window stays a moment longer to leave; it then closes by itself.</summary>
    public bool Leave(CancelEventArgs e)
    {
        if (e.Cancel) return IsLeaving;
        if (_hasLeft || App.IsShuttingDown || !_window.IsVisible || !Motion.IsOn) return false;
        e.Cancel = true;
        if (IsLeaving) return true;

        IsLeaving = true;
        _content.IsHitTestVisible = false;
        _window.PreviewKeyDown += (_, key) => key.Handled = true;
        _window.PreviewTextInput += (_, text) => text.Handled = true;

        var time = Motion.Time(ExitTime);
        var rig = MotionRig.Of(_content);
        void Play(IAnimatable target, DependencyProperty property, double end) =>
            target.BeginAnimation(property, new DoubleAnimation(end, time) { EasingFunction = MotionSystem.CubicIn });
        Play(rig.Scale, ScaleTransform.ScaleXProperty, Exit.Scale);
        Play(rig.Scale, ScaleTransform.ScaleYProperty, Exit.Scale);
        Play(rig.Tilt, RotateTransform.AngleProperty, Exit.Angle);
        Play(rig.Shift, TranslateTransform.XProperty, Exit.X);
        Play(rig.Shift, TranslateTransform.YProperty, Exit.Y);
        _content.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, time) { EasingFunction = MotionSystem.QuadIn });

        // A timer, not the animation's own event, which a hidden window might never raise.
        var timer = new DispatcherTimer(DispatcherPriority.Normal) { Interval = time + TimeSpan.FromMilliseconds(15) };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            _hasLeft = true;
            try { _window.Close(); }
            catch (InvalidOperationException) { } // Already closed, by its owner for example.
        };
        timer.Start();
        return true;
    }

    /// <summary>Moves the window with the mouse. It hangs from the pointer: it tilts as it is pulled and swings out when it stops.</summary>
    public void DragMove(double maxTilt)
    {
        var swings = Motion.IsOn;
        if (swings)
        {
            var grip = Mouse.GetPosition(_content);
            var rig = MotionRig.Of(_content);
            rig.Tilt.CenterX = grip.X - _content.ActualWidth * _content.RenderTransformOrigin.X;
            rig.Tilt.CenterY = grip.Y - _content.ActualHeight * _content.RenderTransformOrigin.Y;
            _isDragging = true;
            _maxTilt = maxTilt;
            _lastLeft = _window.Left;
            FrameLoop.Run(Swing);
        }
        try { _window.DragMove(); }
        catch (InvalidOperationException) { } // The button was released before the move began.
        finally { _isDragging = false; }
    }

    private bool Swing(double seconds)
    {
        var speed = (_window.Left - _lastLeft) / seconds;
        _lastLeft = _window.Left;
        _tilt.Target = _isDragging ? Math.Clamp(speed * 0.0022, -_maxTilt, _maxTilt) : 0;
        var moving = _tilt.Step(seconds);
        // It may not swing further than the clear margin around the window allows.
        MotionRig.Of(_content).Tilt.Angle = Math.Clamp(_tilt.Value, -_maxTilt, _maxTilt);
        return _isDragging || moving;
    }
}

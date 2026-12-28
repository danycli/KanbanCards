using System;
using System.Linq;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using KanbanCards.Services;

namespace KanbanCards.Views;

/// <summary>While a glass window is moved, the panels on it lag behind and swing back one after the other.</summary>
internal sealed class MoveSway
{
    private const int EnterSizeMove = 0x231, ExitSizeMove = 0x232;
    private const double Reach = 9;
    private readonly Window _window;
    private readonly FrameworkElement[] _parts;
    private readonly (Spring X, Spring Y)[] _springs;
    private Rect _last;
    private bool _isMoving;

    public MoveSway(Window window, params FrameworkElement[] parts)
    {
        _window = window;
        _parts = parts;
        _springs = parts.Select((_, i) => (new Spring(170 - i * 16, 9), new Spring(190 - i * 16, 10))).ToArray();
        window.SourceInitialized += (_, _) => (PresentationSource.FromVisual(window) as HwndSource)?.AddHook(OnMessage);
        window.IsVisibleChanged += (_, _) => { if (window.IsVisible) Rise(); };
    }

    /// <summary>The panels come up one after the other when the window opens.</summary>
    private void Rise()
    {
        if (!Motion.IsOn) return;
        for (var i = 0; i < _parts.Length; i++)
        {
            var time = Motion.Time(340 + i * 70);
            MotionRig.Of(_parts[i]).Shift.BeginAnimation(TranslateTransform.YProperty,
                new DoubleAnimation(30 + i * 12, 0, time) { EasingFunction = new BackEase { Amplitude = 0.4, EasingMode = EasingMode.EaseOut }, FillBehavior = FillBehavior.Stop });
            _parts[i].BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, time) { EasingFunction = MotionSystem.QuadOut, FillBehavior = FillBehavior.Stop });
        }
    }

    private IntPtr OnMessage(IntPtr window, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (message == EnterSizeMove && Motion.IsOn)
        {
            _isMoving = true;
            _last = Bounds();
            FrameLoop.Run(Step);
        }
        else if (message == ExitSizeMove) _isMoving = false;
        return IntPtr.Zero;
    }

    private Rect Bounds() => new(_window.Left, _window.Top, _window.ActualWidth, _window.ActualHeight);

    private bool Step(double seconds)
    {
        var now = Bounds();
        // Dragging an edge moves the window too, but then the panels change size and should stay put.
        var moved = _isMoving && now.Size == _last.Size ? now.TopLeft - _last.TopLeft : default;
        _last = now;
        var goOn = _isMoving;
        for (var i = 0; i < _parts.Length; i++)
        {
            var (x, y) = _springs[i];
            var give = 0.06 + i * 0.012;
            x.Value = Math.Clamp(x.Value - moved.X * give, -Reach, Reach);
            y.Value = Math.Clamp(y.Value - moved.Y * give, -Reach, Reach);
            goOn |= x.Step(seconds) | y.Step(seconds);
            var sway = MotionRig.Of(_parts[i]).Sway;
            sway.X = Math.Clamp(x.Value, -Reach, Reach);
            sway.Y = Math.Clamp(y.Value, -Reach, Reach);
        }
        return goOn;
    }
}

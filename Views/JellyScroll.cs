using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using KanbanCards.Services;

namespace KanbanCards.Views;

/// <summary>
/// Turns the jumps of the mouse wheel into a smooth glide. What is further from the pointer follows a little later and
/// swings into place, and the whole list bounces at its ends. Set <c>IsEnabled</c> on a ListBox or ScrollViewer.
/// </summary>
public static class JellyScroll
{
    public static readonly DependencyProperty IsEnabledProperty = DependencyProperty.RegisterAttached(
        "IsEnabled", typeof(bool), typeof(JellyScroll), new PropertyMetadata(false, (target, e) =>
        {
            if (e.NewValue is true && target is Control control) _ = new Jelly(control);
        }));

    public static bool GetIsEnabled(DependencyObject target) => (bool)target.GetValue(IsEnabledProperty);
    public static void SetIsEnabled(DependencyObject target, bool value) => target.SetValue(IsEnabledProperty, value);

    private sealed class Jelly
    {
        private const double MaxLag = 26, MaxBounce = 34;
        private readonly Control _host;
        private readonly Dictionary<UIElement, Spring> _items = new();
        private readonly Spring _bounce = new(210, 11);
        private ScrollViewer? _viewer;
        private double _offset, _target, _pointer;
        private bool _gliding, _running;

        public Jelly(Control host)
        {
            _host = host;
            host.PreviewMouseWheel += OnWheel;
            // Anything else that scrolls (the bar, the keyboard) takes over at once.
            host.PreviewMouseDown += (_, _) => _gliding = false;
            host.PreviewKeyDown += (_, _) => _gliding = false;
        }

        private void OnWheel(object sender, MouseWheelEventArgs e)
        {
            if (!Motion.IsOn || Keyboard.Modifiers != ModifierKeys.None) return;
            _viewer ??= _host as ScrollViewer ?? Find<ScrollViewer>(_host);
            // The wheel over an open dropdown arrives here as well, but belongs to the dropdown.
            if (_viewer == null || e.OriginalSource is not Visual source || !_viewer.IsAncestorOf(source)) return;
            e.Handled = true;

            var lines = SystemParameters.WheelScrollLines;
            var distance = -e.Delta / 120.0 * (lines < 0 ? _viewer.ViewportHeight * 0.9 : lines * 32);
            if (!_gliding) _offset = _target = _viewer.VerticalOffset;
            var wanted = _target + distance;
            _target = Math.Clamp(wanted, 0, _viewer.ScrollableHeight);
            _bounce.Velocity = Math.Clamp(_bounce.Velocity - (wanted - _target) * 6, -620, 620);
            _pointer = e.GetPosition(_viewer).Y;
            _gliding = true;
            if (_running) return;
            _running = true;
            FrameLoop.Run(Step);
        }

        private bool Step(double seconds)
        {
            var moved = 0.0;
            if (_gliding)
            {
                _target = Math.Clamp(_target, 0, _viewer!.ScrollableHeight);
                moved = (_target - _offset) * (1 - Math.Exp(-seconds * 17));
                if (Math.Abs(_target - _offset) < 0.4) { moved = _target - _offset; _gliding = false; }
                _offset += moved;
                _viewer.ScrollToVerticalOffset(_offset);
            }

            var moving = _bounce.Step(seconds) || _gliding;
            var bounce = Math.Clamp(_bounce.Value, -MaxBounce, MaxBounce);
            var shown = Items().ToHashSet();
            foreach (var item in shown)
            {
                if (!_items.TryGetValue(item, out var spring)) _items[item] = spring = new Spring(190, 10);
                var middle = item.TranslatePoint(new Point(0, item.RenderSize.Height / 2), _viewer).Y;
                var lag = Math.Min(Math.Abs(middle - _pointer) / 1100, 0.3);
                spring.Value = Math.Clamp(spring.Value + moved * lag, -MaxLag, MaxLag);
                moving |= spring.Step(seconds);
                MotionRig.Of(item).Sway.Y = spring.Value + bounce;
            }
            foreach (var gone in _items.Keys.Where(item => !shown.Contains(item)).ToList())
            {
                MotionRig.Of(gone).Sway.Y = 0;
                _items.Remove(gone);
            }
            if (moving) return true;

            foreach (var item in _items.Keys) MotionRig.Of(item).Sway.Y = 0;
            _items.Clear();
            return _running = false;
        }

        private IEnumerable<UIElement> Items()
        {
            var panel = _host is ItemsControl ? Find<VirtualizingStackPanel>(_host) : _viewer?.Content as Panel;
            for (var i = 0; panel != null && i < VisualTreeHelper.GetChildrenCount(panel); i++)
                if (VisualTreeHelper.GetChild(panel, i) is UIElement { IsVisible: true } item) yield return item;
        }
    }

    internal static T? Find<T>(DependencyObject parent) where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is T match || (match = Find<T>(child)!) != null) return match;
        }
        return null;
    }
}

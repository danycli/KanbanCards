using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using KanbanCards.Models;
using KanbanCards.Services;

namespace KanbanCards.Views;

/// <summary>
/// Shows what happened to the cards on the board: new ones pop up, removed ones drop out, the others slide
/// together, and a card that changes lanes flies across. It only draws; the lists are always right already.
/// </summary>
internal sealed class BoardMotion
{
    private const int Many = 8;
    private readonly Canvas _overlay;
    private readonly IReadOnlyList<ListBox> _lanes;
    private readonly Dictionary<Note, (Rect Place, ListBox Lane)> _before = new();
    private readonly Dictionary<Note, ImageSource?> _removed = new();
    private readonly HashSet<Note> _added = new();
    private bool _pending;

    /// <param name="sources">The cards of each lane. Has to be created before the lanes are bound, to see a card before it goes.</param>
    public BoardMotion(Canvas overlay, IReadOnlyList<ListBox> lanes, IReadOnlyList<ObservableCollection<Note>> sources)
    {
        _overlay = overlay;
        _lanes = lanes;
        for (var i = 0; i < lanes.Count; i++)
        {
            var lane = lanes[i];
            sources[i].CollectionChanged += (_, e) => OnChanged(lane, e);
        }
    }

    private void OnChanged(ListBox lane, NotifyCollectionChangedEventArgs e)
    {
        if (!_overlay.IsVisible || !Motion.IsOn) return;
        if (!_pending)
        {
            _pending = true;
            foreach (var other in _lanes)
                foreach (var (note, card) in Cards(other))
                    _before[note] = (Place(card), other);
            // Before the next frame is drawn, so nobody sees the cards jump first.
            _overlay.Dispatcher.InvokeAsync(Play, DispatcherPriority.DataBind);
        }
        if (e.Action == NotifyCollectionChangedAction.Remove)
            foreach (Note note in e.OldItems!)
                _removed[note] = _removed.Count < Many && Cards(lane).FirstOrDefault(card => card.Note == note).Card is { } card ? Picture(card) : null;
        if (e.Action == NotifyCollectionChangedAction.Add)
            foreach (Note note in e.NewItems!) _added.Add(note);
    }

    private void Play()
    {
        try
        {
            if (!_overlay.IsVisible) return;
            _overlay.UpdateLayout();
            var popped = 0;
            foreach (var lane in _lanes)
            {
                foreach (var (note, card) in Cards(lane))
                {
                    var place = Place(card);
                    if (_before.TryGetValue(note, out var old))
                    {
                        if (_removed.TryGetValue(note, out var picture) && picture != null) Fly(picture, old.Place, place, card);
                        else if (old.Lane == lane && Math.Abs(old.Place.Y - place.Y) > 0.5) Slide(card, old.Place.Y - place.Y);
                    }
                    else if (_added.Contains(note) && popped < 14) Pop(card, popped++);
                }
            }
            foreach (var (note, picture) in _removed)
                if (picture != null && !_added.Contains(note) && _before.TryGetValue(note, out var old)) Drop(picture, old.Place, old.Lane);
        }
        finally
        {
            _pending = false;
            _before.Clear();
            _removed.Clear();
            _added.Clear();
        }
    }

    private static void Slide(UIElement card, double from) => MotionRig.Of(card).Shift.BeginAnimation(TranslateTransform.YProperty,
        new DoubleAnimation(from, 0, Motion.Time(380)) { EasingFunction = Springy(0.4), FillBehavior = FillBehavior.Stop });

    private static void Pop(UIElement card, int index)
    {
        var rig = MotionRig.Of(card);
        var wait = Motion.Time(index * 35);
        foreach (var property in new[] { ScaleTransform.ScaleXProperty, ScaleTransform.ScaleYProperty })
            rig.Scale.BeginAnimation(property, After(wait, 0.7, 1, Motion.Time(380), Springy(0.6)));
        card.BeginAnimation(UIElement.OpacityProperty, After(wait, 0, 1, Motion.Time(160), null));
    }

    private void Fly(ImageSource picture, Rect from, Rect to, UIElement card)
    {
        var time = Motion.Time(400);
        card.BeginAnimation(UIElement.OpacityProperty, After(time, 0, 1, TimeSpan.FromMilliseconds(1), null)); // Its picture is still on the way.
        var ghost = Ghost(picture, from);
        var rig = MotionRig.Of(ghost);
        rig.Shift.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(to.X - from.X, time) { EasingFunction = Springy(0.25) });
        rig.Shift.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(to.Y - from.Y, time) { EasingFunction = Springy(0.25) });
        var lean = new DoubleAnimationUsingKeyFrames { Duration = time };
        lean.KeyFrames.Add(new EasingDoubleKeyFrame(to.X > from.X ? 4 : -4, KeyTime.FromPercent(0.35), MotionSystem.QuadOut));
        lean.KeyFrames.Add(new EasingDoubleKeyFrame(0, KeyTime.FromPercent(1), MotionSystem.QuadOut));
        rig.Tilt.BeginAnimation(RotateTransform.AngleProperty, lean);
        RemoveAfter(ghost, time);
    }

    private void Drop(ImageSource picture, Rect from, ListBox lane)
    {
        var view = Place(lane);
        if (!view.IntersectsWith(from)) return; // It was scrolled out of sight.
        var time = Motion.Time(300);
        var ghost = Ghost(picture, from);
        var rig = MotionRig.Of(ghost);
        rig.Shift.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(70, time) { EasingFunction = new BackEase { Amplitude = 0.5, EasingMode = EasingMode.EaseIn } });
        rig.Tilt.BeginAnimation(RotateTransform.AngleProperty, new DoubleAnimation(7, time) { EasingFunction = MotionSystem.QuadIn });
        foreach (var property in new[] { ScaleTransform.ScaleXProperty, ScaleTransform.ScaleYProperty })
            rig.Scale.BeginAnimation(property, new DoubleAnimation(0.72, time) { EasingFunction = MotionSystem.QuadIn });
        ghost.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, time) { EasingFunction = MotionSystem.CubicIn });
        RemoveAfter(ghost, time);
    }

    private Image Ghost(ImageSource picture, Rect place)
    {
        var ghost = new Image { Source = picture, Width = place.Width, Height = place.Height, Stretch = Stretch.Fill };
        Canvas.SetLeft(ghost, place.X);
        Canvas.SetTop(ghost, place.Y);
        _overlay.Children.Add(ghost);
        return ghost;
    }

    private void RemoveAfter(UIElement ghost, TimeSpan time)
    {
        var timer = new DispatcherTimer { Interval = time };
        timer.Tick += (_, _) => { timer.Stop(); _overlay.Children.Remove(ghost); };
        timer.Start();
    }

    /// <summary>Holds the first value while it waits, and leaves the element as it was when it is done.</summary>
    private static DoubleAnimationUsingKeyFrames After(TimeSpan wait, double from, double to, TimeSpan time, IEasingFunction? ease) => new()
    {
        FillBehavior = FillBehavior.Stop,
        KeyFrames =
        {
            new DiscreteDoubleKeyFrame(from, KeyTime.FromTimeSpan(TimeSpan.Zero)),
            new DiscreteDoubleKeyFrame(from, KeyTime.FromTimeSpan(wait)),
            new EasingDoubleKeyFrame(to, KeyTime.FromTimeSpan(wait + time), ease)
        }
    };

    private static BackEase Springy(double amplitude) => new() { Amplitude = amplitude, EasingMode = EasingMode.EaseOut };

    private static IEnumerable<(Note Note, FrameworkElement Card)> Cards(ListBox lane)
    {
        // What is on the screen, not what is in the list: a card that was just removed is already missing there.
        if (JellyScroll.Find<VirtualizingStackPanel>(lane) is not { } panel) yield break;
        foreach (var card in panel.Children.OfType<ListBoxItem>().ToList())
            if (card is { ActualHeight: > 0, Content: Note note }) yield return (note, card);
    }

    /// <summary>Where the layout puts an element, whatever animation is moving it right now.</summary>
    private Rect Place(FrameworkElement element)
    {
        var size = new Size(element.ActualWidth, element.ActualHeight);
        if (VisualTreeHelper.GetParent(element) is not Visual parent) return new Rect(size);
        var slot = VisualTreeHelper.GetOffset(element);
        return parent.TransformToVisual(_overlay).TransformBounds(new Rect(new Point(slot.X, slot.Y), size));
    }

    private static ImageSource Picture(FrameworkElement element)
    {
        var dpi = VisualTreeHelper.GetDpi(element);
        var size = new Rect(0, 0, element.ActualWidth, element.ActualHeight);
        var drawing = new DrawingVisual();
        using (var context = drawing.RenderOpen())
            context.DrawRectangle(new VisualBrush(element) { Stretch = Stretch.None, ViewboxUnits = BrushMappingMode.Absolute, Viewbox = size }, null, size);
        var picture = new RenderTargetBitmap(Math.Max(1, (int)Math.Ceiling(size.Width * dpi.DpiScaleX)), Math.Max(1, (int)Math.Ceiling(size.Height * dpi.DpiScaleY)),
            dpi.PixelsPerInchX, dpi.PixelsPerInchY, PixelFormats.Pbgra32);
        picture.Render(drawing);
        picture.Freeze();
        return picture;
    }
}

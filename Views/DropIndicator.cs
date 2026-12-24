using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;

namespace KanbanCards.Views;

/// <summary>The line in a lane that shows where a dragged card will land.</summary>
internal sealed class DropIndicator : Adorner
{
    private readonly AdornerLayer _layer;
    private readonly Brush _brush;
    private double _y;

    private DropIndicator(UIElement lane, AdornerLayer layer, Brush brush) : base(lane)
    {
        _layer = layer;
        _brush = brush;
        IsHitTestVisible = false;
        layer.Add(this);
    }

    public static DropIndicator? Attach(FrameworkElement lane) =>
        AdornerLayer.GetAdornerLayer(lane) is { } layer
            ? new DropIndicator(lane, layer, (Brush)lane.FindResource("AccentBrush"))
            : null;

    public void MoveTo(double y)
    {
        if (_y == y) return;
        _y = y;
        InvalidateVisual();
    }

    public void Remove() => _layer.Remove(this);

    protected override void OnRender(DrawingContext context)
    {
        var y = System.Math.Clamp(_y, 1, System.Math.Max(1, ActualHeight - 3));
        context.DrawRoundedRectangle(_brush, null, new Rect(4, y - 1.5, System.Math.Max(0, ActualWidth - 10), 3), 1.5, 1.5);
    }
}

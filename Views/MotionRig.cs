using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Media;

namespace KanbanCards.Views;

/// <summary>The transforms the app's animations use on an element, one per purpose, so they add up instead of replacing each other.</summary>
internal sealed class MotionRig
{
    private static readonly ConditionalWeakTable<UIElement, MotionRig> Rigs = new();

    public ScaleTransform Scale { get; } = new();
    public RotateTransform Tilt { get; } = new();
    /// <summary>Entrances, exits and changes of place.</summary>
    public TranslateTransform Shift { get; } = new();
    /// <summary>The swing of a spring.</summary>
    public TranslateTransform Sway { get; } = new();

    public static MotionRig Of(UIElement element) => Rigs.GetValue(element, static target =>
    {
        var rig = new MotionRig();
        var group = new TransformGroup();
        // What the element already had stays closest to it.
        if (target.RenderTransform is { } own && own != Transform.Identity) group.Children.Add(own);
        group.Children.Add(rig.Scale);
        group.Children.Add(rig.Tilt);
        group.Children.Add(rig.Shift);
        group.Children.Add(rig.Sway);
        target.RenderTransform = group;
        if (target.RenderTransformOrigin == default) target.RenderTransformOrigin = new Point(0.5, 0.5);
        return rig;
    });

    public static bool TryGet(UIElement element, out MotionRig? rig) => Rigs.TryGetValue(element, out rig);
}

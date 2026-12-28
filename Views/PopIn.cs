using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;
using KanbanCards.Services;

namespace KanbanCards.Views;

/// <summary>Lets the content of a menu or dropdown unfold each time it opens.</summary>
public static class PopIn
{
    public static readonly DependencyProperty IsEnabledProperty = DependencyProperty.RegisterAttached(
        "IsEnabled", typeof(bool), typeof(PopIn), new PropertyMetadata(false, (target, e) =>
        {
            if (e.NewValue is true && target is FrameworkElement element) element.Loaded += (_, _) => Play(element);
        }));

    public static bool GetIsEnabled(DependencyObject target) => (bool)target.GetValue(IsEnabledProperty);
    public static void SetIsEnabled(DependencyObject target, bool value) => target.SetValue(IsEnabledProperty, value);

    private static void Play(FrameworkElement element)
    {
        if (!Motion.IsOn) return;
        var rig = MotionRig.Of(element);
        var ease = new BackEase { Amplitude = 0.35, EasingMode = EasingMode.EaseOut };
        rig.Shift.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(-8, 0, Motion.Time(200)) { EasingFunction = ease, FillBehavior = FillBehavior.Stop });
        rig.Scale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(0.94, 1, Motion.Time(200)) { EasingFunction = ease, FillBehavior = FillBehavior.Stop });
        element.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, Motion.Time(110)) { FillBehavior = FillBehavior.Stop });
    }
}

using KanbanCards.Models;
using System;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;
using KanbanCards.Services;

namespace KanbanCards.Views;

public enum ReminderAnswer { None, Dismiss, Snooze, Open }

public partial class ReminderToast : Window
{
    /// <summary>What the user chose; stays <see cref="ReminderAnswer.None"/> when the app closed the toast.</summary>
    public ReminderAnswer Answer { get; private set; }

    public ReminderToast(Note note)
    {
        InitializeComponent();
        new WindowMotion(this, Card, new Pose(X: 110, Scale: 0.92), new Pose(X: 80)).LeaveOnClosing();
        Loaded += (_, _) => Ring();
        DueText.Text = $"Due {note.DueInSentence}";
        TitleText.Text = note.SingleLineTitle;
        DetailText.Text = note.Description.Split('\n').Select(line => line.Trim()).FirstOrDefault(line => line.Length > 0) ?? string.Empty;
        DetailText.Visibility = DetailText.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        try { ColorStrip.Background = new BrushConverter().ConvertFromString(note.Color) as Brush; }
        catch (FormatException) { }
    }

    private void Snooze_Click(object sender, RoutedEventArgs e) => CloseWith(ReminderAnswer.Snooze);
    private void Dismiss_Click(object sender, RoutedEventArgs e) => CloseWith(ReminderAnswer.Dismiss);
    private void Open_Click(object sender, RoutedEventArgs e) => CloseWith(ReminderAnswer.Open);

    /// <summary>The bell swings together with the sound.</summary>
    private void Ring()
    {
        if (!Motion.IsOn) return;
        var swing = new DoubleAnimationUsingKeyFrames { BeginTime = Motion.Time(220), RepeatBehavior = new RepeatBehavior(2), FillBehavior = FillBehavior.Stop };
        var at = 0;
        foreach (var angle in new[] { 0, 24, -20, 15, -10, 5, 0, 0 })
            swing.KeyFrames.Add(new EasingDoubleKeyFrame(angle, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(90 * at++)), new SineEase { EasingMode = EasingMode.EaseInOut }));
        BellTilt.BeginAnimation(RotateTransform.AngleProperty, swing);
    }

    private void CloseWith(ReminderAnswer answer)
    {
        Answer = answer;
        Close();
    }
}

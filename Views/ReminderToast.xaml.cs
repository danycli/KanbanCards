using KanbanCards.Models;
using System;
using System.Linq;
using System.Windows;
using System.Windows.Media;

namespace KanbanCards.Views;

public enum ReminderAnswer { None, Dismiss, Snooze, Open }

public partial class ReminderToast : Window
{
    /// <summary>What the user chose; stays <see cref="ReminderAnswer.None"/> when the app closed the toast.</summary>
    public ReminderAnswer Answer { get; private set; }

    public ReminderToast(Note note)
    {
        InitializeComponent();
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

    private void CloseWith(ReminderAnswer answer)
    {
        Answer = answer;
        Close();
    }
}

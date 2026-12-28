using System;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using KanbanCards.ViewModels;

namespace KanbanCards.Views;

public enum PromptKind { Question, Danger, Error }

/// <summary>The app's one modal prompt, used for every question and error so they all look and behave alike.</summary>
public partial class PromptDialog : Window
{
    private readonly WindowMotion _motion;
    private int _choice = -1;
    internal int Choice => _choice;

    /// <param name="buttons">Left to right. The last is the primary answer; the first is also chosen by Escape.</param>
    internal PromptDialog(PromptKind kind, string title, string message, params string[] buttons)
    {
        InitializeComponent();
        _motion = new WindowMotion(this, Card, new Pose(Y: 14, Scale: 0.86), new Pose(Y: 6, Scale: 0.92)) { ExitTime = 120 }.LeaveOnClosing();
        Title = title;
        TitleText.Text = title;
        MessageText.Text = message;
        AutomationProperties.SetHelpText(this, message);

        Glyph.Text = kind switch { PromptKind.Danger => "\uE74D", PromptKind.Error => "\uE783", _ => "\uE9CE" };
        Glyph.Foreground = (Brush)FindResource(kind == PromptKind.Question ? "AccentBrush" : "DangerBrush");
        Badge.Background = (Brush)FindResource(kind == PromptKind.Question ? "AccentSoftBrush" : "DangerSoftBrush");

        for (var index = 0; index < buttons.Length; index++)
        {
            var choice = index;
            var isPrimary = index == buttons.Length - 1;
            var button = new Button
            {
                Content = buttons[index],
                MinWidth = 84,
                FontSize = 13,
                Margin = new Thickness(index == 0 ? 0 : 8, 0, 0, 0),
                IsCancel = index == 0,
                IsDefault = isPrimary && kind != PromptKind.Danger,
                Style = (Style)FindResource(!isPrimary ? "SecondaryButtonStyle" : kind == PromptKind.Danger ? "DangerButtonStyle" : "PrimaryButtonStyle")
            };
            button.Click += (_, _) =>
            {
                if (_motion.IsLeaving) return; // The first answer counts.
                _choice = choice;
                DialogResult = true;
            };
            Buttons.Children.Add(button);
        }
        // A stray Enter must not delete anything, so a dangerous prompt starts on its safe answer.
        var answers = Buttons.Children.OfType<Button>().ToList();
        Loaded += (_, _) => (kind == PromptKind.Danger ? answers.First() : answers.Last()).Focus();
    }

    /// <summary>Returns the index of the chosen button, or 0 when the dialog was closed without an answer. So 0 must be the safe one.</summary>
    public static int Ask(Window? owner, PromptKind kind, string title, string message, params string[] buttons)
    {
        var dialog = new PromptDialog(kind, title, message, buttons);
        owner ??= Application.Current?.Windows.OfType<Window>().FirstOrDefault(window => window.IsActive);
        if (owner is { IsVisible: true })
        {
            dialog.Owner = owner;
            dialog.WindowStartupLocation = WindowStartupLocation.CenterOwner;
        }
        else
        {
            dialog.WindowStartupLocation = WindowStartupLocation.CenterScreen;
        }
        dialog.ShowDialog();
        return Math.Max(0, dialog._choice);
    }

    public static bool ConfirmDelete(Window? owner, string cardTitle) => Ask(owner, PromptKind.Danger, "Delete this card?",
        string.IsNullOrWhiteSpace(cardTitle) ? "It will be permanently deleted." : $"“{cardTitle}” will be permanently deleted. Archive it instead if you may need it again.",
        "Cancel", "Delete") == 1;

    public static DraftDecision AskAboutDraft(Window? owner) => Ask(owner, PromptKind.Question, "Save this card?",
        "You have written something that is not on your board yet.", "Keep editing", "Discard", "Save") switch
    {
        2 => DraftDecision.Save,
        1 => DraftDecision.Discard,
        _ => DraftDecision.KeepEditing
    };

    public static void ShowError(Window? owner, string title, string message) => Ask(owner, PromptKind.Error, title, message, "Close");

    private void Window_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed) _motion.DragMove(maxTilt: 1.6);
    }
}

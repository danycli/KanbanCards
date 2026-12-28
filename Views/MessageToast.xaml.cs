using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace KanbanCards.Views;

public partial class MessageToast : Window
{
    public MessageToast(string title, string message, bool isSuccess)
    {
        InitializeComponent();
        new WindowMotion(this, Card, new Pose(X: 90, Scale: 0.94), new Pose(X: 70)).LeaveOnClosing();
        TitleText.Text = title;
        MessageText.Text = message;
        Glyph.Text = isSuccess ? "\uE73E" : "\uE946";
        Glyph.Foreground = (Brush)FindResource(isSuccess ? "SuccessBrush" : "MutedBrush");
        Badge.Background = (Brush)FindResource(isSuccess ? "SuccessSoftBrush" : "SurfaceBrush");
    }

    private void Toast_Click(object sender, MouseButtonEventArgs e) => Close();
}

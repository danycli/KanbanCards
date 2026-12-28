using System;
using System.Windows;
using System.Windows.Threading;

namespace KanbanCards.Views;

public partial class UpToDateNoticeWindow : Window
{
    private const double ScreenMargin = 16.0;
    private DispatcherTimer? _autoCloseTimer;

    public UpToDateNoticeWindow()
    {
        InitializeComponent();
        new WindowMotion(this, CardRoot, new Pose(X: 90, Scale: 0.94), new Pose(X: 70)).LeaveOnClosing();
        SizeChanged += (_, _) => PositionBottomRight();
    }

    public UpToDateNoticeWindow(string version, string? message = null) : this()
    {
        VersionText.Text = version.StartsWith("v", StringComparison.OrdinalIgnoreCase) ? version : $"v{version}";
        if (!string.IsNullOrWhiteSpace(message))
        {
            MessageText.Text = message;
        }

        // Auto-close after 5 seconds if not interacted with
        _autoCloseTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
        _autoCloseTimer.Tick += (_, _) =>
        {
            _autoCloseTimer.Stop();
            Close();
        };
        _autoCloseTimer.Start();
    }

    private void Window_Loaded(object sender, RoutedEventArgs e)
    {
        PositionBottomRight();
    }

    private void PositionBottomRight()
    {
        var workArea = SystemParameters.WorkArea;
        var width = (ActualWidth > 0 && !double.IsNaN(ActualWidth)) ? ActualWidth : (double.IsNaN(Width) ? 360 : Width);
        var height = (ActualHeight > 0 && !double.IsNaN(ActualHeight)) ? ActualHeight : 180;

        Left = workArea.Right - width - ScreenMargin;
        Top = workArea.Bottom - height - ScreenMargin;
    }

    private void CloseButton_Click(object sender, RoutedEventArgs e)
    {
        _autoCloseTimer?.Stop();
        Close();
    }
}

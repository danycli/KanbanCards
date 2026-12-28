using System;
using System.Windows;
using System.Windows.Input;
using KanbanCards.ViewModels;

namespace KanbanCards.Views;

/// <summary>The panel that opens above the tray icon. It goes away as soon as anything else is clicked.</summary>
public partial class TrayMenuWindow : Window
{
    private const double Gap = 12;
    private bool _isClosing;

    public TrayMenuWindow(TrayMenuViewModel viewModel)
    {
        InitializeComponent();
        DataContext = viewModel;
        Glass.Attach(this);
        _ = new MoveSway(this, Body);
        viewModel.Chosen += CloseOnce;
        Deactivated += (_, _) => CloseOnce();
        Closing += (_, _) => _isClosing = true;
    }

    /// <summary>Shows the panel above a point, inside the given part of the screen.</summary>
    public void ShowAt(Point anchor, Rect area)
    {
        Left = Math.Clamp(anchor.X - Width / 2, area.Left + Gap, Math.Max(area.Left + Gap, area.Right - Width - Gap));
        MaxHeight = Math.Max(MinHeight, area.Height - 2 * Gap);
        void Place(double height) => Top = Math.Clamp(anchor.Y - height - Gap, area.Top + Gap, Math.Max(area.Top + Gap, area.Bottom - height - Gap));
        Place(480);
        Show();
        // Its real height is known once it has been laid out, which is still before anything is drawn.
        UpdateLayout();
        Place(ActualHeight);
        Activate();
        NewCardButton.Focus();
    }

    private void CloseOnce()
    {
        if (!_isClosing) Close(); // Closing also deactivates.
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        base.OnPreviewKeyDown(e);
        if (e.Key != Key.Escape) return;
        CloseOnce();
        e.Handled = true;
    }
}

using System;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Input;
using KanbanCards.Models;
using KanbanCards.Services;
using KanbanCards.Views;
using KanbanCards.ViewModels;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Win32;
using System.IO;
using System.Diagnostics;
using Microsoft.EntityFrameworkCore;

namespace KanbanCards;

public partial class MainWindow : Window
{
    private readonly IServiceProvider _serviceProvider;
    private Point _dragStartPoint;
    private Note? _dragNote;
    private ListBox? _dragSourceLane;
    private bool _dragInProgress;
    private DropIndicator? _dropIndicator;

    private void CloseDataMenu()
    {
        if (DataContext is MainViewModel viewModel)
            viewModel.IsDataMenuOpen = false;
    }

    private void TemplateMenu_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: string template } || DataContext is not MainViewModel viewModel)
            return;

        viewModel.CreateTemplateCommand.Execute(template);
    }

    private void TemplatePicker_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { ContextMenu: { } menu } button) return;

        if (menu.Items.Count == 0)
        {
            foreach (var (id, name) in NoteTemplateFactory.Templates)
            {
                var item = new MenuItem { Header = name, Tag = id };
                item.Click += TemplateMenu_Click;
                menu.Items.Add(item);
            }
        }
        menu.PlacementTarget = button;
        menu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
        menu.IsOpen = true;
    }

    private async void ExportJson_Click(object sender, RoutedEventArgs e)
    {
        CloseDataMenu();
        var dialog = new SaveFileDialog { Title = "Export Kanban Cards", Filter = "JSON export (*.json)|*.json", FileName = $"kanban-cards-{DateTime.Now:yyyy-MM-dd}.json", DefaultExt = ".json", AddExtension = true };
        if (dialog.ShowDialog(this) != true) return;
        try { await ((MainViewModel)DataContext).ExportJsonAsync(dialog.FileName); AppToastService.Show("JSON export complete", Path.GetFileName(dialog.FileName)); }
        catch (Exception ex) { PromptDialog.ShowError(this, "Export failed", ex.Message); }
    }

    private async void ExportMarkdown_Click(object sender, RoutedEventArgs e)
    {
        CloseDataMenu();
        var dialog = new SaveFileDialog { Title = "Export Kanban Cards", Filter = "Markdown file (*.md)|*.md", FileName = $"kanban-cards-{DateTime.Now:yyyy-MM-dd}.md", DefaultExt = ".md", AddExtension = true };
        if (dialog.ShowDialog(this) != true) return;
        try { await ((MainViewModel)DataContext).ExportMarkdownAsync(dialog.FileName); AppToastService.Show("Markdown export complete", Path.GetFileName(dialog.FileName)); }
        catch (Exception ex) { PromptDialog.ShowError(this, "Export failed", ex.Message); }
    }

    private async void ImportJson_Click(object sender, RoutedEventArgs e)
    {
        CloseDataMenu();
        var dialog = new OpenFileDialog { Title = "Import Kanban Cards", Filter = "Kanban Cards JSON (*.json)|*.json", CheckFileExists = true };
        if (dialog.ShowDialog(this) != true) return;
        try
        {
            var vm = (MainViewModel)DataContext;
            var preview = await vm.PreviewImportAsync(dialog.FileName);
            if (preview.NewNotes == 0)
            {
                AppToastService.Show("Nothing new to import", "Every card in this file is already on the board.", false);
                return;
            }
            var details = preview.Duplicates > 0 ? $" {preview.Duplicates} already on the board will be skipped." : string.Empty;
            var sample = string.IsNullOrWhiteSpace(preview.SampleTitles) ? string.Empty : $"\n\n{preview.SampleTitles}";
            var cards = preview.NewNotes == 1 ? "1 card" : $"{preview.NewNotes} cards";
            if (PromptDialog.Ask(this, PromptKind.Question, $"Import {cards}?", $"Your existing cards stay in place.{details}{sample}", "Cancel", "Import") != 1) return;
            var count = await vm.ImportJsonAsync(dialog.FileName);
            AppToastService.Show("Import complete", count == 1 ? "Added 1 card." : $"Added {count} cards.");
        }
        catch (Exception ex) { PromptDialog.ShowError(this, "Import failed", $"Your cards were left unchanged. {ex.Message}"); }
    }

    private async void RestoreBackup_Click(object sender, RoutedEventArgs e)
    {
        CloseDataMenu();
        var backup = DatabaseBackupService.FindLatestBackup(ApplicationDataPaths.DatabasePath);
        if (backup == null)
        {
            AppToastService.Show("No backup yet", "A backup is made automatically every day you change something.", false);
            return;
        }

        var taken = backup.CreationTime;
        if (PromptDialog.Ask(this, PromptKind.Danger, "Restore the latest backup?",
                $"The board goes back to how it was on {taken:MMMM d} at {taken:t}. A safety copy of your current cards is kept in the backup folder.",
                "Cancel", "Restore") != 1) return;
        try
        {
            // An open editor would save its old text into the restored board.
            if (!await _serviceProvider.GetRequiredService<IEditorService>().CloseAllAsync()) return;

            DatabaseBackupService.RestoreLatestBackup(ApplicationDataPaths.DatabasePath, () =>
            {
                var factory = _serviceProvider.GetRequiredService<IDbContextFactory<Data.KanbanCardsDbContext>>();
                using var context = factory.CreateDbContext();
                context.Database.Migrate();
            });
            await ((MainViewModel)DataContext).LoadNotesAsync();
            await _serviceProvider.GetRequiredService<EdgeStackViewModel>().LoadNotesAsync();
            AppToastService.Show("Backup restored", $"Your board is back to {taken:MMMM d}, {taken:t}.");
        }
        catch (Exception ex) { PromptDialog.ShowError(this, "Restore failed", $"Your current cards were kept. {ex.Message}"); }
    }

    private void OpenBackupFolder_Click(object sender, RoutedEventArgs e)
    {
        CloseDataMenu();
        try
        {
            var path = ApplicationDataPaths.BackupDirectory;
            Directory.CreateDirectory(path);
            var startInfo = new ProcessStartInfo("explorer.exe") { UseShellExecute = true };
            startInfo.ArgumentList.Add(path);
            Process.Start(startInfo);
        }
        catch (Exception ex) { PromptDialog.ShowError(this, "Could not open the backup folder", ex.Message); }
    }

    public MainWindow(MainViewModel viewModel, IServiceProvider serviceProvider)
        : this(viewModel, serviceProvider, true)
    {
    }

    internal MainWindow(MainViewModel viewModel, IServiceProvider serviceProvider, bool initializeComponent)
    {
        if (initializeComponent)
        {
            InitializeComponent();
            Glass.Attach(this);
            _ = new MoveSway(this, InboxLane, NextLane, DoingLane, DoneLane);
            _ = new BoardMotion(CardOverlay, GetLaneLists(), new[] { viewModel.InboxNotes, viewModel.NextNotes, viewModel.DoingNotes, viewModel.DoneNotes });
            StateChanged += (_, _) => FitMaximized();
        }
        _serviceProvider = serviceProvider;
        DataContext = viewModel;
        Activated += (_, _) => viewModel.RefreshTimeLabels();
    }

    /// <summary>A maximized window reaches over the screen by the width of its frame, which must not cut anything off.</summary>
    private void FitMaximized() => Frame.Margin = WindowState != WindowState.Maximized ? new Thickness() : new Thickness(
        SystemParameters.WindowResizeBorderThickness.Left + 4, SystemParameters.WindowResizeBorderThickness.Top + 4,
        SystemParameters.WindowResizeBorderThickness.Right + 4, SystemParameters.WindowResizeBorderThickness.Bottom + 4);

    private void Maximize_Click(object sender, RoutedEventArgs e) =>
        WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;

    private void Settings_Click(object sender, RoutedEventArgs e)
    {
        var existing = Application.Current?.Windows.OfType<SettingsWindow>().FirstOrDefault();
        if (existing != null)
        {
            if (existing.WindowState == WindowState.Minimized)
            {
                existing.WindowState = WindowState.Normal;
            }
            existing.Activate();
            return;
        }

        ModalDimmer.Visibility = Visibility.Visible;
        UpdateLayout();
        try
        {
            var settingsWindow = _serviceProvider.GetRequiredService<SettingsWindow>();
            settingsWindow.Owner = this;
            settingsWindow.ShowDialog();
        }
        finally
        {
            ModalDimmer.Visibility = Visibility.Collapsed;
        }
    }

    private void Minimize_Click(object sender, RoutedEventArgs e)
    {
        WindowState = WindowState.Minimized;
    }

    private void Close_Click(object sender, RoutedEventArgs e)
    {
        Close();
    }

    private void NoteCard_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (_dragInProgress ||
            e.OriginalSource is DependencyObject source &&
            (FindVisualAncestor<ComboBox>(source) != null || FindVisualAncestor<Button>(source) != null))
            return;

        if (sender is FrameworkElement { DataContext: Note note } && DataContext is MainViewModel viewModel)
        {
            viewModel.EditNoteCommand.Execute(note);
            e.Handled = true;
        }
    }

    private async void StatusCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (sender is not ComboBox combo || combo.DataContext is not Note note ||
            combo.SelectedItem is not NoteStatus status || note.Status == status ||
            DataContext is not MainViewModel viewModel)
            return;

        await viewModel.MoveNoteToStatusAsync(note, status);
        // Shows the stored lane again if the move did not go through.
        combo.GetBindingExpression(System.Windows.Controls.Primitives.Selector.SelectedItemProperty)?.UpdateTarget();
    }

    private void Lane_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (sender is not ListBox selectedLane || selectedLane.SelectedItem == null)
            return;

        foreach (var lane in GetLaneLists())
        {
            if (!ReferenceEquals(lane, selectedLane))
                lane.SelectedItem = null;
        }
    }

    private void Lane_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is not ListBox lane || DataContext is not MainViewModel viewModel || !viewModel.CanReorder ||
            e.OriginalSource is not DependencyObject source ||
            FindVisualAncestor<ComboBox>(source) != null || FindVisualAncestor<Button>(source) != null)
        {
            _dragNote = null;
            _dragSourceLane = null;
            return;
        }

        if (ItemsControl.ContainerFromElement(lane, source) is ListBoxItem container && container.DataContext is Note note)
        {
            _dragNote = note;
            _dragSourceLane = lane;
            _dragStartPoint = e.GetPosition(lane);
        }
    }

    private void Lane_PreviewMouseMove(object sender, MouseEventArgs e)
    {
        if (sender is not ListBox lane || !ReferenceEquals(lane, _dragSourceLane) || _dragNote == null ||
            e.LeftButton != MouseButtonState.Pressed)
            return;

        var current = e.GetPosition(lane);
        if (Math.Abs(current.X - _dragStartPoint.X) < SystemParameters.MinimumHorizontalDragDistance &&
            Math.Abs(current.Y - _dragStartPoint.Y) < SystemParameters.MinimumVerticalDragDistance)
            return;

        _dragInProgress = true;
        try
        {
            var data = new DataObject(typeof(Note), _dragNote);
            DragDrop.DoDragDrop(lane, data, DragDropEffects.Move);
        }
        finally
        {
            ShowDropIndicator(null, 0);
            _dragInProgress = false;
            _dragNote = null;
            _dragSourceLane = null;
        }
    }

    private void Lane_DragOver(object sender, DragEventArgs e)
    {
        e.Handled = true;
        if (sender is not ListBox lane || e.Data.GetData(typeof(Note)) is not Note ||
            DataContext is not MainViewModel { CanReorder: true })
        {
            e.Effects = DragDropEffects.None;
            return;
        }

        e.Effects = DragDropEffects.Move;
        var pointer = e.GetPosition(lane);
        ShowDropIndicator(lane, FindDropPosition(lane, pointer.Y).LineY);

        // Long lanes scroll while a card is held near their top or bottom edge.
        if (FindVisualChild<ScrollViewer>(lane) is { } scroller)
        {
            if (pointer.Y < 30) scroller.ScrollToVerticalOffset(scroller.VerticalOffset - 10);
            else if (pointer.Y > lane.ActualHeight - 30) scroller.ScrollToVerticalOffset(scroller.VerticalOffset + 10);
        }
    }

    private void Lane_DragLeave(object sender, DragEventArgs e) => ShowDropIndicator(null, 0);

    private async void Lane_Drop(object sender, DragEventArgs e)
    {
        e.Handled = true;
        ShowDropIndicator(null, 0);
        if (sender is not ListBox { Tag: NoteStatus status } lane || e.Data.GetData(typeof(Note)) is not Note dragged ||
            DataContext is not MainViewModel { CanReorder: true } viewModel)
            return;

        var before = FindDropPosition(lane, e.GetPosition(lane).Y).Before;
        if (before?.Id == dragged.Id) return; // Dropped where it already was.
        await viewModel.MoveNoteToLaneAsync(dragged, status, before?.Id);
    }

    /// <summary>The card a drop at this height goes in front of (none: the end of the lane), and where to draw the line.</summary>
    private static (Note? Before, double LineY) FindDropPosition(ListBox lane, double y)
    {
        var end = 1.0;
        for (var i = 0; i < lane.Items.Count; i++)
        {
            if (lane.ItemContainerGenerator.ContainerFromIndex(i) is not ListBoxItem { IsVisible: true } container) continue;
            var top = container.TranslatePoint(new Point(), lane).Y;
            if (y < top + container.ActualHeight / 2) return (lane.Items[i] as Note, top - 3);
            end = top + container.ActualHeight + 3;
        }
        return (null, end);
    }

    private void ShowDropIndicator(ListBox? lane, double y)
    {
        if (_dropIndicator != null && !ReferenceEquals(_dropIndicator.AdornedElement, lane))
        {
            _dropIndicator.Remove();
            _dropIndicator = null;
        }
        if (lane == null) return;
        _dropIndicator ??= DropIndicator.Attach(lane);
        _dropIndicator?.MoveTo(y);
    }

    private static T? FindVisualChild<T>(DependencyObject parent) where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is T match || (match = FindVisualChild<T>(child)!) != null) return match;
        }
        return null;
    }

    private ListBox[] GetLaneLists() => new[] { InboxListBox, NextListBox, DoingListBox, DoneListBox }
        .Where(list => list != null)
        .Cast<ListBox>()
        .ToArray();

    private Note? GetSelectedNote() => GetLaneLists()
        .Select(list => list.SelectedItem)
        .OfType<Note>()
        .FirstOrDefault();

    private static T? FindVisualAncestor<T>(DependencyObject? current) where T : DependencyObject
    {
        while (current != null)
        {
            if (current is T match)
                return match;
            current = current is Visual || current is System.Windows.Media.Media3D.Visual3D
                ? VisualTreeHelper.GetParent(current)
                : LogicalTreeHelper.GetParent(current);
        }
        return null;
    }

    /// <summary>Keys that act on the selected card must not fire while another control is using them.</summary>
    private static bool IsControlUsingKeys() => Keyboard.FocusedElement is
        System.Windows.Controls.Primitives.TextBoxBase or ComboBox or ComboBoxItem or
        System.Windows.Controls.Primitives.ButtonBase or MenuItem;

    private async Task MoveSelectedAsync(MainViewModel viewModel, Note note, int offset)
    {
        await viewModel.MoveNoteInLaneAsync(note, offset);
        var lane = GetLaneLists().FirstOrDefault(list => list.Items.Contains(note));
        if (lane == null) return;
        lane.SelectedItem = note;
        lane.ScrollIntoView(note);
        lane.UpdateLayout();
        (lane.ItemContainerGenerator.ContainerFromItem(note) as ListBoxItem)?.Focus();
    }

    internal void HandleClosing(System.ComponentModel.CancelEventArgs e)
    {
        if (!App.IsShuttingDown)
        {
            e.Cancel = true;
            this.Hide();
            return;
        }

        base.OnClosing(e);
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        HandleShortcut(e);
        if (!e.Handled) base.OnPreviewKeyDown(e);
    }

    private void HandleShortcut(KeyEventArgs e)
    {
        if (DataContext is not MainViewModel vm) return;
        var control = (Keyboard.Modifiers & ModifierKeys.Control) != 0;

        switch (e.Key)
        {
            case Key.Escape:
                // An open list or menu takes Escape first; then the search; then the window.
                if (Keyboard.FocusedElement is ComboBoxItem or ComboBox { IsDropDownOpen: true }) return;
                if (vm.IsDataMenuOpen) vm.IsDataMenuOpen = false;
                else if (!string.IsNullOrEmpty(vm.SearchText)) vm.ClearSearchCommand.Execute(null);
                else Close();
                break;
            case Key.F when control && SearchInput != null:
                SearchInput.Focus();
                SearchInput.SelectAll();
                break;
            case Key.N when control:
                vm.AddNoteCommand.Execute(null);
                break;
            case Key.Up or Key.Down when control && !IsControlUsingKeys() && vm.CanReorder && GetSelectedNote() is { } note:
                _ = MoveSelectedAsync(vm, note, e.Key == Key.Up ? -1 : 1);
                break;
            case Key.Enter when !IsControlUsingKeys() && GetSelectedNote() is { } note:
                vm.EditNoteCommand.Execute(note);
                break;
            case Key.Delete when !IsControlUsingKeys() && GetSelectedNote() is { } note:
                if (PromptDialog.ConfirmDelete(this, note.SingleLineTitle)) vm.DeleteNoteCommand.Execute(note);
                break;
            default:
                return;
        }
        e.Handled = true;
    }

    protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        HandleClosing(e);
    }
}

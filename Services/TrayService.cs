using H.NotifyIcon;
using KanbanCards.ViewModels;
using Microsoft.Extensions.DependencyInjection;
using System;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;

namespace KanbanCards.Services;

public interface ITrayService
{
    void Initialize();
    void Shutdown();
    void OpenMainWindow();
    void OpenSettingsWindow();
}

public class TrayService : ITrayService
{
    private TaskbarIcon? _taskbarIcon;
    private Views.TrayMenuWindow? _menu;
    private long _menuOpenedAt = -1000;
    private readonly IServiceProvider _serviceProvider;

    public TrayService(IServiceProvider serviceProvider)
    {
        _serviceProvider = serviceProvider;
    }

    public void Initialize()
    {
        _taskbarIcon = new TaskbarIcon
        {
            ToolTipText = "Kanban Cards"
        };

        try
        {
            // The size the taskbar asks for; a larger picture would be scaled down and lose its edges.
            using var stream = Application.GetResourceStream(new Uri("pack://application:,,,/KanbanCards;component/AppIcon.ico")).Stream;
            var size = (int)SystemParameters.SmallIconWidth is > 0 and var width ? width : 16;
            var scale = VisualTreeHelper.GetDpi(new DrawingVisual()).DpiScaleX;
            _taskbarIcon.Icon = new System.Drawing.Icon(stream, (int)Math.Round(size * scale), (int)Math.Round(size * scale));
        }
        catch (Exception ex) { AppLog.Write($"[TRAY WARNING] Could not load the icon: {ex.Message}"); }

        _taskbarIcon.TrayRightMouseUp += (_, _) => OpenMenu(atPointer: true);
        _taskbarIcon.TrayKeyboardContextMenu += (_, _) => OpenMenu(atPointer: false);
        _taskbarIcon.TrayLeftMouseUp += (_, _) => OpenMainWindow();
        _taskbarIcon.TrayKeyboardSelect += (_, _) => OpenMainWindow();
        _taskbarIcon.Visibility = Visibility.Visible;
        try
        {
            _taskbarIcon.ForceCreate(false);
        }
        catch (Exception ex)
        {
            AppLog.Write($"[TRAY WARNING] ForceCreate non-fatal error: {ex.Message}");
        }
    }

    /// <summary>Opens the panel with everything the tray icon offers.</summary>
    internal async void OpenMenu(bool atPointer)
    {
        try
        {
            // Windows reports one right click twice, as a click and as a request for the menu.
            if (Environment.TickCount64 - _menuOpenedAt < 400) return;
            if (_menu != null) { _menu.Close(); return; }
            _menuOpenedAt = Environment.TickCount64;
            var model = CreateMenuModel();
            var menu = new Views.TrayMenuWindow(model);
            _menu = menu;
            menu.Closed += (_, _) => _menu = null;
            var area = EditorService.GetTargetWorkArea(out var pointer);
            menu.ShowAt(atPointer ? pointer : area.BottomRight, area);
            model.Summarize(await _serviceProvider.GetRequiredService<INoteService>().GetAllNotesAsync());
        }
        catch (Exception ex) { AppLog.Write($"[TRAY] Could not open the menu: {ex}"); }
    }

    internal TrayMenuViewModel CreateMenuModel()
    {
        var updates = _serviceProvider.GetRequiredService<IUpdateService>();
        return new TrayMenuViewModel(_serviceProvider.GetRequiredService<ISettingsService>(), updates.CurrentVersion,
            newCard: () => _serviceProvider.GetRequiredService<IEditorService>().OpenEditor(new Models.Note(), true),
            openBoard: OpenMainWindow,
            capture: CaptureClipboard,
            openSettings: OpenSettingsWindow,
            checkForUpdates: () => _ = CheckForUpdatesAsync(updates),
            exit: App.RequestExit,
            newFromTemplate: OpenTemplate);
    }

    private static async Task CheckForUpdatesAsync(IUpdateService updates)
    {
        try
        {
            if (await updates.CheckForUpdatesAsync(manual: true) is { } update) App.ShowUpdateNotice(updates, update);
            else App.ShowUpToDateNotice(updates.CurrentVersion, updates.StatusMessage);
        }
        catch (Exception ex) { AppLog.Write($"[TRAY] Update check failed: {ex.Message}"); }
    }

    private void OpenTemplate(string templateId) =>
        _serviceProvider.GetRequiredService<IEditorService>().OpenEditor(NoteTemplateFactory.Create(templateId), true);

    private void CaptureClipboard()
    {
        try
        {
            if (!System.Windows.Clipboard.ContainsText())
            {
                AppToastService.Show("Nothing to capture", "Copy some text first, then capture it as a card.", false);
                return;
            }
            var text = System.Windows.Clipboard.GetText(System.Windows.TextDataFormat.UnicodeText);
            if (string.IsNullOrWhiteSpace(text)) return;
            if (text.Length > 20000)
            {
                if (Views.PromptDialog.Ask(null, Views.PromptKind.Question, "Capture part of this text?",
                        "The clipboard text is long. Only the first 20,000 characters fit on a card.", "Cancel", "Capture") != 1) return;
                text = text[..20000];
            }
            var lines = text.Replace("\r\n", "\n").Split('\n');
            var first = Array.FindIndex(lines, line => !string.IsNullOrWhiteSpace(line));
            if (first < 0) return;
            var title = lines[first].Trim();
            var description = string.Join(Environment.NewLine, lines.Skip(first + 1)).Trim();
            if (title.Length > 100) { description = title[100..] + Environment.NewLine + description; title = title[..100]; }
            _serviceProvider.GetRequiredService<IEditorService>().OpenEditor(new Models.Note { Title = title, Description = description }, true);
        }
        catch (Exception ex)
        {
            AppLog.Write($"[CLIPBOARD CAPTURE] {ex.Message}");
            AppToastService.Show("Could not read the clipboard", "Another app may be using it. Please try again.", false);
        }
    }

    public void OpenMainWindow()
    {
        var mainWindow = _serviceProvider.GetRequiredService<MainWindow>();
        mainWindow.Show();
        mainWindow.Activate();
        if (mainWindow.WindowState == WindowState.Minimized)
        {
            mainWindow.WindowState = WindowState.Normal;
        }
        var vm = mainWindow.DataContext as MainViewModel;
        if (vm != null) _ = vm.LoadNotesAsync();
    }

    public void OpenSettingsWindow()
    {
        var existing = Application.Current?.Windows.OfType<Views.SettingsWindow>().FirstOrDefault();
        if (existing != null)
        {
            if (existing.WindowState == WindowState.Minimized)
            {
                existing.WindowState = WindowState.Normal;
            }
            existing.Activate();
            return;
        }

        var settingsWindow = _serviceProvider.GetRequiredService<Views.SettingsWindow>();
        settingsWindow.WindowStartupLocation = WindowStartupLocation.CenterScreen;
        settingsWindow.Show();
        settingsWindow.Activate();
    }

    public void Shutdown()
    {
        _taskbarIcon?.Dispose();
    }
}

using System.Windows;
using Microsoft.Extensions.DependencyInjection;
using KanbanCards.Data;
using KanbanCards.Services;
using Microsoft.EntityFrameworkCore;
using System.IO;
using System;
using System.Linq;

namespace KanbanCards;

public partial class App : Application
{
    public static bool IsShuttingDown { get; set; } = false;
    private readonly ServiceProvider _services;
    private ISingleInstanceService? _singleInstanceService;

    public App()
    {
        // Global exception safety for long-running stability
        this.DispatcherUnhandledException += (sender, args) =>
        {
            AppLog.Write($"[UNHANDLED DISPATCHER EXCEPTION] {args.Exception}");
            args.Handled = true; // Prevent app crash
        };

        AppDomain.CurrentDomain.UnhandledException += (sender, args) =>
        {
            AppLog.Write($"[UNHANDLED DOMAIN EXCEPTION] {args.ExceptionObject}");
            AppLog.Flush();
        };

        System.Threading.Tasks.TaskScheduler.UnobservedTaskException += (sender, args) =>
        {
            AppLog.Write($"[UNOBSERVED TASK EXCEPTION] {args.Exception}");
            args.SetObserved(); // Prevent app crash on background task failure
        };

        _services = new ServiceCollection()
            .AddDbContextFactory<KanbanCardsDbContext>()
            .AddSingleton<INoteService, NoteService>()
            .AddSingleton<IReminderService, ReminderService>()
            .AddSingleton<QuickCaptureHotkeyService>()
            .AddSingleton<IEditorService, EditorService>()
            .AddSingleton<ISettingsService, SettingsService>()
            .AddSingleton<IStartupService, StartupService>()
            .AddSingleton<ITrayService, TrayService>()
            .AddSingleton<IFullScreenMonitorService, FullScreenMonitorService>()
            .AddSingleton<IUpdateService, UpdateService>()
            .AddSingleton<ViewModels.MainViewModel>()
            .AddSingleton<MainWindow>()
            .AddSingleton<ViewModels.EdgeStackViewModel>()
            .AddSingleton<Views.EdgeStackWindow>()
            .AddTransient<ViewModels.SettingsViewModel>()
            .AddTransient<Views.SettingsWindow>()
            .BuildServiceProvider();
    }

    /// <summary>The one way to quit: open cards are stored before their windows are torn down.</summary>
    public static void RequestExit()
    {
        if (Current is not App app || IsShuttingDown) { Current?.Shutdown(); return; }
        app.PrepareForShutdown();
        app.Shutdown();
    }

    private void PrepareForShutdown()
    {
        if (IsShuttingDown) return;
        try { _services.GetRequiredService<IEditorService>().SaveAllBeforeShutdown(); }
        catch (Exception ex) { AppLog.Write($"[SHUTDOWN] Could not save open cards: {ex}"); }
        IsShuttingDown = true;
    }

    protected override void OnSessionEnding(SessionEndingCancelEventArgs e)
    {
        PrepareForShutdown();
        AppLog.Flush();
        base.OnSessionEnding(e);
    }

    private readonly bool _resourcesOnly;

    /// <summary>For tests: WPF starts an application as soon as it is created, but they need only its styles.</summary>
    internal App(bool resourcesOnly) : this() => _resourcesOnly = resourcesOnly;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        if (_resourcesOnly) return;
        _singleInstanceService = new SingleInstanceService();
        if (!_singleInstanceService.TryAcquire())
        {
            AppLog.Write("[SINGLE INSTANCE] Another instance of Kanban Cards is already running. Signaling window activation and exiting.");
            _singleInstanceService.SignalExistingInstance();
            _singleInstanceService.Dispose();
            _singleInstanceService = null;
            Shutdown();
            return;
        }

        try
        {
            _singleInstanceService.RegisterWakeupHandler(() => UiThread.Post(() =>
                _services.GetRequiredService<ITrayService>().OpenMainWindow()));

            PrepareDatabase();
            Motion.Preferences = _services.GetRequiredService<ISettingsService>().LoadSettings;

            var fullScreenMonitor = _services.GetRequiredService<IFullScreenMonitorService>();
            fullScreenMonitor.Start();

            var trayService = _services.GetRequiredService<ITrayService>();
            trayService.Initialize();
            _services.GetRequiredService<QuickCaptureHotkeyService>().Start();
            _services.GetRequiredService<IReminderService>().Start();

            var settings = _services.GetRequiredService<ISettingsService>().LoadSettings();
            var edgeStack = _services.GetRequiredService<Views.EdgeStackWindow>();
            if (settings.ShowNotesOnDesktop && !fullScreenMonitor.IsFullScreenActive) edgeStack.Show();
            if (!settings.LaunchMinimizedToTray) trayService.OpenMainWindow();

            var updateService = _services.GetRequiredService<IUpdateService>();
            updateService.UpdateAvailable += (_, updateInfo) => ShowUpdateNotice(updateService, updateInfo);
            updateService.StartBackgroundChecks();
        }
        catch (Exception ex)
        {
            AppLog.Write($"[STARTUP EXCEPTION] {ex}");
            AppLog.Flush();
            Views.PromptDialog.ShowError(null, "Kanban Cards could not start",
                $"{ex.GetBaseException().Message}\n\nYour cards were not changed. Details are in {AppLog.FilePath}.");
            Shutdown(1);
        }
    }

    private void PrepareDatabase()
    {
        using var context = _services.GetRequiredService<IDbContextFactory<KanbanCardsDbContext>>().CreateDbContext();
        if (File.Exists(context.DbPath) && context.Database.GetPendingMigrations().Any())
        {
            var backupPath = DatabaseBackupService.CreatePreMigrationBackup(context.DbPath);
            AppLog.Write($"[DATABASE BACKUP] Pre-migration snapshot created at '{backupPath}'.");
        }
        context.Database.Migrate();
        context.Database.ExecuteSqlRaw("PRAGMA journal_mode=WAL;");

        var databasePath = context.DbPath;
        _ = System.Threading.Tasks.Task.Run(() =>
        {
            try { DatabaseBackupService.CreateDailyBackup(databasePath); }
            catch (Exception ex) { AppLog.Write($"[DATABASE BACKUP] Daily backup failed: {ex.Message}"); }
        });
    }

    protected override void OnExit(ExitEventArgs e)
    {
        IsShuttingDown = true;
        if (_singleInstanceService != null) // Otherwise startup never got past the single-instance check.
        {
            _services.GetRequiredService<IReminderService>().Stop();
            _services.GetRequiredService<ITrayService>().Shutdown();
            _singleInstanceService.Dispose();
            _singleInstanceService = null;
        }
        _services.Dispose(); // Stops the full-screen monitor, hotkey and update checks.
        AppLog.Flush();
        base.OnExit(e);
    }

    public static void ShowUpdateNotice(IUpdateService updateService, Models.UpdateInfo updateInfo)
    {
        var app = Current;
        if (app == null) return;

        AppLog.Write($"[UPDATE NOTICE] ShowUpdateNotice called for v{updateInfo.Version}");

        app.Dispatcher.InvokeAsync(() =>
        {
            foreach (Window w in app.Windows)
            {
                if (w is Views.UpdateNoticeWindow notice)
                {
                    AppLog.Write("[UPDATE NOTICE] UpdateNoticeWindow already open. Activating.");
                    notice.Activate();
                    return;
                }
            }

            AppLog.Write($"[UPDATE NOTICE] Creating and showing UpdateNoticeWindow for v{updateInfo.Version}");
            var vm = new ViewModels.UpdateNoticeViewModel(updateService, updateInfo);
            var noticeWindow = new Views.UpdateNoticeWindow(vm);
            noticeWindow.Show();
        });
    }

    public static void ShowUpToDateNotice(string currentVersion, string? message = null)
    {
        var app = Current;
        if (app == null) return;

        AppLog.Write($"[UPDATE NOTICE] ShowUpToDateNotice called: Current={currentVersion}, Msg={message}");

        app.Dispatcher.InvokeAsync(() =>
        {
            foreach (Window w in app.Windows)
            {
                if (w is Views.UpToDateNoticeWindow existing)
                {
                    existing.Activate();
                    return;
                }
            }

            var window = new Views.UpToDateNoticeWindow(currentVersion, message);
            window.Show();
        });
    }
}

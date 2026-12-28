using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using KanbanCards.Models;
using KanbanCards.ViewModels;
using KanbanCards.Views;
using Microsoft.Extensions.DependencyInjection;

namespace KanbanCards.Services;

public interface IEditorService
{
    void OpenEditor(Note note, bool isNew);
    bool IsNoteOpen(int noteId);

    /// <summary>Saves and closes every open editor. Returns false when one has to stay open.</summary>
    Task<bool> CloseAllAsync();

    /// <summary>Stores all unsaved text synchronously because the app is about to end.</summary>
    void SaveAllBeforeShutdown();
}

public class EditorService : IEditorService
{
    private readonly IServiceProvider _serviceProvider;
    private readonly List<INoteEditorWindow> _openWindows = new();
    private readonly Func<NoteEditorViewModel, INoteEditorWindow>? _windowFactory;

    public EditorService(IServiceProvider serviceProvider) : this(serviceProvider, null)
    {
    }

    public EditorService(IServiceProvider serviceProvider, Func<NoteEditorViewModel, INoteEditorWindow>? windowFactory)
    {
        _serviceProvider = serviceProvider;
        _windowFactory = windowFactory;
    }

    internal int OpenWindowsCount => _openWindows.Count;

    private void PurgeClosedWindows()
    {
        _openWindows.RemoveAll(w =>
        {
            if (w is NoteEditorWindow { IsLeaving: true }) return true; // Already saved; opening its card again needs a new window.
            if (w is Window win)
            {
                return !win.IsLoaded && win.Visibility != Visibility.Visible;
            }
            return false;
        });
    }

    public bool IsNoteOpen(int noteId)
    {
        if (noteId <= 0) return false;
        PurgeClosedWindows();
        return _openWindows.Any(w => !w.ViewModel.IsNew && w.ViewModel.Note.Id == noteId);
    }

    public async Task<bool> CloseAllAsync()
    {
        foreach (var window in _openWindows.ToList())
        {
            if (!await window.ViewModel.TryApproveCloseAsync())
            {
                window.PlayPopAnimation();
                return false;
            }
            window.Close();
        }
        return true;
    }

    public void SaveAllBeforeShutdown()
    {
        foreach (var window in _openWindows.ToList()) window.ViewModel.SaveBeforeShutdown();
    }

    public void OpenEditor(Note note, bool isNew)
    {
        if (Application.Current != null && !Application.Current.Dispatcher.CheckAccess())
        {
            Application.Current.Dispatcher.Invoke(() => OpenEditor(note, isNew));
            return;
        }

        PurgeClosedWindows();

        // 1. Detect if the note is already open
        INoteEditorWindow? existingWindow = null;

        if (!isNew && note.Id > 0)
        {
            existingWindow = _openWindows.FirstOrDefault(w => !w.ViewModel.IsNew && w.ViewModel.Note.Id == note.Id);
        }
        else if (isNew)
        {
            var hasContent = !string.IsNullOrWhiteSpace(note.Title) || !string.IsNullOrWhiteSpace(note.Description);
            existingWindow = hasContent
                // A template or captured text goes into an untouched draft; one being written is left alone.
                ? _openWindows.FirstOrDefault(w => w.ViewModel.IsPristineDraft)
                : _openWindows.FirstOrDefault(w => w.ViewModel.IsNew);
            if (hasContent) existingWindow?.ViewModel.LoadDraft(note);
        }

        // 2. If already open, trigger feedback animation without duplicating or modifying state
        if (existingWindow != null)
        {
            existingWindow.PlayPopAnimation();
            return;
        }

        // 3. Open a new editor instance
        var noteService = _serviceProvider.GetRequiredService<INoteService>();
        var settingsService = _serviceProvider.GetRequiredService<ISettingsService>();
        var viewModel = new NoteEditorViewModel(noteService, note, isNew, settingsService);
        var window = _windowFactory != null ? _windowFactory(viewModel) : new NoteEditorWindow(viewModel);

        var settings = settingsService.LoadSettings();
        var workArea = GetTargetWorkArea();

        if (window is Window real && real.Height > workArea.Height) real.Height = Math.Max(real.MinHeight, workArea.Height);

        // Position adjacent to the edge stack without obstructing it
        if (settings.StackPosition == "Left")
        {
            window.Left = workArea.Left + 330;
        }
        else
        {
            window.Left = Math.Max(workArea.Left, workArea.Left + workArea.Width - 320 - window.Width - 20);
        }

        // Center vertically on screen work area
        window.Top = Math.Max(workArea.Top, workArea.Top + (workArea.Height - window.Height) / 2.0);

        // Several open cards fan out instead of hiding each other exactly.
        while (_openWindows.Any(open => Math.Abs(open.Left - window.Left) < 8 && Math.Abs(open.Top - window.Top) < 8))
        {
            window.Left += settings.StackPosition == "Left" ? 28 : -28;
            window.Top += 28;
            if (window.Left < workArea.Left || window.Left + window.Width > workArea.Right || window.Top + window.Height > workArea.Bottom + 28) break;
        }

        EventHandler? closedHandler = null;
        closedHandler = (s, e) =>
        {
            window.Closed -= closedHandler;
            _openWindows.Remove(window);
        };
        window.Closed += closedHandler;
        _openWindows.Add(window);

        try
        {
            window.Show();
            window.Activate();
        }
        catch (Exception ex)
        {
            AppLog.Write($"[EDITOR ERROR] Failed to show note editor: {ex.Message}");
            window.Closed -= closedHandler;
            _openWindows.Remove(window);
            try { window.Close(); } catch (InvalidOperationException) { }
            viewModel.Dispose();
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT
    {
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
    private struct MONITORINFO
    {
        public int cbSize;
        public RECT rcMonitor;
        public RECT rcWork;
        public uint dwFlags;
    }

    private const uint MONITOR_DEFAULTTONEAREST = 2;

    [DllImport("user32.dll")]
    private static extern bool GetCursorPos(out POINT lpPoint);

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromPoint(POINT pt, uint dwFlags);

    [DllImport("user32.dll", CharSet = CharSet.Auto)]
    private static extern bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFO lpmi);

    [DllImport("shcore.dll")]
    private static extern int GetDpiForMonitor(IntPtr hmonitor, int dpiType, out uint dpiX, out uint dpiY);

    internal static Rect GetTargetWorkArea() => GetTargetWorkArea(out _);

    /// <summary>The usable part of the screen the pointer is on, and the pointer itself in the same units.</summary>
    internal static Rect GetTargetWorkArea(out Point pointer)
    {
        pointer = SystemParameters.WorkArea.BottomRight;
        try
        {
            if (GetCursorPos(out POINT pt))
            {
                IntPtr hMonitor = MonitorFromPoint(pt, MONITOR_DEFAULTTONEAREST);
                if (hMonitor != IntPtr.Zero)
                {
                    MONITORINFO mi = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
                    if (GetMonitorInfo(hMonitor, ref mi))
                    {
                        double scaleX = 1.0;
                        double scaleY = 1.0;
                        try
                        {
                            if (GetDpiForMonitor(hMonitor, 0, out uint x, out uint y) == 0 && x > 0 && y > 0)
                            {
                                scaleX = x / 96.0;
                                scaleY = y / 96.0;
                            }
                        }
                        catch
                        {
                            // shcore or GetDpiForMonitor unavailable fallback
                        }

                        double width = (mi.rcWork.Right - mi.rcWork.Left) / scaleX;
                        double height = (mi.rcWork.Bottom - mi.rcWork.Top) / scaleY;

                        if (width > 0 && height > 0)
                        {
                            pointer = new Point(pt.X / scaleX, pt.Y / scaleY);
                            return new Rect(
                                mi.rcWork.Left / scaleX,
                                mi.rcWork.Top / scaleY,
                                width,
                                height);
                        }
                    }
                }
            }
        }
        catch
        {
            // Graceful fallback
        }

        return SystemParameters.WorkArea;
    }
}

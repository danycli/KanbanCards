using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using KanbanCards.Services;

namespace KanbanCards.Views;

/// <summary>
/// Frosted glass drawn by Windows itself: the desktop shows through, blurred. Windows also rounds the corners, casts the
/// shadow and animates opening, minimizing and maximizing. Older versions keep the window's own opaque background.
/// </summary>
internal static class Glass
{
    private const int TransitionsOff = 3, DarkMode = 20, Corners = 33, Backdrop = 38; // DWMWA_*
    private const int Rounded = 2, Acrylic = 3;
    private const int WmNcActivate = 0x86, Style = -16, SystemMenu = 0x80000;

    public static void Attach(Window window)
    {
        window.SourceInitialized += (_, _) => Apply(window);
        window.IsVisibleChanged += (_, _) => ApplyMotionPreference(window);
    }

    private static void Apply(Window window)
    {
        if (PresentationSource.FromVisual(window) is not HwndSource { CompositionTarget: { } surface } source) return;
        var handle = source.Handle;
        // Without this Windows would draw its own title buttons behind the glass.
        SetWindowLongPtr(handle, Style, GetWindowLongPtr(handle, Style) & ~(nint)SystemMenu);
        ApplyMotionPreference(window);
        Set(handle, Corners, Rounded);
        Set(handle, DarkMode, 0);

        if (Environment.OSVersion.Version.Build < 22621 || !Set(handle, Backdrop, Acrylic)) return;
        surface.BackgroundColor = Colors.Transparent;
        window.Background = Brushes.Transparent;
        source.AddHook(KeepGlassWhileInactive);
    }

    private static void ApplyMotionPreference(Window window)
    {
        if (new WindowInteropHelper(window).Handle is var handle && handle != IntPtr.Zero) Set(handle, TransitionsOff, Motion.IsOn ? 0 : 1);
    }

    /// <summary>Windows replaces the glass of an inactive window by a flat colour, so it is told the frame stays active.</summary>
    private static IntPtr KeepGlassWhileInactive(IntPtr window, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (message != WmNcActivate) return IntPtr.Zero;
        handled = true;
        DefWindowProc(window, message, 1, -1);
        return 1;
    }

    private static bool Set(IntPtr window, int attribute, int value)
    {
        try { return DwmSetWindowAttribute(window, attribute, ref value, sizeof(int)) == 0; }
        catch (DllNotFoundException) { return false; }
    }

    [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);
    [DllImport("user32.dll", EntryPoint = "DefWindowProcW")] private static extern nint DefWindowProc(nint window, int message, nint wParam, nint lParam);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] private static extern nint GetWindowLongPtr(nint window, int index);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] private static extern nint SetWindowLongPtr(nint window, int index, nint value);
}

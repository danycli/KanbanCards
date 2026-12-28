using System;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using KanbanCards.Models;
using KanbanCards.Services;
using KanbanCards.ViewModels;

namespace KanbanCards.Views;

public partial class EdgeStackWindow : Window
{
    private readonly EdgeStackViewModel _viewModel;
    private readonly IEditorService _editorService;
    private readonly ISettingsService _settingsService;
    private readonly IFullScreenMonitorService _fullScreenMonitorService;
    private readonly MotionCoordinator _motionCoordinator = new();
    private readonly StackSway? _sway;
    private bool _isHovering;
    private string _lastAction = string.Empty;

    public EdgeStackWindow(
        EdgeStackViewModel viewModel, 
        IEditorService editorService, 
        ISettingsService settingsService,
        IFullScreenMonitorService fullScreenMonitorService)
        : this(viewModel, editorService, settingsService, fullScreenMonitorService, true)
    {
    }

    internal EdgeStackWindow(
        EdgeStackViewModel viewModel, 
        IEditorService editorService, 
        ISettingsService settingsService,
        IFullScreenMonitorService fullScreenMonitorService,
        bool initializeComponent)
    {
        if (initializeComponent)
        {
            InitializeComponent();
            _sway = new StackSway(this, viewModel);
        }
        _viewModel = viewModel;
        _editorService = editorService;
        _settingsService = settingsService;
        _fullScreenMonitorService = fullScreenMonitorService;
        DataContext = _viewModel;

        _viewModel.StackChanged += OnStackChanged;
        _settingsService.SettingsChanged += OnSettingsChanged;
        _fullScreenMonitorService.FullScreenChanged += OnFullScreenChanged;
        Microsoft.Win32.SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;
    }

    private void OnFullScreenChanged(object? sender, bool isFullScreen)
    {
        Dispatcher.InvokeAsync(() =>
        {
            UpdateVisibility();
        });
    }

    // New cards need their containers before they can slide to where the stack currently is.
    private void OnStackChanged()
    {
        _sway?.OnStackChanged();
        Dispatcher.InvokeAsync(() => UpdateExpandedState(_viewModel.IsExpanded), System.Windows.Threading.DispatcherPriority.Loaded);
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        // A tool window stays out of Alt+Tab; the stack is part of the desktop, not a window to switch to.
        var handle = new System.Windows.Interop.WindowInteropHelper(this).Handle;
        SetWindowLongPtr(handle, ExtendedStyle, GetWindowLongPtr(handle, ExtendedStyle) | ToolWindow);
    }

    private const int ExtendedStyle = -20;
    private const nint ToolWindow = 0x80;

    [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    private static extern nint GetWindowLongPtr(nint window, int index);

    [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
    private static extern nint SetWindowLongPtr(nint window, int index, nint value);

    private void OnSettingsChanged()
    {
        Dispatcher.InvokeAsync(UpdateVisibility);
    }

    public void UpdateVisibility()
    {
        var settings = _settingsService.LoadSettings();

        // A full-screen app always wins over the user's preference.
        if (_fullScreenMonitorService.IsFullScreenActive || !settings.ShowNotesOnDesktop)
        {
            _isHovering = false;
            _viewModel.IsExpanded = false;
            Hide();
            LogAction(_fullScreenMonitorService.IsFullScreenActive ? "Hidden: a full-screen app is active." : "Hidden: turned off in settings.");
            return;
        }

        ApplyWindowPosition(settings.StackPosition);
        _viewModel.ApplySettings(settings.StackPosition);
        UpdateExpandedState(_viewModel.IsExpanded);
        Topmost = true;
        Show();
        LogAction($"Shown on the {settings.StackPosition} edge.");
    }

    private void LogAction(string action)
    {
        if (_lastAction == action) return;
        _lastAction = action;
        AppLog.Write($"[EDGE STACK] {action}");
    }

    internal void ApplyWindowPosition(string stackPosition)
    {
        var workArea = SystemParameters.WorkArea;
        if (stackPosition == "Left")
        {
            this.Left = workArea.Left;
        }
        else
        {
            this.Left = workArea.Left + workArea.Width - this.Width;
        }
        this.Top = workArea.Top;
        this.Height = workArea.Height;
    }

    internal void OnDisplaySettingsChanged(object? sender, EventArgs e)
    {
        void Action()
        {
            var settings = _settingsService.LoadSettings();
            ApplyWindowPosition(settings.StackPosition);
            UpdateVisibility();
        }

        if (Dispatcher.CheckAccess())
        {
            Action();
        }
        else
        {
            Dispatcher.InvokeAsync(Action);
        }
    }

    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
    {
        base.OnDpiChanged(oldDpi, newDpi);
        var settings = _settingsService.LoadSettings();
        ApplyWindowPosition(settings.StackPosition);
    }

    protected override void OnClosed(EventArgs e)
    {
        Microsoft.Win32.SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;
        _viewModel.StackChanged -= OnStackChanged;
        _settingsService.SettingsChanged -= OnSettingsChanged;
        _fullScreenMonitorService.FullScreenChanged -= OnFullScreenChanged;
        base.OnClosed(e);
    }

    private void Window_Loaded(object sender, RoutedEventArgs e)
    {
        UpdateVisibility();
    }

    private async void Window_MouseEnter(object sender, MouseEventArgs e)
    {
        if (_fullScreenMonitorService.IsFullScreenActive)
        {
            return;
        }

        _isHovering = true;
        await Task.Delay(150);
        if (_isHovering && !_viewModel.IsExpanded && !_fullScreenMonitorService.IsFullScreenActive)
        {
            _viewModel.IsExpanded = true;
            _viewModel.ResetScroll();
            
            // Wait for WPF to generate the new UI containers before animating
            await Dispatcher.InvokeAsync(() => {
                if (!_fullScreenMonitorService.IsFullScreenActive)
                {
                    UpdateExpandedState(true);
                }
            }, System.Windows.Threading.DispatcherPriority.ContextIdle);
        }
    }

    private async void Window_MouseLeave(object sender, MouseEventArgs e)
    {
        _isHovering = false;
        await Task.Delay(400); // Increased delay to prevent jitter over transparent gaps
        if (!_isHovering && _viewModel.IsExpanded)
        {
            _viewModel.IsExpanded = false;
            UpdateExpandedState(false);
        }
    }

    private void Window_MouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (_fullScreenMonitorService.IsFullScreenActive)
        {
            return;
        }

        var direction = e.Delta < 0 ? 1 : -1;
        if (!_viewModel.Scroll(direction)) _sway?.Bounce(direction); // Nothing further in that direction.
        e.Handled = true;
    }

    private void UpdateExpandedState(bool expand)
    {
        if (NotesList == null) return;
        var settings = _settingsService.LoadSettings();
        var ease = new System.Windows.Media.Animation.QuarticEase { EasingMode = System.Windows.Media.Animation.EasingMode.EaseOut };
        var duration = !settings.EnableAnimations
            ? TimeSpan.Zero
            : TimeSpan.FromMilliseconds(Math.Max(50, 450 - (settings.AnimationSpeed * 3)));
        
        for (var i = 0; i < NotesList.Items.Count; i++)
        {
            if (NotesList.ItemContainerGenerator.ContainerFromIndex(i) is not ContentPresenter container || NotesList.Items[i] is not NoteItem item) continue;
            Slide(container, item.CollapsedMargin, item.ExpandedMargin);
        }
        Slide(AddButtonHost, _viewModel.CollapsedAddMargin, _viewModel.ExpandedAddMargin);

        void Slide(FrameworkElement element, Thickness collapsed, Thickness expanded)
        {
            if (element.RenderTransform is not TranslateTransform { IsFrozen: false } transform)
                element.RenderTransform = transform = new TranslateTransform();
            var distance = _viewModel.IsLeft ? expanded.Left - collapsed.Left : collapsed.Right - expanded.Right;
            _motionCoordinator.AnimateX(element, transform, expand ? distance : 0, duration, ease);
        }
    }
}

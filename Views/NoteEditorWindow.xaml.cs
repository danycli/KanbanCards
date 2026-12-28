using System;
using System.Linq;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using KanbanCards.Services;
using KanbanCards.ViewModels;

namespace KanbanCards.Views;

public interface INoteEditorWindow
{
    NoteEditorViewModel ViewModel { get; }
    double Left { get; set; }
    double Top { get; set; }
    double Width { get; }
    double Height { get; }
    void PlayPopAnimation();
    void AnimateGrabState(bool isGrabbed);
    bool Activate();
    void Show();
    void Close();
    event EventHandler Closed;
}

public partial class NoteEditorWindow : Window, INoteEditorWindow
{
    private bool _isClosed;
    private bool _closePending;
    private readonly WindowMotion? _motion;

    /// <summary>Everything is stored and the window is on its way out.</summary>
    internal bool IsLeaving => _motion?.IsLeaving == true;

    public NoteEditorViewModel ViewModel { get; }

    public NoteEditorWindow(NoteEditorViewModel viewModel) : this(viewModel, true)
    {
    }

    internal NoteEditorWindow(NoteEditorViewModel viewModel, bool initializeComponent)
    {
        if (initializeComponent)
        {
            InitializeComponent();
            // An existing card slides out of the stack's side of the screen; a new one pops up.
            _motion = new WindowMotion(this, Paper,
                viewModel.IsNew ? new Pose(Y: 26, Scale: 0.72, Angle: -5) : new Pose(X: 24, Scale: 0.84, Angle: 2.5),
                new Pose(X: 20, Y: 6, Scale: 0.86));
        }
        ViewModel = viewModel;
        DataContext = viewModel;
        viewModel.RequestClose += Close;
        viewModel.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(NoteEditorViewModel.Color)) ApplyNoteColor(); };
        ApplyNoteColor();
        viewModel.ConfirmDiscardDraft ??= () => PromptDialog.AskAboutDraft(this);
        viewModel.ConfirmDelete ??= () => PromptDialog.ConfirmDelete(this, viewModel.Note.SingleLineTitle);

        Loaded += (_, _) =>
        {
            if (TitleBox == null) return;
            TitleBox.Focus();
            TitleBox.CaretIndex = TitleBox.Text.Length;
        };
    }

    /// <summary>
    /// Gives every control in this window, dropdowns included, a shade of the note's own colour.
    /// The styles look these keys up dynamically; other windows keep the values from Colors.xaml.
    /// </summary>
    private void ApplyNoteColor()
    {
        var converter = new Converters.NoteTintConverter();
        void Set(string key, string shade) =>
            Resources[key] = converter.Convert(ViewModel.Color, typeof(Brush), shade, System.Globalization.CultureInfo.InvariantCulture);
        Set("AccentBrush", "Deep");
        Set("CheckLineBrush", "Deep");
        Set("PaperFieldBrush", "Field");
        Set("PopupBrush", "Popup");
        Set("PopupLineBrush", "Field");
        Set("PopupHoverBrush", "Hover");
        Set("PopupSelectedBrush", string.Empty);
        Resources["CheckFillBrush"] = Brushes.Transparent;
    }

    /// <summary>
    /// Every way of closing (Done, Escape, Alt+F4) ends here. The window only goes away
    /// once the view model has stored its text or the user has agreed to discard it.
    /// </summary>
    protected override async void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        base.OnClosing(e);
        if (e.Cancel) return;
        if (ViewModel.IsCloseApproved)
        {
            if (_motion == null) return;
            // A deleted card is torn off and falls.
            if (ViewModel.IsDeleted) { _motion.Exit = new Pose(X: -8, Y: 24, Scale: 0.55, Angle: 7); _motion.ExitTime = 260; }
            _motion.Leave(e);
            return;
        }

        if (App.IsShuttingDown)
        {
            ViewModel.SaveBeforeShutdown();
            return;
        }

        e.Cancel = true;
        if (_closePending) return;
        _closePending = true;
        try
        {
            // Leave the closing event first; WPF refuses to close a window from inside it.
            await System.Windows.Threading.Dispatcher.Yield();
            if (await ViewModel.TryApproveCloseAsync() && !_isClosed) Close();
        }
        catch (Exception ex) { AppLog.Write($"[EDITOR] Closing failed: {ex}"); }
        finally { _closePending = false; }
    }

    protected override void OnClosed(EventArgs e)
    {
        _isClosed = true;
        ViewModel.Dispose();
        base.OnClosed(e);
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        HandlePreviewKeyDown(e);
        base.OnPreviewKeyDown(e);
    }

    internal void HandlePreviewKeyDown(KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            ViewModel.CloseCommand.Execute(null);
            e.Handled = true;
        }
        else if (e.Key == Key.Enter && (Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control)
        {
            ViewModel.OkCommand.Execute(null);
            e.Handled = true;
        }
    }

    // A title is one line on the board, so Enter moves on to the text instead of adding a break.
    private void TitleBox_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || Keyboard.Modifiers != ModifierKeys.None) return;
        DescBox.Focus();
        DescBox.CaretIndex = DescBox.Text.Length;
        e.Handled = true;
    }

    private void NewStepBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || Keyboard.Modifiers != ModifierKeys.None) return;
        ViewModel.AddChecklistItemCommand.Execute(null);
        NewStepBox.BringIntoView();
        e.Handled = true;
    }

    private void NewTagBox_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && Keyboard.Modifiers == ModifierKeys.None)
        {
            ViewModel.AddTagCommand.Execute(null);
            e.Handled = true;
        }
        else if (e.Key == Key.Back && !e.IsRepeat && NewTagBox.Text.Length == 0 && ViewModel.Tags.LastOrDefault() is { } last)
        {
            ViewModel.RemoveTagCommand.Execute(last);
            e.Handled = true;
        }
    }

    // The text grows inside the note's own scroll area, so the caret has to be kept in view by hand.
    private void DescBox_SelectionChanged(object sender, RoutedEventArgs e)
    {
        if (!DescBox.IsKeyboardFocused) return;
        Dispatcher.BeginInvoke(() =>
        {
            var caret = DescBox.GetRectFromCharacterIndex(DescBox.CaretIndex);
            if (!caret.IsEmpty) DescBox.BringIntoView(new Rect(caret.X, caret.Y - 6, 1, caret.Height + 14));
        }, System.Windows.Threading.DispatcherPriority.Loaded);
    }

    private void DueButton_Click(object sender, RoutedEventArgs e)
    {
        DueCalendar.DisplayDate = ViewModel.DueDate ?? DateTime.Today;
        DuePopup.IsOpen = true;
    }

    private void QuickDate_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: string days }) return;
        ViewModel.DueDate = DateTime.Today.AddDays(int.Parse(days));
        DueCalendar.DisplayDate = ViewModel.DueDate.Value;
    }

    private void DueCalendar_SelectedDatesChanged(object? sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        // A calendar keeps the mouse captured after a click, which would swallow the next one.
        if (Mouse.Captured is System.Windows.Controls.Primitives.CalendarItem) Mouse.Capture(null);
    }

    private void DuePopup_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape) return;
        DuePopup.IsOpen = false;
        DueButton.Focus();
        e.Handled = true;
    }

    internal void ResizeGrip_DragDelta(object sender, System.Windows.Controls.Primitives.DragDeltaEventArgs e)
    {
        this.Width = Math.Max(this.MinWidth, this.Width + e.HorizontalChange);
        this.Height = Math.Max(this.MinHeight, this.Height + e.VerticalChange);
    }

    /// <summary>
    /// Animates the note into a tactile "lifted / grabbed" state while held and dragging,
    /// and smoothly settles it back onto the desktop when released.
    /// Uses hardware GPU transforms (Scale/Translate) to ensure 60fps drag with zero choppiness.
    /// </summary>
    public void AnimateGrabState(bool isGrabbed)
    {
        var duration = isGrabbed 
            ? TimeSpan.FromMilliseconds(70) 
            : TimeSpan.FromMilliseconds(120);
        IEasingFunction easing = isGrabbed 
            ? MotionSystem.QuadOut 
            : MotionSystem.CubicInOut;

        double targetScale = isGrabbed ? 1.03 : 1.0;
        double targetY = isGrabbed ? -5.0 : 0.0;

        var scaleAnim = new DoubleAnimation(targetScale, duration) { EasingFunction = easing };
        var translateYAnim = new DoubleAnimation(targetY, duration) { EasingFunction = easing };

        CardScale.BeginAnimation(ScaleTransform.ScaleXProperty, scaleAnim, HandoffBehavior.SnapshotAndReplace);
        CardScale.BeginAnimation(ScaleTransform.ScaleYProperty, scaleAnim, HandoffBehavior.SnapshotAndReplace);
        CardTranslate.BeginAnimation(TranslateTransform.YProperty, translateYAnim, HandoffBehavior.SnapshotAndReplace);
    }

    /// <summary>
    /// Performs an instantaneous tactile pop-and-return feedback animation when clicked/reselected.
    /// </summary>
    public void PlayPopAnimation()
    {
        if (WindowState == WindowState.Minimized)
        {
            WindowState = WindowState.Normal;
        }

        Activate();
        Topmost = true;

        var tExpand = KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(70));
        var tReturn = KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(180));

        var scaleAnim = new DoubleAnimationUsingKeyFrames();
        scaleAnim.KeyFrames.Add(new EasingDoubleKeyFrame(1.03, tExpand, MotionSystem.QuadOut));
        scaleAnim.KeyFrames.Add(new EasingDoubleKeyFrame(1.0, tReturn, MotionSystem.CubicInOut));

        var translateYAnim = new DoubleAnimationUsingKeyFrames();
        translateYAnim.KeyFrames.Add(new EasingDoubleKeyFrame(-5.0, tExpand, MotionSystem.QuadOut));
        translateYAnim.KeyFrames.Add(new EasingDoubleKeyFrame(0.0, tReturn, MotionSystem.CubicInOut));

        CardScale.BeginAnimation(ScaleTransform.ScaleXProperty, scaleAnim, HandoffBehavior.SnapshotAndReplace);
        CardScale.BeginAnimation(ScaleTransform.ScaleYProperty, scaleAnim, HandoffBehavior.SnapshotAndReplace);
        CardTranslate.BeginAnimation(TranslateTransform.YProperty, translateYAnim, HandoffBehavior.SnapshotAndReplace);
    }

    private void Window_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.LeftButton == MouseButtonState.Pressed)
        {
            e.Handled = true;
            AnimateGrabState(isGrabbed: true);
            try
            {
                if (_motion != null) _motion.DragMove(maxTilt: 2.2);
                else DragMove();
            }
            finally
            {
                AnimateGrabState(isGrabbed: false);
            }
        }
    }
}

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using KanbanCards.Models;
using KanbanCards.Services;
using KanbanCards.ViewModels;
using KanbanCards.Views;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace KanbanCards.Tests;

/// <summary>
/// One WPF application for the whole test run: WPF allows a single Application per process,
/// and the windows need the real resources from App.xaml.
/// </summary>
public sealed class UiFixture : IDisposable
{
    private readonly Thread _thread;
    private Dispatcher _dispatcher = null!;
    public List<string> BindingErrors { get; } = new();

    public UiFixture()
    {
        var ready = new ManualResetEventSlim();
        Exception? failure = null;
        _thread = new Thread(() =>
        {
            try
            {
                _dispatcher = Dispatcher.CurrentDispatcher;
                SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(_dispatcher));
                PresentationTraceSources.Refresh();
                PresentationTraceSources.DataBindingSource.Switch.Level = SourceLevels.Warning;
                PresentationTraceSources.DataBindingSource.Listeners.Add(new Listener(BindingErrors));
                var app = new App(resourcesOnly: true) { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                app.InitializeComponent();
            }
            catch (Exception ex) { failure = ex; }
            ready.Set();
            if (failure == null) Dispatcher.Run();
        }) { IsBackground = true };
        _thread.SetApartmentState(ApartmentState.STA);
        _thread.Start();
        ready.Wait();
        if (failure != null) throw new InvalidOperationException("The test application did not start.", failure);
    }

    public void Run(Func<Task> test)
    {
        lock (BindingErrors) BindingErrors.Clear();
        _dispatcher.InvokeAsync(test).Task.Unwrap().WaitAsync(TimeSpan.FromSeconds(30)).GetAwaiter().GetResult();
        lock (BindingErrors) Assert.Empty(BindingErrors);
    }

    public void Dispose() => _dispatcher.InvokeShutdown();

    private sealed class Listener(List<string> errors) : TraceListener
    {
        public override void Write(string? message) { }
        public override void WriteLine(string? message) { lock (errors) errors.Add(message ?? string.Empty); }
    }
}

[CollectionDefinition("UI", DisableParallelization = true)]
public sealed class UiCollection : ICollectionFixture<UiFixture> { }

/// <summary>
/// Opens every window off screen with real data. Set KANBANCARDS_SCREENSHOTS to a folder to keep the pictures.
/// </summary>
[Collection("UI")]
public sealed class WindowRenderingTests(UiFixture ui)
{
    private static List<Note> SampleNotes() => new()
    {
        new() { Id = 1, Title = "Plan the product launch", Description = "Agree on the date with marketing, then book the venue and send the invitations.\nAsk Sam about catering.", Color = "#FFF176", Priority = 2, DueAt = DateTime.UtcNow.AddDays(-1), IsPinned = true, TagsJson = "[\"work\",\"launch\"]", ChecklistJson = "[\"[x] Pick a date\",\"[ ] Book venue\",\"[ ] Send invitations\"]" },
        new() { Id = 2, Title = "Groceries", Description = "Milk, eggs, bread", Color = "#A5D6A7", SortOrder = 1 },
        new() { Id = 3, Title = "A long title that keeps going so that it has to wrap over several lines and finally be cut off at some point in the lane", Color = "#F48FB1", SortOrder = 2, Priority = 1 },
        new() { Id = 4, Title = "Review pull request", Description = "Check the migration first.", Color = "#90CAF9", Status = NoteStatus.Next, DueAt = DateTime.Today.AddHours(23).ToUniversalTime(), ReminderEnabled = true },
        new() { Id = 5, Title = "Write the report", Color = "#CE93D8", Status = NoteStatus.Doing, ChecklistJson = "[\"[x] Outline\",\"[x] Draft\"]", TagsJson = "[\"writing\"]" },
        new() { Id = 6, Title = "Renew the passport", Color = "#FFCC80", Status = NoteStatus.Done },
    };

    [Fact]
    public void Board_ShowsLanesAndCards() => ui.Run(async () =>
    {
        var window = CreateBoard(SampleNotes(), out var viewModel);
        await viewModel.LoadNotesAsync();
        await ShowAsync(window, "board");
        Assert.Equal(3, window.InboxListBox.Items.Count);
        Assert.NotNull(window.InboxListBox.ItemContainerGenerator.ContainerFromIndex(0));

        window.Width = window.MinWidth;
        window.Height = window.MinHeight;
        await ShowAsync(window, "board-small");

        viewModel.SearchText = "nothing like this";
        await viewModel.LoadNotesAsync();
        await ShowAsync(window, "board-no-match");
        CloseForReal(window);
    });

    [Fact]
    public void ClearFilters_ResetsTheFilterBoxes() => ui.Run(async () =>
    {
        var window = CreateBoard(SampleNotes(), out var viewModel);
        await ShowAsync(window, null);
        var boxes = Descendants<ComboBox>(window).Where(box => box.Items.Count == 4 && box.Items[0] is ComboBoxItem).ToList();
        Assert.Equal(new[] { 0, 0 }, boxes.Select(box => box.SelectedIndex));

        boxes[0].SelectedIndex = 3;
        boxes[1].SelectedIndex = 3;
        Assert.Equal(2, viewModel.PriorityFilter);
        Assert.Equal(3, viewModel.DueFilter);

        viewModel.ClearFiltersCommand.Execute(null);
        await IdleAsync();
        Assert.Equal(new[] { 0, 0 }, boxes.Select(box => box.SelectedIndex));
        CloseForReal(window);
    });

    [Theory]
    [InlineData(1, "editor")]
    [InlineData(2, "editor-simple")]
    [InlineData(0, "editor-new")]
    public void Editor_ShowsTheWholeCard(int id, string name) => ui.Run(async () =>
    {
        var service = new MockNoteService();
        service.SetNotes(SampleNotes());
        var note = await service.GetNoteAsync(id) ?? new Note();
        var window = new NoteEditorWindow(new NoteEditorViewModel(service, note, id == 0, new MockSettingsService()));
        await ShowAsync(window, name);
        if (id == 1)
        {
            window.DuePopup.IsOpen = true;
            await IdleAsync();
            Save((FrameworkElement)window.DuePopup.Child, "editor-due");
            window.DuePopup.IsOpen = false;
        }
        window.Height = window.MinHeight;
        window.Width = window.MinWidth;
        await ShowAsync(window, name + "-small");
        window.Close();
        await IdleAsync();
        Assert.DoesNotContain(window, Application.Current.Windows.Cast<Window>());
    });

    [Theory]
    [InlineData("#90CAF9")]
    [InlineData("#FFF176")]
    [InlineData("#F48FB1")]
    public void Editor_ControlsFollowTheNoteColorAndShareTheirEdges(string color) => ui.Run(async () =>
    {
        var note = SampleNotes()[0];
        var viewModel = new NoteEditorViewModel(new MockNoteService(), note, false, new MockSettingsService());
        var window = new NoteEditorWindow(viewModel);
        await ShowAsync(window, null);
        viewModel.Color = color;
        window.DuePopup.IsOpen = true;
        await IdleAsync();

        foreach (var root in new DependencyObject[] { window, window.DuePopup.Child })
            Assert.DoesNotContain(Descendants<Border>(root), border => border.IsVisible && border.ActualWidth > 0 &&
                (border.Background is SolidColorBrush { Color: { R: 255, G: 255, B: 255, A: > 0 } } ||
                 border.BorderThickness.Left > 0 && border.BorderBrush is SolidColorBrush { Color: { R: 255, G: 255, B: 255, A: > 0 } }));

        // The month picker behind the calendar's heading uses the same template.
        window.DueCalendar.DisplayMode = CalendarMode.Year;
        await IdleAsync();
        Assert.Equal(12, Descendants<System.Windows.Controls.Primitives.CalendarButton>(window.DueCalendar).Count(button => button.IsVisible));
        window.DuePopup.IsOpen = false;

        Rect Bounds(FrameworkElement element) => element.TransformToAncestor(window.CardBorder).TransformBounds(new Rect(element.RenderSize));
        var boxes = Descendants<ComboBox>(window).Where(box => box.IsVisible).Select(Bounds).OrderBy(box => box.Left).ToList();
        var due = Bounds(window.DueButton);
        var check = Bounds(Descendants<CheckBox>(window).First());
        Assert.Equal(2, boxes.Count);
        Assert.Equal(due.Left, boxes[0].Left, 1);
        Assert.Equal(due.Right, boxes[1].Right, 1);
        Assert.Equal(due.Height, boxes[0].Height, 1);
        Assert.Equal(due.Left, check.Left, 1);
        Assert.Equal(window.CardBorder.ActualWidth - due.Right, due.Left, 1);
        window.Close();
    });

    [Theory]
    [InlineData("Right")]
    [InlineData("Left")]
    public void EdgeStack_OpensAndCloses(string side) => ui.Run(async () =>
    {
        var service = new MockNoteService();
        service.SetNotes(SampleNotes());
        var settings = new MockSettingsService { Settings = new AppSettings { StackPosition = side, EnableAnimations = false, ShowNotesOnDesktop = true } };
        var viewModel = new EdgeStackViewModel(service, new MockEditorService(), settings);
        var window = new EdgeStackWindow(viewModel, new MockEditorService(), settings, new FullScreenMonitorService());
        await ShowAsync(window, $"edge-{side}-closed");
        viewModel.IsExpanded = true;
        await viewModel.LoadNotesAsync();
        await Task.Delay(400);
        await ShowAsync(window, $"edge-{side}-open");

        // A card added while the stack is open has to slide out like the others.
        service.SetNotes(SampleNotes().Append(new Note { Id = 9, Title = "Late card", SortOrder = 9 }));
        await viewModel.LoadNotesAsync();
        await IdleAsync();
        var last = (FrameworkElement)window.NotesList.ItemContainerGenerator.ContainerFromIndex(viewModel.VisibleNotes.Count - 1);
        Assert.NotEqual(0, ((TranslateTransform)last.RenderTransform).X);
        window.Close();
    });

    [Fact]
    public void Settings_Show() => ui.Run(async () =>
    {
        var viewModel = new SettingsViewModel(new MockSettingsService(), new StartupService(), new UpdateService(new MockSettingsService()));
        var window = new SettingsWindow(viewModel) { WindowStartupLocation = WindowStartupLocation.Manual };
        await ShowAsync(window, "settings");
        window.Close();
    });

    [Fact]
    public void PromptsAndToasts_Show() => ui.Run(async () =>
    {
        var windows = new (Window Window, string Name)[]
        {
            (new PromptDialog(PromptKind.Danger, "Delete this card?", "It will be permanently deleted.", "Cancel", "Delete"), "prompt"),
            (new ReminderToast(SampleNotes()[0]), "reminder"),
            (new MessageToast("Backup restored", "Your board is back to December 24, 9:00 AM.", true), "toast"),
            (new UpToDateNoticeWindow("1.4.0"), "up-to-date"),
        };
        foreach (var (window, name) in windows)
        {
            await ShowAsync(window, name);
            window.Close();
        }
    });

    [Fact]
    public void DangerousPrompt_IsNeverAnsweredByEnterOrEscape() => ui.Run(async () =>
    {
        var prompt = new PromptDialog(PromptKind.Danger, "Delete this card?", "It will be permanently deleted.", "Cancel", "Delete");
        await ShowAsync(prompt, null);
        var buttons = Descendants<Button>(prompt).ToList();
        Assert.Equal("Delete", buttons[1].Content);
        Assert.False(buttons[1].IsDefault);
        Assert.True(buttons[0].IsCancel);
        prompt.Close();
    });

    [Fact]
    public void Menu_OpensItsSubmenu() => ui.Run(async () =>
    {
        var style = (Style)Application.Current.FindResource("ModernMenuItemStyle");
        var child = new MenuItem { Header = "Daily plan", Style = style };
        var parent = new MenuItem { Header = "New from template", Style = style, Items = { child } };
        var host = new Window { Content = new Menu { Items = { parent } }, Width = 200, Height = 100 };
        await ShowAsync(host, null);
        parent.IsSubmenuOpen = true;
        await IdleAsync();
        Assert.True(child.IsVisible);
        host.Close();
    });

    private static MainWindow CreateBoard(List<Note> notes, out MainViewModel viewModel)
    {
        var service = new MockNoteService();
        service.SetNotes(notes);
        viewModel = new MainViewModel(service, new MockEditorService(), new MockSettingsService());
        return new MainWindow(viewModel, new ServiceCollection().BuildServiceProvider()) { WindowStartupLocation = WindowStartupLocation.Manual };
    }

    private static async Task ShowAsync(Window window, string? screenshot)
    {
        window.ShowActivated = false;
        window.ShowInTaskbar = false;
        window.Show();
        window.Left = -20000; // Never visible to whoever runs the tests.
        await IdleAsync();
        await Task.Delay(250);
        window.UpdateLayout();
        AssertEveryButtonHasAName(window);
        if (screenshot != null) Save(window, screenshot);
    }

    private static void AssertEveryButtonHasAName(DependencyObject root)
    {
        foreach (var button in Descendants<System.Windows.Controls.Primitives.ButtonBase>(root).Where(button => button.IsVisible && button.TemplatedParent == null))
        {
            var name = System.Windows.Automation.Peers.UIElementAutomationPeer.CreatePeerForElement(button)?.GetName();
            // Icon fonts use the private area of Unicode, which a screen reader cannot say.
            Assert.False(string.IsNullOrWhiteSpace(name) || name.Any(c => c >= '\uE000' && c <= '\uF8FF'), $"Unnamed button: {button.Content} {button.ToolTip}");
        }
    }

    private static async Task IdleAsync() => await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);

    private static void CloseForReal(Window window)
    {
        window.Hide();
    }

    private static IEnumerable<T> Descendants<T>(DependencyObject root) where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T match) yield return match;
            foreach (var nested in Descendants<T>(child)) yield return nested;
        }
    }

    internal static void Save(Window window, string name) => Save((FrameworkElement)VisualTreeHelper.GetChild(window, 0), name);

    private static void Save(FrameworkElement content, string name)
    {
        var folder = Environment.GetEnvironmentVariable("KANBANCARDS_SCREENSHOTS");
        if (string.IsNullOrEmpty(folder)) return;
        var size = new Size(content.ActualWidth, content.ActualHeight);
        var picture = new DrawingVisual();
        using (var context = picture.RenderOpen())
        {
            context.DrawRectangle(new SolidColorBrush(Color.FromRgb(205, 213, 224)), null, new Rect(size));
            context.DrawRectangle(new VisualBrush(content) { Stretch = Stretch.None, ViewboxUnits = BrushMappingMode.Absolute, Viewbox = new Rect(size) }, null, new Rect(size));
        }
        var bitmap = new RenderTargetBitmap((int)(size.Width * 1.25), (int)(size.Height * 1.25), 120, 120, PixelFormats.Pbgra32);
        bitmap.Render(picture);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        Directory.CreateDirectory(folder);
        using var file = File.Create(Path.Combine(folder, name + ".png"));
        encoder.Save(file);
    }
}

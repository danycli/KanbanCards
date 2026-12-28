using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using KanbanCards.Models;
using KanbanCards.Services;
using KanbanCards.ViewModels;
using KanbanCards.Views;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace KanbanCards.Tests;

/// <summary>Everything that moves has to arrive exactly where it would be without the animation, and then stop.</summary>
[Collection("UI")]
public sealed class AnimationTests(UiFixture ui)
{
    private void Run(Func<Task> test, bool animations = true) => ui.Run(async () =>
    {
        var settings = new AppSettings { EnableAnimations = animations };
        Motion.Preferences = () => settings;
        Motion.FollowWindows = false;
        App.IsShuttingDown = false; // Another test may have left it on.
        try
        {
            await test();
            await Until(() => FrameLoop.Count == 0, "the animations to stop");
        }
        finally { Motion.Preferences = null; Motion.FollowWindows = true; }
    });

    private static async Task Until(Func<bool> condition, string what)
    {
        for (var i = 0; i < 400; i++)
        {
            if (condition()) return;
            await Task.Delay(20);
        }
        Assert.Fail($"Waited too long for {what}.");
    }

    private static async Task ShowAsync(Window window)
    {
        window.WindowStartupLocation = WindowStartupLocation.Manual;
        window.ShowActivated = window.ShowInTaskbar = false;
        window.Left = -20000;
        window.Show();
        window.Left = -20000;
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
    }

    private static bool IsOpen(Window window) => Application.Current.Windows.Cast<Window>().Contains(window);

    private static List<Note> Cards(int count) => Enumerable.Range(1, count).Select(i => new Note { Id = i, Title = $"Card {i}", SortOrder = i }).ToList();

    private static NoteEditorWindow Editor(MockNoteService notes, Note note) => new(new NoteEditorViewModel(notes, note, false, new MockSettingsService()));

    [Fact]
    public void Note_LeavesFirst_ThenReallyCloses() => Run(async () =>
    {
        var notes = new MockNoteService();
        notes.SetNotes(Cards(1));
        var window = Editor(notes, (await notes.GetNoteAsync(1))!);
        await ShowAsync(window);
        window.ViewModel.Title = "Changed just before closing";
        window.Close();
        await Until(() => window.IsLeaving, "the note to leave");
        Assert.True(IsOpen(window));
        Assert.False(window.Paper.IsHitTestVisible);
        Assert.Equal("Changed just before closing", (await notes.GetNoteAsync(1))!.Title); // Stored before the animation, not after.
        window.Close(); // Impatient second click.
        await Until(() => !IsOpen(window), "the note to close");
    });

    [Fact]
    public void Note_OpenedAgainWhileItLeaves_GetsANewWindow() => Run(async () =>
    {
        var notes = new MockNoteService();
        notes.SetNotes(Cards(1));
        var services = new ServiceCollection().AddSingleton<INoteService>(notes).AddSingleton<ISettingsService>(new MockSettingsService()).BuildServiceProvider();
        var windows = new List<NoteEditorWindow>();
        var editor = new EditorService(services, model => { var window = new NoteEditorWindow(model) { ShowActivated = false }; windows.Add(window); return window; });
        editor.OpenEditor((await notes.GetNoteAsync(1))!, false);
        windows[0].Left = -20000;
        windows[0].Close();
        await Until(() => windows[0].IsLeaving, "the note to leave");
        editor.OpenEditor((await notes.GetNoteAsync(1))!, false);
        windows[^1].Left = -20000;
        Assert.Equal(2, windows.Count);
        await Until(() => !IsOpen(windows[0]), "the first window to close");
        Assert.True(IsOpen(windows[1]));
        Assert.True(editor.IsNoteOpen(1));
        windows[1].Close();
        await Until(() => !IsOpen(windows[1]), "the second window to close");
    });

    [Fact]
    public void Prompt_KeepsItsAnswerWhileItLeaves() => Run(async () =>
    {
        var prompt = new PromptDialog(PromptKind.Danger, "Delete this card?", "Gone for good.", "Cancel", "Delete") { ShowActivated = false, Left = -20000, WindowStartupLocation = WindowStartupLocation.Manual };
        prompt.Loaded += async (_, _) =>
        {
            prompt.Left = -20000;
            await Task.Delay(60);
            var buttons = Descendants<Button>(prompt).ToList();
            buttons[1].RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            buttons[0].RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent)); // Too late to change it.
        };
        prompt.ShowDialog();
        Assert.Equal(1, prompt.Choice);
        await Task.CompletedTask;
    });

    [Fact]
    public void Lane_GlidesToWhereTheWheelSends_AndComesToRest() => Run(async () =>
    {
        var window = Board(Cards(40), out var model);
        await model.LoadNotesAsync();
        await ShowAsync(window);
        var viewer = JellyScroll.Find<ScrollViewer>(window.InboxListBox)!;
        Turn(window.InboxListBox, -120);
        await Until(() => FrameLoop.Count == 0, "the lane to rest");
        Assert.Equal(SystemParameters.WheelScrollLines * 32, viewer.VerticalOffset, 1);
        for (var i = 0; i < 80; i++) Turn(window.InboxListBox, -120);
        await Until(() => FrameLoop.Count == 0, "the lane to reach its end");
        Assert.Equal(viewer.ScrollableHeight, viewer.VerticalOffset, 1);
        for (var i = 0; i < 90; i++) Turn(window.InboxListBox, 120); // Beyond the top: it bounces and returns.
        await Until(() => FrameLoop.Count == 0, "the lane to return");
        Assert.Equal(0, viewer.VerticalOffset, 1);
        foreach (var item in Descendants<ListBoxItem>(window.InboxListBox)) Assert.Equal(0, MotionRig.Of(item).Sway.Y);
        window.Hide();
    });

    [Fact]
    public void Board_ShowsAddedMovedAndRemovedCards_AndCleansUp() => Run(async () =>
    {
        var notes = new MockNoteService();
        notes.SetNotes(Cards(6));
        var model = new MainViewModel(notes, new MockEditorService(), new MockSettingsService());
        var window = new MainWindow(model, new ServiceCollection().BuildServiceProvider());
        await model.LoadNotesAsync();
        await ShowAsync(window);

        async Task Change(List<Note> cards, int flying)
        {
            notes.SetNotes(cards);
            await model.LoadNotesAsync();
            await Dispatcher.Yield(DispatcherPriority.Background);
            Assert.Equal(flying, window.CardOverlay.Children.Count);
            await Until(() => window.CardOverlay.Children.Count == 0, "the pictures of the cards to go");
            await Task.Delay(500);
            foreach (var item in Descendants<ListBoxItem>(window))
            {
                Assert.Equal(1, item.Opacity);
                Assert.Equal(0, MotionRig.Of(item).Shift.Y);
                Assert.Equal(1, MotionRig.Of(item).Scale.ScaleX);
            }
        }

        await Change(Cards(6).Where(card => card.Id != 2).ToList(), 1); // Deleted: it drops out.
        await Change(Cards(6).Where(card => card.Id != 2).Append(new Note { Id = 9, Title = "New" }).ToList(), 0); // Added: it pops up.
        var moved = Cards(6).Where(card => card.Id != 2).Append(new Note { Id = 9, Title = "New" }).ToList();
        moved[0].Status = NoteStatus.Doing;
        await Change(moved, 1); // Another lane: it flies there.
        Assert.Equal("Card 1", Assert.Single(model.DoingNotes).Title);
        await Change(new List<Note>(), 6);
        window.Hide();
    });

    [Theory]
    [InlineData("Left")]
    [InlineData("Right")]
    public void EdgeStack_WobblesAndSettles(string side) => Run(async () =>
    {
        var notes = new MockNoteService();
        notes.SetNotes(Cards(14));
        var settings = new MockSettingsService { Settings = new AppSettings { StackPosition = side, ShowNotesOnDesktop = true } };
        var model = new EdgeStackViewModel(notes, new MockEditorService(), settings);
        await model.LoadNotesAsync(); // The app may do this before or after it makes the window.
        var window = new EdgeStackWindow(model, new MockEditorService(), settings, new MockFullScreenMonitorService());
        await ShowAsync(window);
        model.IsExpanded = true;
        await Until(() => FrameLoop.Count == 0, "the stack to open");

        IEnumerable<FrameworkElement> Slots() => Enumerable.Range(0, model.VisibleNotes.Count)
            .Select(i => (FrameworkElement)VisualTreeHelper.GetChild(window.NotesList.ItemContainerGenerator.ContainerFromIndex(i), 0)).Append(window.AddButtonSway);

        async Task Settle()
        {
            Assert.Contains(Slots(), slot => MotionRig.Of(slot).Sway.Y != 0);
            await Until(() => FrameLoop.Count == 0, "the stack to settle");
            foreach (var slot in Slots())
            {
                Assert.Equal(0, MotionRig.Of(slot).Sway.X);
                Assert.Equal(0, MotionRig.Of(slot).Sway.Y);
                Assert.Equal(0, MotionRig.Of(slot).Tilt.Angle);
            }
        }

        Turn(window, 120); // Already at the top: nothing to show, so the stack only bounces.
        Assert.Equal(0, model.ScrollOffset);
        await Until(() => Slots().All(slot => MotionRig.Of(slot).Sway.Y > 1), "the stack to bounce");
        await Settle();
        Turn(window, -120);
        Assert.Equal(1, model.ScrollOffset);
        await Settle();
        for (var i = 0; i < 20; i++) Turn(window, -120);
        await Task.Delay(40);
        await Settle();
        Assert.Equal(14, model.VisibleNotes[^1].Note.Id);
        notes.SetNotes(Cards(5));
        await model.LoadNotesAsync();
        await Settle();
        window.Close();
    });

    [Fact]
    public void WithAnimationsOff_EverythingHappensAtOnce() => Run(async () =>
    {
        var window = Board(Cards(40), out var model);
        await model.LoadNotesAsync();
        await ShowAsync(window);
        Turn(window.InboxListBox, -120);
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        Assert.True(JellyScroll.Find<ScrollViewer>(window.InboxListBox)!.VerticalOffset > 0);
        window.Hide();

        var toast = new MessageToast("Saved", "All good", true);
        await ShowAsync(toast);
        toast.Close();
        Assert.False(IsOpen(toast));
        Assert.Equal(0, FrameLoop.Count);
    }, animations: false);

    [Fact]
    public void Spring_SwingsPastItsTargetAndRests()
    {
        var spring = new Spring(190, 13) { Value = 40 };
        var values = new List<double>();
        for (var i = 0; i < 600 && spring.Step(1 / 60.0); i++) values.Add(spring.Value);
        Assert.InRange(values.Count, 20, 120);
        Assert.InRange(values.Min(), -20, -1);
        Assert.Equal(0, spring.Value);
        Assert.False(spring.Step(0.05));
    }

    [Fact]
    public void TrayPanel_ShowsTheBoardAndStartsEverything() => ui.Run(async () =>
    {
        var started = new List<string>();
        var settings = new MockSettingsService();
        TrayMenuViewModel Model() => new(settings, "1.2.3", () => started.Add("new"), () => started.Add("board"), () => started.Add("capture"),
            () => started.Add("settings"), () => started.Add("update"), () => started.Add("exit"), id => started.Add(id));

        var model = Model();
        model.Summarize(new[]
        {
            new Note { DueAt = DateTime.UtcNow.AddDays(-2) }, new Note(), new Note { Status = NoteStatus.Done }, new Note { ArchivedAt = DateTime.UtcNow }
        });
        Assert.Equal("2 open cards · 1 overdue", model.Summary);
        model.Summarize(Array.Empty<Note>());
        Assert.Equal("Nothing open", model.Summary);
        model.ShowNotesOnDesktop = false;
        model.PlayReminderSound = false;
        Assert.False(settings.Settings.ShowNotesOnDesktop);
        Assert.False(settings.Settings.PlayReminderSound);
        model.ShowNotesOnDesktop = model.PlayReminderSound = true;

        var count = 0;
        for (var i = 0; i == 0 || i < count; i++)
        {
            var window = new TrayMenuWindow(Model()) { ShowActivated = false };
            window.ShowAt(new Point(-19000, 900), new Rect(-20000, 0, 1920, 1080));
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            var buttons = Descendants<Button>(window).ToList();
            count = buttons.Count;
            if (i == 0)
            {
                Assert.Equal(9, count);
                Assert.True(window.Top + window.Height <= 900);
                // Nothing may be cut off at the bottom.
                WindowRenderingTests.Save(window, "tray");
                var end = window.Body.TranslatePoint(new Point(0, window.Body.ActualHeight), window.Veil).Y;
                Assert.True(end <= window.Veil.ActualHeight - 8, $"The last row ends at {end} of {window.Veil.ActualHeight}.");
            }
            buttons[i].Command.Execute(null);
            Assert.False(IsOpen(window)); // Out of the way before anything else opens.
        }
        Assert.Equal(new[] { "new", "board", "meeting", "daily", "idea", "capture", "settings", "update", "exit" }, started);
    });

    [Fact]
    public void ReminderSounds_AreTheAppsOwnAndCanBePlayed() => ui.Run(() =>
    {
        foreach (var name in ReminderSound.Names)
        {
            using var stream = Application.GetResourceStream(new Uri($"pack://application:,,,/KanbanCards;component/Resources/Sounds/{name}.wav")).Stream;
            using var player = new System.Media.SoundPlayer(stream);
            player.Load(); // Fails for anything that is not a wave file.
            Assert.True(stream.Length > 50_000);
        }
        Assert.Equal("Marimba", ReminderSound.Normalize("marimba"));
        Assert.Equal(ReminderSound.Default, ReminderSound.Normalize("ding"));
        Assert.Equal(ReminderSound.Default, ReminderSound.Normalize(null));
        return Task.CompletedTask;
    });

    [Fact]
    public void Reminder_IsCheckedOnTheMinuteItIsDue()
    {
        var now = new DateTime(2026, 5, 4, 10, 0, 0, DateTimeKind.Utc);
        Note Due(int seconds) => new() { ReminderEnabled = true, DueAt = now.AddSeconds(seconds) };
        Assert.Equal(30, ReminderService.NextCheck(Array.Empty<Note>(), now).TotalSeconds);
        Assert.Equal(30, ReminderService.NextCheck(new[] { Due(300), Due(-5) }, now).TotalSeconds);
        Assert.Equal(12.05, ReminderService.NextCheck(new[] { Due(300), Due(12) }, now).TotalSeconds, 3);
        Assert.Equal(30, ReminderService.NextCheck(new[] { new Note { DueAt = now.AddSeconds(5) } }, now).TotalSeconds);
        var snoozed = Due(-600);
        snoozed.ReminderSentAt = now.AddSeconds(-590);
        snoozed.ReminderSnoozedUntil = now.AddSeconds(10);
        Assert.Equal(10.05, ReminderService.NextCheck(new[] { snoozed }, now).TotalSeconds, 3);
    }

    private static MainWindow Board(List<Note> cards, out MainViewModel model)
    {
        var notes = new MockNoteService();
        notes.SetNotes(cards);
        model = new MainViewModel(notes, new MockEditorService(), new MockSettingsService());
        return new MainWindow(model, new ServiceCollection().BuildServiceProvider());
    }

    /// <summary>Sends the wheel the way Windows does: first down to the target, then back up unless someone took it.</summary>
    private static void Turn(FrameworkElement over, int delta)
    {
        UIElement target = JellyScroll.Find<ScrollContentPresenter>(over) ?? (UIElement)over;
        var preview = new MouseWheelEventArgs(Mouse.PrimaryDevice, 0, delta) { RoutedEvent = UIElement.PreviewMouseWheelEvent };
        target.RaiseEvent(preview);
        if (!preview.Handled) target.RaiseEvent(new MouseWheelEventArgs(Mouse.PrimaryDevice, 0, delta) { RoutedEvent = UIElement.MouseWheelEvent });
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
}

using System.Collections.ObjectModel;
using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Ironmantle.Controls;
using Ironmantle.Services;
using Ironmantle.ViewModels;
using Ironmantle.Views;

namespace Ironmantle.Tests;

public class StoryHistoryTests
{
    [Theory]
    [InlineData(1500, 1500)]
    [InlineData(-4, 1500)]
    [InlineData(19000, 20000)]
    [InlineData(int.MaxValue, 50000)]
    public void Any_number_becomes_one_there_is_to_pick(int given, int kept) => Assert.Equal(kept, StoryHistory.Fit(given));

    [AvaloniaFact]
    public void The_stories_keep_as_many_lines_as_you_pick_and_the_rest_do_not()
    {
        using var vm = new MainWindowViewModel([]);
        try
        {
            vm.StoryLinesIndex = Array.IndexOf(StoryHistory.Choices, 5000);
            vm.ReceiveText(string.Concat(Enumerable.Range(0, 5200).Select(i => $"Line {i}\r\n")) + "<prompt time=\"1\">&gt;</prompt>\r\n");
            Assert.Equal(5000, vm.FeedLines.Count);
            StoryHistory.Check();
            Assert.Equal(5000, StoryHistory.Lines);
            vm.StoryLinesIndex = 0;
            Assert.Equal(1500, vm.FeedLines.Count);
        }
        finally
        {
            StoryHistory.Set(1500);
        }
    }

    [AvaloniaFact]
    public void A_long_history_stays_quick_and_holds_still_while_it_is_laid_out()
    {
        // The test program has no styles, and without them nothing scrolls.
        var theme = new Avalonia.Themes.Fluent.FluentTheme();
        Avalonia.Application.Current!.Styles.Add(theme);
        try
        {
            LongHistory();
        }
        finally
        {
            Avalonia.Application.Current.Styles.Remove(theme);
        }
    }

    private static void LongHistory()
    {
        var rnd = new Random(5);
        var lines = new ObservableCollection<FeedLineViewModel>(Enumerable.Range(0, 20000).Select(i => new FeedLineViewModel(string.Empty, $"{i} " + string.Concat(Enumerable.Repeat("a kobold swings at you ", rnd.Next(1, 14))), FeedColors.Text)));
        using var vm = new MainWindowViewModel([]);
        var view = new StoryView(lines, new HudView(vm), GameFonts.Story, 0);
        var window = new Window { Content = view, Width = 700, Height = 900 };
        var watch = Stopwatch.StartNew();
        window.Show();
        var opened = watch.ElapsedMilliseconds;
        var page = window.GetVisualDescendants().OfType<StoryPage>().Single();
        var scroll = window.GetVisualDescendants().OfType<ScrollViewer>().First();
        bool AtEnd() => scroll.Offset.Y + scroll.Viewport.Height >= scroll.Extent.Height - 1;

        void Settle()
        {
            for (var turn = 0; turn < 5000 && page.Guessed > 0; turn++)
            {
                Dispatcher.UIThread.RunJobs();
            }

            Dispatcher.UIThread.RunJobs();
            Assert.Equal(0, page.Guessed);
        }

        Settle();
        Assert.True(AtEnd());
        var height = scroll.Extent.Height;

        // Reading far up, in a window that gets narrower: what is on screen stays there while the rest is laid out.
        view.PageBy(-300);
        Dispatcher.UIThread.RunJobs();
        Assert.False(AtEnd());
        watch.Restart();
        window.Width = 500;
        window.UpdateLayout();
        var narrowed = watch.ElapsedMilliseconds;
        Assert.True(page.Guessed > 1000);
        var first = page.FirstShown;
        watch.Restart();
        Settle();
        var settled = watch.ElapsedMilliseconds;
        Assert.InRange(page.FirstShown, first - 1, first + 1);
        Assert.True(scroll.Extent.Height > height * 1.1);
        Assert.False(AtEnd());

        view.ToEnd(top: false);
        Dispatcher.UIThread.RunJobs();
        Assert.True(AtEnd());
        watch.Restart();
        for (var i = 0; i < 200; i++)
        {
            lines.RemoveAt(0);
            lines.Add(new FeedLineViewModel(string.Empty, $"new {i}", FeedColors.Text));
            window.UpdateLayout();
        }

        Console.WriteLine($"20,000 lines: opened in {opened} ms, narrower in {narrowed} ms, all laid out in {settled} ms more, {watch.ElapsedMilliseconds / 200.0:0.00} ms a new line");
        Dispatcher.UIThread.RunJobs();
        Assert.True(AtEnd());
        window.Close();
    }
}

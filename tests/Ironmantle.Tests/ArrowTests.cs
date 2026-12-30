using System.Collections.ObjectModel;
using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Ironmantle.Controls;
using Ironmantle.Models;
using Ironmantle.Services;
using Ironmantle.ViewModels;
using Ironmantle.Views;

namespace Ironmantle.Tests;

public class ArrowTests
{
    [Fact]
    public void Five_panels_have_the_arrow_until_you_say_otherwise()
    {
        var old = JsonSerializer.Deserialize<HudSettings>("{}")!.Repair();
        Assert.Equal(["deaths", "speech", "story", "thoughts", "unified"], old.NewestArrows.Order());
        old.NewestArrows.Remove("story");
        old.NewestArrows.Add("loot");
        var kept = JsonSerializer.Deserialize<HudSettings>(JsonSerializer.Serialize(old))!.Repair();
        Assert.Equal(["deaths", "loot", "speech", "thoughts", "unified"], kept.NewestArrows.Order());
    }

    [Fact]
    public void A_layout_from_before_the_unified_story_gets_its_arrow_once()
    {
        var old = JsonSerializer.Deserialize<HudSettings>("""{"NewestArrows":["story"]}""")!.Repair();
        Assert.Equal(["story", "unified"], old.NewestArrows.Order());
        old.NewestArrows.Remove("unified");
        Assert.Equal(["story"], JsonSerializer.Deserialize<HudSettings>(JsonSerializer.Serialize(old))!.Repair().NewestArrows);
    }

    [AvaloniaFact]
    public void It_shows_while_scrolled_up_and_goes_to_the_bottom()
    {
        // The test program has no styles, and without them nothing scrolls.
        var theme = new Avalonia.Themes.Fluent.FluentTheme();
        Avalonia.Application.Current!.Styles.Add(theme);
        try
        {
            ScrollUpAndBack();
        }
        finally
        {
            Avalonia.Application.Current.Styles.Remove(theme);
        }
    }

    private static void ScrollUpAndBack()
    {
        using var vm = new MainWindowViewModel([]);
        var lines = new ObservableCollection<FeedLineViewModel>(Enumerable.Range(0, 200).Select(i => new FeedLineViewModel(string.Empty, [new FeedTextSegmentViewModel("line " + i, HudTheme.White)], HudTheme.White)));
        var view = new StoryView(lines, new HudView(vm), GameFonts.Story, 0) { HasArrow = true };
        var window = new Window { Width = 400, Height = 300, Content = view };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        Assert.False(view.Arrow.IsVisible);

        view.PageBy(-2);
        Dispatcher.UIThread.RunJobs();
        Assert.True(view.Arrow.IsVisible);
        view.HasArrow = false;
        Assert.False(view.Arrow.IsVisible);
        view.HasArrow = true;
        Assert.True(view.Arrow.IsVisible);

        view.Arrow.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Dispatcher.UIThread.RunJobs();
        Assert.False(view.Arrow.IsVisible);
        var scroll = ((Panel)view.Content!).Children.OfType<ScrollViewer>().Single();
        Assert.True(scroll.Offset.Y + scroll.Viewport.Height >= scroll.Extent.Height - 4);

        // And it follows new lines again.
        lines.Add(new FeedLineViewModel(string.Empty, [new FeedTextSegmentViewModel("new", HudTheme.White)], HudTheme.White));
        Dispatcher.UIThread.RunJobs();
        Assert.False(view.Arrow.IsVisible);
        Assert.True(scroll.Offset.Y + scroll.Viewport.Height >= scroll.Extent.Height - 4);
        window.Close();
    }
}

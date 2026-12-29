using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Ironmantle.Controls;
using Ironmantle.Models;
using Ironmantle.Services;

namespace Ironmantle.Tests;

public class SizeGuardTests
{
    /// <summary>Contents that misbehave at some sizes.</summary>
    private sealed class Awkward : Control
    {
        public Func<Size, bool> NeverRests { get; init; } = _ => false;

        public Func<Size, bool> IsSlow { get; init; } = _ => false;

        public int Passes { get; private set; }

        protected override Size ArrangeOverride(Size final)
        {
            Passes++;
            if (IsSlow(final))
            {
                Thread.Sleep(300);
            }

            if (NeverRests(final))
            {
                Dispatcher.UIThread.Post(InvalidateArrange, DispatcherPriority.Render);
            }

            return final;
        }
    }

    private static (Window Window, HudDock Dock, DockLayout Layout) Show(Control group)
    {
        var panels = new Dictionary<string, HudPanel>
        {
            ["story"] = new("story", "Story", "", "", PanelShape.Grow, () => new Border()),
            ["group"] = new("group", "Group", "", "", PanelShape.Fit, () => group),
            ["notes"] = new("notes", "Notes", "", "", PanelShape.Grow, () => new Border())
        };
        var layout = new DockLayout { Center = [DockGroup.Of("story")], Right = [DockGroup.Sized(200, "group"), DockGroup.Of("notes")], RightWidth = 260 };
        var dock = new HudDock(panels, layout, new Border { Height = 30 }, () => { });
        var window = new Window { Content = dock, Width = 900, Height = 600 };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        return (window, dock, layout);
    }

    /// <summary>Drags a splitter a pixel at a time and lets the layout finish after each.</summary>
    private static void Drag(Window window, HudDock dock, StandardCursorType kind, Vector way, int pixels)
    {
        var bar = dock.GetVisualDescendants().OfType<Border>().First(border => border.Cursor?.ToString() == kind.ToString() && border.Child is Avalonia.Controls.Shapes.Rectangle);
        var at = bar.TranslatePoint(new Point(bar.Bounds.Width / 2, bar.Bounds.Height / 2), window)!.Value;
        window.MouseDown(at, MouseButton.Left);
        for (var i = 1; i <= pixels; i++)
        {
            window.MouseMove(at + (way * i));
            Dispatcher.UIThread.RunJobs();
        }

        window.MouseUp(at + (way * pixels), MouseButton.Left);
        Dispatcher.UIThread.RunJobs();
    }

    [AvaloniaFact]
    public void A_row_height_that_never_comes_to_rest_goes_back_a_pixel()
    {
        var group = new Awkward { NeverRests = size => size.Height >= 221 };
        var (window, dock, layout) = Show(group);

        Drag(window, dock, StandardCursorType.SizeNorthSouth, new Vector(0, 1), 40);

        Assert.Equal(220, layout.Right[0].Height);
        var passes = group.Passes;
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(passes, group.Passes);
    }

    [AvaloniaFact]
    public void A_dock_width_that_never_comes_to_rest_goes_back_a_pixel()
    {
        var (window, dock, layout) = Show(new Awkward { NeverRests = size => size.Width is > 100 and < 246 });
        Drag(window, dock, StandardCursorType.SizeWestEast, new Vector(1, 0), 40);

        Assert.InRange(layout.RightWidth, 246, 255);
    }

    [AvaloniaFact]
    public void A_height_that_takes_too_long_goes_back()
    {
        var usual = SizeGuard.Slow;
        SizeGuard.Slow = TimeSpan.FromMilliseconds(250);
        try
        {
            var (window, dock, layout) = Show(new Awkward { IsSlow = size => size.Height >= 211 });
            Drag(window, dock, StandardCursorType.SizeNorthSouth, new Vector(0, 1), 30);
            Assert.Equal(210, layout.Right[0].Height);
        }
        finally
        {
            SizeGuard.Slow = usual;
        }
    }

    [AvaloniaFact]
    public void Ordinary_drags_go_all_the_way()
    {
        var (window, dock, layout) = Show(new Awkward());

        Drag(window, dock, StandardCursorType.SizeNorthSouth, new Vector(0, 1), 40);
        Drag(window, dock, StandardCursorType.SizeWestEast, new Vector(-1, 0), 40);

        Assert.Equal((240, 300), (layout.Right[0].Height!.Value, layout.RightWidth));
    }

    [AvaloniaFact]
    public void A_panel_window_goes_back_too()
    {
        var group = new Awkward { NeverRests = size => size.Width >= 500 };
        var (_, dock, _) = Show(group);
        dock.PopUp("group");
        Dispatcher.UIThread.RunJobs();
        var floating = Assert.IsAssignableFrom<Window>(TopLevel.GetTopLevel(group));
        floating.Width = 450;
        Dispatcher.UIThread.RunJobs();

        floating.Width = 520;
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(450, floating.ClientSize.Width);
    }

    [AvaloniaFact]
    public void A_freeze_is_written_down_with_what_was_resized()
    {
        var notes = new System.Collections.Concurrent.ConcurrentQueue<string>();
        // Not disposed of here: the watch may still be looking at it when the test is over.
        var stop = new CancellationTokenSource();
        var watch = new Thread(() => FreezeWatch.Watch(() => "group to 212 high", TimeSpan.FromMilliseconds(20), TimeSpan.FromMilliseconds(200), notes.Enqueue, stop.Token)) { IsBackground = true };
        watch.Start();
        Thread.Sleep(600);
        var since = Stopwatch.StartNew();
        while (notes.Count < 2 && since.ElapsedMilliseconds < 5000)
        {
            Dispatcher.UIThread.RunJobs();
            Thread.Sleep(5);
        }

        stop.Cancel();
        Assert.Contains("group to 212 high", notes.First());
        Assert.Contains("answers again", notes.Last());
    }
}

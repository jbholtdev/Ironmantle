using Avalonia.Headless.XUnit;
using Ironmantle.Controls;
using Ironmantle.Models;
using Ironmantle.Services;
using Ironmantle.ViewModels;

namespace Ironmantle.Tests;

public class QuickBarTests
{
    // As foreach writes it. It puts how far along it is in a separator.
    private static string Foreach(string state, string item) =>
        $"<dialogData clear='true' id='quick-foreach-1'><label id='a' value='Foreach: '/><label id='b' value='{state}'/><sep/>" +
        $"<link cmd=';kill foreach' id='c' value='stop'/><sep/><sep id='d' value='{item}'/></dialogData>";

    [AvaloniaFact]
    public void A_script_line_says_what_the_script_sent()
    {
        var bar = new QuickBar("foreach");
        var reader = new GameStreamReader(new GameState());
        var opened = new List<string>();
        reader.DialogOpened += tag => opened.Add(tag.Attrs["location"]);
        reader.DialogUpdated += tag => bar.Update(tag.Children, clear: true);

        reader.Feed($"<openDialog id='quick-foreach-1' location='quickBar' title='foreach'>{Foreach("Running", "[1/20] (0%) &quot;a ring&quot;")}</openDialog>\n");
        Assert.Equal(["quickBar"], opened);
        Assert.Equal("Foreach:  Running stop [1/20] (0%) \"a ring\"", bar.Text);

        reader.Feed(Foreach("Paused", "[2/20] (5%) &quot;a gem&quot;") + "\n");
        Assert.Equal("Foreach:  Paused stop [2/20] (5%) \"a gem\"", bar.Text);
    }

    [AvaloniaFact]
    public void The_games_own_quick_bars_are_left_out()
    {
        var reader = new GameStreamReader(new GameState());
        var seen = 0;
        reader.DialogOpened += _ => seen++;
        reader.DialogUpdated += _ => seen++;

        reader.Feed("<openDialog id='quick-simu' location='quickBar'><dialogData id='quick-simu'><link id='a' value='x' cmd='y'/></dialogData></openDialog>\n");

        Assert.Equal(0, seen);
    }
}

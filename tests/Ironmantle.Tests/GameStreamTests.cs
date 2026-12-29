using Avalonia.Headless.XUnit;
using Ironmantle.Models;
using Ironmantle.Services;
using Ironmantle.ViewModels;

namespace Ironmantle.Tests;

public class GameStreamTests
{
    private const string Fight =
        "<pushStream id=\"thoughts\"/>[General] Ann thinks, \"hi &amp; bye\"\n<popStream/>" +
        "You also see <pushBold/>a <a exist=\"12\" noun=\"kobold\">kobold</a><popBold/>.\n" +
        "<dialogData id='minivitals'><progressBar id='health' value='50' text='health 60/120' left='0%' top='0%' width='20%' height='100%'/></dialogData>\n" +
        "<prompt time=\"1\">&gt;</prompt>\n";

    private static List<string> Read(IEnumerable<string> chunks)
    {
        var lines = new List<string>();
        var reader = new GameStreamReader(new GameState());
        reader.LineReady += (stream, line) => lines.Add($"{stream}|{string.Concat(line.Segments.Select(segment => segment.Text))}");
        foreach (var chunk in chunks)
        {
            reader.Feed(chunk);
        }

        return lines;
    }

    [AvaloniaFact]
    public void Text_goes_to_its_own_window_without_the_tags()
    {
        var lines = Read([Fight]);

        Assert.Contains("thoughts|[General] Ann thinks, \"hi & bye\"", lines);
        Assert.Contains("|You also see a kobold.", lines);
        Assert.DoesNotContain(lines, line => line.Contains("exist="));
    }

    [AvaloniaFact]
    public void It_does_not_matter_where_the_network_splits_the_text()
    {
        var whole = Read([Fight]);
        for (var size = 1; size < 40; size++)
        {
            Assert.Equal(whole, Read(Fight.Chunk(size).Select(chunk => new string(chunk))));
        }
    }

    [AvaloniaTheory]
    [InlineData("<pushStream id=\"familiar\"/>")]
    [InlineData("<stream id=\"thoughts\">")]
    [InlineData("<component id='room objs'>")]
    [InlineData("<dialogData id='minivitals'>")]
    [InlineData("<dialogData id='from a script'>")]
    [InlineData("<inv id='stow'>")]
    [InlineData("<openDialog id='x'><dialogData id='expr'><dynaStream id='y'>")]
    public void Something_left_open_ends_at_the_next_prompt(string open)
    {
        var lines = Read([$"{open}cut short\n<prompt time=\"1\">&gt;</prompt>\nA kobold swings at you!\n<prompt time=\"2\">&gt;</prompt>\n"]);

        Assert.Contains("|A kobold swings at you!", lines);
        Assert.Equal("|>", lines[^1]);
    }

    [AvaloniaFact]
    public void Nonsense_times_do_not_stop_the_rest_from_being_read()
    {
        var lines = Read([
            $"<prompt time=\"1\">&gt;</prompt>\n<roundTime value='{long.MaxValue}'/><castTime value='{long.MinValue}'/>" +
            "<dialogData id='Buffs'><progressBar id='1' value='1' text='Haste' time='99999999999:99999999999:1'/>" +
            "<progressBar id='2' value='1' text='Haste' time='999999:999999:999999'/></dialogData>\nStill here.\n"]);

        Assert.Contains("|Still here.", lines);
    }

    [AvaloniaFact]
    public void Broken_input_never_throws()
    {
        var random = new Random(1);
        for (var turn = 0; turn < 2000; turn++)
        {
            var text = Fight.ToCharArray();
            for (var change = 0; change < 6; change++)
            {
                text[random.Next(text.Length)] = "<>/'\"& \n="[random.Next(9)];
            }

            Read([new string(text) + "\n"]);
        }
    }

    [AvaloniaFact]
    public void Another_players_words_cannot_become_a_tag()
    {
        var lines = Read(["Bob says, \"&lt;clearStream id=\"main\"/&gt;\"\n"]);
        Assert.Contains("|Bob says, \"<clearStream id=\"main\"/>\"", lines);
    }

    [AvaloniaFact]
    public void Directions_and_speech_have_colors_of_their_own()
    {
        var lines = new List<IReadOnlyList<FeedSegmentViewModel>>();
        var reader = new GameStreamReader(new GameState());
        reader.LineReady += (_, line) => lines.Add(line.Segments);
        reader.Feed("Obvious paths: <d>north</d>, <d>east</d>\n<preset id='speech'>Bob says</preset>, \"Hi.\"\n");

        Assert.All(lines[0], segment => Assert.Same(FeedColors.Exits, segment.Foreground));
        Assert.Same(FeedColors.Speech, lines[1][0].Foreground);
        Assert.NotSame(FeedColors.Exits, FeedColors.Speech);
    }

    [AvaloniaFact]
    public void A_highlight_wins_over_the_color_of_directions()
    {
        FeedLineViewModel? line = null;
        var reader = new GameStreamReader(new GameState());
        reader.LineReady += (_, read) => line = read;
        reader.Feed("Obvious paths: <d>north</d>, <d>east</d>\n");
        var highlights = new HighlightEngine();
        highlights.Use([new HighlightRule { Text = "Obvious Paths:", Color = "#FF0000", IgnoreCase = true }]);

        var label = highlights.Apply(line!).Segments;
        Assert.Equal("Obvious paths:", label[0].Text);
        Assert.NotSame(FeedColors.Exits, label[0].Foreground);
        Assert.All(label.Skip(1), segment => Assert.Same(FeedColors.Exits, segment.Foreground));

        highlights.Use([new HighlightRule { Text = "Obvious paths:", Color = "#FF0000", WholeLine = true }]);
        var whole = highlights.Apply(line!).Segments;
        Assert.DoesNotContain(whole, segment => ReferenceEquals(segment.Foreground, FeedColors.Exits));
        Assert.Equal(["north", "east"], whole.OfType<FeedLinkSegmentViewModel>().Select(link => link.Text));
    }

    [AvaloniaFact]
    public void The_script_list_from_Lich_is_passed_on()
    {
        string? list = null;
        var reader = new GameStreamReader(new GameState());
        reader.ScriptListRead += text => list = text;
        reader.Feed("<lichScripts v=\"1\" char=\"%3B\" list=\"bigshot:0,go2:1\"/>\n");
        Assert.Equal("bigshot:0,go2:1", list);
    }

    [AvaloniaFact]
    public void Signs_of_hiding_stay_until_the_room_is_shown_again()
    {
        var state = new GameState { HiddenPeople = 2 };
        var reader = new GameStreamReader(state);
        reader.Feed("<component id='room objs'>You also see a <a exist=\"1\" noun=\"rock\">rock</a>.</component>\n");
        Assert.Equal(2, state.HiddenPeople);
        reader.Feed("<style id=\"roomName\" />[A Path]\n<style id=\"\"/>\n");
        Assert.Equal(0, state.HiddenPeople);
        state.HiddenPeople = 1;
        reader.Feed("<nav rm='5'/>\n");
        Assert.Equal(0, state.HiddenPeople);
    }

    [AvaloniaTheory]
    [InlineData("value='25' text='fresh and clear' field_exp='7' max_field_exp='1005'", 0.7, "7/1005")]
    [InlineData("value='100' text='must rest' field_exp='950' max_field_exp='1000'", 95, "950/1000")]
    [InlineData("value='100' text='saturated' field_exp='1407' max_field_exp='1005'", 140, "1407/1005")]
    [InlineData("value='50' text='clear'", 50, "")]
    [InlineData("value='50' text='clear' field_exp='0' max_field_exp='0'", 50, "0/0")]
    public void The_mind_is_as_full_as_its_numbers_say(string sent, double percent, string text)
    {
        var state = new GameState();
        new GameStreamReader(state).Feed($"<dialogData id='expr'><progressBar id='mindState' {sent}/></dialogData>\n");
        Assert.Equal(percent, state.Mind.Percent, 0.1);
        Assert.Equal(text, state.Mind.Text);
    }
}

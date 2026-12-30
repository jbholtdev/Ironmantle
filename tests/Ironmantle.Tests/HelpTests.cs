using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Ironmantle.Controls;
using Ironmantle.Services;
using Ironmantle.ViewModels;
using Ironmantle.Views;

namespace Ironmantle.Tests;

public class HelpTests
{
    /// <summary>The folder with the guides in it.</summary>
    public static string Repository { get; } = FindRepository();

    private static string FindRepository()
    {
        var folder = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(folder, "csharp-scripts.md")))
        {
            folder = Path.GetDirectoryName(folder)!;
        }

        return folder;
    }

    private static IEnumerable<string> Links(string text) => MarkdownPage.Read(text).Where(block => block is not MarkdownPage.Code).SelectMany(block => block.Words).SelectMany(MarkdownPage.Links);

    private static bool Exists(string place)
    {
        var parts = place.Split('#', 2);
        return HelpLibrary.Find(parts[0]) is { } topic && (parts.Length == 1 || topic.Sections.Any(section => section.Anchor == parts[1]));
    }

    [Fact]
    public void Every_guide_is_in_the_help()
    {
        var files = Directory.GetFiles(Path.Combine(Repository, "docs"), "*.md").Select(file => "docs/" + Path.GetFileName(file)).Where(file => file != "docs/README.md");
        Assert.Equal(files.Append("csharp-scripts.md").Append("lich-scripts.md").Order(), HelpLibrary.Topics.Select(topic => topic.File).Order());
        Assert.Equal(HelpLibrary.Start, HelpLibrary.Topics[0].File);
    }

    [Fact]
    public void Every_link_and_picture_leads_somewhere()
    {
        var pages = HelpLibrary.Topics.Select(topic => (topic.File, topic.Text)).ToList();
        pages.Add(("docs/README.md", File.ReadAllText(Path.Combine(Repository, "docs", "README.md"))));
        pages.Add(("README.md", File.ReadAllText(Path.Combine(Repository, "README.md"))));
        var wrong = new List<string>();
        foreach (var (file, text) in pages)
        {
            foreach (var link in Links(text))
            {
                var (guide, address) = HelpLibrary.Follow(file, link);
                const string here = "https://github.com/jbholtdev/Ironmantle/blob/main/";
                var fine = guide is not null ? Exists(guide)
                    : address?.StartsWith(here, StringComparison.Ordinal) == true ? address[here.Length..].Split('#')[0] is var name && (name == file || File.Exists(Path.Combine(Repository, name)))
                    : address is not null;
                if (!fine)
                {
                    wrong.Add($"{file}: {link}");
                }
            }

            wrong.AddRange(MarkdownPage.Read(text).OfType<MarkdownPage.Picture>()
                .Where(picture => !File.Exists(Path.GetFullPath(Path.Combine(Repository, Path.GetDirectoryName(file)!, picture.Source))))
                .Select(picture => $"{file}: {picture.Source}"));
        }

        Assert.Empty(wrong);
    }

    [AvaloniaFact]
    public void Every_panel_is_in_the_guide_and_has_its_help()
    {
        using var vm = new MainWindowViewModel([]);
        var panels = new HudView(vm).Panels.ToList();
        var listed = HelpLibrary.Find("docs/panels.md")!.Text;
        Assert.True(panels.Count > 35);
        Assert.Empty(panels.Where(panel => !listed.Contains(panel.Title, StringComparison.Ordinal)).Select(panel => panel.Title));
        Assert.Empty(panels.Where(panel => !Exists(HelpLibrary.ForPanel(panel.Id, panel.Shelf))).Select(panel => panel.Title));
        Assert.True(Exists(HelpLibrary.ForPanel("window:Bigshot", "From scripts")));
        Assert.True(Exists(HelpLibrary.ForPanel("web:1", "Web pages")));
        Assert.All(Enum.GetValues<ProfileSection>(), section => Assert.True(Exists(MainWindowViewModel.HelpFor(section)), section.ToString()));
    }

    [Theory]
    [InlineData("C# scripts", "c-scripts")]
    [InlineData("Quests, experience and your shop", "quests-experience-and-your-shop")]
    [InlineData("**Bold** and `code`", "bold-and-code")]
    public void Headings_get_the_names_GitHub_gives_them(string heading, string anchor) => Assert.Equal(anchor, MarkdownPage.Anchor(heading));

    [Theory]
    [InlineData("docs/hunting.md", "groups.md#alerts", "docs/groups.md#alerts", null)]
    [InlineData("docs/scripts.md", "../csharp-scripts.md", "csharp-scripts.md", null)]
    [InlineData("docs/map.md", "https://gswiki.play.net/", null, "https://gswiki.play.net/")]
    [InlineData("docs/map.md", "../BUILDING.md", null, "https://github.com/jbholtdev/Ironmantle/blob/main/BUILDING.md")]
    [InlineData("docs/map.md", "file:///C:/Windows/notepad.exe", null, null)]
    public void Links_open_a_guide_or_the_browser(string from, string link, string? guide, string? address) => Assert.Equal((guide, address), HelpLibrary.Follow(from, link));

    [Fact]
    public void Markdown_is_read_as_it_is_meant()
    {
        var blocks = MarkdownPage.Read("# One\nfirst\nsecond\n\n1. step\n   goes on\n  - under\n\n| A | B |\n| --- | --- |\n| `x \\| y` | z |\n\n```ruby\n# not a heading\n```\n![A map](images/map.png)");
        Assert.Collection(
            blocks,
            block => Assert.Equal(new MarkdownPage.Heading(1, "One"), block),
            block => Assert.Equal(new MarkdownPage.Paragraph("first second"), block),
            block => Assert.Equal(new MarkdownPage.Item(0, "1.", "step goes on"), block),
            block => Assert.Equal(new MarkdownPage.Item(1, "•", "under"), block),
            block => Assert.Equal([["A", "B"], ["`x | y`", "z"]], Assert.IsType<MarkdownPage.Table>(block).Lines),
            block => Assert.Equal(new MarkdownPage.Code("ruby", "# not a heading"), block),
            block => Assert.Equal(new MarkdownPage.Picture("A map", "images/map.png"), block));
        Assert.Equal("Tre never colors a tree, 2*3*4", MarkdownPage.Plain("*Tre* never colors a *tree*, 2*3*4"));
    }

    [Theory]
    [InlineData("disarmed", "docs/groups.md")]
    [InlineData("two docks", "docs/panels.md")]
    [InlineData("backup restore", "docs/saving.md")]
    public void Search_finds_the_right_guide(string words, string file) => Assert.Contains(HelpLibrary.Search(words).Take(4), part => part.Topic.File == file);

    [Fact]
    public void Search_finds_nothing_for_nonsense() => Assert.Empty(HelpLibrary.Search("xyzzy"));

    [AvaloniaFact]
    public void The_window_opens_every_guide_and_goes_back()
    {
        // The test program has no styles, and without them nothing scrolls.
        var styles = Avalonia.Application.Current!.Styles;
        var theme = new Avalonia.Themes.Fluent.FluentTheme();
        styles.Add(theme);
        string? browser = null;
        var window = new HelpWindow(address => browser = address);
        window.Show();
        foreach (var topic in HelpLibrary.Topics)
        {
            window.Show(topic.File);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(topic, window.Topic);
            Assert.All(topic.Sections, section => Assert.True(window.Page!.HasHeading(section.Anchor), section.Heading));
        }

        window.Show("docs/scripts.md#c-scripts");
        Dispatcher.UIThread.RunJobs();
        Assert.True(window.At > 100);
        double place;

        // A click on a link opens its guide, and Back returns to where you were.
        var link = window.Page!.GetVisualDescendants().OfType<LinkText>().First(text => text.Addresses.Contains("../csharp-scripts.md"));
        var words = link.TextLayout.HitTestTextRange(string.Concat(link.Inlines!.OfType<Avalonia.Controls.Documents.Run>().Select(run => run.Text)).IndexOf("C# guide", StringComparison.Ordinal), 8).First();
        link.BringIntoView();
        Dispatcher.UIThread.RunJobs();
        place = window.At;
        var point = link.TranslatePoint(words.Center, window)!.Value;
        window.MouseMove(point);
        window.MouseDown(point, Avalonia.Input.MouseButton.Left);
        window.MouseUp(point, Avalonia.Input.MouseButton.Left);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("csharp-scripts.md", window.Topic!.File);
        Assert.Equal(0, window.At);
        window.KeyPress(Avalonia.Input.Key.Left, Avalonia.Input.RawInputModifiers.Alt, Avalonia.Input.PhysicalKey.ArrowLeft, null);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("docs/scripts.md", window.Topic!.File);
        Assert.Equal(place, window.At);
        window.Search.Text = "roundtime";
        Dispatcher.UIThread.RunJobs();
        window.Show("docs/nothing.md");
        Assert.Equal("docs/scripts.md", window.Topic!.File);
        Assert.Null(browser);
        window.Close();
        styles.Remove(theme);
    }

    [AvaloniaFact]
    public void Menus_ask_for_the_place_they_are_about()
    {
        using var vm = new MainWindowViewModel([]);
        var asked = new List<string>();
        vm.HelpRequested += asked.Add;
        vm.ShowHelpCommand.Execute(null);
        vm.OpenProfileThemesCommand.Execute(null);
        vm.ShowPageHelpCommand.Execute(null);
        Assert.Equal([HelpLibrary.Start, "docs/customize.md#themes"], asked);
    }
}

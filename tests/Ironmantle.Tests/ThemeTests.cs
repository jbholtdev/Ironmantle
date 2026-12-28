using Avalonia.Headless.XUnit;
using Avalonia.Media;
using Ironmantle.Controls;
using Ironmantle.Services;

namespace Ironmantle.Tests;

public sealed class ThemeTests : IDisposable
{
    private readonly string _folder = Directory.CreateDirectory(Path.Combine(Setup.Home, Guid.NewGuid().ToString("N"))).FullName;

    public ThemeTests() => Dispose();

    public void Dispose()
    {
        // The folder is not there yet when these run first, and then deleting would fail.
        if (File.Exists(Themes.FilePath))
        {
            File.Delete(Themes.FilePath);
        }

        Themes.Load();
    }

    private static Theme Named(string name) => Themes.All.Single(theme => theme.Name == name);

    private static double Contrast(Color a, Color b)
    {
        var (x, y) = (Themes.Brightness(a), Themes.Brightness(b));
        return (Math.Max(x, y) + 0.05) / (Math.Min(x, y) + 0.05);
    }

    public static TheoryData<string> BuiltIn => [.. Themes.BuiltIn.Select(theme => theme.Name)];

    [AvaloniaTheory]
    [MemberData(nameof(BuiltIn))]
    public void Every_built_in_theme_can_be_read(string name)
    {
        var theme = Named(name);
        foreach (var back in new[] { "window", "panel", "bar", "button", "field" })
        {
            foreach (var ink in new[] { "text", "quiet", "heading" })
            {
                Assert.True(Contrast(Color.Parse(theme[ink]), Color.Parse(theme[back])) >= 4.5, $"{ink} on {back}");
            }
        }

        // Selected buttons, and what the mouse is on, are filled with a shade of the borders.
        foreach (var back in new[] { "#3D3524", "#4A3F26" })
        {
            Assert.True(Contrast(Colors.White, Themes.In(theme, back)) >= 4.5, "white on " + back);
        }

        foreach (var end in new[] { "#E0BE70", "#9A7932" })
        {
            Assert.True(Contrast(Themes.In(theme, "#17120A"), Themes.In(theme, end)) >= 3, "letters on a bright button, " + end);
        }
    }

    [AvaloniaFact]
    public void Iron_and_brass_is_exactly_the_colours_in_the_code()
    {
        foreach (var color in new[] { "#090C10", "#8D7440", "#E6080A0D", "#17120A", "#7A7360" })
        {
            Assert.Equal(Color.Parse(color), Themes.Now(color));
        }
    }

    [AvaloniaFact]
    public void Brushes_already_in_use_follow_the_theme_and_the_rest_stays()
    {
        var ground = Assert.IsType<SolidColorBrush>(HudTheme.Ground);
        var plate = Assert.IsType<LinearGradientBrush>(HudTheme.Plate);
        var link = GameColors.Brush("link").Color;

        Themes.Pick(Named("Midnight blue"));

        Assert.Equal(Color.Parse("#080C14"), ground.Color);
        Assert.Equal(Color.Parse("#243250"), plate.GradientStops[0].Color);
        Assert.Equal(link, GameColors.Brush("link").Color);
        Assert.Equal(Color.Parse("#C2323C"), ((IGradientBrush)MeterStyle.Health.Fill).GradientStops[0].Color);
        Assert.Equal(0xE6, Themes.Now("#E6080A0D").A);
    }

    [AvaloniaFact]
    public void A_theme_of_your_own_is_kept_and_can_be_shared()
    {
        Themes.Pick(Named("Ember"));
        Themes.Copy();
        Themes.SetColor("accent", "#12AB34");
        Assert.True(Themes.Rename("Mine"));
        Assert.False(Themes.Rename("graphite"));
        Assert.False(Themes.Rename("  "));
        var file = Path.Combine(_folder, "Mine.imtheme");
        Themes.Export(Themes.Current, file);

        Themes.Load();
        Assert.Equal(("Mine", "#12AB34", "#0F090A"), (Themes.Current.Name, Themes.Current["accent"], Themes.Current["window"]));

        Assert.Equal("Mine 2", Themes.Import(file).Name);
        Assert.Equal("Mine 3", Themes.Import(file).Name);
        Assert.Equal("#12AB34", Themes.Current["accent"]);
        Themes.Delete();
        Assert.Equal("Iron and brass", Themes.Current.Name);
        Assert.Equal(["Mine", "Mine 2"], Themes.Own.Select(theme => theme.Name));
    }

    [AvaloniaTheory]
    [InlineData("not json")]
    [InlineData("null")]
    [InlineData("[]")]
    [InlineData("{}")]
    [InlineData("{\"IronmantleTheme\":1,\"Name\":\"x\"}")]
    [InlineData("{\"IronmantleTheme\":1,\"Name\":\"\",\"Colors\":{\"text\":\"#FFFFFF\"}}")]
    [InlineData("{\"IronmantleTheme\":1,\"Name\":\"x\",\"Colors\":{\"text\":\"red\",\"other\":\"#FFFFFF\"}}")]
    [InlineData("{\"IronmantleTheme\":2,\"Name\":\"x\",\"Colors\":{\"text\":\"#FFFFFF\"}}")]
    public void A_file_that_is_no_theme_is_refused(string text)
    {
        var file = Path.Combine(_folder, "bad.imtheme");
        File.WriteAllText(file, text);
        Assert.Throws<InvalidDataException>(() => Themes.Import(file));
        Assert.Empty(Themes.Own);
    }

    [AvaloniaFact]
    public void Colours_that_make_no_sense_are_left_out()
    {
        var file = Path.Combine(_folder, "half.imtheme");
        File.WriteAllText(file, "{\"IronmantleTheme\":1,\"Name\":\"Half\\u0007 of it\",\"Colors\":{\"text\":\"#aabbcc\",\"window\":\"#12\",\"panel\":null}}");
        var theme = Themes.Import(file);
        Assert.Equal(("Half of it", "#AABBCC", "#090C10"), (theme.Name, theme["text"], theme["window"]));
    }

    [AvaloniaTheory]
    [InlineData("{\"Current\":\"gone\",\"Own\":[null,{\"Name\":null,\"Colors\":null},{\"Name\":\"Ember\",\"Colors\":{}}]}")]
    [InlineData("{}")]
    [InlineData("oops")]
    public void A_damaged_settings_file_gives_the_usual_theme(string text)
    {
        AppPaths.WriteWhole(Themes.FilePath, text);
        Themes.Load();
        Assert.Equal("Iron and brass", Themes.Current.Name);
        Assert.Empty(Themes.Own);
    }
}

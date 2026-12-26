using System.Text.Json;
using Avalonia.Headless.XUnit;
using Ironmantle.Models;
using Ironmantle.Services;
using Ironmantle.ViewModels;

namespace Ironmantle.Tests;

/// <summary>A settings file may come from anybody.</summary>
public class ImportTests
{
    private static SettingsEntry Entry(string kind, string name, object data, string? character = null) => new(kind, character, name, JsonSerializer.SerializeToElement(data));

    [AvaloniaTheory]
    [InlineData(@"\\evil\share\ding.wav", false)]
    [InlineData("//evil/share/ding.wav", false)]
    [InlineData("ding.wav", false)]
    [InlineData(@"C:\Sounds\ding.wav", true)]
    public void A_highlight_cannot_play_a_sound_from_another_computer(string sound, bool kept)
    {
        const string text = "import sound test";
        SettingsParts.Apply([Entry("highlight", text, new HighlightRule { Text = text, Color = "#FFFFFF", Sound = sound })], null, null);

        var rule = HighlightStore.Load(null).Single(rule => rule.Text == text);
        Assert.Equal(kept ? sound : null, rule.Sound);
    }

    [AvaloniaTheory]
    [InlineData("script", @"..\..\evil", null)]
    [InlineData("script", "fine", @"..\Ann")]
    [InlineData("nonsense", "x", null)]
    public void Names_that_lead_elsewhere_cannot_be_ticked(string kind, string name, string? character) =>
        Assert.False(SettingsParts.Item(Entry(kind, name, "put hello", character)).IsSelected);

    [AvaloniaFact]
    public void Damaged_entries_are_shown_but_cannot_be_ticked() => Assert.False(SettingsParts.Item(Entry("alias", "x", new[] { 1, 2 })).IsSelected);

    [AvaloniaTheory]
    [InlineData("<settings/>", "Wrayth")]
    [InlineData("{ broken", "damaged")]
    [InlineData("{}", "not an Ironmantle settings file")]
    [InlineData("{\"IronmantleSettings\":99}", "newer")]
    public void Other_files_are_refused_with_a_reason(string content, string reason)
    {
        var folder = Setup.Folder("import");
        Setup.Write(folder, "file.json", content);
        Assert.Contains(reason, Assert.Throws<InvalidDataException>(() => SettingsFile.Read(Path.Combine(folder, "file.json"))).Message);
    }

    [AvaloniaFact]
    public void What_is_saved_can_be_read_back()
    {
        var path = Path.Combine(Setup.Folder("export"), "settings.json");
        new SettingsFile("1.0", DateTime.UtcNow, [Entry("alias", "gg", new { Trigger = "gg", Commands = "go gate" }, "Ann")]).Write(path);

        var entry = Assert.Single(SettingsFile.Read(path).Entries);
        Assert.Equal(("alias", "Ann", "gg"), (entry.Kind, entry.Character, entry.Name));
    }
}

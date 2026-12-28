using Ironmantle.Services;

namespace Ironmantle.Tests;

public class RawLogTests
{
    private static readonly DateTime Night = new(2026, 12, 31, 23, 59, 59);
    private static readonly DateTime Morning = new(2027, 1, 1, 0, 0, 1);

    private readonly LogSettings _settings = new() { On = true, AsXml = true, Folder = Directory.CreateDirectory(Path.Combine(Setup.Home, Guid.NewGuid().ToString("N"))).FullName };

    private string Read(DateTime day, string who = "Ann") => File.ReadAllText(StoryLog.RawPathFor(_settings.Home, who, day));

    [Fact]
    public void The_file_is_exactly_what_the_game_sent()
    {
        const string sent = "<pushStream id='speech'/>Bob says, \"h\u00e9 &amp; you\"\r\n<popStream/>\r\n\r\n\r\n<prompt time=\"1\">&gt;</prompt>\r\n";
        using (var log = new StoryLog())
        {
            foreach (var part in sent.Chunk(7))
            {
                log.AddRaw(_settings, "Ann", new string(part), Night);
                log.Flush();
            }
        }

        Assert.Equal(sent, Read(Night));
        Assert.EndsWith(Path.Combine("Ann", "2026-12", "2026-12-31 Ann.xml"), StoryLog.RawPathFor(_settings.Home, "Ann", Night));
    }

    [Fact]
    public void Midnight_does_not_cut_a_tag_in_two()
    {
        using (var log = new StoryLog())
        {
            log.AddRaw(_settings, "Ann", "one\r\n<prompt ti", Night);
            log.AddRaw(_settings, "Ann", "me=\"5\">", Morning);
            log.AddRaw(_settings, "Ann", "&gt;</prompt>\r\ntwo\r\n", Morning);
        }

        Assert.Equal("one\r\n<prompt time=\"5\">&gt;</prompt>\r\n", Read(Night));
        Assert.Equal("two\r\n", Read(Morning));
    }

    [Fact]
    public void A_new_login_starts_on_a_line_of_its_own()
    {
        using (var log = new StoryLog())
        {
            log.AddRaw(_settings, "Ann", "cut o", Night);
            log.Begin();
            log.AddRaw(_settings, "Bea", "hers\r\n", Night);
            log.AddRaw(_settings, "Ann", "<mode id=\"GAME\"/>", Night);
        }

        Assert.Equal("cut o\r\n<mode id=\"GAME\"/>\r\n", Read(Night));
        Assert.Equal("hers\r\n", Read(Night, "Bea"));
    }

    [Theory]
    [InlineData(false, false, true)]
    [InlineData(false, true, false)]
    [InlineData(true, false, false)]
    public void Something_is_always_saved(bool page, bool xml, bool text) =>
        Assert.Equal(text, new LogSettings { AsText = false, AsPage = page, AsXml = xml }.Repair().AsText);
}

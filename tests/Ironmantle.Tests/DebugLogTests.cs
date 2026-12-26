using Ironmantle.Services;

namespace Ironmantle.Tests;

public class DebugLogTests
{
    [Fact]
    public void A_log_never_grows_past_its_limit()
    {
        var log = new DebugLog("size-test");
        var text = new string('x', 1_000_000);
        for (var turn = 0; turn < 35; turn++)
        {
            log.Write(text);
        }

        log.Close();
        var files = Directory.GetFiles(DebugLog.Folder, "size-test*");
        Assert.Equal(2, files.Length);
        Assert.InRange(files.Sum(file => new FileInfo(file).Length), 10_000_000, 23_000_000);
    }
}

using System;
using System.IO;
using System.Text;

namespace Ironmantle.Services;

/// <summary>
/// A troubleshooting log in RuntimeData. Each window holds its own file open for as long as it runs:
/// the first gets name.log, the next name-2.log and so on. Logging never throws, because it is called
/// from the loops that read the game, and an error there would drop the character's connection.
/// </summary>
public sealed class DebugLog(string name)
{
    private const int MaxWindows = 40;

    private readonly object _gate = new();
    private StreamWriter? _writer;
    private bool _opened;

    /// <summary>The file this window writes to.</summary>
    public string FilePath { get; private set; } = Path.Combine(AppContext.BaseDirectory, "RuntimeData", $"{name}.log");

    public void Write(string text)
    {
        lock (_gate)
        {
            try
            {
                if (!_opened)
                {
                    _opened = true;
                    _writer = Open();
                }

                _writer?.WriteLine($"[{DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss.fff zzz}] {text}");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ObjectDisposedException)
            {
                // A full disk, say. Playing matters more than the log.
            }
        }
    }

    private StreamWriter? Open()
    {
        var folder = Path.Combine(AppContext.BaseDirectory, "RuntimeData");
        Directory.CreateDirectory(folder);
        for (var window = 1; window <= MaxWindows; window++)
        {
            try
            {
                var path = Path.Combine(folder, window == 1 ? $"{name}.log" : $"{name}-{window}.log");
                var file = new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.Read);
                FilePath = path;
                return new StreamWriter(file, new UTF8Encoding(false)) { AutoFlush = true };
            }
            catch (IOException)
            {
                // Another window has this one.
            }
        }

        return null;
    }
}

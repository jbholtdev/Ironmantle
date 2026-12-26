using System;
using System.IO;
using System.Text;

namespace Ironmantle.Services;

/// <summary>
/// A log for finding out what went wrong. Each window holds its own file open for as long as it runs:
/// the first gets name.log, the next name-2.log and so on. A full file becomes name.old.log, in place of
/// the one before it. Logging never throws, because it is called from the loops that read the game, and
/// an error there would drop the character's connection.
/// </summary>
public sealed class DebugLog(string name)
{
    private const int MaxWindows = 40;
    private const long MaxSize = 10_000_000;

    private readonly object _gate = new();
    private StreamWriter? _writer;
    private bool _opened;

    public static string Folder => Path.Combine(AppPaths.Root, "troubleshooting");

    /// <summary>The file this window writes to.</summary>
    public string FilePath { get; private set; } = Path.Combine(Folder, $"{name}.log");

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
                else if (_writer?.BaseStream.Length > MaxSize)
                {
                    _writer.Dispose();
                    _writer = null;
                    File.Move(FilePath, Path.ChangeExtension(FilePath, ".old.log"), overwrite: true);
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

    /// <summary>Lets go of the file. The next line opens it again.</summary>
    public void Close()
    {
        lock (_gate)
        {
            try
            {
                _writer?.Dispose();
            }
            catch (IOException)
            {
                // What was left did not fit on the disk.
            }

            _writer = null;
            _opened = false;
        }
    }

    private StreamWriter? Open()
    {
        Directory.CreateDirectory(Folder);
        for (var window = 1; window <= MaxWindows; window++)
        {
            try
            {
                var path = Path.Combine(Folder, window == 1 ? $"{name}.log" : $"{name}-{window}.log");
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

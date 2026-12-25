using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Ironmantle.Services;

/// <summary>Plays .wav files through Windows. Other systems stay quiet.</summary>
public static class Sounds
{
    /// <summary>The same sound does not start again this soon.</summary>
    private static readonly TimeSpan Rest = TimeSpan.FromSeconds(2);

    private static string MuteFile => Path.Combine(AppPaths.Root, "sounds-off.txt");

    public static bool CanPlay => OperatingSystem.IsWindows();

    /// <summary>For every open window. It is a file so that they all notice at once.</summary>
    public static bool Muted
    {
        get => File.Exists(MuteFile);
        set
        {
            if (value)
            {
                Directory.CreateDirectory(AppPaths.Root);
                File.WriteAllText(MuteFile, "Highlight sounds are muted while this file is here.");
            }
            else
            {
                File.Delete(MuteFile);
            }
        }
    }

    /// <summary>The sounds that come with Windows.</summary>
    public static List<string> BuiltIn()
    {
        try
        {
            return Directory.EnumerateFiles(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Media"), "*.wav")
                .OrderBy(Path.GetFileName, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    /// <summary>Why this file cannot be played, or null if it looks fine.</summary>
    public static string? Problem(string path)
    {
        try
        {
            if (!File.Exists(path))
            {
                return "the file is not there";
            }

            Span<byte> start = stackalloc byte[12];
            using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            return file.ReadAtLeast(start, 12, throwOnEndOfStream: false) == 12 && start[..4].SequenceEqual("RIFF"u8) && start[8..].SequenceEqual("WAVE"u8)
                ? null
                : "it is not a .wav file";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return ex.Message;
        }
    }

    /// <summary>
    /// Plays unless sounds are muted, or this sound just played here or in another window: several
    /// characters often see the same line. True if it started.
    /// </summary>
    public static bool PlayOnce(string path)
    {
        if (!OperatingSystem.IsWindows() || Muted)
        {
            return false;
        }

        // The name exists for as long as any window holds it, so only the first to ask makes it.
        var name = "Local\\Ironmantle-sound-" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(path.ToLowerInvariant())));
        var turn = new EventWaitHandle(false, EventResetMode.ManualReset, name, out var first);
        if (!first)
        {
            turn.Dispose();
            return false;
        }

        _ = Task.Delay(Rest).ContinueWith(_ => turn.Dispose(), TaskScheduler.Default);
        return Play(path);
    }

    /// <summary>Plays now, whatever else is set.</summary>
    public static bool Play(string path)
    {
        const uint async = 0x1, noDefault = 0x2, fromFile = 0x20000;
        return OperatingSystem.IsWindows() && PlaySound(path, 0, async | noDefault | fromFile);
    }

    [DllImport("winmm.dll", CharSet = CharSet.Unicode, EntryPoint = "PlaySoundW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool PlaySound(string name, nint module, uint flags);
}

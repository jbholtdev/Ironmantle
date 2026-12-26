using System;
using System.IO;
using Avalonia.Media;
using Ironmantle.Services;
using Ironmantle.ViewModels;

namespace Ironmantle.Controls;

/// <summary>Whether links in game text show and can be clicked. One choice for every character; UI thread only.</summary>
public static class StoryLinks
{
    private static string OffFile => Path.Combine(AppPaths.Root, "links-off.txt");

    public static bool On { get; private set; } = !File.Exists(OffFile);

    /// <summary>Text already on screen changes too.</summary>
    public static event Action? Changed;

    /// <summary>Throws if it cannot be saved, and then nothing changes.</summary>
    public static void Set(bool on)
    {
        if (on)
        {
            File.Delete(OffFile);
        }
        else
        {
            AppPaths.WriteWhole(OffFile, "Links in game text are off while this file is here.");
        }

        Check();
    }

    /// <summary>Another window may have changed it.</summary>
    public static void Check()
    {
        var on = !File.Exists(OffFile);
        if (on != On)
        {
            On = on;
            Changed?.Invoke();
        }
    }

    /// <summary>With links off they look like the text around them. Creatures and highlights keep their colours.</summary>
    internal static IBrush Ink(FeedSegmentViewModel segment, FeedLineViewModel line) =>
        !On && ReferenceEquals(segment.Foreground, FeedColors.Link) ? line.Foreground : segment.Foreground;
}

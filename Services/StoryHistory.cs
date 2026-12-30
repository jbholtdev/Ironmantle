using System;
using System.IO;
using System.Linq;

namespace Ironmantle.Services;

/// <summary>How many lines the Story and the Unified Story keep to scroll back through. One choice for every character; UI thread only.</summary>
public static class StoryHistory
{
    public static readonly int[] Choices = [1500, 5000, 10000, 20000, 50000];

    private static string File => Path.Combine(AppPaths.Root, "story-lines.txt");

    public static int Lines { get; private set; } = Load();

    /// <summary>Throws if it cannot be saved, and then nothing changes.</summary>
    public static void Set(int lines)
    {
        AppPaths.WriteWhole(File, Fit(lines).ToString(System.Globalization.CultureInfo.InvariantCulture));
        Lines = Fit(lines);
    }

    /// <summary>Another window may have changed it.</summary>
    public static void Check() => Lines = Load();

    /// <summary>The nearest one there is to pick, for a file somebody has edited.</summary>
    public static int Fit(int lines) => Choices.MinBy(choice => Math.Abs((long)choice - lines));

    private static int Load()
    {
        try
        {
            return System.IO.File.Exists(File) && int.TryParse(System.IO.File.ReadAllText(File), out var lines) ? Fit(lines) : Choices[0];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return Choices[0];
        }
    }
}

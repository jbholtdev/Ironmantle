using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Ironmantle.Services;

/// <summary>Your C# scripts, which you start by typing #name. They are kept with the .name scripts.</summary>
public static class CSharpScripts
{
    public const string Warning = "A C# script can do anything on this PC that you can, so only run ones you trust.";

    /// <summary>What scripts keep: their database and JSON files.</summary>
    public static string DataFolder => Path.Combine(AppPaths.Root, "script-data");

    private static string OnFile => Path.Combine(AppPaths.Root, "csharp-scripts-on.txt");

    /// <summary>One choice for every character and window. Off until you turn it on.</summary>
    public static bool On => File.Exists(OnFile);

    /// <summary>Throws if it cannot be saved, and then nothing changes.</summary>
    public static void Set(bool on)
    {
        if (on)
        {
            AppPaths.WriteWhole(OnFile, "C# scripts run while this file is here.");
        }
        else
        {
            File.Delete(OnFile);
        }
    }

    public static string PathFor(string name) => Path.ChangeExtension(TypedScripts.PathFor(name), ".cs");

    // Only ship explicitly named scripts. A personal copy always takes precedence.
    internal static string BundledInvDb => Path.Combine(AppContext.BaseDirectory, "Tools", "invdb.cs");

    public static string? Find(string name)
    {
        var path = PathFor(name);
        if (File.Exists(path)) return path;
        return name.Equals("invdb", StringComparison.OrdinalIgnoreCase) && File.Exists(BundledInvDb) ? BundledInvDb : null;
    }

    public static bool Exists(string name) => Find(name) is not null;

    public static bool IsOne(string path) => Path.GetExtension(path).Equals(".cs", StringComparison.OrdinalIgnoreCase);

    public static List<TypedScriptFile> List()
    {
        var folder = Path.GetDirectoryName(PathFor("x"))!;
        IEnumerable<string> paths = Directory.Exists(folder) ? Directory.EnumerateFiles(folder, "*.cs") : [];
        if (Find("invdb") == BundledInvDb) paths = paths.Append(BundledInvDb);
        return paths
            .Select(path => new TypedScriptFile(Path.GetFileNameWithoutExtension(path), path, FirstComment(path)))
            .OrderBy(script => script.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// <summary>What a new script starts with.</summary>
    public static string Starter(string name) => $$"""
        // What #{{name}} does

        Echo($"Hello {Me.Name}, you are in {Room.Title}.");

        foreach (var item in GameObj.Loot)
        {
            Echo($"On the ground: {item.Name}");
        }

        // Other things to try:
        // await Game.Send("look");
        // var line = await Game.WaitFor("some text");
        // await Me.WaitForRoundtime();
        // await Pause(5);

        """;

    private static string FirstComment(string path)
    {
        try
        {
            var first = File.ReadLines(path).FirstOrDefault(line => !string.IsNullOrWhiteSpace(line))?.Trim() ?? string.Empty;
            return first.StartsWith("//", StringComparison.Ordinal) ? first.TrimStart('/', ' ') : string.Empty;
        }
        catch (IOException)
        {
            return string.Empty;
        }
    }
}

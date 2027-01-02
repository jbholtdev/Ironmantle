using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using Ironmantle.Models;

namespace Ironmantle.Services;

/// <summary>Named snapshots shared by the characters on this computer. Only a working copy belongs to the HUD.</summary>
internal sealed class LayoutLibrary(string folder)
{
    private const string Format = "Ironmantle.Layout";
    private const int Version = 1;
    internal const int MaxName = 60;
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        AllowDuplicateProperties = false,
        RespectRequiredConstructorParameters = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
    };

    private sealed record LayoutFile(string Format, int Version, string Name, DockLayout Layout);

    private readonly string _path = Path.Combine(folder, "layouts.json");
    // Older clients reject the entire file if even one layout has unknown fields.
    private readonly string _stackedPath = Path.Combine(folder, "layouts-stacked.json");

    public static LayoutLibrary Shared { get; } = new(AppPaths.Root);

    public Dictionary<string, DockLayout> Read()
    {
        var layouts = ReadFile(_path);
        foreach (var (name, layout) in ReadFile(_stackedPath))
        {
            // An older client may have since saved a layout under the same name.
            layouts.Add(UniqueName(layouts, name), layout);
        }

        return layouts;
    }

    private static Dictionary<string, DockLayout> ReadFile(string path)
    {
        var layouts = new Dictionary<string, DockLayout>(StringComparer.OrdinalIgnoreCase);
        if (!File.Exists(path))
        {
            return layouts;
        }

        // Allow a writer to swap in the next version while we finish reading this one.
        using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
        var saved = JsonSerializer.Deserialize<List<LayoutFile>>(file, Options) ?? throw new InvalidDataException("Empty layout library.");
        foreach (var item in saved)
        {
            Check(item);
            if (!layouts.TryAdd(item.Name, item.Layout))
            {
                throw new InvalidDataException("Duplicate names in the layout library.");
            }
        }

        return layouts;
    }

    private static string UniqueName(Dictionary<string, DockLayout> layouts, string name)
    {
        var unique = name;
        for (var i = 2; layouts.ContainsKey(unique); i++)
        {
            var suffix = $" ({i})";
            unique = name[..Math.Min(name.Length, MaxName - suffix.Length)].TrimEnd() + suffix;
        }
        return unique;
    }

    private static bool Stacked(DockLayout layout) =>
        layout.Zones.SelectMany(zone => zone).Any(group => group.Below || group.StackShare.HasValue)
        || layout.Closed.Values.Any(place => place.Below || place.LeadsColumn || place.StackShare.HasValue);

    public string Save(string name, DockLayout layout)
    {
        name = name.Trim();
        Check(new LayoutFile(Format, Version, name, layout));

        // A second game window may have added a layout since the player opened Panels.
        using var gate = new Mutex(false, "Ironmantle.LayoutLibrary");
        try
        {
            if (!gate.WaitOne(TimeSpan.FromSeconds(2)))
            {
                throw new IOException("The layout library is busy. Try again.");
            }
        }
        catch (AbandonedMutexException)
        {
            // We own it now. The previous writer could only leave a complete file behind.
        }

        try
        {
            var layouts = Read();
            var unique = UniqueName(layouts, name);
            var stacked = Stacked(layout);
            layouts.Add(unique, layout);
            var saved = layouts.Where(pair => Stacked(pair.Value) == stacked)
                .Select(pair => new LayoutFile(Format, Version, pair.Key, pair.Value));
            AppPaths.WriteWhole(stacked ? _stackedPath : _path, JsonSerializer.SerializeToUtf8Bytes(saved, Options));
            return unique;
        }
        finally
        {
            gate.ReleaseMutex();
        }
    }

    public void Export(string path, string name, DockLayout layout)
    {
        if (IsLibrary(path))
        {
            throw new IOException("Choose a file outside the layout library.");
        }

        var item = new LayoutFile(Format, Version, name, layout);
        Check(item);
        AppPaths.WriteWhole(path, JsonSerializer.SerializeToUtf8Bytes(item, Options));
    }

    private bool IsLibrary(string path) =>
        new[] { _path, _stackedPath }.Any(file => string.Equals(Path.GetFullPath(path), Path.GetFullPath(file), StringComparison.OrdinalIgnoreCase));

    public string Import(string path)
    {
        if (IsLibrary(path))
        {
            throw new IOException("Choose an exported layout file outside the layout library.");
        }

        using var file = File.OpenRead(path);
        if (file.Length > 4 * 1024 * 1024)
        {
            throw new InvalidDataException("This layout file is too large.");
        }

        var item = JsonSerializer.Deserialize<LayoutFile>(file, Options) ?? throw new InvalidDataException("Empty layout file.");
        Check(item);
        return Save(item.Name, item.Layout);
    }

    private static void Check(LayoutFile item)
    {
        if (item is not { Format: Format, Version: Version })
        {
            throw new InvalidDataException("This layout format or version is not supported.");
        }

        if (string.IsNullOrWhiteSpace(item.Name) || item.Name.Length > MaxName || item.Name.Any(char.IsControl))
        {
            throw new InvalidDataException($"Choose a layout name of 1 to {MaxName} characters.");
        }

        var layout = item.Layout;
        if (layout is not { Left: not null, Center: not null, Right: not null, Floating: not null, Closed: not null }
            || !Size(layout.LeftWidth) || !Size(layout.RightWidth))
        {
            throw new InvalidDataException("Missing docks or invalid dock widths.");
        }

        var panels = new HashSet<string>(StringComparer.Ordinal);
        foreach (var group in layout.Zones.SelectMany(zone => zone))
        {
            if (group is not { Tabs.Count: > 0 } || !group.Tabs.Contains(group.Active)
                || !GroupSize(group.Height, group.Share, group.StackShare) || (group.Below && group.Beside)
                || group.Tabs.Any(id => string.IsNullOrWhiteSpace(id) || !panels.Add(id)))
            {
                throw new InvalidDataException("Invalid panel group or duplicate tab.");
            }
        }

        foreach (var (id, bounds) in layout.Floating)
        {
            if (string.IsNullOrWhiteSpace(id) || !panels.Add(id) || bounds is null
                || !Size(bounds.Width) || !(Size(bounds.Height) || (bounds.PopUp && bounds.Height == 0))
                || Math.Abs((long)bounds.X) > 100000 || Math.Abs((long)bounds.Y) > 100000)
            {
                throw new InvalidDataException("Invalid or duplicate floating panel.");
            }
        }

        if (!panels.Contains("story") || layout.Floating.GetValueOrDefault("story") is { PopUp: true })
        {
            throw new InvalidDataException("Story needs a dock or a window of its own.");
        }

        // A popped-out panel can have both a window and a remembered dock position.
        foreach (var (id, place) in layout.Closed)
        {
            if (string.IsNullOrWhiteSpace(id) || place is not { Zone: >= 0 and <= 2, At: >= 0, Tab: >= 0, With: not null }
                || place.With.Any(string.IsNullOrWhiteSpace) || !GroupSize(place.Height, place.Share, place.StackShare))
            {
                throw new InvalidDataException("Invalid closed panel position.");
            }
        }

        static bool Size(double value) => value is > 0 and <= 16384;
        static bool GroupSize(double? height, double share, double? stackShare) =>
            (height is null || Size(height.Value)) && share is > 0.01 and < 100 && (stackShare is null || Size(stackShare.Value));
    }
}

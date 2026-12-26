using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace Ironmantle.Services;

/// <summary>Named lists of characters for !im. The first use brings over the groups scriptbus had saved.</summary>
public static class SavedGroups
{
    private static string FilePath => Path.Combine(AppPaths.Root, "groups.json");

    public static SortedDictionary<string, List<string>> Load(string? lichScripts)
    {
        var path = FilePath;
        if (!File.Exists(path) && lichScripts is not null)
        {
            path = Path.Combine(lichScripts, "custom", "scriptbus", "groups.json");
        }

        var groups = File.Exists(path) ? JsonSerializer.Deserialize<Dictionary<string, List<string>>>(File.ReadAllText(path)) ?? [] : [];
        return new SortedDictionary<string, List<string>>(groups, StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>Adds whole groups, each in place of one with the same name.</summary>
    public static void Put(string? lichScripts, IEnumerable<KeyValuePair<string, List<string>>> added)
    {
        var groups = Load(lichScripts);
        foreach (var (name, members) in added)
        {
            groups[name] = members;
        }

        Save(groups);
    }

    private static void Save(SortedDictionary<string, List<string>> groups) =>
        AppPaths.WriteWhole(FilePath, JsonSerializer.Serialize(groups, new JsonSerializerOptions { WriteIndented = true }));

    public static List<string> Change(string? lichScripts, string group, string member, bool join)
    {
        var groups = Load(lichScripts);
        var members = groups.GetValueOrDefault(group) ?? [];
        members.RemoveAll(other => other.Equals(member, StringComparison.OrdinalIgnoreCase));
        if (join)
        {
            members.Add(member);
        }

        members.Sort(StringComparer.OrdinalIgnoreCase);
        if (members.Count > 0)
        {
            groups[group.ToLowerInvariant()] = members;
        }
        else
        {
            groups.Remove(group);
        }

        Save(groups);
        return members;
    }
}

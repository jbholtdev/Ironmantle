using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Ironmantle.Models;

namespace Ironmantle.Services;

/// <summary>Highlights for every character, plus a list for each one. A null character is the shared list.</summary>
public static class HighlightStore
{
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

    internal static string PathFor(string? character) => Path.Combine(
        AppPaths.Root,
        "highlights",
        character is null ? "_all.json" : AppPaths.SafeName(character).ToLowerInvariant() + ".json");

    public static List<HighlightRule> Load(string? character)
    {
        var path = PathFor(character);
        return File.Exists(path)
            ? JsonSerializer.Deserialize<List<HighlightRule>>(File.ReadAllText(path), Options) ?? []
            : [];
    }

    /// <summary>Reads the file again first, so several open windows do not undo each other's changes.</summary>
    public static List<HighlightRule> Change(string? character, Action<List<HighlightRule>> change)
    {
        var rules = Load(character);
        change(rules);
        AppPaths.WriteWhole(PathFor(character), JsonSerializer.Serialize(rules, Options));
        return rules;
    }

    public static void Put(List<HighlightRule> rules, HighlightRule rule)
    {
        var at = rules.FindIndex(rule.Replaces);
        if (at >= 0)
        {
            rules[at] = rule;
        }
        else
        {
            rules.Add(rule);
        }
    }
}

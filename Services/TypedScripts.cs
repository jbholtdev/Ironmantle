using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace Ironmantle.Services;

public sealed record TypedScriptFile(string Name, string Path, string About)
{
    /// <summary>What you type to start it: .name, or #name if it is in C#.</summary>
    public string Display => (CSharpScripts.IsOne(Path) ? "#" : ".") + Name;
}

/// <summary>The old Wrayth and Wizard style scripts you start by typing .name. Nothing to do with Lich.</summary>
public static class TypedScripts
{
    private static string Folder => Path.Combine(AppPaths.Root, "scripts");

    private static string VariablesPath => Path.Combine(Folder, "variables.json");

    public static string PathFor(string name) => Path.Combine(Folder, AppPaths.SafeName(name) + ".txt");

    public static List<TypedScriptFile> List() => !Directory.Exists(Folder)
        ? []
        : Directory.EnumerateFiles(Folder, "*.txt")
            .Select(path => new TypedScriptFile(Path.GetFileNameWithoutExtension(path), path, FirstComment(path)))
            .OrderBy(script => script.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();

    public static string? Find(string name)
    {
        var path = PathFor(name);
        return File.Exists(path) ? path : null;
    }

    /// <summary>What a new script starts with.</summary>
    public static string Starter(string name) => $"""
        # What .{name} does
        # Commands: PUT, ECHO, PAUSE seconds, WAIT, WAITFOR text, MATCH label text, MATCHWAIT, GOTO label, EXIT

        ECHO .{name} started

        """;

    public static bool Exists(string name) => Find(name) is not null;

    public static void Save(string name, string about, string text) =>
        AppPaths.WriteWhole(PathFor(name), about.Length > 0 ? $"# {about}\n{text}\n" : text + "\n");

    public static Dictionary<string, string> LoadVariables()
    {
        try
        {
            if (File.Exists(VariablesPath) && JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(VariablesPath)) is { } loaded)
            {
                return new Dictionary<string, string>(loaded, StringComparer.OrdinalIgnoreCase);
            }
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            // Scripts start without saved variables.
        }

        return new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
    }

    public static void SaveVariables(Dictionary<string, string> variables) =>
        AppPaths.WriteWhole(VariablesPath, JsonSerializer.Serialize(variables, new JsonSerializerOptions { WriteIndented = true }));

    private static string FirstComment(string path)
    {
        try
        {
            var first = File.ReadLines(path).FirstOrDefault(line => !string.IsNullOrWhiteSpace(line))?.Trim() ?? string.Empty;
            return first.StartsWith('#') ? first.TrimStart('#', ' ') : string.Empty;
        }
        catch (IOException)
        {
            return string.Empty;
        }
    }
}

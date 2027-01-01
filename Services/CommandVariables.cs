using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;

namespace Ironmantle.Services;

/// <summary>One shared list and a list of overrides per character. Independent of script variables.</summary>
internal static partial class CommandVariables
{
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true, AllowDuplicateProperties = false };

    internal static string PathFor(string? character) => Path.Combine(AppPaths.Root, "variables",
        character is null ? "shared.json" : $"character-{AppPaths.SafeName(character).ToLowerInvariant()}.json");

    [GeneratedRegex(@"^\$[A-Za-z_][A-Za-z0-9_]*\z")]
    private static partial Regex Name();

    [GeneratedRegex(@"\$\$|(?<!\w)\$[A-Za-z_][A-Za-z0-9_]*(?!\w)")]
    private static partial Regex Token();

    private static void ValidateName(string name)
    {
        if (!Name().IsMatch(name))
        {
            throw new InvalidDataException("Use a name like $container. Start with a letter or underscore after $, then use letters, digits or underscores.");
        }
    }

    private static void ValidateValue(string? value)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Any(char.IsControl) || value.Contains('\u2028') || value.Contains('\u2029'))
        {
            throw new InvalidDataException("Enter a value on one line without control characters.");
        }
    }

    public static Dictionary<string, string> Read(string? character)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        // Other windows can replace the file while this snapshot is open.
        try
        {
            using var stream = new FileStream(PathFor(character), FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            var saved = JsonSerializer.Deserialize<Dictionary<string, string>>(stream, Options)
                ?? throw new InvalidDataException("Empty variables file.");
            foreach (var (name, value) in saved)
            {
                ValidateName(name);
                ValidateValue(value);
                if (!result.TryAdd(name, value))
                {
                    throw new InvalidDataException($"Duplicate variable {name}.");
                }
            }
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            // No variables yet.
        }

        return result;
    }

    /// <summary>Null scope means explicitly shared. A null value removes just this scope's entry.</summary>
    public static bool Change(string? character, string name, string? value)
    {
        ValidateName(name);
        if (value is not null) ValidateValue(value);
        using var gate = new Mutex(false, "Ironmantle.CommandVariables");
        try
        {
            if (!gate.WaitOne(TimeSpan.FromSeconds(2)))
            {
                throw new IOException("Another window is saving variables. Try again.");
            }
        }
        catch (AbandonedMutexException)
        {
            // We own it now. WriteWhole leaves the previous complete file in place until the swap.
        }

        try
        {
            var variables = Read(character);
            if (value is null)
            {
                if (!variables.Remove(name)) return false;
            }
            else
            {
                variables[name] = value;
            }

            AppPaths.WriteWhole(PathFor(character), JsonSerializer.SerializeToUtf8Bytes(variables, Options));
            return true;
        }
        finally
        {
            gate.ReleaseMutex();
        }
    }

    /// <summary>Only after routing and alias expansion. A replacement is plain text, never another template.</summary>
    public static string Expand(string? character, string command)
    {
        if (!command.Contains('$') || command[0] is ';' or '.' or '#') return command;

        Dictionary<string, string>? own = null, shared = null;
        var result = Token().Replace(command, match =>
        {
            if (match.Value == "$$") return "$";
            if (character is not null && (own ??= Read(character)).TryGetValue(match.Value, out var value)) return value;
            return (shared ??= Read(null)).GetValueOrDefault(match.Value, match.Value);
        });

        // Lich would execute a leading semicolon even on the raw transport.
        var line = result.TrimStart();
        if (result != command && (line is [';' or '.' or '#', ..] || line.Equals("!im", StringComparison.OrdinalIgnoreCase)
            || line.StartsWith("!im ", StringComparison.OrdinalIgnoreCase)))
        {
            throw new InvalidDataException("A variable cannot start a script or an !im command.");
        }

        return result;
    }
}

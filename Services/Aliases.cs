using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Ironmantle.Services;

/// <summary>A short command and what is sent in its place, one command per line. \? stands for whatever was typed after it.</summary>
public sealed record Alias(
    [property: JsonPropertyName("trigger")] string Trigger,
    [property: JsonPropertyName("commands")] string Commands);

/// <summary>
/// Aliases for every character, plus a list for each one. A null character is the shared list. They work here and
/// not in Lich, so they can start anything that can be typed: .name scripts and !im too.
/// </summary>
public static class Aliases
{
    private const string Rest = @"\?";

    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

    // Read again only when the file changes, which another Ironmantle window may do.
    private static readonly Dictionary<string, (DateTime Time, List<Alias> List)> Known = [];

    internal static string PathFor(string? character) => Path.Combine(
        AppPaths.Root,
        "aliases",
        character is null ? "_all.json" : AppPaths.SafeName(character).ToLowerInvariant() + ".json");

    public static List<Alias> Load(string? character)
    {
        var path = PathFor(character);
        if (!File.Exists(path))
        {
            return [];
        }

        var time = File.GetLastWriteTimeUtc(path);
        if (!Known.TryGetValue(path, out var known) || known.Time != time)
        {
            var list = JsonSerializer.Deserialize<List<Alias>>(File.ReadAllText(path), Options) ?? [];
            Known[path] = known = (time, list.Where(alias => !string.IsNullOrWhiteSpace(alias?.Trigger) && alias.Commands is not null).ToList());
        }

        return [.. known.List];
    }

    /// <summary>
    /// Tidies up what somebody wrote: single spaces in the trigger, and a line for each command. Null if either is
    /// empty. "!im" cannot be a trigger, or there would be no way to type it again.
    /// </summary>
    public static Alias? Clean(string trigger, string commands)
    {
        trigger = string.Join(' ', trigger.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        var lines = Lines(commands);
        return trigger.Length == 0 || lines.Count == 0 || Same(trigger, "!im") || trigger.StartsWith("!im ", StringComparison.OrdinalIgnoreCase) ? null : new Alias(trigger, string.Join('\n', lines));
    }

    private static List<string> Lines(string commands) => commands.Replace(@"\r", "\n").Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).ToList();

    /// <summary>Adds those whose trigger the list does not have yet, and says how many that was.</summary>
    public static int AddNew(string? character, IEnumerable<Alias> aliases)
    {
        var added = 0;
        Change(character, list =>
        {
            foreach (var alias in aliases.Select(alias => Clean(alias.Trigger, alias.Commands)).OfType<Alias>().Where(alias => !list.Any(old => Same(old.Trigger, alias.Trigger))))
            {
                list.Add(alias);
                added++;
            }
        });
        return added;
    }

    /// <summary>Puts an alias in a list, in place of the one being edited and of any other with its trigger.</summary>
    public static void Save(string? character, Alias alias, Alias? editing) => Change(character, list =>
    {
        list.RemoveAll(old => old == editing || Same(old.Trigger, alias.Trigger));
        list.Add(alias);
    });

    /// <summary>Adds aliases to a list, each in place of one with the same trigger.</summary>
    public static void Put(string? character, IEnumerable<Alias> aliases) => Change(character, list =>
    {
        foreach (var alias in aliases)
        {
            list.RemoveAll(old => Same(old.Trigger, alias.Trigger));
            list.Add(alias);
        }
    });

    public static void Remove(string? character, Alias alias) => Change(character, list => list.Remove(alias));

    private static void Change(string? character, Action<List<Alias>> change)
    {
        var path = PathFor(character);
        Known.Remove(path);
        var list = Load(character);
        change(list);
        AppPaths.WriteWhole(path, JsonSerializer.Serialize(list, Options));
        Known.Remove(path);
    }

    public static bool Same(string a, string b) => a.Equals(b, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// What to send for a command: itself, or what its alias stands for. The longest trigger wins, and the
    /// character's own beats a shared one. The result is not looked up again, so an alias can use its own name.
    /// </summary>
    public static List<string> Expand(string? character, string command)
    {
        command = command.Trim();
        var alias = (character is null ? [] : Load(character)).Concat(Load(null))
            .Where(alias => command.StartsWith(alias.Trigger, StringComparison.OrdinalIgnoreCase) && (command.Length == alias.Trigger.Length || char.IsWhiteSpace(command[alias.Trigger.Length])))
            .MaxBy(alias => alias.Trigger.Length);
        return alias is null ? [command] : Fill(alias, command[alias.Trigger.Length..].Trim());
    }

    /// <summary>;e say("\?") puts the words inside a Ruby string, where a quote mark would end it.</summary>
    private static bool IsRuby(string line) => line.StartsWith(";e", StringComparison.OrdinalIgnoreCase) && line.Contains("\"\\?\"");

    private static List<string> Fill(Alias alias, string rest)
    {
        var lines = Lines(alias.Commands);
        if (alias.Commands.Contains(Rest))
        {
            return lines.Select(line => line.Replace(Rest, IsRuby(line) ? rest.Replace(@"\", @"\\").Replace("\"", "\\\"") : rest).Trim()).Where(line => line.Length > 0).ToList();
        }

        // "l" for look also does "l bag".
        return lines.Count == 1 && rest.Length > 0 ? [$"{lines[0]} {rest}"] : lines;
    }
}

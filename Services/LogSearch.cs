using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;

namespace Ironmantle.Services;

/// <summary>One of the daily files written by StoryLog. Markup is searched as it appears on disk.</summary>
internal sealed record LogFile(string Path, DateTime Day, string Character, string Kind, string Extension)
{
    public string Name => System.IO.Path.GetFileName(Path);
    public string Format => Extension == ".txt" ? Extension : $"{Extension} (raw text)";

    public bool IsToday(string? character) => Day == DateTime.Today && Kind == "Story" && Extension == ".txt"
        && !string.IsNullOrEmpty(character) && Character.Equals(AppPaths.SafeName(character), StringComparison.OrdinalIgnoreCase);
}

internal sealed record LogMatch(LogFile File, long Number, string Line, int Start, int Length)
{
    // Keep an occurrence in view even on a long line of markup.
    public string Before => Start > 24 ? "…" + Line[(Start - 24)..Start] : Line[..Start];
    public string Found => Line.Substring(Start, Math.Min(Length, 120));
    public string After => Length > 120 ? "…" : Line.Length - Start - Length > 80
        ? Line.Substring(Start + Length, 80) + "…" : Line[(Start + Length)..];
}

internal sealed record LogResults(List<LogMatch> Matches, long Total, int FilesRead, List<string> Errors);

/// <summary>File discovery and a single pass over the checked logs. Both run off the UI thread.</summary>
internal static class LogSearch
{
    internal const int MaxMatches = 1_000;
    private const int MaxCharacters = 4_000_000;

    internal static LogFile[] Discover(string root, CancellationToken token)
    {
        if (!Directory.Exists(root)) return [];

        var logs = new List<LogFile>();
        var options = new EnumerationOptions
        {
            RecurseSubdirectories = true, MaxRecursionDepth = 2, AttributesToSkip = FileAttributes.ReparsePoint
        };
        foreach (var path in Directory.EnumerateFiles(root, "*", options))
        {
            token.ThrowIfCancellationRequested();
            var name = Path.GetFileNameWithoutExtension(path);
            var extension = Path.GetExtension(path).ToLowerInvariant();
            if (extension is not (".txt" or ".html" or ".xml") || name.Length < 12 ||
                !DateTime.TryParseExact(name[..10], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day))
                continue;

            // Match the character and month folders too. A custom root can contain unrelated files.
            var parts = Path.GetRelativePath(root, path).Split(Path.DirectorySeparatorChar);
            if (parts.Length != 3 || parts[1] != name[..7]) continue;
            var character = parts[0];
            var prefix = $"{name[..10]} {character}";
            if (!name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) continue;
            var kind = name[prefix.Length..].ToLowerInvariant() switch
            {
                "" => extension == ".xml" ? "Game" : "Story",
                " speech" when extension != ".xml" => "Speech",
                " thoughts" when extension != ".xml" => "Thoughts",
                " unified" when extension == ".txt" => "Unified",
                _ => null
            };
            if (kind is not null) logs.Add(new LogFile(path, day, character, kind, extension));
        }
        return [.. logs.OrderByDescending(log => log.Day).ThenBy(log => log.Name, StringComparer.OrdinalIgnoreCase)];
    }

    internal static LogResults Find(IEnumerable<LogFile> files, string query, bool caseSensitive, CancellationToken token)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(query);
        var comparison = caseSensitive ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
        var matches = new List<LogMatch>();
        var errors = new List<string>();
        long total = 0;
        var read = 0;
        var characters = 0;
        foreach (var file in files)
        {
            token.ThrowIfCancellationRequested();
            try
            {
                using var stream = new FileStream(file.Path, FileMode.Open, FileAccess.Read,
                    FileShare.ReadWrite | FileShare.Delete, 65536, FileOptions.SequentialScan);
                using var reader = new StreamReader(stream);
                long number = 0;
                while (reader.ReadLine() is { } line)
                {
                    token.ThrowIfCancellationRequested();
                    number++;
                    var start = line.IndexOf(query, comparison);
                    if (start < 0) continue;

                    total++;
                    // Count the rest without retaining the entire log or dropping later file errors.
                    if (matches.Count < MaxMatches && characters < MaxCharacters)
                    {
                        matches.Add(new LogMatch(file, number, line, start, query.Length));
                        characters += line.Length;
                    }
                }
                read++;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                errors.Add($"{file.Name} — {ex.Message}");
            }
        }
        return new LogResults(matches, total, read, errors);
    }
}

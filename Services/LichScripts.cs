using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace Ironmantle.Services;

/// <summary>A script in Lich's scripts folder.</summary>
public sealed record LichScriptFile(string Name, string Path, string Version, string About, bool IsCustom, DateTime Changed)
{
    public string ChangedText => Changed.ToString("yyyy-MM-dd");

    /// <summary>Lich updates only the main folder; files under custom belong to whoever put them there.</summary>
    public bool CanUpdate => !IsCustom;

    public bool Matches(string filter) =>
        filter.Length == 0 ||
        Name.Contains(filter, StringComparison.OrdinalIgnoreCase) ||
        About.Contains(filter, StringComparison.OrdinalIgnoreCase);
}

public static partial class LichScripts
{
    private const int HeaderBytes = 6000;

    public static List<LichScriptFile> List(string scriptsFolder)
    {
        var found = Read(scriptsFolder, SearchOption.TopDirectoryOnly, isCustom: false);
        var custom = Path.Combine(scriptsFolder, "custom");
        if (Directory.Exists(custom))
        {
            found = found.Concat(Read(custom, SearchOption.AllDirectories, isCustom: true));
        }

        return found.OrderBy(script => script.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }

    private static IEnumerable<LichScriptFile> Read(string folder, SearchOption depth, bool isCustom) =>
        Directory.EnumerateFiles(folder, "*.lic", depth).Select(path =>
        {
            var header = Header(path);
            return new LichScriptFile(
                Path.GetFileNameWithoutExtension(path),
                path,
                VersionLine().Match(header).Groups[1].Value,
                About(header),
                isCustom,
                File.GetLastWriteTime(path));
        });

    public static string VersionIn(string path) => VersionLine().Match(Header(path)).Groups[1].Value;

    /// <summary>The version a script's own text gives, or nothing.</summary>
    public static string VersionOf(string script) => VersionLine().Match(HeaderOf(script[..Math.Min(script.Length, HeaderBytes)])).Groups[1].Value;

    /// <summary>The opening comment, where Lich scripts describe themselves.</summary>
    private static string Header(string path)
    {
        string text;
        try
        {
            using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var bytes = new byte[HeaderBytes];
            text = Encoding.UTF8.GetString(bytes, 0, file.ReadAtLeast(bytes, bytes.Length, throwOnEndOfStream: false));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return string.Empty;
        }

        return HeaderOf(text);
    }

    private static string HeaderOf(string text)
    {
        text = text.TrimStart('\uFEFF').Replace("\r", string.Empty);
        var start = BlockStart().Match(text);
        if (start.Success)
        {
            var from = start.Index + start.Length;
            var end = text.IndexOf("\n=end", from, StringComparison.Ordinal);
            return end < 0 ? text[from..] : text[from..end];
        }

        return string.Join('\n', text.TrimStart().Split('\n').TakeWhile(line => line.StartsWith('#') || line.Length == 0).Select(line => line.TrimStart('#')));
    }

    private static string About(string header)
    {
        var labelled = DescriptionLine().Match(header).Groups[1].Value.Trim();
        if (labelled.Length > 0)
        {
            return labelled;
        }

        // Otherwise the first line of prose above the author, version and tags.
        foreach (var raw in header.Split('\n'))
        {
            var line = ScriptName().Replace(raw.Trim().Trim('|').Trim(), string.Empty);
            if (ChangelogLine().IsMatch(line))
            {
                break;
            }

            if (line.Length > 3 && line.Count(char.IsLetter) > line.Length / 2 && !FieldLine().IsMatch(line) && !line.StartsWith(';') && !line.StartsWith("***", StringComparison.Ordinal))
            {
                return line;
            }
        }

        return string.Empty;
    }

    /// <summary>
    /// Lich's own update command, as ";lich5-update --help" gives it, or jinx for scripts jinx installed.
    /// </summary>
    public static string UpdateCommand(string scriptsFolder, string name) =>
        IsFromJinx(scriptsFolder, name) ? $";jinx update {name}.lic" : $";lich5-update --script={name}.lic";

    /// <summary>For scripts lich5-update does not carry: the public script repository has most of the rest.</summary>
    public static string RepositoryCommand(string name) => $";repository download {name}.lic";

    public static bool IsFromJinx(string scriptsFolder, string name)
    {
        var record = Path.Combine(scriptsFolder, "..", "data", "_jinx", "scripts.yaml");
        return File.Exists(record) && File.ReadLines(record).Any(line => line.TrimEnd().Trim('"').Equals($"{name}.lic:", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// One line of Ruby for Lich to run: stop the script, wait for its cleanup, start it again with
    /// the arguments it had. Only uses Script.running/hidden/start and a script's own kill and vars.
    /// </summary>
    public static string RestartCommand(string name)
    {
        return $";eq n='{Quoted(name)}'; all=proc{{Script.running+Script.hidden}}; s=all.call.find{{|x| x.name==n}}; " +
               "if s; a=s.vars[0].to_s; s.kill; 100.times{break unless all.call.include?(s); sleep 0.1}; " +
               "a.empty? ? Script.start(n) : Script.start(n, a); else; respond \"--- Lich: #{n} is not running.\"; end";
    }

    /// <summary>
    /// One line of Ruby for Lich to run: stop the script if it is running, hidden or not, otherwise start it. Lich
    /// decides, as its list for front ends leaves out scripts that hide themselves.
    /// </summary>
    public static string ToggleCommand(string name, string arguments) =>
        $";eq n='{Quoted(name)}'; on=(Script.running+Script.hidden).select{{|x| x.name.casecmp?(n)}}; " +
        $"on.empty? ? Script.start(n{(arguments.Length > 0 ? $", '{Quoted(arguments)}'" : string.Empty)}) : on.each{{|x| x.kill}}";

    private static string Quoted(string text) => text.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("'", "\\'", StringComparison.Ordinal);

    /// <summary>
    /// One line of Ruby for Lich to run: start go2 to a room, first ending any trip under way (go2 may
    /// have started a second copy of itself) and letting it put things back.
    /// </summary>
    public static string TravelCommand(long room) =>
        ";eq old=proc{(Script.running+Script.hidden).select{|x| x.name=='go2'}}; old.call.each{|x| x.kill}; " +
        $"100.times{{break if old.call.empty?; sleep 0.1}}; Script.start('go2', '{room}')";

    /// <summary>Where a new script goes: Lich's custom folder, which its updates leave alone, if there is one.</summary>
    public static string PathForNew(string scriptsFolder, string name)
    {
        var custom = Path.Combine(scriptsFolder, "custom");
        return Path.Combine(Directory.Exists(custom) ? custom : scriptsFolder, name + ".lic");
    }

    /// <summary>What a new script starts with.</summary>
    public static string Starter(string name) => $"""
        =begin
        {name}.lic
        description: What this script does
        version: 0.1.0

        changelog:
          0.1.0 - first version
        =end

        echo "{name} started"

        """;

    /// <summary>Copies a script aside before something overwrites it.</summary>
    public static string BackUp(string path)
    {
        var folder = Path.Combine(AppPaths.Root, "script-backups");
        Directory.CreateDirectory(folder);
        var copy = Path.Combine(folder, $"{Path.GetFileNameWithoutExtension(path)}-{DateTime.Now:yyyyMMdd-HHmmss-fff}{Path.GetExtension(path)}");
        File.Copy(path, copy);
        return copy;
    }

    [GeneratedRegex(@"^=begin[^\n]*\n", RegexOptions.Multiline)]
    private static partial Regex BlockStart();

    [GeneratedRegex(@"^\W*version\s*[:=]?\s*v?(\d[\w.\-]*)", RegexOptions.IgnoreCase | RegexOptions.Multiline)]
    private static partial Regex VersionLine();

    [GeneratedRegex(@"^\W*(?:description|notes|summary)\s*:[ \t]*(\S[^\n]*)", RegexOptions.IgnoreCase | RegexOptions.Multiline)]
    private static partial Regex DescriptionLine();

    [GeneratedRegex(@"^\W*[\w ]{2,20}:(\s|$)|^\W*version\b|^by\b", RegexOptions.IgnoreCase)]
    private static partial Regex FieldLine();

    /// <summary>Many headers open with the file's own name.</summary>
    [GeneratedRegex(@"^[\w\-]+\.lic\s*[:\-]?\s*")]
    private static partial Regex ScriptName();

    [GeneratedRegex(@"^\W*(change\s*log|changes|history|version history|updates)\b", RegexOptions.IgnoreCase)]
    private static partial Regex ChangelogLine();
}

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Ironmantle.Models;

namespace Ironmantle.Services;

public sealed record WraythMacro(string SetId, string SetName, string Key, string Action);

public sealed record WraythScript(string Name, string Comment, string Text);

/// <summary>
/// Reads a settings file exported from Wrayth. The format is not documented; the highlight flags are
/// read as line = colour the whole line, case = ignore case, word = may also match inside a word.
/// </summary>
public sealed partial class WraythSettings
{
    public string ActiveMacroSet { get; private init; } = "0";

    public IReadOnlyList<HighlightRule> Strings { get; private init; } = [];

    public IReadOnlyList<HighlightRule> Names { get; private init; } = [];

    public IReadOnlyList<WraythMacro> Macros { get; private init; } = [];

    public IReadOnlyList<WraythScript> Scripts { get; private init; } = [];

    public IReadOnlyDictionary<string, string> Variables { get; private init; } = new Dictionary<string, string>();

    public static WraythSettings Load(string path, string? lichRoot)
    {
        var root = XDocument.Parse(ReadText(path), LoadOptions.PreserveWhitespace).Root ?? throw new InvalidDataException("the file is empty");
        if (root.Element("macros") is null && root.Element("strings") is null && root.Element("scripts") is null)
        {
            throw new InvalidDataException("this does not look like a Wrayth settings file");
        }

        var palette = root.Element("palette")?.Elements("i")
            .GroupBy(item => (string?)item.Attribute("id") ?? string.Empty)
            .ToDictionary(group => group.Key, group => (string?)group.First().Attribute("color")) ?? new Dictionary<string, string?>();

        string? Color(XElement item, string name)
        {
            var value = ((string?)item.Attribute(name))?.Trim() ?? string.Empty;
            if (value.StartsWith('@'))
            {
                value = palette.GetValueOrDefault(value[1..]) ?? string.Empty;
            }

            // "skin" means whatever the client's own colours are.
            return HexColor().IsMatch(value) ? value.ToUpperInvariant() : null;
        }

        List<HighlightRule> Rules(string section, bool names) =>
            (root.Element(section)?.Elements("h") ?? [])
            .Select(item => new HighlightRule
            {
                Text = (string?)item.Attribute("text") ?? string.Empty,
                Color = Color(item, "color"),
                Background = Color(item, "bgcolor"),
                WholeLine = On(item, "line"),
                IgnoreCase = On(item, "case"),
                WholeWord = !On(item, "word"),
                Sound = FindSound((string?)item.Attribute("sound"), lichRoot),
                IsName = names
            })
            .Where(rule => !string.IsNullOrWhiteSpace(rule.Text))
            .ToList();

        var macros = root.Element("macros");
        return new WraythSettings
        {
            ActiveMacroSet = (string?)macros?.Attribute("set") ?? "0",
            Strings = Rules("strings", names: false),
            Names = Rules("names", names: true),
            Macros = (macros?.Elements("keys") ?? [])
                .SelectMany(set => set.Elements("k").Select(key => new WraythMacro(
                    (string?)set.Attribute("id") ?? string.Empty,
                    (string?)set.Attribute("name") ?? string.Empty,
                    ((string?)key.Attribute("key"))?.Trim() ?? string.Empty,
                    (string?)key.Attribute("action") ?? string.Empty)))
                .Where(macro => macro.Key.Length > 0)
                .ToList(),
            Scripts = (root.Element("scripts")?.Elements("s") ?? [])
                .Select(script => new WraythScript(
                    ((string?)script.Attribute("name"))?.Trim() ?? string.Empty,
                    ((string?)script.Attribute("comment"))?.Trim() ?? string.Empty,
                    string.Join("\n", LineEnd().Split(script.Value)).Trim('\n')))
                .Where(script => script.Name.Length > 0)
                .ToList(),
            Variables = (root.Element("vars")?.Elements("v") ?? [])
                .Where(item => !string.IsNullOrEmpty((string?)item.Attribute("name")))
                .GroupBy(item => (string)item.Attribute("name")!, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(group => group.Key, group => (string?)group.Last().Attribute("value") ?? string.Empty, StringComparer.OrdinalIgnoreCase)
        };
    }

    /// <summary>Wrayth writes Windows-1252 without saying so; newer exports may be UTF-8.</summary>
    private static string ReadText(string path)
    {
        var bytes = File.ReadAllBytes(path);
        try
        {
            return new UTF8Encoding(false, throwOnInvalidBytes: true).GetString(bytes).TrimStart('\uFEFF');
        }
        catch (DecoderFallbackException)
        {
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
            return Encoding.GetEncoding(1252).GetString(bytes);
        }
    }

    private static bool On(XElement item, string name) => string.Equals((string?)item.Attribute(name), "y", StringComparison.OrdinalIgnoreCase);

    /// <summary>Sounds are saved with full paths that go stale; look for the same file in the Lich folder too.</summary>
    private static string? FindSound(string? path, string? lichRoot)
    {
        if (string.IsNullOrWhiteSpace(path) || File.Exists(path) || lichRoot is null)
        {
            return string.IsNullOrWhiteSpace(path) ? null : path;
        }

        var moved = Path.Combine(lichRoot, Path.GetFileName(path));
        return File.Exists(moved) ? moved : path;
    }

    [GeneratedRegex("^#[0-9A-Fa-f]{6}$")]
    private static partial Regex HexColor();

    // The export writes script lines with \r\r\n, which XML reads back as two line ends.
    [GeneratedRegex(@"\r\r\n|\n\n|\r\n|\r|\n")]
    private static partial Regex LineEnd();
}

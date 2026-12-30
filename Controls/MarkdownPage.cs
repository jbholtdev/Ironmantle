using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Input;
using Avalonia.Media;

namespace Ironmantle.Controls;

/// <summary>
/// Shows Markdown the way GitHub does, as far as the guides and release notes use it: headings, lists, tables, code,
/// pictures on a line of their own, bold and links. Anything else is shown as it is written.
/// </summary>
public sealed partial class MarkdownPage : StackPanel
{
    private readonly double _size;
    private readonly Action<string>? _follow;
    private readonly Dictionary<string, Control> _headings = [];

    /// <param name="notes">Release notes: small headings, and a new line stays one.</param>
    /// <param name="follow">Called with the address of a link that was clicked. Without it, links are plain text.</param>
    public MarkdownPage(string text, double size = 13, bool notes = false, Action<string>? follow = null, Func<string, IImage?>? picture = null)
    {
        (_size, _follow) = (size, follow);
        Spacing = notes ? 6 : 10;
        foreach (var block in Read(text, notes))
        {
            Children.Add(block switch
            {
                Heading title => Title(title, notes),
                Item item => Bullet(item),
                Code code => new Border
                {
                    Background = HudTheme.Solid("#0B0E13"),
                    BorderBrush = HudTheme.BrassDark,
                    BorderThickness = new Thickness(1),
                    Padding = new Thickness(10, 7),
                    Child = new SelectableTextBlock { Text = code.Text, FontFamily = HudTheme.Mono, FontSize = size - 1, Foreground = HudTheme.Ink, TextWrapping = TextWrapping.Wrap }
                },
                Table table => Rows(table),
                Picture shown => Image(shown, picture),
                Paragraph words => Text(words.Text),
                _ => throw new InvalidOperationException()
            });
        }
    }

    /// <summary>How far down a heading is, or null if there is none by that name.</summary>
    public double? PlaceOf(string anchor) => _headings.GetValueOrDefault(anchor)?.Bounds.Top;

    public bool HasHeading(string anchor) => _headings.ContainsKey(anchor);

    // ---- reading --------------------------------------------------------------------------

    public abstract record Block
    {
        /// <summary>Everything to read in it, for searching.</summary>
        public abstract IEnumerable<string> Words { get; }
    }

    public sealed record Heading(int Level, string Text) : Block
    {
        public override IEnumerable<string> Words => [Text];
    }

    public sealed record Paragraph(string Text) : Block
    {
        public override IEnumerable<string> Words => [Text];
    }

    /// <summary>A line of a list. Mark is a bullet or a number.</summary>
    public sealed record Item(int Depth, string Mark, string Text) : Block
    {
        public override IEnumerable<string> Words => [Text];
    }

    public sealed record Code(string Language, string Text) : Block
    {
        public override IEnumerable<string> Words => [Text];
    }

    public sealed record Table(IReadOnlyList<string[]> Lines) : Block
    {
        public override IEnumerable<string> Words => Lines.SelectMany(line => line);
    }

    public sealed record Picture(string About, string Source) : Block
    {
        public override IEnumerable<string> Words => [];
    }

    public static IReadOnlyList<Block> Read(string text, bool keepLines = false)
    {
        var blocks = new List<Block>();
        List<string>? code = null;
        var language = string.Empty;
        var fresh = true;
        foreach (var raw in text.ReplaceLineEndings("\n").Split('\n'))
        {
            var line = raw.TrimEnd();
            if (line.TrimStart().StartsWith("```", StringComparison.Ordinal))
            {
                if (code is null)
                {
                    (code, language) = ([], line.Trim()[3..]);
                }
                else
                {
                    blocks.Add(new Code(language, string.Join('\n', code)));
                    code = null;
                }

                fresh = true;
                continue;
            }

            if (code is not null)
            {
                code.Add(line);
                continue;
            }

            if (line.Length == 0)
            {
                fresh = true;
                continue;
            }

            if (HeadingLine().Match(line) is { Success: true } heading)
            {
                blocks.Add(new Heading(heading.Groups[1].Length, heading.Groups[2].Value));
                fresh = true;
                continue;
            }

            if (PictureLine().Match(line) is { Success: true } picture)
            {
                blocks.Add(new Picture(picture.Groups[1].Value, picture.Groups[2].Value));
                fresh = true;
                continue;
            }

            if (ItemLine().Match(line) is { Success: true } item)
            {
                blocks.Add(new Item(item.Groups[1].Length / 2, item.Groups[2].Value is "-" or "*" ? "•" : item.Groups[2].Value, item.Groups[3].Value));
            }
            else if (line[0] == '|')
            {
                if (!TableRule().IsMatch(line))
                {
                    var cells = Cells(line);
                    if (!fresh && blocks[^1] is Table table)
                    {
                        blocks[^1] = new Table([.. table.Lines, cells]);
                    }
                    else
                    {
                        blocks.Add(new Table([cells]));
                    }
                }
            }
            else if (!fresh && !keepLines && blocks[^1] is Paragraph above)
            {
                blocks[^1] = new Paragraph($"{above.Text} {line.Trim()}");
            }
            else if (!fresh && !keepLines && blocks[^1] is Item last)
            {
                blocks[^1] = last with { Text = $"{last.Text} {line.Trim()}" };
            }
            else
            {
                blocks.Add(new Paragraph(line.Trim()));
            }

            fresh = false;
        }

        if (code is { Count: > 0 })
        {
            blocks.Add(new Code(language, string.Join('\n', code)));
        }

        return blocks;
    }

    /// <summary>The name GitHub gives a heading in links.</summary>
    public static string Anchor(string heading) =>
        new([.. Plain(heading).ToLowerInvariant().Where(letter => char.IsLetterOrDigit(letter) || letter is ' ' or '-' or '_').Select(letter => letter == ' ' ? '-' : letter)]);

    /// <summary>The words without the marks.</summary>
    public static string Plain(string text)
    {
        var plain = new StringBuilder();
        foreach (var part in Parts(text))
        {
            plain.Append(part.Text);
        }

        return plain.ToString();
    }

    /// <summary>The addresses of the links in a piece of text.</summary>
    public static IEnumerable<string> Links(string text) => Parts(text).Select(part => part.Link).OfType<string>();

    /// <summary>\| is how a table has a | in a cell.</summary>
    private static string[] Cells(string line) => [.. CellEdge().Split(line.Trim().Trim('|')).Select(cell => cell.Trim().Replace(@"\|", "|"))];

    private readonly record struct Part(string Text, bool Bold, bool IsCode, string? Link);

    private static List<Part> Parts(string text)
    {
        var parts = new List<Part>();
        var at = 0;
        foreach (Match mark in Mark().Matches(text))
        {
            if (mark.Index > at)
            {
                parts.Add(new Part(text[at..mark.Index], false, false, null));
            }

            if (mark.Groups["bold"] is { Success: true } bold)
            {
                parts.AddRange(Parts(bold.Value).Select(part => part with { Bold = true }));
            }
            else if (mark.Groups["code"] is { Success: true } code)
            {
                parts.Add(new Part(code.Value, false, true, null));
            }
            else if (mark.Groups["slant"] is { Success: true } slant)
            {
                parts.Add(new Part(slant.Value, false, false, null));
            }
            else
            {
                parts.AddRange(Parts(mark.Groups["link"].Value).Select(part => part with { Link = mark.Groups["to"].Value }));
            }

            at = mark.Index + mark.Length;
        }

        if (at < text.Length)
        {
            parts.Add(new Part(text[at..], false, false, null));
        }

        return parts;
    }

    // ---- showing --------------------------------------------------------------------------

    private LinkText Text(string words)
    {
        var block = new LinkText(_follow) { TextWrapping = TextWrapping.Wrap, FontSize = _size, Foreground = HudTheme.Ink };
        foreach (var part in Parts(words))
        {
            block.Add(part.Text, part.Bold, part.IsCode, part.Link);
        }

        return block;
    }

    private LinkText Title(Heading title, bool notes)
    {
        var block = Text(title.Text);
        block.Foreground = HudTheme.Gold;
        if (notes)
        {
            block.FontSize = 15;
            block.FontWeight = FontWeight.SemiBold;
        }
        else
        {
            block.FontFamily = HudTheme.Caps;
            block.FontWeight = FontWeight.ExtraBold;
            block.FontSize = _size + (title.Level switch { 1 => 16, 2 => 9, _ => 5 });
            block.Margin = new Thickness(0, title.Level switch { 1 => 0, 2 => 12, _ => 6 }, 0, 0);
        }

        // As on GitHub, a second one by the same name can not be linked to without a number, which no guide does.
        _headings.TryAdd(Anchor(title.Text), block);
        return block;
    }

    private Grid Bullet(Item item)
    {
        var text = Text(item.Text);
        Grid.SetColumn(text, 1);
        return new Grid
        {
            ColumnDefinitions = [new ColumnDefinition(item.Mark == "•" ? 14 : 22, GridUnitType.Pixel), new ColumnDefinition(1, GridUnitType.Star)],
            Margin = new Thickness(item.Depth * 14, 0, 0, 0),
            Children = { new TextBlock { Text = item.Mark, FontSize = _size, Foreground = HudTheme.Brass }, text }
        };
    }

    private Border Rows(Table table)
    {
        var grid = new Grid();
        var count = table.Lines.Max(line => line.Length);
        for (var column = 0; column < count; column++)
        {
            grid.ColumnDefinitions.Add(new ColumnDefinition(column == count - 1 ? new GridLength(1, GridUnitType.Star) : GridLength.Auto));
        }

        for (var row = 0; row < table.Lines.Count; row++)
        {
            grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            for (var column = 0; column < count; column++)
            {
                var text = Text(column < table.Lines[row].Length ? table.Lines[row][column] : string.Empty);
                if (row == 0)
                {
                    text.FontWeight = FontWeight.SemiBold;
                    text.Foreground = HudTheme.Gold;
                }

                // Only the last column takes what is left, so a long one before it has to wrap by itself.
                text.MaxWidth = column < count - 1 ? 290 : double.PositiveInfinity;
                var cell = new Border
                {
                    Child = text,
                    Padding = new Thickness(9, 5),
                    BorderBrush = HudTheme.Solid("#262C34"),
                    BorderThickness = new Thickness(0, row == 0 ? 0 : 1, 0, 0),
                    Background = row == 0 ? HudTheme.Header : null
                };
                Grid.SetRow(cell, row);
                Grid.SetColumn(cell, column);
                grid.Children.Add(cell);
            }
        }

        return new Border { Child = grid, BorderBrush = HudTheme.BrassDark, BorderThickness = new Thickness(1) };
    }

    private Control Image(Picture shown, Func<string, IImage?>? picture)
    {
        if (picture?.Invoke(shown.Source) is not { } image)
        {
            return Text(shown.About);
        }

        var view = new Image { Source = image, Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly, HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Left };
        Avalonia.Automation.AutomationProperties.SetName(view, shown.About);
        return view;
    }

    [GeneratedRegex(@"^(#{1,6})\s+(.+)$")]
    private static partial Regex HeadingLine();

    [GeneratedRegex(@"^!\[([^\]]*)\]\(([^)\s]+)\)$")]
    private static partial Regex PictureLine();

    [GeneratedRegex(@"^(\s*)([-*]|\d+\.)\s+(.+)$")]
    private static partial Regex ItemLine();

    [GeneratedRegex(@"^\|[\s:|-]+$")]
    private static partial Regex TableRule();

    [GeneratedRegex(@"(?<!\\)\|")]
    private static partial Regex CellEdge();

    [GeneratedRegex(@"\*\*(?<bold>.+?)\*\*|`(?<code>[^`]+)`|\[(?<link>[^\]]+)\]\((?<to>[^)\s]+)\)|(?<![\w*])\*(?<slant>[^*\s][^*]*)\*(?![\w*])")]
    private static partial Regex Mark();
}

/// <summary>Text to select and copy, with parts that can be clicked.</summary>
public sealed class LinkText(Action<string>? follow) : SelectableTextBlock
{
    private readonly List<(int From, int To, string Address)> _links = [];
    private int _length;

    protected override Type StyleKeyOverride => typeof(SelectableTextBlock);

    public void Add(string text, bool bold, bool code, string? link)
    {
        var run = new Run(text);
        if (bold)
        {
            run.FontWeight = FontWeight.Bold;
        }

        if (code)
        {
            run.FontFamily = HudTheme.Mono;
        }

        if (link is not null && follow is not null)
        {
            run.Foreground = HudTheme.Solid("#7DB4FF");
            _links.Add((_length, _length + text.Length, link));
        }

        Inlines!.Add(run);
        _length += text.Length;
    }

    internal IEnumerable<string> Addresses => _links.Select(link => link.Address);

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        Cursor = LinkAt(e.GetPosition(this)) is null ? null : HudTheme.Hand;
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        // Dragging over a link selects it.
        if (e.InitialPressMouseButton == MouseButton.Left && SelectionStart == SelectionEnd && LinkAt(e.GetPosition(this)) is { } address)
        {
            follow!(address);
        }
    }

    private string? LinkAt(Point point)
    {
        if (_links.Count == 0 || TextLayout.HitTestPoint(point) is not { IsInside: true } hit)
        {
            return null;
        }

        var at = hit.CharacterHit.FirstCharacterIndex;
        return _links.Find(link => at >= link.From && at < link.To).Address;
    }
}

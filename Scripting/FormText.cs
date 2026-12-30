using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Ironmantle.Scripting;

/// <summary>One line of a form: a control, or something that holds controls.</summary>
internal sealed class FormPart(string kind)
{
    private static int _made;

    private readonly string _own = "~" + Interlocked.Increment(ref _made);

    public string Kind { get; set; } = kind;

    /// <summary>What the script calls it. Empty for one that it never needs.</summary>
    public string Name { get; set; } = string.Empty;

    public string Id => Name.Length > 0 ? Name : _own;

    public string? Text { get; set; }

    /// <summary>What it starts with: a field's text, a drop-down's pick, a bar's number or the open tab.</summary>
    public string? Value { get; set; }

    public bool On { get; set; }

    /// <summary>How much of a row it takes, next to the others, or how many columns of a group.</summary>
    public int Width { get; set; } = 1;

    /// <summary>How many columns a group has.</summary>
    public int Across { get; set; } = 1;

    public string? Color { get; set; }

    public string? Hint { get; set; }

    public string? Note { get; set; }

    public double Max { get; set; } = 100;

    /// <summary>How many lines of a list or table show at once. 0 is all of them.</summary>
    public int Rows { get; set; }

    /// <summary>A drop-down's choices, or a table's columns.</summary>
    public List<string> Items { get; set; } = [];

    public bool Disabled { get; set; }

    public bool Hidden { get; set; }

    /// <summary>For the form builder: nothing is dragged in or out by accident.</summary>
    public bool Locked { get; set; }

    public List<FormPart> Parts { get; } = [];

    public bool Holds => Kind is "group" or "row" or "tabs" or "tab";

    public IEnumerable<FormPart> All() => Parts.SelectMany(part => part.All().Prepend(part));
}

/// <summary>A form as written in a script.</summary>
internal sealed class FormDesign
{
    public string Name { get; set; } = string.Empty;

    public string Title { get; set; } = string.Empty;

    /// <summary>Opens over the game instead of in the dock.</summary>
    public bool PopUp { get; set; }

    /// <summary>How wide it pops up. 0 is as wide as any other panel.</summary>
    public int Width { get; set; }

    public List<FormPart> Parts { get; } = [];

    /// <summary>Where its comment is in the script, from its first character to after its last.</summary>
    public int Start { get; set; }

    public int End { get; set; }

    public IEnumerable<FormPart> All() => Parts.SelectMany(part => part.All().Prepend(part));

    /// <summary>What the window needs to show it, holders before what they hold.</summary>
    public List<WireControl> Controls()
    {
        var controls = new List<WireControl>();
        Add(Parts, null);
        return controls;

        void Add(List<FormPart> parts, string? within)
        {
            foreach (var part in parts)
            {
                controls.Add(FormText.Control(part, within));
                Add(part.Parts, part.Id);
            }
        }
    }
}

/// <summary>
/// Reads and writes the forms in a script. Each is a comment, so the script's own language never sees it: one line for
/// each control, with what a group, row or tab holds further to the right.
/// </summary>
internal static partial class FormText
{
    private const int MostControls = 200;

    /// <summary>The kinds, and what may be said about each besides hint, width, disabled and hidden.</summary>
    public static readonly IReadOnlyDictionary<string, string[]> Kinds = new Dictionary<string, string[]>
    {
        ["label"] = ["color"],
        ["field"] = ["value"],
        ["button"] = ["color"],
        ["toggle"] = ["on"],
        ["choice"] = ["choices", "value"],
        ["bar"] = ["value", "max", "note", "color"],
        ["list"] = ["rows"],
        ["table"] = ["columns", "rows"],
        ["group"] = ["columns", "color", "locked"],
        ["row"] = [],
        ["tabs"] = ["value"],
        ["tab"] = []
    };

    private static readonly string[] Common = ["hint", "width", "disabled", "hidden"];

    [GeneratedRegex(@"^[ \t]*(?<mark>/\*)[ \t]*form[ \t]+(?<head>[^\r\n]*""[^\r\n]*)", RegexOptions.Multiline)]
    private static partial Regex CSharpStart();

    [GeneratedRegex(@"^(?<mark>=begin)[ \t]+form[ \t]+(?<head>[^\r\n]*""[^\r\n]*)", RegexOptions.Multiline)]
    private static partial Regex RubyStart();

    [GeneratedRegex(@"^=end\b", RegexOptions.Multiline)]
    private static partial Regex RubyEnd();

    [GeneratedRegex(@"\G[ \t]*(?:(?<key>[A-Za-z]+)=)?(?:""(?<text>(?:[^""\\]|\\.)*)""|(?<word>[^\s""=]+))(?=\s|$)")]
    private static partial Regex Token();

    [GeneratedRegex(@"^[A-Za-z][\w-]*$")]
    public static partial Regex NameShape();

    public static (List<FormDesign> Forms, List<CodeProblem> Problems) Read(string script, bool ruby)
    {
        var forms = new List<FormDesign>();
        var problems = new List<CodeProblem>();
        var from = 0;
        while ((ruby ? RubyStart() : CSharpStart()).Match(script, from) is { Success: true } start)
        {
            var mark = start.Groups["mark"];
            var head = start.Groups["head"];
            int close, end;
            if (ruby)
            {
                var stop = RubyEnd().Match(script, head.Index);
                (close, end) = stop.Success ? (stop.Index, stop.Index + stop.Length) : (script.Length, script.Length);
            }
            else
            {
                close = script.IndexOf("*/", head.Index, StringComparison.Ordinal);
                (close, end) = close < 0 ? (script.Length, script.Length) : (close, close + 2);
            }

            var form = new Reader(script, problems).Read(head.Index, close);
            (form.Start, form.End) = (mark.Index, end);
            if (forms.Exists(other => Same(other.Name, form.Name)))
            {
                problems.Add(Problem(script, head.Index, Math.Min(head.Index + head.Length, close), $"There are two forms called {form.Name}."));
            }

            forms.Add(form);
            from = end;
        }

        return (forms, problems);
    }

    /// <summary>The script with this form in place of the one it was read from, or at the end if it is new.</summary>
    public static string Put(string script, FormDesign form, bool ruby)
    {
        var line = script.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        var text = Write(form, ruby).Replace("\n", line, StringComparison.Ordinal);
        if (form.End > form.Start)
        {
            return string.Concat(script.AsSpan(0, form.Start), text, script.AsSpan(form.End));
        }

        return script.TrimEnd() is { Length: > 0 } before ? before + line + line + text + line : text + line;
    }

    public static string Write(FormDesign form, bool ruby)
    {
        var text = new StringBuilder(ruby ? "=begin form " : "/* form ").Append(form.Name).Append(' ').Append(Quote(form.Title));
        if (form.PopUp)
        {
            text.Append(" popup");
        }

        if (form.Width > 0)
        {
            text.Append(CultureInfo.InvariantCulture, $" width={form.Width}");
        }

        text.Append('\n');
        Lines(form.Parts, 1);
        return text.Append(ruby ? "=end" : "*/").ToString();

        void Lines(List<FormPart> parts, int depth)
        {
            foreach (var part in parts)
            {
                text.Append(' ', depth * 2).Append(Line(part)).Append('\n');
                Lines(part.Parts, depth + 1);
            }
        }
    }

    private static string Line(FormPart part)
    {
        var line = new StringBuilder(part.Kind);
        if (part.Name.Length > 0)
        {
            line.Append(' ').Append(part.Name);
        }

        if (!string.IsNullOrEmpty(part.Text))
        {
            line.Append(' ').Append(Quote(part.Text));
        }

        void Say(string key, string? value)
        {
            if (!string.IsNullOrEmpty(value))
            {
                line.Append(' ').Append(key).Append('=').Append(Quote(value));
            }
        }

        void Count(string key, double value, double usual)
        {
            if (value != usual)
            {
                line.Append(CultureInfo.InvariantCulture, $" {key}={value}");
            }
        }

        void Flag(string key, bool on)
        {
            if (on)
            {
                line.Append(' ').Append(key);
            }
        }

        if (part.Items.Count > 0)
        {
            line.Append(part.Kind == "table" ? " columns=\"" : " choices=\"").AppendJoin(" | ", part.Items.Select(item => Escape(item).Replace("|", "\\|", StringComparison.Ordinal))).Append('"');
        }

        Say("value", part.Value);
        Count("max", part.Max, 100);
        Say("note", part.Note);
        Count("columns", part.Across, 1);
        Count("rows", part.Rows, 0);
        Count("width", part.Width, 1);
        Say("color", part.Color);
        Say("hint", part.Hint);
        Flag("on", part.On);
        Flag("disabled", part.Disabled);
        Flag("hidden", part.Hidden);
        Flag("locked", part.Locked);
        return line.ToString();
    }

    private static string Quote(string text) => $"\"{Escape(text)}\"";

    // "*/" would end the comment.
    private static string Escape(string text) => text.ReplaceLineEndings("\n")
        .Replace("\\", @"\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal)
        .Replace("\n", "\\n", StringComparison.Ordinal).Replace("*/", "*\\/", StringComparison.Ordinal);

    /// <summary>Takes the backslashes out, and cuts the text at each | that has none before it if there is a list to put the pieces in.</summary>
    private static string Plain(string text, List<string>? pieces = null)
    {
        var plain = new StringBuilder();
        for (var i = 0; i < text.Length; i++)
        {
            if (text[i] == '\\' && i + 1 < text.Length)
            {
                plain.Append(text[++i] == 'n' ? '\n' : text[i]);
            }
            else if (text[i] == '|' && pieces is not null)
            {
                Cut();
            }
            else
            {
                plain.Append(text[i]);
            }
        }

        if (pieces is not null)
        {
            Cut();
        }

        return plain.ToString();

        void Cut()
        {
            if (plain.ToString().Trim() is { Length: > 0 } piece)
            {
                pieces.Add(piece);
            }

            plain.Clear();
        }
    }

    private static bool Same(string a, string b) => a.Equals(b, StringComparison.OrdinalIgnoreCase);

    private static CodeProblem Problem(string script, int start, int end, string message) =>
        new(script.AsSpan(0, start).Count('\n') + 1, start, Math.Max(start + 1, end), message);

    public static WireControl Control(FormPart part, string? within) => new()
    {
        Id = part.Id,
        Type = part.Kind == "list" ? "table" : part.Kind,
        In = within,
        Text = part.Kind is "label" or "button" ? null : part.Text,
        Value = part.Kind switch
        {
            "label" or "button" => WireControl.Json(part.Text ?? part.Name),
            "field" or "choice" => WireControl.Json(part.Value ?? string.Empty),
            "toggle" => WireControl.Json(part.On),
            "bar" => WireControl.Json(Number(part.Value) ?? 0),
            "tabs" => WireControl.Json(Tab(part, part.Value)?.Id ?? string.Empty),
            "list" or "table" => "[]",
            _ => null
        },
        Max = part.Max,
        Note = part.Note,
        Color = part.Color,
        Hint = part.Hint,
        Width = part.Width,
        Across = part.Across,
        Rows = part.Rows,
        Choices = part.Kind == "choice" ? part.Items : null,
        Columns = part.Kind == "table" && part.Items.Count > 0 ? part.Items : null,
        Disabled = part.Disabled,
        Hidden = part.Hidden
    };

    /// <summary>One of its tabs, by name or by what is written on it.</summary>
    public static FormPart? Tab(FormPart tabs, string? called) =>
        called is null ? null : tabs.Parts.Find(tab => Same(tab.Name, called)) ?? tabs.Parts.Find(tab => Same(tab.Text ?? string.Empty, called));

    private static double? Number(string? text) =>
        double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) && double.IsFinite(number) ? number : null;

    private sealed class Reader(string script, List<CodeProblem> problems)
    {
        private readonly HashSet<string> _names = new(StringComparer.OrdinalIgnoreCase);
        private int _controls;

        private void Wrong(int start, int end, string message) => problems.Add(Problem(script, start, end, message));

        public FormDesign Read(int from, int to)
        {
            var form = new FormDesign();
            var open = new Stack<(int Depth, FormPart? Part)>();
            var (first, at) = (true, from);
            while (at < to)
            {
                var end = script.IndexOf('\n', at, to - at);
                var next = end < 0 ? to : end + 1;
                end = end < 0 ? to : end;
                var line = script[at..end].TrimEnd();
                if (first)
                {
                    Head(form, line, at);
                    first = false;
                }
                else if (line.Trim().Length > 0)
                {
                    var words = line.TrimStart();
                    var start = at + line.Length - words.Length;
                    var depth = line[..^words.Length].Sum(space => space == '\t' ? 4 : 1);
                    while (open.TryPeek(out var last) && last.Depth >= depth)
                    {
                        open.Pop();
                    }

                    var holder = open.TryPeek(out var above) ? above.Part : null;
                    var part = Part(words, start, holder, open.Count == 0);
                    if (part is not null)
                    {
                        (holder?.Parts ?? form.Parts).Add(part);
                    }

                    open.Push((depth, part ?? holder));
                }

                at = next;
            }

            return form;
        }

        private void Head(FormDesign form, string line, int start)
        {
            foreach (var (key, text, raw, at) in Tokens(line, start))
            {
                switch (key)
                {
                    case null when raw is null && form.Name.Length == 0:
                        form.Name = text;
                        if (!NameShape().IsMatch(text))
                        {
                            Wrong(at, at + text.Length, "A form's name starts with a letter and has only letters, digits, - and _.");
                        }

                        break;
                    case null when raw is not null && form.Title.Length == 0:
                        form.Title = Plain(raw);
                        break;
                    case null when text == "popup":
                        form.PopUp = true;
                        break;
                    case "width" when Whole(text, 200, 1400) is { } width:
                        form.Width = width;
                        break;
                    case "width":
                        Wrong(at, start + line.Length, "The width of a form is a number from 200 to 1400.");
                        break;
                    default:
                        Wrong(at, start + line.Length, "After form come its name, its title in quotes, and if you like popup and width=500.");
                        return;
                }
            }

            if (form.Name.Length == 0)
            {
                Wrong(start, start + line.Length, "A form needs a name before its title.");
            }
        }

        private FormPart? Part(string line, int start, FormPart? holder, bool outermost)
        {
            var kind = line.Split([' ', '\t'], 2)[0];
            if (!Kinds.TryGetValue(kind, out var known))
            {
                Wrong(start, start + kind.Length, $"There is no control called {kind}. There are {string.Join(", ", Kinds.Keys)}.");
                return null;
            }

            var part = new FormPart(kind);
            if (++_controls == MostControls + 1)
            {
                Wrong(start, start + line.Length, $"A form can have {MostControls} controls at most.");
            }

            if (holder is { Holds: false })
            {
                Wrong(start, start + kind.Length, $"A {holder.Kind} cannot hold anything. Start this line as far to the left as the one it belongs with.");
            }
            else if (kind == "tab" != (holder?.Kind == "tabs") && (kind == "tab" || !outermost))
            {
                Wrong(start, start + kind.Length, kind == "tab" ? "A tab goes inside tabs." : "Tabs hold only tabs. Put this inside one of them.");
            }
            else if (kind == "row" && holder?.Kind == "row")
            {
                Wrong(start, start + kind.Length, "A row cannot be right inside a row. Put a group between them.");
            }

            var rest = line[kind.Length..];
            foreach (var (key, text, raw, at) in Tokens(rest, start + kind.Length))
            {
                var end = Math.Min(at + (key?.Length + 1 ?? 0) + (raw?.Length + 2 ?? text.Length), start + line.Length);
                if (key is null && raw is not null)
                {
                    if (part.Text is not null)
                    {
                        Wrong(at, end, "This has its text already.");
                    }

                    part.Text = Plain(raw);
                }
                else if (key is null && (Common.Contains(text) || known.Contains(text)) && text is "on" or "disabled" or "hidden" or "locked")
                {
                    part.On |= text == "on";
                    part.Disabled |= text == "disabled";
                    part.Hidden |= text == "hidden";
                    part.Locked |= text == "locked";
                }
                else if (key is null)
                {
                    if (part.Name.Length > 0 || !NameShape().IsMatch(text))
                    {
                        Wrong(at, end, part.Name.Length > 0 ? $"I don't know what {text} means here. Text goes in quotes." : "A name starts with a letter and has only letters, digits, - and _.");
                    }
                    else if (!_names.Add(text))
                    {
                        Wrong(at, end, $"There is already a control called {text} in this form.");
                    }
                    else
                    {
                        part.Name = text;
                    }
                }
                else if (!Common.Contains(key) && !known.Contains(key))
                {
                    Wrong(at, end, $"A {kind} has no {key}.");
                }
                else if (Set(part, key, text, raw) is { } wrong)
                {
                    Wrong(at, end, wrong);
                }
            }

            if (part.Name.Length == 0 && kind is "field" or "button" or "toggle" or "choice")
            {
                Wrong(start, start + line.Length, $"Give this {kind} a name, so the script can use it: {kind} name \"Text\"");
            }

            return part;
        }

        /// <summary>What is wrong with it, or null.</summary>
        private static string? Set(FormPart part, string key, string text, string? raw)
        {
            var value = raw is null ? text : Plain(raw);
            switch (key)
            {
                case "value" when part.Kind == "bar" && Number(value) is null:
                    return "The value of a bar is a number.";
                case "value":
                    part.Value = value;
                    return null;
                case "color":
                    part.Color = value;
                    return null;
                case "hint":
                    part.Hint = value;
                    return null;
                case "note":
                    part.Note = value;
                    return null;
                case "max" when Number(value) is > 0 and var max:
                    part.Max = max;
                    return null;
                case "width" when Whole(value, 1, 20) is { } width:
                    part.Width = width;
                    return null;
                case "rows" when Whole(value, 1, 100) is { } rows:
                    part.Rows = rows;
                    return null;
                case "columns" when part.Kind == "group" && Whole(value, 1, 12) is { } across:
                    part.Across = across;
                    return null;
                case "columns" when part.Kind == "table" && raw is not null:
                case "choices" when raw is not null:
                    Plain(raw, part.Items);
                    return null;
                default:
                    return key switch
                    {
                        "max" => "The max of a bar is a number above 0.",
                        "width" => "The width is a number from 1 to 20: how much room this takes next to the others in its row.",
                        "rows" => "Rows is a number from 1 to 100: how many lines show at once.",
                        "columns" when part.Kind == "group" => "The columns of a group are a number from 1 to 12.",
                        "columns" => "Write the columns like this: columns=\"Name | Health\"",
                        "choices" => "Write the choices like this: choices=\"Heal | Cure\"",
                        _ => $"Write {key} on its own, without =."
                    };
            }
        }

        private static int? Whole(string text, int least, int most) =>
            int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var number) && number >= least && number <= most ? number : null;

        /// <summary>The words of a line. Raw is the inside of quotes, backslashes and all, and null for a bare word.</summary>
        private IEnumerable<(string? Key, string Text, string? Raw, int At)> Tokens(string line, int start)
        {
            var at = 0;
            while (line.AsSpan(at).Trim().Length > 0)
            {
                var token = Token().Match(line, at);
                if (!token.Success)
                {
                    var from = at + line[at..].Length - line[at..].TrimStart().Length;
                    Wrong(start + from, start + line.Length, line.Count(letter => letter == '"') % 2 == 1 ? "A quote is missing." : "I can't read this. Text goes in quotes, with a space on each side.");
                    yield break;
                }

                var key = token.Groups["key"] is { Success: true } named ? named.Value.ToLowerInvariant() : null;
                var where = start + token.Index + token.Length - token.Value.TrimStart().Length;
                at = token.Index + token.Length;
                yield return token.Groups["text"] is { Success: true } quoted
                    ? (key, quoted.Value, quoted.Value, where)
                    : (key, token.Groups["word"].Value, null, where);
            }
        }
    }
}

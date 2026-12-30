using System.Text.RegularExpressions;

namespace Ironmantle.Scripting;

/// <summary>What the form builder does to a form and its script.</summary>
internal static partial class FormEdit
{
    [GeneratedRegex(@"\A(?:[ \t]*(?://[^\n]*|using\s+[\w.=\s]+;[^\n]*|/\*(?![ \t]*form\b).*?\*/[ \t]*)?\r?\n)*", RegexOptions.Singleline)]
    private static partial Regex CSharpTop();

    [GeneratedRegex(@"\A(?:=begin(?![ \t]+form\b).*?^=end[^\n]*\n|[ \t]*(?:#[^\n]*)?\r?\n)*", RegexOptions.Singleline | RegexOptions.Multiline)]
    private static partial Regex RubyTop();

    public static FormPart? HolderOf(FormDesign form, FormPart part) => form.All().FirstOrDefault(holder => holder.Parts.Contains(part));

    public static List<FormPart> Inside(FormDesign form, FormPart? holder) => holder?.Parts ?? form.Parts;

    /// <summary>The nearest locked group around a part, or the holder itself if it is one.</summary>
    private static FormPart? LockAround(FormDesign form, FormPart? holder)
    {
        while (holder is { Locked: false })
        {
            holder = HolderOf(form, holder);
        }

        return holder;
    }

    /// <summary>Whether a part, new or from elsewhere in the form, may go into this holder. Null is the form itself.</summary>
    public static bool Fits(FormDesign form, FormPart part, FormPart? holder)
    {
        if (holder is { Holds: false } || holder == part || part.All().Contains(holder) ||
            part.Kind == "tab" != (holder?.Kind == "tabs") || (part.Kind == "row" && holder?.Kind == "row"))
        {
            return false;
        }

        return LockAround(form, holder) == (form.All().Contains(part) ? LockAround(form, HolderOf(form, part)) : null);
    }

    /// <summary>Puts a part before the one that is at this place now. False if it does not go there.</summary>
    public static bool Move(FormDesign form, FormPart part, FormPart? holder, int index)
    {
        if (!Fits(form, part, holder))
        {
            return false;
        }

        var to = Inside(form, holder);
        var before = to.ElementAtOrDefault(index);
        if (before == part)
        {
            return true;
        }

        var from = HolderOf(form, part);
        Inside(form, from).Remove(part);
        to.Insert(before is null ? to.Count : to.IndexOf(before), part);
        Tidy(form, from);
        return true;
    }

    /// <summary>Puts a part to the left or right of another, in a row that is made for the two.</summary>
    public static bool Beside(FormDesign form, FormPart part, FormPart other, bool after)
    {
        var holder = HolderOf(form, other);
        if (part == other || part.Kind is "row" or "tab" || other.Kind is "row" or "tab" || holder?.Kind == "row" || !Fits(form, part, holder))
        {
            return false;
        }

        var from = HolderOf(form, part);
        Inside(form, from).Remove(part);
        var row = new FormPart("row");
        var to = Inside(form, holder);
        to[to.IndexOf(other)] = row;
        row.Parts.AddRange(after ? [other, part] : [part, other]);
        Tidy(form, from);
        return true;
    }

    public static void Remove(FormDesign form, FormPart part)
    {
        var from = HolderOf(form, part);
        Inside(form, from).Remove(part);
        Tidy(form, from);
    }

    /// <summary>A row that is left with one part is no row any more. One with a name may be used by the script, and stays.</summary>
    private static void Tidy(FormDesign form, FormPart? row)
    {
        if (row is not { Kind: "row", Name.Length: 0, Parts.Count: < 2 })
        {
            return;
        }

        var around = Inside(form, HolderOf(form, row));
        var at = around.IndexOf(row);
        around.RemoveAt(at);
        row.Parts.ForEach(left => left.Width = 1);
        around.InsertRange(at, row.Parts);
    }

    /// <summary>A new part as it comes from the list of controls.</summary>
    public static FormPart Make(FormDesign form, string kind)
    {
        var part = new FormPart(kind);
        if (kind is not ("label" or "row" or "tab" or "group" or "tabs"))
        {
            part.Name = FreeName(form, kind);
        }

        part.Text = kind switch
        {
            "label" => "Text",
            "button" => "Button",
            "field" => "Field",
            "toggle" => "Tick box",
            "choice" => "Pick",
            "bar" => "Bar",
            "group" => "Group",
            _ => null
        };
        switch (kind)
        {
            case "choice":
                part.Items.AddRange(["One", "Two"]);
                break;
            case "bar":
                part.Value = "50";
                break;
            case "table":
                part.Items.AddRange(["Name", "Health"]);
                break;
            case "list":
                part.Rows = 5;
                break;
            case "tabs":
                part.Parts.AddRange([NewTab(part), NewTab(part, 2)]);
                break;
        }

        return part;
    }

    public static FormPart NewTab(FormPart tabs, int number = 0) => new("tab") { Text = $"Tab {(number > 0 ? number : tabs.Parts.Count + 1)}" };

    private static string FreeName(FormDesign form, string kind) =>
        Enumerable.Range(1, 1000).Select(number => kind + number).First(name => !IsTaken(form, name, null));

    public static bool IsTaken(FormDesign form, string name, FormPart? except) =>
        form.All().Any(part => part != except && part.Name.Equals(name, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// The script with this form in it. A new one goes to the top, below the script's first comments, with a line that
    /// opens it.
    /// </summary>
    public static string Put(string script, FormDesign form, bool ruby)
    {
        if (form.End > form.Start)
        {
            return FormText.Put(script, form, ruby);
        }

        // Its place is worked out with plain line ends, and they are put back after.
        var crlf = script.Contains("\r\n", StringComparison.Ordinal);
        var text = script.ReplaceLineEndings("\n");
        var at = (ruby ? RubyTop() : CSharpTop()).Match(text).Length;
        var opens = ruby
            ? $"Script.loadlib('ironmantle')\n{FreeVariable(text, form, ruby)} = Ironmantle.form('{form.Name}')\n"
            : $"var {FreeVariable(text, form, ruby)} = Form.Open(\"{form.Name}\");\n";
        var above = text[..at] is { Length: > 0 } top && !top.EndsWith("\n\n", StringComparison.Ordinal) ? "\n" : string.Empty;
        var rest = text[at..];
        var made = text[..at] + above + FormText.Write(form, ruby) + "\n\n" + opens + (rest.Length > 0 ? "\n" : string.Empty) + rest;
        if (ruby)
        {
            // Without this a Lich script ends, and takes its form along.
            made = made.TrimEnd('\n') + $"\n{Variable(made, form, ruby)}.wait\n";
        }

        return crlf ? made.ReplaceLineEndings("\r\n") : made;
    }

    private static string FreeVariable(string script, FormDesign form, bool ruby)
    {
        // Ruby would take a name that starts with a capital for a constant.
        var own = char.ToLowerInvariant(form.Name[0]) + form.Name[1..].Replace('-', '_') + "Form";
        return Regex.IsMatch(script, @"\bform\s*=[^=]") ? ruby ? own.Replace("Form", "_form", StringComparison.Ordinal) : own : "form";
    }

    /// <summary>What the script calls the form it opened, or null if it does not keep it.</summary>
    private static string? Variable(string script, FormDesign form, bool ruby) => Opening(script, form, ruby) is { Success: true } line ? line.Groups["name"].Value : null;

    private static Match Opening(string script, FormDesign form, bool ruby) => Regex.Match(
        script,
        ruby ? $@"^(?<space>[ \t]*)(?<name>\w+)\s*=\s*Ironmantle\.form\(?\s*[:'""]{Regex.Escape(form.Name)}\b[^\r\n]*"
            : $@"^(?<space>[ \t]*)(?:var|Form)\s+(?<name>\w+)\s*=\s*Form\.Open\(\s*""{Regex.Escape(form.Name)}""[^\r\n]*",
        RegexOptions.Multiline | RegexOptions.IgnoreCase);

    public static bool HasHandler(FormPart part) => part.Name.Length > 0 && part.Kind is "button" or "list" or "table" or "field" or "toggle" or "choice" or "tabs";

    /// <summary>
    /// Where the script says what happens when this is used. If it does not yet, an empty place for it is added. Null if
    /// the script does not open the form in a way that shows where.
    /// </summary>
    public static (string Script, int At)? Handler(string script, FormDesign form, FormPart part, bool ruby)
    {
        var what = part.Kind is "button" or "list" or "table" ? "Clicked" : "Changed";
        if (!HasHandler(part) || Opening(script, form, ruby) is not { Success: true } open)
        {
            return null;
        }

        var name = open.Groups["name"].Value;
        var there = Regex.Match(
            script,
            ruby ? $@"\b{name}\.on\(?\s*[:'""]{Regex.Escape(part.Name)}\b[^\r\n]*" : $@"\b{name}\[""{Regex.Escape(part.Name)}""\]\.{what}\s*\+=[^\r\n]*",
            RegexOptions.IgnoreCase);
        if (there.Success)
        {
            return (script, there.Index + there.Length);
        }

        var line = script.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        var space = open.Groups["space"].Value;
        var (before, after) = ruby
            ? ($"{line}{space}{name}.on(:{Symbol(part.Name)}) do{line}{space}  ", $"{line}{space}end")
            : ($"{line}{space}{name}[\"{part.Name}\"].{what} += async () =>{line}{space}{{{line}{space}    ", $"{line}{space}}};");
        var at = open.Index + open.Length;
        return (script.Insert(at, before + after), at + before.Length);
    }

    private static string Symbol(string name) => name.Contains('-', StringComparison.Ordinal) ? $"'{name}'" : name;
}

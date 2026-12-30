using System.Text.RegularExpressions;

namespace Ironmantle.Scripting;

/// <summary>
/// The right-click menus of the game's links and of the Room, Battlefield and Group panels. What you add starts a
/// script, which finds what was right-clicked in Clicked: Menus.Players.Add("Heal", "heal"). It stays there for this
/// character, also when no script runs, until it is removed.
/// </summary>
public static class Menus
{
    /// <summary>The menu of other characters.</summary>
    public static Menu Players { get; } = new(Menu.OfPlayers);

    /// <summary>The menu of creatures.</summary>
    public static Menu Creatures { get; } = new(Menu.OfCreatures);

    /// <summary>The menu of items and everything else that is not a character or a creature.</summary>
    public static Menu Items { get; } = new(Menu.OfItems);

    /// <summary>All of these menus at once.</summary>
    public static Menu All { get; } = new(Menu.OfAll);
}

/// <summary>One of the right-click menus.</summary>
public sealed partial class Menu
{
    internal const string OfPlayers = "players";
    internal const string OfCreatures = "creatures";
    internal const string OfItems = "items";
    internal const string OfAll = "all";
    internal const int LongestText = 40;

    private readonly string _name;

    internal Menu(string name) => _name = name;

    /// <summary>
    /// Adds an item that starts one of your C# scripts: Menus.Players.Add("Heal", "heal"). Adding the same text
    /// again changes which script it starts, so it does no harm to do this every time.
    /// </summary>
    public void Add(string text, string script)
    {
        script = (script ?? string.Empty).Trim().TrimStart('#');
        if (!ScriptName().IsMatch(script))
        {
            throw new ArgumentException($"\"{script}\" is not the name of a script. Give only its name, such as \"heal\".");
        }

        ScriptRun.Here.TellMenu(new FromHost { Act = "add", Name = _name, Text = Tidy(text), Script = script });
    }

    /// <summary>Takes an item out again. Nothing happens if it is not there.</summary>
    public void Remove(string text) => ScriptRun.Here.TellMenu(new FromHost { Act = "remove", Name = _name, Text = Tidy(text) });

    /// <summary>One line that is not too long, or an error.</summary>
    private static string Tidy(string? text)
    {
        var tidy = (text ?? string.Empty).ReplaceLineEndings(" ").Trim();
        return tidy.Length is > 0 and <= LongestText ? tidy : throw new ArgumentException($"What a menu item says must be 1 to {LongestText} characters long.");
    }

    [GeneratedRegex(@"^[A-Za-z0-9][\w\-]*$")]
    private static partial Regex ScriptName();
}

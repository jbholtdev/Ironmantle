using System;
using System.Collections.Generic;
using System.Linq;
using Ironmantle.Models;
using Ironmantle.Scripting;
using Ironmantle.Services;

namespace Ironmantle.ViewModels;

/// <summary>What you and your C# scripts add to the right-click menus. Each item starts a script on what was clicked.</summary>
public sealed partial class MainWindowViewModel
{
    /// <summary>A menu longer than this is no use, and a script in a loop must stop somewhere.</summary>
    internal const int MostMenuItems = 20;

    /// <summary>What a link leads to. Scenery can have a number below zero as well, but only a character's noun is a name.</summary>
    internal WireClicked WhatIs(string id, string noun, string name)
    {
        if (id.StartsWith('-') && noun.Length > 0 && char.IsUpper(noun[0]))
        {
            return new WireClicked(Menu.OfPlayers, id, noun, noun);
        }

        var creature = Game.Creatures.Concat(Game.Hazards).FirstOrDefault(foe => foe.Id == id);
        return creature is not null ? new WireClicked(Menu.OfCreatures, id, noun, creature.Name)
            : new WireClicked(Game.CreatureStates.ContainsKey(id) ? Menu.OfCreatures : Menu.OfItems, id, noun, name.Trim());
    }

    /// <summary>Somebody in the Group panel, who may be in another room.</summary>
    internal WireClicked WhoIs(string name) =>
        new(Menu.OfPlayers, PeopleHere().Find(person => person.Name.Equals(name, StringComparison.OrdinalIgnoreCase))?.Id ?? string.Empty, name, name);

    internal List<ScriptMenuItem> MenuItemsFor(WireClicked clicked) =>
        CSharpScripts.On ? Hud.MenuItems.Where(item => item.Menu == clicked.Menu || item.Menu == Menu.OfAll).ToList() : [];

    internal void RunMenuItem(ScriptMenuItem item, WireClicked clicked) => StartCSharpScript(item.Script, clicked.Name, clicked);

    /// <summary>Adds an item, or changes the script of the one that says the same. Null if it worked, or why not.</summary>
    internal string? AddMenuItem(ScriptMenuItem item)
    {
        var at = Hud.MenuItems.FindIndex(other => IsSame(other, item.Menu, item.Text));
        if (at < 0 && Hud.MenuItems.Count(other => other.Menu == item.Menu) >= MostMenuItems)
        {
            return $"there are already {MostMenuItems} items in that menu";
        }

        if (at >= 0 && Hud.MenuItems[at] == item)
        {
            return null;
        }

        if (at >= 0)
        {
            Hud.MenuItems[at] = item;
        }
        else
        {
            Hud.MenuItems.Add(item);
        }

        QueueHudSave();
        return null;
    }

    internal void RemoveMenuItem(string menu, string text)
    {
        if (Hud.MenuItems.RemoveAll(item => IsSame(item, menu, text)) > 0)
        {
            QueueHudSave();
        }
    }

    private static bool IsSame(ScriptMenuItem item, string menu, string text) => item.Menu == menu && item.Text.Equals(text, StringComparison.OrdinalIgnoreCase);

    private void OnMenu(CSharpScript script, FromHost message)
    {
        if (message.Act == "remove")
        {
            RemoveMenuItem(message.Name, message.Text);
            return;
        }

        var item = new ScriptMenuItem(message.Name, message.Text, message.Script);
        var known = Hud.MenuItems.Contains(item);
        if (AddMenuItem(item) is { } why)
        {
            AppendLines(FeedLines, WarningBrush, $"[#{script.Name} could not add \"{item.Text}\" to a right-click menu: {why}.]");
        }
        else if (!known)
        {
            AppendLines(StatusLines, ScriptAccentBrush, $"[#{script.Name} added \"{item.Text}\" to a right-click menu. It starts #{item.Script}.]");
        }
    }
}

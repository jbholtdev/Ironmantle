using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Primitives.PopupPositioning;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Ironmantle.Controls;
using Ironmantle.Scripting;
using Ironmantle.Services;
using Ironmantle.ViewModels;

namespace Ironmantle.Views;

public sealed partial class HudView
{
    private StoryPage? _selection;

    public void Follow(FeedLinkSegmentViewModel link) => _vm.FollowLink(link);

    // A floating text panel has its own coordinate system and owns its own menus.
    private Control MenuHost(PointerEventArgs click) =>
        click.Source is Visual source && TopLevel.GetTopLevel(source) is Window window && window != TopLevel.GetTopLevel(this) ? window : this;

    public void ShowMenu(FeedLinkSegmentViewModel link, PointerEventArgs click)
    {
        var host = MenuHost(click);
        var at = click.GetPosition(host);
        if (link.Url is { Length: > 0 } address)
        {
            OpenMenu(at, [Item("Open in browser", () => _vm.FollowLink(link)), Item("Copy address", () => Copy(address))], host);
        }
        else if (link.Command is { Length: > 0 } command)
        {
            // Exits and suggested commands do one thing, and what they carry as an id is your own character.
            OpenMenu(at, [Item(command, () => _vm.FollowLink(link))], host);
        }
        else if (link.ObjectId is { Length: > 0 } id)
        {
            ShowMenu(id, string.IsNullOrEmpty(link.Noun) ? link.Text : link.Noun, link.Text, click);
        }
    }

    /// <summary>Only one panel at a time has text selected.</summary>
    public void Selecting(StoryPage page)
    {
        if (_selection != page)
        {
            _selection?.ClearSelection();
            _selection = page;
        }
    }

    public void ShowCopyMenu(string text, PointerEventArgs click)
    {
        var host = MenuHost(click);
        OpenMenu(click.GetPosition(host), [Item("Copy", () => Copy(text))], host);
    }

    /// <summary>Copies the selected game text. False if there is none.</summary>
    public bool CopySelection()
    {
        if (_selection?.SelectedText is not { Length: > 0 } text)
        {
            return false;
        }

        Copy(text);
        return true;
    }

    private void Copy(string text) => _ = TopLevel.GetTopLevel(this)?.Clipboard?.SetTextAsync(text);

    private void ShowMenu(string objectId, string noun, string name, PointerEventArgs click)
    {
        var host = MenuHost(click);
        var at = click.GetPosition(host);
        var clicked = _vm.WhatIs(objectId, noun, name);
        _vm.AskForMenu(objectId, noun, items =>
        {
            var own = ScriptItems(clicked);
            OpenMenu(at, [Note(name), .. own, new Separator(), .. items.Count > 0 ? Arrange(items) : [Note("The game offers nothing for this.")]], host);
        });
    }

    /// <summary>What you added for this kind of thing, with a line above it.</summary>
    private List<Control> ScriptItems(WireClicked clicked)
    {
        var own = new List<Control>();
        foreach (var added in _vm.MenuItemsFor(clicked))
        {
            var item = Item(added.Text, () => _vm.RunMenuItem(added, clicked));
            ToolTip.SetTip(item, $"Starts #{added.Script}");
            own.Add(item);
        }

        if (own.Count > 0)
        {
            own.Insert(0, new Separator());
        }

        return own;
    }

    private void OpenMenu(Point at, IEnumerable<Control> items, Control? host = null)
    {
        host ??= this;
        if (host is Window { IsVisible: false }) return;

        var flyout = new MenuFlyout
        {
            Placement = PlacementMode.AnchorAndGravity,
            PlacementAnchor = PopupAnchor.TopLeft,
            PlacementGravity = PopupGravity.BottomRight,
            HorizontalOffset = at.X,
            VerticalOffset = at.Y
        };
        foreach (var item in items)
        {
            flyout.Items.Add(item);
        }

        FlyoutBase.SetAttachedFlyout(host, flyout);
        flyout.ShowAt(host);
    }

    /// <summary>The game's groups in order with a line between them, each followed by its submenus.</summary>
    private List<Control> Arrange(IReadOnlyList<LinkMenuItem> items)
    {
        var menu = new List<Control>();
        foreach (var group in items.GroupBy(item => item.Group).OrderBy(group => group.Key))
        {
            if (menu.Count > 0)
            {
                menu.Add(new Separator());
            }

            menu.AddRange(Level(group.ToList(), 0));
        }

        return menu;
    }

    private IEnumerable<Control> Level(List<LinkMenuItem> items, int depth)
    {
        foreach (var item in items.Where(item => item.Path.Count == depth))
        {
            yield return Item(item.Text, () => _vm.RunMenuItem(item));
        }

        foreach (var sub in items.Where(item => item.Path.Count > depth).GroupBy(item => item.Path[depth], StringComparer.OrdinalIgnoreCase).OrderBy(sub => sub.Key, StringComparer.OrdinalIgnoreCase))
        {
            var parent = new MenuItem { Header = Plain(sub.Key) };
            foreach (var child in Level(sub.ToList(), depth + 1))
            {
                parent.Items.Add(child);
            }

            yield return parent;
        }
    }

    private static MenuItem Item(string text, Action action)
    {
        var item = new MenuItem { Header = Plain(text) };
        item.Click += (_, _) => action();
        return item;
    }

    /// <summary>An option that is on or off.</summary>
    private static MenuItem Tick(string text, bool on, Action<bool> set, string? tip = null)
    {
        var item = Item(text, () => set(!on));
        item.ToggleType = MenuItemToggleType.CheckBox;
        item.IsChecked = on;
        ToolTip.SetTip(item, tip);
        return item;
    }

    private static MenuItem Note(string text) => new() { Header = Plain(text), IsEnabled = false };

    /// <summary>A lone underscore would vanish and become a shortcut key.</summary>
    private static string Plain(string text) => text.Replace("_", "__", StringComparison.Ordinal);
}

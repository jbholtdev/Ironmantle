using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Ironmantle.Controls;
using Ironmantle.Models;
using Ironmantle.Services;
using Ironmantle.ViewModels;
using Menu = Ironmantle.Scripting.Menu;

namespace Ironmantle.Views;

/// <summary>What this character has in the right-click menus, to add to and take from.</summary>
internal static class MenuItemsFlyout
{
    private static readonly (string Menu, string Shown)[] Menus = [(Menu.OfPlayers, "Players"), (Menu.OfCreatures, "Creatures"), (Menu.OfItems, "Items"), (Menu.OfAll, "All of them")];

    public static Flyout For(MainWindowViewModel vm)
    {
        var flyout = new Flyout { Placement = PlacementMode.BottomEdgeAlignedRight, Content = Build(vm) };
        flyout.FlyoutPresenterClasses.Add("iron");
        return flyout;
    }

    internal static Control Build(MainWindowViewModel vm)
    {
        // The settings of the character it was opened for, should another log in meanwhile.
        var mine = vm.Hud;
        var body = new StackPanel { Width = 410, Spacing = 6, Margin = new Thickness(4) };
        body.Children.Add(new TextBlock { Text = vm.HudCharacter is { Length: > 0 } who ? $"Right-click menus of {who}" : "Right-click menus", Classes = { "caps-title" } });
        TextBlock Note(string text) => new() { Text = text, Foreground = HudTheme.Muted, FontSize = 13, TextWrapping = TextWrapping.Wrap };
        if (vm.HudCharacter is not { Length: > 0 })
        {
            body.Children.Add(Note("Log a character in first. Each has its own."));
            return body;
        }

        body.Children.Add(Note("Each item starts one of your C# scripts on what you right-clicked. Scripts can add items too."));
        var rows = new StackPanel { Spacing = 2 };
        body.Children.Add(new ScrollViewer { MaxHeight = 260, Content = rows });

        var menu = new ComboBox { ItemsSource = Menus.Select(some => some.Shown).ToList(), SelectedIndex = 0, HorizontalAlignment = HorizontalAlignment.Stretch };
        var text = new TextBox { Watermark = "What it says", MaxLength = Menu.LongestText };
        var script = new ComboBox { ItemsSource = CSharpScripts.List().Select(some => some.Name).ToList(), PlaceholderText = "Script", HorizontalAlignment = HorizontalAlignment.Stretch };
        var wrong = Note(string.Empty);
        wrong.IsVisible = false;
        var add = HudTheme.FlatButton("Add", Add, "iron-primary");
        add.HorizontalAlignment = HorizontalAlignment.Stretch;
        var line = new Grid { ColumnDefinitions = new ColumnDefinitions("106,*,104,82"), ColumnSpacing = 6, Margin = new Thickness(0, 4, 0, 0) };
        foreach (var (part, column) in new Control[] { menu, text, script, add }.Select((part, column) => (part, column)))
        {
            part.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(part, column);
            line.Children.Add(part);
        }

        body.Children.Add(line);
        body.Children.Add(wrong);
        Fill();
        return body;

        void Add()
        {
            var problem = mine != vm.Hud ? "Another character has logged in here. Open this again."
                : string.IsNullOrWhiteSpace(text.Text) ? "Type what the item should say."
                : script.SelectedItem is not string ? "Pick the script it starts."
                : vm.AddMenuItem(new ScriptMenuItem(Menus[menu.SelectedIndex].Menu, text.Text.Trim(), (string)script.SelectedItem)) is { } why ? $"Not added: {why}."
                : null;
            wrong.Text = problem;
            wrong.IsVisible = problem is not null;
            if (problem is null)
            {
                text.Text = string.Empty;
                Fill();
            }
        }

        void Fill()
        {
            rows.Children.Clear();
            if (mine.MenuItems.Count == 0)
            {
                rows.Children.Add(Note("Nothing yet."));
            }

            foreach (var item in mine.MenuItems.OrderBy(item => System.Array.FindIndex(Menus, some => some.Menu == item.Menu)).ToList())
            {
                var row = new Grid { ColumnDefinitions = new ColumnDefinitions("106,*,104,82"), ColumnSpacing = 6 };
                TextBlock Cell(string shown, int column)
                {
                    var cell = new TextBlock { Text = shown, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
                    Grid.SetColumn(cell, column);
                    row.Children.Add(cell);
                    return cell;
                }

                Cell(Menus.FirstOrDefault(some => some.Menu == item.Menu).Shown ?? item.Menu, 0).Foreground = HudTheme.Muted;
                Cell(item.Text, 1);
                Cell("#" + item.Script, 2).Foreground = HudTheme.Muted;
                var gone = HudTheme.FlatButton("Remove", () =>
                {
                    if (mine == vm.Hud)
                    {
                        vm.RemoveMenuItem(item.Menu, item.Text);
                        Fill();
                    }
                }, "hud-choice");
                Grid.SetColumn(gone, 3);
                row.Children.Add(gone);
                rows.Children.Add(row);
            }
        }
    }
}

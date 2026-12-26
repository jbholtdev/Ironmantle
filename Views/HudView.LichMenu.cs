using System;
using System.IO;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Ironmantle.Controls;

namespace Ironmantle.Views;

public sealed partial class HudView
{
    /// <summary>Script controls, Lich's own commands and its folders.</summary>
    private MenuFlyout BuildLichMenu(Control from)
    {
        var flyout = new MenuFlyout { Placement = PlacementMode.BottomEdgeAlignedRight };
        MenuItem Do(string header, Action action, bool enabled = true, string? tip = null)
        {
            var item = new MenuItem { Header = header, IsEnabled = enabled };
            item.Click += (_, _) => action();
            if (tip is not null)
            {
                ToolTip.SetTip(item, tip);
            }

            return item;
        }

        var version = new MenuItem { IsHitTestVisible = false, Focusable = false, Foreground = HudTheme.Gold };
        var update = Do("Update Lich...", () => AskFirst(from, "Update Lich?",
            "Log off your other characters first. Lich makes a backup, downloads the new version and puts it in place. Then log in again to use it.",
            "Update", ";lich5-update --update"));
        var versions = () =>
        {
            version.Header = _vm.LichVersionLine;
            update.Header = _vm.NewerLich is { } newer ? $"Update Lich to {newer}..." : "Update Lich...";
        };
        versions();
        flyout.Opened += (_, _) =>
        {
            _vm.LichVersionsChanged += versions;
            _vm.AskLichVersions();
        };
        flyout.Closed += (_, _) => _vm.LichVersionsChanged -= versions;

        flyout.Items.Add(version);
        flyout.Items.Add(new Separator());
        flyout.Items.Add(new MenuItem { Header = "Scripts...", Command = _vm.OpenProfileScriptsCommand });
        flyout.Items.Add(new MenuItem { Header = "Running scripts", Command = _vm.ShowRunningScriptsCommand });
        flyout.Items.Add(Do("Pause all scripts", () => Send(";pause all")));
        flyout.Items.Add(Do("Unpause all scripts", () => Send(";unpause all")));
        flyout.Items.Add(Do("Kill all scripts", () => Send(";kill all")));
        flyout.Items.Add(new Separator());
        flyout.Items.Add(Do("Get scripts: Repository...", () => OpenFinder("Repository", ";repository gui"), _vm.HasLichScript("repository"), "The script repository's own window, to search and download scripts"));
        flyout.Items.Add(Do("Get scripts: Jinx...", () => OpenFinder("Jinx", ";jinx gui"), _vm.HasLichScript("jinx"), "Jinx's own window. It can take half a minute to load"));
        flyout.Items.Add(Do("Get the newest map", () => Send(";repository download-mapdb"), _vm.HasLichScript("repository")));
        flyout.Items.Add(new Separator());
        flyout.Items.Add(Do("Check for a Lich update", () => Send(";lich5-update --announce")));
        flyout.Items.Add(update);
        flyout.Items.Add(Do("Back up Lich", () => Send(";lich5-update --snapshot")));
        flyout.Items.Add(Do("Go back to the last backup...", () => AskFirst(from, "Go back to the last backup?",
            "Log off your other characters first. Lich puts back its newest backup of a stable version. Then log in again to use it.",
            "Go back", ";lich5-update --revert")));
        flyout.Items.Add(new Separator());
        flyout.Items.Add(Do("Open Lich folder", () => OpenLichFolder(from, _vm.LichRoot)));
        flyout.Items.Add(Do("Open scripts folder", () => OpenLichFolder(from, _vm.LichScriptsFolder)));
        flyout.Items.Add(Do("Lich help", () => Send(";help")));
        return flyout;
    }

    // The start of the title of the window that was just asked for from the menu.
    private string? _finder;

    /// <summary>These windows are far wider than a dock, so they open over the game unless they were put somewhere before.</summary>
    private void OpenFinder(string title, string command)
    {
        _finder = title;
        Send(command);
    }

    private void OpenLichFolder(Control from, string? folder)
    {
        if ((folder is not null && Directory.Exists(folder) ? FilePick.Show(folder) : "That folder could not be found.") is { } problem)
        {
            Notice(from, problem);
        }
    }

    private static void Notice(Control from, string text) => IronFlyout(new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, MaxWidth = 340 }).ShowAt(from);

    /// <summary>For Lich commands that change the program itself.</summary>
    private void AskFirst(Control from, string title, string text, string yes, string command)
    {
        Flyout flyout = null!;
        var go = HudTheme.FlatButton(yes, () =>
        {
            flyout.Hide();
            SendOwn(command);
        }, "login-primary");
        var no = HudTheme.FlatButton("Cancel", () => flyout.Hide(), "login-secondary");
        flyout = IronFlyout(new StackPanel
        {
            Width = 340,
            Spacing = 10,
            Children =
            {
                new TextBlock { Text = title, Classes = { "caps-title" } },
                new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap },
                new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { go, no } }
            }
        });
        flyout.ShowAt(from);
    }

    private static Flyout IronFlyout(Control content)
    {
        content.Margin = new Thickness(4);
        var flyout = new Flyout { Placement = PlacementMode.BottomEdgeAlignedRight, Content = content };
        flyout.FlyoutPresenterClasses.Add("iron");
        return flyout;
    }
}

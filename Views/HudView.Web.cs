using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Ironmantle.Controls;
using Ironmantle.Models;

namespace Ironmantle.Views;

/// <summary>Panels that show a web page of your choice.</summary>
public sealed partial class HudView
{
    private const string WebShelf = "Web pages";

    private List<WebPanel> _web = [];

    /// <summary>Reads the list again, which another Ironmantle may have changed.</summary>
    private void ReadWebPanels()
    {
        var read = WebPanel.Load();
        foreach (var gone in _web.Where(old => read.All(panel => panel.Id != old.Id)))
        {
            _panels.Remove(gone.Id);
        }

        foreach (var web in read)
        {
            var address = WebPanel.Parse(web.Address)!;
            if (!_panels.TryGetValue(web.Id, out var panel))
            {
                _panels[web.Id] = new HudPanel(web.Id, web.Title, WebShelf, web.Address, PanelShape.Grow, () => new WebPane(address, _vm.OpenBrowser));
                continue;
            }

            panel.Title = web.Title;
            panel.About = web.Address;
            if (panel.Content is WebPane pane && pane.Address != address)
            {
                pane.Address = address;
            }
        }

        _web = read;
    }

    private Control BuildWebShelf()
    {
        var shelf = new StackPanel();
        foreach (var web in _web)
        {
            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
            Button edit = null!;
            edit = HudTheme.FlatButton("Edit", () => EditWebPanel(edit, web));
            Grid.SetColumn(edit, 1);
            row.Children.Add(PickerRow(_panels[web.Id]));
            row.Children.Add(edit);
            shelf.Children.Add(row);
        }

        Button add = null!;
        add = HudTheme.FlatButton("Add a web page...", () => EditWebPanel(add, null), "hud-choice");
        add.HorizontalAlignment = HorizontalAlignment.Left;
        add.Margin = new Thickness(0, 3, 0, 0);
        shelf.Children.Add(add);
        return shelf;
    }

    private void EditWebPanel(Control from, WebPanel? web)
    {
        var title = new TextBox { Text = web?.Title, Watermark = "My tracker", MaxLength = 40 };
        var address = new TextBox { Text = web?.Address, Watermark = "localhost:8080", MaxLength = 2000 };
        var problem = new TextBlock { Foreground = HudTheme.Brass, TextWrapping = TextWrapping.Wrap, IsVisible = false };
        var save = new Button { Content = web is null ? "Add" : "Save", Classes = { "iron-primary" }, HorizontalAlignment = HorizontalAlignment.Stretch };
        var actions = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto,Auto"), ColumnSpacing = 8, Margin = new Thickness(0, 6, 0, 0) };
        actions.Children.Add(save);
        var form = new StackPanel { Width = 320, Spacing = 4 };
        form.Children.AddRange([
            new TextBlock { Text = "Panel name", Classes = { "field-label" } }, title,
            new TextBlock { Text = "Web address, port or HTML file", Classes = { "field-label" } }, address,
            problem, actions
        ]);
        var flyout = new Flyout { Content = form, Placement = PlacementMode.BottomEdgeAlignedLeft };
        flyout.FlyoutPresenterClasses.Add("iron");
        if (web is not null)
        {
            var reload = new Button { Content = "Reload", Classes = { "iron" } };
            reload.Click += (_, _) =>
            {
                flyout.Hide();
                (_panels[web.Id].Content as WebPane)?.Reload();
            };
            var remove = new Button { Content = "Remove", Classes = { "iron" } };
            remove.Click += (_, _) => Store(list => list.RemoveAll(panel => panel.Id == web.Id), () => _dock.Close(web.Id));
            Grid.SetColumn(reload, 1);
            Grid.SetColumn(remove, 2);
            actions.Children.AddRange([reload, remove]);
        }

        save.Click += (_, _) =>
        {
            var name = title.Text?.Trim() ?? string.Empty;
            if (name.Length == 0 || WebPanel.Parse(address.Text) is not { } whole)
            {
                Complain(name.Length == 0 ? "Give the panel a name." : "Enter an address such as localhost:8080, 8080 or https://example.com.");
                return;
            }

            var id = web?.Id ?? new WebPanel().Id;
            var made = new WebPanel { Id = id, Title = name, Address = whole.IsFile ? whole.LocalPath : whole.AbsoluteUri };
            Store(list =>
            {
                var at = list.FindIndex(panel => panel.Id == id);
                if (at < 0)
                {
                    list.Add(made);
                }
                else
                {
                    list[at] = made;
                }
            }, () =>
            {
                if (web is null)
                {
                    _dock.Open(id);
                }
                else
                {
                    _dock.Rebuild();
                }
            });
        };
        flyout.Opened += (_, _) => title.Focus();
        flyout.ShowAt(from);

        void Complain(string text)
        {
            problem.Text = text;
            problem.IsVisible = true;
        }

        void Store(Action<List<WebPanel>> change, Action show)
        {
            try
            {
                var list = WebPanel.Load();
                change(list);
                WebPanel.Save(list);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Complain($"Could not save: {ex.Message}");
                return;
            }

            flyout.Hide();

            // The dock takes a removed panel's page down before the list forgets it.
            ReadWebPanels();
            show();
            OnLayoutChanged();
            FillPicker();
        }
    }
}

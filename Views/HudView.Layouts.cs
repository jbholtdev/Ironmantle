using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Ironmantle.Controls;
using Ironmantle.Models;
using Ironmantle.Services;

namespace Ironmantle.Views;

public sealed partial class HudView
{
    private bool _placingPanels;
    private TextBlock _layoutMessage = new();

    // Like the other options in Panels, this is rebuilt each time the picker opens.
    private Button LayoutButton()
    {
        _layoutMessage = new TextBlock { IsVisible = false, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8) };
        Dictionary<string, DockLayout> layouts;
        try
        {
            layouts = LayoutLibrary.Shared.Read();
        }
        catch (Exception ex) when (LayoutError(ex))
        {
            layouts = [];
            LayoutNotice("Could not read saved layouts. " + ex.Message, error: true);
        }

        var hud = _vm.Hud;
        var current = hud.LayoutName is { } name && layouts.ContainsKey(name) ? name : null;
        bool Modified() => current is null || JsonSerializer.Serialize(hud.Layout) != JsonSerializer.Serialize(layouts[current]);
        var label = current ?? "Unsaved";
        var shortLabel = label.Length > 24 ? label[..24] + "…" : label;
        var status = current is not null && Modified() ? " (modified)" : "";
        var flyout = new MenuFlyout { Placement = PlacementMode.BottomEdgeAlignedLeft };
        var export = new MenuItem { Header = "Export..." };
        export.Items.Add(Item("Current arrangement", () => ExportLayout(current ?? "My layout", hud.Layout)));
        if (layouts.Count > 0)
        {
            export.Items.Add(new Separator());
        }

        flyout.Items.Add(Item("Save as...", SaveLayout));
        flyout.Items.Add(export);
        flyout.Items.Add(Item("Import...", ImportLayout));
        if (layouts.Count > 0)
        {
            flyout.Items.Add(new Separator());
        }

        foreach (var (title, snapshot) in layouts.OrderBy(pair => pair.Key, StringComparer.OrdinalIgnoreCase))
        {
            var chosen = title.Equals(current, StringComparison.OrdinalIgnoreCase);
            var option = Tick(title, chosen, async _ =>
            {
                if (hud != _vm.Hud || (chosen && !Modified()))
                {
                    return;
                }

                if (Modified())
                {
                    var note = new TextBlock
                    {
                        Text = "Your current panel changes will be lost. Cancel and use Save as... to keep them.",
                        TextWrapping = TextWrapping.Wrap, Margin = new Thickness(10)
                    };
                    if (TopLevel.GetTopLevel(this) is not Window owner ||
                        !await new Question("Switch layout", $"Switch to “{title}”?", note, "Discard changes").ShowDialog<bool>(owner)
                        || hud != _vm.Hud)
                    {
                        RefreshPicker();
                        return;
                    }
                }

                var copy = JsonSerializer.Deserialize<DockLayout>(JsonSerializer.Serialize(snapshot))!;
                // Match the splitter limit when bringing a layout over from a larger screen.
                if (_dock.Bounds.Width > 0)
                {
                    var most = Math.Max(150, _dock.Bounds.Width * 0.45);
                    copy.LeftWidth = Math.Min(copy.LeftWidth, most);
                    copy.RightWidth = Math.Min(copy.RightWidth, most);
                }

                ApplyLayout(copy, title);
            });
            option.ToggleType = MenuItemToggleType.Radio;
            flyout.Items.Add(option);
            export.Items.Add(Item(title, () => ExportLayout(title, snapshot)));
        }

        var button = HudTheme.FlatButton($"Layout  {shortLabel}{status}  ▾", () => { }, "hud-choice");
        button.Flyout = flyout;
        button.Margin = new Thickness(0, 0, 6, 2);
        ToolTip.SetTip(button, $"Layout  {label}{status}\nSaved layouts are available to every character on this computer.");
        return button;
    }

    private void ApplyLayout(DockLayout layout, string? name)
    {
        var windows = _scriptHosts.Keys.Where(_dock.IsOpen).ToList();
        _vm.Hud.Layout = layout;
        _vm.Hud.LayoutName = name;

        // Each Open raises a change. Don't ask other live Lich windows to close while restoring them.
        _placingPanels = true;
        try
        {
            _dock.SetLayout(layout);
            PlaceScriptPanels();
            foreach (var id in windows.Where(id => !_dock.IsOpen(id)))
            {
                _dock.Open(id);
            }
        }
        finally
        {
            _placingPanels = false;
        }

        OnLayoutChanged();
        RefreshPicker();
    }

    private async void SaveLayout()
    {
        if (TopLevel.GetTopLevel(this) is not Window owner)
        {
            return;
        }

        var hud = _vm.Hud;
        var dialog = new Window
        {
            Title = "Save layout as", Width = 410, SizeToContent = SizeToContent.Height,
            CanResize = false, ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Background = HudTheme.Ground, FontFamily = HudTheme.Body
        };
        var name = new TextBox { Watermark = "Layout name", MaxLength = LayoutLibrary.MaxName };
        var save = new Button { Content = "Save", Classes = { "login-primary" }, IsDefault = true, IsEnabled = false };
        var cancel = new Button { Content = "Cancel", Classes = { "login-secondary" }, IsCancel = true };
        name.TextChanged += (_, _) => save.IsEnabled = !string.IsNullOrWhiteSpace(name.Text);
        cancel.Click += (_, _) => dialog.Close(false);
        save.Click += (_, _) => dialog.Close(true);
        dialog.Opened += (_, _) => name.Focus();
        dialog.Content = new StackPanel
        {
            Margin = new Thickness(16), Spacing = 10,
            Children =
            {
                new TextBlock { Text = "Save this panel arrangement", FontSize = 16, FontWeight = FontWeight.SemiBold },
                name,
                new TextBlock
                {
                    Text = "All characters on this computer can use it. If the name is taken, a number will be added.",
                    Foreground = HudTheme.Muted, TextWrapping = TextWrapping.Wrap
                },
                new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Spacing = 8, Children = { save, cancel } }
            }
        };

        if (await dialog.ShowDialog<bool>(owner) && hud == _vm.Hud)
        {
            try
            {
                hud.LayoutName = LayoutLibrary.Shared.Save(name.Text!, hud.Layout);
                _vm.QueueHudSave();
                RefreshPicker();
                LayoutNotice($"Saved “{hud.LayoutName}” for all characters.");
            }
            catch (Exception ex) when (LayoutError(ex))
            {
                LayoutNotice("Could not save layout. " + ex.Message, error: true);
            }
        }
    }

    private async void ExportLayout(string name, DockLayout layout)
    {
        try
        {
            if (await FilePick.SaveAsync(this, "Export layout", "Ironmantle layout", "json", AppPaths.SafeName(name) + ".json") is { } path)
            {
                LayoutLibrary.Shared.Export(path, name, layout);
                LayoutNotice($"Exported “{name}” to {Path.GetFileName(path)}.");
            }
        }
        catch (Exception ex) when (LayoutError(ex))
        {
            LayoutNotice("Could not export layout. " + ex.Message, error: true);
        }
    }

    private async void ImportLayout()
    {
        try
        {
            if (await FilePick.OpenAsync(this, "Import layout", "Ironmantle layout", "*.json") is { } path)
            {
                var name = LayoutLibrary.Shared.Import(path);
                RefreshPicker();
                LayoutNotice($"Imported “{name}”. Choose it under Layout to use it.");
            }
        }
        catch (Exception ex) when (LayoutError(ex))
        {
            LayoutNotice("Could not import layout. " + (ex is JsonException ? "Choose a valid Ironmantle layout file." : ex.Message), error: true);
        }
    }

    private static bool LayoutError(Exception ex) => ex is IOException or UnauthorizedAccessException or InvalidDataException or JsonException;

    private void LayoutNotice(string message, bool error = false)
    {
        _layoutMessage.Text = message;
        _layoutMessage.Foreground = error ? HudTheme.Solid("#FFAD93") : HudTheme.Gold;
        _layoutMessage.IsVisible = true;
    }
}

using System;
using System.IO;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Ironmantle.Controls;
using Ironmantle.Services;

namespace Ironmantle.Views;

/// <summary>The Battlefield panel, and the picker for how you look in it.</summary>
public sealed partial class HudView
{
    private string? _lookGroup;

    private Control BuildBattle()
    {
        var scene = new BattleScene(_vm, Send, (foe, click) => ShowMenu(foe.Id, foe.Name.Split(' ')[^1], foe.Name, click));
        scene.LookRequested += () => ShowLooks(scene, PlacementMode.Pointer);
        return scene;
    }

    private Control BuildLookButton()
    {
        Button button = null!;
        button = HudTheme.FlatButton("My look", () => ShowLooks(button, PlacementMode.BottomEdgeAlignedRight), "hud-flat");
        var friends = HudTheme.FlatButton(string.Empty, () => _vm.SetHideFriendlies(!_vm.Hud.HideFriendlies), "hud-flat");
        ToolTip.SetTip(friends, "Familiars, spirits, pets, escorts and shopkeepers");
        friends.AttachedToVisualTree += (_, _) =>
        {
            _vm.GroupChanged += Name;
            _vm.HudLoaded += Name;
            Name();
        };
        friends.DetachedFromVisualTree += (_, _) =>
        {
            _vm.GroupChanged -= Name;
            _vm.HudLoaded -= Name;
        };
        return new StackPanel { Orientation = Orientation.Horizontal, Children = { friends, button } };

        void Name() => friends.Content = _vm.Hud.HideFriendlies ? "Show friendlies" : "Hide friendlies";
    }

    private void ShowLooks(Control from, PlacementMode place)
    {
        var looks = ArtLibrary.Looks();
        var body = new StackPanel { Width = 400, Spacing = 8, Margin = new Thickness(4) };
        var flyout = new Flyout { Placement = place, Content = body };
        if (looks.Count == 0)
        {
            body.Children.Add(new TextBlock { Text = "No character pictures found in Library\\Characters.", TextWrapping = TextWrapping.Wrap });
        }
        else
        {
            Fill();
        }

        if (ArtLibrary.LookNamed(_vm.CharacterName) is { } own)
        {
            body.Children.Insert(0, new TextBlock { Text = $"{_vm.CharacterName} has its own pictures in Library\\{own.Replace('/', '\\')}, so those are shown instead of a look picked here.", TextWrapping = TextWrapping.Wrap });
        }

        flyout.ShowAt(from);

        void Fill()
        {
            var groups = looks.Select(look => look.Split('/')[0]).Distinct().OrderBy(group => group == ArtLibrary.OwnLooks).ToList();
            var chosen = groups.Contains(_lookGroup ?? string.Empty) ? _lookGroup!
                : groups.Contains(_vm.Hud.Look.Split('/')[0]) ? _vm.Hud.Look.Split('/')[0]
                : groups[0];
            body.Children.Clear();
            var classes = new WrapPanel();
            foreach (var group in groups)
            {
                var button = HudTheme.FlatButton(group == ArtLibrary.OwnLooks ? "My own" : Words(group), () =>
                {
                    _lookGroup = group;
                    Fill();
                }, "hud-choice");
                button.Classes.Set("on", group == chosen);
                button.Margin = new Thickness(0, 0, 4, 4);
                classes.Children.Add(button);
            }

            var pictures = new WrapPanel();
            foreach (var look in looks.Where(look => look.StartsWith(chosen + "/", StringComparison.OrdinalIgnoreCase)))
            {
                var picture = new StackPanel { Width = 116 };
                picture.Children.Add(new Image { Source = Thumbnail(look), Height = 112 });
                picture.Children.Add(new TextBlock { Text = Words(look.Split('/')[1]), HorizontalAlignment = HorizontalAlignment.Center, FontSize = 13 });
                var button = new Button { Content = picture, Focusable = false, Margin = new Thickness(0, 0, 4, 4), Height = double.NaN, Padding = new Thickness(4), Classes = { "hud-choice" } };
                button.Classes.Set("on", look == _vm.Hud.Look);
                button.Click += (_, _) =>
                {
                    _vm.SetLook(look);
                    flyout.Hide();
                };
                pictures.Children.Add(button);
            }

            body.Children.Add(classes);
            body.Children.Add(new ScrollViewer { Content = pictures, MaxHeight = 300 });
        }
    }

    private static Bitmap? Thumbnail(string look)
    {
        try
        {
            using var file = File.OpenRead(Path.Combine(ArtLibrary.LookFolder(look), "idle.png"));
            return Bitmap.DecodeToHeight(file, 168);
        }
        catch (Exception)
        {
            // A picture still being saved shows as an empty tile.
            return null;
        }
    }

    private static string Words(string name)
    {
        var text = name.Replace('_', ' ');
        return char.ToUpperInvariant(text[0]) + text[1..];
    }
}

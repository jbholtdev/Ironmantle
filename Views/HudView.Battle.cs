using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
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
        var scene = new BattleScene(_vm, (foe, click) => ShowMenu(foe.Id, foe.Name.Split(' ')[^1], foe.Name, click), Send);
        scene.LookRequested += () => ShowLooks(scene, PlacementMode.Pointer);
        return scene;
    }

    private IEnumerable<Control> TargetingOptions()
    {
        MenuItem Choice(string title, bool group, string tip)
        {
            var item = Tick(title, _vm.Hud.GroupTargeting == group, _ => _vm.SetGroupTargeting(group), tip);
            item.ToggleType = MenuItemToggleType.Radio;
            return item;
        }

        yield return Choice("Single targeting", false, "Clicks in Battlefield and Room target for this character only.");
        yield return Choice("Group targeting", true, "Also target for all linked characters shown in Group, including those in another room.");
    }

    private IEnumerable<Control> BattleOptions(Control from) =>
    [
        .. TargetingOptions(),
        new Separator(),
        Tick("Show compass", _vm.Hud.ShowBattleCompass, _vm.SetShowBattleCompass, "Adds a compass in the top left of the Battlefield"),
        Tick("Hide friendlies", _vm.Hud.HideFriendlies, _vm.SetHideFriendlies, "Familiars, spirits, pets, escorts and shopkeepers"),
        Tick("Hide dead", _vm.Hud.HideDead, _vm.SetHideDead, "Dead creatures. While they are hidden, the corner shows how many there are."),
        new Separator(),
        Item("My look...", () => ShowLooks(from, PlacementMode.BottomEdgeAlignedRight))
    ];

    private IEnumerable<Control> RoomOptions(Control from) =>
        [.. TargetingOptions(), new Separator(), Tick("Hide friendlies", _vm.Hud.HideSpirits, _vm.SetHideSpirits, "Pets, familiars, spirits and anything else that will not fight you")];

    private SpriteGuideWindow? _spriteGuide;

    private void ShowLooks(Control from, PlacementMode place)
    {
        var looks = ArtLibrary.Looks();
        var body = new StackPanel { Width = 400, Spacing = 8, Margin = new Thickness(4) };
        var picker = new StackPanel { Spacing = 8 };
        var flyout = new Flyout { Placement = place, Content = body };
        flyout.FlyoutPresenterClasses.Add("iron");
        body.Children.Add(picker);
        if (looks.Count == 0)
        {
            picker.Children.Add(new TextBlock { Text = ArtLibrary.IsOurs ? "The artwork has not been downloaded yet. Use Menu, Check for updates." : "No character pictures found in Library\\Characters.", TextWrapping = TextWrapping.Wrap });
        }
        else
        {
            Fill();
        }

        if (ArtLibrary.LookNamed(_vm.CharacterName) is { } own)
        {
            body.Children.Insert(0, new TextBlock { Text = $"{_vm.CharacterName} has its own pictures in Library\\{own.Replace('/', '\\')}, so those are shown instead of a look picked here.", TextWrapping = TextWrapping.Wrap });
        }

        var import = new Button { Content = "Import a sprite pack...", Classes = { "iron" }, HorizontalAlignment = HorizontalAlignment.Left };
        ToolTip.SetTip(import, "A zip of pictures made for one character");
        import.Click += async (_, _) =>
        {
            flyout.Hide();
            if (await FilePick.OpenAsync(this, "Choose a sprite pack", "Sprite packs", "*.zip") is { } path)
            {
                await ShowPackAsync(from, path);
            }
        };
        body.Children.Add(import);
        var guide = new Button { Content = "How to make your own pictures...", Classes = { "iron" }, HorizontalAlignment = HorizontalAlignment.Left };
        ToolTip.SetTip(guide, "Step by step, with prompts for an image generator");
        guide.Click += (_, _) =>
        {
            flyout.Hide();
            ShowSpriteGuide();
        };
        body.Children.Add(guide);
        flyout.ShowAt(from);

        void Fill()
        {
            var groups = looks.Select(look => look.Split('/')[0]).Distinct().OrderBy(group => group == ArtLibrary.OwnLooks).ToList();
            var chosen = groups.Contains(_lookGroup ?? string.Empty) ? _lookGroup!
                : groups.Contains(_vm.Hud.Look.Split('/')[0]) ? _vm.Hud.Look.Split('/')[0]
                : groups[0];
            picker.Children.Clear();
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

            picker.Children.Add(classes);
            picker.Children.Add(new ScrollViewer { Content = pictures, MaxHeight = 300 });
        }
    }

    private void ShowSpriteGuide()
    {
        if (_spriteGuide is null)
        {
            _spriteGuide = new SpriteGuideWindow(_vm.CharacterName);
            _spriteGuide.Closed += (_, _) => _spriteGuide = null;
            if (TopLevel.GetTopLevel(this) is Window main)
            {
                main.Closed += (_, _) => _spriteGuide?.Close();
            }

            _spriteGuide.Show();
        }

        _spriteGuide.Activate();
    }

    /// <summary>What is in a pack, with a place to say whose pictures they are.</summary>
    private async Task ShowPackAsync(Control from, string path)
    {
        var form = new StackPanel { Width = 400, Spacing = 8, Margin = new Thickness(4) };
        var flyout = new Flyout { Placement = from is Button ? PlacementMode.BottomEdgeAlignedRight : PlacementMode.Center, Content = form };
        flyout.FlyoutPresenterClasses.Add("iron");
        TextBlock Say(string text, IBrush? brush = null) => new() { Text = text, Foreground = brush ?? HudTheme.Ink, TextWrapping = TextWrapping.Wrap };
        form.Children.Add(Say(Path.GetFileName(path), HudTheme.Gold));

        System.Collections.Generic.List<PackedLook> looks;
        try
        {
            looks = await Task.Run(() => SpritePack.Read(path));
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or NotSupportedException)
        {
            form.Children.Add(Say(ex.Message));
            form.Children.Add(Say("A pack is a zip of 768 by 768 PNG pictures named idle.png, attack.png, cast.png and so on. My look, How to make your own pictures explains how.", HudTheme.Dim));
            flyout.ShowAt(from);
            return;
        }

        var rows = new StackPanel { Spacing = 10 };
        var names = looks.Select(look =>
        {
            var name = new TextBox { Text = look.Name, Watermark = "Character name", MaxLength = 30 };
            var poses = look.Pictures.Keys.Select(Path.GetFileNameWithoutExtension);
            var words = new StackPanel { Spacing = 4, Margin = new Thickness(8, 0, 0, 0) };
            words.Children.Add(new TextBlock { Text = "Pictures of", Classes = { "field-label" } });
            words.Children.Add(name);
            words.Children.Add(Say(string.Join(", ", poses), HudTheme.Dim));
            foreach (var note in look.Notes)
            {
                words.Children.Add(Say(note, HudTheme.Brass));
            }

            using var idle = new MemoryStream(look.Pictures["idle.png"]);
            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*") };
            row.Children.Add(new Image { Source = Bitmap.DecodeToHeight(idle, 260), Width = 130, Height = 130, VerticalAlignment = VerticalAlignment.Top });
            Grid.SetColumn(words, 1);
            row.Children.Add(words);
            rows.Children.Add(row);
            return name;
        }).ToList();
        form.Children.Add(new ScrollViewer { Content = rows, MaxHeight = 420 });

        var problem = Say(string.Empty);
        var save = new Button { Classes = { "iron-primary" }, HorizontalAlignment = HorizontalAlignment.Stretch };
        form.Children.Add(problem);
        form.Children.Add(save);
        foreach (var name in names)
        {
            name.TextChanged += (_, _) => Explain();
        }

        Explain();
        save.Click += async (_, _) =>
        {
            save.IsEnabled = false;
            var chosen = names.Select(name => SpritePack.CleanName(name.Text ?? string.Empty)!).ToList();
            try
            {
                var kept = await Task.Run(() => looks.Zip(chosen, SpritePack.Save).Where(folder => folder is not null).ToList());
                ArtLibrary.AnnounceLooks();
                form.Children.Clear();
                form.Children.Add(Say($"Saved for {string.Join(", ", chosen)}. The Battlefield uses the pictures for {(chosen.Count == 1 ? "that character" : "those characters")} from now on.", HudTheme.Gold));
                if (kept.Count > 0)
                {
                    form.Children.Add(Say($"The earlier pictures are in {string.Join(" and ", kept)}.", HudTheme.Dim));
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                problem.Text = $"Could not save: {ex.Message}";
                problem.IsVisible = save.IsEnabled = true;
            }
        };
        flyout.ShowAt(from);

        void Explain()
        {
            var chosen = names.Select(name => SpritePack.CleanName(name.Text ?? string.Empty)).ToList();
            var taken = chosen.Where(name => name is not null && SpritePack.Exists(name)).ToList();
            var twice = chosen.Count != chosen.Distinct().Count();
            problem.Text = chosen.Contains(null) ? "Enter the character's name as in the game, letters only."
                : twice ? "Two characters cannot have the same name."
                : taken.Count > 0 ? $"{string.Join(", ", taken)} already has pictures. They are replaced, and a copy is kept."
                : string.Empty;
            problem.IsVisible = problem.Text.Length > 0;
            save.IsEnabled = !twice && !chosen.Contains(null);
            save.Content = taken.Count > 0 ? "Replace" : "Import";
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

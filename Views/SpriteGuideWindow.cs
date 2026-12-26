using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Ironmantle.Controls;
using Ironmantle.Services;

namespace Ironmantle.Views;

/// <summary>
/// How to make pictures of your own character, with the prompts to copy. A window of its own, so it stays open
/// while you work in another program. The complete rules are in Library/custom/HOW-TO.md.
/// </summary>
public sealed class SpriteGuideWindow : Window
{
    /// <summary>The same words as in HOW-TO.md; change both.</summary>
    public const string IdlePrompt =
        "Original tactical RPG character art. A fusion of Nordic saga ink illustration and elegant high fantasy JRPG character design. Bold hand-inked dark outer contours, expressive angular shapes, hard-edged two-tone cel shading, broad planes of rich mineral color, finely tapered inner lines, restrained hand-painted highlights. Strong light from the upper left. Readable silhouette even at 130 px. One full-body figure, fully visible, wide empty margin on all sides, genuine transparent background. Facing RIGHT, head in profile, torso in three-quarter view, believable anatomy, feet planted, hair and cloth blown toward the left. No ground, shadow, glow, magic effects, text or frame. [RACE, SEX, AGE, BUILD, SKIN, HAIR, EYES]. [CLOTHING AND ARMOR]. [RIGHT HAND: ITEM. LEFT HAND: ITEM]. Neutral battle-ready standing pose.";

    public const string PosePrompt =
        "Redraw this exact same character in a new pose: [POSE FROM THE TABLE]. Keep the identity, face, hair, clothing, colors, equipment, hands, art style, lighting and body scale identical. Still facing RIGHT. Whole figure visible with a wide empty margin, genuine transparent background, no ground, shadow, effects or text.";

    private const string Paste =
        "HOW I LOOK (type PROFILE FULL in the game and paste only the part about looks):\n[PASTE LOOKS]\n\nMY INVENTORY (type INVENTORY in the game and paste it here):\n[PASTE INVENTORY]\n\nIGNORE THESE ITEMS, they should not be in the picture:\n[LIST ITEMS TO LEAVE OUT, OR WRITE NONE]\n";

    private static readonly (string File, string Pose)[] Poses =
    [
        ("attack", "Lunging or swinging to the right"),
        ("cast", "Casting, free hand or staff raised, no magic drawn"),
        ("hurt", "Recoiling to the left from a blow"),
        ("sit", "Sitting on the ground"),
        ("kneel", "Down on one knee"),
        ("prone", "Lying on their back, head to the left, feet to the right, eyes open"),
        ("dead", "Lying lifeless, head to the left, feet to the right")
    ];

    private static readonly (string Problem, string Answer)[] Fixes =
    [
        ("Faces the wrong way", "Turn the character to face RIGHT, with the head in profile looking toward the right edge of the picture."),
        ("White or checkered background", "Make the background truly transparent and give me a PNG with an alpha channel."),
        ("Part of it is cut off", "Zoom out so the whole figure fits, with empty space on every side."),
        ("Ground, shadow or glow", "Remove the ground, shadow and glow. Show only the figure."),
        ("Looks like someone else", "Match the attached picture exactly: same face, hair, clothing, colors and body size. Change only the pose."),
        ("Items changed hands", "Keep every item in the same hand as in the attached picture.")
    ];

    private readonly StackPanel _list = new() { Spacing = 8, Margin = new Thickness(18, 14, 24, 18) };
    private readonly TextBlock _note = new() { Foreground = HudTheme.Gold, TextWrapping = TextWrapping.Wrap };

    public SpriteGuideWindow(string character)
    {
        Title = "Make your own character pictures";
        Width = 660;
        Height = 860;
        MinWidth = 420;
        MinHeight = 320;
        Background = HudTheme.Ground;
        FontFamily = HudTheme.Body;
        FontSize = 14;

        _list.Children.Add(new TextBlock { Text = Title, Classes = { "title" }, TextWrapping = TextWrapping.Wrap });
        Say("The Battlefield can show a picture of your own character. Draw it, ask an artist, or use an image generator with the prompts below. One standing picture is enough to start, and you can add the rest later.");

        if (FullBrief(character) is { } brief)
        {
            Step("Let an AI do all of it");
            Say("This copies one long prompt with every rule, pose and size. Paste it to an AI assistant that can make pictures and work with files, and attach idle.png from the Example folder (the button at the bottom opens it) so it can see the style. At the end of the prompt are three places to fill in: your looks from PROFILE FULL, your INVENTORY, and the items to leave out of the picture. Then import the zip it gives you with My look, Import a sprite pack.");
            CopyButton(brief, "Copy the full prompt");
            Say("Or do it yourself, one picture at a time:");
        }

        Step("1. Describe your character");
        Say("In the game, type PROFILE FULL and copy just the part about how you look. You don't need the rest. Then type INVENTORY and copy what you wear and hold.");
        Say("Paste both into the prompt. Then add a line naming anything from your inventory you don't want in the picture, such as: Ignore the backpack, the belt pouch and all jewelry.");

        Step("2. Make the standing picture");
        Say("Pick an image generator that lets you attach a picture, because step 3 needs that. Copy this prompt and replace the three parts in [brackets] with your description, or paste your looks, inventory and items to ignore there instead.");
        Copyable(IdlePrompt, "Copy the prompt");
        Say("Filled in, the three parts could read: Half-elf woman, about 30, lean, tanned skin, long black braid, green eyes. Dark green leather armor, brown hooded cloak, tall boots. Right hand: longsword. Left hand: round wooden shield.");
        Say("Stick to what you would notice from across a room, since the picture is shown small. Keep trying until you like it, because every other pose is made from this one.");

        Step("3. Make the other poses");
        Say("Attach your finished standing picture and send this prompt with it. Replace the part in [brackets] with a pose from the list. Do one pose at a time, and attach the standing picture every time so the character doesn't drift.");
        Copyable(PosePrompt, "Copy the pose prompt");
        foreach (var (file, pose) in Poses)
        {
            Row(file, pose, 70);
        }

        Say("Any pose you skip is covered by the ones you have.");

        Step("4. Look them over");
        Say("Each picture should be a PNG with a really transparent background (some generators paint a checkered pattern instead), one whole figure facing right, with no ground or shadow. It should be the same person with the same things in the same hands every time.");
        Say("If something is off, you usually don't have to start over. Reply with what to fix:");
        foreach (var (problem, answer) in Fixes)
        {
            Row(problem, answer, 170);
        }

        Step("5. Get the size right");
        var script = ArtLibrary.Root is { } root ? Path.Combine(root, ArtLibrary.OwnLooks, "sprite.ps1") : null;
        if (OperatingSystem.IsWindows() && File.Exists(script))
        {
            var who = SpritePack.CleanName(character) ?? "YourName";
            Say("The finished pictures are 768 by 768 with the feet at the same height. This command does that for you and saves the picture for " + (who == "YourName" ? "your character" : who) + ". Open PowerShell from the Start menu, paste it, and put in where your picture is. Do idle first, which is the standing picture. Then run it again for each pose, with the pose's name in place of idle.");
            Copyable($"powershell -NoProfile -ExecutionPolicy Bypass -File \"{script}\" -Name {who} -Pose idle -From \"C:\\path\\to\\picture.png\"", "Copy the command");
            Say("Restart Ironmantle to see new pictures.");
        }
        else
        {
            Say("Every picture must be exactly 768 by 768. Center the figure, with the feet 700 down from the top. A standing figure's head is about 33 from the top. For sitting and lying down, the lowest part of the body goes at 700.");
        }

        Step("6. Share them");
        Say("To give the pictures to someone else, name them idle.png, attack.png and so on, put them in a folder with the character's name, and zip that folder. They load the zip in the Battlefield panel with My look, Import a sprite pack.");

        if (ArtLibrary.Root is { } library && Path.Combine(library, ArtLibrary.OwnLooks) is var folder && Directory.Exists(folder))
        {
            var open = HudTheme.FlatButton("Open the pictures folder", () => OpenFolder(folder), "login-secondary");
            open.HorizontalAlignment = HorizontalAlignment.Left;
            _list.Children.Add(open);
            Say("It has an example character to compare with, and HOW-TO.md with every rule.");
        }

        _list.Children.Add(_note);
        Content = new ScrollViewer { Content = _list };
        KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape)
            {
                Close();
            }
        };
    }

    /// <summary>HOW-TO.md with the request in front, or null until the artwork has been downloaded.</summary>
    private static string? FullBrief(string character)
    {
        try
        {
            var rules = File.ReadAllText(Path.Combine(ArtLibrary.Root ?? string.Empty, ArtLibrary.OwnLooks, "HOW-TO.md"));
            var name = SpritePack.CleanName(character) is { } known ? $"The character's name is {known}. " : string.Empty;
            return $"Make the Battlefield pictures for my GemStone IV character by following the instructions below. {name}My character's looks, my inventory and a list of items to ignore are at the very end. Take the clothing, armor and held items from the inventory. Do not draw any item on the ignore list, and do not draw what is inside containers. If something you need is missing, ask me before you start. Show me the idle picture first and wait for my OK before you make the other poses. If you cannot use the files or the PowerShell tool the instructions mention, do the same sizing and checks with your own tools, and use the picture I attached as the example of the style. When you are done, give me one zip as described at the end.\n\n---\n\n{rules.TrimEnd()}\n\n---\n\n{Paste}";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private void Say(string text) => _list.Children.Add(new TextBlock { Text = text, Foreground = HudTheme.Ink, TextWrapping = TextWrapping.Wrap });

    private void Row(string name, string text, double width)
    {
        var what = new SelectableTextBlock { Text = text, Foreground = HudTheme.Ink, TextWrapping = TextWrapping.Wrap };
        Grid.SetColumn(what, 1);
        _list.Children.Add(new Grid
        {
            ColumnDefinitions = new ColumnDefinitions($"{width},*"),
            Margin = new Thickness(10, 0, 0, 0),
            Children = { new TextBlock { Text = name, Foreground = HudTheme.Gold, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 8, 0) }, what }
        });
    }

    private void Step(string text) => _list.Children.Add(new TextBlock { Text = text, Classes = { "caps-title" }, Margin = new Thickness(0, 8, 0, 0) });

    private void Copyable(string text, string label)
    {
        _list.Children.Add(new Border
        {
            Background = HudTheme.Solid("#0B0E13"),
            BorderBrush = HudTheme.BrassDark,
            BorderThickness = new Thickness(1),
            Padding = new Thickness(10, 8),
            Child = new SelectableTextBlock { Text = text, Foreground = HudTheme.Parchment, FontSize = 13, TextWrapping = TextWrapping.Wrap }
        });
        CopyButton(text, label);
    }

    private void CopyButton(string text, string label)
    {
        Button copy = null!;
        copy = HudTheme.FlatButton(label, async () =>
        {
            if (Clipboard is { } clipboard)
            {
                try
                {
                    await clipboard.SetTextAsync(text);
                    copy.Content = "Copied";
                }
                catch (Exception ex)
                {
                    // Another program can hold the clipboard; the text can still be selected by hand.
                    Trace.WriteLine(ex);
                    copy.Content = "Could not copy, try again";
                }
            }
        }, "login-secondary");
        copy.HorizontalAlignment = HorizontalAlignment.Left;
        _list.Children.Add(copy);
    }

    private void OpenFolder(string folder)
    {
        try
        {
            Process.Start(new ProcessStartInfo(folder) { UseShellExecute = true });
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
        {
            _note.Text = $"Could not open {folder}: {ex.Message}";
        }
    }
}
